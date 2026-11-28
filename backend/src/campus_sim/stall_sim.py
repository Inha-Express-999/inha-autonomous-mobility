"""Kinematic stand-in for the Unity vehicle used to audit drive stalls.

This is a regression/audit harness, not a vehicle model: a rear-axle bicycle
with a first-order speed response that mimics ``VehicleController``'s
proportional throttle (including a constant resistance that makes very small
speed targets fail to start, as on a gentle grade). It only feeds ego pose and
an empty protocol-5 LiDAR frame into the real ``UnityDriveSession`` so that
routing/control/map faults (not obstacles) that leave the vehicle stopped for
longer than a limit can be found and reproduced. Values are tuning assumptions.
"""
from __future__ import annotations

import argparse
import json
import math
from dataclasses import dataclass, field

from campus_sim.unity_drive import AutoMission, EgoObservation

WHEELBASE_M = 1.3
MAX_STEERING_RAD = .52
STEERING_RATE_RAD_S = math.radians(120)  # VehicleController steeringRateDegreesPerSecond.
HALF_WIDTH_M = .46
HALF_LENGTH_M = 1.55
REAR_AXLE_OFFSET_M = -.65
BODY_FRONT_M = BODY_REAR_M = .9  # Root-relative Collider extents, as the Unity client measures them.
DT_S = .1  # 10 Hz observation/command loop.
MAX_ACCEL_MPS2 = 8.  # Unity: 2x1500 N·m / 0.15 m wheel on ~1.1 t is far higher; conservative.
MAX_BRAKE_MPS2 = 6.
RESISTANCE_MPS2 = .3  # Grade/rolling stand-in; small targets must still start.
SPEED_GAIN = .5  # VehicleController speedControlGain.


@dataclass
class KinematicVehicle:
    x: float
    z: float
    heading: float
    speed: float = 0.
    steering: float = 0.
    understeer: float = 1.  # <1 turns less than commanded (tyre slip stand-in).
    resistance: float = RESISTANCE_MPS2
    delay_ticks: int = 0  # Network + main-thread actuation latency.
    pending: list = field(default_factory=list)

    def step(self, command, dt=DT_S):
        self.pending.append(command)
        if len(self.pending) <= self.delay_ticks:
            command = dict(target_speed_kmh=0., steering_angle_rad=self.steering, emergency_stop=True)
        else:
            command = self.pending.pop(0)
        target = command["target_speed_kmh"] / 3.6
        if command["emergency_stop"]:
            target = 0.
        wanted = max(-MAX_STEERING_RAD, min(MAX_STEERING_RAD, command["steering_angle_rad"]))
        change = max(-STEERING_RATE_RAD_S * dt, min(STEERING_RATE_RAD_S * dt, wanted - self.steering))
        self.steering += change
        if command["emergency_stop"] or abs(target) <= .01:
            accel = -math.copysign(min(abs(self.speed) / dt, MAX_BRAKE_MPS2), self.speed)
        else:
            direction = math.copysign(1., target)
            error = abs(target) - self.speed * direction
            if error >= 0:
                drive = MAX_ACCEL_MPS2 * min(1., error * SPEED_GAIN)
                net = max(0., drive - self.resistance) if abs(self.speed) < .02 else drive - self.resistance
                accel = direction * net
            else:
                accel = -direction * min(MAX_BRAKE_MPS2, -error * 1. * MAX_BRAKE_MPS2)
        new_speed = self.speed + accel * dt
        if self.speed * new_speed < 0 and not (abs(target) > .01 and new_speed * target > 0):
            new_speed = 0.
        self.speed = new_speed
        # Rear-axle bicycle model; root is ahead of the rear axle by -REAR_AXLE_OFFSET_M.
        rx = self.x + REAR_AXLE_OFFSET_M * math.sin(self.heading)
        rz = self.z + REAR_AXLE_OFFSET_M * math.cos(self.heading)
        rx += self.speed * math.sin(self.heading) * dt
        rz += self.speed * math.cos(self.heading) * dt
        self.heading += self.speed * math.tan(self.steering) * self.understeer / WHEELBASE_M * dt
        self.heading = math.atan2(math.sin(self.heading), math.cos(self.heading))
        self.x = rx - REAR_AXLE_OFFSET_M * math.sin(self.heading)
        self.z = rz - REAR_AXLE_OFFSET_M * math.cos(self.heading)


NOISE = dict(rng=None, position_m=0., heading_rad=0.)
OBSTACLES = []  # Static world points returned by the stand-in LiDAR (no occlusion).
BODIES = []  # Other simulated vehicles; their body outlines are LiDAR returns.


