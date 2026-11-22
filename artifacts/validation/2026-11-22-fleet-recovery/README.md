# Fleet recovery attempt — 2026-11-22

Result: BLOCKED_BEFORE_RESTART, not PASS.

A dedicated DB tmp/fleet-recovery-20261122.db and read-only recorder were used. Requests were assigned independently to V03, V02 and V01. V01/V03 progressed to IN_TRANSIT; V02 remained ASSIGNED/TO_PICKUP with fresh observations and near-zero speed, reporting LiDAR TTC/stopping-distance risk; brake before RRT / WAIT_DYNAMIC_VALIDATION. No snapshot met the all-three-moving gate, so no server shutdown was requested. Sensor safeguards were not bypassed.

Recording stopped after capturing the blocked state. User server and Unity remain running; requests are not cancelled or reset. The state may progress after the last snapshot. This is not evidence of successful fleet restart recovery or proof of the physical cause of the detected obstacle.

Files: requests.json, blocked-state.json and live/timeline.jsonl, latest.json, result.json. Recorder: scripts/record_fleet_recovery.py. Predicate tests: backend/tests/test_fleet_recorder.py, 2 passed. Prior three-vehicle recovery state tests remain separate synthetic evidence.

Next: inspect V02 sensor/scene obstruction, then run an isolated trial and collect readiness, outage, new-run restored assignment, fresh new-mission motion per vehicle and three completed/home results. Recorder never stops a process, resets service or submits requests. Existing output folders are rejected to preserve evidence.

## 후속 재시험

혼합 단계 재시험은 PASS. V02 운송·V01/V03 복귀 중 사용자 서버 재시작 후 배정 유지, 세 차량 재주행, 완료 3건 및 전체 차고 복귀를 확인했다. [상세 근거와 범위](retry-mixed/README.md). 앞선 실패/중단 시도는 별도로 보존한다.
