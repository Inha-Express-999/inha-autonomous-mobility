# 도로 혼잡 예상(시간대 prior) 표시와 경로 비용 반영

프로젝트 0.5.7.0 · 2026-11-09 · `road-density` 브랜치에서 **표시 전용 시간대 예상값**으로 시작했다. 2026-11-29 0.6.1.0(`congestion` 브랜치)에서 같은 예상값을 **전역 경로 비용**에 반영했다(아래 "경로 비용 반영"). 실측 혼잡, 센서 관측 혼잡, 운행 중 재계획은 포함하지 않는다.

## 흐름

```text
configs/crowd_prior.json ─┐
서버 시뮬레이션 시각 ──────┼→ campus_sim.crowd.CrowdPrior ─→ GET /v1/demo/crowd ─┬→ 웹 /demo/ SVG 도로 색
도로 그래프(404 방향 간선) ┘         (구역 밀도 → 도로 등급)                         └→ Unity PC CampusCrowdOverlay
                                       GET /v1/demo/unity-roads (정적 도로 형상, Unity X/Z) ─┘
```

- 시각: 서버 시계는 0초부터 센다. `start_time_of_day`(기본 08:30:00)를 더해 Asia/Seoul 시각으로 계산한다.
- 생성률: AGENTS §7 식을 사용한다. 다섯 전환 시각마다 피크 −300s/+300s의 가우시안 pulse를 주며 각 창 ±900s 밖에서는 0이다. `λ = base + peak × multiplier × Σpulse`.
- 밀도: `ρ_prior = ∫[t−체류, t] λ ds / 유효면적`(명/m², 사다리꼴 적분).
- 등급: §8 기준에 따라 0.2 미만은 NORMAL, 0.2~0.5는 CAUTION, 0.5 이상은 AVOID다. `biryong_plaza_front`는 혼잡 창 동안 밀도와 관계없이 AVOID(`CONGESTION_WINDOW`)다.
- **CLOSED는 만들지 않는다.** 폐쇄에는 현재 관측이나 명시적 폐쇄가 필요하며, prior가 1.0 이상이면 `exceeds_close_density`만 표시한다.
- 도로 단위: 같은 형상의 양방향 간선을 하나의 `road_id`로 묶는다(209개). 구역 원 안에 10m 이상 또는 길이의 50% 이상 들어간 도로만 그 구역 등급을 받는다. 여러 구역에 걸리면 가장 높은 등급을 쓴다.

## 데이터 출처와 한계

- 구역 8개는 각 랜드마크 Stop 후보의 도로 노드를 중심으로 한 **합성 원**이다. 검증된 polygon이 아니며 비룡플라자 앞 실제 경계도 아직 없다.
- 생성률·체류시간·유효면적은 모두 합성 가정이다(`verification: "synthetic"`). 실측 인원이나 공식 시간표가 아니다.
- 미등록 랜드마크를 기준으로 한 구역은 `unavailable_zones`에 `ANCHOR_NOT_IN_MAP`으로 보고하며, 다른 위치로 대체하지 않는다.
- Unity 보행자 Ground Truth를 읽지 않는다. 화면 문구는 "시간대 추정(실측 아님)"이다.
- 2026-11-29부터 경로 비용에 반영한다(아래). 차량 제어 속도와 운행 중 재계획(A* Full Replan/D* Lite)에는 반영하지 않는다.

## 경로 비용 반영 (2026-11-29)

```text
CrowdPrior.routing_view(시각, 기본 비용) ─→ CrowdCostView(1초 단위 캐시)
   ├ slow      : 기본 시간 + 구역 안 길이 × (1/저속 − 1/도로 제한)   ← CAUTION·AVOID, ETA/재생에 사용
   └ penalized : slow + 구역 안 길이 × avoid_penalty_s_per_m         ← AVOID 저속 통과 선택에만 사용
crowd_routing.choose_route(§8)
   1) slow 비용으로 탐색. AVOID를 안 지나면 그대로(기본 경로와 달라졌으면 CROWD_AVOIDANCE)
   2) AVOID를 지나면 AVOID 간선을 빼고 다시 탐색. 증가 ≤ max(90초, 경로시간×0.3)이면 우회(CROWD_AVOIDANCE)
   3) 아니면 penalized 비용으로 탐색해 저속 통과(CROWD_SLOW_PASSAGE)
```

