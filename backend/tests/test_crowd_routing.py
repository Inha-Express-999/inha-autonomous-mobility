"""Crowd prior applied to global route cost (AGENTS §6 crowd_penalty_s, §8 detour rule)."""

import json
import math
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from campus_sim.api import create_app
from campus_sim.crowd import CrowdPrior, CrowdPriorConfig
from campus_sim.crowd_routing import plan_with_crowd
from campus_sim.domain import CreateRequest
from campus_sim.planning import AStarPlanner, CostSnapshot, DijkstraPlanner, RoadEdge, RoadGraph
from campus_sim.virtual_runtime import plan_round_trip
from campus_sim.web_demo import DemoControl, DemoPlan, DemoSession

ROOT = Path(__file__).resolve().parents[2]
SPEED = 8.0


def detour_graph(detour_y):
    """a-b-c straight (b = plaza) and a-e-f-c detour at height ``detour_y``."""
    nodes = {
        "a": (0.0, 0.0),
        "b": (100.0, 0.0),
        "c": (200.0, 0.0),
        "e": (0.0, detour_y),
        "f": (200.0, detour_y),
    }
    edges = []
    for u, v in (("a", "b"), ("b", "c"), ("a", "e"), ("e", "f"), ("f", "c")):
        length = abs(nodes[u][0] - nodes[v][0]) + abs(nodes[u][1] - nodes[v][1])
        for s, t, d in ((u, v, "f"), (v, u, "r")):
            edges.append(RoadEdge(s, t, f"{u}{v}:{d}", (nodes[s], nodes[t]), length, SPEED))
    return RoadGraph("crowd-routing-test", nodes, tuple(edges))


def prior(graph, **zone_changes):
    data = json.loads((ROOT / "configs/crowd_prior.json").read_text(encoding="utf-8"))
    data["zones"] = [
        {
            "id": "plaza",
            "name": "plaza",
            "anchor_landmark_id": "plaza_landmark",
            "radius_m": 30,
            "usable_area_m2": 900,
            "base_rate_pps": 0.0,
            "peak_rate_pps": 0.0,
            "multiplier": 1.0,
            "mean_dwell_s": 180,
            "avoid_during_window": True,
        }
        | zone_changes
    ]
    config = CrowdPriorConfig.model_validate(data)
    return CrowdPrior(config, graph, {"plaza_landmark": graph.nodes["b"]})


def at(crowd, clock):
    crowd.set_time_of_day(0.0, clock)
    return 0.0


def view_for(graph, crowd, clock):
    return crowd.routing_view(at(crowd, clock), CostSnapshot.travel_time(graph))


def test_repository_routing_policy_is_present_and_synthetic():
    config = CrowdPriorConfig.load(ROOT / "configs/crowd_prior.json")
    assert config.schema_version == 2
    assert config.routing.enabled
    assert config.routing.detour_extra_s == 90 and config.routing.detour_ratio == 0.3


def test_normal_time_keeps_free_flow_costs_and_route():
    graph = detour_graph(40)
    crowd = prior(graph)
    view = view_for(graph, crowd, "08:00")
    assert not view.avoid_edges and not view.caution_edges
    assert dict(view.slow.costs_s) == dict(view.base.costs_s)
    route = plan_with_crowd(AStarPlanner(), graph, "a", "c", view)
    assert [e[0] for e in route.edge_ids] == ["a", "b"]
    assert route.crowd["reason"] is None


def test_avoid_takes_detour_within_allowed_extra_time():
    graph = detour_graph(40)  # detour +80 m = +10 s at 8 m/s, below 90 s allowance
    crowd = prior(graph)
    view = view_for(graph, crowd, "08:55")  # congestion window -> AVOID
    assert view.avoid_edges
    route = plan_with_crowd(AStarPlanner(), graph, "a", "c", view)
    assert [e[0] for e in route.edge_ids] == ["a", "e", "f"]
    assert route.crowd["reason"] == "CROWD_AVOIDANCE"
    assert route.crowd["avoided_zones"] == ["plaza"]
    assert route.crowd["avoid_edge_count"] == 0
    assert route.cost_s == pytest.approx(280 / SPEED)


def test_avoid_excludes_zone_when_through_route_is_still_cheaper():
    graph = detour_graph(100)  # detour 50 s vs slowed through ~41.5 s: +8.5 s <= 90 s
    crowd = prior(graph)
    view = view_for(graph, crowd, "08:55")
    route = plan_with_crowd(AStarPlanner(), graph, "a", "c", view)
    assert [e[0] for e in route.edge_ids] == ["a", "e", "f"]
    decision = route.crowd
    assert decision["reason"] == "CROWD_AVOIDANCE"
    assert 0 < decision["detour_extra_s"] <= decision["allowed_extra_s"] == 90
    assert decision["free_flow_extra_s"] == pytest.approx(200 / SPEED)


