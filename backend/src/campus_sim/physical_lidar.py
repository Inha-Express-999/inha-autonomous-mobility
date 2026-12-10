"""PC LiDAR trial: continuous sensor-only braking; RRT remains a non-executable candidate.

Protocol 6 sends a raw range image; obstacle returns come only from the
geometry-only ground segmentation in ``lidar_ground`` (no labels or tags).
Protocol 5 hits were already ground-filtered/labelled in Unity and remain
accepted for compatibility.

Assumptions (not measured guarantees): 2 m/s² braking, .3 s reaction,
.5 m margin, 18 km/h ceiling in clear/dry conditions. Synthetic weather/road
presets shorten the observed range and braking deceleration (week8 policy).
Unknown/dynamic returns close to the path receive extra clearance; neither target transforms nor actual velocities enter.
"""
from dataclasses import dataclass
from math import cos, sin, hypot, sqrt

from campus_sim.lidar_ground import segment_scan
from campus_sim.map_coordinates import projection
from campus_sim.safety import crossing_ttc, stopping_distance


@dataclass(frozen=True)
class LidarDecision:
    stop: bool
    reason: str
    speed_cap_mps: float = 0.
    blocking_points: tuple[tuple[float, float], ...] = ()
    # Tall returns (world x, z) inside the forward sweep / route corridor ahead.
    corridor_points: tuple[tuple[float, float], ...] = ()


# Assumption: a return lower than this above the local ground cannot be a
# standing person or a vehicle body (kerbs, wheel stops). Geometry only.
LOW_STRUCTURE_HEIGHT_M = .4


# Moving-obstacle handling (simulation tuning, not measured): a corridor return
# that shifted more than BLOCKER_MOVED_M against the scan ~1 s earlier marks the
# blocker as moving. While the route corridor stays occupied after that (a person
# may pause mid-crossing) the vehicle waits for the route to clear: no stop-and-go
# creeping toward the person and no re-route, for at most MOVING_WAIT_MAX_S. A
# blocker still there after that is handled as a static blockage (re-route).
BLOCKER_MOVED_M = .35
BLOCKER_HISTORY_S = 1.5
MOVING_WAIT_MAX_S = 20.
# Free route distance ahead of the bumper required to resume after a moving blocker.
MOVING_RESUME_CLEARANCE_M = 6.


def track_blocker_motion(vehicle, points, now):
    """Record route-corridor returns; mark the blocker moving when they shifted.

    World positions come from the vehicle's own localization and LiDAR returns
    only (no tags, transforms or velocities). A static obstacle keeps its returns
    in place; a crossing person's returns move away from where they were.
    """
    history = vehicle.blocker_history
    history.append((now, tuple(points)))
    while history and now - history[0][0] > BLOCKER_HISTORY_S:
        history.pop(0)
    if not points:
        vehicle.moving_wait_since = None
        return
    earlier = next((sample for sample in history if now - sample[0] >= .8 and sample[1]), None)
    if earlier is not None:
        old = earlier[1]
        moved = sum(1 for p in points if min(hypot(p[0]-q[0], p[1]-q[1]) for q in old) > BLOCKER_MOVED_M)
        if moved >= max(1, .3 * len(points)):
            vehicle.moving_blocker_at = now
            vehicle.moving_wait_since = vehicle.moving_wait_since or now


def waiting_for_moving_blocker(vehicle, now):
    """Whether a blocker seen moving still holds the route corridor and is waited out."""
    since = getattr(vehicle, "moving_wait_since", None)
    return since is not None and now - since < MOVING_WAIT_MAX_S


def clearance_margin(hit):
    height = getattr(hit, "height_m", None)
    if height is not None:
        return .2 if height < LOW_STRUCTURE_HEIGHT_M else .8
    return .2 if hit.entity_class == "static" else .8


# Body-to-return gap below which a planned manoeuvre never moves (any class).
CONTACT_MARGIN_M = .2


