import json
import math

import pytest
from pydantic import ValidationError

from campus_sim.lanes import LaneProfiles, lane_path
from campus_sim.unity_drive import AutoMission, EgoObservation
from campus_sim.web_demo import DemoSession


@pytest.mark.parametrize("algorithm", ["astar", "dijkstra"])
def test_selected_planner_reaches_physics_lane_search_and_exports_unity_route(monkeypatch, algorithm):
    import campus_sim.unity_drive as drive
    from campus_sim.web_demo import DemoControl

    calls = []
    original = drive.directed_lane_route
    def search(*args, **kwargs):
        calls.append(kwargs["algorithm"])
        return original(*args, **kwargs)
    monkeypatch.setattr(drive, "directed_lane_route", search)
    session = DemoSession()
    session.control(DemoControl(planner=algorithm))
    physical = session.physical
    token = physical.connect("V01")
    physical.observation("V01", token, lane_ego(session))
    physical.mission("V01", AutoMission(run_id=session.run_id, command_id="selected-planner",
                                       stop_id="main_building_road_candidate"))
    assert calls and set(calls) == {algorithm}
    vehicle = physical.vehicles["V01"]
    exported = session.state()["vehicles"][0]
    assert exported["mission_id"] == vehicle.mission_id
    assert [(p["x"], p["z"]) for p in exported["route_unity"]] == vehicle.route_unity
    mission, route = vehicle.mission_id, list(vehicle.route_unity)
    session.physical_dispatch.estimates[("V01", "old")] = object()
    session.control(DemoControl(planner="dijkstra" if algorithm == "astar" else "astar"))
    assert not session.physical_dispatch.estimates
    assert vehicle.mission_id == mission and vehicle.route_unity == route


def test_dijkstra_lane_search_does_not_use_astar_heuristic(monkeypatch):
    from campus_sim.lanes import directed_lane_route
    from campus_sim.planning import AStarPlanner, RoadGraph

    session = DemoSession()
    source = session.service.graph
    graph = RoadGraph(source.map_version, source.nodes,
                      tuple(e for e in source.edges if e.id in session.physical.lanes.by_edge))
    incoming = next(e for e in graph.edges if e.id in session.physical.lanes.by_edge)
    def forbidden(*args):
        raise AssertionError("Dijkstra must not calculate an A* heuristic")
    monkeypatch.setattr(AStarPlanner, "heuristic_scale", forbidden)
    result = directed_lane_route(graph, session.service.costs, incoming, incoming.v,
        session.physical.lanes, session.physical.coordinates, 2.25, algorithm="dijkstra")
    assert result == []


def lane_ego(session, tick=1, **changes):
    values = dict(schema_version=2, run_id=session.run_id, geometry_hash=session.physical.geometry_hash,
                  tick=tick, x=70.0667, z=-159.6858, heading_rad=math.radians(-60), speed_mps=0,
                  wheelbase_m=1.3, max_steering_rad=math.radians(30), half_width_m=.4,
                  sensor_valid=True, sensor_age_s=0,
                  rays=[dict(range_m=20, bearing_rad=math.radians(a)) for a in (-20, -12, -6, 0, 6, 12, 20)])
    values.update(changes)
    return EgoObservation(**values)


def test_opposing_directions_use_opposite_right_lanes():
    north = lane_path([([(0, 0), (0, 20)], 1.75)], 2.25)
    south = lane_path([([(0, 20), (0, 0)], 1.75)], 2.25)
    assert north == [(1.75, 0), (1.75, 20)]
    assert south == [(-1.75, 20), (-1.75, 0)]


@pytest.mark.parametrize("end", [(20, 20), (-20, 20)])
def test_intersection_connector_has_continuous_tangents_and_turn_radius(end):
    path = lane_path([([(0, 0), (0, 20)], 1.75), ([(0, 20), end], 1.75)], 2.25)
    assert len(path) > 15
    maximum = 0
    for a, b, c in zip(path, path[1:], path[2:]):
        denominator = math.dist(a, b) * math.dist(b, c) * math.dist(a, c)
        if denominator > 1e-6:
            cross = abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]))
            maximum = max(maximum, 2 * cross / denominator)
    assert maximum <= 1 / 2.25
    assert all(math.isfinite(x) for p in path for x in p)


def test_short_corners_and_uturns_are_rejected():
    with pytest.raises(ValueError):
        lane_path([([(0, 0), (0, 2)], 1.75), ([(0, 2), (2, 2)], 1.75)], 2.25)
    with pytest.raises(ValueError):
        lane_path([([(0, 0), (0, 20)], 1.75), ([(0, 20), (0, 0)], 1.75)], 2.25)


