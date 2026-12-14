# 구현 현황

프로젝트 VERSION: 0.6.16.16

2026-12-15 · 0.6.16.16: Android 빌드가 캠퍼스 건물·도로·지형에 필요한 `ForwardLit` 셰이더 변형을 보존하도록 수정했다. `0.6.16.15` 수정 APK 빌드에서 Vulkan과 OpenGLES3의 변형을 확인했으며, 사용자가 Android 실기기에서 지도 표시가 복구됐다고 확인했다.

2026-12-11 · 0.6.15.0: PC·모바일 설정에 앱 재시작(Bootstrap 씬부터 다시 로딩, PC 소유 로컬 서버 유지)을 추가했다. 시각·배속·날씨를 서버 공유 환경 시계로 옮기고, 모바일 LAN 서버 자동 검색, 승객 조기 하차·취소 시 즉시 복귀, 이동 장애물 대기, 승하차 승객 더미 표시를 추가했다. 재시작과 PlayMode는 Unity Editor 미실행으로 미검증이다.

2026-12-07 · 0.6.14.0: PC 물리 운행에서 세 차량의 센서 기반 순환 대기를 감지하고, 후진과 원래 목적지로의 재계획을 거쳐 한 대씩 통과시킨다. 기존 삼거리의 초기 배치를 만드는 Editor 메뉴로 protocol 6·Unity WheelCollider 실행에서 세 대 모두 중심 기준 17m 이상을 약 8km/h로 통과했다. [삼거리 교착 시연](JUNCTION_CYCLE_DEMO.md).

2026-12-07 · 0.6.13.0: macOS 관제 앱의 로컬 Python 자동 실행과 iOS Xcode 내보내기 메뉴를 추가했다. 관제의 표시 시각 배속 1×/20×/60×를 물리 운행 모드의 차고 충전에도 반영한다. 운행 시계는 독립적으로 흐른다. [Mac과 iPhone LAN 실행 절차](APPLE_CLASSROOM_DEMO.md)를 따르며, Apple 실기기 실행은 검증하지 않았다.

2026-12-01 · 0.6.11.0 PC 알림·시간 조작·모바일 호출 화면(IMPLEMENTED, Unity 테스트 미실행): PC 상단 알림 카드, 시각 패널 내 배속(1x/20x/60x)·배속 배지, 비활성 이유 표시, 미니맵 AA. 모바일은 택시 호출형 단일 시트·진행 단계·서버 보고 위치의 차량 모델·설정 내 서버 연결로 바꾸고 이동지원 입력을 제거했다(사용자 결정, AGENTS §13 이동지원 흐름과 차이). 서버 service_needs 계약은 유지.

2026-12-01 · 0.6.10.0 PC 관제 표시 개선(IMPLEMENTED, Unity 테스트 미실행): COZY 표시 시각 배속 1x(현실 시간)/20x/60x, "현재 시각" 클릭 시 시·분 입력·▲▼ 드롭다운, 전체 보기 차량별 좌하단 속도, 실행 중 노드/Stop/허브 디버그 큐브 숨김. 운행 시계·물리·센서는 변경 없음. dotnet 어셈블리 빌드만 통과했다.

2026-11-29 · 0.6.7.1 Android APK 빌드 실패 수정(IMPLEMENTED, 실기기 미검증): 루트 `VERSION`이 IL2CPP C++ 컴파일에서 표준 헤더 `<version>`을 가리던 문제를 `Il2CppVersionHeaderGuard`(IL2CPP 빌드 동안만 임시 이동·항상 복구)로 해결했다. `InhaExpress > Build > Mobile Android APK`로 `artifacts/mobile-client/InhaMobil.apk` 생성을 확인했다. Build Profiles 창 경로와 단말 설치·실행은 확인하지 않았다.

2026-11-29 · 0.6.7.0 improvements-autopilot 병합(IMPLEMENTED, Unity 미검증): 0.6.3.0~0.6.6.0 실주행 안정화(정지 복구·플릿 교착 중재·차로 현 버그·전 경로 실주행 수정)와 0.6.1.0 혼잡 경로 비용을 합쳤다. 물리 운행 후보 탐색(`_route_candidates`, U턴 전이 포함)에 혼잡 판단을 다시 연결했다. 혼잡 우회 증가량 비교에는 U턴 전이 비용을 넣지 않는다. 병합 후 Unity Play 실주행은 하지 않았다.

2026-11-29 · 0.6.1.0 혼잡 예상의 경로 비용 반영(IMPLEMENTED, Unity 미검증): 시간대 prior의 CAUTION/AVOID 도로를 전역 경로 비용에 넣었다. 구역 안 길이는 합성 저속(2.5 m/s)으로 통과 시간을 더하고, AVOID는 §8대로 제외 우회를 찾아 `max(90초, 기준×0.3)` 이내면 우회(`CROWD_AVOIDANCE`), 아니면 선택 패널티를 넣은 저속 통과(`CROWD_SLOW_PASSAGE`)로 고른다. 가상 배차 왕복·Unity 물리 차선 경로·회차 비교·A*/Dijkstra 비교에 같은 비용을 쓰며 웹에 "혼잡 반영" 켜기/끄기와 차량 카드 사유를 추가했다. 차량 제어 속도(CAUTION 감속)·센서 관측 혼잡·운행 중 재계획(A* Full Replan/D* Lite)은 없다. `pytest backend/tests` 525 passed·5 xfailed·기존 2 failed. 상세는 `CROWD_PRIOR.md`.

2026-11-29 · 0.6.6.0 Unity 전 경로 실주행 시험·수정(VERIFIED: Unity Editor Play): 14개 정류장 사이 182개 방향 경로를 V01~V03으로 모두 도착까지 주행했다. 시험 중 찾은 배터리 예비량 정지·소진, 기숙사3 모퉁이 회전 복구 실패(대칭 차체 판정·12 m 상한·재정렬 없음), 막다른 정차지 회전 교착, 예상 위치에 현재 LiDAR를 씌워 인하대역행 미션을 거부하던 문제를 고쳤다. 수정 후 남은 21개 구간에서 5 s 이상 정지는 정차지 회전 대기 13.2 s 한 번. 상세는 `Docs/UNITY_FLEET_PLAYTEST.md`.

2026-11-27 · 0.6.5.0 Unity 실주행 시험·수정(VERIFIED: Unity Editor Play 5회): PC_Bootstrap Play에서 실제 요청 20건으로 V01~V03을 운행했다. 첫 시험에서 (1) 완만한 곡선 도로를 445 m 현으로 자르는 차로 경로 버그(최대 3.59 m, 연석 정지 원인)와 (2) 실패한 복구가 1초마다 재시도되며 서버를 독점해 세 대가 모두 명령 만료로 멈추는 문제를 찾아 고쳤다. 수정 후 4회(17건) 모두 완료, 5 s 이상 정지 없음, 서버 지연 최대 0.29 s. 상세는 `Docs/UNITY_FLEET_PLAYTEST.md`.

2026-11-27 · 0.6.4.0 차량 간 교착 해소(IMPLEMENTED, 다중 차량 대역 VERIFIED / Unity 미검증): 두 플릿 차량이 서로의 LiDAR 때문에 멈추면 결정적 우선권으로 한 대가 주행 궤적을 따라 후진·대기하고, 계획된 기동은 차체 스윕 기준으로 반환에서 멀어지는 동작을 허용한다. 내 차로에 주차한 플릿 차량은 반대 차로로 추월하고, 목적 정류장을 주차 차량이 점유하면 뒤에서 도착 처리한다. 표적 시나리오 7종과 3대 동시 주행 216구간 모두 완주, pytest 525 통과(기존 실패 2건 동일). 상세는 `Docs/ADR/0016-fleet-standoff-arbitration.md`.

2026-11-27 · 0.6.3.0 주행 영구 정지 제거(IMPLEMENTED, 운동학 대역 VERIFIED / Unity 미검증): 방향 차로 그래프에 검증된 3점 회전 U턴 전이를 추가해 404개 중 403개 차로를 하나로 연결했고(이전 240개), 기숙사1 도로 폭을 `road_extensions.json` 보조 원본으로 채워 `lane_profiles.json`을 재생성했다. 짧은 교차로 구간 연결 곡선 판정을 탐색·실행 간 일관화했다. `OFF_ROUTE`·회전 추종 실패·3 s 내부 정지는 현재 자세에서 재계획→N점 재정렬→주행 궤적 후진 순으로 자동 복구하고, 저속 출발 보조·측방 도착 판정을 추가했다. LiDAR 위험이 3 s 지속되면 막힌 차로를 90 s 회피해 우회한다(통과하지 않음). 운동학 대역 405구간(이상/중간/강한 교란) 5 s 이상 정지 0회(최대 2.5 s), 정적 장애물 15건 중 14건 우회 도착·1건 유일 도로 차단 대기. pytest 520 통과, 기존 실패 2건 동일. Unity Play Mode 실주행은 미실행. 상세는 `Docs/ADR/0015-drive-stall-recovery.md`.

2026-11-26 · main 클라이언트와 algorithms의 SQLite 복원/관제 안내를 통합했다. 상세는 [통합 기록](MAIN_RECOVERY_INTEGRATION.md)을 따른다.

2026-11-30 · 0.6.5.0 PC 관제 화면 재배치(FIXTURE 아님, 표시 전용): 운행 로그·요청 대기열 통합 카드, 시연 조작 패널(배차·경로·연결 끊김·보행자·COZY 시간 배속 1x/1.5x/2x·혼잡 범례), 지도 헤더 COZY 현재 시각, 하단 바 제거로 지도 확대, 기본/전체 보기 아이콘을 지도 우하단 가로 배치로 바꿨다. 혼잡 prior는 COZY 시각에 동기화되며 운행 시계·차량 물리·센서는 1배속 그대로다. Unity 어셈블리 dotnet 빌드만 통과했고 Unity Editor 컴파일·EditMode/PlayMode 실행·실제 화면은 미검증이다.

