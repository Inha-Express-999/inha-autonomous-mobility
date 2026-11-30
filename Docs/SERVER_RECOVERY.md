# Python 물리 운송 상태 저장·복원

SQLite checkpoint를 명시적으로 켜면 요청, command_id 응답 기록, 배정 차량/운송 단계, 배터리 잔량, 배차 순서/이벤트를 하나의 transaction으로 저장한다. 요청 응답과 운송 단계 갱신을 내보내기 전에 저장하며 실패 시 해당 서버는 새 제어 명령을 중단한다. Python 서버 재기동 자체는 별도 실행 주체가 담당한다.

## 활성화

간편 실행: 저장소의 `scripts/start_recovery_server.cmd`를 CMD에서 실행한다. 프로젝트 `.venv`와 기본 `tmp/physical-service.db`를 사용한다. 서버 창을 켜둔 상태에서 Unity PC_Bootstrap을 Play하면 이 서버를 재사용한다. 서버 종료는 해당 창에서 Ctrl+C로 한다. 다음 실행에서도 같은 DB를 사용하며 초기화하지 않는다.

```cmd
scripts\start_recovery_server.cmd
```

다른 DB/포트: `scripts\start_recovery_server.cmd -Database tmp/my-demo.db -Port 8765`. DB 경로는 상대 경로인 경우 저장소 루트 기준이다. `-CheckOnly`는 DB를 생성/열고 복원 호환성을 검사한 후 종료한다. 포트 사용 중이면 기존 서버를 종료하지 않고 실행을 거부한다. 손상 DB도 지우지 않는다. 기본 바인딩은 이 PC의 loopback이며 모바일 LAN 접속용 실행 스크립트가 아니다.

## 관제 서버 제어 버튼

PC가 자동 실행한 서버는 관제의 `서버 끊김` 버튼으로 종료하고 `서버 복구`로 같은 DB와 설정을 사용해 다시 실행할 수 있다. 외부 서버에는 적용하지 않는다. [시연 동작과 한계](PC_DISCONNECT_DEMO.md)를 참고한다.

## 관제 복구 안내

PC 관제 제목 아래에 서버가 보고한 복구 상태를 표시한다. 모바일 화면은 변경하지 않는다.

| 상태 | 표시/의미 |
|---|---|
| DISABLED | 메모리 모드: 서버 재시작 시 요청 초기화 |
| READY | 저장 모드 활성화, 이번 프로세스에서 복원한 요청 없음 |
| WAITING_OBSERVATION | 요청을 복원했지만 배정 차량의 새 관측 대기 |
| WAITING_REPLAN | 새 관측 이후 경로 설치/복구 조건 해결 대기 |
| RESTORED | 복원 대상의 경로 준비 또는 운송 종료 확인. 실제 주행 여부는 차량 상태 확인 |
| STORAGE_FAILED | 저장 실패를 기록한 상태, 제어 거부. 저장소 확인 후 서버 재시작 필요 |

서버에 접속할 수 없으면 `서버 응답 없음 · 제동/재연결 대기 · 서버 로그 확인`을 표시한다. 이 문구만으로 차량의 물리적 정지가 확인된 것은 아니다. 시작 단계의 DB 손상/지도 불일치로 서버가 기동되지 않는 경우 구체 원인은 서버 실행 창에서 확인한다. 서버가 살아 있는 동안 발생한 저장 실패는 상태 조회를 유지해 관제에 표시하며, 제어 차단은 유지한다.

`/v1/demo/state`에 선택적 `recovery` 객체(status, enabled, restored_requests, pending_vehicles)를 추가했다. 구버전 서버의 필드 누락은 관제에서 미지원으로 표시한다. 이 객체는 표현용이며 차량 안전 판단이나 운행 재개 명령으로 사용하지 않는다.

## 직접 실행

저장소 루트에서 실행한다. 하나의 DB는 동시에 하나의 서버만 사용해야 한다. 기존 서버가 있으면 동일 포트에 중복 실행하지 않는다.

```powershell
.venv/Scripts/python.exe -m campus_sim.desktop_server --host 127.0.0.1 --port 8765 --state-db tmp/physical-service.db
```

Unity PC_Bootstrap은 호환되는 실행 중 서버를 재사용한다. 2026-11-26 변경: PC가 직접 자동 실행하는 서버는 기본적으로 저장 모드를 사용한다. Editor는 프로젝트의 `tmp/pc-auto-recovery.db`, Windows Player는 `Application.persistentDataPath/pc-auto-recovery.db`를 사용한다. Play 종료 후에도 DB를 보존하며 다음 Play에서 같은 DB를 읽는다. `CAMPUS_SIM_RECOVERY_DB`를 지정하면 우선하며 상대 경로는 서버 root 기준이다. 실행 중인 서버를 재사용할 때는 해당 서버의 저장 설정을 바꾸지 않는다. 따라서 기존 메모리 서버라면 저장 모드로 바뀌지 않으며 관제 상태를 확인해야 한다. Python 단독 실행의 기본 메모리 모드와 수동 실행기의 DB 경로는 유지한다.

