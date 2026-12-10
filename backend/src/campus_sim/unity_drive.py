"""Opt-in Unity Physics route execution in the existing demo session.

Only ego localization, measured vehicle geometry and Raycast observations enter
this controller. Other objects' actual poses/velocities are never accepted.
The existing time-only passenger demo remains a separate baseline.
"""
from __future__ import annotations

import math
import json
from dataclasses import dataclass, field, replace
from time import monotonic
from typing import Annotated, Literal
from uuid import uuid4

from pydantic import BaseModel, ConfigDict, Field, model_validator

from campus_sim.fleet_cycle import FleetCycle, detected_cycle, matching_peer
from campus_sim.physical_lidar import waiting_for_moving_blocker
from campus_sim.map_coordinates import MapCoordinates, projection
from campus_sim.crowd_routing import choose_route, plan_with_crowd
from campus_sim.planning import AStarPlanner, DijkstraPlanner, NoPath, RoadGraph, CostSnapshot
from campus_sim.lanes import LaneProfiles, lane_path, directed_lane_route, is_uturn, shift, unit


class StrictModel(BaseModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False)


class RayDetection(StrictModel):
    range_m: float = Field(ge=0, le=30)
    bearing_rad: float = Field(ge=-math.pi / 2, le=math.pi / 2)
    lateral_m: float | None = Field(default=None, ge=-35, le=35)
    forward_m: float | None = Field(default=None, ge=-10, le=40)
    origin_forward_m: float | None = Field(default=None, ge=0, le=10)

    @model_validator(mode="after")
    def complete_hit_position(self):
        supplied = (self.lateral_m is not None, self.forward_m is not None, self.origin_forward_m is not None)
        if any(supplied) and not all(supplied):
            raise ValueError("Supply all ego-local sensor hit fields together")
        return self


class LidarHit(StrictModel):
    lateral_m: float = Field(ge=-40, le=40)
    forward_m: float = Field(ge=-40, le=40)
    entity_class: Literal["unknown", "static", "pedestrian", "vehicle"] = "unknown"


class LidarFrame(StrictModel):
    tick: int = Field(ge=0, strict=True)
    ray_count: int = Field(ge=360, le=8192, strict=True)
    max_range_m: float = Field(ge=1, le=30)
    valid: bool
    hits: list[LidarHit] = Field(max_length=8192)
    weather: Literal["clear", "rain", "snow", "fog"] = "clear"
    road_condition: Literal["dry", "wet", "snow", "ice", "unknown"] = "dry"
    observation_complete: bool = True

    @model_validator(mode="after")
    def complete_scan(self):
        if self.ray_count % 360 or len(self.hits) > self.ray_count:
            raise ValueError("Complete 360-column scan required; never truncate safety hits")
        return self


class LidarScan(StrictModel):
    """Protocol 6 raw range image (channel-major) without labels or pre-filtering.

    Beam directions are leveled to world up; azimuth is clockwise from the
    projected vehicle forward. Offsets are in the leveled ego frame relative to
    the localization origin. ``ground_up_m`` is the measured wheel-contact plane
    height beneath the sensor and ``ground_grade_*`` its grade along leveled
    forward/right (proprioception), not a terrain or map height query.
    """
    tick: int = Field(ge=0, strict=True)
    valid: bool
    max_range_m: float = Field(ge=1, le=30)
    columns: int = Field(ge=360, le=4096, strict=True)
    azimuth_start_deg: float = Field(ge=-180, le=180)
    azimuth_span_deg: float = Field(ge=360, le=360)
    channel_elevations_deg: list[Annotated[float, Field(ge=-90, le=90)]] = Field(min_length=1, max_length=32)
    sensor_lateral_m: float = Field(ge=-5, le=5)
    sensor_forward_m: float = Field(ge=-10, le=10)
    sensor_up_m: float = Field(ge=-2, le=10)
    ground_up_m: float = Field(ge=-5, le=5)
    ground_grade_forward: float = Field(ge=-1, le=1)
    ground_grade_lateral: float = Field(ge=-1, le=1)
    ranges_mm: list[Annotated[int, Field(ge=0, le=30000)]] = Field(max_length=8192)
    weather: Literal["clear", "rain", "snow", "fog"] = "clear"
    road_condition: Literal["dry", "wet", "snow", "ice", "unknown"] = "dry"
    observation_complete: bool = True

    @model_validator(mode="after")
    def complete_range_image(self):
        if self.columns % 360:
            raise ValueError("Complete 360-column scan required")
        if len(self.ranges_mm) != self.columns * len(self.channel_elevations_deg):
            raise ValueError("Range image must contain every channel x column ray; never truncate")
        if any(b <= a for a, b in zip(self.channel_elevations_deg, self.channel_elevations_deg[1:])):
            raise ValueError("Channel elevations must be strictly increasing")
        if self.ranges_mm and max(self.ranges_mm) > self.max_range_m * 1000 + 1:
            raise ValueError("Return beyond sensor range")
        if self.sensor_up_m <= self.ground_up_m:
            raise ValueError("Sensor must be mounted above the wheel-contact plane")
        return self


class EgoObservation(StrictModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False, json_schema_extra={"allOf": [{
        "if": {"properties": {"schema_version": {"enum": [2, 3, 4, 5, 6]}}},
        "then": {"required": ["half_width_m"], "properties": {"half_width_m": {"type": "number"}}}
    }, {
        "if": {"required": ["obstacle_detection_enabled"], "properties": {"obstacle_detection_enabled": {"const": False}}},
        "then": {"properties": {"schema_version": {"enum": [3, 4]}, "rays": {"maxItems": 0}}},
        "else": {"if": {"properties": {"schema_version": {"enum": [1, 2, 3, 4]}}}, "then": {"properties": {"rays": {"minItems": 7}}}}
    }, {
        "if": {"properties": {"schema_version": {"enum": [4, 5, 6]}}},
        "then": {"required": ["rear_axle_offset_m", "half_length_m"], "properties": {
            "rear_axle_offset_m": {"type": "number"}, "half_length_m": {"type": "number"}}}
    }, {
        "if": {"properties": {"schema_version": {"enum": [5, 6]}}},
        "then": {"required": ["lidar"], "properties": {"lidar": {"type": "object"},
            "rays": {"maxItems": 0}, "obstacle_detection_enabled": {"const": True}}}
    }]})
    schema_version: Literal[1, 2, 3, 4, 5, 6]
    run_id: str
    geometry_hash: str = Field(min_length=64, max_length=64)
    tick: int = Field(ge=0, strict=True)
    x: float
    z: float
    heading_rad: float
    speed_mps: float = Field(ge=-15, le=30)
    wheelbase_m: float = Field(ge=.3, le=10)
    max_steering_rad: float = Field(gt=0, le=1)
    sensor_valid: bool
    sensor_age_s: float = Field(ge=0, le=10)
    obstacle_detection_enabled: bool = True
    rays: list[RayDetection] = Field(max_length=64)
    lidar: LidarFrame | LidarScan | None = None
    half_width_m: float | None = Field(default=None, ge=.1, le=3)
    rear_axle_offset_m: float | None = Field(default=None, ge=-10, le=10)
    half_length_m: float | None = Field(default=None, ge=.1, le=15)
    body_front_m: float | None = Field(default=None, ge=0, le=20)
    body_rear_m: float | None = Field(default=None, ge=0, le=20)
    steering_angle_rad: float | None = Field(default=None, ge=-1.57, le=1.57)
    steering_rate_rad_s: float | None = Field(default=None, ge=0, le=100)

    @model_validator(mode="after")
    def lane_geometry_required(self):
        if self.schema_version < 5 and self.obstacle_detection_enabled and len(self.rays) < 7:
            raise ValueError("Enabled obstacle detection requires at least seven rays")
        if not self.obstacle_detection_enabled and (self.schema_version < 3 or self.rays):
            raise ValueError("Disabled obstacle detection requires protocol 3 and no rays")
        if self.schema_version >= 2 and self.half_width_m is None:
            raise ValueError("Measured body half width required for lane protocol 2")
        if self.schema_version >= 4 and (self.rear_axle_offset_m is None or self.half_length_m is None):
            raise ValueError("Protocol 4 requires measured rear axle and body length")
        supplied_body = (self.body_front_m is not None, self.body_rear_m is not None)
        supplied_steering = (self.steering_angle_rad is not None, self.steering_rate_rad_s is not None)
        if any(supplied_steering) and (not all(supplied_steering) or self.schema_version not in (5, 6) or
                abs(self.steering_angle_rad) > self.max_steering_rad + .01):
            raise ValueError("Measured ego steering requires a valid protocol 5/6 pair")
        if any(supplied_body):
            if not all(supplied_body) or self.schema_version not in (5, 6):
                raise ValueError("Measured root body extents require both fields and protocol 5/6")
            if (self.body_front_m + self.body_rear_m < .2 or
                    self.body_front_m > self.half_length_m + self.rear_axle_offset_m + .01 or
                    self.body_rear_m > self.half_length_m - self.rear_axle_offset_m + .01):
                raise ValueError("Measured root body extents exceed rear-axle envelope")
        if self.schema_version == 6:
            if not isinstance(self.lidar, LidarScan) or self.lidar.tick != self.tick or self.rays or not self.obstacle_detection_enabled:
                raise ValueError("Protocol 6 requires a same-tick raw range image with detection enabled and no legacy rays")
        elif self.schema_version == 5:
            if not isinstance(self.lidar, LidarFrame) or self.lidar.tick != self.tick or self.rays or not self.obstacle_detection_enabled:
                raise ValueError("Protocol 5 requires same-tick LiDAR with detection enabled and no legacy rays")
            if any(math.hypot(h.lateral_m, h.forward_m) > self.lidar.max_range_m + self.half_length_m + self.half_width_m for h in self.lidar.hits):
                raise ValueError("Hit outside sensor range and measured body offset")
        elif self.lidar is not None:
            raise ValueError("LiDAR requires protocol 5 or 6")
        return self


