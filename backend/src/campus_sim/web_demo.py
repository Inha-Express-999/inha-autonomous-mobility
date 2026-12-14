"""Local OSM demonstration: server-owned clock, commands and map presentation.

Uses the existing MobilityService without changing its transport contracts.
No map tiles, CDN, or external routing service are needed at runtime.
"""

from __future__ import annotations

import math
import xml.etree.ElementTree as ET
from collections.abc import Callable
from dataclasses import asdict
from itertools import pairwise
from pathlib import Path
from threading import RLock
from time import monotonic
from typing import Literal
from uuid import uuid4

from pydantic import BaseModel, ConfigDict, Field

from campus_sim.crowd import CrowdPrior, road_groups
from campus_sim.crowd_routing import plan_with_crowd
from campus_sim.domain import CreateRequest, RequestStatus
from campus_sim.environment import EnvironmentClock, EnvironmentUpdate
from campus_sim.map_coordinates import MapCoordinates
from campus_sim.planning import AStarPlanner, DijkstraPlanner, NoPath
from campus_sim.service import MobilityService
from campus_sim.unity_map import unity_map
from campus_sim.unity_drive import UnityDriveSession
from campus_sim.physical_dispatch import PhysicalDispatcher


class DisplayPedestrianPose(BaseModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False)
    id: str = "pc_crossing"
    x: float
    y: float = 0.0
    z: float
    heading_deg: float = 0.0
    walking: bool = True


class DisplayPedestriansUpdate(BaseModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False)
    pedestrians: list[DisplayPedestrianPose] = Field(default_factory=list, max_length=32)


class DemoControl(BaseModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False, strict=True)
    speed: float | None = Field(default=None, ge=1, le=300)
    charge_speed: Literal[1, 20, 60] | None = None
    paused: bool | None = None
    planner: Literal["astar", "dijkstra"] | None = None
    dispatch: Literal["fifo", "greedy", "hungarian"] | None = None
    crowd_routing: bool | None = None


class DemoPlan(BaseModel):
    model_config = ConfigDict(extra="forbid")
    pickup: str = Field(min_length=1)
    dropoff: str = Field(min_length=1)


class CrowdTime(BaseModel):
    """Changes only the crowd prior's time of day, never the simulation clock."""

    model_config = ConfigDict(extra="forbid", strict=True)
    action: Literal["next_peak", "reset", "set"]
    time_of_day: str | None = Field(default=None, pattern=r"^\d{2}:\d{2}(:\d{2})?$")


class DemoScenario(BaseModel):
    model_config = ConfigDict(extra="forbid")
    name: str = Field(pattern="^(extensions|battery)$")


class SimulationClock:
    def __init__(self, wall_clock=monotonic):
        self.wall_clock = wall_clock
        self.last_wall = wall_clock()
        self.value = 0.0
        self.speed = 10.0
        self.paused = True

    def read(self):
        wall = self.wall_clock()
        elapsed = max(0.0, wall - self.last_wall)
        self.last_wall = wall
        if not self.paused:
            self.value += elapsed * self.speed
        return self.value


def point_along(polyline, fraction):
    distances = [math.dist(a, b) for a, b in pairwise(polyline)]
    remaining = sum(distances) * max(0, min(1, fraction))
    for (a, b), length in zip(pairwise(polyline), distances):
        if remaining <= length and length > 0:
            f = remaining / length
            return [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f]
        remaining -= length
    return list(polyline[-1])


def edge_durations(route, service):
    """Per-edge travel seconds the plan was made with (crowd slowdown included)."""
    if len(route.edge_costs_s) == len(route.edge_ids):
        return route.edge_costs_s
    return tuple(service.costs.costs_s[identifier] for identifier in route.edge_ids)


def physical_eta_s(physics):
    """Seconds left on the current Unity route at the planned cruise speed; None while not driving.

    An estimate only: corners, junction holds and LiDAR stops make the real trip longer.
    """
    if physics.get("status") != "DRIVING":
        return None
    points = physics.get("route_unity") or []
    cruise = (physics.get("cruise_speed_kmh") or 0.) / 3.6
    if len(points) < 2 or cruise <= 0:
        return None
    length = sum(math.hypot(b["x"] - a["x"], b["z"] - a["z"]) for a, b in pairwise(points))
    return max(0., length - (physics.get("route_progress_m") or 0.)) / cruise