2026-11-30 · 0.6.4.0 클라이언트 시작·설정 화면: 시작 진행 상태와 서버 연결 재시도, PC·모바일 설정 및 종료 화면, 빌드·씬·렌더링 설정 변경을 반영했다. Unity 컴파일·PlayMode·실제 화면과 렌더링 성능은 미검증이다.

2026-11-17 · 0.6.0.0 main 병합(IMPLEMENTED, Unity 미검증): 0.5.15.0 병합 브랜치(모바일 배정 차량 자동 포커스 + PC 기본/전체 보기)를 main에 병합하고 사용자 요청으로 프로젝트 버전을 0.6.0.0으로 올렸다. 통신 schema·map_version은 그대로다. Unity 재컴파일·PlayMode·화면 확인은 실행하지 않았다.

2026-11-17 · 0.5.15.0 mobile-client·pc-client-multi-camera-view 병합(IMPLEMENTED, Unity 미검증): 0.5.13.0 모바일 배정 차량 자동 포커스(`TrackMapPoint`, 모바일 "전체" 버튼 제거)와 0.5.14.0 PC 기본/전체 보기를 한 브랜치에 모았다. `PcOperatorControls.LateUpdate`는 차량 추적·지점 추적·전체 보기 칸 갱신을 모두 수행한다. Unity 재컴파일·PlayMode·화면 확인은 병합 후 실행하지 않았다.

2026-11-17 · 0.5.14.0 PC 지도 기본/전체 보기(IMPLEMENTED, 화면 미검증): 운행 지도 오른쪽 위에 기본/전체 전환을 추가했다. 기본은 기존 운영 지도·선택 차량 추적 그대로이고, 전체는 지도 영역을 차량 ID 순으로 나눠 차량별 추적 카메라(V01~V03)를 나란히 보여 준다. 전체에서는 지도 투영 오버레이(차량 핀·경로 선·혼잡 예상)를 숨기고 칸마다 차량 상태·속도 배지를 표시하며, 휠은 공통 추적 거리만 바꾼다. 선택·추적 상태와 차량 Transform·센서·주행 명령은 건드리지 않는다. 식생 표시 거리는 전체 보기 카메라 위치도 함께 고려한다. Unity 6000.3.21f1 Roslyn으로 변경 어셈블리 6개 컴파일 오류 0건. PlayMode 시험(`FleetViewShowsEveryVehicleSideBySideAndRestoresTheSingleView`) 실행, 실제 화면 확인, 카메라 3대 동시 렌더링의 FPS·배치 수 측정은 하지 않았다.

2026-11-16 · SQLite 물리 운송 복원: 명시적 저장 옵션, 새 관측 후 같은 구간 재계획, 저장 장애 시 제어 거부를 추가했다. 관련 Python 58개 통과 및 실제 Unity 서버 종료 후 동일 요청 완료/차고 복귀 1회 확인. Docs/SERVER_RECOVERY.md 참고. 자동 서버 재기동·다중 서버·모바일 복원은 미구현/미검증.

2026-11-09 · 0.5.5.0 LiDAR 지면 분리: PC 차량이 physical protocol 6으로 360×7 원시 거리 영상(`ranges_mm`)·채널 고각·센서 오프셋·WheelCollider 접지 평면만 보내고, Python `lidar_ground`가 열별 경사 연속성과 같은 채널 거리 불연속으로 지면/장애물을 나눈다. Unity 지면 평면 필터·`hit.normal`·`entity_class`는 제어 경로에서 제외했다. 합성 언덕/요철에서 오검출 0, 보행자 크기 12m 이상 검출은 합성 고정 데이터 결과이며 실제 캠퍼스 주행 검증은 하지 않았다. 언덕 위 낮고 넓은 장애물은 7.6m에서야 보이는 수직 분해능 한계가 있다. 정석학술정보관→60주년 현장 재현에서 찾은 회전 중 반경 정지(연석)와 교차로 회전 시 직진 sweep 오판을 회전 호 차체 궤적·경로 corridor 검사로 고쳤고, 수정 후 PC Play 실주행 2회 모두 해당 구간 정지 0회였다. 상세는 `Docs/ADR/0014-lidar-raw-range-protocol6.md`.

2026-11-09 · 0.5.7.0 도로 혼잡 예상: 다섯 시간대 합성 prior로 구역 밀도와 도로 209개의 주의/회피 등급을 계산해 웹과 Unity PC 지도에만 표시한다. "다음 혼잡 시간대" 버튼은 혼잡 예상 시각만 옮기고 운행 시계는 그대로 둔다. 실측/센서 혼잡, 경로 비용 반영, 모바일 표시는 없다. 상세는 `Docs/CROWD_PRIOR.md`를 따른다.

2026-11-02 · 미커밋 관제/횡단 보완: 5호관 앞 연석·보도 반환으로 자동 인지 화면이 반복 켜지는 조건을 수정했다. 정적 반환의 서버 전송과 실제 위험 제동은 유지한다. 보행자 버튼은 follow 중에만 표시하고 화면 안내를 제공하며, 도로 양쪽 경계·연석 높이를 따라 횡단한다. 차량 대기/이동/양보 상태를 속도 패널에 함께 표시한다. 날씨 전환 시 이전 파티클을 즉시 제거하고 눈 입자 크기를 1.8배로 적용했다. Unity 관제/센서·COZY·보행자 10개 및 Python TTC/LiDAR 68개 통과. 실제 V01→5호관 도착 기록은 중간 사용자 보행자 생성이 포함된 실행이며 무장애물 통제 실험이 아니다. [변경·검증·한계](OPERATOR_ENCOUNTER_FIX.md)를 따른다. 커밋·버전 증가는 하지 않았다.

2026-10-31 · 미커밋 보행자 Idle 보완(VERIFIED: 독립 Unity PlayMode): 기존 5초 대기·횡단 위치·속도를 유지하고 횡단 전용 Idle에 몸/어깨 대기 및 Head/Neck 좌우 확인 동작을 적용했다. 원본 에셋은 보존하며 Resources/CrossingVisual에만 AnimatorOverrideController를 연결한다. 스폰 프레임에 대기 상태를 초기화하고 기존 Walking 전환으로 이어진다. Unity 6000.3.21f1 batchmode `PedestrianSpawnTests` 2/2 통과(5초 위치 유지·실제 머리 관절 양방향 회전·Walking 전환·중복 방지·기존 trigger/LiDAR/제거) 및 네 장의 렌더 캡처 시각 확인. 근거: `artifacts/validation/2026-10-31-pedestrian-idle/`, [상세](PEDESTRIAN_SPAWN_TEST.md). 캠퍼스 실제 운행·Player/모바일·성능은 이번 검사에서 미검증이다. 커밋·버전 증가는 하지 않았다.

2026-10-30 · 미커밋 TTC 차체 궤적/재출발 수정(PARTIAL: 전체 경로 정상 아님): 측정된 root 차체 앞뒤 길이와 현재 조향/변화율을 전달해 예상 차체 범위로 TTC를 검사한다. 5회 연속 안전 관측과 제동/재출발 속도 기준을 일치시키고 보행자 점유 중 정지를 유지한다. 초기+남은 42개 차량/목적지 요청 조합은 16도착·18정체·8경로거부, V03 후문 비교 14건은 8도착·6거부였다. V01 약 1.92km 및 후문 V03 약 2.54km의 실제 주행에서 LiDAR 대기 전환 0회였으나, V03 서쪽/V02 기숙사2 접근은 예상 차체 여유가 기존 0.2m 미만이라 제동을 유지했다. 기숙사1·2·3은 도착하지 못했고 파생 정체/거부를 미주행 경로 검증으로 세지 않는다. 최신 화면 상태의 실제 보행자 정지/재출발 PASS(조기 출발/Collider 겹침 없음), Python 440통과·기존 지도 재생성 차이 3실패, TTC 선택 검사 68통과(WebSocket은 전체 실행에 포함). 시험용 차량 격리/이동은 종료 때 원복했다. [원인·범위·원본](TTC_CORRIDOR_FIX.md)을 따른다. 커밋·버전 증가는 하지 않았다.

2026-10-30 · 미커밋 LiDAR 감지 화면 수정(VERIFIED: 독립 카메라/URP 렌더 회귀): 점군 표시가 전역 Renderer·Terrain을 숨기고 Main Camera를 검정색으로 바꾸던 처리를 제거했다. 현재 추적 차량의 점군 표시가 활성화된 동안 해당 관제 출력 카메라에만 URP saturation=-100 흑백 효과를 적용한다. 전경·다른 차량·별도 카메라는 색상을 유지하고 렌더 종료/마지막 감지 해제 시 기존 후처리·Volume mask를 복구한다. 센서·제동·Physics 입력과 UI는 변경하지 않는다. Unity 6000.3.21f1 PlayMode LiDAR/보행자 회귀 8/8 통과: 실제 URP 렌더 픽셀의 회색·밝기 유지/다른 차량의 색상 유지와 다중 감지·추적 해제·카메라 설정 복구를 검사했다. 기존 관제 카메라 회귀도 4/4 통과했다(`camera-playmode.xml`). 근거: `artifacts/validation/2026-10-30-lidar-monochrome/playmode.xml`, `detected-follow.png`, `other-vehicle.png`. 실제 캠퍼스 전체 운행·PC/모바일 Player·FPS/배치/메모리 비용은 이번 변경에서 미검증이다. 흑백 후처리 비용의 성능 개선을 주장하지 않으며 커밋·버전 증가는 하지 않았다.