class AutoMission(StrictModel):
    run_id: str
    command_id: str = Field(min_length=1, max_length=100)
    stop_id: str
    driving_profile: Literal["standard", "campus_fast_no_obstacles", "campus_lidar"] = "standard"
    cruise_speed_kmh: float = Field(default=40, ge=1, le=50)

    @model_validator(mode="after")
    def profile_limits(self):
        if self.driving_profile == "campus_fast_no_obstacles" and self.cruise_speed_kmh < 30:
            raise ValueError("Legacy fast profile requires at least 30 km/h")
        if self.driving_profile == "campus_lidar" and self.cruise_speed_kmh > 18:
            raise ValueError("PC LiDAR trial is capped at 18 km/h")
        return self


class DriveCommand(StrictModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False, json_schema_extra={"allOf": [{
        "if": {"properties": {"schema_version": {"enum": [1, 2]}}},
        "then": {"properties": {"target_speed_kmh": {"maximum": 18}}}
    }, {
        "if": {"properties": {"target_speed_kmh": {"exclusiveMaximum": 0}}},
        "then": {"properties": {"schema_version": {"enum": [4, 5, 6]}, "status": {"const": "MANEUVER"}}}
    }]})
    schema_version: Literal[1, 2, 3, 4, 5, 6]
    run_id: str
    tick: int = Field(ge=0)
    target_speed_kmh: float = Field(ge=-5, le=50)
    steering_angle_rad: float = Field(ge=-1, le=1)
    emergency_stop: bool
    valid_for_s: float = Field(gt=0, le=.3)
    status: str
    reason: str
    lane_error_m: float | None = None
    lane_profile_hash: str | None = None
    transport_phase: Literal["", "TO_PICKUP", "PICKUP_SERVICE", "TO_DROPOFF", "DROPOFF_SERVICE", "RETURN_PENDING", "RETURNING"] = ""

    @model_validator(mode="after")
    def legacy_speed_limit(self):
        if self.schema_version < 3 and self.target_speed_kmh > 18:
            raise ValueError("High-speed simulation requires protocol 3")
        if self.target_speed_kmh < 0 and (self.schema_version < 4 or self.status != "MANEUVER"):
            raise ValueError("Reverse requires protocol 4 and an explicit manoeuvre")
        return self


@dataclass
class PhysicalVehicle:
    token: str
    connected: bool = True
    received_s: float = 0
    tick: int = -1
    ego: EgoObservation | None = None
    status: str = "PARKED"
    destination: str | None = None
    route_xy: list = field(default_factory=list)
    route_unity: list = field(default_factory=list)
    progress_m: float = 0
    mission_id: str | None = None
    last_command_id: str | None = None
    reason: str = "No automatic mission"
    sensor_blocked: bool = False
    blocked_release_m: float = 0
    road_speed_mps: float = .8
    lane_width_m: float | None = None
    lane_ids: list = field(default_factory=list)
    lane_error_m: float = 0
    goal_unity: tuple | None = None
    driving_profile: str = "standard"
    route_algorithm: str = "astar"
    cruise_speed_mps: float = 5.
    turn: object | None = None
    lidar_blocked: bool = False
    lidar_clear_frames: int = 0
    lidar_environment: tuple | None = None
    lidar_rrt_status: str = "NOT_REQUESTED"
    lidar_rrt_at_s: float = -10.
    pending_command: AutoMission | None = None  # Re-plan on reaching a turnaround spot.
    active_command: AutoMission | None = None  # Last accepted mission, for re-planning.
    recoverable: bool = False  # Controller-set OFF_ROUTE that may be re-planned.
    stationary_since: float | None = None
    recover_at_s: float = -10.
    recoveries: int = 0
    recover_failures: int = 0
    creep_since: float | None = None
    creep_boost_mps: float = 0.
    merge_m: float = 0.  # Opening diagonal merge onto the lane (route metres).
    merge_offset_m: float = 0.
    merge_point: tuple | None = None  # Ties the merge state to the route it was planned for.
    lane_edge_ids: list = field(default_factory=list)
    lidar_hold_since: float | None = None
    avoid_edges: dict = field(default_factory=dict)  # edge id -> wall-clock expiry.
    turn_min_reverse_m: float = 0.  # Back away this far before turning (obstacle ahead).
    turn_hold_since: float | None = None
    trail: list = field(default_factory=list)  # Recent driven (x, z, heading), oldest first.
    standoff_since: float | None = None  # Stopped by LiDAR risk (driving or manoeuvring).
    blocked_by: str | None = None
    yield_to: str | None = None  # Fleet vehicle this one gives way to.
    yield_until: float = 0.
    yield_backoffs: int = 0
    passing: str | None = None  # Parked fleet vehicle currently being passed.
    turn_wait_since: float | None = None  # Holding short of a Stop where a fleet vehicle is turning.
    charge_return: bool = False  # Battery reserve reached: stop, then drive home to charge.
    pass_target: str | None = None  # Backed off to pass this parked vehicle next.
    route_crowd: dict | None = None  # Crowd prior routing decision of the current route.
    # Route-corridor LiDAR returns (world x, z) of recent frames, for telling a moving
    # obstacle (a crossing pedestrian) from a static blockage. Geometry only.
    blocker_history: list = field(default_factory=list)
    moving_blocker_at: float = -math.inf
    moving_wait_since: float | None = None  # Route corridor held by a moving blocker since.


def route_length_of(points):
    return sum(math.dist(a, b) for a, b in zip(points, points[1:]))


def merge_ahead(lane_points, offset_m):
    """Join the lane a few metres ahead instead of beside the body.

    The first lane point is the projection beside the vehicle; starting there
    makes the opening segment perpendicular to the body. Skip lane points within
    a merge distance proportional to the lateral offset (never the last one).
    """
    merge = min(12., 4. * offset_m) if offset_m > .3 else 0.
    total = route_length_of(lane_points)
    merge = min(merge, total * .5)
    if merge <= 0:
        return lane_points
    walked = 0.
    for index, (a, b) in enumerate(zip(lane_points, lane_points[1:])):
        step = math.dist(a, b)
        if walked + step >= merge and step > 0:
            ratio = (merge - walked) / step
            return [tuple(a[j] + ratio * (b[j] - a[j]) for j in (0, 1)), *lane_points[index + 1:]]
        walked += step
    return lane_points


def offset_window(points, start_m, end_m, offset_m, ramp_m):
    """Shift a polyline sideways (+right) between two route distances.

    The route is resampled every metre inside the window and the offset
    ramps in/out with a smoothstep over ``ramp_m`` (no lateral jump).
    """
    def at(s):
        walked = 0.
        for a, b in zip(points, points[1:]):
            segment = math.dist(a, b)
            if walked + segment >= s and segment > 0:
                r = (s - walked) / segment
                return (a[0] + r * (b[0] - a[0]), a[1] + r * (b[1] - a[1])), ((b[0] - a[0]) / segment, (b[1] - a[1]) / segment)
            walked += segment
        a, b = points[-2], points[-1]
        segment = max(math.dist(a, b), 1e-9)
        return b, ((b[0] - a[0]) / segment, (b[1] - a[1]) / segment)

    def weight(s):
        u = min(1., max(0., (s - (start_m - ramp_m)) / ramp_m)) if s < start_m else (
            min(1., max(0., ((end_m + ramp_m) - s) / ramp_m)) if s > end_m else 1.)
        return u * u * (3 - 2 * u)
    lo, hi = max(0., start_m - ramp_m), end_m + ramp_m
    cumulative = [0.]
    for a, b in zip(points, points[1:]):
        cumulative.append(cumulative[-1] + math.dist(a, b))
    before = [q for q, s in zip(points, cumulative) if s < lo]
    after = [q for q, s in zip(points, cumulative) if s > hi]
    window = []
    s = lo
    while s <= hi:
        point, direction = at(s)
        w = weight(s) * offset_m
        window.append((point[0] + direction[1] * w, point[1] - direction[0] * w))
        s += 1.
    result = [*before, *window, *after]
    return [q for i, q in enumerate(result) if i == 0 or math.dist(q, result[i - 1]) > .01]


def truncate_route(points, back_m):
    """Drop the last ``back_m`` metres of a polyline (interpolating the new end)."""
    keep = route_length_of(points) - back_m
    result, walked = [points[0]], 0.
    for a, b in zip(points, points[1:]):
        segment = math.dist(a, b)
        if walked + segment >= keep:
            ratio = (keep - walked) / segment if segment > 0 else 0.
            result.append(tuple(a[j] + ratio * (b[j] - a[j]) for j in (0, 1)))
            return result
        result.append(b)
        walked += segment
    return result