def outline(vehicle, step=.2):
    """Body rectangle perimeter (root-centred, half extents) in world X/Z."""
    points = []
    c, s = math.cos(vehicle.heading), math.sin(vehicle.heading)
    # Same Collider extents the observation reports (root relative).
    length = BODY_FRONT_M + BODY_REAR_M
    for lateral, forward in ([(-HALF_WIDTH_M + k * step, BODY_FRONT_M) for k in range(int(2 * HALF_WIDTH_M / step) + 1)] +
                             [(-HALF_WIDTH_M + k * step, -BODY_REAR_M) for k in range(int(2 * HALF_WIDTH_M / step) + 1)] +
                             [(HALF_WIDTH_M, -BODY_REAR_M + k * step) for k in range(int(length / step) + 1)] +
                             [(-HALF_WIDTH_M, -BODY_REAR_M + k * step) for k in range(int(length / step) + 1)]):
        points.append((vehicle.x + lateral * c + forward * s, vehicle.z - lateral * s + forward * c))
    return points


def lidar_hits(vehicle, max_range=15.):
    hits = []
    others = [point for body in BODIES if body is not vehicle for point in outline(body)]
    # OBSTACLES entries are (x, z) or (x, z, entity_class); "static" stands for a
    # low structure such as a kerb (protocol 5 class, smaller clearance).
    for point in [*OBSTACLES, *others]:
        x, z = point[:2]
        dx, dz = x - vehicle.x, z - vehicle.z
        if math.hypot(dx, dz) > max_range:
            continue
        h = vehicle.heading
        hits.append(dict(lateral_m=dx * math.cos(h) - dz * math.sin(h),
                         forward_m=dx * math.sin(h) + dz * math.cos(h),
                         entity_class=point[2] if len(point) > 2 else "unknown"))
    return hits


def observation(session, vehicle, tick, schema_version=5):
    rng = NOISE["rng"]
    dx = rng.gauss(0, NOISE["position_m"]) if rng else 0.
    dz = rng.gauss(0, NOISE["position_m"]) if rng else 0.
    dh = rng.gauss(0, NOISE["heading_rad"]) if rng else 0.
    return EgoObservation(
        schema_version=schema_version, run_id=session.run_id, geometry_hash=session.physical.geometry_hash,
        tick=tick, x=vehicle.x + dx, z=vehicle.z + dz, heading_rad=vehicle.heading + dh, speed_mps=vehicle.speed,
        wheelbase_m=WHEELBASE_M, max_steering_rad=MAX_STEERING_RAD, half_width_m=HALF_WIDTH_M,
        rear_axle_offset_m=REAR_AXLE_OFFSET_M, half_length_m=HALF_LENGTH_M, sensor_valid=True,
        body_front_m=BODY_FRONT_M, body_rear_m=BODY_REAR_M,
        sensor_age_s=0, obstacle_detection_enabled=True, rays=[],
        steering_angle_rad=vehicle.steering, steering_rate_rad_s=STEERING_RATE_RAD_S,
        lidar=dict(tick=tick, ray_count=2520, max_range_m=15, valid=True, hits=lidar_hits(vehicle)))


def home_pose(session, vehicle_id):
    """A right-lane pose on an edge leaving the vehicle's home node."""
    service = session.service
    physical = session.physical
    node = service.home_nodes[vehicle_id]
    for edge in sorted(service.graph.edges, key=lambda e: e.id):
        if edge.u != node or edge.id not in physical.lanes.by_edge:
            continue
        a, b = (physical.coordinates.to_unity(*p) for p in edge.polyline[:2])
        length = math.dist(a, b)
        if length < 1:
            continue
        d = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
        offset = physical.lanes.by_edge[edge.id]["right_offset_m"]
        point = (a[0] + d[1] * offset + d[0] * min(1., length / 3), a[1] - d[0] * offset + d[1] * min(1., length / 3))
        return KinematicVehicle(point[0], point[1], math.atan2(d[0], d[1]))
    raise ValueError("No lane edge leaves the home node")


@dataclass
class LegResult:
    vehicle_id: str
    stop_id: str
    outcome: str
    sim_s: float
    longest_stop_s: float
    detail: dict = field(default_factory=dict)


class Clock:
    def __init__(self):
        self.t = 0.

    def __call__(self):
        return self.t