2026-10-29 · 무장애물 확대 검증(PARTIAL/잔여 문제): V01 도서관 경로 제동과 V03 서쪽 출발 반복 정체를 재현했다. V02는 완료한 후문·2호관·60주년 3건에서 LiDAR 대기 전환 0회였다. 42건 중 18건의 완료 상태를 기록한 뒤 동시 UI 작업의 재컴파일로 중단됐다. 전체 402개 차로의 2D 건물 여유 검사에서 12개 차로 후보를 찾았으며 실제 전체 LiDAR/물리 검증과 구분한다. 전체 정상 판정은 불가하다. [범위·원본·한계](CAMPUS_NO_OBSTACLE_VALIDATION.md)를 따른다. 운행 판단의 추가 수정·커밋·버전 증가는 하지 않았다.

2026-10-29 · 미커밋 PC UI 정리(VERIFIED: 독립 UI/물리 속도 입력 회귀): 지도 상단 환경 상태 문구를 제거하고 배차/경로 선택을 지도 하단 왼쪽, 선택 차량용 보행자 버튼을 하단 오른쪽으로 이동했다. 추적 차량의 Rigidbody 속력을 km/h로 표시한다. 오른쪽 대기열을 확장해 서버 queue 순서의 요청 ID·출발/목적지를 스크롤 표시한다. Unity PlayMode 5/5 통과 및 3840×2160 UI 캡처 확인. 실제 캠퍼스 운송·모바일/Player·성능은 이번 변경에서 미검증이다. 근거: `artifacts/validation/2026-10-29-operator-bottom-toolbar/`. 커밋·릴리스·버전 증가는 수행하지 않았다.

2026-10-29 · 미커밋 LiDAR 바닥 오검출 수정: 실제 V01 운행에서 오르막의 보도 표면·연석 윗면이 unknown 장애물로 전송되어 제동/재출발하는 현상을 기록했다. 기존 수평 바닥 필터를 보존하고 ego WheelCollider 접촉점/법선으로 노면 경사를 보정한다. 수직 면·돌출 장애물 감지와 실패 시 제동은 유지한다. Unity 센서/환경 UI 5개 및 Python LiDAR 비-WebSocket 31개 회귀 통과. 진단 원본·상세 범위는 [LiDAR 바닥 필터](LIDAR_GROUND_FILTER.md)를 따른다. 커밋/버전 증가는 하지 않았다.

2026-10-29 · 미커밋 Unity 모바일 LAN 연결(PARTIAL): PC 자동 서버의 LAN 수신, 기존 Mobile_Bootstrap/Mobile_Passenger의 주소 입력·저장·호출·자기 요청 상태·취소·동일 명령 재시도를 연결했다. 별도 모바일 웹 UI는 추가하지 않는다. Unity 주소 EditMode 10개와 모바일 실제 HTTP PlayMode/지도 연결 회귀 2개가 통과했다. 같은 PC의 LAN IP를 통한 공유 세션·중복 방지·가상 시간 완료를 검증했으며 휴대폰 실기기 및 실제 물리 운송 완료는 미검증이다. 상세와 재현은 [모바일 LAN 시연](MOBILE_LAN_DEMO.md)을 따른다. 버전·릴리스 완료를 의미하지 않는다.

2026-10-29 · 0.5.6.0: PC 날씨 토글을 CampusTerrain의 기존 COZY 3.6.23에 연결한다. 프로젝트용 맑음/비/눈/안개 프로필과 수동 단일 가중치 고정으로 자동 예보/무작위 전환을 차단한다. 시간·카메라·공유 원본 에셋은 보존하며 실제 물리 악천후 검증은 별도다.

2026-10-29 · 미커밋 카메라 정리(VERIFIED: 씬 구성/카메라 회귀): CampusTerrain의 실제 Camera·AudioListener는 `Main Camera` 각 1개로 통합하고, Car/Human/Campus overview의 위치·회전·화각과 초기 활성 상태는 CinemachineCamera 3개에 보존했다. 관제 지도·차량 추적은 기존 Brain을 재사용하며 Priority 100으로 씬 시점(10)보다 우선한다. 관제 제거 시 기존 Brain 설정과 씬 시점을 복구하고, 근접 시점의 far clip이 지도에 상속되어 잘리는 것을 막는다. 지형 씬 생성 도구에도 같은 변환을 적용했다. Unity 6000.3.21f1 `PcCameraRegressionRunner.Run()`의 PlayMode 카메라 테스트 4/4 통과(지도 이동/확대/회전·차량 추적·진동 완화·공유 Brain 재사용/복귀·지도 far clip). Editor에서 변환을 두 번 적용해 Camera 1/AudioListener 1/CinemachineCamera 3 및 중복 생성 없음을 확인했다. 근거: `artifacts/validation/2026-10-29-single-camera/playmode.xml`. PC/모바일 Player 빌드와 FPS/배치/메모리 성능은 미측정이며 성능 개선 완료로 간주하지 않는다. 커밋·릴리스·버전 증가는 수행하지 않았다.

2026-10-29 · 0.5.5.0: PC 사이드바 주행 환경 탭에서 날씨/노면 토글 그룹을 제공한다. 기존·후속 연결 센서에 공통 적용하고 실제 일치 센서 수/관측거리/불일치/운행 보류를 표시한다. 서버 수신 확인과 구분하며 상세는 [날씨 정책](WEATHER_DRIVING.md)을 따른다.

2026-10-29 · 0.5.4.0: LiDAR 합성 날씨별 거리 제한·스캔 누락과 노면별 감속/정지 정책을 추가한다. 결빙/미확인 노면은 보류하며, 날씨 변경 후 연속 정상 관측을 확인한다. 실측 센서/타이어 모델이 아니며 상세는 [날씨 정책](WEATHER_DRIVING.md)을 따른다.

2026-10-31 · 0.5.3.2: Unity 재연결 PlayMode 1개 및 Python 관련 22개 통과. 시험용 Vehicles 모듈/Python 실행 진단을 보완하고 지도 manifest의 프로젝트 버전 누락을 정정했다. 실제 차량 프리팹 주행 검증은 남는다. 근거: artifacts/validation/2026-10-31-reconnect.

2026-10-29 · v0.5.3.0 기반 미커밋 통신 보완: protocol 5 관측을 연결 세대별로 분리해 재연결 직후 오래된 위치의 전송을 방지한다. 서버 관련 시험 22개 및 합성 위치 TCP 재연결 검사는 통과했다. 신규 Unity PlayMode 시험은 라이선스 연결 오류로 실행 결과를 확보하지 못했으며 물리 검증 완료가 아니다. 상세: [통합본 재연결 시험](transport_week9_integrated_reconnect.md).

2026-10-28 · 0.5.3.0 PC LiDAR 시험: 기존 PC Additive 운행 차량 3대에 360×7/15m/10Hz 지속 관측과 protocol 5를 연결한다. TTC/정지거리 제동, 5개 연속 clear scan 후 재출발 및 조우 시 기존 점군 연출을 자동 표시한다. 새 `campus_lidar` 프로필은 최대 18km/h다. 관제 UI를 유지하며 객체 Transform/실제 속도를 Python에 전달하지 않는다. RRT는 비실행 후보이며 실제 회피 궤적·동적 충돌 검증은 남는다. 향후 트리거가 물리 Collider를 생성하면 관측 경로가 처리하며 생성 버튼 자체는 추가하지 않았다. 상세 범위/시험은 `Docs/WEEK8_INTEGRATION.md`를 따른다.

프로젝트 0.5.3.0 · 2026-10-28: 8주차 소스 통합과 PC LiDAR 시험을 반영한다. 가져온 과거 v3 snapshot gateway는 실제 PC protocol 5 채널과 별개다. RRT 실제 회피 주행과 전체 운송/성능 완료를 의미하지 않으며 검증 범위는 `WEEK8_INTEGRATION.md`를 따른다.

프로젝트 0.5.2.0 · 2026-10-27 커밋 체크포인트: 아래 0.5.1.0 기반 미커밋 표시는 개발 당시 기록이며 이번 커밋에 포함한다. 현재 변경과 최종 검증은 CHANGELOG.md의 0.5.2.0 항목을 따른다. 과거 실행 자료의 버전은 보존한다.

2026-10-27 · 프로젝트 0.5.1.0 기반 미커밋 다중 요청 수정: 실패한 왕복 경로 후보의 1초 재시도 시간이 다른 후보 계산 중 만료되면 앞선 후보만 반복 평가해 매칭에 도달하지 못하는 결함을 회귀 테스트로 재현했다. 현재 검토의 모든 후보를 매칭에 사용한 뒤 실패 후보를 재시도하도록 수정했다. FIFO/Greedy/Hungarian 각각 초기 3대 및 이미 1대 운행 중인 조건을 검사했다. `physical_dispatch_diagnostics.candidate_failures`에 요청별/차량별 실패 사유를 추가하고 가상 배차가 물리 실행기의 대기 사유를 덮어쓰지 않도록 했다. 관측 유효성·경로·배터리 제약은 유지한다.

검증: `python -m pytest backend/tests/test_physical_dispatch.py backend/tests/test_physical_battery.py backend/tests/test_external_execution.py backend/tests/test_unity_drive.py backend/tests/test_drive_protocol4.py -q -p no:cacheprovider` 49개 통과(기존 Starlette 경고 1개). 변경 Python 4파일의 Ruff 필수 오류 검사(`--isolated --select E9,F63,F7,F82`) 및 `git diff --check` 통과. 전체 Ruff 규칙은 기존 스타일/미사용 변수 등을 보고해 통과로 간주하지 않는다. Unity 소유 서버 재시작 후 실제 60주년→비룡플라자 요청 3건이 각각 다른 차량에 배정됐다. 시뮬레이션 1.60초에 V01/V02/V03 약 3.66/3.77/3.35m 이동 및 12.63/16.21/16.18km/h를 확인했다. 근거: `artifacts/multi_vehicle_dispatch/fixed-before.json`, `fixed-three-driving.json`. 당시 사용자가 경험한 경로 조합은 없어 같은 현상의 직접 원인으로 확정하지 않는다. 장애물 비활성 개발 프로필을 유지한 동시 출발 검사이며 다중 차량 충돌 조정·전체 운송 완료·성능 검증은 아니다. 커밋/릴리스는 수행하지 않았다.

