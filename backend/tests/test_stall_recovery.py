"""Regression: physical drive never stands still for 5 s for map/logic reasons.

Uses the kinematic stand-in (campus_sim.stall_sim) against the real
UnityDriveSession. It is an audit harness, not a vehicle model; results are not
Unity Physics measurements.
"""
import math
import random
import sys

import pytest

from campus_sim import stall_sim as ss
from campus_sim.lanes import is_uturn, lane_path
from campus_sim.physical_turn import uturn_spot
from campus_sim.planning import RoadGraph
from campus_sim.turnaround import TurnController, n_point_arcs, three_point_turn
from campus_sim.unity_drive import AutoMission
from campus_sim.web_demo import DemoSession

STALL_LIMIT_S = 5.


@pytest.fixture(autouse=True)
def clean_simulator():
    ss.OBSTACLES[:] = []
    ss.NOISE.update(rng=None, position_m=0., heading_rad=0.)
    yield
    ss.OBSTACLES[:] = []
    ss.NOISE.update(rng=None, position_m=0., heading_rad=0.)


def lane_successors(session, with_uturns):
    p, service = session.physical, session.service
    ego = ss.observation(session, ss.KinematicVehicle(0, 0, 0), 1)
    graph = RoadGraph(service.graph.map_version, service.graph.nodes,
                      tuple(e for e in service.graph.edges if p.lanes.feasible(e, ss.HALF_WIDTH_M)), service.graph.synthetic)
    radius = ss.WHEELBASE_M / math.tan(ss.MAX_STEERING_RAD)
    parts = {e.id: ([p.coordinates.to_unity(*q) for q in e.polyline], p.lanes.by_edge[e.id]["right_offset_m"])
             for e in graph.edges}
    successors = {}
    for edge in graph.edges:
        found = []
        for following in graph._outgoing[edge.v]:
            if following.id not in parts:
                continue
            if is_uturn(edge, following):
                if with_uturns and uturn_spot(p, ego, edge) is not None:
                    found.append(following.id)
                continue
            try:
                lane_path([parts[edge.id], parts[following.id]], radius)
                found.append(following.id)
            except ValueError:
                pass
        successors[edge.id] = found
    return graph, parts, successors


def largest_strong_component(successors):
    sys.setrecursionlimit(max(10000, sys.getrecursionlimit()))
    index, low, stack, on, best, counter = {}, {}, [], set(), set(), [0]

    def visit(v):
        nonlocal best
        index[v] = low[v] = counter[0]; counter[0] += 1
        stack.append(v); on.add(v)
        for w in successors[v]:
            if w not in index:
                visit(w); low[v] = min(low[v], low[w])
            elif w in on:
                low[v] = min(low[v], index[w])
        if low[v] == index[v]:
            component = set()
            while True:
                w = stack.pop(); on.discard(w); component.add(w)
                if w == v:
                    break
            if len(component) > len(best):
                best = component
    for v in successors:
        if v not in index:
            visit(v)
    return best


def test_checked_turnarounds_connect_the_lane_graph_and_every_stop():
    session = DemoSession()
    graph, _, successors = lane_successors(session, with_uturns=True)
    component = largest_strong_component(successors)
    # One one-way stub into a clipped map end has no way back by design.
    assert len(component) >= len(successors) - 1
    service = session.service
    targets = list(service.stop_nodes.items()) + [("home:" + v, n) for v, n in service.home_nodes.items()]
    for name, node in targets:
        incoming = [e.id for e in graph.edges if e.v == node]
        assert incoming and any(e in component for e in incoming), name


def test_lane_connector_pairs_accepted_in_search_still_build_as_a_chain():
    session = DemoSession()
    _, parts, successors = lane_successors(session, with_uturns=False)
    radius = ss.WHEELBASE_M / math.tan(ss.MAX_STEERING_RAD)
    chains = [(a, b, c) for a in successors for b in successors[a] for c in successors[b]]
    for a, b, c in random.Random(7).sample(chains, min(400, len(chains))):
        lane_path([parts[a], parts[b], parts[c]], radius)  # Must not raise.