class UnityDriveSession:
    """Must be called under DemoSession.lock; freshness uses wall time, never demo speed."""
    max_speed_mps = 5.  # 18km/h simulation tuning, not measured vehicle capability.
    legacy_speed_mps = .8
    lateral_acceleration_mps2 = 1.2
    fast_lateral_acceleration_mps2 = 3.6  # Simulation tuning; validate against WheelCollider traces.
    stale_s = .4

    def __init__(self, session, geometry_hash, clock=monotonic):
        self.session = session
        self.run_id = session.run_id
        self.geometry_hash = geometry_hash
        self.clock = clock
        self.coordinates = MapCoordinates()
        self.vehicles: dict[str, PhysicalVehicle] = {}
        self.fleet_cycle: FleetCycle | None = None
        path = session.root / "maps/inha_osm_runtime/lane_profiles.json"
        try:
            self.lanes = LaneProfiles(json.loads(path.read_text(encoding="utf-8")), geometry_hash) if path.exists() else None
        except ValueError:
            self.lanes = None  # Other synthetic baseline maps remain usable; lane missions fail closed.

    def connect(self, vehicle_id):
        service = self.session.service
        if vehicle_id not in service.vehicles:
            raise ValueError("Unknown vehicle")
        previous = self.vehicles.get(vehicle_id)
        if previous and previous.connected and self.clock() - previous.received_s < 2:
            raise ValueError("Vehicle already has a live physics owner")
        if any(t.vehicle_id == vehicle_id and not t.returned for t in service.trips.values()):
            raise ValueError("Vehicle has a virtual trip; reset the demo before attaching Physics")
        token = uuid4().hex
        self.vehicles[vehicle_id] = PhysicalVehicle(token, received_s=self.clock())
        # Exclude the physically owned vehicle from the time-only dispatch baseline.
        service.vehicles[vehicle_id].available = False
        service.external_vehicle_ids.add(vehicle_id)
        for charge in service.charges:
            if charge.vehicle_id == vehicle_id and not charge.completed:
                charge.ends_at_s = service._time_s
                charge.completed = charge.interrupted = True
        return token

    def disconnect(self, vehicle_id, token):
        vehicle = self.vehicles.get(vehicle_id)
        if vehicle and vehicle.token == token:
            vehicle.connected = False
            vehicle.status = "DISCONNECTED"
            vehicle.reason = "Physics connection lost; vehicle command watchdog brakes"

    def preview_mission(self, vehicle_id, command: AutoMission, *, origin=None):
        """Plan without moving the vehicle, replacing its mission, or resuming time.

        A supplied origin is a predicted endpoint for multi-leg feasibility only;
        the live ego and ownership state remain untouched under the session lock.
        """
        live = self.vehicles[vehicle_id]
        ego = live.ego
        if origin is not None and origin is not live.ego:
            # The latest scan was taken at the measured pose; around a predicted
            # pose it would place obstacles wrongly and block valid manoeuvres.
            ego = origin.model_copy(update=dict(lidar=None)) if getattr(origin, "lidar", None) is not None else origin
        predicted = replace(live, ego=ego, last_command_id=None, turn=None)
        self.vehicles[vehicle_id] = predicted
        try:
            self.mission(vehicle_id, command, _preview=True)
            return predicted
        finally:
            self.vehicles[vehicle_id] = live

    def park_at_home(self, vehicle_id):
        vehicle = self.vehicles.get(vehicle_id)
        if vehicle is None:
            return
        vehicle.route_xy = []
        vehicle.route_unity = []
        vehicle.lane_ids = []
        vehicle.lane_edge_ids = []
        vehicle.goal_unity = None
        vehicle.destination = None
        vehicle.progress_m = 0.
        vehicle.turn = None
        vehicle.pending_command = None
        vehicle.active_command = None
        vehicle.mission_id = None
        vehicle.recoverable = False
        vehicle.stationary_since = None
        vehicle.status = "PARKED"
        vehicle.reason = "At home hub"

    def _resume_clock(self):
        self.session.clock.read()
        self.session.clock.speed = 1.
        self.session.clock.paused = False

    def mission(self, vehicle_id, command: AutoMission, *, _allow_turn=True, _preview=False, _depth=0):
        vehicle = self.vehicles.get(vehicle_id)
        if not _preview and vehicle is not None and "~" not in command.command_id:
            vehicle.turn_min_reverse_m = 0.  # Recovery re-plans carry "~"; a new mission starts fresh.
        result = self._plan_mission(vehicle_id, command, _allow_turn=_allow_turn, _preview=_preview, _depth=_depth)
        if not _preview:
            vehicle = self.vehicles[vehicle_id]
            vehicle.active_command = command
            vehicle.recoverable = False
            vehicle.stationary_since = None
        return result

    def _plan_mission(self, vehicle_id, command: AutoMission, *, _allow_turn=True, _preview=False, _depth=0):
        vehicle = self.vehicles.get(vehicle_id)
        if command.run_id != self.run_id or self.run_id != self.session.run_id:
            raise ValueError("Session changed")
        if not vehicle or not vehicle.connected or vehicle.ego is None or (not _preview and self.clock() - vehicle.received_s > self.stale_s):
            raise ValueError("Fresh Unity localization required")
        if vehicle.last_command_id == command.command_id:
            return self.describe(vehicle_id)
        service = self.session.service
        own_home = command.stop_id == 'home:' + vehicle_id and vehicle_id in service.home_nodes
        if not own_home and command.stop_id not in service.stops:
            raise ValueError("Unknown Stop candidate")
        if abs(vehicle.ego.speed_mps) > .2:
            raise ValueError("Stop before replacing an automatic mission")
        if command.driving_profile != "standard" and vehicle.ego.schema_version < 3:
            raise ValueError("High-speed simulation requires protocol 3")
        vehicle.route_algorithm = service.route_algorithm
        goal = service.home_nodes[vehicle_id] if own_home else service.stop_nodes[command.stop_id]
        origin = (vehicle.ego.x, vehicle.ego.z)
        using_lanes = vehicle.ego.schema_version >= 2
        if using_lanes and self.lanes is None:
            raise ValueError("Pinned lane profiles unavailable; keep vehicle stopped")
        graph = service.graph
        if using_lanes:
            avoid = {e for e, until in vehicle.avoid_edges.items() if until > self.clock()}
            graph = RoadGraph(graph.map_version, graph.nodes,
                              tuple(e for e in graph.edges if self.lanes.feasible(e, vehicle.ego.half_width_m)
                                    and e.id not in avoid), graph.synthetic)
        edges_by_id = {e.id: e for e in graph.edges}
        costs = CostSnapshot(service.costs.id + "-lanes", graph.map_version,
                             {identifier: service.costs.costs_s[identifier] for identifier in edges_by_id}) if using_lanes else service.costs
        # Crowd prior route costs (AGENTS §6/§8). Prior only; never Unity pedestrian Ground Truth.
        crowd = service.crowd_view(service._time_s)
        # Start on an actual directed edge, preserving the remaining polyline.
        candidates = self._route_candidates(vehicle, graph, costs, edges_by_id, goal, origin, using_lanes, service,
                                            crowd=crowd)
        uturn_back = None
        if not candidates and using_lanes and vehicle.ego.schema_version >= 4 and \
                command.driving_profile in {"campus_fast_no_obstacles", "campus_lidar"}:
            # Turning here first is preferred (checked below). Otherwise drive to a
            # checked turnaround spot that the plain lane graph cannot express.
            turned = False
            if _allow_turn:
                from campus_sim.physical_turn import prepare_turn
                from campus_sim.physical_turn import prepare_realign
                turned = prepare_turn(self, vehicle_id, command) or prepare_realign(self, vehicle_id, command)
                if turned:
                    vehicle.pending_command = None
                    if not _preview:
                        self._resume_clock()
                    return self.describe(vehicle_id)
            from campus_sim.physical_turn import uturn_spot
            spots = {}

            def feasible_uturn(edge):
                if edge.id not in spots:
                    spots[edge.id] = uturn_spot(self, vehicle.ego, edge)
                return spots[edge.id] is not None
            candidates = self._route_candidates(vehicle, graph, costs, edges_by_id, goal, origin, using_lanes,
                                                service, uturn=feasible_uturn, spots=spots, crowd=crowd)
        if not candidates:
            raise ValueError("No aligned road within 2m, or no directed route; vehicle retained in place")
        offset, _, points, lane_edges, uturn_back, decision = min(candidates, key=lambda c: (round(c[0], 3), c[1]))
        vehicle.route_crowd = decision
        vehicle.merge_offset_m = offset if offset > .3 else 0.
        vehicle.merge_m = math.dist(points[0], points[1]) if offset > .3 and len(points) > 1 else 0.
        vehicle.merge_point = tuple(points[1]) if vehicle.merge_m else None
        vehicle.route_unity = [p for i, p in enumerate(points) if i == 0 or math.dist(p, points[i - 1]) > .001]
        vehicle.pending_command = None
        if uturn_back is not None:
            # Stop at the turnaround spot; arrival re-plans (turn + onward route).
            vehicle.route_unity = truncate_route(vehicle.route_unity, uturn_back)
            vehicle.pending_command = command
            if _preview:
                self._extend_preview(vehicle_id, command, _depth)
        return self._adopt_route(vehicle_id, vehicle, command, lane_edges, own_home, using_lanes,
                                 _allow_turn=_allow_turn and uturn_back is None, _preview=_preview)

    def _edge_points(self, edge):
        """Edge polyline in Unity X/Z, cached (map geometry is fixed per session)."""
        cache = self.__dict__.setdefault("_edge_point_cache", {})
        points = cache.get(edge.id)
        if points is None:
            points = cache[edge.id] = [self.coordinates.to_unity(*xy) for xy in edge.polyline]
        return points

    def _route_candidates(self, vehicle, graph, costs, edges_by_id, goal, origin, using_lanes, service,
                          uturn=None, spots=None, crowd=None):
        candidates = []
        for edge in graph.edges:
            if edge.id not in service.costs.costs_s or edge.stairs or not edge.vehicle_allowed:
                continue
            points = self._edge_points(edge)
            for i, (a, b) in enumerate(zip(points, points[1:])):
                distance, ratio, point = projection(origin, a, b)
                profile = self.lanes.by_edge[edge.id] if using_lanes else None
                if using_lanes:
                    direction = unit(a, b)
                    distance, ratio, _ = projection(origin, shift(a, direction, profile["right_offset_m"]),
                                                    shift(b, direction, profile["right_offset_m"]))
                    point = tuple(a[j] + ratio * (b[j] - a[j]) for j in (0, 1))
                heading = math.atan2(b[0] - a[0], b[1] - a[1])
                aligned = math.cos(heading - vehicle.ego.heading_rad)
                # A well-aligned body anywhere on the authored road (e.g. in the
                # opposite lane after a recovery manoeuvre) merges diagonally;
                # it never teleports.
                reach = max(3.5, profile["authored_road_width_m"] - .5) if using_lanes else 3.5
                if aligned < .5 or distance > (reach if aligned >= .9 else 2):
                    continue
                uturn_back = None
                decision = None
                if using_lanes:
                    radius = vehicle.ego.wheelbase_m / math.tan(vehicle.ego.max_steering_rad)

                    def lane_search(snapshot, excluded, edge=edge, radius=radius):
                        return directed_lane_route(graph, snapshot, edge, goal, self.lanes, self.coordinates,
                                                   radius, algorithm=service.route_algorithm, uturn=uturn,
                                                   points_of=self._edge_points, excluded=excluded)
                    if crowd is None:
                        following = lane_search(costs, frozenset())
                    else:
                        following, decision = choose_route(crowd, lane_search, lambda r: tuple(e.id for e in r))
                    if following is None:
                        continue
                    chain = [edge, *following]
                    turn_index = next((k for k in range(len(chain) - 1) if is_uturn(chain[k], chain[k + 1])), None)
                    if turn_index is not None:
                        uturn_back = spots[chain[turn_index].id]
                        following = chain[1:turn_index + 1]
                    route_length = sum(e.length_m for e in following)
                    continuation = [p for e in following for p in self._edge_points(e)[1:]]
                else:
                    planner = AStarPlanner() if service.route_algorithm == "astar" else DijkstraPlanner()
                    route = (planner.search(graph, edge.v, goal, costs) if crowd is None
                             else plan_with_crowd(planner, graph, edge.v, goal, crowd))
                    if isinstance(route, NoPath):
                        continue
                    decision = route.crowd
                    following = [edges_by_id[identifier] for identifier in route.edge_ids]
                    route_length = route.length_m
                    continuation = [self.coordinates.to_unity(*p) for p in route.polyline[1:]]
                remainder = [point, *points[i + 1:]]
                lane_edges = [edge, *following]
                route_points = [origin, *remainder, *continuation]
                if using_lanes:
                    parts = [(remainder, profile["right_offset_m"])]
                    parts.extend((self._edge_points(e), self.lanes.by_edge[e.id]["right_offset_m"])
                                 for e in lane_edges[1:])
                    try:
                        route_points = [origin, *merge_ahead(
                            lane_path(parts, vehicle.ego.wheelbase_m / math.tan(vehicle.ego.max_steering_rad)), distance)]
                    except ValueError:
                        continue
                    if uturn_back is not None and (
                            route_length_of(route_points) < uturn_back + 1.5 or
                            math.dist(origin, truncate_route(route_points, uturn_back)[-1]) < 1.5):
                        continue  # Turnaround spot must be measurably ahead (no zero-progress loop).
                candidates.append((distance, sum(math.dist(x, y) for x, y in zip(remainder, remainder[1:])) + route_length,
                                   route_points, lane_edges, uturn_back, decision))
        return candidates

    def _extend_preview(self, vehicle_id, command, depth=0):
        """Preview only: append the post-turnaround route so estimates stay whole."""
        from campus_sim.physical_turn import turn_candidates
        vehicle = self.vehicles[vehicle_id]
        if depth > 2 or len(vehicle.route_unity) < 2:
            return
        prev, end = vehicle.route_unity[-2:]
        probe = vehicle.ego.model_copy(update=dict(x=end[0], z=end[1], speed_mps=0.,
                                                   heading_rad=math.atan2(end[0] - prev[0], end[1] - prev[1])))
        for _, _, _, predicted in turn_candidates(self, probe):
            onward = replace(vehicle, ego=predicted, last_command_id=None, turn=None, pending_command=None)
            self.vehicles[vehicle_id] = onward
            try:
                self.mission(vehicle_id, command, _allow_turn=False, _preview=True, _depth=depth + 1)
            except ValueError:
                continue
            finally:
                self.vehicles[vehicle_id] = vehicle
            vehicle.route_unity = [*vehicle.route_unity, *onward.route_unity]
            return

    def _adopt_route(self, vehicle_id, vehicle, command, lane_edges, own_home, using_lanes, *, _allow_turn, _preview):
        service = self.session.service
        vehicle.route_xy = [self.coordinates.from_unity(*p) for p in vehicle.route_unity]
        vehicle.goal_unity = vehicle.route_unity[-1]
        vehicle.lane_ids = [self.lanes.by_edge[e.id]["lane_id"] for e in lane_edges] if using_lanes else []
        vehicle.lane_edge_ids = [e.id for e in lane_edges]
        vehicle.passing = None
        vehicle.lane_width_m = min(self.lanes.by_edge[e.id]["lane_width_m"] for e in lane_edges) if using_lanes else None
        vehicle.road_speed_mps = min(e.speed_mps for e in lane_edges)
        vehicle.driving_profile = command.driving_profile
        vehicle.cruise_speed_mps = command.cruise_speed_kmh / 3.6 if command.driving_profile != "standard" else self.max_speed_mps
        vehicle.sensor_blocked = False
        vehicle.turn = None
        vehicle.destination = service.home_hubs[vehicle_id]['id'] if own_home else service.stops[command.stop_id].landmark_id
        vehicle.progress_m = 0
        vehicle.mission_id = uuid4().hex
        vehicle.last_command_id = command.command_id
        vehicle.status, vehicle.reason = "DRIVING", ("A*" if vehicle.route_algorithm == "astar" else "Dijkstra") + " route / Unity Physics"
        if vehicle.pending_command is not None:
            vehicle.reason += " / to checked turnaround spot"
        if _allow_turn:
            from campus_sim.physical_turn import prefer_shorter_turn
            prefer_shorter_turn(self, vehicle_id, command)
        if not _preview:
            self._resume_clock()
        return self.describe(vehicle_id)

    # Holds that legitimately keep a vehicle stationary; the stall watchdog never
    # re-plans around them (sensor validity, LiDAR risk, pause, configuration).
    # A persistent LiDAR block is handled separately by re-routing (below).
    external_holds = ("LiDAR", "Invalid/stale", "Simulation paused", "Obstacle detection disabled",
                      "Raycast stopping-distance", "Physical model battery")
    stall_replan_s = 3.  # Re-plan an internal standstill well before 5 s.
    # A route blocked by LiDAR returns for this long (vehicle stopped) is
    # temporarily avoided: the vehicle turns around / takes another route. It
    # never drives through the returns; the turn sweep stays LiDAR-checked.
    blocked_reroute_s = 3.
    avoid_s = 90.
    # Fleet standoff arbitration (Reservation-style, AGENTS §10): when two fleet
    # vehicles stop for each other's LiDAR returns, one gives way by backing off
    # along its driven path and holding until the other has passed. Fleet
    # positions are the vehicles' own reported localization and only choose who
    # yields; motion is still authorised by each vehicle's own LiDAR alone.
    standoff_s = 1.5
    standoff_radius_m = 10.
    yield_release_m = 14.
    yield_backoff_m = 6.
    yield_timeout_s = 45.
    yield_max_backoffs = 8

    def observation(self, vehicle_id, token, ego: EgoObservation):
        self.session.ensure_recovery()
        response = self._observe(vehicle_id, token, ego)
        vehicle = self.vehicles[vehicle_id]
        now = self.clock()
        if vehicle.charge_return and self._return_to_charge(vehicle_id, vehicle, ego, response, now):
            return response
        dispatcher = getattr(self.session, "physical_dispatch", None)
        if dispatcher is not None and dispatcher.needs_mission_stop(vehicle_id):
            reason = "Stopping to update transport mission"
            vehicle.reason, vehicle.status = reason, "YIELDING"
            vehicle.stationary_since = vehicle.creep_since = None
            vehicle.creep_boost_mps = 0.
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status="YIELDING", reason=reason)
            return response
        if not vehicle.route_unity or (vehicle.status == "ARRIVED" and self.fleet_cycle is None) or self.session.clock.paused:
            vehicle.stationary_since = vehicle.creep_since = None
            vehicle.creep_boost_mps = 0.
            return response
        external = any(response["reason"].startswith(h) or h in response["reason"] for h in self.external_holds)
        stationary = abs(ego.speed_mps) < .05
        vehicle.stationary_since = (vehicle.stationary_since or now) if stationary and not external else None
        strategy = None
        lidar_risk = stationary and response["reason"].startswith("LiDAR TTC/stopping-distance risk")
        vehicle.lidar_hold_since = (vehicle.lidar_hold_since or now) if lidar_risk and vehicle.turn is None else None
        vehicle.turn_hold_since = (vehicle.turn_hold_since or now) if lidar_risk and vehicle.turn is not None else None
        vehicle.standoff_since = (vehicle.standoff_since or now) if lidar_risk else None
        if lidar_risk and waiting_for_moving_blocker(vehicle, now):
            # The returns blocking the route are moving (e.g. a pedestrian crossing):
            # stop and wait for them to clear instead of avoiding the road or turning
            # around. A blocker that stops moving, or keeps the route blocked for
            # too long, falls back to the static-blockage re-route below.
            if vehicle.lidar_hold_since is not None:
                vehicle.lidar_hold_since = now
            if vehicle.turn_hold_since is not None:
                vehicle.turn_hold_since = now
            reason = response["reason"] + " / moving obstacle: waiting until clear"
            vehicle.reason = reason
            response.update(reason=reason)
        recover = None
        if self.fleet_cycle is None:
            members = detected_cycle(self, vehicle_id, now)
            if members and all(now - self.vehicles[key].standoff_since >= self.standoff_s for key in members):
                self.fleet_cycle = FleetCycle.start(self, members)
        else:
            members = None
        cycle_result = self.fleet_cycle.step(self, vehicle_id, ego, response, now) if self.fleet_cycle else None
        if cycle_result == "hold":
            return response
        arbitration = None if cycle_result or members else self._arbitrate(vehicle_id, vehicle, ego, response, now)
        if arbitration in {"hold", "backing"}:
            return response
        turning = self._turning_at_goal(vehicle_id, vehicle, ego, now)
        if turning:
            # Dead-end Stops are also turning areas: entering one while another
            # vehicle turns there boxes it in. Hold short until it has turned.
            reason = f"Waiting for {turning} to finish turning at the Stop"
            vehicle.reason, vehicle.status = reason, "YIELDING"
            vehicle.stationary_since = vehicle.lidar_hold_since = vehicle.standoff_since = None
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status="YIELDING", reason=reason)
            return response
        if self._pass_parked(vehicle_id, vehicle, ego, now, response["reason"].startswith("LiDAR")):
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status=vehicle.status, reason=vehicle.reason)
            return response
        occupant = self._stop_occupant(vehicle_id, vehicle, ego, now)
        if occupant:
            # The Stop is taken by a parked fleet vehicle: serve it from the
            # waiting position just behind instead of waiting forever.
            reason = f"Stop occupied by {occupant}; arrived at the waiting position behind it"
            vehicle.reason, vehicle.status = reason, "ARRIVED"
            vehicle.stationary_since = vehicle.lidar_hold_since = None
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status="ARRIVED", reason=reason)
            return response
        if arbitration == "released":
            recover = "giving way"
        # A vehicle another one is giving way to waits instead of detouring.
        being_yielded = any(other.yield_to == vehicle_id for other in self.vehicles.values())
        if being_yielded:
            vehicle.lidar_hold_since = vehicle.turn_hold_since = None
        if recover:
            pass
        elif vehicle.status == "OFF_ROUTE" and vehicle.recoverable and stationary:
            recover = "off-route stop"
        elif vehicle.stationary_since is not None and now - vehicle.stationary_since >= self.stall_replan_s:
            recover = "standstill %.0f s" % (now - vehicle.stationary_since)
        elif (vehicle.lidar_hold_since is not None and now - vehicle.lidar_hold_since >= self.blocked_reroute_s
              and now - vehicle.recover_at_s >= min(30., 2. ** vehicle.recover_failures)):
            blocked = self._blocked_edges(vehicle, ego) | self._current_edge(vehicle, ego)
            fresh = {e for e in blocked if vehicle.avoid_edges.get(e, 0.) <= now}
            vehicle.avoid_edges.update({identifier: now + self.avoid_s for identifier in blocked})
            vehicle.turn_min_reverse_m = max(vehicle.turn_min_reverse_m, 3.)
            # Still blocked after avoiding what was found: back away along the
            # driven path first, then re-plan (with the avoided edges).
            strategy = None if fresh else "reverse"
            recover = "route blocked by LiDAR returns %.0f s" % (now - vehicle.lidar_hold_since)
        elif (vehicle.turn_hold_since is not None and now - vehicle.turn_hold_since >= self.blocked_reroute_s
              and now - vehicle.recover_at_s >= min(30., max(3., 2. ** vehicle.recover_failures))):
            # The turn sweep meets a return: re-plan the manoeuvre from the
            # measured pose; candidates whose sweep meets a current return are
            # skipped (forward-first when the rear is blocked, a longer reverse
            # first when the front is). Never stops trying (backed off).
            vehicle.turn_min_reverse_m = min(12., vehicle.turn_min_reverse_m + 3.)
            vehicle.turn = None
            vehicle.turn_hold_since = None
            recover = "turn sweep blocked by LiDAR returns" 
        backoff = min(30., 2. ** vehicle.recover_failures)
        if recover and now - vehicle.recover_at_s >= backoff and vehicle.active_command is not None:
            vehicle.recover_at_s = now
            error = self._recover(vehicle_id, strategy=strategy)
            vehicle.recover_failures = vehicle.recover_failures + 1 if error else 0
            vehicle.stationary_since = None if not error else vehicle.stationary_since
            reason = f"Recovery after {recover}: " + (error or "re-planned from measured pose")
            vehicle.reason = reason
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status=vehicle.status, reason=reason)
            return response
        if abs(ego.speed_mps) > 1.:
            vehicle.recoveries = vehicle.recover_failures = 0
            vehicle.turn_min_reverse_m = 0.
        self._creep(vehicle, ego, response, now)
        return response

    def _current_edge(self, vehicle, ego):
        """The aligned route lane edge under the vehicle, as a set (may be empty)."""
        edges = {e.id: e for e in self.session.service.graph.edges}
        best = None
        for identifier in vehicle.lane_edge_ids:
            profile = self.lanes.by_edge.get(identifier) if self.lanes else None
            if profile is None or identifier not in edges:
                continue
            centre = self._edge_points(edges[identifier])
            for a, b in zip(centre, centre[1:]):
                if math.dist(a, b) <= .01:
                    continue
                direction = unit(a, b)
                if math.cos(math.atan2(direction[0], direction[1]) - ego.heading_rad) < .7:
                    continue
                distance = projection((ego.x, ego.z), shift(a, direction, profile["right_offset_m"]),
                                      shift(b, direction, profile["right_offset_m"]))[0]
                if distance < 2.5 and (best is None or distance < best[0]):
                    best = (distance, identifier)
        return {best[1]} if best else set()

    def _record_trail(self, vehicle, ego):
        """Keep ~60 m of the path actually driven forward (for reversing out)."""
        point = (ego.x, ego.z, ego.heading_rad)
        if ego.speed_mps < -.05:
            while vehicle.trail and math.dist(vehicle.trail[-1][:2], point[:2]) < .3:
                vehicle.trail.pop()  # Reversing back along the trail consumes it.
            return
        if ego.speed_mps > .05 and (not vehicle.trail or math.dist(vehicle.trail[-1][:2], point[:2]) >= .25):
            vehicle.trail.append(point)
            del vehicle.trail[:-240]

    def _blocked_edges(self, vehicle, ego):
        """Route lane edges ahead whose lane carries a current obstacle return."""
        if ego.lidar is None or not vehicle.lane_edge_ids or self.lanes is None:
            return set()
        from campus_sim.physical_lidar import obstacle_hits
        heading = ego.heading_rad
        points = [(ego.x + h.lateral_m * math.cos(heading) + h.forward_m * math.sin(heading),
                   ego.z - h.lateral_m * math.sin(heading) + h.forward_m * math.cos(heading))
                  for h in obstacle_hits(ego.lidar) if 0 < h.forward_m <= 20 and abs(h.lateral_m) <= 6]
        edges = {e.id: e for e in self.session.service.graph.edges}
        blocked = set()
        for identifier in vehicle.lane_edge_ids:
            profile = self.lanes.by_edge.get(identifier)
            if profile is None or identifier not in edges:
                continue
            centre = self._edge_points(edges[identifier])
            lane = []
            for a, b in zip(centre, centre[1:]):
                if math.dist(a, b) > .01:
                    direction = unit(a, b)
                    lane.append((shift(a, direction, profile["right_offset_m"]), shift(b, direction, profile["right_offset_m"])))
            reach = profile["lane_width_m"] / 2 + .5
            if any(projection(point, a, b)[0] <= reach for point in points for a, b in lane):
                blocked.add(identifier)
        return blocked

    occupied_stop_reach_m = 15.
    pass_before_m, pass_after_m, pass_ramp_m = 9., 7., 7.

    def _pass_parked(self, vehicle_id, vehicle, ego, now, lidar_limited=False):
        """Shift the route into the oncoming lane around a parked fleet vehicle.

        Only for a fleet vehicle that reports itself parked in this vehicle's
        lane on a two-lane road. The shifted route stays inside the authored
        road; the LiDAR route-corridor check then watches the oncoming lane, so
        oncoming traffic still stops the pass.
        """
        if ((not lidar_limited and vehicle.pass_target is None) or
                vehicle.turn is not None or vehicle.passing is not None or not vehicle.lane_ids or
                len(vehicle.route_unity) < 2 or self.lanes is None):
            return False
        offsets = [self.lanes.by_edge[e]["right_offset_m"] for e in vehicle.lane_edge_ids if e in self.lanes.by_edge]
        if not offsets or min(offsets) <= 0:
            return False
        shift_m = 2 * min(offsets)
        route, heading = vehicle.route_unity, ego.heading_rad
        for other_id, other, _ in self._fleet_peers(vehicle_id, ego, 25.):
            if abs(other.ego.speed_mps) >= .05 or not (other.status in {"ARRIVED", "PARKED"} or not other.route_unity):
                continue
            if vehicle.pass_target is not None and other_id != vehicle.pass_target:
                continue
            dx, dz = other.ego.x - ego.x, other.ego.z - ego.z
            if dx * math.sin(heading) + dz * math.cos(heading) <= 0:
                continue  # Not ahead.
            walked, best = 0., None
            for a, b in zip(route, route[1:]):
                distance, ratio, _ = projection((other.ego.x, other.ego.z), a, b)
                if best is None or distance < best[0]:
                    best = (distance, walked + ratio * math.dist(a, b))
                walked += math.dist(a, b)
            if best is None or best[0] > 1.2 or best[1] < vehicle.progress_m:
                continue  # Not parked in this vehicle's lane ahead.
            end = best[1] + self.pass_after_m
            if end + 2 >= walked:
                return False  # Its Stop is right there; the occupied-Stop rule applies.
            room = best[1] - vehicle.progress_m
            if room < self.pass_ramp_m + 4.:
                if abs(ego.speed_mps) >= .1:
                    return False  # Brake first (LiDAR); back off only from standstill.
                # Too close to swing out inside the LiDAR keep-out: back off first;
                # the pass is planned again from the new pose.
                from campus_sim.physical_turn import prepare_reverse_out
                if vehicle.active_command is None or not prepare_reverse_out(
                        self, vehicle_id, vehicle.active_command, yield_m=self.pass_ramp_m + 5. - room):
                    return False
                vehicle.lidar_hold_since = None
                vehicle.pass_target = other_id
                vehicle.reason = f"Backing off to pass parked {other_id}"
                vehicle.status = "MANEUVER"
                return True
            # The ramp starts at the vehicle: no lateral jump under the body.
            start = max(vehicle.progress_m + self.pass_ramp_m, best[1] - self.pass_before_m)
            vehicle.route_unity = offset_window(route, start, end, -shift_m, self.pass_ramp_m)
            vehicle.route_xy = [self.coordinates.from_unity(*q) for q in vehicle.route_unity]
            vehicle.lane_width_m = (vehicle.lane_width_m or 0.) + shift_m
            vehicle.passing, vehicle.pass_target = other_id, None
            vehicle.lidar_hold_since = None
            vehicle.reason = f"Passing parked {other_id} through the oncoming lane (LiDAR-checked)"
            return True
        return False

    def _stop_occupant(self, vehicle_id, vehicle, ego, now):
        """A parked fleet vehicle on this vehicle's goal while LiDAR holds it short."""
        if (vehicle.lidar_hold_since is None or now - vehicle.lidar_hold_since < self.standoff_s or
                vehicle.pending_command is not None or vehicle.turn is not None or len(vehicle.route_unity) < 2):
            return None
        remaining = route_length_of(vehicle.route_unity) - vehicle.progress_m
        if remaining > self.occupied_stop_reach_m:
            return None
        goal = vehicle.route_unity[-1]
        for other_id, other, _ in self._fleet_peers(vehicle_id, ego, self.occupied_stop_reach_m + 5):
            if (math.dist((other.ego.x, other.ego.z), goal) <= 6. and abs(other.ego.speed_mps) < .05 and
                    (other.status in {"ARRIVED", "PARKED"} or not other.route_unity)):
                return other_id
        return None

    def _turning_at_goal(self, vehicle_id, vehicle, ego, now):
        """A fleet vehicle manoeuvring at this vehicle's goal while it approaches.

        Bounded by ``yield_timeout_s`` so a manoeuvre that never ends cannot hold
        this vehicle forever (LiDAR still decides what is safe afterwards).
        """
        if vehicle.turn is not None or vehicle.pending_command is not None or len(vehicle.route_unity) < 2:
            vehicle.turn_wait_since = None
            return None
        remaining = route_length_of(vehicle.route_unity) - vehicle.progress_m
        if remaining <= self.occupied_stop_reach_m:
            goal = vehicle.route_unity[-1]
            for other_id, other, _ in self._fleet_peers(vehicle_id, ego, remaining + 12.):
                if other.turn is not None and math.dist((other.ego.x, other.ego.z), goal) <= 8.:
                    vehicle.turn_wait_since = vehicle.turn_wait_since or now
                    return other_id if now - vehicle.turn_wait_since <= self.yield_timeout_s else None
        vehicle.turn_wait_since = None
        return None

    def _return_to_charge(self, vehicle_id, vehicle, ego, response, now):
        """Battery reserve: brake to a stop, then replace the mission with home."""
        command = vehicle.active_command
        if command is not None and command.stop_id == "home:" + vehicle_id:
            vehicle.charge_return = False
            return False
        reason = "Battery reserve reached: returning home to charge"
        if abs(ego.speed_mps) < .2 and now - vehicle.recover_at_s >= min(30., 2. ** vehicle.recover_failures):
            vehicle.recover_at_s = now
            home = AutoMission(run_id=self.run_id, command_id=uuid4().hex, stop_id="home:" + vehicle_id,
                               driving_profile=command.driving_profile if command else "campus_lidar",
                               cruise_speed_kmh=command.cruise_speed_kmh if command else 18)
            try:
                self.mission(vehicle_id, home)
            except ValueError as error:
                vehicle.recover_failures += 1
                reason += f" ({error})"
            else:
                vehicle.charge_return, vehicle.recover_failures = False, 0
        vehicle.reason, vehicle.status = reason, "YIELDING" if vehicle.charge_return else vehicle.status
        response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                        status=vehicle.status, reason=reason)
        return True

    def _fleet_peers(self, vehicle_id, ego, radius):
        now = self.clock()
        for other_id, other in self.vehicles.items():
            if (other_id == vehicle_id or not other.connected or other.ego is None or
                    now - other.received_s > self.stale_s):
                continue
            distance = math.dist((ego.x, ego.z), (other.ego.x, other.ego.z))
            if distance <= radius:
                yield other_id, other, distance

    def _priority(self, vehicle_id):
        """Deterministic right of way: manoeuvring, then carrying a passenger, then ID."""
        vehicle = self.vehicles[vehicle_id]
        dispatcher = getattr(self.session, "physical_dispatch", None)
        phase = next((job.phase for job in dispatcher.jobs.values()
                      if job.vehicle_id == vehicle_id and not job.returned), "") if dispatcher else ""
        carrying = phase in {"TO_DROPOFF", "DROPOFF_SERVICE"}
        return (vehicle.turn is not None and vehicle.yield_to is None, carrying)

    def _winner(self, a, b, now):
        pair = tuple(sorted((a, b)))
        sticky = self.__dict__.setdefault("_right_of_way", {}).get(pair)
        if sticky and sticky[1] > now:
            return sticky[0]
        pa, pb = self._priority(a), self._priority(b)
        winner = a if (pa > pb or (pa == pb and a < b)) else b
        self._right_of_way[pair] = (winner, now + self.yield_timeout_s)
        return winner

    def _arbitrate(self, vehicle_id, vehicle, ego, response, now):
        """Resolve two fleet vehicles stopped for each other (see class notes)."""
        def hold(reason):
            vehicle.reason, vehicle.status = reason, "YIELDING"
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status="YIELDING", reason=reason)
            vehicle.stationary_since = None
            return "hold"

        def back_off(peer_id):
            from campus_sim.physical_turn import prepare_reverse_out
            vehicle.turn = None
            if vehicle.active_command is None or not prepare_reverse_out(
                    self, vehicle_id, vehicle.active_command, yield_m=self.yield_backoff_m):
                return False
            vehicle.yield_backoffs += 1
            vehicle.reason = f"Giving way to {peer_id}: backing off along the driven path"
            response.update(target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                            status="MANEUVER", reason=vehicle.reason)
            return True

        if vehicle.yield_to is not None:
            peer_id = vehicle.yield_to
            peer = self.vehicles.get(peer_id)
            fresh = peer is not None and peer.connected and peer.ego is not None and now - peer.received_s <= self.stale_s
            distance = math.dist((ego.x, ego.z), (peer.ego.x, peer.ego.z)) if fresh else math.inf
            driving_away = (fresh and peer.status == "DRIVING" and peer.ego.speed_mps > 1. and
                            distance > self.standoff_radius_m * .8)
            if distance > self.yield_release_m or now > vehicle.yield_until or driving_away or (
                    fresh and peer.status in {"ARRIVED", "PARKED"} and abs(peer.ego.speed_mps) < .05):
                vehicle.yield_to = None
                vehicle.yield_backoffs = 0
                vehicle.turn = None
                return "released"
            if vehicle.turn is not None:
                if vehicle.turn_hold_since is not None and now - vehicle.turn_hold_since >= self.blocked_reroute_s:
                    # The back-off itself is blocked: hand the right of way over.
                    vehicle.turn, vehicle.yield_to = None, None
                    self._right_of_way[tuple(sorted((vehicle_id, peer_id)))] = (vehicle_id, now + self.yield_timeout_s)
                    return None
                return "backing"  # The back-off manoeuvre runs under its own LiDAR sweep check.
            peer_stuck = (peer.standoff_since is not None and now - peer.standoff_since >= self.standoff_s
                          and distance <= self.standoff_radius_m)
            if peer_stuck and vehicle.yield_backoffs < self.yield_max_backoffs and abs(ego.speed_mps) < .05:
                if back_off(peer_id):
                    return "hold"
            return hold(f"Giving way to {peer_id} (fleet standoff)")
        if vehicle.standoff_since is None or now - vehicle.standoff_since < self.standoff_s:
            return None
        rivals = [(distance, other_id) for other_id, other, distance in self._fleet_peers(vehicle_id, ego, self.standoff_radius_m)
                  if abs(other.ego.speed_mps) < .1 and other.status not in {"ARRIVED", "PARKED"}
                  and other.yield_to != vehicle_id]
        for _, other_id in sorted(rivals):
            if self._winner(vehicle_id, other_id, now) == other_id:
                vehicle.yield_to = other_id
                vehicle.yield_until = now + self.yield_timeout_s
                vehicle.yield_backoffs = 0
                if back_off(other_id):
                    return "hold"
                # Cannot back off (no driven path or rear blocked): give the right
                # of way to the other vehicle instead so it backs off.
                vehicle.yield_to = None
                self._right_of_way[tuple(sorted((vehicle_id, other_id)))] = (vehicle_id, now + self.yield_timeout_s)
                return None
        return None

    def _creep(self, vehicle, ego, response, now):
        """Integral boost when a commanded low speed cannot start the vehicle.

        Unity's proportional speed loop gives torque proportional to the speed
        error, so a small target on a grade may never move. Only commanded,
        non-emergency motion is boosted and the LiDAR speed cap (already applied
        to the target) bounds nothing less: the boost is limited to 0.6 m/s and
        decays as soon as the vehicle moves.
        """
        target = response["target_speed_kmh"] / 3.6
        if response["emergency_stop"] or abs(target) < .05:
            vehicle.creep_since, vehicle.creep_boost_mps = None, 0.
            return
        if abs(ego.speed_mps) < .03:
            vehicle.creep_since = vehicle.creep_since or now
            if now - vehicle.creep_since > .6:
                vehicle.creep_boost_mps = min(.6, vehicle.creep_boost_mps + .05)
        else:
            vehicle.creep_since = None
            vehicle.creep_boost_mps = max(0., vehicle.creep_boost_mps - .1)
        if vehicle.creep_boost_mps:
            response["target_speed_kmh"] = math.copysign(abs(target) + vehicle.creep_boost_mps, target) * 3.6
            response["reason"] += " / low-speed start assist"

    def _recover(self, vehicle_id, *, after_turn=False, strategy=None):
        """Re-plan the active mission from the measured pose (escalation ladder).

        Order: plain re-plan (which itself may start a checked turn) -> realign
        an off-heading body -> reverse along the driven path. A plain re-plan
        that would immediately leave the vehicle (target behind it) does not
        count. A body far off the lane heading, a re-plan loop, or a persistent
        LiDAR block start further down the ladder. Keeps the dispatcher's
        mission identity; returns an error string when nothing is possible yet.
        """
        from campus_sim.physical_turn import prepare_realign, prepare_reverse_out
        vehicle = self.vehicles[vehicle_id]
        command, mission_id = vehicle.active_command, vehicle.mission_id
        if abs(vehicle.ego.speed_mps) > .2:
            return "waiting to stop"
        replanned = command.model_copy(update=dict(command_id=command.command_id[:80] + "~" + uuid4().hex[:8]))
        if not after_turn:
            vehicle.recoveries += 1
        off_heading = not after_turn and vehicle.reason.startswith(
            ("Route target behind", "Outside lane", "Route progress unavailable"))
        snapshot = dict(vehicle.__dict__)

        def plain():
            try:
                self.mission(vehicle_id, replanned)
            except ValueError as failure:
                return str(failure)
            if vehicle.turn is None and not self._starts_ahead(vehicle):
                vehicle.__dict__.update(snapshot)  # Would leave the route at once.
                return "re-plan starts behind the vehicle"
            return ""

        def realign():
            return "" if prepare_realign(self, vehicle_id, replanned) else "no realignment within the road strip"

        def reverse():
            return "" if prepare_reverse_out(self, vehicle_id, replanned) else "no reversible driven path"
        ladder = [plain, realign, reverse]
        if after_turn:
            ladder = [plain, realign]  # A finished manoeuvre is progress, not a failure.
            vehicle.recoveries = 0
        elif strategy == "reverse" or vehicle.recoveries > 3:
            ladder = [reverse, realign, plain]
        elif off_heading:
            ladder = [realign, plain, reverse]
        errors = []
        for step in ladder:
            error = step()
            if not error:
                vehicle.active_command, vehicle.recoverable, vehicle.stationary_since = replanned, False, None
                vehicle.mission_id = mission_id  # Same leg for the dispatcher.
                return ""
            errors.append(error)
        return errors[0]

    def _starts_ahead(self, vehicle):
        """Whether the pure-pursuit target of a fresh route is ahead of the body."""
        ego, route = vehicle.ego, vehicle.route_unity
        if len(route) < 2:
            return True
        target, walked = route[-1], 0.
        for a, b in zip(route, route[1:]):
            segment = math.dist(a, b)
            if walked + segment >= 2.5 and segment > 0:
                ratio = (2.5 - walked) / segment
                target = tuple(a[j] + ratio * (b[j] - a[j]) for j in (0, 1))
                break
            walked += segment
        dx, dz = target[0] - ego.x, target[1] - ego.z
        return dx * math.sin(ego.heading_rad) + dz * math.cos(ego.heading_rad) >= 0.

    def _observe(self, vehicle_id, token, ego: EgoObservation):
        vehicle = self.vehicles[vehicle_id]
        if vehicle.token == token and ego.run_id == self.run_id and ego.tick > vehicle.tick:
            self._record_trail(vehicle, ego)
        if self.run_id != self.session.run_id or token != vehicle.token or ego.run_id != self.run_id or ego.geometry_hash != self.geometry_hash:
            raise ValueError("Physics owner, run or map mismatch")
        if vehicle.ego is not None and ego.schema_version != vehicle.ego.schema_version:
            raise ValueError("Reconnect before changing physics protocol")
        if ego.tick <= vehicle.tick:
            raise ValueError("Out-of-order observation")
        previous_ego = vehicle.ego
        vehicle.tick, vehicle.ego, vehicle.received_s = ego.tick, ego, self.clock()
        vehicle.blocked_by = None
        response = dict(schema_version=ego.schema_version, run_id=self.session.run_id, tick=ego.tick,
                        target_speed_kmh=0., steering_angle_rad=0., emergency_stop=True,
                        valid_for_s=.3, status=vehicle.status, reason=vehicle.reason)
        if ego.schema_version >= 4:
            dispatcher = getattr(self.session, "physical_dispatch", None)
            response["transport_phase"] = next((job.phase for job in dispatcher.jobs.values()
                if job.vehicle_id == vehicle_id and not job.returned), "") if dispatcher else ""

        def stopped(reason, status="YIELDING"):
            vehicle.reason, vehicle.status = reason, status
            if status == "OFF_ROUTE":
                vehicle.recoverable = True
            response.update(reason=reason, status=status)
            return response

        if vehicle.driving_profile == "campus_lidar" and ego.schema_version < 5:
            return stopped("LiDAR profile requires protocol 5 or 6")
        if not ego.sensor_valid or ego.sensor_age_s > .2:
            if ego.schema_version >= 5:
                vehicle.lidar_blocked = True
                vehicle.lidar_clear_frames = 0
            return stopped("Invalid/stale Raycast observation")
        if not ego.obstacle_detection_enabled and vehicle.driving_profile != "campus_fast_no_obstacles" and vehicle.route_unity:
            return stopped("Obstacle detection disabled; select path-only simulation profile")
        if self.session.clock.paused and vehicle.route_unity:
            return stopped("Simulation paused")
        if not vehicle.route_unity or vehicle.status in {"ARRIVED", "OFF_ROUTE"}:
            return response
        lidar_speed_cap = math.inf
        if ego.schema_version >= 5:
            from campus_sim.physical_lidar import evaluate_lidar, track_blocker_motion
            peers = [entry for entry in self._fleet_peers(vehicle_id, ego, self.standoff_radius_m)
                     if entry[1].ego.schema_version >= 5 and abs(entry[1].ego.speed_mps) < .1
                     and entry[1].status not in {"ARRIVED", "PARKED"}] if abs(ego.speed_mps) < .05 else []
            # Blocking points are always collected; corridor returns also tell a
            # moving obstacle (a crossing person) from a static blockage.
            check = evaluate_lidar(vehicle_id, vehicle, ego, self.clock(), track_blockers=True)
            track_blocker_motion(vehicle, check.corridor_points, self.clock())
            lidar_speed_cap = check.speed_cap_mps
            if check.stop:
                vehicle.blocked_by = matching_peer(check.blocking_points, peers) if len(peers) >= 2 else None
                return stopped(check.reason)
        if vehicle.turn is not None:
            turn_command = vehicle.turn.update(ego)
            if turn_command['status'] == 'DONE':
                vehicle.turn = None
                if abs(ego.speed_mps) < .05 and vehicle.active_command is not None and vehicle.yield_to is None:
                    # The measured end pose differs from the predicted one; plan
                    # onward from where the vehicle actually stopped.
                    error = self._recover(vehicle_id, after_turn=True)
                    return stopped('Turn complete; ' + ('onward route re-planned' if not error else 'resume onward route'),
                                   vehicle.status if not error else 'DRIVING')
                return stopped('Turn complete; resume onward route', 'DRIVING')
            if turn_command['status'] == 'OFF_ROUTE':
                vehicle.recoverable = True
            if ego.schema_version >= 5:
                turn_command["target_speed_kmh"] = math.copysign(min(abs(turn_command["target_speed_kmh"]), lidar_speed_cap * 3.6), turn_command["target_speed_kmh"])
            response.update(turn_command)
            vehicle.status, vehicle.reason = turn_command['status'], turn_command['reason']
            return response
        position = (ego.x, ego.z)
        goal_distance = math.dist(position, vehicle.route_unity[-1])
        if goal_distance <= .65 and vehicle.pending_command is not None:
            if abs(ego.speed_mps) >= .05:
                return stopped("Braking at turnaround spot", "DRIVING")
            error = self._continue_pending(vehicle_id)
            return stopped("Turnaround spot reached; " + (error or "starting checked turn"), vehicle.status)
        if goal_distance <= .65:
            return stopped("Reached Stop candidate" if abs(ego.speed_mps) < .05 else "Braking at goal",
                           "ARRIVED" if abs(ego.speed_mps) < .05 else "DRIVING")
        length = 0
        nearest = []
        # A route may revisit an intersection. Spatial proximity alone must not
        # jump to a later lap; allow only locally reachable forward progress.
        displacement = math.dist((previous_ego.x, previous_ego.z), position) if previous_ego else 0.
        progress_limit = vehicle.progress_m + max(5., 2 * displacement + 1.)
        for a, b in zip(vehicle.route_unity, vehicle.route_unity[1:]):
            segment = math.dist(a, b)
            distance, ratio, _ = projection(position, a, b)
            along = length + segment * ratio
            if along + 1 >= vehicle.progress_m and along <= progress_limit:
                nearest.append((distance, along))
            length += segment
        if not nearest:
            return stopped("Route progress unavailable", "OFF_ROUTE")
        cross_track, progress = min(nearest)
        vehicle.lane_error_m = cross_track
        response.update(lane_error_m=cross_track, lane_profile_hash=self.lanes.hash if vehicle.lane_ids else None)
        allowed_error = vehicle.lane_width_m / 2 - ego.half_width_m - .2 if vehicle.lane_width_m is not None else 3
        merging = (vehicle.progress_m < vehicle.merge_m and vehicle.merge_point is not None and
                   len(vehicle.route_unity) > 1 and tuple(vehicle.route_unity[1]) == vehicle.merge_point)
        if merging:
            # The opening diagonal joins the lane from a measured lateral offset.
            allowed_error = max(allowed_error, vehicle.merge_offset_m + .5)
        if cross_track > allowed_error:
            return stopped("Outside lane/vehicle-width corridor; no teleport/recovery", "OFF_ROUTE")
        vehicle.progress_m = max(vehicle.progress_m, progress)
        if length - vehicle.progress_m <= .6 and goal_distance <= 1.5:
            # End of the route reached along the path (lateral offset only).
            if abs(ego.speed_mps) >= .05:
                return stopped("Braking at goal", "DRIVING")
            if vehicle.pending_command is not None:
                error = self._continue_pending(vehicle_id)
                return stopped("Turnaround spot reached; " + (error or "starting checked turn"), vehicle.status)
            return stopped("Reached Stop candidate", "ARRIVED")
        fast_simulation = vehicle.driving_profile in {"campus_fast_no_obstacles", "campus_lidar"}
        lateral_limit = self.fast_lateral_acceleration_mps2 if fast_simulation else self.lateral_acceleration_mps2
        cruise = vehicle.cruise_speed_mps if ego.schema_version >= 2 else self.legacy_speed_mps
        curve_speed = cruise
        accumulated = 0.
        curved = False
        # Keep the preview floor independent of braking speed to avoid cruise/curve oscillation.
        preview = max(cruise * 2.5, abs(ego.speed_mps) * 2.5, ego.speed_mps ** 2 / 4 + 5)
        for a, b, c in zip(vehicle.route_unity, vehicle.route_unity[1:], vehicle.route_unity[2:]):
            accumulated += math.dist(a, b)
            if accumulated < vehicle.progress_m - 1 or accumulated > vehicle.progress_m + preview:
                continue
            denominator = math.dist(a, b) * math.dist(b, c) * math.dist(a, c)
            if denominator <= 1e-6:
                continue
            curvature = 2 * abs((b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0])) / denominator
            if curvature > (.001 if fast_simulation else .03):
                curved = True
                corner_speed = math.sqrt(lateral_limit / curvature)
                distance_to_corner = max(0., accumulated - vehicle.progress_m - 3.)
                curve_speed = min(curve_speed, math.sqrt(corner_speed ** 2 + 4 * distance_to_corner) if fast_simulation else corner_speed)
        lookahead = 2.5 if curved else max(3., min(8., 2 + abs(ego.speed_mps) * .9))
        remaining = max(0., length - vehicle.progress_m)
        target_distance = min(length, vehicle.progress_m + lookahead)
        accumulated = 0
        target = vehicle.route_unity[-1]
        for a, b in zip(vehicle.route_unity, vehicle.route_unity[1:]):
            segment = math.dist(a, b)
            if accumulated + segment >= target_distance and segment > 0:
                ratio = (target_distance - accumulated) / segment
                target = tuple(a[j] + ratio * (b[j] - a[j]) for j in (0, 1))
                break
            accumulated += segment
        dx, dz = target[0] - ego.x, target[1] - ego.z
        forward = dx * math.sin(ego.heading_rad) + dz * math.cos(ego.heading_rad)
        lateral = dx * math.cos(ego.heading_rad) - dz * math.sin(ego.heading_rad)
        if forward < -.2:
            return stopped("Route target behind vehicle; reverse manoeuvre unsupported", "OFF_ROUTE")
        steering = math.atan2(2 * ego.wheelbase_m * lateral, max(dx * dx + dz * dz, .1))
        steering = max(-ego.max_steering_rad, min(ego.max_steering_rad, steering))
        if fast_simulation:
            # Geometry can be straight ahead while the vehicle is still turning
            # out of a junction. Apply the same lateral-acceleration bound to
            # the commanded steering, not only to upcoming route vertices.
            steering_curvature = abs(math.tan(steering)) / ego.wheelbase_m
            if steering_curvature > 1e-6:
                curve_speed = min(curve_speed, math.sqrt(
                    lateral_limit / steering_curvature))
        # Sensor-only local safety. No object ground truth enters this calculation.
        clearances = []
        for ray in ego.rays:
            if ray.lateral_m is None or not vehicle.lane_ids:
                clearances.append(ray.range_m)  # Conservative legacy observation.
                continue
            hit = (ego.x + ray.lateral_m * math.cos(ego.heading_rad) + ray.forward_m * math.sin(ego.heading_rad),
                   ego.z - ray.lateral_m * math.sin(ego.heading_rad) + ray.forward_m * math.cos(ego.heading_rad))
            walked = 0.
            for a, b in zip(vehicle.route_unity, vehicle.route_unity[1:]):
                segment = math.dist(a, b)
                distance, ratio, _ = projection(hit, a, b)
                along = walked + segment * ratio
                if along >= vehicle.progress_m and distance <= ego.half_width_m + .2:
                    clearances.append(max(0., min(ray.range_m, along - vehicle.progress_m - ray.origin_forward_m)))
                walked += segment
        clearance = min(clearances, default=20.)
        stopping_distance = .5 + abs(ego.speed_mps) * .3 + ego.speed_mps ** 2 / 4
        if not fast_simulation and clearance <= max(1., stopping_distance) and not vehicle.sensor_blocked:
            vehicle.sensor_blocked = True
            vehicle.blocked_release_m = max(1., stopping_distance, clearance) + .4
        if not fast_simulation and vehicle.sensor_blocked and clearance <= vehicle.blocked_release_m:
            return stopped("Raycast stopping-distance constraint")
        vehicle.sensor_blocked = False
        speed = min(lidar_speed_cap, vehicle.road_speed_mps if ego.schema_version >= 5 else math.inf, curve_speed, cruise if fast_simulation else vehicle.road_speed_mps,
                    math.sqrt(max(0., 2 * (remaining - .5))),
                    math.inf if fast_simulation else max(0., clearance - stopping_distance))
        vehicle.status, vehicle.reason = "DRIVING", ("A*" if vehicle.route_algorithm == "astar" else "Dijkstra") + (" / LiDAR TTC safety" if ego.schema_version >= 5 else " / simulation cruise / obstacles ignored" if fast_simulation else " / pure pursuit / Raycast safety")
        response.update(target_speed_kmh=speed * 3.6, steering_angle_rad=steering, emergency_stop=False,
                        status=vehicle.status, reason=vehicle.reason)
        return response

    def _continue_pending(self, vehicle_id):
        """Re-plan the same mission from the measured pose, keeping its identity.

        Returns an error string when no plan exists yet (retried next frame).
        """
        vehicle = self.vehicles[vehicle_id]
        command, mission_id = vehicle.pending_command, vehicle.mission_id
        vehicle.pending_command = None
        replanned = command.model_copy(update=dict(command_id=command.command_id[:80] + "+" + uuid4().hex[:8]))
        try:
            self.mission(vehicle_id, replanned)
        except ValueError as error:
            vehicle.pending_command = command
            return str(error)
        vehicle.mission_id = mission_id  # Same leg for the dispatcher; never a new trip.
        return ""

    def describe(self, vehicle_id):
        v = self.vehicles[vehicle_id]
        stale = not v.connected or self.clock() - v.received_s > self.stale_s
        return dict(vehicle_id=vehicle_id, status="DISCONNECTED" if stale else v.status,
                    mission_id=v.mission_id, destination=v.destination, reason=v.reason,
                    route_unity=[dict(x=p[0], y=0., z=p[1]) for p in v.route_unity],
                    route_progress_m=v.progress_m, route_algorithm=v.route_algorithm,
                    position=self.coordinates.from_unity(v.ego.x, v.ego.z) if v.ego else None,
                    # Presentation timing: how old the reported pose is now, and its Unity heading.
                    pose_age_s=max(0., self.clock() - v.received_s) if v.ego else None,
                    heading_unity_rad=v.ego.heading_rad if v.ego else None,
                    routes=[dict(phase="TO_DROPOFF", points=v.route_xy)] if v.route_xy else [],
                    motion_source="unity_physics", battery_measured=False,
                    driving_profile=v.driving_profile, cruise_speed_kmh=v.cruise_speed_mps * 3.6,
                    obstacles_ignored=v.driving_profile == "campus_fast_no_obstacles" and (v.ego is None or v.ego.schema_version < 5),
                    lidar_rrt_status=v.lidar_rrt_status, lidar_blocked=v.lidar_blocked,
                    measured_speed_kmh=v.ego.speed_mps * 3.6 if v.ego and not stale else None,
                    observation_fresh=not stale and v.ego is not None,
                    goal_unity=dict(x=v.goal_unity[0], y=0., z=v.goal_unity[1]) if v.goal_unity else None,
                    lane_ids=v.lane_ids, lane_width_m=v.lane_width_m, lane_error_m=v.lane_error_m,
                    lane_profile_hash=self.lanes.hash if v.lane_ids else None,
                    lane_model="right_hand_authored_simulation" if v.lane_ids else "legacy_centerline",
                    route_crowd=v.route_crowd)