프로젝트 0.5.1.0 · 2026-10-27 커밋 체크포인트. 아래 미커밋 표시는 개발 당시 기록이며 이번 커밋에 포함한다. 과거 실행 버전과 검증 범위는 소급 변경하지 않는다. 커밋 검증: 기존 의존성 경로에서 `python -m campus_sim.map_builder` 재생성 및 `python -m pytest backend/tests/test_release_version.py -q -p no:cacheprovider` 1개 통과, `node --check backend/src/campus_sim/web/app.js` 통과. 전체 backend 및 물리 운행 대상 회귀는 장시간 실행 후 중단해 결과 미확정이며 통과로 간주하지 않는다. 기본 Python의 의존성 누락과 재생성 전 지도 입력 해시 불일치는 실행 경로 정정 및 기존 빌더 재생성으로 해소했다.

2026-10-27 배차 후 무한 대기 수정(미커밋, 해당 결함 VERIFIED): Unity MCP에서 세 차량의 연결·접지는 정상이나 `No automatic mission`, 60주년→비룡플라자 요청은 QUEUED인 상태를 확인했다. 물리 배차 후보 캐시가 매 관측의 Transform 부동소수점 오차를 차량 형상 변경으로 판단해 첫 후보를 반복 계산했다. 형상 비교에 절대 수치 허용 오차 1e-4(m/rad)를 적용하고, 경로 계산 중 관측이 잠시 오래되어도 계산 후보를 보존한다. 실제 배차/출발의 최신 관측 검사와 경로 제약은 유지한다. 상태 응답에 후보 수 진단을 추가하고 임무 시작 실패 사유를 보존한다. 관련 pytest 42개 통과(기존 Starlette 경고 1개); 수치 오차/실제 형상 변경/일시적 stale 회귀 3개 포함. 실제 새 세션에서 같은 요청을 V02에 배정해 TO_PICKUP/DRIVING, 시뮬레이션 3.67초 시점 실측 16.74km/h와 위치 이동을 확인했다. 근거: `artifacts/dispatch_wait_fix/before.json`, `after-start.json`. 검증 명령: `python -m pytest backend/tests/test_physical_dispatch.py backend/tests/test_physical_battery.py backend/tests/test_external_execution.py backend/tests/test_unity_drive.py backend/tests/test_drive_protocol4.py -q -p no:cacheprovider`. 기존 장애물 비활성 시뮬레이션 프로필을 유지했으며 전체 운송 완료·모바일·성능 검증을 의미하지 않는다. 커밋/릴리스 버전 증가는 수행하지 않았다.

프로젝트 0.5.0.0 · 2026-10-27 미커밋 추가: Unity Edit Mode에서 정류장·허브 마커를 이동·저장하고 Play하면 Python 지도 재생성·검증·서버 지도 동기화 후 실행한다. 같은 종류·ID의 포인트는 유지하고 쉼터 14개·차고 3개를 각 포인트의 자식으로 연결했다. 지도 갱신 후에도 모델 ID와 로컬 배치를 보존한다. 도로 밖 위치와 사용 중인 서버의 지도 교체는 거부한다. 차량·스폰은 별도이며 이동지원 접근성을 자동 승인하지 않는다. 상세: `Docs/STOP_HUB_EDITING.md`.

2026-10-26 허브 차고·배차·배터리 후속(미커밋, PARTIAL): 정문/후문/운동장 옆 주차장에 개방형 차고 3개를 만들고 V01/V02/V03 WheelCollider 차량을 각 차고의 기존 도로 위에 초기 배치했다. 세 차량의 `PARKED`/fresh WebSocket 연결을 확인했다. Unity의 FIFO/Greedy **드롭다운**이 웹과 같은 배차 정책을 바꾸며, 실제 물리 배차에도 요청/가용 순서 또는 공통 비용·우선순위 기반 선택을 적용한다. 후보 왕복 계획은 한 tick에 한 후보씩 계산해 제어 관측을 막지 않고, 실제 출발 직전 최신 pose를 다시 검사한다. 웹 공통 2,000Wh/15% 예비량/1,000W 충전 정책을 실제 이동 거리·차고 정차 관측에 연결하고 Unity 카드에 SOC/충전 상태를 표시했다. 직접 지정한 주행도 에너지를 소모한다. 관련 주행/배차/웹/배터리 회귀 **158개 통과**(의존성 deprecation 경고 1개).

실제 Greedy 요청(60주년→비룡플라자)은 후문 V02를 선택해 픽업·회차·하차했다. 복귀 중 기존 하이테크 외벽/도로 겹침이 재현되어 원본 에셋을 보존한 별도 메시로 서쪽 외벽과 MeshCollider를 함께 보정했다(서쪽 X 경계 281.614→291m, 동쪽 경계 유지). 차량 이동 없이 같은 임무가 재개되어 후문 차고 도착·예약 해제·충전 전환을 확인했다. 약 60.39초 동안 16.67Wh 충전됐으며, 이 실행에는 진단 정지가 포함되어 전체 소요시간을 성능 비교로 사용하지 않는다. 근거: `artifacts/high_speed_drive/garage-final-V02.csv`, `garage-charging-final.json`, `garage-dropdown-charging.png`, `hitech-clearance-saved.json`. 전체 거점 왕복과 다중 차량 충돌 조정, 모바일 성능은 미검증이다. 상세: `Docs/HOME_GARAGES.md`.

그보다 앞선 V01 연속 검증은 정문 차고→60주년 픽업→비룡플라자 하차→정문 차고 복귀를 완료했다(`cusp-service-progress.json`, `cusp-service-anniversary-biryong.csv`). 승객 요청 COMPLETED 후 READY와 예약 해제를 확인했다. 후속 코너 제한은 경로 검증 모드에서 2.4→3.6m/s²로 높여 동일 곡률 속도 상한이 약 22% 증가한다. 실제 V02 운송 구간은 회차 포함 약 81.67초였으며 모든 경로의 22% 시간 단축을 뜻하지 않는다.

2026-10-26 회차 구간 재계획 진단(미커밋, PARTIAL): 조향 여유 반경을 2.0/1.5/1.35/1.15배 순서로 검사하고, 방향 전환 정지 시 실제 후륜 축 pose에서 다음 구간을 cubic 곡선으로 다시 맞춘다. 조향 곡률과 차체 전체 도로 경계 검사를 통과한 경우만 출발한다. 매우 작은 오차에서는 기존 검증된 원호를 유지하며 큰 오차에서 재계획 불가 시 정지한다. 실제 실패 자세 재현을 포함한 관련 Python 69개 검사 통과. 별도 초기 자세(60주년 도착 실측 pose)를 사용한 Unity 진단에서 회차를 완료하고 후속 경로 39.82km/h 주행을 확인했다(`cusp-progress.json`, `turn-cusp-fixture.csv`). 전체 승객 운송/차고 복귀 완료와 구분한다.

2026-10-26 회차·표시 후속(미커밋, 검증 중): 실제 계측에서 기존 회차가 최대 조향각 30°에 포화되어 오차 보정 여유가 부족했다. 차체 전체가 도로 안에 드는 조건을 유지하면서 최소 반경의 1.5배, 1.35배, 1.15배 순서로 가능한 회차를 선택하도록 변경했다. 관련 회차/운송 15개 테스트 통과 후 별도 초기 자세의 Unity 회차 진단을 진행한다. 이 진단은 전체 운송이나 자동 복구 성공으로 세지 않는다. 차량 추적 화면의 허브 이름표 숨김은 컴파일과 실제 화면에서 확인했다(`hub-follow-result.json`: following=true, hub_pins=3, shown=0; `hub-follow-hidden.png`). 정류장 shelter 외형은 이동 가능하지만 정차 좌표는 Python Stop/도로 연결을 별도로 수정해야 한다.

2026-10-25 사용자 주행 피드백 후속(미커밋, 검증 중): 60주년→비룡플라자의 826m 전진 우회를 회차 비용과 비교해 약 351m+회차 8m로 줄이는 선택을 추가했다. 경로 검증 모드 코너 횡가속도 제한 1.2→2.4m/s², Unity 휠 조향 변화 상한 120°/s를 적용했다. 첫 실제 재주행은 픽업까지 약 118초→102초로 단축됐으나 회차 끝 자세 오차로 정지했다. 가상 원호 목표 보완 후에도 실제 짧은 후진 구간 끝에서 약 19° 방향 오차로 정지했다. 후속으로 원호 곡률 feedforward + 횡오차 + 전진/후진 방향별 heading feedback으로 바꾸고, 조향 지연/진입 방향 오차를 포함한 관련 테스트 24개를 통과했다. 재주행 검증이 남아 있으며 완료로 판정하지 않는다. 앞선 UI 운송은 하차 완료 후 복귀 중 하이테크 건물 충돌체에 막혔다. V01 정문 차고 복귀와 전체 경로 검증은 이 결함을 포함해 계속 진행한다.

2026-10-25 Unity 요청 UI 연결(미커밋, PARTIAL): PC 우측 패널에 웹과 같은 출발/도착 거점, 승객 이동/물품 배송, 인원/적재량, 요청 접수와 상태 표시를 추가했다. 별도 탭에서 기존 차량 목적지 직접 지정과 30/40/50km/h 설정을 유지한다. `/v1/demo/requests`에 Landmark ID를 전송하고 불확실한 통신 실패의 재시도에는 동일 command_id/본문을 재사용한다. 대기열/요청 목록은 서버 객체 배열 형식으로 읽는다. Unity 컴파일 및 3840×2160 화면 확인 후 UI에서 접수된 60주년→비룡플라자 요청(owner_id=unity-operator)의 V01 배차와 실제 39.82km/h 이동을 확인했다. `request-ui-guard.json`에서 예약 중 목적지 변경 호출 전후 IsDriving=true 유지 및 차단 안내를 확인했다. 근거는 `artifacts/high_speed_drive/request-ui-before.png`, `request-ui-live-state.json`, `request-ui-guard.json`. 이 시점에는 해당 요청의 하차·복귀, 배송/재시도/전체 거점 검증이 아직 남아 있다. 모바일 요청 폼은 미연결이다.