def turn_sweep_blocked(turn, ego, world, margin):
    """Whether the remaining swept body of the current manoeuvre arc meets a return.

    ``margin`` (class clearance, at least CONTACT_MARGIN_M) applies to motion
    that brings the body closer to the return. A manoeuvre may still move
    parallel to or away from a return already inside that margin (e.g. backing
    away from a vehicle alongside), never into contact. Returns None when the turn exposes no
    planned arcs (caller stays conservative).
    """
    controller = getattr(turn, "controller", None)
    center, heading = getattr(turn, "center", None), getattr(turn, "heading", None)
    arcs = getattr(controller, "arcs", None)
    if center is None or heading is None or not arcs:
        return None
    index = getattr(controller, "arc_index", 0)
    if index >= len(arcs):
        return False
    dx, dz = world[0] - center[0], world[1] - center[1]
    px, pz = dx*cos(heading) - dz*sin(heading), dx*sin(heading) + dz*cos(heading)
    # Samples are rear-axle poses. Use the measured Collider extents (root
    # relative) when the client sends them: the symmetric half_length bound
    # puts the "rear" 1.3 m behind the real bumper, so a kerb just behind the
    # car read as contact and no motion at all was admitted.
    front = rear = ego.half_length_m
    if getattr(ego, "body_front_m", None) is not None and getattr(ego, "body_rear_m", None) is not None:
        front, rear = ego.body_front_m - ego.rear_axle_offset_m, ego.body_rear_m + ego.rear_axle_offset_m
    reach = hypot(ego.half_width_m + margin, max(front, rear) + margin)
    current = None
    for sample in arcs[index][max(0, getattr(controller, "sample_index", 0) - 2):]:
        rx, rz = px - sample.x, pz - sample.z
        if current is not None and (abs(rx) > reach or abs(rz) > reach):
            continue
        c, s_ = cos(sample.heading_rad), sin(sample.heading_rad)
        along = rx*s_ + rz*c
        gap = max(abs(rx*c - rz*s_) - ego.half_width_m, along - front, -along - rear)
        if current is None:
            current = gap
        if gap <= .02 or (gap <= max(margin, CONTACT_MARGIN_M) and gap < current - .02):
            return True
    return False


def manoeuvre_blocked(ego, controller, center, heading):
    """Whether a planned manoeuvre's swept body meets a return in the latest scan.

    Applied before adopting a turn, realignment or reverse-out so recovery
    picks a manoeuvre the vehicle's own LiDAR already shows as free (e.g.
    forward-first when a kerb is right behind the bumper) instead of one that
    the running sweep check would stop at once. Every arc is checked with the
    same rule as ``turn_sweep_blocked``. No frame (or an invalid one) blocks
    nothing here; the running check still stops the vehicle.
    """
    frame = getattr(ego, "lidar", None)
    arcs = getattr(controller, "arcs", None)
    if frame is None or not getattr(frame, "valid", False) or not arcs:
        return False
    from types import SimpleNamespace
    hits = obstacle_hits(frame)
    for index in range(len(arcs)):
        probe = SimpleNamespace(controller=SimpleNamespace(arcs=arcs, arc_index=index, sample_index=0),
                                center=center, heading=heading)
        for hit in hits:
            x, y = hit.lateral_m, hit.forward_m
            world = (ego.x + x*cos(ego.heading_rad) + y*sin(ego.heading_rad),
                     ego.z - x*sin(ego.heading_rad) + y*cos(ego.heading_rad))
            if turn_sweep_blocked(probe, ego, world, clearance_margin(hit)):
                return True
    return False


def obstacle_hits(frame):
    """Obstacle returns in the ego frame (lateral_m, forward_m, entity_class)."""
    if hasattr(frame, "ranges_mm"):
        return segment_scan(frame).obstacles
    return frame.hits