def run_leg(session, clock, vehicle_id, token, vehicle, tick, stop_id, *, stall_limit_s=5., max_s=600.):
    physical = session.physical
    tick += 1
    physical.observation(vehicle_id, token, observation(session, vehicle, tick))
    command = AutoMission(run_id=session.run_id, command_id=f"{stop_id}-{tick}", stop_id=stop_id,
                          driving_profile="campus_lidar", cruise_speed_kmh=18)
    start = clock.t
    stopped_since = None
    longest = 0.
    worst = None
    mission_error = None
    mission_id = None
    while clock.t - start < max_s:
        live = physical.vehicles[vehicle_id]
        # Like PhysicalDispatcher: (re)start the leg only while no mission of
        # this leg is active; internal re-plans keep the same mission_id.
        if mission_id is None or live.mission_id != mission_id:
            try:
                physical.mission(vehicle_id, command.model_copy(update=dict(command_id=f"{command.command_id}-{tick}")))
                mission_id = live.mission_id
                mission_error = None
            except ValueError as error:
                mission_error = str(error)
        tick += 1
        clock.t += DT_S
        response = physical.observation(vehicle_id, token, observation(session, vehicle, tick))
        if mission_error:
            response = dict(response, reason="mission rejected: " + mission_error)
        if response["status"] == "ARRIVED" and mission_id is not None and live.mission_id == mission_id:
            return LegResult(vehicle_id, stop_id, "ARRIVED", clock.t - start, longest, worst if longest > stall_limit_s else {}), tick
        vehicle.step(response)
        if abs(vehicle.speed) < .05:
            stopped_since = clock.t if stopped_since is None else stopped_since
            duration = clock.t - stopped_since
            if duration > longest:
                longest = duration
                worst = dict(reason=response["reason"], status=response["status"],
                             x=round(vehicle.x, 2), z=round(vehicle.z, 2), heading=round(vehicle.heading, 3),
                             progress_m=round(live.progress_m, 2),
                             route_m=round(sum(math.dist(a, b) for a, b in zip(live.route_unity, live.route_unity[1:])), 2),
                             target_kmh=round(response["target_speed_kmh"], 3))
            if duration > stall_limit_s and duration > 30:
                return LegResult(vehicle_id, stop_id, "STALLED", clock.t - start, longest, worst), tick
        else:
            stopped_since = None
    return LegResult(vehicle_id, stop_id, "TIMEOUT", clock.t - start, longest, worst), tick


def tour(vehicle_id, stops, *, stall_limit_s=5., verbose=False, continue_after_failure=True, disturbance=None):
    from campus_sim.web_demo import DemoSession
    clock = Clock()
    session = DemoSession()
    session.physical.clock = clock
    token = session.physical.connect(vehicle_id)
    vehicle = home_pose(session, vehicle_id)
    for name, value in (disturbance or {}).items():
        setattr(vehicle, name, value)
    tick = 0
    results = []
    for stop_id in stops:
        result, tick = run_leg(session, clock, vehicle_id, token, vehicle, tick, stop_id, stall_limit_s=stall_limit_s)
        results.append(result)
        if verbose:
            print(json.dumps(result.__dict__, ensure_ascii=False), flush=True)
        if result.outcome != "ARRIVED":
            if not continue_after_failure:
                break
            # Abandon the leg as an operator would; keep the measured pose.
            live = session.physical.vehicles[vehicle_id]
            live.route_unity, live.route_xy, live.turn, live.status = [], [], None, "PARKED"
            vehicle.speed = 0.
    return results