2026-10-25 관측 기반 승객 운송(미커밋, PARTIAL): FIFO 물리 실행기를 연결하고 Unity V01의 출발→도서관 픽업→하이테크 하차→3점 회차→정문 복귀를 실제 Physics 관측으로 완료했다. 총 1,915.93m, 최고 40.63km/h, 요청 COMPLETED 및 복귀 후 예약 해제를 확인했다. 18,742개 표본에서 Cinemachine 차량 추적 유지, 네 바퀴 동시 비접지 0회였다. 30~40km/h 카메라 높이 진동 RMS는 4.18mm(1초 이동 평균 제거)이며 승차감 합격 판정은 아니다. 근거: `artifacts/high_speed_drive/physical-passenger-library-hitech.csv`, 동일 이름 `-summary.json`, `passenger-status.json`. 기존 공통 회귀 155개 통과 후 운송 예약 상태 전달·수동 목적지 변경 충돌 방지를 추가하고 관련 28개 테스트를 통과했다. protocol 1~3 응답 형식은 유지하며 protocol 4에 `transport_phase`를 추가한다. 물리 자동 충전, V02/V03 물리 운송, 전체 거점 경로, Unity 승객 요청 폼은 미완료다. 아래 실행 경계 미연결 기록은 실행기 연결 이전 상태다.

2026-10-25 실제 요청 실행 경계(미커밋, PARTIAL): `create_request(external_execution=True)` 요청을 가상 배차/가상 충전 시점/가상 희소 차량 비용에서 제외한다. 기본 접수 경로는 변경하지 않았다. `preview_mission`은 회차 포함 경로를 임시 차량으로 계산하며 live ego·임무·시계를 보존한다. 공통 요청/배차/배터리/주행 151개 테스트 통과 후 충전·희소성 분리 보완에 대해 관련 78개 재검사도 통과했다. 실제 배차 실행기와 UI 요청 연결은 아직 미연결이며 `Docs/ADR/0010-observed-request-execution.md`에 후속 상태 전이 요구를 기록했다.

2026-10-25 회차 연결 및 실제 주행(미커밋, PARTIAL): `TurnController`와 `physical_turn.py`를 통해 전진 경로가 없을 때만 직선 도로 폭/앞뒤 여유 안에서 3점 회차를 계획하고, 이후 목적지 경로 생성까지 확인한다. 관측 기반 추종·3회 연속 정지 확인 후 방향 전환·도로 경계 이탈 시 정지를 구현했다. 관련 Python 검사 55개 및 회차 후 경로 재개 폐루프 검사를 통과했다. Unity 출발점→하이테크→실제 3점 회차→도서관 도착 1,491.29m/최고 50.61km/h를 계측했다. 회차는 약 18초/최고 2.16km/h였다. 전경 카메라 전환으로 보이는 높이 급변이 포함되어 카메라 진동 완료 판정은 하지 않았다. 전체 오프라인 경로 감사는 134/183개 통과이며 전체 거점·승객 물리 배차는 미완료다. 웹 회차 상태 표시를 추가했고 JS 구문 검사는 통과했으나 새 표시의 웹 렌더 검증은 미수행이다.

2026-10-25 Physics protocol 4(미커밋, PARTIAL): 후륜 축 오프셋과 후륜 중심 기준 보수적 차체 반길이를 Unity에서 측정해 전달한다. 음수 속도는 schema_version=4/`MANEUVER` 상태에서 -5km/h까지 허용하고 기존 protocol 1~3의 후진은 거부한다. Python 계약·스키마·회차 기하·기존 주행 51개 테스트 통과. Unity 컴파일 오류 없음 및 MCP 실연결을 확인했고, 저장된 실관측의 Python/JSON Schema 검증도 통과했다(`artifacts/high_speed_drive/protocol4-observation.json`: 반폭 0.4600m, 반길이 1.5500m, 후륜 오프셋 -0.6500m). 실제 후진 명령 생성/회차 상태기계/배차 연결은 아직 미구현이다. 계약 결정과 호환성은 `Docs/ADR/0009-physics-reverse-protocol.md` 참조.

2026-10-25 추가 검증(미커밋, PARTIAL): 출발점→하이테크 실제 주행은 848.80m/최고 50.58km/h/목적지 도착으로 확인했다. 전체 거점 후속 경로 생성 감사는 예상 도착 pose 기준 183개 중 111개만 통과했으며 일부 거점의 재출발이 막힌다(`Docs/LANE_MODEL.md`, `artifacts/high_speed_drive/all-stop-route-audit.json`). 전체 물리 배차는 미완료다. UI의 경로 접수 실패가 5초 후 접수 대기로 되돌아가던 오류를 수정했고 Unity MCP에서 `Unknown Stop candidate` 거부 응답 후 실패 안내 유지/`driving=False`를 검증했다(`rejection-check.json`). Unity 컴파일 오류 없음. 접수 실패 시 제동은 유지하며 다음 요청 때 안내를 초기화한다.

프로젝트 버전 **0.5.0.0** · 2026-10-23. 이 문서는 현재 checkout을 기준으로 하며, 과거 검증 기록과 현재 단계 판정을 구분한다. 근거가 없는 기능은 완료로 표시하지 않는다.

2026-10-25 정류소 시각화(미커밋): CampusTerrain의 STOP 후보 14개 옆에 지붕·벤치·한글 이름판이 있는 시각용 정류소를 추가했다. `Campus/Server Map/Build Stop Shelters`에서 재생성하며 기존 Stop 좌표와 서버 지도는 유지한다. 4.5m 측면 배치는 합성 시각화 오프셋으로 실제 시설 위치·접근성 검증이 아니다. 충돌체 0개 및 씬 저장을 MCP로 확인했고 도서관 정류소 화면에서 이름판 배치를 검토했다(`artifacts/high_speed_drive/shelter-preview.png`). 공유 프로젝트 재질과 고정 메시 Static Batching 설정을 사용하고 그림자는 끈다. PC/모바일 FPS·배치 수·메모리 실측과 전체 정류소의 주변 지형 시각 검토는 미수행이다.

2026-10-25 도로 평활화: 도로 영역만 사용하는 높이 피팅의 경계 연속성과 좁은 도로 수치 안정성을 보완하고 MCP로 도로 15개를 재베이크했다. 독립 수치 검사 8개와 최종 정적 형상 검사 통과, 70,155개 지점에서 지형 관통 0/메시·충돌면 불일치 0. 경사 10% 초과 면적은 최초 838.896m²에서 595.353m²로 감소했다. 전체 자동 운송/모바일/성능 검증과는 구분하며 상세와 한계는 [도로 요철 보정 기록](ROAD_SURFACE_SMOOTHING.md)을 따른다.

2026-10-23 최신 변경: 차량별 자동 운행 중지 UI·API를 제거하고, 운행에 영향을 주지 않는 추적 해제/재추적을 추가했다. 차로 운행의 직선 최대 속도는 18km/h이며 곡률·도로 제한·남은 거리·센서 제약을 함께 적용한다. 이전 중지 API의 제거로 프로젝트 B를 증가했다. 아래 항목은 각 단계의 당시 범위를 기록한다. 최종 검증은 artifacts/pc_auto_0.5.0.0 및 artifacts/pc_operator_0.5.0.0에 기록한다.

2026-10-23 차로: 기존 도로 에셋 합성 폭에서 우측 차로/교차로 연결을 계산하고 실측 차량 Collider 폭으로 차로 경계를 검사한다. 정적 지도 그래프와 원본 에셋은 변경하지 않는다. 물리 protocol 2에서 차로를 사용하며 protocol 1은 기존 중심선 Baseline을 유지한다. 근거와 제약은 Docs/LANE_MODEL.md 및 artifacts/lanes_0.4.10.0 참조.

2026-10-23 자동 경로 운행: Python 제어와 Unity WheelCollider를 별도 WebSocket 프로토콜로 연결한다. 자기 위치/속도/heading·차량에서 측정한 wheelbase·전방 Raycast 거리만 사용하고 타 객체 실제 Transform은 보내지 않는다. 동일 demo 세션 웹에 실제 물리 위치를 표시하며 수동 운전은 없다. 시간 기반 승객 배차와 분리된 목적 Stop 후보 자동 경로 운행이며 상세/검증은 Docs/UNITY_PHYSICS_AUTODRIVE.md를 따른다.

2026-10-23 PC 카메라: 기존 CampusTerrain의 V01 차량을 명시적 ID로 Cinemachine 3.1.7에 연결했다. 차량 버튼으로 추적하고 운영지도에서 드래그 이동·우클릭 회전·휠/버튼 확대 및 전체 보기/Esc 복귀를 제공한다. V02/V03은 웹 시연 데이터만 있으므로 Unity 미연결로 표시한다. 사용자의 추가 지시에 따라 수동 운전 UI와 Editor 방향키 입력을 제거했고 명령 없는 차량은 제동 상태로 시작한다. 기존 SetDriveCommand API와 물리 모델은 유지하며 서버 경로를 실제 차량에 적용하는 기능은 이번 변경에 포함하지 않는다. 검증 증거는 artifacts/pc_operator_0.4.8.0에 기록한다.

2026-10-23 PC 진입: PC_Bootstrap이 로컬 Python 서버를 실행/재사용하며 CampusWorld → CampusTerrain 및 PC_Operator Additive 구조를 유지한다. PC fixture는 껐으며 차량 조작은 보류한다. 실제 Python/Unity/웹 세션 검증과 배포·종료 규칙은 `Docs/PC_SERVER_STARTUP.md`를 따른다.