def evaluate_lidar(vehicle_id, vehicle, ego, now, *, track_blockers=False):
    frame = ego.lidar
    if frame is None or not frame.valid or frame.tick != ego.tick:
        vehicle.lidar_blocked = True
        vehicle.lidar_clear_frames = 0
        return LidarDecision(True, "LiDAR invalid/incomplete observation")
    # Synthetic assumptions, not measured braking guarantees.
    weather_range = {"clear": 15., "rain": 12., "snow": 8., "fog": 6.}[frame.weather]
    deceleration = {"dry": 2., "wet": 1.2, "snow": .6, "ice": 0., "unknown": 0.}[frame.road_condition]
    deceleration = min(deceleration, {"clear": 2., "rain": 1.2, "snow": .6, "fog": 2.}[frame.weather])
    if not frame.observation_complete or deceleration <= 0:
        vehicle.lidar_blocked = True
        vehicle.lidar_clear_frames = 0
        return LidarDecision(True, "LiDAR incomplete weather observation or unsupported road condition")
    environment = (frame.weather, frame.road_condition, frame.max_range_m)
    if vehicle.lidar_environment is not None and vehicle.lidar_environment != environment:
        vehicle.lidar_blocked = True
        vehicle.lidar_clear_frames = 0
    vehicle.lidar_environment = environment
    effective_range = min(frame.max_range_m, weather_range)
    reaction_time = .3 if frame.weather == "clear" and frame.road_condition == "dry" else .5
    margin = .5 if reaction_time == .3 else 1.
    hits = obstacle_hits(frame)
    speed = abs(ego.speed_mps)
    body_front = ego.rear_axle_offset_m + ego.half_length_m
    body_rear = ego.half_length_m - ego.rear_axle_offset_m
    stopping = stopping_distance(speed, reaction_time, deceleration, margin)
    clearance = max(0., effective_range - max(body_front, body_rear))
    risk = False
    blocking_points = []
    corridor_points = []
    upcoming = []
    walked = 0.
    for a, b in zip(vehicle.route_unity, vehicle.route_unity[1:]):
        length = hypot(b[0]-a[0], b[1]-a[1])
        if walked > vehicle.progress_m + effective_range + max(body_front, body_rear):
            break
        if walked + length >= vehicle.progress_m - .5:
            upcoming.append((a,b,walked,length))
        walked += length
    # With a route ahead, the vehicle follows the route, not its momentary heading:
    # a straight sweep only holds over the reaction distance, after which the
    # corridor along the route (widened by the measured lane error) decides. On a
    # junction turn this keeps the outside kerb from reading as "straight ahead".
    follows_route = vehicle.turn is None and bool(upcoming)
    reaction = max(.5, speed * reaction_time)
    route_horizon = max(stopping, 2. * speed)  # Same 2 s horizon as the straight TTC.
    lane_error = min(.5, max(0., getattr(vehicle, "lane_error_m", 0.) or 0.))
    # Check the measured vehicle envelope before lane/turn control. During a turn
    # the remaining swept body of the planned arc is checked in every direction
    # (forward and reverse); a turn without arc geometry keeps the radius check.
    for hit in hits:
        x, y = hit.lateral_m, hit.forward_m
        kind_margin = clearance_margin(hit)
        width = ego.half_width_m + kind_margin
        front_distance = y - body_front
        rear_distance = -y - body_rear
        near_body = abs(x) <= width and -body_rear - .5 <= y <= body_front + .5
        if vehicle.turn is not None and getattr(getattr(vehicle.turn, "controller", None), "arcs", None):
            near_body = False  # The planned manoeuvre's swept-body check decides (below).
        world = (ego.x + x*cos(ego.heading_rad) + y*sin(ego.heading_rad),
                 ego.z - x*sin(ego.heading_rad) + y*cos(ego.heading_rad))
        turn_risk = False
        swept = None
        if vehicle.turn is not None:
            swept = turn_sweep_blocked(vehicle.turn, ego, world, kind_margin)
            turn_risk = (hypot(x, y) <= max(body_front, body_rear) + stopping + kind_margin) if swept is None else swept
        in_forward_sweep = abs(x) <= width and y >= 0 and (not follows_route or front_distance <= reaction)
        in_reverse_sweep = abs(x) <= width and y < 0 and ego.speed_mps < -.01
        distance = front_distance if in_forward_sweep else rear_distance
        # A straight constant-relative-velocity TTC is an advisory lower-level check.
        # Dynamic motion is unknown; the expanded envelope never claims prediction.
        ttc = crossing_ttc((x, y), (0., -ego.speed_mps), max(body_front, body_rear) + kind_margin)             if not follows_route or not in_forward_sweep else float("inf")
        if swept is not None:
            # A planned turn arc is checked by its whole swept body (every
            # direction, with margin); the isotropic keep-out would forbid
            # backing away from a return just ahead of the bumper.
            ttc = float("inf")
        if swept is not None:
            # A planned manoeuvre (turn, realignment, back-off) is judged by its
            # own swept body; straight forward/reverse sweeps do not describe it.
            in_forward_sweep = in_reverse_sweep = False
        if near_body or turn_risk or ((in_forward_sweep or in_reverse_sweep) and (distance <= stopping or ttc <= 2.)):
            risk = True
            if not track_blockers:
                break
            if kind_margin > .2:
                blocking_points.append(world)
                if y >= 0:
                    corridor_points.append(world)
            continue
        if in_forward_sweep or in_reverse_sweep:
            clearance = min(clearance, max(0., distance))
            if in_forward_sweep and kind_margin > .2:
                corridor_points.append(world)
        # Also check the upcoming curved route, using the original route corridor.
        # While turning, the onward route starts at the post-turn pose; its
        # first metres are covered by the swept turn check instead.
        route_risk = False
        for a, b, walked, length in (() if vehicle.turn is not None else upcoming):
            error, ratio, _ = projection(world, a, b)
            ahead = walked + ratio*length - vehicle.progress_m
            if 0 <= ahead <= effective_range and error <= width + lane_error:
                clearance = min(clearance, max(0., ahead - body_front))
                if kind_margin > .2:
                    corridor_points.append(world)
                # Keep the straight TTC's standstill keep-out (body radius + margin)
                # so a stopped vehicle never creeps toward a return on its route.
                if hypot(x, y) <= max(body_front, body_rear) + kind_margin or ahead - body_front <= route_horizon:
                    route_risk = True
                    break
        if route_risk:
            risk = True
            if not track_blockers:
                break
            if kind_margin > .2:
                blocking_points.append(world)
    if risk:
        vehicle.lidar_blocked = True
        vehicle.lidar_clear_frames = 0
        if now - vehicle.lidar_rrt_at_s >= 1. and speed < .1:
            vehicle.lidar_rrt_at_s = now
            vehicle.lidar_rrt_status = rrt_candidate(vehicle_id, vehicle, ego, hits)
        return LidarDecision(True, "LiDAR TTC/stopping-distance risk; brake before RRT / " + vehicle.lidar_rrt_status,
                             blocking_points=tuple(blocking_points), corridor_points=tuple(corridor_points))
    corridor = tuple(corridor_points)
    if vehicle.lidar_blocked:
        # After a moving blocker (e.g. a crossing person) the route must be clear for
        # a few metres, not just past the bumper: no stop-and-go creeping toward it.
        moving = waiting_for_moving_blocker(vehicle, now)
        resume = min(MOVING_RESUME_CLEARANCE_M, max(1., effective_range - body_front - 1.)) if moving else 1.
        vehicle.lidar_clear_frames = vehicle.lidar_clear_frames + 1 if clearance > resume else 0
        if vehicle.lidar_clear_frames < 5:
            return LidarDecision(True, "LiDAR waiting for moving obstacle to clear the route" if moving and clearance <= resume
                                 else "LiDAR waiting for five clear scans", corridor_points=corridor)
        vehicle.lidar_blocked = False
        vehicle.lidar_rrt_status = "NOT_REQUESTED"
    # Even a clear 15 m scan cannot authorize the previous 40 km/h setting.
    # Conservative available-distance bound includes reaction time and body offset.
    available = max(0., clearance - margin)
    ar = deceleration * reaction_time
    cap = max(0., -ar + sqrt(ar * ar + 2 * deceleration * available))
    return LidarDecision(False, f"LiDAR observed corridor clear / {frame.weather} / {frame.road_condition}", min(5., cap),
                         corridor_points=corridor)