def fleet_tour(assignments, *, stall_limit_s=5., max_s=1800., disturbance=None, verbose=False, start_poses=None):
    """Drive several vehicles at once; each LiDAR sees the other bodies.

    assignments: {vehicle_id: [stop_id, ...]}. Returns per-vehicle results with
    the longest standstill while a leg is active (ARRIVED dwell excluded).
    """
    from campus_sim.web_demo import DemoSession
    clock = Clock()
    session = DemoSession()
    physical = session.physical
    physical.clock = clock
    tokens, cars, queues, mission_ids = {}, {}, {}, {}
    for vehicle_id, stops in assignments.items():
        tokens[vehicle_id] = physical.connect(vehicle_id)
        cars[vehicle_id] = (start_poses or {}).get(vehicle_id) or home_pose(session, vehicle_id)
        for name, value in (disturbance or {}).items():
            setattr(cars[vehicle_id], name, value)
        queues[vehicle_id] = list(stops)
        mission_ids[vehicle_id] = None
    BODIES[:] = list(cars.values())
    tick = 1
    for vehicle_id in cars:
        physical.observation(vehicle_id, tokens[vehicle_id], observation(session, cars[vehicle_id], tick))
    stopped_since = {v: None for v in cars}
    longest = {v: (0., None) for v in cars}
    arrived = {v: [] for v in cars}
    try:
        while clock.t < max_s and any(queues.values()):
            tick += 1
            clock.t += DT_S
            responses = {}
            for vehicle_id, car in cars.items():
                live = physical.vehicles[vehicle_id]
                if queues[vehicle_id] and (mission_ids[vehicle_id] is None or live.mission_id != mission_ids[vehicle_id]):
                    stop = queues[vehicle_id][0]
                    try:
                        physical.mission(vehicle_id, AutoMission(
                            run_id=session.run_id, command_id=f"{vehicle_id}-{stop}-{tick}", stop_id=stop,
                            driving_profile="campus_lidar", cruise_speed_kmh=18))
                        mission_ids[vehicle_id] = live.mission_id
                    except ValueError:
                        pass
                response = physical.observation(vehicle_id, tokens[vehicle_id], observation(session, car, tick))
                responses[vehicle_id] = response
                if (response["status"] == "ARRIVED" and queues[vehicle_id] and mission_ids[vehicle_id] is not None
                        and live.mission_id == mission_ids[vehicle_id]):
                    arrived[vehicle_id].append((queues[vehicle_id].pop(0), round(clock.t, 1)))
                    mission_ids[vehicle_id] = None
                    stopped_since[vehicle_id] = None
                    if verbose:
                        print(vehicle_id, "arrived", arrived[vehicle_id][-1], flush=True)
            for vehicle_id, car in cars.items():
                car.step(responses[vehicle_id])
                if not queues[vehicle_id]:
                    stopped_since[vehicle_id] = None
                    continue
                if abs(car.speed) < .05:
                    stopped_since[vehicle_id] = stopped_since[vehicle_id] or clock.t
                    duration = clock.t - stopped_since[vehicle_id]
                    if duration > longest[vehicle_id][0]:
                        longest[vehicle_id] = (duration, dict(reason=responses[vehicle_id]["reason"][:120],
                                                              status=responses[vehicle_id]["status"],
                                                              x=round(car.x, 2), z=round(car.z, 2), h=round(car.heading, 2),
                                                              t=round(clock.t, 1), others={
                                                                  o: (round(c.x, 1), round(c.z, 1), round(c.heading, 2),
                                                                      responses[o]["status"], responses[o]["reason"][:50],
                                                                      len(queues[o]))
                                                                  for o, c in cars.items() if o != vehicle_id}))
                    if duration > 60:
                        queues[vehicle_id] = []  # Give up on a vehicle that is permanently stuck.
                else:
                    stopped_since[vehicle_id] = None
    finally:
        BODIES[:] = []
    return {v: dict(arrived=arrived[v], remaining=queues[v], longest_stop_s=round(longest[v][0], 1),
                    worst=longest[v][1]) for v in cars}


def main(argv=None):
    import random
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vehicle", default="V01")
    parser.add_argument("--stops", nargs="*")
    parser.add_argument("--seed", type=int)
    parser.add_argument("--stall-limit", type=float, default=5.)
    parser.add_argument("--delay-ticks", type=int, default=0)
    parser.add_argument("--understeer", type=float, default=1.)
    parser.add_argument("--resistance", type=float, default=RESISTANCE_MPS2)
    parser.add_argument("--noise-m", type=float, default=0.)
    parser.add_argument("--noise-rad", type=float, default=0.)
    args = parser.parse_args(argv)
    if args.noise_m or args.noise_rad:
        NOISE.update(rng=random.Random(args.seed or 0), position_m=args.noise_m, heading_rad=args.noise_rad)
    from campus_sim.web_demo import DemoSession
    stops = args.stops or list(DemoSession().service.stops)
    if args.seed is not None:
        random.Random(args.seed).shuffle(stops)
    if not args.stops:
        stops.append("home:" + args.vehicle)
    results = tour(args.vehicle, stops, stall_limit_s=args.stall_limit, verbose=True, disturbance=dict(
        delay_ticks=args.delay_ticks, understeer=args.understeer, resistance=args.resistance))
    bad = [r for r in results if r.outcome != "ARRIVED" or r.longest_stop_s > args.stall_limit]
    print(f"legs={len(results)} violations={len(bad)}")
    return 1 if bad else 0


if __name__ == "__main__":
    raise SystemExit(main())