def test_reverse_first_turn_fits_a_dead_end_with_no_room_ahead():
    arcs = three_point_turn(lane_offset_m=1.5, road_half_width_m=2.95, forward_space_m=1.25, rear_space_m=22,
                            minimum_radius_m=2.61, half_width_m=.46, half_length_m=1.55, reverse_first_m=6)
    assert arcs[0][0].direction == -1 and arcs[0][0].curvature == 0
    assert arcs[-1][-1].heading_rad == pytest.approx(-math.pi, abs=1e-6)
    with pytest.raises(ValueError):
        three_point_turn(lane_offset_m=1.5, road_half_width_m=2.95, forward_space_m=1.25, rear_space_m=22,
                         minimum_radius_m=2.61, half_width_m=.46, half_length_m=1.55)


def test_n_point_arcs_reach_heading_from_a_measured_off_plan_pose():
    arcs = n_point_arcs(x=-1.1, z=2.6, heading=-1.6, target_heading=-math.pi, road_half_width_m=2.95,
                        forward_space_m=5, rear_space_m=20, minimum_radius_m=2.6, half_width_m=.46,
                        half_length_m=1.55, first_direction=-1)
    assert arcs and abs(math.atan2(math.sin(arcs[-1][-1].heading_rad + math.pi),
                                   math.cos(arcs[-1][-1].heading_rad + math.pi))) < .06


def test_dead_end_overhang_and_localization_noise_do_not_fail_a_turn():
    # The parked body overhangs the clipped road end (forward space 1.25 m from
    # the rear axle); backing straight away from it must be allowed, and
    # centimetre jitter must not be read as drifting past the strip end.
    controller = TurnController(wheelbase_m=1.3, max_steering_rad=.52, lane_offset_m=1.5, road_half_width_m=2.95,
                                forward_space_m=1.25, rear_space_m=22, minimum_radius_m=2.61,
                                half_width_m=.46, half_length_m=1.55, reverse_first_m=6)
    for z, speed in ((0., 0.), (-.05, -.2), (-.02, -.3), (-.12, -.3)):
        command = controller.update(1.5, z, 0., speed)
        assert controller.status == "MANEUVER", command
        assert not command["emergency_stop"] and command["target_speed_kmh"] < 0


def leg(vehicle_id, stops, disturbance=None, noise=None):
    if noise:
        ss.NOISE.update(rng=random.Random(noise[0]), position_m=noise[1], heading_rad=noise[2])
    results = ss.tour(vehicle_id, stops, disturbance=disturbance)
    for result in results:
        assert result.outcome == "ARRIVED", result
        assert result.longest_stop_s < STALL_LIMIT_S, result
    return results


def test_dead_end_stops_are_left_by_turnaround_without_standstill():
    # dorm 2 is a clipped dead end; dorm 1 had no lane width before.
    leg("V01", ["dorm_2_road_candidate", "dorm_3_road_candidate", "dorm_1_road_candidate"])


def test_disturbed_vehicle_recovers_without_standstill():
    # Actuation delay, tyre-slip understeer, grade and localization noise.
    leg("V02", ["dorm_2_road_candidate", "home:V02"],
        disturbance=dict(delay_ticks=3, understeer=.8, resistance=.6), noise=(4, .05, .015))


def test_static_obstacle_on_the_route_is_avoided_by_rerouting():
    clock = ss.Clock()
    session = DemoSession()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    vehicle = ss.home_pose(session, "V01")
    physical = session.physical
    physical.observation("V01", token, ss.observation(session, vehicle, 1))
    physical.mission("V01", AutoMission(run_id=session.run_id, command_id="probe", stop_id="library_road_candidate",
                                        driving_profile="campus_lidar", cruise_speed_kmh=18))
    route, walked = physical.vehicles["V01"].route_unity, 0.
    for a, b in zip(route, route[1:]):
        if walked + math.dist(a, b) >= 60:
            ratio = (60 - walked) / math.dist(a, b)
            centre = (a[0] + ratio * (b[0] - a[0]), a[1] + ratio * (b[1] - a[1]))
            normal = ((b[1] - a[1]) / math.dist(a, b), -(b[0] - a[0]) / math.dist(a, b))
            break
        walked += math.dist(a, b)
    ss.OBSTACLES[:] = [(centre[0] + normal[0] * k * .2, centre[1] + normal[1] * k * .2) for k in range(-6, 7)]
    physical.vehicles["V01"].route_unity, physical.vehicles["V01"].status = [], "PARKED"
    result, _ = ss.run_leg(session, clock, "V01", token, vehicle, 1, "library_road_candidate", max_s=600)
    assert result.outcome == "ARRIVED" and result.longest_stop_s < STALL_LIMIT_S, result
    assert physical.vehicles["V01"].avoid_edges  # Re-routed, never drove through the returns.


