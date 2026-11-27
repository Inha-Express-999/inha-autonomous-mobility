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