2026-10-23 노드 단계: 기존 CampusTerrain에 웹과 동일한 노드 187개·허브 3개·Stop 후보 14개를 배치했다. 읽기 전용 HTTP 지도·동일 웹 세션 상태와 오프라인 snapshot을 추가했다. 차량 조작은 보류하며 WebSocket/센서/물리 운행 연결 완료가 아니다. 상세는 [서버 지도 안내](CAMPUS_SERVER_MAP.md)를 따른다.

2026-10-23 통합: main의 WheelCollider 차량 제어·제동·Anti-Roll·프리팹/씬과 decision의 Python 지도·알고리즘·웹 시연을 보존했다. 지도 해시는 개행 독립 schema_version=2로 수정했다. 이는 Python–Unity 운행 연결 완료를 뜻하지 않는다. 현재 검증 결과·명령·제약은 [통합 보고서](INTEGRATION_MAIN_DECISION.md)에 기록한다. 아래 10월 19일 이전 결과는 과거 실행 기록이다.

2026-10-18: 독립 세션 `/demo/`에서 OSM 기반 웹 2D 관제와 차량 3대 경로 재생, 요청·FIFO·배터리·충전, 1~300배속/정지/초기화를 연결했다. 전체 pytest 109개와 브라우저 요청·배차·충전·정지 흐름을 검증했다. Unity/물리/센서 완료 판정과는 구분한다. [시연 안내](WEB_DEMO.md)를 따른다.

기본 운용은 V01 정문·V02 후문·V03 운동장 옆 주차장이다. 차량별 픽업/복귀/충전·42개 거점-Stop 왕복 가능성과 FIFO를 검증한다. 배치는 실제 충전 설비나 주차 베이 승인이 아닌 기존 OSM 도로 노드의 합성 운용이다.

2026-10-19 추가: 웹 기본 경로 탐색은 A*이며 FIFO는 유지한다. 187개 노드 보기/선택 구간 Dijkstra 비교, 별도 합성 RRT/TTC 시각화 탭을 추가했다. 전체 backend 147개 테스트 통과. 실제 센서/제어 연결과 구분한다.

2026-10-19 추가: FIFO 기준선 외 Greedy/Hungarian을 공통 제약/비용/우선순위와 batch 접수에 연결했다. 웹 정책 선택과 동일 초기 상태의 독립 반복 비교/JSON 저장을 제공한다. 전체 backend 187개 테스트 통과. [비교 범위](DISPATCH_COMPARISON.md)를 따른다.

2026-10-19 추가: 16:9 메인 관제를 요약/상세로 재배치하고 상단 메뉴를 두 개로 정리했다. RRT/TTC 보조 화면에 독립 20Hz 합성 운동 실험과 재생·시간 이동을 추가했다. 기본 정적 우회와 횡단 보행자 감속/대기/재출발, tick 사이 충돌/실패 기록을 검증했다. 전체 backend 191개 통과. 실제 관제 차량의 회피·차량 간 경합·Unity 센서는 여전히 미연결이다.

## 2026-10-23 · Unity MCP 직접 Play Mode 재검증

- 실제 PC_Bootstrap 및 Mobile_Bootstrap을 Unity MCP로 실행하고 동일 CampusWorld→CampusTerrain Additive 로딩과 각 역할 씬을 확인했다. 별도 씬 생성·차량 조작은 없다.
- 재현한 문제: 실행 중 390×844→360×640 변경 시 카메라 aspect가 1.074617에 머물러 기대값 1.308140과 달랐다. HUD의 화면/안전 영역 변화 감지와 재맞춤으로 수정했다. 허브 라벨의 기준도 실제 Safe Area 크기로 바꿨다.
- Editor 모바일 검증이 background=false 상태에서 2프레임에 정지한 문제를 수정했다. Editor만 역할과 무관하게 백그라운드 실행하며 실제 모바일 OS 정책은 유지한다.
- 웹의 실제 Freesentation 7Bold(가중치 700)를 재사용하고 합성 Bold를 없애 겹쳐 보이는 글자 윤곽을 정리했다. 기존 SIL OFL이 적용된다.
- 서버 패키징의 stdout/stderr를 동시에 읽도록 수정했다. 256개 번들 파일을 잠가 82,418자 오류를 발생시키는 MCP 회귀 검사에서 4.823초 만에 실패를 반환했고 모든 잠금을 해제했다. 이후 전체 빌드는 성공했다.
- 렌더링 완료 프레임에 실행되는 MCP 캡처 진입점을 개발 검증 프로브에 추가했다. PC 1280×720·1024×768 및 모바일 390×844·360×640에서 잘림 0건, 카메라 비율 일치와 동일 run_id를 확인했다. 지도 XZ 최대 오차 0.00006824m, 노드 187/허브 3/Stop 후보 14개다. Python 대상 검사 6개와 최종 PC 빌드가 통과했다. 결과와 화면은 artifacts/mcp_ui_review_0.4.7.1에 기록했다.
- 한계: 실제 모바일 단말·노치·OS 회전 및 성능 검증은 수행하지 않았다.

## 2026-10-23 · 웹 스타일 네이티브 UI / 그래픽 확인

- PC 실서버 모드는 웹과 같은 헤더·4개 지표·운영 지도·요청 카드·대기열·3개 차량 카드 배치다. 읽기 전용 demo 응답의 실제 run/time/배차/탐색/배터리를 표시한다.
- 모바일은 사용자 참고 이미지의 캠퍼스 3D 지도 + 하단 호출 시트 구성이다. 출발/목적 후보 선택은 UI 내부 동작이며 서버 요청을 만들지 않는다. 차량 호출·운행·탑승 ETA는 보류다.
- PC는 웹 창이 앞에 있어도 공통 월드와 HTTP 상태를 갱신하도록 데스크톱 백그라운드 실행을 유지한다.
- 모바일 하단 시트/버튼/메뉴는 SafeArea 내부의 분리된 행에 배치했다. 카메라는 기존 Campus overview camera를 사용하고, 역할별 각도와 지도 범위에 맞춰 투영한다. 신규 씬을 만들지 않았다.
- 공통 로고와 Freesentation 글꼴을 웹 자산에서 재사용했다. WOFF2를 fontTools로 TTF 컨테이너 변환했으며 SIL OFL 원문을 Resources에 포함했다. 운영체제 한글 글꼴 의존성을 줄였다.
- Annyoung Car의 실제 누락 원인은 씬 인스턴스의 삭제된 VehicleWebSocketClient GUID(4f84e7f4abde4aef8964fb1f5dcb993a)였다. 이 고아 컴포넌트만 정리하고 기존 WheelCollider VehicleController와 물리 설정을 유지했다. 프리팹 클래스 식별자도 완전한 이름으로 정리했다.
- 회귀: Python 212개, Unity EditMode 57개, 실제 Python 기동을 포함한 PlayMode 3개 통과. 첫 PlayMode 시도는 열려 있던 그래픽 Player가 포트를 소유해 자동 기동 조건에서 실패했고, 검증 창 정상 종료 후 재실행하여 3개 통과했다.
- 그래픽 Player/모바일 Windows 미리보기 검증은 artifacts/client_ui_0.4.7.0에 기록한다. Unity MCP로 최종 빌드를 실행했고 Player 자체 캡처에서 PC 2560×1440, 모바일 780×1688 모두 텍스트 잘림 0건, 웹 API와 두 클라이언트의 run_id 일치를 확인했다. 선택적 com.unity.pipeline의 RuntimePipelineConfig 부재 경고가 있지만 BuildReport는 성공했고 이번 클라이언트 UI/HTTP 경로에서 해당 패키지는 사용하지 않는다. 모바일 실기기·Android/iOS 빌드, FPS/메모리 성능, 실제 차량 동역학은 이번 검증 대상이 아니다. 자동 기동 서버는 loopback 바인딩이며 LAN 모바일 배포는 별도 서버 바인딩/주소 설정이 필요하다.

## 인지한 미구현 사항: 차량 간 경로 충돌

2026-10-19 사용자 지적을 기록한다. **이번 기록은 인지 및 후속 검토 항목이며 구현 착수/완료를 의미하지 않는다.**

- 현재 차량별 A*/Dijkstra와 가상 시간 운행은 독립 실행이다. 동일 구간 동시 점유, 동일 차로 앞차 추종, 좁은 통로의 대향 진입, 교차로/합류부 경합을 조정하지 않는다.
- 웹의 가까운 차량 아이콘 위치 보정은 표시용이다. 실제 차량 간 안전거리 유지·양보·충돌 회피가 아니다. RRT/TTC 보조 탭도 관제 차량 운행과 연결되지 않았다.
- 물리적으로 분리된 차로가 확인된 구간과 공유 단일 차로를 구분해야 한다. 그래프의 정방향/역방향 간선만으로 두 개의 독립 차선이라고 판단하지 않는다. 도로 폭·차선·대기 위치·출구 공간은 OSM/Unity 자료와 검증된 overlay로 확인해야 한다.
- 후속 검토: 좁은 통로의 양방향 간선을 공통 자원으로 묶는 진입 예약, 동일 차로의 센서 기반 안전거리/TTC 감속·정지, 교차로 충돌 영역 예약, 출구 공간 확인, 교착 감지와 대기/재탐색. 점유 중인 자원은 예약 시간 만료만으로 다른 차량에 넘기지 않는다.
- RRT 후보가 예약·차로 제약이나 정지 판단을 무시하도록 연결하지 않는다. 계획 단계의 Reservation/CBS와 실시간 센서 안전 판단을 구분한다. 설계 기준은 `AGENTS.md` §9~10을 따른다.
- 현재 FIFO/Greedy/Hungarian 비교 결과는 차량 간 양보·정체 지연을 제외한다. 경합 처리를 추가한 후 모든 정책에 같은 제약을 적용해 비교를 다시 검증해야 한다.

## 단계별 상태