def test_creep_assist_raises_a_target_that_cannot_start_the_vehicle():
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    vehicle = session.physical.vehicles["V01"]
    ego = ss.observation(session, ss.KinematicVehicle(0, 0, 0), 1)
    targets = []
    for _ in range(12):
        clock.t += .1
        response = dict(target_speed_kmh=.36, emergency_stop=False, reason="Following three-point turn")
        session.physical._creep(vehicle, ego, response, clock())
        targets.append(response["target_speed_kmh"])
    assert targets[0] == pytest.approx(.36) and targets[-1] > .36
    moving = ego.model_copy(update=dict(speed_mps=.3))
    response = dict(target_speed_kmh=.36, emergency_stop=False, reason="x")
    for _ in range(10):
        session.physical._creep(vehicle, moving, response, clock())
    assert vehicle.creep_boost_mps == 0.
    assert token


def test_route_end_reached_with_lateral_offset_arrives_instead_of_waiting():
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    vehicle = ss.home_pose(session, "V01")
    session.physical.observation("V01", token, ss.observation(session, vehicle, 1))
    session.physical.mission("V01", AutoMission(run_id=session.run_id, command_id="a", stop_id="library_road_candidate",
                                                driving_profile="campus_lidar", cruise_speed_kmh=18))
    live = session.physical.vehicles["V01"]
    end, before = live.route_unity[-1], live.route_unity[-2]
    d = ((end[0] - before[0]) / math.dist(end, before), (end[1] - before[1]) / math.dist(end, before))
    live.progress_m = sum(math.dist(a, b) for a, b in zip(live.route_unity, live.route_unity[1:])) - .3
    # 0.8 m to the side of the route end: beyond the 0.65 m goal radius.
    parked = ss.KinematicVehicle(end[0] + d[1] * .8 - d[0] * .2, end[1] - d[0] * .8 - d[1] * .2, math.atan2(d[0], d[1]))
    clock.t += .1
    response = session.physical.observation("V01", token, ss.observation(session, parked, 2))
    assert response["status"] == "ARRIVED"


def lane_pose(session, edge, along_m, lateral_extra_m=0.):
    physical = session.physical
    points = [physical.coordinates.to_unity(*q) for q in edge.polyline]
    a, b = points[0], points[1]
    length = math.dist(a, b)
    d = ((b[0] - a[0]) / length, (b[1] - a[1]) / length)
    lateral = physical.lanes.by_edge[edge.id]["right_offset_m"] + lateral_extra_m
    centre = (a[0] + d[0] * along_m, a[1] + d[1] * along_m)
    return ss.KinematicVehicle(centre[0] + d[1] * lateral, centre[1] - d[0] * lateral, math.atan2(d[0], d[1]))


def assert_fleet_done(result, assignments):
    for vehicle_id, outcome in result.items():
        assert len(outcome["arrived"]) == len(assignments[vehicle_id]), (vehicle_id, outcome)


def test_vehicles_stopped_alongside_each_other_resolve_by_one_giving_way():
    # Screenshot case: two vehicles side by side, each stopped for the other's
    # LiDAR returns. One backs off and waits; both then reach their stops.
    session = DemoSession()
    edge = next(e for e in sorted(session.service.graph.edges, key=lambda e: -e.length_m)
                if e.id in session.physical.lanes.by_edge and len(e.polyline) == 2
                and session.physical.lanes.by_edge[e.id]["mode"] == "right_hand_two_way")
    poses = {"V03": lane_pose(session, edge, 20.), "V02": lane_pose(session, edge, 20., -1.)}
    assignments = {"V03": ["library_road_candidate"], "V02": ["main_building_road_candidate"]}
    assert_fleet_done(ss.fleet_tour(assignments, start_poses=poses, max_s=600.), assignments)