def route_position(route, elapsed, service):
    """Respect individual edge costs, including different speed caps."""
    edges = {edge.id: edge for edge in service.graph.edges}
    for identifier, duration in zip(route.edge_ids, edge_durations(route, service)):
        if elapsed < duration:
            return point_along(edges[identifier].polyline, elapsed / duration)
        elapsed -= duration
    return list(route.polyline[-1])


def map_presentation(service, root):
    graph = service.graph
    xs, ys = zip(*graph.nodes.values())
    bounds = [min(xs) - 90, min(ys) - 90, max(xs) + 90, max(ys) + 90]
    coordinates = MapCoordinates()
    osm_path = root / "Docs/MapResearch/2026-09-17/expanded_campus.osm"
    osm = ET.parse(osm_path).getroot()
    nodes = {
        node.attrib["id"]: coordinates.from_wgs84(
            float(node.attrib["lon"]), float(node.attrib["lat"])
        )
        for node in osm.findall("node")
    }
    buildings, context_roads, areas = [], [], []
    for way in osm.findall("way"):
        tags = {tag.attrib["k"]: tag.attrib["v"] for tag in way.findall("tag")}
        points = [nodes[n.attrib["ref"]] for n in way.findall("nd") if n.attrib["ref"] in nodes]
        if len(points) < 2 or not any(
            bounds[0] <= p[0] <= bounds[2] and bounds[1] <= p[1] <= bounds[3] for p in points
        ):
            continue
        item = {"id": way.attrib["id"], "points": points, "name": tags.get("name", "")}
        if "building" in tags and tags["building"] != "no" and points[0] == points[-1]:
            buildings.append(item)
        elif "highway" in tags:
            context_roads.append(item)
        elif points[0] == points[-1] and (
            way.attrib["id"] == "568420971" or tags.get("name") == "대운동장"
        ):
            areas.append(
                {**item, "kind": "parking" if tags.get("amenity") == "parking" else "field"}
            )
    roads = [
        {
            "road_id": road.id,
            "points": road.polyline,
            "speed_mps": next(e for e in graph.edges if e.id == road.edge_ids[0]).speed_mps,
        }
        for road in road_groups(graph)
    ]
    stops = []
    for landmark in service.landmarks.values():
        stop_id = landmark.stop_ids[0]
        point = graph.nodes[service.stop_nodes[stop_id]]
        stops.append({"id": landmark.id, "name": landmark.name, "point": point})
    return {
        "map_version": graph.map_version,
        "bounds": bounds,
        "buildings": buildings,
        "context_roads": context_roads,
        "roads": roads,
        "nodes": [{"id": identifier, "point": point} for identifier, point in graph.nodes.items()],
        "edge_count": len(graph.edges),
        "stops": stops,
        "hubs": [
            {
                **hub,
                "vehicle_ids": [
                    identifier
                    for identifier, home in service.home_hubs.items()
                    if home["id"] == hub["id"]
                ],
            }
            for hub in {home["id"]: home for home in service.home_hubs.values()}.values()
        ],
        "areas": areas,
        "source": "Cached OpenStreetMap geometry + Unity-supported routing corridors",
        "operationally_verified": False,
        "attribution": "© OpenStreetMap contributors · ODbL 1.0",
    }