같은 DB로 재시작하면 새 run ID를 발급하고 이전 요청·배차·단계를 복원한다. 차량 연결 토큰, 센서 관측, 경로/조향 명령, 단조 시계, 에너지 거리 누적의 직전 위치는 복원하지 않는다. 신선한 차량 관측을 받기 전에는 배차/경로 재개를 하지 않으며, 관측 이후 같은 단계의 목적지로 새 mission을 생성한다. 승하차 대기 시간은 안전하게 다시 시작하고, 서버가 꺼진 시간을 운송/충전 시간으로 계산하지 않는다. 완료된 요청은 완료로 보존한다.

지도 geometry, 차로 profile, 도로 비용, 거점 연결, 차량 능력, 배터리 정책 및 저장 schema가 맞지 않거나 checksum/DB가 손상되면 빈 서비스로 시작하지 않고 실패한다. 원본 DB는 보존한다. 저장 실패도 서버 재시작 전까지 오류 상태를 유지한다.

## 범위와 운영 시 주의

- 물리 운송 전용이다. 이 모드의 접수는 차량이 아직 연결되지 않아도 가상 운송으로 전환하지 않는다. 합성 scenario 생성은 사용할 수 없다.
- 일반 `/v1/requests` fixture 서비스, 수동 목적지 mission, 합성 VirtualTrip, 충전 세션 과거 이력 전체의 복원 기능은 아니다.
- 한 서버/단일 worker만 사용한다. 여러 프로세스의 동시 DB 소유·조정은 지원하지 않는다.
- 명시적인 `/v1/demo/reset`은 DB에도 새 빈 상태를 저장한다. 정상 종료/재시작과 초기화는 다르다.
- 자동 서버 재기동, 관제 전용 복구 화면, DB 이전/백업 UI는 아직 추가하지 않았다. 새 연결 준비 전에는 기존 관제의 차량 표시와 요청 상태를 함께 확인한다.
- 매 물리 배차 step의 동기 SQLite 저장은 I/O 비용이 있다. 현재 소규모 기능 검증 범위이며 다중 차량/느린 디스크 성능은 별도 측정이 필요하다.

## 검증

`backend/tests/test_recovery.py`는 요청 중복 방지, 5개 운송 단계 복원, 새 관측 이전 주행 방지, 복원 후 완료/복귀 및 두 번째 재시작의 완료 집계, DB 손상/지도 불일치, 저장 실패 시 제어 거부, 별도 Python 프로세스의 비정상 종료 후 읽기, API 설정 연결을 검사한다. 합성 도착 관측 시험과 실제 Unity 주행 결과는 구분한다.

2026-11-16 관련 Python 시험 합계 58개 통과. 복구 옵션을 켠 실제 Unity 시험에서도 V01 운송 중 서버 강제 종료 후 같은 요청을 복원해 운송 완료와 정문 차고지 복귀/충전을 1회 확인했다. [원자료·조건·한계](../artifacts/validation/2026-11-16-durable-restart/README.md)를 참고한다.

2026-11-17 복구 상태 표시와 간편 실행기 추가: 관련 Python 시험 48개 통과, 변경 Unity assembly 2개 Roslyn 컴파일 통과. 실행기의 DB 검사, 사용 중 포트 거부, 손상 DB 보존을 확인했다. 실제 Unity 관제 표시는 로컬 서버 접속 시간 초과(SERVICE_LOCATIONS_BLOCKED)로 확인하지 못했다. 이번 결과는 실제 화면 또는 추가 주행 시험 통과를 의미하지 않는다.

후속 실제 화면 확인: 저장 중/서버 응답 없음/요청 1건 복원 완료 및 연결 3/3 표시를 확인했다. V02의 같은 요청이 서버 재시작 뒤 새 mission으로 운행을 재개하고 COMPLETED, 완료 집계 1건에 도달했다. 사용자 CMD에서 Ctrl+C 후 같은 DB로 재실행한 시험이다. [기록](../artifacts/validation/2026-11-17-live-recovery/README.md).

## 릴리스 버전 변경 후 지도 검증

런타임 지도 manifest는 VERSION 원본 해시도 고정한다. 프로젝트 버전 변경 후에는 `python -m campus_sim.map_builder`로 지도 묶음을 재생성하고 `load_map_bundle(..., source_root=...)` 검증을 수행한다. 버전만 바뀐 릴리스에서는 재생성 전후 payload 해시가 같은지도 확인한다. manifest 해시를 수동 수정하거나 검증을 생략하지 않는다.

2026-11-17 후속 시험 준비 중 v0.5.13.0의 manifest가 이전 버전을 참조해 서버 시작을 거부하는 오류를 발견했다. 임시 디렉터리에서 정상 재생성·검증하고 모든 payload 해시가 동일함을 확인한 후 manifest를 갱신했다. API 0.5.13.0 초기화 및 기존 DB 요청 1건 복원을 확인했다. 다음 IN_TRANSIT 재시작·차고 복귀 시험은 별도 DB `tmp/in-transit-recovery-20261117.db`로 진행한다.

후속 V03 시험: IN_TRANSIT 중 사용자 서버 종료·같은 DB 재시작 후 같은 요청 복원, 새 mission 주행, 완료 1건, 차고지 도착·배정 해제·충전 및 DB returned=true를 확인했다. [원자료와 한계](../artifacts/validation/2026-11-17-in-transit-recovery/README.md).
