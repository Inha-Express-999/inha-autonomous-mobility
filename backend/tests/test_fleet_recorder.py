"""Recorder predicates must not accept stale or partial fleet outcomes."""
import importlib.util
from pathlib import Path
from copy import deepcopy

spec = importlib.util.spec_from_file_location("fleet_recorder", Path(__file__).resolve().parents[2] / "scripts/record_fleet_recovery.py")
recorder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(recorder)

def fixture():
    return {"completed": 3, "requests": [{"id": f"R{i}", "vehicle_id": f"V0{i}", "status": "COMPLETED"} for i in range(1,4)],
            "vehicles": [{"id": f"V0{i}", "phase": "CHARGING", "observation_fresh": True, "measured_speed_kmh": 0} for i in range(1,4)]}

def test_home_requires_all_three_fresh_released_and_stopped():
    good = fixture()
    assert recorder.home_complete(good)
    for field, value in [("observation_fresh", False), ("request_id", "R1"), ("transport_phase", "RETURNING"), ("measured_speed_kmh", 1), ("phase", "RETURNING")]:
        bad = deepcopy(good)
        bad["vehicles"][0][field] = value
        assert not recorder.home_complete(bad)
    good["completed"] = 4
    assert not recorder.home_complete(good)

def test_ready_rejects_duplicate_assignment_and_finished_requests():
    s = fixture()
    for r in s["requests"]: r["status"] = "ASSIGNED"
    for i, v in enumerate(s["vehicles"], 1):
        v.update(measured_speed_kmh=10, transport_phase="TO_PICKUP", request_id=f"R{i}")
    assert recorder.moving_fleet(s)
    s["requests"][0]["vehicle_id"] = "V02"
    assert not recorder.moving_fleet(s)
    s["requests"][0]["vehicle_id"] = "V01"
    s["requests"][0]["status"] = "COMPLETED"
    s["vehicles"][0]["transport_phase"] = "RETURNING"
    assert recorder.moving_fleet(s)
    s["vehicles"][0]["transport_phase"] = None
    assert not recorder.moving_fleet(s)