class DemoSession:
    def __init__(self, factory: Callable = MobilityService.from_osm_map, wall_clock=monotonic, recovery_path=None):
        self.recovery = None
        self.lock = RLock()
        self.factory = factory
        self.wall_clock = wall_clock
        self.clock = SimulationClock(wall_clock)
        self.presentation_coordinates = MapCoordinates()
        self.service = factory(clock=self.clock.read)
        self.service.route_algorithm = "astar"
        self.run_id = uuid4().hex
        self.root = Path(__file__).resolve().parents[3]
        self.map = map_presentation(self.service, self.root)
        self.physical = UnityDriveSession(self, unity_map(self.service)["geometry_hash"])
        self.map["geometry_hash"] = self.physical.geometry_hash
        self.physical_dispatch = PhysicalDispatcher(self)
        self.crowd = CrowdPrior.from_service(self.service, self.root)
        self.crowd_routing = self.crowd.config.routing.enabled
        self.environment = EnvironmentClock(self.crowd.start_s, wall_clock)
        self.display_pedestrians: list[dict] = []
        self.crowd.clock_source = self.environment.time_of_day_s
        self._attach_crowd_routing()
        if recovery_path is not None:
            from campus_sim.recovery import RecoveryStore
            self.recovery = RecoveryStore(recovery_path)
            self.recovery.restore(self)

    def _attach_crowd_routing(self):
        """Global route search reads the prior through the service (AGENTS §6/§8)."""
        service = self.service

        def provider(now_s):
            if not self.crowd_routing or service.costs is None:
                return None
            return self.crowd.routing_view(now_s, service.costs)

        service.crowd_costs = provider

    def _sync_crowd_clock(self):
        """The crowd prior reads the server environment clock shared by PC and mobile."""
        self.crowd.clock_source = self.environment.time_of_day_s
        self.crowd.override = None
        self._crowd_changed()

    def environment_state(self):
        with self.lock:
            return self.environment.snapshot()

    def set_environment(self, update: EnvironmentUpdate):
        with self.lock:
            self.environment.apply(update)
            self._sync_crowd_clock()
            return self.environment.snapshot()

    def set_display_pedestrians(self, update: DisplayPedestriansUpdate):
        """Presentation-only pedestrian poses for mobile display; never read by planning/LiDAR."""
        with self.lock:
            self.display_pedestrians = [item.model_dump() for item in update.pedestrians]
            return {"pedestrians": list(self.display_pedestrians)}

    def _crowd_changed(self):
        # Cached physical feasibility estimates were planned with the old costs.
        self.physical_dispatch.estimates.clear()
        self.physical_dispatch.retry_at = 0.0

    def checkpoint(self):
        if self.recovery is not None:
            self.recovery.save(self)

    def ensure_recovery(self):
        if self.recovery is not None:
            self.recovery.healthy()

    def recovery_state(self):
        store = self.recovery
        if store is None:
            return {"status": "DISABLED", "enabled": False, "restored_requests": 0, "pending_vehicles": []}
        status = "STORAGE_FAILED" if store.failed else "READY"
        pending = []
        if not store.failed:
            for job in self.physical_dispatch.jobs.values():
                if job.request_id not in store.restored_request_ids or job.returned:
                    continue
                vehicle = self.physical.vehicles.get(job.vehicle_id)
                if vehicle is None or not self.physical_dispatch._fresh(vehicle, self.physical.clock()):
                    status = "WAITING_OBSERVATION"
                    pending.append(job.vehicle_id)
                elif not vehicle.mission_id or vehicle.mission_id != job.mission_id or job.reason:
                    if status != "WAITING_OBSERVATION":
                        status = "WAITING_REPLAN"
                    pending.append(job.vehicle_id)
            if status == "READY" and store.restored_request_ids:
                status = "RESTORED"
        return {"status": status, "enabled": True, "restored_requests": len(store.restored_request_ids),
                "pending_vehicles": sorted(set(pending))}

    def crowd_state(self):
        """PC/web-only prior snapshot; mobile clients must not subscribe (AGENTS §11/§13)."""
        with self.lock:
            snapshot = self.crowd.snapshot(self.service._time_s)
            snapshot["routing"]["applied_to_route_cost"] = self.crowd_routing
            # Same clock as the shared environment; "override" means an operator set the time.
            snapshot["time_override"] = self.environment.time_overridden
            snapshot["time_source"] = (
                "operator_override" if self.environment.time_overridden else "configured_start"
            )
            return {
                "run_id": self.run_id,
                "map_version": self.service.graph.map_version,
                "geometry_hash": self.physical.geometry_hash,
                **snapshot,
            }

    def crowd_time(self, command: CrowdTime):
        with self.lock:
            environment = self.environment
            if command.action == "next_peak":
                current = environment.time_of_day_s()
                later = [t for t in sorted(self.crowd.peak_targets()) if t > current + 60]
                if later:
                    environment.set_time(later[0])
                else:
                    environment.reset_time()
            elif command.action == "reset":
                environment.reset_time()
            elif command.time_of_day is None:
                raise ValueError("time_of_day is required for set")
            else:
                environment.set_time(command.time_of_day)
            self._sync_crowd_clock()
            return self.crowd_state()

    def unity_roads(self):
        """Static road centerlines in Unity legacy X/Z for the PC crowd overlay."""
        coordinates = MapCoordinates()
        with self.lock:
            roads = []
            for road in self.crowd.road_geometry():
                points = []
                for east, north in road["points"]:
                    x, z = coordinates.to_unity(east, north)
                    points.append({"x": x, "y": 0.0, "z": z})
                roads.append({"road_id": road["road_id"], "points": points,
                              "zone_ids": road["zone_ids"]})
            return {
                "schema_version": 1,
                "map_version": self.service.graph.map_version,
                "geometry_hash": self.physical.geometry_hash,
                "coordinate_system": "unity_legacy_x_east_z_north_m",
                "height_mode": "project_to_unity_surface_visual_only",
                "simulation_only": True,
                "roads": roads,
            }

    def state(self):
        with self.lock:
            service = self.service
            if not (self.recovery and self.recovery.failed):
                service.step()
                try:
                    self.physical_dispatch.step()
                except ValueError:
                    if not (self.recovery and self.recovery.failed):
                        raise
            now = service._time_s
            active = {t.vehicle_id: t for t in service.trips.values() if not t.returned}
            vehicles = []
            # Passenger-facing arrival estimate per request, computed here so clients only display it.
            live_eta: dict[str, tuple[float, str]] = {}
            for vehicle in service.vehicles.values():
                trip = active.get(vehicle.id)
                charge = next(
                    (c for c in service.charges if c.vehicle_id == vehicle.id and not c.completed),
                    None,
                )
                position = list(service.graph.nodes[service.home_nodes[vehicle.id]])
                phase, routes, destination, remaining = "READY", [], None, 0.0
                if charge:
                    phase, remaining = "CHARGING", max(0, charge.ends_at_s - now)
                elif trip:
                    request = service.requests[trip.request_id]
                    destination = request.dropoff_landmark_id
                    route_list = (trip.pickup_route, trip.delivery_route, trip.return_route)
                    elapsed = now - trip.departed_at_s
                    phase = "RETURNING"
                    for candidate, name in zip(
                        route_list, ("TO_PICKUP", "TO_DROPOFF", "RETURNING")
                    ):
                        if elapsed < candidate.cost_s:
                            phase = name
                            position = route_position(candidate, elapsed, service)
                            break
                        elapsed -= candidate.cost_s
                    routes = [
                        {"phase": p, "points": r.polyline}
                        for p, r in zip(("TO_PICKUP", "TO_DROPOFF", "RETURNING"), route_list)
                        if r.edge_ids
                    ]
                    remaining = max(0, trip.returns_at_s - now)
                    if phase == "TO_PICKUP":
                        live_eta[trip.request_id] = (max(0., trip.departed_at_s + trip.pickup_route.cost_s - now),
                                                     "planned_route_cost")
                    elif phase == "TO_DROPOFF":
                        live_eta[trip.request_id] = (max(0., trip.departed_at_s + trip.pickup_route.cost_s
                                                         + trip.delivery_route.cost_s - now), "planned_route_cost")
                battery = service.batteries[vehicle.id]
                vehicles.append(
                    {
                        "id": vehicle.id,
                        "home_hub_id": service.home_hubs[vehicle.id]["id"],
                        "home_name": service.home_hubs[vehicle.id]["name"],
                        "position": position,
                        # Computed for this snapshot; heading unknown for virtual playback.
                        "pose_age_s": 0.0,
                        "heading_known": False,
                        "heading_unity_deg": 0.0,
                        "phase": phase,
                        "remaining_s": remaining,
                        "remaining_wh": battery.remaining_wh,
                        "soc": battery.remaining_wh / service.battery_policy.capacity_wh,
                        "destination": destination,
                        "routes": routes,
                        "request_id": trip.request_id if trip else None,
                        "departed_at_s": trip.departed_at_s if trip else None,
                        "trajectory": [
                            {
                                "points": edge.polyline,
                                "duration_s": duration,
                            }
                            for route in (trip.pickup_route, trip.delivery_route, trip.return_route)
                            for identifier, duration in zip(
                                route.edge_ids, edge_durations(route, service)
                            )
                            for edge in [next(e for e in service.graph.edges if e.id == identifier)]
                        ]
                        if trip
                        else [],
                        "route_crowd": [
                            {"phase": phase, **route.crowd}
                            for phase, route in zip(
                                ("TO_PICKUP", "TO_DROPOFF", "RETURNING"),
                                (trip.pickup_route, trip.delivery_route, trip.return_route),
                            )
                            if route.crowd and route.crowd.get("reason")
                        ]
                        if trip
                        else [],
                    }
                )
                if vehicle.id in self.physical.vehicles:
                    physics = self.physical.describe(vehicle.id)
                    if physics["position"] is not None:
                        vehicles[-1].update(position=physics["position"], routes=physics["routes"],
                                            phase=("MANEUVER" if physics["status"] == "MANEUVER" else
                                                   "TO_DROPOFF" if physics["status"] == "DRIVING" else "READY"),
                                            destination=physics["destination"], trajectory=[], departed_at_s=None,
                                            mission_id=physics["mission_id"], route_unity=physics["route_unity"],
                                            route_progress_m=physics["route_progress_m"],
                                            physical_status=physics["status"], motion_source="unity_physics",
                                            physical_reason=physics["reason"], battery_measured=False,
                                            driving_profile=physics["driving_profile"],
                                            cruise_speed_kmh=physics["cruise_speed_kmh"],
                                            measured_speed_kmh=physics["measured_speed_kmh"],
                                            observation_fresh=physics["observation_fresh"],
                                            obstacles_ignored=physics["obstacles_ignored"],
                                            lane_model=physics["lane_model"], lane_ids=physics["lane_ids"],
                                            lane_error_m=physics["lane_error_m"], lane_profile_hash=physics["lane_profile_hash"],
                                            route_crowd=physics["route_crowd"],
                                            pose_age_s=round(physics["pose_age_s"], 3),
                                            heading_known=True,
                                            heading_unity_deg=round(math.degrees(physics["heading_unity_rad"]), 2))
                    job=next((j for j in self.physical_dispatch.jobs.values()
                              if j.vehicle_id==vehicle.id and not j.returned),None)
                    if job is not None:
                        eta = physical_eta_s(physics) if job.phase in ("TO_PICKUP", "TO_DROPOFF") else None
                        if eta is not None:
                            live_eta[job.request_id] = (eta, "remaining_route_at_cruise_speed")
                        vehicles[-1].update(request_id=job.request_id,
                            transport_phase=job.phase,
                            phase="MANEUVER" if physics["status"]=="MANEUVER" else job.phase,
                            execution_source="observed_unity_transport",transport_reason=job.reason)
                    elif vehicle.id in self.physical_dispatch.charging:
                        vehicles[-1].update(phase="CHARGING",remaining_s=max(0.,
                            (service.battery_policy.capacity_wh-battery.remaining_wh)*3600/
                            (service.battery_policy.charging_power_w*self.physical_dispatch.charge_speed)))
            for entry in vehicles:
                x, z = self.presentation_coordinates.to_unity(*entry["position"])
                entry["position_unity"] = {"x": x, "y": 0.0, "z": z}
            requests = [r.model_dump(mode="json") for r in service.requests.values()]
            for entry in requests:
                eta, basis = live_eta.get(entry["id"], (-1., None))
                entry["live_eta_s"] = round(eta, 1)
                entry["live_eta_basis"] = basis
            queued = [r for r in requests if r["status"] == "QUEUED"]
            return {
                "run_id": self.run_id,
                "geometry_hash": self.physical.geometry_hash,
                "time_s": now,
                "speed": self.clock.speed,
                "charge_speed": self.physical_dispatch.charge_speed,
                "paused": self.clock.paused,
                "planner": service.route_algorithm,
                "crowd_routing": self.crowd_routing,
                "dispatch": service.dispatch_algorithm,
                "recovery": self.recovery_state(),
                "environment": self.environment.snapshot(),
                "display_pedestrians": list(self.display_pedestrians),
                "physical_dispatch": service.dispatch_algorithm,
                "physical_dispatch_diagnostics": dict(self.physical_dispatch.diagnostics),
                "map_version": service.graph.map_version,
                "vehicles": vehicles,
                "requests": requests,
                "queue": queued,
                "vehicle_fifo": sorted(
                    (v.id for v in service.vehicles.values() if v.available),
                    key=lambda v: service.vehicle_order.get(v, 0),
                ),
                "waiting_reasons": dict(service.waiting_reasons),
                "completed": sum(r["status"] == "COMPLETED" for r in requests),
                "charging_sessions": [asdict(c) for c in (*service.charges,*self.physical_dispatch.charges)],
                "events": self.events(now),
                "physical_transport_events": list(self.physical_dispatch.events),
                "battery_policy": service.battery_policy.model_dump(),
                "simulation_only": True,
            }

    def advance(self):
        with self.lock:
            if self.recovery and self.recovery.failed:
                return
            self.service.step()
            try:
                self.physical_dispatch.step()
            except ValueError:
                if not (self.recovery and self.recovery.failed):
                    raise

    def events(self, now):
        result = []

        def add(at, key, text):
            if at <= now:
                result.append({"id": key, "time_s": at, "text": text})

        for index, request in enumerate(self.service.requests.values(), 1):
            name = self.service.landmarks[request.dropoff_landmark_id].name
            add(request.created_s, f"{request.id}:created", f"요청 {index:02d} 접수 · {name}")
            trip = self.service.trips.get(request.id)
            if trip:
                dispatch_name = {"fifo": "FIFO", "greedy": "Greedy", "hungarian": "Hungarian"}[
                    trip.dispatch_algorithm
                ]
                for at, key, text in (
                    (
                        trip.departed_at_s,
                        "assigned",
                        f"{trip.vehicle_id} → 요청 {index:02d} {dispatch_name} 배차",
                    ),
                    (trip.dropoff_at_s, "delivered", f"{trip.vehicle_id} 목적지 도착 · {name}"),
                    (
                        trip.returns_at_s,
                        "returned",
                        f"{trip.vehicle_id} {self.service.home_hubs[trip.vehicle_id]['name']} 복귀",
                    ),
                ):
                    add(at, f"{request.id}:{key}", text)
            if request.status is RequestStatus.CANCELLED:
                # Cancellation has no stored event time in the existing domain.
                # Its status is displayed in requests; do not invent a timestamp.
                continue
        for index, charge in enumerate(self.service.charges):
            home_name = self.service.home_hubs[charge.vehicle_id]["name"]
            add(
                charge.started_at_s,
                f"charge:{index}:start",
                f"{charge.vehicle_id} {home_name} 충전 시작",
            )
            add(
                charge.ends_at_s,
                f"charge:{index}:end",
                f"{charge.vehicle_id} 충전 중단 · 요청 배차"
                if charge.interrupted
                else f"{charge.vehicle_id} 충전 완료 · 가용 차량 재진입",
            )
        return sorted(result, key=lambda e: e["time_s"])[-40:][::-1]

    def control(self, command: DemoControl):
        with self.lock:
            if command.dispatch is not None:
                self.service.dispatch_algorithm = command.dispatch
                self.physical_dispatch.retry_at = 0.
            if command.planner is not None:
                self.service.route_algorithm = command.planner
                self.physical_dispatch.estimates.clear()
                self.physical_dispatch.retry_at = 0.
            if command.crowd_routing is not None:
                self.crowd_routing = command.crowd_routing
                self._crowd_changed()
            self.service.step()
            if command.speed is not None:
                self.clock.speed = 1. if self.physical.vehicles else command.speed
            if command.paused is not None:
                self.clock.paused = command.paused
            if command.charge_speed is not None:
                self.physical_dispatch.set_charge_speed(command.charge_speed)
            return self.state()

    def compare_planning(self, command: DemoPlan):
        with self.lock:
            service = self.service
            if command.pickup not in service.landmarks or command.dropoff not in service.landmarks:
                raise ValueError("unknown landmark")
            start, goal = (
                service.stop_nodes[service.landmarks[name].stop_ids[0]]
                for name in (command.pickup, command.dropoff)
            )
            results = {}
            # Both planners see the same crowd snapshot sequence (E1 stays comparable).
            crowd = service.crowd_view(service._time_s)
            for name, planner in (("astar", AStarPlanner()), ("dijkstra", DijkstraPlanner())):
                route = (
                    planner.search(service.graph, start, goal, service.costs)
                    if crowd is None
                    else plan_with_crowd(planner, service.graph, start, goal, crowd)
                )
                found = not isinstance(route, NoPath)
                results[name] = {
                    "found": found,
                    "points": route.polyline if found else (),
                    "cost_s": route.cost_s if found else None,
                    "length_m": route.length_m if found else None,
                    "stats": asdict(route.stats),
                    "crowd": route.crowd if found else None,
                }
            return {
                "start_node": start,
                "goal_node": goal,
                "results": results,
                "map_version": service.graph.map_version,
                "cost_snapshot_id": service.costs.id if crowd is None else crowd.slow.id,
                "crowd_routing": crowd is not None,
            }

    def submit(self, command: CreateRequest):
        with self.lock:
            self.ensure_recovery()
            ack = self.service.create_request(command, external_execution=self.recovery is not None or bool(self.physical.vehicles))
            self.physical_dispatch.step()
            return ack

    def cancel(self, request_id: str, command_id: str, owner_id: str):
        with self.lock:
            self.ensure_recovery()
            self.service.step()
            self.physical_dispatch._step()
            ack = self.service.cancel_request(request_id, command_id, owner_id)
            self.physical_dispatch.on_cancel(request_id)
            self.checkpoint()
            return ack

    def preview_early_dropoff(self, request_id: str, owner_id: str) -> dict:
        with self.lock:
            self.ensure_recovery()
            self.service.step()
            self.physical_dispatch._step()
            if request_id in self.service.external_request_ids:
                return self.physical_dispatch.preview_early_dropoff(request_id, owner_id)
            return self.service.preview_early_dropoff(request_id, owner_id)

    def early_dropoff(self, request_id: str, command_id: str, owner_id: str):
        with self.lock:
            self.ensure_recovery()
            self.service.step()
            self.physical_dispatch._step()
            if request_id in self.service.external_request_ids:
                ack = self.physical_dispatch.early_dropoff(request_id, command_id, owner_id)
            else:
                ack = self.service.early_dropoff_request(request_id, command_id, owner_id)
            self.checkpoint()
            return ack

    def scenario(self, name):
        with self.lock:
            if self.recovery is not None:
                raise ValueError("Virtual scenarios are disabled with physical recovery")
            self.clock.read()
            self.clock.paused = True
            destinations = (
                ("hitech", "dorm_1", "dorm_2", "dorm_3", "inha_station")
                if name == "extensions"
                else ("hitech",) * 18
            )
            commands = []
            for destination in destinations:
                commands.append(
                    CreateRequest(
                        command_id=uuid4().hex,
                        owner_id="web-demo",
                        service_type="PASSENGER",
                        pickup_landmark_id="main_gate",
                        dropoff_landmark_id=destination,
                    )
                )
            self.service.create_batch(commands)
            self.clock.read()
            self.clock.speed = 10.0 if name == "extensions" else 100.0
            self.clock.paused = False
            return self.state()

    def reset(self, defaults: bool = False):
        """New run. defaults=True (PC client boot) also restores the default planner,
        dispatch policy, crowd routing and shared environment, and forgets restored requests."""
        with self.lock:
            self.ensure_recovery()
            planner = self.service.route_algorithm
            dispatch = self.service.dispatch_algorithm
            self.clock = SimulationClock(self.wall_clock)
            self.service = self.factory(clock=self.clock.read)
            self.service.route_algorithm = "astar" if defaults else planner
            if not defaults:
                self.service.dispatch_algorithm = dispatch
            self.run_id = uuid4().hex
            self.physical = UnityDriveSession(self, unity_map(self.service)["geometry_hash"])
            self.physical_dispatch = PhysicalDispatcher(self)
            self.crowd = CrowdPrior.from_service(self.service, self.root)
            self.display_pedestrians = []
            if defaults:
                self.crowd_routing = self.crowd.config.routing.enabled
                self.environment = EnvironmentClock(self.crowd.start_s, self.wall_clock)
                if self.recovery is not None:
                    self.recovery.restored_request_ids.clear()
            self.crowd.clock_source = self.environment.time_of_day_s
            self._attach_crowd_routing()
            if defaults:
                self.checkpoint()
            return self.state()
