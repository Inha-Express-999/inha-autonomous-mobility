"""Read-only live recovery recorder. Never resets service or stops a process."""
import argparse
import json
import time
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import urlopen


def assignments(s):
    return {r["id"]: r.get("vehicle_id") for r in s["requests"]}


def moving_fleet(s):
    a = assignments(s)
    return (len(a) == 3 and set(a.values()) == {"V01", "V02", "V03"}
            and all(r["status"] in ("ASSIGNED", "IN_TRANSIT", "COMPLETED") for r in s["requests"])
            and all(v.get("transport_phase") in ("TO_PICKUP", "TO_DROPOFF", "RETURNING")
                    and v.get("request_id") in a for v in s["vehicles"])
            and all(v.get("observation_fresh") and abs(v.get("measured_speed_kmh", 0)) > 3
                    for v in s["vehicles"]))


def home_complete(s):
    return (len(s["requests"]) == 3 and s["completed"] == 3
            and all(r["status"] == "COMPLETED" for r in s["requests"])
            and len(s["vehicles"]) == 3
            and all(v.get("observation_fresh") and v["phase"] in ("READY", "CHARGING")
                    and not v.get("request_id") and not v.get("transport_phase")
                    and abs(v.get("measured_speed_kmh", 999)) < .18 for v in s["vehicles"]))


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--output", required=True, type=Path)
    ap.add_argument("--timeout", type=float, default=1800)
    args = ap.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    def save(name, obj):
        (args.output / name).write_text(json.dumps(obj, ensure_ascii=False, indent=2), encoding="utf-8")
    start = time.monotonic()
    old_run = None
    ready = None
    before = None
    last = None
    offline = False
    restored = False
    moved = set()
    result = {"status": "INCOMPLETE", "scope": "HTTP snapshots; not braking latency or collision evidence"}
    save("result.json", result)
    try:
        while time.monotonic() - start < args.timeout:
            try:
                with urlopen("http://127.0.0.1:8765/v1/demo/state", timeout=3) as response:
                    s = json.load(response)
            except HTTPError:
                raise
            except (URLError, TimeoutError, ConnectionError) as error:
                if ready is not None and not offline:
                    before = last
                    save("before-outage.json", before)
                    print("SERVER_UNREACHABLE", flush=True)
                    offline = True
                event = {"elapsed_s": time.monotonic()-start, "unreachable": str(error)}
                with (args.output / "timeline.jsonl").open("a", encoding="utf-8") as f:
                    f.write(json.dumps(event)+"\n")
                time.sleep(1)
                continue
            save("latest.json", s)
            with (args.output / "timeline.jsonl").open("a", encoding="utf-8") as f:
                f.write(json.dumps({"elapsed_s": time.monotonic()-start, "state": s}, ensure_ascii=False)+"\n")
            if old_run is None:
                old_run = s["run_id"]
                if not s.get("recovery", {}).get("enabled"):
                    raise ValueError("Persistence is disabled")
            if ready is None and moving_fleet(s):
                ready = s
                save("ready-to-stop.json", s)
                print("READY_TO_STOP: all three assigned and moving", flush=True)
            if s["run_id"] != old_run:
                if before is None or ready is None or not offline:
                    raise ValueError("Restart lacked observed ready/outage evidence")
                if assignments(s) != assignments(before):
                    raise ValueError("Request/vehicle assignment changed across restart")
                if s["geometry_hash"] != before["geometry_hash"]:
                    raise ValueError("Map changed across restart")
                if not restored:
                    save("first-restored.json", s)
                    restored = True
                    print("REQUESTS_RESTORED", flush=True)
                prior = {v["id"]: v for v in before["vehicles"]}
                for v in s["vehicles"]:
                    if (v.get("observation_fresh") and abs(v.get("measured_speed_kmh", 0)) > 3
                            and v.get("mission_id") and v["mission_id"] != prior[v["id"]].get("mission_id")):
                        if v["id"] not in moved:
                            save("resumed-"+v["id"]+".json", s)
                        moved.add(v["id"])
                if home_complete(s) and moved == {"V01", "V02", "V03"}:
                    save("home-return.json", s)
                    result.update(status="PASS", resumed_vehicles=sorted(moved), assignments=assignments(s))
                    print("PASS: three requests completed and all vehicles home", flush=True)
                    return
            elif offline:
                raise ValueError("Same server returned; outage does not establish process restart")
            last = s
            time.sleep(1)
        result.update(status="TIMEOUT", resumed_vehicles=sorted(moved))
    except Exception as error:
        result.update(status="ERROR", error=str(error))
        raise
    finally:
        save("result.json", result)


if __name__ == "__main__":
    main()