def rrt_candidate(vehicle_id, vehicle, ego, hits):
    """Never authorize control from unobserved space or a geometric RRT path."""
    if not hits or any(h.entity_class != "static" for h in hits):
        return "WAIT_DYNAMIC_VALIDATION"
    # Lane width alone cannot establish a convex corridor at curves/junctions.
    # Only a straight, aligned, bounded segment may be submitted to static RRT.
    width = vehicle.lane_width_m
    if width is None:
        return "WAIT_VALIDATED_CORRIDOR"
    from campus_sim.local_planning import ConvexCorridor, plan_rrt
    from campus_sim.sensors import Detection, SensorObservation, ObservationContext
    forward = (sin(ego.heading_rad), cos(ego.heading_rad))
    segment = next(((a,b) for a,b in zip(vehicle.route_unity, vehicle.route_unity[1:])
                    if projection((ego.x,ego.z),a,b)[0] < .2 and
                    hypot(b[0]-a[0],b[1]-a[1]) >= 10 and
                    ((b[0]-a[0])*forward[0]+(b[1]-a[1])*forward[1]) / hypot(b[0]-a[0],b[1]-a[1]) > .999), None)
    if segment is None:
        return "WAIT_VALIDATED_CORRIDOR"
    # Experimental corridor is a planning preview only, not a drivable authorization.
    radius = max(ego.half_width_m, ego.half_length_m)
    corridor = ConvexCorridor(((-width/2,-3.),(width/2,-3.),(width/2,12.),(-width/2,12.)))
    detections = tuple(Detection(position_m=(h.lateral_m,h.forward_m),
        range_m=hypot(h.lateral_m,h.forward_m),radius_m=.2,entity_class="static") for h in hits)
    frame = SensorObservation(vehicle_id=vehicle_id,sensor_id="pc-lidar",sensor_type="LIDAR",
        observed_tick=ego.tick,pose_version=ego.tick,valid=True,detections=detections)
    context = ObservationContext(vehicle_id=vehicle_id,sensors={"pc-lidar":"LIDAR"},
        required_sensor_ids=frozenset({"pc-lidar"}),current_tick=ego.tick,pose_version=ego.tick,tick_duration_s=.1)
    result = plan_rrt((0.,0.),(0.,8.),corridor,(frame,),context,ego_radius_m=radius,
        max_iterations=200,budget_s=.01,seed=ego.tick)
    return result.status + "_NON_EXECUTABLE"