def test_vehicle_arriving_behind_a_turning_vehicle_at_a_dead_end_gives_way():
    poses = {"V01": ss.KinematicVehicle(565.05, -306.24, 0.0), "V03": ss.KinematicVehicle(565.05, -330.0, 0.0)}
    assignments = {"V01": ["main_gate_road_candidate"], "V03": ["dorm_2_road_candidate"]}
    result = ss.fleet_tour(assignments, start_poses=poses, max_s=600.)
    assert_fleet_done(result, assignments)
    assert result["V01"]["longest_stop_s"] < STALL_LIMIT_S  # The turning vehicle had right of way.


def test_backing_away_from_a_return_alongside_is_allowed_but_approaching_is_not():
    from types import SimpleNamespace
    from campus_sim.physical_lidar import turn_sweep_blocked
    from campus_sim.turnaround import TurnSample
    ego = SimpleNamespace(half_width_m=.46, half_length_m=1.55)
    back = [TurnSample(0., -k * .05, 0., -1, 0.) for k in range(60)]
    turn = SimpleNamespace(controller=SimpleNamespace(arcs=[back], arc_index=0, sample_index=0), center=(0., 0.), heading=0.)
    beside = (.46 + .1, 0.)  # 0.1 m beside the body: inside the 0.8 m class margin.
    assert not turn_sweep_blocked(turn, ego, beside, .8)
    behind = (0., -1.55 - 1.)  # In the reverse path.
    assert turn_sweep_blocked(turn, ego, behind, .8)


PARKED_V01 = ss.KinematicVehicle(-41.7, -320.0, -2.52)  # V01 parked at its main-gate home.


def behind_parked_v01():
    h = -2.52
    return ss.KinematicVehicle(-39.06 - 6 * math.sin(h), -316.45 - 6 * math.cos(h), h)


def test_vehicle_passes_a_parked_fleet_vehicle_through_the_oncoming_lane():
    poses = {"V01": ss.KinematicVehicle(PARKED_V01.x, PARKED_V01.z, PARKED_V01.heading), "V02": behind_parked_v01()}
    assignments = {"V01": [], "V02": ["inha_station_road_candidate"]}  # Only road west passes V01.
    result = ss.fleet_tour(assignments, start_poses=poses, max_s=400.)
    assert_fleet_done(result, assignments)
    assert result["V02"]["longest_stop_s"] < STALL_LIMIT_S


def test_stop_occupied_by_a_parked_fleet_vehicle_is_served_from_behind():
    poses = {"V01": ss.KinematicVehicle(PARKED_V01.x, PARKED_V01.z, PARKED_V01.heading), "V02": behind_parked_v01()}
    assignments = {"V01": [], "V02": ["main_gate_road_candidate"]}
    result = ss.fleet_tour(assignments, start_poses=poses, max_s=120.)
    assert_fleet_done(result, assignments)
    assert result["V02"]["longest_stop_s"] < STALL_LIMIT_S


def test_lane_path_never_cuts_a_gently_curving_road_with_a_long_chord():
    # Unity trial: merging by direction alone turned the road to dorm 2 into a
    # 445 m chord up to 3.6 m off the lane, so the car hugged the kerb and LiDAR
    # stopped it. Every lane-line point must stay on the built route.
    from campus_sim.lanes import shift, unit
    from campus_sim.map_coordinates import projection
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    session.physical.observation("V01", token, ss.observation(session, ss.home_pose(session, "V01"), 1))
    session.physical.mission("V01", AutoMission(run_id=session.run_id, command_id="chord", stop_id="dorm_2_road_candidate",
                                                driving_profile="campus_lidar", cruise_speed_kmh=18))
    vehicle = session.physical.vehicles["V01"]
    route = vehicle.route_unity
    edges = {e.id: e for e in session.service.graph.edges}
    worst = 0.
    for edge_id in vehicle.lane_edge_ids:
        points = session.physical._edge_points(edges[edge_id])
        offset = session.physical.lanes.by_edge[edge_id]["right_offset_m"]
        for a, b in zip(points, points[1:]):
            if math.dist(a, b) < 20:
                continue  # Junction connectors legitimately leave short pieces.
            middle = shift(((a[0] + b[0]) / 2, (a[1] + b[1]) / 2), unit(a, b), offset)
            worst = max(worst, min(projection(middle, p, q)[0] for p, q in zip(route, route[1:])))
    assert worst < .1


