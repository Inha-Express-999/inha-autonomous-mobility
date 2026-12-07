"""Opt-in loopback fixture for the existing 60th-anniversary-building junction."""

import json
import math
import os
import time
from datetime import UTC, datetime
from pathlib import Path
from threading import Thread
from uuid import uuid4

import uvicorn
from campus_sim.api import create_app
from campus_sim.unity_drive import AutoMission
from campus_sim.web_demo import DemoSession
from fastapi import HTTPException

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "artifacts/junction_cycle_local"
IDS = ("V01", "V02", "V03")
DESTINATIONS = ("main_building", "hitech", "anniversary_60")
JUNCTION = (54.71265, -37.01183)


def main():
    os.environ.pop("CAMPUS_SIM_RECOVERY_DB", None)
    os.environ["CAMPUS_SIM_LISTEN_HOST"] = "127.0.0.1"
    os.chdir(ROOT)
    app = create_app()
    session = DemoSession()
    app.state.demo = session
    output = OUTPUT / session.run_id
    output.mkdir(parents=True, exist_ok=True)
    (OUTPUT / "latest-run.txt").write_text(session.run_id + "\n", encoding="utf-8")
    started = False

    def sample():
        physical = session.physical
        cycle = physical.fleet_cycle
        return {
            "utc": datetime.now(UTC).isoformat(timespec="milliseconds"),
            "order": cycle.order if cycle else (),
            "released_count": cycle.index if cycle else None,
            "vehicles": {
                key: {
                    "position": (v.ego.x, v.ego.z),
                    "speed_kmh": v.ego.speed_mps * 3.6,
                    "status": v.status,
                    "reason": v.reason,
                    "blocked_by": v.blocked_by,
                    "lane_ids": v.lane_ids,
                    "destination": v.destination,
                }
                for key, v in physical.vehicles.items()
                if v.ego is not None
            },
        }

    def record():
        cleared = {}
        overlap_seen = False
        deadline = time.monotonic() + 180
        with (output / "telemetry.jsonl").open(
            "w", encoding="utf-8", buffering=1
        ) as stream:
            while time.monotonic() < deadline and len(cleared) < len(IDS):
                with session.lock:
                    state = sample()
                    overlap_seen |= bool(state["order"])
                    for key, v in state["vehicles"].items():
                        separation = math.dist(v["position"], JUNCTION)
                        if (
                            key not in cleared
                            and overlap_seen
                            and separation >= 17
                            and v["speed_kmh"] > 2
                            and v["status"] == "DRIVING"
                            and v["lane_ids"]
                        ):
                            cleared[key] = {
                                "distance_m": separation,
                                "speed_kmh": v["speed_kmh"],
                                "utc": state["utc"],
                            }
                    stream.write(json.dumps(state) + "\n")
                time.sleep(0.12)
        result = {"cycle_confirmed": overlap_seen, "cleared": cleared}
        (output / "result.json").write_text(
            json.dumps(result, indent=2) + "\n", encoding="utf-8"
        )
        print(json.dumps(result), flush=True)

    @app.get("/editor-fixture/junction-cycle")
    def readiness():
        with session.lock:
            if (
                started
                or session.service.requests
                or session.physical_dispatch.jobs
                or set(session.physical.vehicles) != set(IDS)
                or any(
                    v.route_unity
                    or not v.connected
                    or v.ego is None
                    or abs(v.ego.speed_mps) >= 0.12
                    for v in session.physical.vehicles.values()
                )
            ):
                raise HTTPException(
                    409, "Use a fresh fixture server and wait for the parked fleet"
                )
            return {"run_id": session.run_id}

    @app.post("/editor-fixture/junction-cycle")
    def start():
        nonlocal started
        physical = session.physical
        with session.lock:
            if started or session.service.requests or session.physical_dispatch.jobs:
                raise HTTPException(
                    409, "Restart the fixture server with no passenger jobs"
                )
            if set(physical.vehicles) != set(IDS):
                raise HTTPException(409, "Wait for the three Unity vehicles")
            fleet = [physical.vehicles[key] for key in IDS]
            if not all(
                v.connected
                and v.ego
                and v.ego.schema_version == 6
                and abs(v.ego.speed_mps) < 0.12
                and physical.clock() - v.received_s < physical.stale_s
                for v in fleet
            ):
                raise HTTPException(
                    409, "Wait for fresh, stationary protocol-6 observations"
                )
            for i, v in enumerate(fleet):
                ego, blocker = v.ego, fleet[(i + 1) % len(fleet)].ego
                dx, dz = blocker.x - ego.x, blocker.z - ego.z
                heading = math.atan2(dx, dz) - ego.heading_rad
                if (
                    math.dist((ego.x, ego.z), JUNCTION) > 5
                    or not 3.4 < math.hypot(dx, dz) < 3.9
                    or abs(math.atan2(math.sin(heading), math.cos(heading))) > 0.12
                ):
                    raise HTTPException(
                        409,
                        "Use the Unity junction fixture menu to stage the starting poses",
                    )
            for v, destination in zip(fleet, DESTINATIONS, strict=True):
                ego = v.ego
                dx, dz = math.sin(ego.heading_rad), math.cos(ego.heading_rad)
                v.route_unity = [
                    (ego.x + d * dx, ego.z + d * dz) for d in (-12.0, 0.0, 12.0, 17.0)
                ]
                v.route_xy = [
                    physical.coordinates.from_unity(*pos) for pos in v.route_unity
                ]
                v.progress_m = 12.0
                v.lane_width_m = 3.2
                v.status = "DRIVING"
                v.driving_profile = "campus_lidar"
                v.cruise_speed_mps = 1.1
                v.mission_id = uuid4().hex
                v.active_command = AutoMission(
                    run_id=session.run_id,
                    command_id="fixture-" + uuid4().hex,
                    stop_id=session.service.landmarks[destination].stop_ids[0],
                    cruise_speed_kmh=8.0,
                    driving_profile="campus_lidar",
                )
                v.trail.clear()
                v.reason = "Editor fixture: three intersecting starting routes"
            physical._resume_clock()
            started = True
        Thread(target=record, daemon=True).start()
        return {"run_id": session.run_id, "output": str(output.relative_to(ROOT))}

    uvicorn.run(app, host="127.0.0.1", port=8765, log_level="warning")


if __name__ == "__main__":
    main()