- 설정: `configs/crowd_prior.json`의 `routing`(설정 `schema_version` 1→2). `slow_speed_mps` 2.5, `avoid_penalty_s_per_m` 1.0, `detour_extra_s` 90, `detour_ratio` 0.3, `refresh_s` 1. 모두 **합성 정책값**이며 군중 안전 기준이 아니다. 90초/0.3은 AGENTS §8·§12 값이다.
- 모든 추가 비용은 0 이상이라 A* 휴리스틱의 일관성이 유지된다. 실제 지도 182개 랜드마크 쌍에서 08:30·10:25·12:30 모두 A*=Dijkstra 비용이었다.
- **CLOSED는 만들지 않으므로** prior만으로 간선을 하드 제외하지 않는다. AVOID 제외는 우회 시도에만 쓴다. 목적지가 AVOID 구역 안이면 우회가 없어 저속 통과가 된다(10:25 기준 비룡플라자 출발/도착 26쌍).
- ETA와 가상 재생 시간은 `slow`(저속 통과 시간)만 쓴다. `penalized`의 패널티는 경로 선택에만 쓰고 ETA에 넣지 않는다. 경로마다 `RoutePlan.crowd`에 사유·지연(`delay_s`)·패널티(`penalty_s`)·우회 증가량·피한 구역을 남긴다.
- 적용 위치:
  - 가상 배차(`MobilityService._dispatch_at`, 충전 대기 계산)의 세 구간 왕복 계획. 배차 시점의 prior로 한 번 계획하며 운행 중 다시 계획하지 않는다.
  - Unity 물리 자동 운행(`UnityDriveSession.mission`)의 차선 경로 탐색(`directed_lane_route`의 `excluded`)과 차선 없는 A*/Dijkstra. 회차 비교(`prefer_shorter_turn`)와 물리 배차 예상 시간에도 지연/패널티를 더한다.
  - 웹 "구간 비교"(A*/Dijkstra)는 같은 비용 순서를 두 탐색기에 똑같이 적용하고 탐색량을 합산한다.
- 켜기/끄기: 웹 툴바 "혼잡 반영"(`POST /v1/demo/control {"crowd_routing": bool}`). 기본은 설정의 `routing.enabled`(켜짐)이며 세션 초기화 뒤에도 유지된다. 상태 `crowd_routing`, `/v1/demo/crowd`의 `routing.applied_to_route_cost`로 확인한다.
- 표시: 웹 차량 카드에 현재 구간의 "혼잡 구간 우회 (예상)" 또는 "혼잡 구간 저속 통과 (예상)"를 쓴다. 상태의 차량 `route_crowd`(가상: 구간별 목록, 물리: 현재 경로 하나)에 원자료가 있다. Unity PC/모바일 화면 문구는 아직 연결하지 않았다.
- 하지 않는 것: 차량 제어 속도 제한(CAUTION 감속), 센서 관측 밀도, 운행 중 재계획(A* Full Replan/D* Lite), 대체 거점 제안.

### 검증(2026-11-29, Windows · Python 3.14)

- `python -m pytest backend/tests -q -p no:cacheprovider`: 525 passed, 5 xfailed, 2 failed. 실패 2개(`test_battery_fleet::test_battery_shortfall…`, `test_connection_audit::test_hitech_break…`)는 변경 전 HEAD에서도 같은 실패다. 신규 `test_crowd_routing.py` 15개 통과.
- `ruff check`(변경 파일 중 신규/정리 대상) 통과, 신규 파일 `ruff format` 적용.
- 웹 `/demo/`(포트 8799, 10:25): 기숙사1→학생회관 요청에서 운송·복귀 구간이 `CROWD_AVOIDANCE`(비룡플라자 앞)로 계획되고, 차량 카드에 "혼잡 구간 우회 (예상)"와 비룡플라자 빨간 구간을 피한 경로가 표시됐다. 콘솔 오류 없음.
- 실제 Unity 물리 운행, PC/모바일 Unity 화면, 성능(경로 계획 시간 증가)은 확인하지 않았다. 계획 한 번에 탐색이 최대 3~4회 돈다.

