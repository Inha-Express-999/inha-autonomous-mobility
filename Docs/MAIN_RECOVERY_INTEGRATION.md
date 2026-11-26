# main · 서버 복구 통합 (0.6.1.0)

2026-11-26. main `5d854d67`과 algorithms `0e6f5cc2`를 별도 통합 브랜치에서 병합했다.

## 포함한 기능

- main: 최신 CampusTerrain/거점 설정, 모바일 배정 차량 자동 포커스, PC 기본/전체 다중 카메라 보기.
- algorithms: SQLite 요청·배차·운송 단계 저장, 새 관측 이후 경로 복원, 저장 장애 시 제어 차단, 관제 복구 상태 안내, 복구 서버 실행기, 차량 3대 복구 기록기와 이전 시험 자료.
- `WebClientHud`에 모바일 포커스·전체 보기·연결 끊김 시연·복구 안내를 모두 유지했다. 통신/DB schema와 안전 조건은 변경하지 않았다.
- VERSION/API/package/Unity 표시와 지도 manifest·Unity 지도 export를 0.6.1.0으로 맞췄다. 지도 payload는 main과 동일하다.

## 기존 작업 보존

기존 `inha-map-update-20261114`의 미커밋 씬/메시/거점 편집과 시험 DB는 원본 폴더에 보존한다. 최신 팀 맵에 오래된 로컬 편집을 덮어쓰지 않는다. 이전 운행 증거는 당시 로컬 씬에서의 결과이며 이번 통합본의 실주행 증거가 아니다.

CHANGELOG의 0.5.13.0/0.5.14.0에는 두 브랜치가 독립적으로 기록한 서로 다른 변경이 있다. 과거 제목/태그를 수정하지 않고 양쪽 기록을 보존했다. 통합 이후 기준은 0.6.1.0이다.

## 실행

1. Unity Hub에 이 통합 폴더를 추가하고 Unity 6000.3.21f1로 연다.
2. 프로젝트 CMD에서 다음을 실행하고 서버 창을 유지한다.

```cmd
scripts\start_recovery_server.cmd -Database tmp/integration-recovery.db
```

3. `Assets/CampusSim/Scenes/PC_Bootstrap.unity`를 열고 Play한다.
4. 서버 연결 3/3, 저장 상태, 요청 접수, 기본/전체 카메라 보기와 연결 끊김/복구 버튼을 확인한다.
5. 새 DB로 운송 중 서버 종료/같은 DB 재시작을 수행해 요청·배정 유지와 완료/복귀를 검증한다.

`.venv`가 없는 다른 PC에서는 먼저 `powershell -ExecutionPolicy Bypass -File scripts/setup_pc_server.ps1`로 준비한다. 기존 버전의 DB는 지도·거점/정책이 달라 호환되지 않을 수 있다. 이전 DB를 삭제하거나 호환성 검사를 우회하지 말고 새 통합 시험 DB를 사용한다. 자동 서버 재기동은 구현하지 않았다.

## 검증

- 새 통합 전용 .venv에서 최종 전체 Python: **527 passed, 2 failed, 5 xfailed** (84.42초). 실패는 아래 main에서도 재현한 동일한 2건이다.
- 새 .venv 의존성 검사 통과. 실행기 `-Database tmp/integration-preflight.db -CheckOnly`에서 저장 모드 READY 확인. 시험 DB는 tmp에 보존하며 Git에 포함하지 않았다.

- Unity 6000.3.21f1 Roslyn: MapClient, Presentation, Assembly-CSharp, Simulation, Tests.PlayMode, Tests.EditMode 6개 컴파일 성공. 기존 작업 폴더의 Bee 참조 DLL/패키지를 사용하고 소스는 통합 폴더를 컴파일했다. Editor import나 PlayMode 실행 결과는 아니다.
- 전체 Python 1차: 524 passed, 5 xfailed, 5 failed. 버전/지도 export 불일치 3건을 수정했다.
- 수정 후 버전·Unity 지도 export·복구·기록기 테스트: 21 passed.
- 남은 기존 실패 2건은 main 5d854d67에서도 동일하게 재현했다: `test_battery_shortfall_skips_vehicle_without_rotating_other_ready_vehicles`(READY/CHARGING 기대 불일치), `test_hitech_break_is_old_crop_not_absent_osm_road`(최적 후보 도로 ID 기대 불일치). 이번 병합에서 테스트를 건너뛰거나 기대값을 완화하지 않았다.
- 실제 Unity 운행/모바일 실기기/카메라 렌더링 성능 및 새 지도에서의 서버 재시작 주행은 아직 검증하지 않았다.

검증 원자료: [시험 기록](../artifacts/validation/2026-11-26-main-recovery-integration/). 대용량 에셋 238개의 SHA256이 main의 LFS OID와 일치한다. 원본 artifacts에서 병합된 과거 공백 경고는 증거 보존을 위해 수정하지 않았다. 새 코드·문서의 diff 공백 검사는 통과했다.