def test_avoid_passes_slowly_when_detour_too_long_and_eta_excludes_penalty():
    graph = detour_graph(1000)  # detour +2000 m = +250 s, above allowance
    crowd = prior(graph)
    view = view_for(graph, crowd, "08:55")
    route = plan_with_crowd(AStarPlanner(), graph, "a", "c", view)
    assert [e[0] for e in route.edge_ids] == ["a", "b"]
    decision = route.crowd
    assert decision["reason"] == "CROWD_SLOW_PASSAGE"
    assert decision["detour_found"] is True and decision["detour_extra_s"] > 90
    inside = 60.0  # 30 m on each side of b
    slow = crowd.config.routing.slow_speed_mps
    delay = inside * (1 / slow - 1 / SPEED)
    assert decision["delay_s"] == pytest.approx(delay, abs=0.05)
    assert decision["penalty_s"] == pytest.approx(
        inside * crowd.config.routing.avoid_penalty_s_per_m, abs=0.05
    )
    # ETA/replay use travel time only; the selection penalty is never added.
    assert route.cost_s == pytest.approx(200 / SPEED + delay, abs=0.05)
    assert sum(route.edge_costs_s) == pytest.approx(route.cost_s)


def test_caution_density_adds_slowdown_cost_without_exclusion():
    graph = detour_graph(1000)
    # Low steady rate: density between caution (0.2) and avoid (0.5), no window rule.
    crowd = prior(graph, base_rate_pps=1.5, avoid_during_window=False)
    view = view_for(graph, crowd, "08:00")
    assert view.caution_edges and not view.avoid_edges
    route = plan_with_crowd(DijkstraPlanner(), graph, "a", "c", view)
    assert route.crowd["reason"] == "CROWD_CAUTION_COST"
    assert route.cost_s > 200 / SPEED


def test_astar_matches_dijkstra_on_crowd_costs():
    graph = detour_graph(40)
    crowd = prior(graph)
    for clock in ("08:00", "08:55", "10:25"):
        view = view_for(graph, crowd, clock)
        for start, goal in (("a", "c"), ("c", "a"), ("e", "b"), ("b", "f")):
            a = plan_with_crowd(AStarPlanner(), graph, start, goal, view)
            d = plan_with_crowd(DijkstraPlanner(), graph, start, goal, view)
            assert a.cost_s == pytest.approx(d.cost_s)
            assert a.crowd["reason"] == d.crowd["reason"]


def test_view_is_cached_per_refresh_bucket_and_follows_override():
    graph = detour_graph(40)
    crowd = prior(graph)
    base = CostSnapshot.travel_time(graph)
    first = crowd.routing_view(at(crowd, "08:55"), base)
    assert crowd.routing_view(0.4, base) is first
    assert crowd.routing_view(1.0, base) is not first
    crowd.reset_time()
    assert not crowd.routing_view(0.0, base).avoid_edges  # 08:30 configured start


def test_round_trip_rejects_view_from_other_snapshot():
    graph = detour_graph(40)
    crowd = prior(graph)
    view = view_for(graph, crowd, "08:55")
    other = CostSnapshot("other", graph.map_version, dict(view.base.costs_s))
    with pytest.raises(ValueError):
        plan_round_trip(graph, other, "a", "c", "b", "astar", view)


def peak_request(session):
    session.crowd.set_time_of_day(session.service._time_s, "10:25")
    session.service.dispatch_algorithm = "fifo"
    ack = session.submit(
        CreateRequest(
            command_id="crowd-route",
            owner_id="test",
            service_type="PASSENGER",
            pickup_landmark_id="dorm_1",
            dropoff_landmark_id="student_center",
        )
    )
    return session.service.trips[ack.request.id]


def test_demo_dispatch_applies_crowd_route_and_reports_reason():
    session = DemoSession()
    assert session.crowd_routing is True
    trip = peak_request(session)
    legs = (trip.pickup_route, trip.delivery_route, trip.return_route)
    assert all(leg.crowd is not None for leg in legs)
    assert trip.delivery_route.crowd["reason"] == "CROWD_AVOIDANCE"
    assert "+crowd@10:25" in trip.delivery_route.cost_snapshot_id
    state = session.state()
    vehicle = next(v for v in state["vehicles"] if v["request_id"] == trip.request_id)
    assert state["crowd_routing"] is True
    assert any(entry["reason"] == "CROWD_AVOIDANCE" for entry in vehicle["route_crowd"])
    replay = sum(item["duration_s"] for item in vehicle["trajectory"])
    assert replay == pytest.approx(trip.returns_at_s - trip.departed_at_s)