## 역할별 공개 범위

- 웹 `/demo/`: 도로 stroke 색을 바꾼다. 주의는 주황 실선, 회피는 빨간 점선이다. 범례와 시각 표시, "혼잡 예상" 토글을 제공한다.
- Unity PC(`WebClientHud` → `CampusCrowdOverlay`): 경로선 아래 UI 레이어에 표시한다. 회피는 점선이라 색 없이도 구분된다. 3초 이상 갱신이 없으면 숨기고 "갱신 중단"으로 표시한다. 지도 해시가 다르면 그리지 않는다. 차량 추적 시점에서는 경로선과 함께 숨긴다.
- Unity 모바일: 오버레이를 만들지 않고 `/v1/demo/crowd`도 조회하지 않는다(AGENTS §11/§13). 다만 현재 데모 API에는 역할 인증이 없다.

## 혼잡 시간대로 시각 변경

PC Unity 모드에서는 차량이 연결되면 서버 시계가 **1배속으로 고정**된다(`DemoSession.control`). 그래서 시계를 빨리 감는 대신 **혼잡 예상의 시각만** 바꾼다.

- 웹 지도 헤더에 **"다음 혼잡 시간대"** 버튼이 있다. 누를 때마다 08:55 → 10:25 → 11:55 → 13:25 → 14:55 → 설정 시각 순으로 이동한다. 각 시각은 피크 5분 전의 pre-peak 중심으로, 밀도가 가장 높은 시점이다. 시각을 바꾸면 **"기본 시각"** 버튼이 나타나며 누르면 설정 시작 시각 기준으로 돌아간다.
- 2026-11-30 Unity PC: 혼잡 버튼과 숨김 토글을 제거하고 지도 헤더의 **"현재 시각"**(COZY 시간대, 표시용)을 따른다. PC는 prior 분(HH:MM)이 COZY 시각과 다르면 `{"action":"set","time_of_day":"HH:MM"}`을 보낸다(최대 2초 간격). 따라서 웹에서 시각을 바꿔도 PC가 실행 중이면 2초 안에 COZY 시각으로 되돌아간다. COZY가 없으면 서버 시각을 건드리지 않는다. PC 화면에서 혼잡 상태 문구는 제거하고 범례만 남겼다. 시연 조작 패널의 **시간 배속(1x/1.5x/2x)** 은 COZY 시간대 진행만 빠르게 하며(공유 PerennialProfile 에셋은 수정하지 않고 런타임에 추가 시간만 더함), 혼잡 예상은 이 시각을 따라간다. 차량 물리·센서·제어·서버 운행 시계는 1배속 그대로다. COZY 시각은 운행 시계가 아니며 실측 혼잡도 아니다.
- 2026-11-30 후속: 시간 배속을 **1x(현실 시간: 실제 1초 = 표시 1초)/20x/60x**로 바꿨다. COZY 프로필 속도를 런타임에 이 비율로 대체하며 공유 PerennialProfile 에셋은 수정하지 않는다. 지도 헤더의 "현재 시각"을 클릭해 `HH:mm`을 입력하면 COZY 시각이 즉시 바뀌고 혼잡 예상도 2초 안에 따라간다. 운행 시계·차량 물리·센서·제어는 그대로다.
- API: `POST /v1/demo/crowd/time`. 본문은 `{"action":"next_peak"}`, `{"action":"reset"}`, `{"action":"set","time_of_day":"HH:MM[:SS]"}` 중 하나다. 바꾼 뒤에도 혼잡 시각은 시뮬레이션 시간과 함께 흐른다. 스냅샷의 `time_source`는 `operator_override` 또는 `configured_start`다.
- **운행 시계·차량·배터리·이벤트·센서 관측 나이·명령 만료는 바뀌지 않는다.** prior는 인구 상태가 없는 시간 함수라서 §7의 "인구를 둔 채 시계만 바꾸지 않는다" 규칙과 충돌하지 않는다. 보행자 시뮬레이션이 생기면 그 인구는 이 버튼으로 바뀌지 않으며, 별도 run 시작으로 처리해야 한다.
- 웹과 PC가 같은 서버 세션을 보므로, 한쪽에서 바꾸면 다른 쪽도 1초 안에 따라온다. 세션을 초기화하면 기본 시각으로 돌아간다.