def test_failed_recovery_backs_off_instead_of_starving_the_session():
    # Unity trial: a recovery that kept failing ran every second and held the
    # shared session lock, so all three vehicles lost control commands.
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    car = ss.home_pose(session, "V01")
    physical = session.physical
    physical.observation("V01", token, ss.observation(session, car, 1))
    physical.mission("V01", AutoMission(run_id=session.run_id, command_id="b", stop_id="library_road_candidate",
                                        driving_profile="campus_lidar", cruise_speed_kmh=18))
    calls = []
    physical._recover = lambda vehicle_id, **kwargs: calls.append(clock()) or "no plan"
    vehicle = physical.vehicles["V01"]
    vehicle.status, vehicle.recoverable, vehicle.reason = "OFF_ROUTE", True, "Outside lane/vehicle-width corridor"
    for tick in range(2, 400):  # 40 s of a vehicle that can never be re-planned.
        clock.t += .1
        physical.observation("V01", token, ss.observation(session, car, tick))
        vehicle.status, vehicle.recoverable = "OFF_ROUTE", True
    assert 3 <= len(calls) <= 7  # 1, 2, 4, 8, 16 s ... not 40 attempts.


def test_battery_reserve_sends_the_vehicle_home_to_charge_instead_of_stopping():
    # Unity all-routes run: every vehicle stopped on the road at the 15 % reserve
    # and could not even drive to its charger (OFF_ROUTE on every movement).
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V01")
    car = ss.home_pose(session, "V01")
    physical, dispatcher = session.physical, session.physical_dispatch
    physical.observation("V01", token, ss.observation(session, car, 1))
    physical.mission("V01", AutoMission(run_id=session.run_id, command_id="far", stop_id="library_road_candidate",
                                        driving_profile="campus_lidar", cruise_speed_kmh=18))
    policy = session.service.battery_policy
    session.service.batteries["V01"].remaining_wh = policy.reserve_wh + 5  # ~14 m of driving left above reserve
    statuses, tick = set(), 1
    while clock.t < 900:
        tick += 1
        clock.t += .1
        response = physical.observation("V01", token, ss.observation(session, car, tick))
        dispatcher._energy_step(clock())
        statuses.add(response["status"])
        car.step(response)
        vehicle = physical.vehicles["V01"]
        if vehicle.status == "ARRIVED" and vehicle.active_command.stop_id == "home:V01" and abs(car.speed) < .05:
            break
    assert physical.vehicles["V01"].active_command.stop_id == "home:V01"
    assert physical.vehicles["V01"].status == "ARRIVED", physical.vehicles["V01"].reason
    assert "battery" not in physical.vehicles["V01"].reason.lower() or "returning" in physical.vehicles["V01"].reason
    for _ in range(5):
        clock.t += .1
        tick += 1
        physical.observation("V01", token, ss.observation(session, car, tick))
        dispatcher._energy_step(clock())
    assert "V01" in dispatcher.charging  # Charging at home.


