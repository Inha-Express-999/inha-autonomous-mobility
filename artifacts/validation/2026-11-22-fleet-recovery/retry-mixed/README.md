# 세 차량 혼합 운송 단계 재시작 복구 — 2026-11-22

결과: PASS. V02 승객 운송, V01/V03 차고지 복귀가 동시에 진행되는 중 사용자 CMD Ctrl+C로 서버를 종료하고 같은 SQLite DB로 재시작했다.

- 요청/배정: req-00000001-592f56403f78 → V03, req-00000002-df3eab7b34bc → V02, req-00000003-b86b38a7e814 → V01.
- 종료 시 DB: V02 IN_TRANSIT/TO_DROPOFF, V01/V03 COMPLETED/RETURNING, 세 job 모두 returned=false.
- run: 983a75cf67764c53b80dc7d936dbfd19 → d88b4831e84b46eead4cd037f8a17bba.
- 세 요청/차량 배정 유지, 세 차량 모두 새 mission·신선한 관측·3 km/h 초과 재주행 기록 확인.
- 최종 완료 3건, 차량 3대 모두 READY 또는 CHARGING, request_id/transport_phase 해제, 속도 절댓값 0.18 km/h 미만, 신선한 관측 확인.
- 최종 SQLite 요청 3건 COMPLETED 및 job 3건 returned=true 추가 검증.

원자료: ready-to-stop.json, before-outage.json, stopped-checkpoint.json, first-restored.json, resumed-V01/V02/V03.json, home-return.json, final-checkpoint.json, timeline.jsonl, result.json.

범위: 실제 Unity 관측 기반, 한 경로의 세 승객 요청과 혼합 운송 단계 1회. 세 차량 모두 승객을 태운 상태의 재시작 시험은 아니다. 서버 종료/재시작은 사용자가 수행했으며 자동 재기동·정밀 제동 시간/거리·충돌 회피 성능을 검증하지 않았다. 로컬 씬/메시 변경이 있는 환경이므로 깨끗한 체크아웃 재현 검증은 별도다.

이전 시도: V02 LiDAR 안전 정지로 전체 주행 조건 미충족(BLOCKED_BEFORE_RESTART). 안전 기능을 해제하지 않았다. 이후 V02가 회차/주행을 재개한 기존 요청을 중복 생성 없이 사용했다. retry-01은 도구 네트워크 권한 오류, retry-02는 승차/운송 단계만 허용했던 준비 조건으로 중단했으며 성공으로 집계하지 않는다. retry-mixed는 차고 복귀도 운행 중인 단계로 명시하고 준비 조건을 충족한 뒤 시작한 기록이다.

자동 기록기는 서비스 상태 조회만 수행한다. 서버/Unity를 종료하거나 요청을 취소·초기화하지 않는다. 종료 시 서버와 Unity는 그대로 실행 중이다.