def test_crowd_routing_toggle_restores_free_flow_routes():
    session = DemoSession()
    session.service.step()
    session.control(DemoControl(crowd_routing=False))
    trip = peak_request(session)
    assert trip.delivery_route.crowd is None
    assert trip.delivery_route.cost_snapshot_id == session.service.costs.id
    assert session.crowd_state()["routing"]["applied_to_route_cost"] is False


def test_control_api_accepts_crowd_routing_flag():
    client = TestClient(create_app())
    off = client.post("/v1/demo/control", json={"crowd_routing": False})
    assert off.status_code == 200 and off.json()["crowd_routing"] is False
    on = client.post("/v1/demo/control", json={"crowd_routing": True})
    assert on.json()["crowd_routing"] is True
    assert client.post("/v1/demo/control", json={"crowd_routing": "yes"}).status_code == 422


def test_compare_planning_uses_same_crowd_snapshot_for_both_planners():
    session = DemoSession()
    session.crowd.set_time_of_day(session.service._time_s, "10:25")
    result = session.compare_planning(DemoPlan(pickup="dorm_1", dropoff="student_center"))
    assert result["crowd_routing"] is True
    astar, dijkstra = result["results"]["astar"], result["results"]["dijkstra"]
    assert astar["cost_s"] == pytest.approx(dijkstra["cost_s"])
    assert astar["crowd"]["reason"] == dijkstra["crowd"]["reason"] == "CROWD_AVOIDANCE"


def lane_mission(clock, crowd_routing=True):
    from test_lanes import lane_ego

    from campus_sim.unity_drive import AutoMission

    session = DemoSession()
    session.control(DemoControl(crowd_routing=crowd_routing))
    session.crowd.set_time_of_day(session.service._time_s, clock)
    physical = session.physical
    token = physical.connect("V01")
    physical.observation("V01", token, lane_ego(session))
    physical.mission(
        "V01",
        AutoMission(
            run_id=session.run_id, command_id="crowd-lane", stop_id="student_center_road_candidate"
        ),
    )
    return session, physical.vehicles["V01"]


def route_length(vehicle):
    return sum(math.dist(a, b) for a, b in zip(vehicle.route_unity, vehicle.route_unity[1:]))


def test_physical_lane_mission_detours_around_avoid_zone_at_peak():
    _, normal = lane_mission("08:30")
    session, peak = lane_mission("10:25")
    _, disabled = lane_mission("10:25", crowd_routing=False)
    assert normal.route_crowd["reason"] is None
    assert peak.route_crowd["reason"] == "CROWD_AVOIDANCE"
    assert peak.route_crowd["observed"] is False
    assert route_length(peak) > route_length(normal) + 50
    assert disabled.route_crowd is None
    assert route_length(disabled) == pytest.approx(route_length(normal))
    view = session.service.crowd_view(session.service._time_s)
    lanes = session.physical.lanes.by_edge
    used = {
        identifier for identifier, profile in lanes.items() if profile["lane_id"] in peak.lane_ids
    }
    assert not used & view.avoid_edges
    assert session.state()["vehicles"][0]["route_crowd"]["reason"] == "CROWD_AVOIDANCE"
    assert session.physical.describe("V01")["route_crowd"]["reason"] == "CROWD_AVOIDANCE"


def test_lane_search_never_enters_excluded_edges():
    from campus_sim.lanes import directed_lane_route

    session = DemoSession()
    source = session.service.graph
    lanes = session.physical.lanes
    graph = RoadGraph(
        source.map_version, source.nodes, tuple(e for e in source.edges if e.id in lanes.by_edge)
    )
    goal = session.service.stop_nodes["student_center_road_candidate"]

    def search(incoming, excluded=frozenset()):
        return directed_lane_route(
            graph,
            session.service.costs,
            incoming,
            goal,
            lanes,
            session.physical.coordinates,
            2.25,
            excluded=excluded,
        )

    incoming, free = next((e, r) for e in graph.edges if (r := search(e)) and len(r) >= 3)
    excluded = frozenset({free[1].id})
    detour = search(incoming, excluded)
    assert detour is None or not excluded & {e.id for e in detour}
    assert detour != free