def test_direct_mission_is_refused_when_the_battery_cannot_return_home():
    # Unity all-routes run: V02 accepted a long leg, then ran flat 9 m short of
    # its charger. A direct mission now needs energy for Stop + home + reserve.
    session = DemoSession()
    clock = ss.Clock()
    session.physical.clock = clock
    token = session.physical.connect("V02")
    session.physical.observation("V02", token, ss.observation(session, ss.home_pose(session, "V02"), 1))
    policy = session.service.battery_policy
    far = AutoMission(run_id=session.run_id, command_id="far", stop_id="dorm_3_road_candidate",
                      driving_profile="campus_lidar", cruise_speed_kmh=18)
    session.service.batteries["V02"].remaining_wh = policy.reserve_wh + 100
    with pytest.raises(ValueError, match="WAITING_PHYSICAL_BATTERY"):
        session.physical_dispatch.mission_energy_check("V02", far)
    session.physical_dispatch.mission_energy_check("V02", far.model_copy(update=dict(stop_id="home:V02")))
    session.service.batteries["V02"].remaining_wh = policy.capacity_wh
    session.physical_dispatch.mission_energy_check("V02", far)  # Full battery: allowed.


def _line(a, b, kind, step=.05):
    count = max(1, int(math.dist(a, b) / step))
    return [(a[0] + (b[0] - a[0]) * k / count, a[1] + (b[1] - a[1]) * k / count, kind) for k in range(count + 1)]


# Returns from a Unity LiDAR frame of V03 stuck mid-turn at the dorm 3 corner:
# a 0.19 m kerb ~1 m behind the real rear bumper, other low edges, and the
# guesthouse wall 5 m ahead-right (unknown class, full clearance).
DORM3_CORNER = (_line((567.69, -375.14), (568.17, -375.72), "static") +
                _line((569.38, -376.30), (569.40, -376.45), "static") +
                _line((567.41, -373.79), (567.51, -373.83), "static") +
                _line((568.30, -371.05), (568.49, -371.15), "unknown") +
                _line((556.99, -388.67), (560.85, -375.95), "unknown", .2) +
                _line((560.85, -375.95), (553.34, -372.94), "unknown", .2))


def test_vehicle_stopped_across_a_corner_with_a_kerb_behind_turns_out():
    # Unity all-routes run: V03 stood 35 min at the dorm 3 corner. The symmetric
    # rear-axle footprint put its "rear" 1.3 m behind the real bumper, so the
    # kerb read as contact and every manoeuvre sweep was blocked; the turn-hold
    # recovery gave up at 12 m reverse, and fresh missions were refused because
    # the body was across the road strip (no realignment was tried).
    ss.OBSTACLES[:] = DORM3_CORNER
    clock = ss.Clock()
    session = DemoSession()
    session.physical.clock = clock
    token = session.physical.connect("V03")
    car = ss.KinematicVehicle(566.4733, -376.7043, -2.600667715)
    result, _ = ss.run_leg(session, clock, "V03", token, car, 1, "biryong_plaza_road_candidate", max_s=400)
    assert result.outcome == "ARRIVED" and result.longest_stop_s < STALL_LIMIT_S, result


def test_manoeuvre_sweep_uses_the_measured_body_not_the_symmetric_bound():
    from types import SimpleNamespace
    from campus_sim.physical_lidar import manoeuvre_blocked
    from campus_sim.turnaround import TurnSample
    ego = SimpleNamespace(x=0., z=0., heading_rad=0., half_width_m=.46, half_length_m=1.55, rear_axle_offset_m=-.65,
                          body_front_m=.9, body_rear_m=.9,
                          lidar=SimpleNamespace(valid=True, hits=[SimpleNamespace(lateral_m=0., forward_m=-1.9,
                                                                                  entity_class="static")]))
    forward = [TurnSample(0., .05 * k, 0., 1, 0.) for k in range(40)]
    backward = [TurnSample(0., -.05 * k, 0., -1, 0.) for k in range(40)]
    centre = (0., -.65)  # Rear axle.
    assert not manoeuvre_blocked(ego, SimpleNamespace(arcs=[forward]), centre, 0.)
    assert manoeuvre_blocked(ego, SimpleNamespace(arcs=[backward]), centre, 0.)  # 1 m to the kerb, 2 m reverse.