def test_gentle_turn_offset_transition_stays_within_turn_radius():
    # V03 parking exit pattern: +4.8 deg bend with 1.75 m -> 0.0 m lane offset change.
    angle = math.radians(4.8)
    second_end = (20 + 20 * math.cos(angle), 20 * math.sin(angle))
    path = lane_path([([(0, 0), (20, 0)], 1.75), ([(20, 0), second_end], 0.0)], 2.25)
    maximum = 0.0
    for a, b, c in zip(path, path[1:], path[2:]):
        denominator = math.dist(a, b) * math.dist(b, c) * math.dist(a, c)
        if denominator > 1e-6:
            cross = abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]))
            maximum = max(maximum, 2 * cross / denominator)
    assert maximum <= 1 / 2.25
    # Short adjacent segment must still remain feasible instead of raising ValueError.
    short_angle = math.radians(22.9)
    short_end = (20 + 4.6 * math.cos(short_angle), 4.6 * math.sin(short_angle))
    short_path = lane_path([([(0, 0), (20, 0)], 1.75), ([(20, 0), short_end], 0.0)], 2.25)
    assert len(short_path) > 10


def test_authored_width_hash_and_lane_goal_are_explicit_and_legacy_protocol_is_preserved():
    session = DemoSession()
    profile = session.physical.lanes.by_edge[("osm:4741759508", "split:481241692:0:0:0.389486496264", "481241692:0:0:1:r")]
    assert profile["authored_road_width_m"] == 7
    assert profile["lane_width_m"] == 3.5 and profile["right_offset_m"] == 1.75
    assert profile["verification"] == "synthetic_authored_width_not_surveyed"
    path = session.root / "maps/inha_osm_runtime/lane_profiles.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    data["profiles"][0]["right_offset_m"] += 1
    with pytest.raises(ValueError):
        LaneProfiles(data, session.physical.geometry_hash)
    token = session.physical.connect("V01")
    session.physical.observation("V01", token, lane_ego(session))
    receipt = session.physical.mission("V01", AutoMission(
        run_id=session.run_id, command_id="lane-test", stop_id="main_building_road_candidate"))
    centre = session.physical.coordinates.to_unity(*session.service.graph.nodes[session.service.stop_nodes["main_building_road_candidate"]])
    assert math.dist((receipt["goal_unity"]["x"], receipt["goal_unity"]["z"]), centre) == pytest.approx(1.75)
    assert receipt["lane_ids"] and receipt["lane_model"] == "right_hand_authored_simulation"
    command = session.physical.observation("V01", token, lane_ego(session, tick=2))
    assert command["schema_version"] == 2 and command["steering_angle_rad"] > 0
    assert command["lane_profile_hash"] == session.physical.lanes.hash
    outside = session.physical.observation("V01", token, lane_ego(session, tick=3, x=80, z=-150))
    assert outside["emergency_stop"] and outside["status"] == "OFF_ROUTE"
    assert outside["lane_error_m"] > .9


def test_lane_protocol_requires_measured_width_and_owner_cannot_switch_protocol():
    session = DemoSession()
    with pytest.raises(ValidationError):
        lane_ego(session, half_width_m=None)
    token = session.physical.connect("V01")
    session.physical.observation("V01", token, lane_ego(session))
    with pytest.raises(ValueError):
        session.physical.observation("V01", token, lane_ego(session, tick=2, schema_version=1))


def test_unknown_road_width_and_oversize_vehicle_are_excluded_instead_of_penalized():
    session = DemoSession()
    profiles = session.physical.lanes
    missing = [e for e in session.service.graph.edges if e.id not in profiles.by_edge]
    # The dorm 1 way now takes its width from the restored extension export
    # (fallback source only); an edge without any authored width stays excluded.
    assert not missing
    dorm = [e for e in session.service.graph.edges if e.key.startswith("1390060991:")]
    assert dorm and all(profiles.by_edge[e.id]["width_source"] == "Assets/CampusSim/Data/road_extensions.json" for e in dorm)
    removed = profiles.by_edge.pop(dorm[0].id)
    assert not profiles.feasible(dorm[0], .4)
    profiles.by_edge[dorm[0].id] = removed
    current = next(e for e in session.service.graph.edges if e.key == "481241692:0:0:1:r")
    assert profiles.feasible(current, .4) and not profiles.feasible(current, 2)
    token = session.physical.connect("V01")
    session.physical.observation("V01", token, lane_ego(session, half_width_m=2))
    with pytest.raises(ValueError):
        session.physical.mission("V01", AutoMission(run_id=session.run_id, command_id="oversize", stop_id="main_building_road_candidate"))