| 단계 | 상태 | 확인된 구현 및 남은 종료 조건 |
|---|---|---|
| M0 클라이언트 기반 | VERIFIED (범위 한정) | Bootstrap/Additive 씬, Windows/Android 빌드 프로필, DTO, WorldStateStore, 좌표 변환, fixture replay 및 PC/Mobile uGUI 기본 화면. Unity 6000.3.21f1에서 과거 기록된 EditMode 54/54와 PlayMode 1/1, 화면 smoke 결과가 있다. Android Player/실기기 검증은 아니다. |
| M0 Python 서버 기반 | PARTIAL | FastAPI/Pydantic, 메모리 요청/취소 API, FIFO와 OSM/Unity 형상 기반 가상 시간 실행. 기본 V01~V03 세 대, 테스트 187개 및 Ruff/format check 검증. 독립 OSM 웹 2D 시연 세션을 제공한다. 영속 저장, 인증된 principal/명령 충돌 방어, WebSocket/Unity 연결은 미완료다. |
| 지도 조사·표현 | PARTIAL | OSM/DSM 조사 자료, 기존 Unity 캠퍼스 장면 및 근사 Terrain/건물 표현이 있다. 서비스용 그래프/Stop 또는 통행·접근성 승인은 아니다. 개별 상태는 [지도 계획](MapResearch/PLAN.md)을 따른다. |
| M1 단일 차량 수직 흐름 | PARTIAL (실제 형상·가상 시간 실행) | 자체 Dijkstra/A*, 방향/평행 edge와 geometry 복원, FIFO·용량·Stop 접근성·세 구간 경로 확인, 픽업→시간상 완료→복귀 후 재배차. 정적 100 합성 OD를 Floyd–Warshall 기준과 대조했다. 웹 A* 왕복/196 OD 비교와 187개 노드 토글을 추가했다. 승인된 실제 운송 지도, 승하차 시간/도착 판정, Unity 주행은 없어 T01/T03 전체 통과가 아니다. 합성 배터리 소모·예비량·충전과 3대 차량 FIFO 가상 시간 운행을 추가했다. |
| M2 실제 지도·Stop·커버리지 | PARTIAL (형상 그래프·후보) | OSM/Unity 도로 59 way, 187 node, 402 방향 edge를 AEQD로 변환했다. 인벤토리 14곳 모두 Stop 후보와 정문 왕복 경로를 제공한다. 하이테크/생활관 1·2·3/역을 포함한 v2이며 역은 Unity 중심선 기반 우회 복귀를 사용한다. 접근성·폭·통행·보행/차량 연결 승인과 비룡플라자 정책은 미완료다. 원본/생성 코드 해시와 누락/오류 실패 처리를 검증했다. |
| M3 혼잡·동적 재계획 | PARTIAL (시간대 prior 표시 + 출발 시 경로 비용) | 2026-11-09: 다섯 시간대 pulse 기반 구역 ρ_prior와 도로별 NORMAL/CAUTION/AVOID를 계산해 웹과 Unity PC에만 표시한다. 2026-11-29: 같은 등급을 경로 계획 시점의 전역 경로 비용과 §8 AVOID 우회 판단에 반영한다. 구역·생성률·저속/패널티는 합성이며 CLOSED는 만들지 않는다. 센서 관측 혼잡, 운행 중 재계획(A* Full Replan/D* Lite), 차량 제어 감속, T04~T06/T24 전체 인수는 없다. [범위](CROWD_PRIOR.md) |
| M4 센서·안전·지역 계획 | PARTIAL (Python 독립 기초) | 센서 관측 검증, TTC/정지거리 조언, 정적 RRT 기하 후보와 신규 24개 테스트를 추가했다. 전체 backend 147개 통과. 합성 RRT/TTC 웹 시각화를 제공한다. Unity SensorRig/통신/제어/재출발/동적 궤적 검증 및 T07~T09/T21 전체 인수는 미완료다. [범위와 연결 계획](LOCAL_AVOIDANCE.md)을 따른다. |
| M5 다중 차량·배차·경합 | PARTIAL (가상 시간 한정) | 3대 차량의 가용 순서 FIFO, 합성 배터리 소모·15% 예비량·차량별 거점 가상 충전과 재배차를 검증했다. Greedy/Hungarian 선택·독립 반복 비교와 장기 대기 보호를 추가했다. 실제 제원/충전소 검증, 다중 차량 Physics·Reservation/CBS·수요 기반 재배치 정책은 없다. 정적 거점 분산 운용만 제공한다. M5 전체 완료가 아니다. |
| M5a 실시간 통합 | NOT_STARTED | Python WebSocket, PC/Mobile 권위 상태, 실제 호출/ACK/재접속/세션 격리, 센서 입력 연결이 없다. |
| M6 실험·성능·OSS/IOSS | NOT_STARTED | E1~E4, 부하/성능 원자료, 재현 run, 동시 데모와 OSS/IOSS 증빙이 없다. |

## 지도 데이터 출처와 검증 상태

| 데이터 | 출처/보관 위치 | 현재 확인된 검증 | 서비스 사용 상태 |
|---|---|---|---|
| 기본 OSM | `Assets/InhaCampus/Source/campus.osm`, OSM 기여자·ODbL 1.0, 출처/범위는 `Assets/InhaCampus/Source/ATTRIBUTION.txt` | 원본 및 기존 장면 생성 입력. 기존 좌표 변환은 원점 37.4506N, 126.6535E의 로컬 평면 좌표이며 지도 계획상 AEQD 대비 검사점 최대 약 0.69m 차이가 남아 있다. | 시각 표현/조사 원본. 폭·통행 허용·경사·Stop은 승인되지 않음. |
| 확장 OSM | `Docs/MapResearch/2026-09-17/expanded_campus.osm`, 2026-09-17 다운로드 기록과 SHA-256은 같은 폴더 `downloads.json` | 조사 bbox 126.645~126.665E, 37.443~37.457N. 조사 범위이며 최종 서비스 경계가 아니다. | 원본 조사 자료. relation 조립·위상/연결 검증 후 그래프화해야 함. |
| Copernicus GLO-30 DSM | `Docs/MapResearch/2026-09-17/` 다운로드 기록·metadata·EULA 및 `maps/inha_relief_research/` 가공 결과 | manifest가 원본 SHA-256, AEQD 원점, 수직 기준 EGM2008, 257×257·8m 보간 격자, 처리 방법과 제한을 기록. RAW 양자화 왕복 오차 약 0.00077m는 파일 표현 오차이지 지형 정확도가 아니다. DSM은 건물/수목을 포함할 수 있다. | 근사 시각 Terrain 전용. 경사·단차·접근성·건물 높이 증명에 사용 금지. |
| OSM landmark 후보 | `maps/inha_relief_research/osm_features.geojson`, `landmark_candidates.json` | 983개 node/way feature 및 19개 landmark 후보 기록. 후보 수는 완료 시설 수가 아니다. relation 및 시설 대응·출입구 검증은 미완료다. | 검색/검토 후보. 런타임 graph/Stop으로 사용 금지. |
| 공식·보조 시설 참고 | `Docs/MapResearch/2026-09-17/inhatc_campus.html`, `inha_campus_reference.html`, 입학 자료 및 `Docs/MapResearch/BUILDING_REFERENCES.md` | 시설 명칭/위치 참고 자료. 시설 전체 목록과 각 출입구·보행/차량 동선의 현장 확인은 별도다. | 교차 확인 근거. 통행성·접근성 승인 아님. |
| Terrain·출입구·도로 작업 기록 | `Docs/MapResearch/Iterations/` 아래 개별 검사 결과 | 각 보고서는 기록된 구역·검사항목만 증명한다. 최신 계획은 인벤토리 14 랜드마크/27 출입구/27 접근 메시, 미해결 역할 1개로 기록하며 인하대역 이동지원 출입구가 미확정이다. | 전체 도로 그래프 연결, 교차로 접합, 경사/단차, 접근성 검증 전에는 운송 가능으로 표시하지 않음. |

필수 랜드마크 목록과 대표 시설 전체 대조, service_needs별 Stop 선택, 접근 가능한 보행 연결, 차량 통행 그래프, 비룡플라자 경계/대체 지점은 M2 종료 조건이다. 생활관 1·2·3은 현재 일부 형상·도로가 시각화 초안이며 차량 Stop이 아니다. 지도 데이터 세부 현황과 다음 검증은 [Docs/MapResearch/PLAN.md](MapResearch/PLAN.md)에 기록한다.

## 클라이언트·Python 기반의 한계

- Python `backend/`는 실제 OSM/Unity 형상에 기반한 가상 시간 실행이다. `osm_geometry_simulation`에서 30km/h(약 8.33m/s) 가정 속도로 계산하며 도로 폭·통행·Stop은 승인되지 않았다. 고정 ETA 180초는 제거했다. 시간상 완료는 Unity 물리 운송 성공을 의미하지 않는다.
- Unity fixture는 합성 snapshot이다. 0.1.5.0 시점 fixture 화면 검증과 0.1.6.0 서버 기반은 같은 네트워크 실행이 아니다.
- PC/Mobile 요청 생성 UI, Landmark 검색·선택, 지도 차량/경로 표시, 공통 JSON Schema, WebSocket, 이벤트 delta, Physics/센서 연동은 미완료다. 상세 화면 인수 기준은 [클라이언트 적용·검증 계획](ClientUI/IMPLEMENTATION.md)을 따른다.
- 2026-10-15 후속: 3대·배터리 적용 후 pytest 91개, Ruff/format check를 통과했다. 차량 가용 FIFO·예비량 경계·적재 에너지·충전 재배차·큰/작은 tick 결과 일치를 검사했다. 확장 목적지 5건과 배터리 18건 데모를 재생했고 `artifacts/battery_fleet_validation.json`에 입력/코드 hash와 결과를 기록했다. 아래 75개 검사는 이전 단일 차량 시점 기록이다.
- 2026-10-15: Python 3.14.4에서 `python -m pytest backend/tests -q -p no:cacheprovider` 75개 통과, Ruff/format check 통과 및 `python -m campus_sim.demo_fifo` 실행. 원본/산출물 해시, 지도 재생성, 세 좌표 기준점, 실패 사례와 HTTP/자동 복귀를 검증했다. Windows 로컬 소켓 권한과 쓰기 가능한 별도 basetemp가 필요했다. 의존성은 `backend/requirements-dev.lock`에 고정한다. Unity/Player/실단말/성능 및 Python 3.11 실행은 미검증이다.