def _crossing_test(walk_mps, pause_s=0.):
    """A person crosses the route ahead, optionally pausing in the vehicle's lane.

    The stand-in LiDAR returns a small ring of points; the controller never
    receives the person's pose or velocity. Returns (session, result dict).
    """
    clock = ss.Clock()
    session = DemoSession()
    physical = session.physical
    physical.clock = clock
    token = physical.connect("V01")
    vehicle = ss.home_pose(session, "V01")
    tick = 1
    physical.observation("V01", token, ss.observation(session, vehicle, tick))
    command = AutoMission(run_id=session.run_id, command_id="cross", stop_id="library_road_candidate",
                          driving_profile="campus_lidar", cruise_speed_kmh=18)
    physical.mission("V01", command)
    live = physical.vehicles["V01"]
    route, walked = list(live.route_unity), 0.
    for a, b in zip(route, route[1:]):
        if walked + math.dist(a, b) >= 45:
            ratio = (45 - walked) / math.dist(a, b)
            centre = (a[0] + ratio * (b[0] - a[0]), a[1] + ratio * (b[1] - a[1]))
            normal = ((b[1] - a[1]) / math.dist(a, b), -(b[0] - a[0]) / math.dist(a, b))
            break
        walked += math.dist(a, b)
    mission_id, started_at, stopped, avoided = live.mission_id, None, 0., set()
    restarts, was_stopped, in_lane = 0, False, False
    start_offset = 2.5  # The route is the lane centre line: start on the right verge.
    while clock.t < 240:
        if started_at is None and math.dist((vehicle.x, vehicle.z), centre) <= 20:
            started_at = clock.t  # Steps off the verge when the vehicle approaches.
        if started_at is not None:
            # Walk to the lane centre, stand there for pause_s, then cross both lanes.
            walking = clock.t - started_at
            to_centre = start_offset / walk_mps
            if walking > to_centre:
                walking = to_centre + max(0., walking - to_centre - pause_s)
            offset = start_offset - walk_mps * walking
            body = (centre[0] + normal[0] * offset, centre[1] + normal[1] * offset)
            in_lane = abs(offset) < 1.5
            ss.OBSTACLES[:] = [] if offset < -6 else [
                (body[0] + .25 * math.cos(k), body[1] + .25 * math.sin(k)) for k in range(6)]
        tick += 1
        clock.t += ss.DT_S
        response = physical.observation("V01", token, ss.observation(session, vehicle, tick))
        avoided |= set(live.avoid_edges)
        if response["status"] == "ARRIVED":
            return session, dict(arrived=True, mission_kept=live.mission_id == mission_id,
                                 avoided=avoided, stopped_s=stopped, met=started_at is not None,
                                 restarts=restarts)
        vehicle.step(response)
        if started_at is not None and abs(vehicle.speed) < .05 and ss.OBSTACLES:
            stopped += ss.DT_S
        # Stop-and-go toward a person still in the lane ahead (creeping up to them).
        restarts += was_stopped and abs(vehicle.speed) >= .05 and in_lane and math.dist((vehicle.x, vehicle.z), centre) > 2
        was_stopped = abs(vehicle.speed) < .05
    return session, dict(arrived=False, avoided=avoided, stopped_s=stopped, met=started_at is not None)


def test_crossing_pedestrian_is_waited_for_not_rerouted_around():
    # Pausing 4 s in the lane outlasts the 3 s static-blockage re-route; the vehicle
    # must stop, wait and continue on the same road (no avoided edge, no turnaround).
    _, result = _crossing_test(1.3, pause_s=4.)
    assert result["met"] and result["arrived"] and result["mission_kept"], result
    assert result["stopped_s"] > 3., result
    assert not result["avoided"], result
    assert result["restarts"] == 0, result  # Waits in place; no creeping up to the person.


def test_plain_crossing_is_passed_after_it_clears():
    _, result = _crossing_test(1.3)
    assert result["met"] and result["arrived"] and not result["avoided"], result


def test_slow_crossing_is_waited_out_without_creeping():
    _, result = _crossing_test(.6)
    assert result["arrived"] and not result["avoided"] and result["restarts"] == 0, result


def test_obstacle_that_stops_moving_is_still_rerouted_around():
    # A blocker that stays put long after it moved is treated as a blockage again.
    session, result = _crossing_test(1.3, pause_s=200.)
    assert result["avoided"], result
