import pytest
from fastapi.testclient import TestClient

from campus_sim.api import create_app
from campus_sim.environment import EnvironmentClock, EnvironmentUpdate
from campus_sim.web_demo import DemoSession


def test_clock_runs_on_wall_time_at_selected_scale_without_jumping():
    wall = [0.0]
    clock = EnvironmentClock(8.5 * 3600, lambda: wall[0])
    wall[0] = 60
    assert clock.snapshot()["time_of_day"] == "08:31:00"
    clock.set_scale(60)  # re-anchors: no jump at the switch
    assert clock.snapshot()["time_of_day"] == "08:31:00"
    wall[0] = 61
    assert clock.snapshot()["time_of_day"] == "08:32:00"
    clock.set_time("23:59:30")
    wall[0] = 62
    assert clock.snapshot()["time_of_day"] == "00:00:30"  # wraps the day
    with pytest.raises(ValueError):
        clock.set_scale(5)


def test_weather_picks_matching_road_and_revision_advances():
    clock = EnvironmentClock(0)
    before = clock.revision
    clock.apply(EnvironmentUpdate(weather="rain"))
    assert (clock.weather, clock.road_condition) == ("rain", "wet")
    assert clock.revision == before + 1
    with pytest.raises(ValueError):
        clock.apply(EnvironmentUpdate(road_condition="wet"))


def test_environment_api_is_shared_in_state_and_rejects_bad_values():
    client = TestClient(create_app())
    updated = client.post("/v1/demo/environment",
                          json={"time_of_day": "12:00", "scale": 20, "weather": "snow"}).json()
    assert updated["scale"] == 20 and updated["weather"] == "snow" and updated["road_condition"] == "snow"
    assert updated["time_of_day"].startswith("12:00") and updated["time_override"]
    state = client.get("/v1/demo/state").json()["environment"]
    assert state["revision"] == updated["revision"] and state["weather"] == "snow"
    # The crowd prior follows the same server clock.
    assert client.get("/v1/demo/crowd").json()["time_of_day"].startswith("12:0")
    for body in ({"scale": 5}, {"weather": "hail"}, {"time_of_day": "25:00"}, {"extra": 1}):
        assert client.post("/v1/demo/environment", json=body).status_code == 422


def test_boot_reset_restores_defaults_but_plain_reset_keeps_choices():
    wall = [0.0]
    session = DemoSession(wall_clock=lambda: wall[0])
    session.service.dispatch_algorithm = "fifo"
    session.service.route_algorithm = "dijkstra"
    session.set_environment(EnvironmentUpdate(time_of_day="15:00", weather="fog"))
    session.reset()
    assert session.service.dispatch_algorithm == "fifo"
    assert session.environment.weather == "fog"
    state = session.reset(defaults=True)
    assert state["dispatch"] == "greedy" and state["planner"] == "astar"
    assert state["environment"]["time_of_day"] == "08:30:00"
    assert state["environment"]["weather"] == "clear" and not state["environment"]["time_override"]


def test_reset_api_accepts_defaults_flag():
    client = TestClient(create_app())
    client.post("/v1/demo/control", json={"dispatch": "hungarian"})
    assert client.post("/v1/demo/reset?defaults=true").json()["dispatch"] == "greedy"