## 차량 모델·프리팹 준비 상태

최근 커밋 `f97fa11`에서 차량 모델과 프리팹을 추가했다. 프로젝트 에셋은 `Assets/CampusSim/Models/AnnyongCar/`, `Models/Default Car/`, `Models/Induck Car/` 및 `Assets/CampusSim/Prefabs/Annyoung Car.prefab`, `DefaultCar.prefab`, `InduckCar.prefab`에 있다. 주행 구현에서는 이 프리팹을 차량의 시각 표현으로 재사용한다. 프리팹 추가만으로 차량 동역학·Collider/Physics 설정·차량 제원·차량 능력·안전 제동이 구현된 것은 아니다. M1/M4에서 축/전방 방향·미터 단위 크기·피벗·Collider/접지·렌더링 비용을 검토한 후, 시각 모델과 물리/제어 루트를 분리해 연결한다. 제원이나 성능은 측정·확인 전까지 미확정이다.

## 다음 작업 순서

2026-10-15 확장 적용: 사용자 요청으로 다섯 거점의 고정 OSM 선분을 v2 기본 지도에 반영했다. 총 14곳에서 FIFO·Dijkstra 픽업/운송/복귀를 제공하며 역은 미지원 지름길을 제외한 407.16m 복귀 경로를 사용한다. V01~V03 세 대·30km/h·합성 배터리/충전을 적용한다. 91개 테스트와 확장 목적지/배터리 데모를 검증했으며 실제 운송/접근성 승인은 미완료다.

1. 지도 계획의 출처·검증 표를 유지하고 필수 Landmark/대표 시설/Stop/차량·보행 연결의 실제 검증 근거를 추가한다.
2. 확장한 하이테크·생활관·역의 통행·폭·경사·Stop·보행/횡단 접근과 실제 씬 적용을 검증해 T14/T19를 확장한다.
3. Dijkstra→A* 비교와 Unity 차량 1대의 실제 운송 흐름을 구현한다. 가상 왕복 타이머는 물리 운송 완료 판정으로 사용하지 않는다.
4. M2 지도/접근성/비룡플라자 범위를 완료한 뒤, 센서·안전, 다중 차량, WebSocket 통합 순으로 진행한다.

버전의 단일 원본은 루트 `VERSION`이다. 현재 Python package/API 버전, Unity `bundleVersion`, README 및 CHANGELOG는 0.4.8.0로 정합화했다. Unity Editor 버전은 별도인 6000.3.21f1이다. schema_version 및 map_version은 프로젝트 버전과 독립적으로 유지한다.

### 2026-10-19 커밋 전 최종 확인

충전 중 차량의 에너지 가능성 재평가와 선택 시 충전 중단을 FIFO/Greedy/Hungarian에 공통 적용했다. 필요 에너지 도달 시각을 이벤트로 처리해 화면 폴링 간격에 의존하지 않는다. 전체 backend 196개 통과 후 UI 최종 정리에서 웹 회귀 8개를 재확인했다. Ruff 검사/포맷 및 JS 3개 구문 검사를 통과했다. 브라우저에서 1600×900·1280×720 관제, 1280×720 실험 화면, 390px 관제, 차량 상세/노드 토글/TTC 전환을 확인했다. Unity 빌드·실제 SensorRig 및 다중 차량 충돌 조정은 검증하지 않았다.

### 2026-10-25 Unity 관제 UI 정리 — PARTIAL (실행 화면 미검증)

- `WebClientHud` PC 레이아웃을 웹 `dashboard.css`/`polish.css`의 64px 헤더, 328px 우측 패널, 20px 작업영역 여백, 요약/지도/차량 카드 구조로 재구성했다. 지도 카메라 viewport도 실제 UI 영역에서 계산한다.
- 운행 설정은 선택 차량/현재 속도, 목적지 드롭다운, 설정 속도, 시작 버튼과 필수 상태만 표시한다. 설명·내부 세션·중복 지도 버튼을 제거하고 추적 해제/전체 보기는 지도 헤더에 모았다. 연결이 끊기면 서버 집계는 대시로 표시한다.
- 허브는 작은 위치 점/이름표, 차량은 실제 Unity Transform 기반 색상별 ID 표식으로 표시한다. 차량 카드와 표식 색상을 맞추고 표식 클릭 시 추적한다. 겹치는 이름표는 위치 점을 이동하지 않고 연결선과 함께 재배치한다. Unity에 연결되지 않은 차량의 위치는 만들지 않는다.
- 검증: Unity 프로젝트 csproj의 참조 DLL/소스 목록으로 만든 `tmp/ui-compile.rsp`에 대해 Roslyn C# 컴파일 실행(exit 0, 기존 JSON DTO CS0649 경고). `git diff --check -- Assets/CampusSim/Scripts/Presentation/WebClientHud.cs` 통과.
- 미검증: Unity batch 렌더 검증을 시도했으나 프로젝트 경로 확인 직후 Editor가 종료되어 이미지가 생성되지 않았다(`tmp/ui-unity.log`). 실제 클릭/스크롤, 해상도별 표시, 차량 추적 중 라벨, PC/모바일 FPS·메모리 측정은 미검증이다. 씬/공유 메시/재질은 변경하지 않았고 UI 스프라이트를 공유하며 표식 탐색은 등록 차량/허브에 한정한다. 성능 개선 완료나 통합 주행 검증으로 해석하지 않는다.

## 2026-10-27 관제 운행 구간·경로 탐색·전경 경로 선 (0.5.1.0 기반 미커밋)

- 차량 현황에 요청의 출발→도착 거점을 표시하고 복귀 임무는 하차 거점→자기 차고로 표시한다. 회차 중에도 운송 단계와 복귀 목적지를 구분한다. 기본 요청 안내 문구를 제거하고 요청 카드 높이를 24px 줄였다. 배차/경로 탐색 제목은 고정하고 선택값은 드롭다운에만 표시한다.
- PC 경로 탐색 드롭다운을 기존 공통 control API의 A*/Dijkstra 설정과 연결했다. 물리 차로 탐색도 휴리스틱을 사용하는 A* 또는 0 휴리스틱 Dijkstra로 실행한다. 탐색 변경 시 배차 후보 캐시만 비우며 진행 중 경로는 바꾸지 않는다. 새 경로 생성부터 적용한다.
- 전경 지도에 Python 계획 경로를 차량별 파랑/보라/청록 선과 방향 화살표로 표시한다. 명시적 Unity 좌표 배열과 진행 거리로 지나간 구간을 제외한다. 3개 uGUI Graphic을 재사용하며 별도 월드 메시·재질·Collider를 추가하지 않는다. 경로 변경 때만 표시용 도로 높이를 Raycast하고, 카메라/진행 거리 변경 때 메시를 갱신한다. 지도 밖은 RectMask2D로 자르고 차량 추적 화면에서는 숨긴다. 로컬 회차 조향 궤적 자체의 표시가 아닌 전역 계획 경로 표시다. Python 안전/충돌 계산에는 영향을 주지 않는다. 모바일 HUD에는 생성하지 않는다.
- 검증: test_lanes/test_physical_dispatch/test_unity_drive/test_drive_protocol4/test_web_demo 대상 56개 통과, 충전 출력 별도 변경으로 기존 고정 시간 충전 테스트 1개 제외. 신규 3개는 선택 알고리즘의 실제 차로 탐색 전달, Dijkstra의 A* 휴리스틱 미사용, 진행 중 임무 보존 및 Unity 경로 출력/후보 캐시 무효화를 검사한다. Ruff 필수 오류 검사 및 git diff --check 통과. 초기 테스트의 필터 없는 그래프 fixture 오류와 초기 CanvasRenderer 누락은 수정 후 재검증했다.
- Unity 실제 드롭다운으로 Dijkstra를 선택해 서버 planner 반영 및 세 차량의 Dijkstra 경로 생성, 카드의 '60주년 → 비룡플라자', 세 경로 메시(707/427/435 vertices)와 전경 화면을 확인했다. 최신 확인 시 Console 오류 0개. 근거: artifacts/operator-route-ui/idle-ready.png, dijkstra-driving.png, state.json. Editor Game View 캡처 원본 3840×2160이며 별도 1280×720 UI 기준 좌표로 스케일된다. PC/모바일 FPS·프레임 시간·배치 수·메모리는 미측정이므로 성능 개선 완료로 간주하지 않는다. 씬/공유 에셋 원본과 별도 작업의 충전 설정은 보존한다. 커밋/릴리스는 수행하지 않았다.

0.5.2.0 최종 커밋 검증: 전체 backend 328개 통과(56.83초, 기존 Starlette 경고 1개). 처음 전체 실행의 실패 8개는 과거 지도 크기/후문 차고-Stop 동일 위치/충전 시간/절대 회차 경로 길이 및 편집 좌표 입력을 복사하지 않던 fixture에서 발생했다. 실제 현재 지도 크기 188/404와 입력 파일을 반영하고, FIFO 검사는 가까운 차보다 먼저 온 차를 선택하는지·회차 검사는 동일 지도 전진 경로보다 짧은지를 비교하도록 보완했다. 충전 위치/대기열 시간 검사는 기존 1 kW fixture를 명시해 20 kW 기본 설정 검증과 구분했다. 최종 XML: artifacts/release_validation_0.5.2.0/backend-final.xml. 지도/Unity export 재생성, JS 문법, Ruff 필수 오류, 공백 검사를 통과했다. 신규 Player/모바일/성능 전체 검증은 수행하지 않았다.