## 서버 공유 환경 시계 (2026-12-10)

시각·시간 배속·날씨의 권위 상태를 Python 서버(`EnvironmentClock`)로 옮겼다. 위 2026-11-30 "PC가 COZY 시각을 서버로 밀어 넣는" 방식은 대체되었다.

- 서버 시계는 실제 경과 시간 × 배속(1x/20x/60x)으로 흐르며 기본값은 설정 시작 시각(08:30), 맑음/건조다. 운행 시계(`time_s`)·차량·센서 나이·명령 만료와는 독립이다.
- 혼잡 prior는 이 시계를 직접 읽는다(`CrowdPrior.clock_source`). `crowd/time`의 `next_peak`/`set`/`reset`도 같은 시계를 옮긴다.
- API: `GET/POST /v1/demo/environment` (`time_of_day`, `scale`, `weather`, `road_condition`). `/v1/demo/state`의 `environment`로 PC·모바일 모두 받는다(표시용 시각/날씨만 포함, 혼잡 정보 없음).
- Unity PC와 모바일은 상태 수신마다 COZY 배속·날씨를 맞추고, 표시 시각이 `max(20초, 배속×2초)` 넘게 어긋나면 서버 시각으로 이동한다. PC의 시각·배속·날씨 조작은 서버로 보낸다.
- 한계: 이 데모 HTTP API는 역할 인증이 없어 모바일 세션도 환경을 바꿀 수 있다. 모바일 실기기 COZY 동기화는 미검증이다.

## 검증(2026-11-09, Windows · Python 3.14 · Unity 6000.3.21f1)

- `python -m pytest backend/tests -q -p no:cacheprovider`: 407개 통과(신규 `test_crowd.py` 17개 포함).
- `ruff check`/`ruff format --check`(신규 파일): 통과. `api.py`·`web_demo.py`의 import 정렬 지적 2건은 HEAD에도 있던 것이다.
- 실행 중인 Editor에서 `unity recompile`: 오류 0건. EditMode `run_tests`: 59/59 통과(신규 `CrowdOverlayTests` 2개 포함).
- 웹 `/demo/`(포트 8799)를 10:31로 진행: 주의 12개·회피 4개 도로 표시를 화면으로 확인했다.
- PC_Bootstrap Play(시작 시각을 검증용으로 08:54로 임시 변경했다가 되돌림): 차량 3/3 연결, 19개 구간 표시, 범례와 상태 문구를 `ScreenCapture`로 확인했다.
- 시각 변경 버튼(2026-11-09 추가): backend pytest 409개, EditMode 60/60 통과. PC Play에서 버튼으로 08:30 평시 → 08:55(19개 구간) → 기본 시각 복귀와 "기본 시각" 버튼 표시/숨김을 확인했다. 서버 운행 시계는 0초 그대로였다. 같은 서버의 웹 화면에서 버튼으로 10:25로 이동하는 것과 PC에 반영되는 것도 확인했다.
- 미검증: 모바일 Player, PlayMode 자동 테스트, 프레임 시간·배치 수 측정, 장시간 실행.
- 참고: Play 진입 때 Editor의 거점 위치 동기화가 `maps/inha_osm_runtime/policy.json` 등의 부동소수점 끝자리를 다시 쓴다. 그러면 지도 재생성 결정성 테스트 3개가 실패한다. 이번 작업과 무관한 변경이라 매번 HEAD로 되돌렸다.
