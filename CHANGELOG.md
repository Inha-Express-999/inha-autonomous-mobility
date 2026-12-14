# 변경 이력

## 0.6.16.16 · 2026-12-15 · Android 캠퍼스 지도 셰이더 변형 보존

- 작업(Unity Editor)으로 Android 빌드의 `FlatKit/Stylized Surface`, `FlatKit/Terrain`, `Universal Render Pipeline/Lit`에서 `ForwardLit` 변형을 보존한다.
- 변경 이유는 Android 빌드에서 Vulkan과 OpenGLES3의 `ForwardLit` 변형이 모두 제거되어 차량 핀과 경로선만 보이고 캠퍼스 배경이 빠지는 증상을 해결하기 위해서다.
- 호환성 및 마이그레이션 영향은 없다. 셰이더 보존 대상은 Android 빌드로 제한하며 통신과 지도 스키마는 기존 버전을 사용한다.
- Unity 6000.3.21f1의 `0.6.16.15` 수정 APK에서 API별 FlatKit 표면 192개, 지형 32개, URP Lit 96개를 확인했다. APK 서명 검증을 통과했으며 사용자가 Android 실기기에서 지도 표시가 복구됐다고 확인했다.
- `0.6.16.16` 지도 매니페스트와 Unity 지도 스냅샷을 재생성하고 기존 지도 데이터 해시를 확인했다. 로컬 서버의 `/v1/desktop/info`가 `0.6.16.16`을 반환했다.
- 배터리 충전 상태와 하이테크 도로 후보 테스트의 실패는 직전 커밋에서도 동일하게 재현했다.
- 기존 식생·날씨 셰이더 오류 6건은 남아 있다. 실기기 확인은 `0.6.16.15` 수정 APK에서 수행했다.

## 0.6.16.15 · 2026-12-14 · IL2CPP 빌드 시 루트 VERSION 헤더 충돌 방어 훅 확장

- 작업(Unity Editor): `Assets/CampusSim/Editor/Il2CppVersionHeaderGuard.cs`에 `IPreprocessBuildWithReport` / `IPostprocessBuildWithReport` 기반 `BuildHook`과 `EditorApplication.update` 종료 감시(`RestoreWhenBuildEnds`)를 추가했다. Unity 6 Build Profiles나 직접 `BuildPipeline.BuildPlayer` 호출 등 `BuildPlayerWindow.RegisterBuildPlayerHandler`를 거치지 않는 IL2CPP 빌드에서도 시작 시 루트 `VERSION`을 임시 이동해 Android NDK `<version>` 헤더 섀도잉을 방지하고, 성공·실패·취소 여부와 무관하게 빌드 종료 즉시 `VERSION`을 복원한다.
- 호환성/마이그레이션: 통신·물리 프로토콜·설정 스키마 변경 없음. `VERSION`(`0.6.16.15`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 재생성했다.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder`로 `maps/inha_osm_runtime/manifest.json` 재생성 통과 및 `campus_sim.desktop_server`(`/v1/desktop/info`) 기동 확인(`project_version: "0.6.16.15"`).
- 미검증/한계: 실행 중인 Unity Editor에서의 실제 Android IL2CPP 재빌드 확인은 사용자 에디터 환경에 위임(미실행).

## 0.6.16.14 · 2026-12-14 · 모바일 맵 핀 태그 하단 배치·리더 라인 복원 및 허브 이름 태그 제거

- 작업(Unity): `Assets/CampusSim/Scripts/Presentation/WebClientHud.cs`에서 모바일 맵 핀의 리더 라인(`pin.leader`) 표시 및 길이/회전 계산을 복원하고, 모바일 차량 태그의 기본 방향/fallback을 하단 우선(`Vector2.down`)으로 조정하며 중심을 `-10px` 아래로 이동했다. 모바일 전역 뷰에서 표시되던 허브 이름 태그(`mobileHubOverview`)를 제거해 모바일에서는 차량 태그만 표시되도록 정리했다.
- 호환성/마이그레이션: 통신·물리 프로토콜·설정 스키마 변경 없음. `VERSION`(`0.6.16.14`)에 맞춰 `maps/inha_osm_runtime/manifest.json`의 `build_project_version`과 `sources.project_version.sha256`을 동기화했다.
- 검증: `git diff` 및 `maps/inha_osm_runtime/manifest.json` 전체 24개 해시 일치 검증 통과.
- 미검증/한계: 이 환경에 `dotnet`/Unity batchmode 빌드 도구가 없어 Unity C# 컴파일 및 모바일 실기기 화면 확인은 미실행.

## 0.6.16.13 · 2026-12-14 · V03 주차장 출구 등 완만한 각도 차선 오프셋 급꺾임(Z자) 수정

- 작업(서버): `backend/src/campus_sim/lanes.py`의 `lane_path()`에서 차선 오프셋이 바뀌는(`abs(offset1 - offset2) >= 0.01`) 완만한 각도(`abs(turn) < 45°`) 연결부에 오프셋 차이에 비례하는 전환 거리(`sqrt(3 * offset_delta * preferred_radius)`)를 `preferred` 하한으로 적용하고 `shift_dominated` 구간에서 `lane_radius` 기반 베지어 핸들을 사용하도록 수정했다. `1098539016:9` → `1098539014:0`(V03 주차장 출구)에서 9cm 안에 1.75m가 직각에 가깝게 Z자로 꺾이던 현상을 약 8m의 완만한 합류 곡선(최소 회전 반경 `6.46m`)으로 해소했다.
- 작업(테스트): `backend/tests/test_lanes.py`에 `test_gentle_turn_offset_transition_stays_within_turn_radius` 회귀 테스트를 추가했다.
- 호환성/마이그레이션: 통신·물리 프로토콜·`lane_profiles.json` 해시 변경 없음. `VERSION`(`0.6.16.13`)에 맞춰 `maps/inha_osm_runtime/manifest.json`의 `build_project_version`과 `sources.project_version.sha256`을 동기화했다.
- 검증: `python3 -m compileall -q backend/src/campus_sim backend/tests` 통과, V03→5호관 `lane_path` 15° 초과 급꺾임 0건(최소 회전 반경 `6.46m`) 및 신규 `lane_path` 단위 assertion 통과.
- 미검증/한계: 이 환경의 시스템 `python3`에 `pytest`/`pydantic`/`pyproj` 가상환경이 없어 전체 `pytest` 스위트 및 `desktop_server` 실기동·Unity Editor 재실행은 미실행.

## 0.6.16.12 · 2026-12-14 · 모바일 경로선 뷰포트 정렬 수정 및 자동 복귀 5초 변경

- 작업(Unity): `WebClientHud.LateUpdate()`에서 모바일 `routeLayer` 앵커를 `worldCamera.rect` 기준 `(view.x, view.y)~(view.xMax, view.yMax)`로 직접 적용해 경로선이 전체 화면으로 어긋나던 문제를 수정했다. 모바일 경로선 색상을 배정 차량(`V01`/`V02`/`V03`) 색상에 맞추고, 지도 조작 후 자동 복귀 시간(`MobileMapReturnSeconds`)을 `10s → 5s`로 변경했다.
- 호환성/마이그레이션: 통신·물리 프로토콜·설정 스키마 변경 없음. `maps/inha_osm_runtime/manifest.json`의 `VERSION` 해시와 `build_project_version`을 갱신했다.
- 검증: `git diff` 및 `campus_sim.map_builder` 실행 확인.
- 미검증/한계: Unity Editor 재컴파일, 모바일 빌드 및 실기기 경로선 표시 확인은 미실행.

## 0.6.16.11 · 2026-12-14 · AGENTS.md 버전 동기화·map_builder 필수 체크리스트 명기

- 작업(문서): `AGENTS.md`의 버전 규칙에 버전 동기화 대상 파일 목록, `campus_sim.map_builder` 실행(`manifest.json` `VERSION` 해시 동기화), 서버 `/v1/desktop/info` 기동 검증 체크리스트를 명시했다.
- 작업(지도): `VERSION`(`0.6.16.11`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 `campus_sim.map_builder`로 재생성했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info`의 `"project_version":"0.6.16.11"` 확인.
- 미검증/한계: Unity Editor/PC 실행 확인은 미실행.

## 0.6.16.10 · 2026-12-14 · FastAPI 서버 버전 하드코딩 제거 및 지도 manifest 동기화

- 작업(서버): `backend/src/campus_sim/api.py`의 `FastAPI(..., version="0.6.15.0")` 하드코딩을 `campus_sim.__version__` 참조로 교체해 `/v1/desktop/info`와 `/openapi.json`이 항상 현재 버전(`0.6.16.10`)과 일치하도록 수정했다.
- 작업(지도): `VERSION`(`0.6.16.10`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 `campus_sim.map_builder`로 재생성해 해시 불일치를 해소했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info`의 `"project_version":"0.6.16.10"` 확인.
- 미검증/한계: 전체 pytest 스위트 및 Unity Editor/PC 실행 확인은 미실행.

## 0.6.16.9 · 2026-12-14 · ClientSettingsPanel.IsOpen 컴파일 오류 수정

- 작업(Unity): `ClientSettingsPanel`에 `public bool IsOpen => overlay != null && overlay.gameObject.activeSelf;`를 추가해 `WebClientHud.HandleMobileMapGestures()`의 `CS1061` 컴파일 오류를 해결했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `ClientSettingsPanel.Open()`의 `overlay.gameObject.activeSelf` 상태 확인.
- 미검증/한계: Unity Editor 재컴파일 완료 및 플레이테스트는 미실행.

## 0.6.16.8 · 2026-12-14 · 모바일 경로선 표시 및 드래그·핀치 줌·10초 자동 복귀

- 작업(모바일 UI·지도): `WebClientHud.BuildMobile`과 `RefreshPassengerFocus`에 `CampusRouteOverlay`를 연결해 모바일 지도 영역에서도 배차된 차량의 남은 경로를 표시한다.
- 작업(모바일 제스처): `WebClientHud.HandleMobileMapGestures` 및 `TrackFocusedVehicle`을 추가해 1손가락 드래그(및 에디터 마우스) 지도 이동, 2손가락 핀치 줌인/줌아웃, 10초 무입력 시 내 차량 또는 캠퍼스 전체 보기로 자동 복귀하도록 구현했다.
- 작업(지도): `VERSION`(`0.6.16.8`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 `campus_sim.map_builder`로 재생성했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info` 응답(`OK=True`) 확인.
- 미검증/한계: Unity Editor C# 컴파일 및 모바일 실기기 터치·핀치·경로선 육안 확인은 미실행.

## 0.6.16.7 · 2026-12-14 · 모바일 보행자 프리팹 사전 로드 및 동기화 진단 로그

- 작업(Unity): `WebClientHud.Build()`에서 `Pedestrians/CrossingVisual` 프리팹을 미리 로드(`mobilePedestrianPrefab`)해 보행자 트리거 수신 시 `LateUpdate()` 내 동기 리소스 로드로 인한 iOS 프레임 멈춤/HTTP 타임아웃을 방지했다.
- 작업(진단): `CAMPUS_DISPLAY_PEDESTRIAN_POST_FAILED`, `CAMPUS_MOBILE_PEDESTRIAN_SPAWN`, `CAMPUS_MOBILE_PEDESTRIAN_PREFAB_MISSING` 로그를 추가했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: 사용자 실기기 iOS 재실행에서 멈춤/연결 단절 해소 확인.
- 미검증/한계: 자동화 PlayMode/pytest 스위트는 이번 패치에서 미실행.

## 0.6.16.6 · 2026-12-14 · 모바일 보행자 애니메이션·예측 이동 및 iOS Safe Area 상하단 배경 채움

- 작업(모바일 보행자): `WebClientHud.UpdateMobilePedestrians`에 `Animator`의 `"walk"` 파라미터 동기화(`Base Layer.Walking` 즉시 재생)와 `LatestStateBuiltAt` 속도 추정 기반 client-side prediction·보정을 추가했다.
- 작업(모바일 UI): `WebClientHud.Build`/`RefreshViewport`에 `Mobile Top Safe Fill`과 `Mobile Bottom Safe Fill`(`FixtureUiPalette.Surface`)을 추가해 iOS 노치/Dynamic Island 상단 및 하단 Safe Area 밖 여백을 배경색으로 채웠다.
- 작업(지도): `VERSION`(`0.6.16.6`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 `campus_sim.map_builder`로 재생성했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info` 응답(`OK=True`) 확인.
- 미검증/한계: Unity Editor C# 컴파일 및 iOS/모바일 실기기 동작 확인은 미실행.

## 0.6.16.5 · 2026-12-14 · PC 라운드 아이콘 분리 복원 및 PC 품질·해상도·머티리얼 설정 반영

- 작업(아이콘): `v0.6.16.0` 이전의 투명 라운드 아이콘을 `Assets/InhaCampus/Textures/rail_icon_pc.png`로 복원하고 `ProjectSettings.asset`의 `m_BuildTargetIcons`에 `Standalone` 전용 아이콘으로 연결해 iOS용 불투명 `rail_icon.png`와 분리했다.
- 작업(PC 설정·머티리얼): `ProjectSettings.asset`의 기본 창 크기(`1600×900`), `QualitySettings.asset`의 PC 프로필 `antiAliasing: 4`, `VehicleOccludedSilhouette.mat`의 URP 직렬화 갱신을 반영했다.
- 작업(지도): `VERSION`(`0.6.16.5`)에 맞춰 `maps/inha_osm_runtime/manifest.json`을 `campus_sim.map_builder`로 재생성했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info` 응답 확인, `ProjectSettings.asset` 아이콘 YAML 확인.
- 미검증/한계: Windows PC 재빌드 후 실행 파일 아이콘 및 창 크기·안티앨리어싱 육안 확인은 미실행.

## 0.6.16.4 · 2026-12-14 · 지도 manifest VERSION 해시 동기화 및 차량 실루엣 자가 가림 수정

- 작업(지도): `VERSION`(`0.6.16.4`)과 불일치하던 `maps/inha_osm_runtime/manifest.json`의 `build_project_version` 및 `sources.project_version.sha256`를 `campus_sim.map_builder`로 재생성해 동기화했다.
- 작업(렌더링): `PC_Renderer.asset`과 `Mobile_Renderer.asset`에 `Vehicle Stencil Mark`(`Depth Test = LessEqual`, `Stencil = Replace 1`) 패스를 추가하고 `Vehicle Occluded Silhouette`에 `Stencil = NotEqual 1`, `Pass = Replace`를 적용해 차량 내부/뒷면 메시가 차체 위로 파랗게 비치거나 알파가 중첩되는 현상을 방지했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `.\.venv\Scripts\python.exe -m campus_sim.map_builder` 실행, `campus_sim.desktop_server` 기동 및 `/v1/desktop/info` 응답(`OK=True`) 확인, 렌더러 YAML diff 확인.
- 미검증/한계: Unity Editor Play 화면 육안 확인 및 Windows PC/iOS 재빌드는 미실행.

## 0.6.16.3 · 2026-12-14 · iOS 텍스처 메모리 절감(절반 밉맵·MSAA 해제·물 하이트패스 비활성)

- 작업(품질·메모리): `sharedassets2.assets`(1.1 GB) 기반 iOS OOM(3376 MB 초과)을 해소하기 위해 `QualitySettings` 모바일 프로필에 `globalTextureMipmapLimit: 1`(텍스처 메모리 약 75% 절감), `antiAliasing: 0`, `shadowCascades: 1`, `shadowDistance: 50`, `streamingMipmapsMemoryBudget: 128`을 적용했다.
- 작업(URP): `Mobile_RPAsset`에서 `m_MSAA: 1`, `m_RenderScale: 1`(MSAA 없이 네이티브 해상도 유지), `m_ShadowDistance: 50`, `m_ShadowCascadeCount: 1`로 조정하고, `Mobile_Renderer`의 `StylizedWaterRenderFeature` `heightPrePassSettings`를 비활성화(`enable: 0`, `maxResolution: 512`)했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: 설정 YAML diff 확인.
- 미검증/한계: iOS 재내보내기 및 실기기 메모리 측정은 미실행.

## 0.6.16.2 · 2026-12-14 · iOS 모바일 메모리 상한(OOM) 완화

- 작업(렌더링·품질): iOS 실행 95% 지점의 `EXC_RESOURCE (high watermark memory limit exceeded)`를 완화하기 위해 `Mobile_RPAsset`에서 `m_SupportsHDR: 0`, `m_RequireOpaqueTexture: 0`, `m_MSAA: 2`, `m_RenderScale: 0.9`, `m_MainLightShadowmapResolution: 1024`, `m_ShadowDistance: 120`으로 조정했다.
- 작업(렌더러·스트리밍): `Mobile_Renderer`의 `StylizedWaterRenderFeature` `maxResolution`을 `4096 → 1024`로 낮추고, `QualitySettings` 모바일 프로필에 `antiAliasing: 2`, `streamingMipmapsActive: 1`(예산 256MB)을 적용했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: 설정 YAML 변경 확인.
- 미검증/한계: iOS 재내보내기 및 실기기 메모리 측정은 미실행.

## 0.6.16.1 · 2026-12-14 · WebClientHud 컴파일 오류 수정

- 작업(Unity): `WebClientHud.cs`의 `map.ServerUrl` 참조 두 곳을 `CampusServerMap.serverUrl`로 수정해 `CS1061` 컴파일 오류를 해결했다.
- 호환성/마이그레이션: 변경 없음.
- 검증: `grep -rn "ServerUrl" Assets/CampusSim/Scripts/`로 잔여 오타 없음 확인.
- 미검증/한계: Unity Editor 재컴파일 완료 및 플레이테스트는 미실행.

## 0.6.16.0 · 2026-12-14 · iOS 빌드·아이콘 수정, 모바일 화질, 차량 실루엣, 보행자 동기화

- 작업(iOS·빌드): `MobileClientBuild`에서 Xcode 내보내기 시 `ENABLE_USER_SCRIPT_SANDBOXING = NO`를 자동 적용하고 `Info.plist` 저장 시 `<!DOCTYPE ...>`의 빈 `[]`를 제거했다. 앱 아이콘(`rail_icon.png`)의 투명 모서리를 제거한 `1024×1024` 불투명 RGB PNG로 교체하고 비압축으로 설정했다.
- 작업(렌더링·URP): `Mobile_RPAsset` 및 `QualitySettings`의 모바일 렌더 스케일을 `1.0`, MSAA를 `4x`, 주 조명 그림자 해상도를 `2048`·거리를 `150`으로 상향했다. `Vehicle` 레이어와 `VehicleOccludedSilhouette.mat`을 추가하고 `Mobile_Renderer`·`PC_Renderer`에 `RenderObjects` Feature(`Depth Test = Greater`)를 연결해 가려진 차량을 파란색 실루엣으로 표시한다.
- 작업(서버·모바일): 표시 전용 `POST /v1/demo/display-pedestrians` 및 `/v1/demo/state`의 `display_pedestrians` 필드를 추가해 PC에서 트리거된 횡단 보행자 포즈를 모바일에 표시 전용(`CrossingVisual`)으로 동기화한다(계획/안전/LiDAR 비연결).
- 호환성/마이그레이션: 통신·물리 프로토콜·설정 스키마 변경 없음. `/v1/demo/state` 응답에 선택 필드 `display_pedestrians`를 추가했다.
- 검증: `python3 -m py_compile backend/src/campus_sim/api.py backend/src/campus_sim/web_demo.py` 통과, `sips`로 `rail_icon.png` `1024×1024`·`hasAlpha: no` 확인, `plutil -lint`로 `.utmp/apple-demo/iOS/Info.plist` `OK` 확인.
- 미검증/한계: Unity Editor 실행 중(잠금 파일 존재)으로 `pytest`, Unity C# 컴파일, PC/iOS 재빌드 및 실기기 동작은 실행·검증하지 않았다.

## 0.6.15.0 · 2026-12-11 · 앱 재시작·서버 공유 환경 시계·모바일 서버 자동 검색·승객 표시

- 작업(PC·모바일): 설정 '기타'에 재시작 버튼을 추가했다. 확인 후 Bootstrap 씬부터 다시 불러와 로딩 화면이 처음부터 진행된다. PC가 직접 띄운 로컬 서버는 끄지 않고 다음 Bootstrap이 넘겨받으며, 부팅 절차대로 새 운행으로 초기화된다. Windows 모바일 미리보기 창 크기는 앱 실행 때 한 번만 정해 재시작해도 크기·위치가 유지된다. 종료·재시작 확인 창은 하나의 대화상자를 함께 쓴다.
- 작업(서버): 시각·배속·날씨의 권위 상태를 서버 `EnvironmentClock`으로 옮기고 `GET/POST /v1/demo/environment`와 `/v1/demo/state`의 `environment`를 추가했다. 혼잡 prior가 이 시계를 따른다. 부팅 때 `POST /v1/demo/reset?defaults=true`로 기본값을 복원한다. 승객 조기 하차(`/early-dropoff`) 미리보기/실행, 이동·승차 중 취소 시 즉시 제동·복귀, 남은 경로 기반 ETA를 추가했다. LiDAR 통로의 이동 장애물을 이전 스캔과 비교해 횡단 보행자를 기다리고 회피 재계획을 미룬다.
- 작업(Unity): 모바일이 같은 /24 사설망에서 PC 서버를 자동 검색하며 주소 입력 UI를 없앴다. 승하차 시 Annyong 승객 더미 표시(센서·물리 비대상), 관제 횡단 요청 보류·재시도와 정지거리 기반 등장 거리, 알림 아이콘, 모바일 취소/조기 하차 확인 창을 추가했다.
- 호환성/마이그레이션: 통신·물리 프로토콜·설정 schema 변경 없음. HTTP 데모 API에 환경·조기 하차 엔드포인트를 추가했다. 지도 manifest는 VERSION 해시와 build_project_version만 갱신했다. 모바일 수동 서버 주소 입력은 제거되었다(개발용 `--server-url=` 인자는 유지).
- 검증: `dotnet build`(Presentation·PlayMode/EditMode 테스트·Assembly-CSharp-Editor) 오류 0. 백엔드 pytest 582건 통과, 5건 예상 실패, 기존 2건 실패(가상 배터리 대기열, 하이테크 도로 연결 감사).
- 미검증/한계: Unity Editor 미실행으로 재시작 버튼 동작·창 크기 유지·PlayMode 테스트를 실행하지 않았다. 재시작 후 정적 상태 잔존 여부, 모바일 실기기 자동 검색·COZY 동기화, 실제 캠퍼스 WheelCollider 주행의 횡단 대기는 미검증이다. 데모 HTTP API는 역할 인증이 없어 모바일도 환경을 바꿀 수 있다.

## 0.6.14.0 · 2026-12-07 · 세 차량 교착 중재와 삼거리 재현

- LiDAR 제동 원인이 세 차량의 순환 대기로 확인되면 양보 차량의 후진을 검사하고 기존 목적지를 다시 계획해 한 대씩 통과시킨다.
- 기존 60주년기념관 인근 삼거리에서 실행하는 Unity Editor 메뉴와 루프백 전용 시험 서버를 추가했다. 시각 자료와 시험 로그는 로컬에 보관한다.
- 기존 지도 geometry, HTTP 및 물리 통신 스키마와 요청 목적지를 유지한다. 별도 상태 마이그레이션은 없다.
- Unity 6000.3.21f1 Editor Play에서 기존 삼거리의 세 대가 순환 대기를 감지한 뒤 각자 원래 목적지의 지도 경로로 복귀했다. 세 차량의 교착 중심 기준 17m 이상 전진을 확인했다. Player 빌드·모바일·네 대 이상 경합·성능은 미검증이다.
- 교착 중재·물리 프로토콜·릴리스 버전 회귀 14건과 FastAPI 세션·Unity 물리 API 회귀 11건이 통과했다.
- 백엔드 전체 pytest는 569건 통과, 5건 예상 실패, 기존 2건 실패(가상 배터리 대기열, 하이테크 도로 연결 감사)였다.

## 0.6.13.0 · 2026-12-07 · Apple LAN 빌드와 관제 충전 배속

- macOS 관제 앱이 체크아웃의 Python 서버를 시작하도록 하고 iOS Xcode 내보내기, LAN 접속 설정과 설치 절차를 추가했다.
- 관제의 1×/20×/60× 시각 배속을 물리 차량의 합성 충전에 반영하고 충전 잔여 시간을 갱신한다. 서버 운행 시계는 독립적으로 흐른다.
- 시연 제어 API에 선택적 `charge_speed` 필드를 추가했다. 기본값은 1×이며 기존 요청도 호환된다. 지도·설정·물리 통신 스키마는 유지한다.
- PPT, 촬영 영상, UI 캡처와 전용 임시 촬영 스크립트를 Git에서 제외한다.
- `dotnet build Assembly-CSharp-Editor.csproj`는 오류 0건, 충전·릴리스 버전 Python 테스트는 8건 통과했다.
- 백엔드 전체 테스트는 565건 통과, 5건 예상 실패, 기존 실패 2건(가상 배터리 대기열과 하이테크 도로 연결 감사)이다.
- Apple 플랫폼 빌드·서명과 실기기 LAN 실행을 검증하지 않았다.

## 0.6.12.0 · 2026-12-01 · 시연 조작 트리거 묶음·혼잡도 토글·페이드·둥근 미니맵

- 작업: 보행자 등장/서버 끊김을 "트리거"로 묶고 그 아래에 혼잡도 표시 켜기/끄기 버튼을 두었다. 혼잡 예상 도로는 도로별 0.8초 페이드인/아웃, 토글 시 레이어 전체가 페이드된다. 차량 추적 화면 미니맵은 렌더 텍스처를 둥근 테두리 마스크로 표시한다.
- 호환성: schema 변경 없음. PcOperatorControls에 OverviewScreenRect/OverviewTexture 추가, PlayMode 테스트 인셋 검사를 OverviewScreenRect로 변경.
- 검증: dotnet build(Presentation, PlayMode 테스트) 오류 0, Unity 재컴파일 오류 0.
- 미검증: 실제 화면 캡처와 PlayMode 테스트 미실행.

## 0.6.11.0 · 2026-12-01 · PC 관제 알림·시간 조작 정리와 모바일 호출 화면 개편

- 작업(PC): 화면 상단에 잠깐 나타났다 사라지는 알림 카드(정보·성공·경고·오류)를 추가하고 조작 피드백과 서버 연결 끊김/복구를 알림으로 보여준다. 시간 배속을 "현재 시각" 패널로 옮기고 1x 초과 시 시계 옆에 배속 배지를 표시한다. 보행자 등장·배차/경로 변경·요청 접수가 비활성일 때 이유를 표시한다. 시연 패널의 "전체 차량 연결 · 서버 끊김 시 제동"과 보행자 대기 문구는 삭제했다. 미니맵(overview) 카메라에 MSAA·SMAA·그림자와 좁은 clip 범위를 적용했다.
- 작업(모바일): 호출 화면을 택시 호출 방식의 단일 시트(출발/도착 → 호출 → 배정 → 탑승 → 이동 → 도착)로 바꾸고 진행 단계·배정 차량·서버 기준 남은 거리를 보여준다. 이동지원(계단 없는 접근·승하차 도움) 입력을 제거했다. PC 서버 주소와 나무·잔디 표시는 설정으로 옮겼다. 지도에 차량 모델을 서버 보고 위치로 표시하고 추적 줌을 당겼다.
- 이유: 사용자 요청에 따른 관제 화면 가독성과 승객 호출 흐름 단순화.
- 호환성/마이그레이션: 통신·지도·설정 schema 변경 없음. 모바일은 항상 service_needs=false/0/false로 요청하며 서버 이동지원 계약과 검사는 그대로 둔다. 이 모바일 이동지원 UI 제거는 AGENTS §13 Mobile_Passenger 이동지원 흐름과 다르며 사용자 결정에 따른 것이다. Presentation 어셈블리에 URP 런타임 참조를 추가했다.
- 검증: dotnet build(Presentation, Simulation, MapClient) — 오류 0. Unity Editor 재컴파일 오류 0. Unity Play 모드 PC/모바일 화면 캡처로 알림·시각 패널·전체 보기 속도·모바일 호출→도착 흐름·설정 서버 연결 확인(artifacts/ui_review/2026-12-01, 커밋 제외).
- 미검증/한계: 미니맵 화질 개선, 설정 입력칸 스타일, 비활성 이유 삭제 후 화면은 재캡처하지 않았다. EditMode/PlayMode 테스트 미실행. 모바일 '탑승' 단계 화면 미캡처.

## 0.6.10.0 · 2026-12-01 · PC 관제 시각·배속·차량 보기 표시 개선

- 작업: COZY 표시 시각 배속을 1x(현실 시간)/20x/60x로 바꿨다. 지도 헤더 "현재 시각"을 누르면 시·분 입력칸과 ▲▼(±1시간/±5분) 패널이 열리고, 다시 누르거나 바깥을 누르면 접힌다. 전체 보기의 차량별 속도를 각 화면 좌하단으로 옮기고 상단 배지에서는 뺐다. 실행 중 노드/Stop/허브 디버그 큐브를 숨긴다.
- 이유: 시연에서 시각 이동과 실제 시간 흐름을 직접 조작하고, 여러 차량 화면에서 속도를 단일 보기와 같은 위치에서 읽기 위해서다.
- 호환성/마이그레이션: 통신·지도·설정 schema 변경 없음. 운행 시계·차량 물리·센서·서버 혼잡 계산은 그대로이며 COZY 공유 프로필 에셋은 수정하지 않는다. 씬 파일의 마커 렌더러는 유지하고 런타임에만 끈다.
- 검증: `dotnet build InhaExpress.Client.Presentation.csproj`, `InhaExpress.Simulation.csproj` — 오류 0. 시각 패널 표시는 사용자 Player 실행으로 확인(숫자 잘림 수정 후 재확인 전).
- 미검증/한계: Unity Editor 컴파일 콘솔·EditMode/PlayMode 테스트 미실행. 시각 입력 오류 등 조작 피드백 문구는 HUD 표시 누락으로 아직 화면에 나오지 않는다.

## 0.6.9.0 · 2026-11-30

- 클라이언트 시작·설정 화면과 PC 관제 화면을 혼잡 경로·서버 복구 브랜치에 통합. 통신·지도 스키마 변경 없음. Unity 실기 검증 미실행.

## 0.6.8.0 · 2026-11-30

- congestion과 algorithms의 혼잡 경로·물리 운행 및 서버 복구 기능 통합. 계약 버전 변경 없음. 병합 검증은 커밋 본문 참고.

## 0.6.7.1 — 2026-11-29 · Android APK(IL2CPP) 빌드 실패 수정

- 작업: `Assets/CampusSim/Editor/Il2CppVersionHeaderGuard.cs`를 추가했다. IL2CPP 플레이어 빌드 동안만 루트 `VERSION`을 `VERSION.il2cpp-build-hidden`으로 옮기고 성공/실패와 관계없이 되돌린다. Editor 비정상 종료 후에는 다음 스크립트 로드에서 복구한다. Build/Build Profiles 창은 `BuildPlayerWindow.RegisterBuildPlayerHandler`로, `MobileClientBuild`(메뉴 빌드)는 직접 같은 가드를 쓴다. `Docs/MOBILE_LAN_DEMO.md`의 APK 미생성 기록을 갱신했다.
- 이유: IL2CPP는 프로젝트 루트에서 `-I"."`로 C++을 컴파일하고 Windows 파일명은 대소문자를 구분하지 않아, 루트 `VERSION`(내용 `0.6.7.0`)이 NDK libc++이 포함하는 표준 헤더 `<version>`으로 읽혔다. 그 결과 `version(1,1): error: expected unqualified-id` 등 22개 오류로 Android 빌드가 실패했다. `VERSION`은 AGENTS 규칙의 단일 버전 원본이므로 이름을 바꾸지 않았다.
- 호환성/마이그레이션: 통신 schema·map_version·설정 schema 변경 없음. 지도 manifest는 VERSION 해시와 build_project_version만 갱신했다. Mono 스크립팅 백엔드 빌드에는 영향이 없다. 빌드 중에는 루트 `VERSION`이 잠시 없으므로 같은 시점에 이를 읽는 도구는 실패할 수 있다.
- 검증: Unity 6000.3.21f1 재컴파일 오류 0, `InhaExpress > Build > Mobile Android APK` 빌드 성공(`artifacts/mobile-client/InhaMobil.apk`, 약 829 MB Development 빌드), 빌드 후 `VERSION` 복구 확인.
- 미검증/한계: Build Profiles 창의 Build 버튼 경로, APK 실기기 설치·실행, Python 테스트는 실행하지 않았다.

## 0.6.7.0 — 2026-11-29 · congestion에 improvements-autopilot 병합

- 작업: `improvements-autopilot`(0.6.3.0 주행 영구 정지 제거 · 0.6.4.0 차량 간 교착 해소 · 0.6.5.0 실주행 차로 현 버그·복구 독점 수정 · 0.6.6.0 전 경로 실주행 수정)을 `congestion`(0.6.1.0 혼잡 예상의 경로 비용 반영)에 병합했다.
- 작업: 충돌 해결. `unity_drive.py`는 autopilot의 `_plan_mission` → `_route_candidates` → `_adopt_route` 구조를 기준으로 혼잡 경로 판단을 다시 넣었다. 후보마다 차선 탐색(U턴 전이 `uturn`·`points_of` 유지)과 차선 없는 A*/Dijkstra가 `choose_route`/`plan_with_crowd`를 쓰고, 고른 후보의 판단을 `route_crowd`로 남긴다. 회전 지점 경유 2차 후보 탐색에도 같은 비용을 쓴다. `directed_lane_route`는 `uturn`·`uturn_cost_s`·`points_of`와 `excluded`를 모두 받는다. 나머지 충돌은 버전 문자열뿐이었다.
- 이유: 혼잡 경로 비용과 Unity 실주행 안정화(정지 복구·교착 중재)를 한 기준선에서 함께 시험하기 위해서다.
- 호환성/마이그레이션: 통신 schema·map_version은 그대로다. 설정 `crowd_prior.json` schema_version 2(0.6.1.0)와 autopilot의 `lane_profiles.json` 재생성을 모두 포함한다. 버전은 양쪽(0.6.1.0, 0.6.6.0)보다 큰 미사용 번호 0.6.7.0을 썼고 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: 혼잡 우회 비교(§8 증가량)는 U턴 전이 비용(30 s)을 넣지 않고 간선 주행 시간만 비교한다. 병합 후 Unity Editor Play 실주행은 실행하지 않았다(autopilot의 Unity 검증은 혼잡 반영 전 코드 기준). 경로 후보마다 탐색이 최대 4회로 늘어 계획 시간이 길어질 수 있으나 측정하지 않았다.

## 0.6.6.0 — 2026-11-29 · Unity 전 경로(182개) 실주행 시험에서 찾은 배터리·회전 복구·정차지 회전 대기·인하대역 거부 수정

- 작업(배터리): 주행 중 예비량(15%)에 닿으면 도로에서 멈추지 않고 새 작업을 받지 않은 채 차고로 충전 복귀한다. 탑승 전 픽업은 대기열로 되돌리고(`REQUEUED_BATTERY_RESERVE`), 탑승 중·복귀 중 임무는 계속한다. 배터리가 0일 때만 정지한다. 개별 차량 미션 API(`/v1/demo/unity/vehicles/{id}/mission`)는 목적지까지 간 뒤 차고로 돌아올 에너지+예비량이 없으면 `WAITING_PHYSICAL_BATTERY`로 거부한다.
- 작업(회전 복구): 회전·재정렬·후진 호의 차체 스윕 판정에 Unity가 보내는 실제 차체 앞/뒤 길이(`body_front_m/body_rear_m`)를 쓰고, 현재 LiDAR가 막힌 것으로 보는 회전·재정렬·후진 후보는 고르지 않는다(`manoeuvre_blocked`). 차체가 도로 띠 밖에 걸친 자세는 안쪽으로 돌아오는 동작만 허용해 재정렬하고, 새 미션도 거부 전에 재정렬을 시도한다. 회전이 막혔을 때 12 m 후진 상한에서 복구를 멈추지 않고 지수 간격(최대 30 s)으로 계속 재계획한다.
- 작업(정차지 회전 대기): 목적 정차지 8 m 안에서 다른 플릿 차량이 회전 중이면 남은 경로 15 m 이내에서 회전이 끝날 때까지(최대 45 s) 기다린다.
- 작업(미리보기): 예상 위치에서의 경로 미리보기(`preview_mission(origin=...)`)는 측정 위치에서 찍은 LiDAR 스캔을 쓰지 않는다. 배터리 검사가 60주년·하이테크→인하대역 미션을 경로 없음으로 거부하던 원인이다(배차 에너지 추정도 같은 함수를 쓴다).
- 작업: 운동학 대역(`stall_sim`) 차체를 실측 크기로 맞추고 장애물 클래스를 지정할 수 있게 했다. 회귀 시험(기숙사3 모퉁이 연석 자세, 실측 차체 스윕, 예상 위치 스캔 미사용, 배터리 예비량 복귀/미션 에너지 검사)을 추가했다. `Docs/UNITY_FLEET_PLAYTEST.md`에 전 경로 시험 결과를 기록했다.
- 이유: Unity에서 14개 정류장 사이 182개 방향 경로를 모두 실주행하는 동안 세 대 모두 대기(예비량에서 정지), V02 배터리 소진, V03이 기숙사3 모퉁이에서 약 35분 정지(그 뒤 다른 차량 시간 초과), 인하대역행 미션 거부가 나왔다.
- 호환성/마이그레이션: 통신 schema·map_version·geometry hash·lane profile·설정 schema 변경 없음. 직접 미션 API가 배터리 부족 시 409를 더 돌려줄 수 있다. 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: Player 빌드·성능 측정은 하지 않았다. 측정은 이 PC 한 대의 Editor Play 결과다. 직선 주행 제동 판정은 기존의 보수적 차체 길이를 유지한다. 정차지 회전 대기는 상대 회전 시간만큼(최대 45 s) 길어질 수 있다.

## 0.6.5.0 — 2026-11-27 · Unity 실주행 시험에서 찾은 차로 경로 현(chord) 버그·복구 서버 독점 수정

- 작업: `lane_path`의 연속 구간 합치기를 방향 비교만이 아니라 흡수되는 모든 꼭짓점이 합친 직선에서 5 cm 이내일 때로 제한했다. 기숙사2 진입 도로(way 281621314)가 445 m 직선 하나로 합쳐져 차로에서 최대 3.59 m 벗어나던 문제가 사라졌다(차로선 이탈 0.01 m).
- 작업: 도로 polyline의 Unity 좌표를 세션 단위로 캐시(`UnityDriveSession._edge_points`, `directed_lane_route(points_of=)`)하고 역주행 후보를 4/8/16/32/60 m로 줄였다(복구 1회 0.4 → 0.1 s). 실패한 복구는 2·4·8…최대 30초 지수 백오프로만 재시도한다.
- 작업: 회귀 시험 2개(긴 현 금지, 복구 백오프)와 `Docs/UNITY_FLEET_PLAYTEST.md`(Unity Editor Play 5회 결과)를 추가했다.
- 이유: Unity 실주행 첫 시험에서 V01이 경로 현을 따라 연석 0.3 m 옆에 붙어 LiDAR로 정지했고, 실패한 우회 복구가 1초마다 서버 세션 잠금을 독점해 세 대 모두 명령 만료로 25분간 정지했다.
- 호환성/마이그레이션: 통신 schema·map_version·geometry hash·lane profile·설정 schema 변경 없음. 차로 경로 형상이 실제 차로에 더 가까워져 경로 점 수가 늘어난다. 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: Player 빌드와 성능 측정은 하지 않았다. 배차기는 RETURNING 차량에 새 요청을 주지 않는다(효율 문제). 측정은 이 PC 한 대의 Editor Play 결과다.

## 0.6.4.0 — 2026-11-27 · 차량 간 교착 해소(플릿 대치 중재·양보 후진·주차 차량 추월)

- 작업: 두 플릿 차량이 서로 10 m 이내에서 LiDAR 위험으로 1.5초 이상 정지하면 결정적 우선권(기동 중 > 승객 탑승 중 > 차량 ID, 45초 유지)으로 한 대만 양보한다. 양보 차량은 주행 궤적(없으면 차체 축 직선)을 따라 6 m 후진하고 상대가 14 m 이상 멀어지거나 주행해 멀어지면 같은 `mission_id`로 재계획한다. 상대가 다시 막히면 추가 후진(최대 8회), 후진이 막히면 우선권을 넘긴다. 양보받는 차량은 그동안 LiDAR 차단 우회를 하지 않는다.
- 작업: 회전·재정렬·후진 등 계획 호가 있는 기동은 호의 차체 스윕으로만 LiDAR 판정한다. 반환에 가까워지는 표본은 클래스 여유(최소 0.2 m) 안에서 금지, 평행·이탈은 허용, 접촉은 항상 금지한다. 일반 주행 판정은 그대로다.
- 작업: 내 차로에 주차를 보고한 플릿 차량은 2차로 도로에서 반대 차로로 7 m smoothstep 전환해 추월한다(가까우면 정지 후 후진 먼저). 목적 정류장을 주차 차량이 점유하면 15 m 이내 대기 위치에서 도착 처리한다.
- 작업: `stall_sim.fleet_tour`(차량끼리 서로의 차체 외곽을 LiDAR 반환으로 보는 다중 차량 대역), 회귀 시험 5개, ADR 0016을 추가했다.
- 이유: 두 차량이 만나면 서로를 LiDAR 위험으로 보고 둘 다 영구 정지하는 교착(막다른 정류장 회전, 나란히 정지, 주차 차량 뒤, 점유 정류장)이 있었다.
- 호환성/마이그레이션: 통신 schema·map_version·geometry hash·설정 schema 변경 없음. 플릿 위치는 각 차량이 스스로 보고한 localization으로 양보 순서만 정하며 동작 허가는 각 차량 LiDAR만 판단한다. 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: Unity Play Mode 실주행, 실제 LiDAR 가림은 확인하지 않았다. 양보 대기는 상대 기동 시간만큼(최대 약 31초) 길어질 수 있다. 플릿 밖 객체와의 대치는 중재 대상이 아니다.

## 0.6.3.0 — 2026-11-27 · 주행 영구 정지 제거(검증된 회전 U턴 경로·자동 재계획·정지 감시)

- 작업: 방향 차로 경로 탐색에 실제 3점 회전이 가능한 지점에서만 역방향 쌍 edge로의 U턴 전이를 추가했다(`directed_lane_route(uturn=)`, `uturn_spot`). 회전 지점까지 주행 후 같은 `mission_id`로 회전·재계획한다. 404개 중 403개 방향 차로가 하나의 강연결 성분이 됐다(이전 240개).
- 작업: 3점 회전에 직진 후진 선행(`reverse_first_m`)을 추가하고 반대 방향 쌍 edge도 같은 도로 띠로 인정했다. 측정 자세가 계획과 다르면 N점 회전(`n_point_arcs`)으로 재계획한다. 도로 띠 끝은 벽이 아니므로 종방향은 멀어지는 동작만 허용하고 측방 경계는 유지한다.
- 작업: 차로 연결 곡선 판정을 탐색(쌍)과 실행(전체 경로)에서 일치시켰다. 최소 곡률은 실제 차로 곡선 반경 기준으로 보고 60° 이하 조밀한 굴곡은 mitre 이음으로 둔다.
- 작업: `lane_profiles.json`을 재생성했다(404 profiles). 다른 원본에 폭이 없는 graph way만 `road_extensions.json` 폭을 보조 원본으로 사용해 기숙사1 도로(way 1390060991)를 연결했다.
- 작업: `UnityDriveSession`에 정지 감시와 자동 복구를 추가했다. 제어기 `OFF_ROUTE`는 즉시, 외부 보류가 아닌 내부 정지는 3초 후 현재 자세에서 재계획→N점 재정렬→주행 궤적 후진(`prepare_reverse_out`) 순으로 복구한다. 저속 출발 보조(최대 +0.6 m/s), 측방 오프셋 도착 판정, 방향이 맞는 차량의 전방 차로 합류(`merge_ahead`)를 추가했다.
- 작업: LiDAR 위험이 정지 상태로 3초 지속되면 막힌 차로 edge를 90초 회피하고 우회한다(먼저 후진 후 회전). 회전 중에는 원형 금지영역 대신 계획 호 차체 스윕 검사를 기준으로 한다. 장애물 통과 판단은 하지 않는다.
- 작업: 운동학 대역 감사 도구 `campus_sim.stall_sim`, 회귀 시험 `test_stall_recovery.py`(10개), ADR 0015를 추가했다.
- 이유: PC 물리 운행 중 막다른 Stop·짧은 교차로 구간·차로 이탈·회전 오차·저속 출발 실패·장애물 앞에서 차량이 영구 정지했다. 5초 이상 정지 없이 운행하도록 했다.
- 호환성/마이그레이션: 통신 schema·map_version·geometry hash·설정 schema는 바꾸지 않았다. `lane_profile_hash`가 바뀐다(`lane_profiles.json` 재생성). 후진·회전 명령은 기존 protocol 4~6 `MANEUVER` 범위(-5 km/h 이상) 안이다. 0.6.1.0·0.6.2.0은 `algorithms` 브랜치가 이미 사용해 다음 미사용 번호를 썼다. 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: Unity Play Mode 실주행, WheelCollider·실제 센서 노이즈·연석 오검출·다중 차량 상호작용은 확인하지 않았다. 동적 객체가 3초 이상 막아도 우회를 시도한다. 수치는 모두 시뮬레이션 튜닝 값이다.

## 0.6.1.0 — 2026-11-29 · 혼잡 예상을 경로탐색 비용에 반영

- 작업: `campus_sim.crowd_routing` 추가. 시간대 prior의 CAUTION/AVOID 도로에서 구역 안 길이를 합성 저속(2.5 m/s)으로 지나는 시간을 경로 비용에 더한다(ETA·가상 재생 포함). AVOID는 §8대로 제외 우회를 찾아 증가가 `max(90초, 경로시간×0.3)` 이내면 우회(`CROWD_AVOIDANCE`), 아니면 선택 패널티(1 s/m)를 넣은 저속 통과(`CROWD_SLOW_PASSAGE`)로 고른다. 패널티는 ETA에 넣지 않는다.
- 작업: 가상 배차 왕복·충전 대기 계산, Unity 물리 자동 운행의 차선 경로(`directed_lane_route`의 `excluded`)와 차선 없는 A*/Dijkstra, 회차 비교, 물리 배차 예상 시간, 웹 A*/Dijkstra 구간 비교에 같은 비용을 적용했다. `RoutePlan`에 `edge_costs_s`와 `crowd` 판단 기록을 추가했다.
- 작업: 웹 툴바 "혼잡 반영" 켜기/끄기(`POST /v1/demo/control {"crowd_routing": bool}`), 차량 카드의 "혼잡 구간 우회/저속 통과 (예상)", 상태의 `crowd_routing`·차량 `route_crowd`, `/v1/demo/crowd`의 `routing`을 추가했다. 테스트 `test_crowd_routing.py` 15개 추가.
- 이유: 혼잡·비룡플라자 우회(AGENTS §6·§8, M3)를 표시뿐 아니라 실제 경로 선택에 반영하기 위해서다.
- 호환성/마이그레이션: `configs/crowd_prior.json` 설정 `schema_version` 1→2(`routing` 필수). 통신 schema·map_version은 그대로다. 기본값이 켜짐이라 혼잡 시간대에는 같은 요청의 경로·ETA가 이전보다 길어질 수 있다. 끄면 이전 경로와 같다. API 응답에는 필드만 추가됐다. 태그 v0.6.2.0~v0.6.6.0은 다른 브랜치가 이미 사용 중이며 v0.6.1.0은 미사용이라 이 번호를 썼다.
- 검증: `pytest backend/tests` — 525 passed, 5 xfailed, 2 failed(변경 전 HEAD와 같은 기존 실패: test_battery_fleet, test_connection_audit). 웹 `/demo/` 10:25에서 기숙사1→학생회관이 비룡플라자 앞을 우회하는 것과 카드 문구를 화면으로 확인했다.
- 미검증/한계: 혼잡 수치는 합성 prior이며 실측이 아니다. 차량 제어 속도(CAUTION 감속), 센서 관측 혼잡, 운행 중 재계획(A* Full Replan/D* Lite)은 없다. Unity 물리 실제 주행, PC/모바일 Unity 화면 문구, 경로 계획 시간 증가(계획당 탐색 최대 4회)는 확인하지 않았다.
## 0.6.3.0 — 2026-11-27 · 내비게이션 미니맵과 관제 경로 표시

- 작업: 기본 미니맵을 차량 중심 세로 130m 범위로 확대하고 선택 차량의 남은 경로를 표시한다. 전체 모드에는 차량별 남은 경로를 표시하며 지도 밖 경로선을 잘라낸다.
- 작업: 전체 지도 구도를 기숙사 외곽 후보를 제외한 정류장·허브 범위와 35m 여백으로 변경한다. 외곽 도로와 정류장 데이터는 유지한다.
- 이유: 주행 위치와 예정 경로를 쉽게 파악하고 전체 화면의 캠퍼스 가독성을 높인다.
- 호환성: PC 표시 전용이며 통신/DB schema·경로 계획·차량 제어·모바일 UI 변경 없음.
- 검증: 관련 C# 6개 어셈블리 컴파일 통과. Unity에서 V03 주행 중 확대 미니맵과 전체 모드 경로선을 확인했다. git diff --check 통과 및 버전 manifest 재생성.
- 한계: 마지막 전체 지도 범위 조정은 컴파일만 확인했다. 수정된 PlayMode 테스트 러너·성능 측정·모바일 실기기 시험은 실행하지 않았다.

## 0.6.2.0 — 2026-11-27 · PC 서버 복구 제어와 차량 위치 미니맵

- 작업: PC 자동 서버에 지속 DB 기본값을 연결하고, 관제 서버 끊김/복구 버튼으로 같은 DB와 실행 설정을 재사용한다. 중복 실행을 막고 외부 서버 제어는 비활성화한다.
- 작업: 기본 차량 추적에 현재 위치 미니맵, 전체 모드에 전체 지도/V01/V02/V03 가로 4분할을 추가했다.
- 이유: 관제에서 서버 복구를 시연하고 차량 시점과 캠퍼스 내 위치를 함께 확인한다.
- 호환성: 통신·DB schema 유지. Python 단독 실행 기본값 유지. Unity 자동 실행은 기존 DB가 있으면 복원을 시도한다. 차량 제어와 모바일 UI는 변경하지 않았다.
- 검증: 관련 C# 6개 assembly 컴파일 성공. backend 복구 테스트 15 passed. Unity에서 서버 종료 0/3 → 같은 DB 재실행 READY/3/3, 주행 차량 추적 미니맵 및 4분할 전환을 확인했다.
- 한계: 수정한 PlayMode 테스트 러너 미실행. 추가 카메라 FPS/메모리 및 모바일 실기기 미측정. 서버 버튼 검증은 대기 차량 기준이다. 기존 통합 전체 pytest의 main 재현 실패 2건은 이전 기록을 따른다.

## 0.6.1.0 — 2026-11-26 · main 클라이언트와 algorithms 서버 복구 통합

- 작업: main 5d854d67의 모바일 배정 차량 자동 포커스·PC 다중 카메라·최신 맵과 algorithms 0e6f5cc2의 SQLite 운송 복원·관제 복구 안내·실행기·차량 3대 기록기를 병합했다.
- 이유: 최신 팀 클라이언트와 검증한 서버 재시작 복구 기능을 같은 프로젝트에서 사용한다.
- 호환성: 통신/DB schema는 변경하지 않았다. main 지도와 거점 설정을 유지하고 버전 metadata만 재생성했다. 이전 로컬 씬/거점 편집과 시험 DB는 원래 폴더에 보존했다. 이전 DB의 지도/정책 호환성은 보장하지 않으며 통합 시험은 새 DB로 시작한다.
- 검증: 새 환경 Python 527 passed, 2 failed(main에서도 같은 실패), 5 xfailed. Unity C# 6개 assembly 컴파일 통과, 복구 서버 READY 및 지도 payload 동일성/LFS 238개 해시 확인.
- 한계: Docs/MAIN_RECOVERY_INTEGRATION.md의 결과를 따른다. 이전 실주행 증거는 이전 환경의 기록이며 이번 통합본의 실주행 통과를 의미하지 않는다.
## 0.6.5.0 — 2026-11-30 · PC 관제 화면 재배치와 COZY 시각 연동

- 작업: 운행 로그 탭에 요청 대기열을 합치고 운송 요청 카드를 줄였다. 기존 요청 대기열 자리에 시연 조작 패널(배차 방식·경로 탐색·연결 끊김 시연·보행자 등장·시간 배속 1x/1.5x/2x·혼잡 범례)을 만들었다.
- 작업: 지도 헤더에서 "다음 혼잡 시간대"·"혼잡 예상 표시"·"기본 시각"·"연결 끊김 시연" 버튼을 없애고 COZY 현재 시각을 표시했다. 하단 바를 지워 지도를 60px 넓혔다. 기본/전체 보기를 네모 1개/2×2 아이콘으로 바꿔 지도 우하단에 가로로 배치했다.
- 작업: PC 혼잡 prior가 COZY 시각(HH:MM)을 따르도록 기존 `POST /v1/demo/crowd/time` `set`을 최대 2초 간격으로 보낸다. 시간 배속은 `CozyOperatorClock`이 런타임에 COZY 시간대에만 추가 시간을 더하며 공유 PerennialProfile 에셋은 수정하지 않는다.
- 이유: 시연 조작을 한곳에 모으고 지도 표시 영역을 넓히며, 화면 시각과 혼잡 예상 시각을 일치시키기 위해서다.
- 호환성/마이그레이션: 서버 코드·통신 schema·map_version·설정 schema는 바꾸지 않았다. 차량 물리·센서·제어·서버 운행 시계는 1배속 그대로다. PC가 실행 중이면 웹에서 바꾼 혼잡 시각이 2초 안에 COZY 시각으로 되돌아간다. PC 혼잡 표시 숨김 기능은 제거했다.
- 검증: `dotnet build`로 Presentation, Simulation, EditMode/PlayMode 테스트 어셈블리 컴파일 — 오류 0건. VERSION 해시와 지도 manifest 갱신.
- 미검증/한계: Unity Editor 컴파일, EditMode/PlayMode 실행, PC 실제 화면, COZY 배속·혼잡 동기화 실동작, backend pytest(FastAPI 미설치 환경)는 실행하지 않았다. 새 스크립트 `.meta`는 직접 생성했다.

## 0.6.4.0 — 2026-11-30 · 클라이언트 시작 및 설정 화면

- 작업: PC·모바일 시작 화면, 서버 연결 재시도, 설정·종료 UI와 빌드 설정을 추가하고 씬·렌더링 설정 변경을 포함했다.
- 이유: 클라이언트 실행과 연결 상태를 안내하고 사용자가 화면 설정을 조정할 수 있도록 한다.
- 호환성/마이그레이션: 프로젝트 버전을 동기화했으며 통신 schema와 map_version은 변경하지 않았다. 새 기능을 사용하려면 빌드를 다시 생성해야 한다.
- 검증: git diff --check 및 버전·지도 manifest 해시 확인.
- 미검증/한계: Unity 컴파일·PlayMode·실제 PC/모바일 화면, 렌더링 성능은 확인하지 않았다.

## 0.6.0.0 — 2026-11-17 · main에 모바일 자동 포커스·PC 다중 카메라 보기 병합

- 작업: `merge-mobile-pc-client`(0.5.13.0 모바일 배정 차량 자동 포커스 + 0.5.14.0 PC 운행 지도 기본/전체 보기, 0.5.15.0 병합)를 main에 병합했다. main은 0.5.11.1에서 갈라진 뒤 변경이 없어 충돌은 없었다.
- 작업: 사용자 요청으로 프로젝트 버전을 0.6.0.0으로 올렸다. 0.6 계열은 PC 관제 다중 카메라와 모바일 승객 자동 포커스가 main에 함께 들어간 기준선부터 시작한다.
- 이유: 두 클라이언트 기능을 main 기준선으로 모은다.
- 호환성/마이그레이션: 표시 전용 변경이며 차량 Transform·서버 상태·통신 schema·map_version·설정 schema는 바꾸지 않았다. 버전 B 자리 증가는 사용자 지정이며 호환되지 않는 계약 변경은 없다. 기존 태그는 이동하지 않았다.
- 검증: 커밋 본문에 기록한 명령과 결과를 따른다.
- 미검증/한계: Unity Editor 재컴파일, PlayMode 시험 실행, PC·모바일 실제 화면, 모바일 실기기는 확인하지 않았다.

## 0.5.15.0 — 2026-11-17 · mobile-client와 pc-client-multi-camera-view 병합

- 작업: `mobile-client`(0.5.13.0 모바일 지도의 배정 차량 자동 포커스)와 `pc-client-multi-camera-view`(0.5.14.0 PC 운행 지도 기본/전체 보기)를 새 브랜치 `merge-mobile-pc-client`에서 병합했다.
- 작업: `PcOperatorControls` 충돌 해결: `LateUpdate`에서 선택 차량 추적 → 지도 지점 추적(`TrackMapPoint`) 완화 이동 → 전체 보기 칸 갱신(`UpdateFleetPanes`) 순서로 둘 다 유지했다. `Zoom`은 전체 보기 → 차량 추적 → 지점 추적 → 지도 순서다. PlayMode `PcCameraNavigationTests`는 양쪽 신규 시험을 모두 보존했다.
- 이유: 모바일 승객 지도 포커스와 PC 다중 카메라 관제를 한 기준선에서 함께 시험하기 위해서다.
- 호환성/마이그레이션: 두 기능 모두 표시 전용이며 차량 Transform·서버 상태·통신 schema·map_version은 바꾸지 않았다. 지점 추적은 모바일, 전체 보기는 PC에서만 호출한다. 기존 태그 v0.5.13.0·v0.5.14.0은 이동하지 않았다.
- 검증: Unity 6000.3.21f1 Roslyn과 Bee 응답 파일로 `InhaExpress.Client.Presentation`, `InhaExpress.Client.Tests.PlayMode`를 임시 폴더에 컴파일했다. 오류 0건. `pytest backend/tests` — 510 passed, 5 xfailed, 2 failed(v0.5.9.0부터 같은 기존 실패: test_battery_fleet, test_connection_audit).
- 미검증/한계: Unity Editor 안의 재컴파일, 나머지 어셈블리(PC·Mobile·Assembly-CSharp·EditMode) 컴파일, PlayMode 시험 실행, 실제 화면은 확인하지 않았다.

## 0.5.14.0 — 2026-11-17 · PC 운행 지도 기본/전체 보기

- 작업: PC 운행 지도 오른쪽 위에 기본/전체 전환을 추가했다. 기본은 기존 운영 지도·선택 차량 추적 그대로다. 전체는 지도 영역을 차량 ID 순으로 나눠 차량별 추적 카메라(V01~V03)를 나란히 보여 주고, 칸마다 차량 상태·속도 배지를 표시한다. 배지를 누르면 그 차량이 선택된다.
- 작업: 전체에서는 지도 투영 오버레이(차량 핀·경로 선·혼잡 예상)와 선택 차량 속도 패널을 숨기고, 휠은 세 칸 공통 추적 거리만 바꾼다. 차고 표시 모델은 추적 화면과 같이 전체 보기 카메라에서도 가린다. 식생 표시 거리는 전체 보기 카메라 위치도 함께 고려한다(`VegetationDisplaySettings.ExtraViewpoints`).
- 작업: PlayMode 시험 `FleetViewShowsEveryVehicleSideBySideAndRestoresTheSingleView`를 추가했다.
- 이유: 차량 3대의 주행 화면을 한 번에 관제하기 위해서다.
- 호환성/마이그레이션: PC 표시 전용이다. 선택·추적 상태, 차량 Transform·센서·주행 명령, 통신 schema·map_version은 바꾸지 않았다. 모바일은 영향이 없다. 버전 0.5.12.0·0.5.13.0은 다른 브랜치의 태그가 이미 사용해 다음 미사용 번호를 썼다.
- 검증: Unity 6000.3.21f1의 Roslyn과 Bee 응답 파일로 변경 어셈블리 6개(MapClient, Presentation, Assembly-CSharp, Simulation, Tests.PlayMode, Tests.EditMode)를 컴파일했다. 오류 0건.
- 미검증/한계: Unity Editor 안의 재컴파일, 실제 화면 확인, 추가한 PlayMode 시험은 실행하지 않았다. 전체 보기는 카메라 3대가 동시에 그리며 FPS·배치 수·메모리는 측정하지 않았다.

## 0.5.13.0 — 2026-11-17 · 모바일 지도의 배정 차량 자동 포커스

- 작업: 모바일 지도가 본인 요청에 배정된 차량이 있으면(ASSIGNED~DROPOFF_SERVICE) 같은 쿼터뷰로 그 차량의 서버 표시 좌표를 부드럽게 확대·추적하고, 없으면 캠퍼스 전경을 보여준다. `PcOperatorControls`에 지도 지점 추적(`TrackMapPoint`/`StopTrackingPoint`)을 추가했고 모바일의 "전체" 버튼을 제거했다.
- 이유: 승객이 호출 후 자기 차량의 위치를 찾지 않고 바로 볼 수 있게 한다.
- 호환성/마이그레이션: 표시 전용이며 차량 Transform·서버 상태·통신 schema·map_version은 바꾸지 않았다. PC 관제 카메라 동작은 그대로다. 확대 범위(세로 반폭 45m)는 합성 표시값이다. `v0.5.12.0` 태그는 algorithms 브랜치 커밋(68280a3b)이 이미 사용하므로 다음 미사용 버전을 썼다.
- 검증: 열린 Unity 6000.3.21f1 Editor에서 재컴파일 오류 0건. PlayMode `MobilePassengerFlowTests` 2/2, `PcCameraNavigationTests` 5/5 통과(신규: 대기 중 전경 유지 → 배정 시 추적 → 위치 갱신 추종 → 완료 시 전경 복귀, 지점 추적의 완만한 이동·초기화).
- 미검증/한계: 모바일 Player 빌드·실기기와 실제 Python 서버 연결 화면에서는 확인하지 않았다. 차량은 여전히 핀으로만 표시하며 좌표는 상태 조회 주기(기본 1초)로 갱신된다. 배차 중 수동으로 전경을 볼 방법은 없다.

## 0.5.14.0 — 2026-11-22 · 차량 3대 복구 기록 및 검증

- 읽기 전용 자동 기록기로 준비·접속 불가·새 run 복원·차량별 재주행·전체 완료/차고 복귀 상태를 저장한다. 요청 제출/초기화나 프로세스 종료는 하지 않는다.
- 차량 재연결 순서가 달라도 배정 유지, 신선한 관측 이전 제어 대기, 중복 명령 재전송의 멱등성을 검증했다. 기록기 판정은 불완전/오래된 관측을 거부한다.
- 실제 Unity 혼합 단계(V02 승객 운송, V01/V03 복귀)에서 수동 서버 재시작 후 요청/배정 3건 유지, 세 차량 새 mission 재주행, 완료 3건, 전체 복귀 및 DB returned=true 확인.
- 검증: 관련 Python 테스트 17개 통과, API 0.5.14.0 초기화 통과.
- 호환성: 런타임 DB/통신 schema 변경 없음. 버전 변경 후 지도 재생성 및 payload 동일성 검증.
- 한계: 자동 재기동/정밀 제동·충돌 회피 성능/세 차량 모두 승객 운송 중 재시작은 미검증. 로컬 씬 변경이 있는 환경에서 검증했고 별도 씬·메시 변경은 포함하지 않는다. 이전 차단·중단 기록도 별도 보존한다.

## 0.5.13.1 — 2026-11-17 · 지도 버전 해시 수정 및 운송 중 복구 검증

- 버전 변경 뒤 지도 manifest가 이전 VERSION 해시를 참조해 서버 시작을 거부하는 문제를 정상 지도 재생성으로 수정했다. payload 해시 동일성을 확인했다.
- 실제 Unity V03 IN_TRANSIT 중 사용자 서버 종료·재시작 후 동일 요청/차량 복원, 새 mission 주행, 완료 1건, 차고 복귀·배정 해제·충전 및 DB returned=true를 확인했다.
- 검증: 저장된 시험 근거 9개 조건 통과. 릴리스 지도 원본/payload 해시 검증 및 API 초기화 확인. DB/schema 변경 없음.
- 한계: 단일 요청/경로, 수동 서버 재시작. 정밀 제동 측정·다중 차량 동시 복구는 미검증. 시험은 별도 로컬 씬 변경이 있는 환경에서 수행했다.

## 0.5.13.0 — 2026-11-17 · 관제 복구 안내 및 간편 실행

- PC 관제에 저장 모드, 새 관측/재계획 대기, 복원 완료, 저장 실패 및 연결 대기를 표시한다. 저장 실패 시 상태 조회를 유지하면서 제어 차단을 유지한다.
- 전용 SQLite DB를 사용하는 CMD/PowerShell 실행기를 추가했다. 포트 충돌과 손상 DB를 거부하고 기존 DB를 보존한다.
- 호환성: 상태 응답에 선택적 recovery 객체 추가. 기존 메모리 모드와 DB schema는 유지하며 구버전 서버는 미지원 안내를 표시한다.
- 검증: 관련 Python 48개, 변경 Unity assembly 2개 컴파일 통과. 실제 Unity V02에서 사용자 서버 종료/재시작 후 동일 요청 복원, 새 mission 주행, 운송 완료 1건 확인.
- 한계: 자동 서버 재기동·모바일·다중 요청 복구 및 이번 시험의 정밀 제동 측정/차고 복귀 완료는 미검증. 별도 로컬 씬/메시 변경은 포함하지 않았다.

## 0.5.12.0 — 2026-11-16 · 서버 재시작 후 물리 운송 상태 복원

- SQLite 저장 옵션으로 요청·중복 명령 응답·배차/운송 단계·배터리 상태를 transaction에 저장하고 재시작 시 복원한다.
- 새 run ID와 신선한 차량 관측으로 같은 구간을 재계획하며, 저장 실패/손상/지도·정책 불일치는 운행을 차단한다. 기본 메모리 모드는 유지한다.
- 검증: 관련 Python 58개 통과. 실제 Unity V01에서 서버 강제 종료→정지→같은 요청 복원→운송 완료→정문 차고지 복귀/충전 1회 확인. 연결 단절 반복 3회 및 저장 미적용 실패 근거도 포함한다.
- 한계: 단일 서버 전용 opt-in. 자동 서버 재기동, 모바일 통합, 여러 프로세스의 동시 DB 소유는 지원하지 않는다. 설정은 Docs/SERVER_RECOVERY.md, 실제 근거는 artifacts/validation/2026-11-16-durable-restart를 참고한다.

## 0.5.11.1 — 2026-11-13 · 병합 후 PlayMode 시험 컴파일 오류 수정

- 작업: algorithms의 `PoseProbeVehicle` 시험 차량에 week8이 `IAutonomousVehicle`에 추가한 `SteeringRateRadPerSecond`를 구현했다.
- 이유: 병합 후 `InhaExpress.Client.Tests.PlayMode` 어셈블리가 CS0535로 컴파일되지 않아 Unity가 Play 모드에 들어가지 못했다.
- 호환성/마이그레이션: 시험 코드만 바뀌었다. 런타임·통신 schema·map_version은 그대로다.
- 검증: Unity 6000.3.21f1의 Roslyn과 Bee 응답 파일로 프로젝트 어셈블리 9개와 Assembly-CSharp/Assembly-CSharp-Editor를 컴파일했다. 모두 오류 0건.
- 미검증/한계: Unity Editor 안의 재컴파일, Play 모드 실행, PlayMode 시험은 실행하지 않았다.

## 0.5.11.0 — 2026-11-13 · main에 road-density 병합

- 작업: road-density(도로 혼잡 예상 시간대 prior 표시, 다음 혼잡 시간대/기본 시각 버튼, `crowd.py`, `configs/crowd_prior.json`, 웹·Unity PC 혼잡 오버레이)를 main에 병합했다.
- 작업: 관제 HUD 충돌은 지도 머리글을 오른쪽부터 날씨 토글 → 연결 끊김 시연 → 혼잡 표시/다음 혼잡 시간대/기본 시각 순서로 배치했다. 혼잡 범례는 지도 하단 둘째 줄 오른쪽에 두고 보행자 안내 문구 폭을 줄였다. 구현 현황 문서 첫 줄에 있던 LiDAR 항목을 제목 아래로 옮겼다.
- 이유: 혼잡 예상 표시 작업을 main 기준선으로 모은다.
- 호환성/마이그레이션: 혼잡 prior는 표시 전용이며 경로 비용·운행 시계는 바꾸지 않는다. 통신 schema·map_version은 바꾸지 않았다. 기존 태그 `v0.5.7.0`은 road-density의 이전 커밋(901f7676)을 가리키며 이동하지 않았다.
- 검증: `pytest backend/tests` — 510 통과, 5 xfail, 2 실패(0.5.9.0부터 같은 기존 실패: 배터리 부족 순환, 하이테크 연결 감사).
- 미검증/한계: Unity 컴파일, EditMode `CrowdOverlayTests`, HUD 배치 화면 확인은 실행하지 않았다. 좁은 화면(1280px 등)에서 지도 제목이 줄어들 수 있다.

## 0.5.10.0 — 2026-11-13 · main에 algorithms 병합

- 작업: algorithms 브랜치(0.5.3.1~0.5.4.4: 재연결 시 관측 세대 분리와 최신 위치 보호, Unity 단절 시 제동 유지, PC 차량 연결 끊김/복구 시연, 제어 연결 차량 수 표시, 운송 단계별 복구 검증, PC용 로컬 Python 환경 준비 스크립트)를 main에 병합했다.
- 작업: 관제 HUD 충돌은 week8 배치를 유지했다. '연결 끊김 시연' 버튼은 지도 머리글의 날씨 토글 왼쪽에, 연결 상태 문구는 지도 하단 배차/경로 선택과 보행자 버튼 사이에 두었다. `.gitignore`는 세 규칙(`.mcp.json`, 검증 산출물, `.venv/`)을 모두 유지했다.
- 이유: 분기된 재연결·복구 작업을 main 기준선으로 모은다.
- 호환성/마이그레이션: 통신 schema·map_version은 바꾸지 않았다. algorithms가 추적하던 `artifacts/validation/` 기록은 그대로 추적되며, 새 검증 산출물은 week8 `.gitignore` 규칙에 따라 제외된다.
- 검증: `pytest backend/tests` — 491 통과, 5 xfail, 2 실패(0.5.9.0과 같은 기존 실패: 배터리 부족 순환, 하이테크 연결 감사).
- 미검증/한계: Unity 컴파일, PlayMode 재연결 시험, HUD 배치 화면 확인은 실행하지 않았다.

## 0.5.9.0 — 2026-11-13 · main에 lidar-ground-segmentation 병합

- 작업: protocol 6 원시 거리 영상, Python 기하 지면 분리(`lidar_ground`), 회전 호·경로 corridor 판단(ADR 0014)을 main에 병합했다. week8에서 들어온 합성 날씨/노면 정책(관측거리 제한, 감속도·반응시간·여유, 불완전 관측/결빙 보류, 환경 변경 후 5회 확인, 일반화한 재출발 속도 상한)을 lidar 판단 로직 위에 결합했다.
- 작업: protocol 6 `LidarScan`과 Unity `PhysicalLidarFrame`에 `weather`·`road_condition`·`observation_complete`를 추가했다. Unity는 날씨로 제한된 유효 거리(`EffectiveRangeM`)를 `max_range_m`으로 보낸다. 측정 차체/조향 선택 필드는 protocol 5와 6에서 받는다. week8의 접지 평면 필터와 의미 분류는 PC 점군 표시·오버레이 전용으로 남겼다.
- 이유: 두 브랜치가 같은 LiDAR 정지 문제를 서로 다르게 고쳤다. 사용자 결정에 따라 판단 로직은 lidar 브랜치 것을 유지했다.
- 호환성/마이그레이션: PC 클라이언트는 protocol 6을 보내므로 서버와 함께 갱신해야 한다. 서버는 protocol 1~6을 받는다. week8의 측정 차체 swept-body 판단, 보행자 정지 유지, 재출발 TTC 상한(clearance/2.25)은 채택하지 않았다. 이를 전제로 한 Python 시험 5개는 사유를 단 strict xfail로 표시했다. week8 PlayMode 시험은 protocol 6 프레임과 센서 detection을 확인하도록 고쳤다.
- 검증: `pytest backend/tests` — 484 통과, 5 xfail, 2 실패. 실패 2개(`test_battery_fleet`의 배터리 부족 순환, `test_connection_audit`의 하이테크 연결)는 이 병합이 건드리지 않은 파일의 시험으로 week8 병합 직후 main에도 있던 실패다. protocol 6 날씨/노면 정책 시험 3개를 추가했고 계약 JSON Schema를 재생성했다.
- 미검증/한계: Unity 컴파일과 PlayMode 시험, 실제 주행은 실행하지 않았다. `lidar_corridor.py`는 더 이상 `evaluate_lidar`에서 쓰지 않지만 단위 시험과 함께 남겨 두었다.

## 0.5.8.0 — 2026-11-13 · main에 codex/week8-integration 병합

- 작업: codex/week8-integration(0.5.7.0 캠퍼스 씬·관제·센서·모바일 정리, COZY 패키지 포함)을 main에 병합했다. `.gitignore` 충돌은 main의 `.mcp.json`과 week8의 검증 산출물 제외 규칙을 모두 유지했다.
- 이유: 분기된 통합 브랜치를 main 기준선으로 모은다.
- 호환성/마이그레이션: week8 변경을 그대로 가져오며 통신 schema·map_version은 바꾸지 않았다. 프로젝트 버전만 0.5.8.0으로 동기화했다.
- 검증: `pytest backend/tests/test_release_version.py` 1개 통과. 전체 backend 시험은 마지막 병합 커밋에서 실행한다.
- 미검증/한계: Unity Editor/PlayMode·Player/모바일 빌드는 실행하지 않았다.

## 0.5.7.0 — 2026-11-09 · 캠퍼스 씬 및 누적 클라이언트 기능 정리

- 작업/이유: 가을 녹지·풀 밀도, 도로/운동장/건물/쉼터/허브 표현을 개선하고 60주년·5호관 정류장을 전면으로 이동했다. 농구 코트 뒤 건물 표현을 단순 계단으로 대체했다. 누적된 관제·LiDAR/TTC·보행자·COZY 날씨·모바일 LAN 연결 변경을 함께 포함한다.
- 호환성/마이그레이션: Unity와 Python을 함께 갱신한다. 통신 schema와 map_version은 독립적으로 유지하며 프로젝트 버전은 0.5.7.0으로 동기화한다. COZY 내장 패키지 및 씬 참조 에셋을 포함한다. 생성 백업, 일회성 검증 실행기, 캡처, 빌드 결과는 커밋에서 제외한다.
- 검증: 버전/정류장/지도/LiDAR 회귀 74개 통과(HTTP 관련 5개 제외), 여섯 허브-정류장 왕복 그래프 연결 확인. 계단/두 승강장과 도로 교집합 0m². 도로 표본 783,465개에서 지형 관통/Collider 불일치 0건. 아래 과거 시험 기록은 당시 결과이며 이번 커밋의 전체 재검증을 의미하지 않는다.
- 미검증/한계: HTTP TestClient 관련 시험, 전체 Unity 회귀, 새 Player/모바일 빌드 및 실제 성능/전 경로 물리 주행은 이번 정리에서 검증하지 않았다. 출입구·계단은 합성/미검증 후보다.

## 0.5.7.0 (road-density 브랜치) — 2026-11-09 · 도로 혼잡 예상(시간대 prior) 표시와 혼잡 시간대 이동

- 작업: `configs/crowd_prior.json`과 `campus_sim.crowd`를 추가한다. 다섯 시간대 pulse로 합성 구역 8개의 ρ_prior를 계산하고, 양방향 도로 209개에 NORMAL/CAUTION/AVOID를 매긴다. CLOSED는 만들지 않는다.
- 작업: `GET /v1/demo/crowd`(PC/웹 전용 스냅샷)와 `GET /v1/demo/unity-roads`(Unity 좌표 정적 도로 형상)를 추가한다. 웹 지도 도로에 `road_id`를 붙이고 색·점선·범례·토글로 표시한다. Unity PC에 `CampusCrowdOverlay`, 토글 버튼, 범례를 추가한다. 모바일에는 추가하지 않는다. PC 서버 번들에 설정 파일을 포함한다.
- 작업: 웹과 Unity PC에 "다음 혼잡 시간대"/"기본 시각" 버튼과 `POST /v1/demo/crowd/time`을 추가한다. 혼잡 예상의 시각만 바꾸며 운행 시계는 그대로다(PC 모드는 1배속 고정).
- 이유: AGENTS §7/§8 혼잡 시간대와 비룡플라자 앞 회피를 관제 화면에서 먼저 확인하기 위해서다(M3 일부).
- 호환성/마이그레이션: 기존 `/v1/demo/state`, `/v1/demo/unity-map`, `server_map.json` schema와 geometry_hash는 바뀌지 않는다. 씬 재import가 필요 없다. 웹 `roads` 항목에 `road_id` 필드가 추가된다.
- 검증: backend pytest 409개 통과, Unity EditMode 60/60 통과, 웹과 PC_Bootstrap Play 화면을 확인했다. 상세는 Docs/CROWD_PRIOR.md를 따른다.
- 미검증/한계: 합성 구역·생성률이다. 경로 비용·배차·제어에 반영하지 않는다. 센서 관측 혼잡, 모바일, PlayMode 자동 테스트, 성능 측정은 하지 않았다. 0.5.4.0~0.5.6.0 태그는 다른 브랜치에서 이미 사용해 0.5.7.0을 쓴다.

## 0.5.5.0 (lidar-ground-segmentation 브랜치) — 2026-11-09 · LiDAR 기하 기반 지면 분리와 회전/교차로 정지 수정

- 작업: PC LiDAR를 물리 protocol 6으로 전환한다. Unity는 360×7 원시 거리 영상(`ranges_mm`)·채널 고각·센서 오프셋·WheelCollider 접지 평면만 보내고, 지면 평면 필터·`hit.normal`·`entity_class`/`LidarIgnore`는 제어 경로에서 뺀다(PC 점군 표시에만 유지).
- 작업: Python `lidar_ground`가 방위 열별 경사 연속성과 같은 채널의 거리 불연속(가림 경계)으로 지면/장애물/머리 위 구조물을 나눈다. 제동 판단은 분리된 장애물점만 사용하고 protocol 5는 호환용으로 유지한다.
- 작업: 정석학술정보관→60주년 현장 재현에서 찾은 정지를 고친다. 회전 중에는 반경 3.5m 원 대신 현재 회전 호의 남은 차체 궤적만 검사한다. 경로 주행 중 직진 sweep은 반응 거리까지만 쓰고 그 너머는 경로 corridor(차선 오차 반영)로 판단한다. 낮은 구조물(연석) 여유 기준을 0.4m로 올린다.
- 이유: 미세한 언덕·연석을 장애물로 읽어 주행 중 멈칫하거나, U턴/교차로 좌회전에서 움직이지 못하는 현상을 해결하고, 실제 LiDAR가 주지 않는 의미 정보(태그)를 판단에서 제거한다.
- 호환성/마이그레이션: 새 PC 클라이언트는 protocol 6 지원 서버가 필요하므로 서버와 함께 갱신한다. 서버는 protocol 1~5를 계속 받는다. 계약 스키마(contracts/unity_drive_*.schema.json)를 재생성했다. protocol 6 점에는 분류가 없어 RRT 후보는 항상 비실행 대기다. 지도 schema와 Editor 6000.3.21f1은 유지한다.
- 검증: `python -m pytest backend/tests -q -p no:cacheprovider` 432개 통과, 3개 실패(작업 트리의 미커밋 `maps/inha_osm_runtime/policy.json` 소수점 표기 변경으로 인한 지도 재생성 비교, 이번 변경과 무관). Unity 컴파일 오류 없음, PlayMode PcLidarIntegrationTests 2개 통과. PC_Bootstrap 실주행: 수정 후 정석학술정보관→60주년 호출 2건 모두 해당 구간 정지 0회(121초/154초), 출발·하차 후 U턴 정상. 저장한 현장 정지 프레임 80개 재생 시 정지 0회. 현장 사례 회귀 테스트 2개는 수정 전 코드에서 실패한다.
- 미검증/한계: 합성 임계값(경사 변화 8°, 장애물 0.15m, 연석 0.4m)은 실측 노면/연석/지상고가 아니다. 7채널·센서 높이 약 0.92m에서는 낮은 물체를 약 7m 안에서만 보며 18km/h 정지 요구(약 9.2m)보다 짧다. 하강 단차, 군집/다중 스캔 확인, 프레임 처리 시간·전송량 실측, DesktopLiveIntegrationTests, 다른 경로 전반과 모바일/Player 빌드는 검증하지 않았다.

## 0.5.4.4 (algorithms 브랜치) - 2026-11-09 - Prepare local Python environment for PC demo

- Added project .venv setup script and operator disconnect demo instructions; ignore local environment files. No protocol migration.
- Fresh environment passed pip check, server imports, HTTP readiness and 26 physical dispatch tests on the pre-release version. Unity environment selection after restart remains unverified.

## 0.5.4.3 (algorithms 브랜치) - 2026-11-08 - Verify recovery across transport phases

- Added five reconnect scenarios covering pickup, boarding, dropoff travel, alighting and return. Synthetic observations verify unchanged request ownership, initial braking, fresh missions and eventual completion without duplicates.
- Physical dispatch suite: 26 passed. Unity phase-by-phase driving remains unverified. No protocol migration.

## 0.5.4.2 (algorithms 브랜치) - 2026-11-03 - Verify V02 pickup recovery after reconnect

- Regression test checks stale owner rejection, initial braking, and a fresh pickup mission before a new drive command. Physical dispatch suite: 21 passed. No protocol migration.

## 0.5.4.1 (algorithms 브랜치) - 2026-11-03 - Count connected vehicle control sockets

- PC fleet summary and vehicle cards reflect the control connection. No protocol migration. Unity passenger demo verified 3/3, 2/3, 3/3 with the same request assigned to V02.

## 0.5.4.0 (algorithms 브랜치) - 2026-11-03 - PC vehicle disconnect and recovery demo

- Added per-vehicle disconnect, braking status and restore controls. No wire protocol migration.
- Current physical control tests passed 5/5. The legacy client endpoint restart test failed separately. Passenger demo preserved request and vehicle after reconnection; internal mission ID changed.

## 0.5.3.4 (algorithms 브랜치) - 2026-11-01 - V01 stopping distance after disconnect

- Unity PlayMode passed (1/1). In one run, V01 detected disconnect at 2.226 m/s and travelled 0.763 m until a sustained stop was confirmed at 0.620 simulated seconds. Test-only change; no protocol migration.

## 0.5.3.3 (algorithms 브랜치) — 2026-11-01 · CampusTerrain V01 reconnect verification

- Unity PlayMode passed (1/1). All four wheels had brake torque and zero motor torque during disconnect. After a controlled displacement the first reconnect sample reported the updated position.
- Test-only change. No protocol migration. Moving stopping distance remains unmeasured.

## 0.5.3.2 (algorithms 브랜치) — 2026-10-31 · Unity 재연결 시험 실행 및 지도 버전 동기화

- 작업/이유: 시험 프로젝트 Vehicles 모듈, Hub 실행용 Python 경로, PrepareOnly 및 Python 오류 수집을 보완한다. 정지 초기값 대신 실제 명령 호출을 검사한다. 이전 버전 증가에서 누락된 지도 manifest를 정식 builder로 재생성한다.
- 호환성: protocol 5 및 지도 geometry/schema 유지. VERSION·API/package·Unity·지도 빌드 정보를 동기화한다.
- 검증: Unity 6000.3.21f1 PlayMode 1 passed/0 failed (v0.5.3.1 + 본 수정 상태), Python 관련 22 passed, Ruff 통과. 원본 XML은 artifacts/validation/2026-10-31-reconnect에 보존한다.
- 한계: kinematic 시험 객체 1대의 실제 WebSocket 재연결 검증이다. 실제 차량 프리팹 주행/제동 거리 및 3대 운행은 미검증이다.


## 0.5.3.1 (algorithms 브랜치) — 2026-10-30 · 통합본 재연결 위치 보호

- 작업/이유: protocol 5 연결 세대별 관측 버퍼로 재연결 직후 과거 위치 전송을 방지한다. 강제 단절 TCP 시험과 Unity PlayMode 시험을 추가한다.
- 통합: main 88550ec5의 선별 통합 결과를 기준으로 algorithms 78500582 이력을 연결한다. 구형 브랜치의 전체 파일을 다시 덮어쓰지 않는다. 기존 폴더의 미커밋 작업은 보존한다.
- 호환성: protocol 5 및 지도 schema 유지. 프로젝트 버전만 갱신한다.
- 검증: 서버 관련 pytest 22 passed, 독립 C# 버퍼 7 assertions, 관련 C# 컴파일, 일반/강제 단절 실제 TCP 합성 위치 시험 및 Ruff 통과.
- 미검증: Unity PlayMode 실행은 라이선스 초기화 실패로 결과 없음. 실제 차량/3대 복구 검증은 남아 있다. 상세는 Docs/transport_week9_integrated_reconnect.md.

## 미커밋 — 2026-11-02 · 관제 인지 표시·보행자 횡단·날씨 보완

- 작업/이유: 정적 연석·보도 반환만으로 자동 인지 화면이 반복 활성화되는 조건을 수정했다. 추적 차량에서만 보행자 버튼을 표시하고 실행 결과를 화면에 안내한다. 실제 도로 방향·양쪽 경계와 연석 높이를 따라 횡단하며 차량 대기/이동 상태를 속도 패널에 표시한다. 이전 날씨 파티클을 즉시 정리하고 눈 크기를 1.8배로 키웠다.
- 호환성: Simulation 어셈블리의 기존 MapClient 참조를 추가했다. 통신/지도 schema와 Python 제동 로직, 공유 에셋·연석 Collider는 유지한다. 프로젝트 버전/태그는 바꾸지 않았으며 커밋하지 않았다.
- 검증: Unity PlayMode 10개, Python LiDAR/TTC 68개 통과(WebSocket 1개 제외). 실제 V01→5호관 도착과 중간 보행자 관측·정지·재출발을 기록했다. 상세는 Docs/OPERATOR_ENCOUNTER_FIX.md를 따른다.
- 한계: Player/모바일 빌드·성능 측정·전체 경로 검증은 미실행이다.

## 미커밋 — 2026-10-30 · TTC 차체 범위와 재출발 보완

- 작업/이유: 차로를 벗어난 직진 가상 충돌과 보수적 root 길이 혼용을 줄이도록 측정 차체·조향 기반 예측 범위를 적용했다. 별도 1m 재출발 문턱의 교착을 제거하고 5회 연속 동일 안전 검사 및 TTC 속도 제한을 유지한다. 현재 차체/반응 범위/보행자 정지/관측 실패 제동은 보존한다.
- 호환성: protocol 5 선택 차체/조향 필드와 IAutonomousVehicle 조향 변화율을 추가했다. Unity/서버를 함께 갱신해야 한다. 지도/설정 schema와 프로젝트 버전은 바꾸지 않았고 커밋하지 않았다.
- 검증: Python 전체 440통과·기존 지도 재생성 숫자 정밀도 차이 3실패, TTC 선택 68통과, 실제 보행자 정지/재출발 PASS. 차량/목적지 42조합 재시도와 별도 V03 후문 14건의 실제 결과/제약은 Docs/TTC_CORRIDOR_FIX.md 및 artifacts/validation/2026-10-29-ttc-corridor/final-live-report.json에 기록한다.
- 한계: 벽 옆 차체 여유 부족과 경로 생성 거부가 남아 전체 캠퍼스 정상 판정은 불가하다. Player/모바일 빌드·성능 및 실제 다중 차량 경합 검증은 미실행이다. 초기 전역 검은 배경은 별도 후속 요청의 차량 시점별 흑백 표시로 대체했다.

## 0.5.6.0 — 2026-10-29 · COZY 관제 날씨 고정

- 작업: 기존 CampusTerrain COZY Weather 3.6.23을 PC 날씨 토글과 연결하고 프로젝트 전용 clear/rain/snow/fog 프로필을 추가했다. 수동 단일 프로필·가중치 1을 유지해 자동 예보, 무작위 날씨, 남은 블렌드가 선택을 덮어쓰지 못하게 한다.
- 이유: 선택한 실험 날씨의 센서 정책과 화면 연출을 일치시키고 선택 날씨를 유지한다.
- 호환성/마이그레이션: 설치된 DistantLands.Cozy.Runtime 어셈블리를 참조한다. 기존 COZY 객체를 런타임에 바인딩하며 공유 패키지/프리팹/씬/시간/카메라 설정을 교체하지 않는다. 통신·지도 schema는 유지한다.
- 검증: COZY 네 가지 고정 전환·기존 관제/센서 통합 5개 시험과 Python 버전/LiDAR 32개 시험 통과. 추가 실제 씬 재로딩 시험은 COZY 미저장으로 실패해 제거했고, 사용자 객체를 저장한 뒤 YAML 포함 여부로 확인했다. 검증 실행기에 미저장 COZY 보호를 추가했다. 원본 XML과 저장 확인은 artifacts/validation/2026-10-29-cozy-weather에 기록한다.
- 미검증/한계: COZY 연출은 합성 LiDAR/노면 정책과 연결되지만 타이어 마찰·광학 센서 모델·실제 악천후 성능을 재현하지 않는다. 모바일/Player 빌드·FPS/메모리 실측은 미실행이다.

## 0.5.5.0 — 2026-10-29 · PC 주행 환경 토글 그룹

- 작업: PC 관제 사이드바에 주행 환경 탭을 추가하고 날씨·노면을 독립적인 단일 선택 토글 그룹으로 제공한다. 실제 센서 일치 수·관측거리·불일치·운행 보류 상태를 표시한다.
- 이유: 실행 중 관제에서 세 차량의 공통 실험 조건을 선택하고 적용 상태를 확인한다.
- 호환성/마이그레이션: 기존 환경변수는 시작 기본값이며 관제 선택은 현재 실행 세션에 적용된다. 후속 연결 차량도 같은 설정을 사용하고 누락 확률·seed는 보존한다. 통신·지도 schema와 Editor 버전은 유지한다.
- 검증: Unity 6000.3.21f1 Editor PlayMode 센서·관제 토글 통합 4/4 통과. Python 버전·LiDAR 테스트 32/32 통과(기존 Starlette 경고 1개). 3840×2160 독립 UI 캡처에서 토글·상태·지도 상단 배지의 배치와 가독성을 확인했다. 근거는 artifacts/validation/2026-10-29-environment-ui에 보존한다.
- 미검증/한계: 화면의 적용 수는 Unity 센서 설정 기준이며 서버 수신 ACK가 아니다. 실제 악천후 물리 제동, 모바일/Player 빌드 및 성능 수치는 미측정이다.

## 0.5.4.0 — 2026-10-29 · 합성 악천후 LiDAR·노면 안전 정책

- 작업: 비/눈/안개별 관측거리, 재현 가능한 전체 스캔 누락, 노면별 정지거리·속도 상한, 결빙/미확인 노면 보류 및 환경 변경 후 연속 5회 확인을 추가했다.
- 이유: 관측 실패를 빈 도로로 해석하지 않고, 관측 가능 거리와 노면 제동 가정을 함께 주행 판단에 반영한다.
- 호환성/마이그레이션: protocol 5 선택 필드를 추가했다. 새 서버는 과거 관측의 clear/dry 기본값을 지원하지만 Unity/서버는 함께 갱신해야 한다. 지도 schema/Editor 버전은 유지하고 프로젝트 버전과 지도 출처 해시를 동기화했다.
- 검증: `python -m pytest backend/tests -q -p no:cacheprovider --basetemp .utmp/weather-final-tests` — 400/400 통과(기존 Starlette deprecation 경고 1개). Unity 6000.3.21f1 PlayMode `PcLidarIntegrationTests` — 3/3 통과. 필수 오류 Ruff와 git diff --check 통과. 근거는 artifacts/validation/2026-10-29-weather-driving에 보존한다.
- 미검증/한계: 합성 거리 제한·스캔 누락·제동 계획이며 광학 산란/타이어 마찰을 재현하지 않는다. 실측 제동, 실제 악천후 성능, 레이더, 실제 RRT 회피, 모바일/Player 빌드 및 렌더링 성능은 미검증이다. 설정은 Docs/WEATHER_DRIVING.md를 따른다.

## 0.5.3.0 — 2026-10-28 · 8주차 팀 통합 및 PC 연속 LiDAR 시험

- 작업: 최신 물리 운행 기준선에 vehicle-simulation LiDAR를 병합하고 algorithms의 8주차 통신 복구/제동 게이트와 시험 자산을 선별 반영한다. 기존 차량 GUID와 실제 지도/운송 기준선을 보존한다.
- 작업: 실제 PC 차량 3대에 360×7/15m/10Hz 연속 LiDAR를 자동 부착하고 protocol 5로 Python에 관측을 보낸다. `campus_lidar` 운행/배차, TTC/정지거리 제동과 연속 clear scan 재출발, 조우 시 기존 점군 연출 자동 표시를 연결한다. PC 연출은 전체 장면/UI를 보존한다.
- 이유: 세 팀원의 작업을 같은 브랜치에서 시험하고, 향후 보행자/낙하물 트리거가 생성한 물리 Collider를 실제 센서 제어 경로로 처리한다.
- 호환성/마이그레이션: PC 클라이언트는 protocol 5 서버가 필요하므로 서버/클라이언트를 함께 갱신한다. 구형 물리 protocol 1~4와 독립 정지 gateway 계약은 유지한다. 새 시험 프로필은 최대 18km/h이며 지도 schema와 Editor 6000.3.21f1은 유지한다. Simulation 어셈블리를 분리하고 필요한 기존 class identifier를 맞춘다.
- 검증: Python 390개, Unity EditMode 57개 및 PlayMode 10개, 순수 C# 37 assertions 통과. 실제 PC Bootstrap에서 동일 서버의 차량 3대 모두 protocol 5 연속 유효 스캔을 확인했다. 필수 오류 Ruff/JS 구문 검사 통과. 원본 XML/범위는 artifacts/validation/2026-10-28-week8-integration에 보존한다. 이 PC Bootstrap 검사는 운송 임무를 실행하지 않았으며 과거 브랜치 검증을 신규 결과로 세지 않는다.
- 미검증/한계: 정지 우선 시험 통합이다. RRT는 관측 기반 비실행 후보이며 실제 회피 궤적/동적 충돌 검증은 후속이다. 보행자/낙하물 생성 버튼, 차량 간 통행권/교착 해소, 전체 거점 운송, 모바일/Player 빌드와 성능/실측 제동 거리는 검증하지 않았다.

## 0.5.2.0 — 2026-10-27 · 다중 배차 안정화·관제 경로 표시·PC 시연 영상

- 작업: 구버전 로컬 서버의 위치 동기화 차단 안내를 구체화하고 잘못된 JSON identity도 거부한다. 실패한 경로 후보의 반복 재평가가 다른 차량 배차를 막는 결함을 수정하고 차량별 후보 실패/대기 사유를 보존한다.
- 작업: PC 차량 카드에 출발→도착 및 하차 거점→차고를 표시한다. 고정 제목의 배차 방식/경로 탐색 드롭다운과 실제 A*/Dijkstra 차로 탐색을 연결하고 전경에 차량별 남은 계획 경로·방향 화살표를 표시한다. 기본 거점 선택 안내를 제거하고 공간을 조정한다.
- 작업: 합성 충전 출력을 20 kW로 변경하고 웹 표시와 배터리 검증을 맞춘다. 세 차량에 서로 다른 요청을 배차한 실제 Unity PC Game View의 20초·1280×720 MP4 및 실행/화면 검증 자료를 포함한다. FHD 변환/18초 편집은 사용자 취소로 수행하지 않았다.
- 이유: 다중 요청 배차 지연을 해소하고 운행 목적지·경로·탐색 방식을 PC에서 확인하며 현재 구현을 영상으로 재현한다.
- 호환성/마이그레이션: 서버 재시작 후 새 설정/API 필드가 적용된다. 상태 응답에 경로 표시용 Unity 좌표/임무·진행 거리/운송 단계를 추가하며 기존 필드를 유지한다. 탐색 변경은 새 경로부터 적용하고 진행 중 임무는 유지한다. 독립 protocol/map/config schema와 Unity Editor 6000.3.21f1은 유지한다. VERSION·package/API·Unity·문서·지도 빌드 정보는 0.5.2.0으로 동기화한다.
- 검증: `python -m campus_sim.map_builder` 및 Unity 지도 export 재생성 성공. `python -m pytest backend/tests -q -p no:cacheprovider` 전체 328개 통과(56.83초, 기존 Starlette 경고 1개). 편집 지도 188노드/404방향 간선·후문 차고 위치·저속 충전 timeline과 줄바꿈 재생성 입력 fixture를 정정했다. `node --check backend/src/campus_sim/web/app.js`, 변경 Python의 Ruff 필수 오류 검사(`--isolated --select E9,F63,F7,F82`), `git diff --check` 통과. Unity 실제 UI/Dijkstra 선택/세 차량 동시 경로와 20초·720p/400프레임 MP4를 검증했다. 최종 XML/요약은 artifacts/release_validation_0.5.2.0, 개발 실행 증거는 Docs/implementation_status.md 및 artifacts/operator-route-ui, multi_vehicle_dispatch, pc-client-video에 보존한다.
- 미검증/한계: 신규 Windows Player 빌드·모바일 실기기·FPS/프레임 시간·배치 수·메모리·전체 거점 운송/다중 차량 충돌 조정은 재검증하지 않았다. 표시 선은 전역 계획 경로이며 로컬 회차 궤적은 별도다. 영상은 장애물 비활성 개발 프로필의 실제 실행이며 20 fps 인코딩을 성능 측정으로 해석하지 않는다. 20 kW는 온도/후반 감속 없는 합성 순 저장 전력이다.

## 0.5.1.0 — 2026-10-27 · 관측 기반 물리 운송·차고·서비스 포인트 편집

- 작업: protocol 4 전후진 회차와 관측 기반 요청 실행, FIFO/Greedy 물리 배차·배터리 예비량·차고 복귀/충전, 세 차량 및 PC 표시를 연결한다. 배차 후보 형상 비교의 수치 오차로 무한 대기하던 결함을 보완한다.
- 작업: 정류장/허브 위치 편집·서버 지도 동기화와 포인트 자식 모델 보존, 정류소/차고 시각화, 도로 연결·표면·하이테크 간섭 보정 및 진단 도구/기존 검증 기록을 포함한다.
- 이유: 기존 가상 시간 시연과 실제 Unity 관측 기반 운송을 구분하면서 물리 운행과 지도 편집 흐름을 확장한다.
- 호환성/마이그레이션: 기존 protocol 1~3과 가상 시연을 유지한다. 새 Unity 클라이언트는 protocol 4 지원 서버가 필요하며 서버 재시작이 필요하다. 프로젝트 버전을 package/API/Unity/문서/지도 빌드 정보에 동기화하고 기존 빌더로 manifest를 재생성한다. 독립 통신/지도 schema 버전은 프로젝트 버전으로 치환하지 않는다.
- 검증: 커밋 시점 전체 backend 검사 결과는 Docs/implementation_status.md의 체크포인트 기록을 따른다. node --check backend/src/campus_sim/web/app.js 통과. 소스 경로 git diff --cached --check 통과; 전체 검사는 Unity 생성 파일·과거 씬 기록의 후행 공백을 보고한다.
- 미검증/한계: 이번 커밋 작업에서 Unity Editor/Player·모바일·성능·전체 거점 운송을 재검증하지 않았다. 과거 개별 Unity 실행 증거와 실패/제약은 기존 문서와 artifacts에 보존하며 전체 기능 완료로 간주하지 않는다. 합성 배터리·시설/도로 가정과 미완료 다중 차량 충돌 조정은 유지한다.

## 0.5.0.0 — 2026-10-23 · 차로 자동 운행·속도 개선·추적 해제

- 작업: 기존 Unity 도로 에셋의 합성 폭에서 별도 hash 고정 차로 프로필을 생성한다. 400개 방향 edge를 분류하고, 폭 출처 없는 2개는 차로 운행 후보에서 제외한다.
- 작업: 진행 방향 우측 offset, 양방향 차로 분리, 좁은 공유 차로, 차량 회전 반경을 반영한 교차로 곡선과 차체 폭을 고려한 차로 이탈 제동을 추가한다. 불가능한 급코너/유턴은 거부한다.
- 작업: 차로 직선 목표 상한을 18km/h로 높이고 곡률 미리보기/도로 제한/목적지/센서 제약으로 감속한다. 센서 hit의 ego 좌표로 계획 차로 통과 영역을 검사하며 제동 거리 고정 hysteresis로 반복 출발을 막는다.
- 작업: 사용자 지시에 따라 차량별 자동 운행 중지 UI·클라이언트 함수·서버 API를 제거한다. 추적 해제/Esc는 차량 부근의 자유 지도 카메라로 전환하며 운행을 유지한다. 주행 중 새 경로 접수 입력을 막는다.
- 호환성: 이전 차량별 POST /v1/demo/unity/vehicles/{id}/stop은 404이며 이 계약 제거로 B를 증가했다. 정적 지도/원본 에셋과 Additive 씬 유지. 새 물리 protocol 2는 실측 Collider 반폭을 요구하고 protocol 1의 중심선·0.8m/s Baseline도 유지한다. 프로젝트 버전과 지도/차로 계약 버전은 독립적이다.
- 검증: Unity MCP 실제 V01 자동 이동 약 118.97m·약 93도 교차로 방향 전환·목적지 오차 0.59m·장애물 정지/해제 재출발·추적 해제 중 9.08m 추가 운행/재추적 통과. Python 전체 232개 및 마지막 제동 보완 관련 20개·카메라 PlayMode 2개 통과. 실제 속도 최고 18.66km/h로 목표 18km/h 대비 물리 제어 overshoot를 기록한다. artifacts/pc_auto_0.5.0.0 및 artifacts/pc_operator_0.5.0.0 참조.
- 이전 개발 검증: artifacts/lanes_0.4.10.0은 커밋 전 저속 차로 개발 중의 당시 표시 버전이다. 독립 릴리스가 아니며 중지 기능 검증은 이번 제거로 대체됐다. 고속 첫 시도 장애물 검사 실패와 보완 후 통과 결과도 함께 보존한다.
- 한계: 에셋의 도로 폭은 실제 현장 폭/사용 가능 차도/교통 허가를 확정하지 않는 합성 가정이다. 다중 차량 교차로 우선권/예약과 전체 서비스 물리 상태 전이는 별도다.

## 0.4.9.0 — 2026-10-23 · Python–Unity 물리 자동 경로 운행

- 작업: 동일 demo run_id에서 자기 차량 localization·익명 전방 Raycast 관측을 WebSocket으로 보내고 Python A*·Pure Pursuit·정지거리 제동 명령을 기존 SetDriveCommand에 적용한다.
- 작업: PC에서 목적 Stop 후보 선택/자동 운행 시작·중지, Cinemachine 실제 차량 추적과 웹 실제 위치 표시를 연결한다. 수동 운전 입력은 없다.
- 호환성: 정적 지도·기존 서비스 계약을 유지하고 별도 물리 제어 schema_version=1을 추가한다. 물리 소유 차량은 시간 기반 가상 배차에서 제외한다. 물리 연결 시 1배속을 사용한다.
- 검증: Unity MCP 실제 자동 이동 24.78m·본관 앞 후보 도착·장애물 제동/해제 재출발·카메라 추적 통과. 전체 Python 222개/신규 10개 및 JS 문법 통과. Windows 빌드는 후속 차선 통합에서 수행. artifacts/unity_auto_0.4.9.0 참조.
- 한계: 초기 최대 속도 0.8m/s는 시뮬레이션 튜닝값이다. 검증 전 Stop/통행 가정을 사용한 개발 운행이며 실측 안전 인증·전체 승객 상태 전이·RRT 회피 완료가 아니다.

## 0.4.8.0 — 2026-10-23 · PC 차량 추적과 운영지도 카메라

- 작업: 차량 현황의 명시적 ID를 기존 Unity 차량에 연결하고 Cinemachine 3.1.7 추적 카메라를 추가한다. 현재 CampusTerrain의 V01 1대가 대상이며 V02/V03은 Unity 미연결로 표시한다.
- 작업: 운영지도 드래그 이동·우클릭 회전·휠/버튼 확대, 전체 보기와 Esc 복귀, 추적 거리 조절을 추가한다.
- 사용자 지시 반영: 수동 운전 UI/입력을 제공하지 않으며 기존 Editor 방향키 운전도 제거한다. 차량은 명령 없이 제동 상태로 시작한다. SetDriveCommand 계약은 보존한다.
- 호환성: 기존 CampusTerrain Additive 씬과 지도/schema 계약 및 차량 Physics 설정 유지. 런타임 카메라만 추가한다.
- 검증: Unity MCP 실제 마우스 이동/회전/확대 및 V01 추적/복귀 통과. 방향키 입력 시 이동 0m·모터 토크 0, 수동 운전 UI 없음. PlayMode 회귀 2개·Python 검사 6개·PC 빌드 통과. artifacts/pc_operator_0.4.8.0 참조.
- 한계: 웹 경로/운행의 Unity Physics 제어 연결은 미구현이며 V02/V03의 실제 차량 배치와 모바일 실기기/성능 검증은 포함하지 않는다.

## 0.4.7.1 — 2026-10-23 · MCP 직접 실행 기반 가변 화면 카메라 수정

- 수정: 화면 크기·안전 영역 변경 시 카메라 viewport/aspect/지도 맞춤 크기를 다시 계산하고 사용자 확대 비율을 유지한다. 허브 라벨을 실제 Safe Area 크기와 지도 영역에 맞춰 배치한다.
- 수정: 웹의 실제 Freesentation Bold 글꼴을 포함하고 합성 Bold의 겹친 윤곽을 제거한다. 기존 SIL OFL 적용.
- 수정: Editor 모바일 Bootstrap도 MCP 조회 중 백그라운드에서 프레임을 진행한다. 실제 모바일 플랫폼의 백그라운드 정책은 변경하지 않는다.
- 수정: 서버 패키징 stdout/stderr를 동시에 읽어 큰 복사 오류 출력 시 Editor가 멈추는 교착을 방지한다. 256개 잠금/82,418자 오류 출력에서 반환 확인.
- 호환성: 기존 Additive 씬·지도/통신 계약·차량 조작 보류 유지. 카메라 원래 enabled 상태 복원.
- 검증: Unity MCP 실제 PC 1280×720·1024×768, 모바일 390×844·360×640에서 잘림 0건·카메라 비율 일치·노드 187/허브 3/Stop 후보 14개·동일 run_id 확인. Python 대상 검사 6개 및 최종 PC 빌드 통과. artifacts/mcp_ui_review_0.4.7.1 참조.
- 한계: 모바일 실기기·실제 노치/회전·FPS 성능·차량 제어 검증은 포함하지 않는다.

## 0.4.7.0 — 2026-10-23 · 웹 스타일 PC/모바일 화면

- 작업: 기존 Additive CampusTerrain 위에 웹 관제 구성과 모바일 지도/호출 시트 UI 적용. 실제 demo 세션 상태만 표시. 차량 호출·조작은 보류.
- 이유: fixture 전용 화면과 실제 서버 연결 화면을 구분하고 웹과 시각적 일관성을 유지.
- 호환성: map/schema 계약 유지, 모바일 Bootstrap은 읽기 전용 서버 모드. 서버 주소는 CampusServerMap 설정 사용.
- 차량: CampusTerrain 차량 인스턴스에 남은 삭제된 VehicleWebSocketClient 참조를 정리하고 기존 WheelCollider 컨트롤러를 보존. 프리팹 클래스 식별자 정정.
- 검증: Python 212, Unity EditMode 57, 실제 Python 연동 PlayMode 3 통과. Unity MCP 빌드 후 Windows 그래픽 Player/세로 모바일 미리보기에서 UI 잘림 0건과 웹 API/PC/모바일 동일 run_id 확인. 기록은 artifacts/client_ui_0.4.7.0. PC 백그라운드 갱신 유지.
- 한계: 모바일 단말 성능 및 센서/차량 동역학 미검증.

## 0.4.6.0 — 2026-10-23 · PC Additive 진입 시 로컬 서버 자동 실행

- 작업: PC_Bootstrap의 실제 서버 모드에서 로컬 Python 서버를 자동 시작하고, 호환 스키마의 기존 서비스는 재사용한다. PC_Bootstrap → CampusWorld → CampusTerrain 및 PC_Operator의 Additive 구조를 유지한다.
- PC 진입은 fixture 재생을 끄고 기존 CampusTerrain의 읽기 전용 지도 클라이언트를 사용한다. 모바일과 직접 Terrain 디버그 실행은 서버 프로세스를 소유하지 않는다.
- 서버 identity/run ID 조회와 부모 stdin 기반 정상 종료를 추가했다. 소유하지 않은 기존 서버는 종료하지 않는다. 포트에 다른 서비스가 있으면 덮어쓰지 않는다.
- 이유: 서버 수동 실행을 없애고 실제 Python/Unity/웹 세션 일치를 검증한다.
- 호환성/마이그레이션: 신규 씬 없음. 기존 통신·지도 스키마 유지. 프로젝트 버전/지도 묶음/export를 동기화한다. Python과 backend 의존성은 필요하다.
- 검증: 실제 Python/Editor/웹 세션 일치, Windows Player 빌드·동반 서버 실행·부모 종료 후 서버 종료를 확인했다. Python 212개, EditMode 57개/PlayMode 3개 및 Ruff 48파일 통과. 결과·경고·배포 경로는 Docs/PC_SERVER_STARTUP.md에 기록한다.
- 미검증/한계: 차량 조작·센서·WebSocket·모바일 서버 실행·성능 보장은 범위 밖이다.

## 0.4.5.0 — 2026-10-23 · CampusTerrain 웹 지도 노드·허브 및 읽기 전용 서버 연결

- 작업: 기존 CampusTerrain에 웹과 동일한 도로 노드 187개/방향 간선 402개 메타데이터, home hub 3개, Stop 후보 14개를 연결했다. 새 씬을 만들지 않는다.
- 웹 DemoSession의 읽기 전용 Unity 지도 projection API와 오프라인 export, 멱등 Editor importer, 동일 웹 run/time 상태 조회를 추가했다. 차량 조작·스폰·Transform 이동은 보류한다.
- 표시용 마커 204개는 유형별 mesh 3개/전용 재질로 합쳤다. 기존 도로·건물·차량·주차 베이와 공유 원본 재질은 수정하지 않는다.
- 이유: 웹의 지도·허브·노드 ID/좌표를 Unity 캠퍼스 씬에 일치시키고 후속 차량 연결의 기준점을 마련한다.
- 호환성/마이그레이션: HTTP/Unity snapshot schema 3, 지도 manifest schema 2, map_version 유지. 추가 projection은 독립 schema 1이다. 버전 변경에 따라 지도 묶음과 server_map.json을 재생성한다.
- 검증: Python 208개, Unity EditMode 57개/PlayMode 2개, Ruff 44파일 통과. 재가져오기 후 씬 바이트 동일, 기존 씬 객체 보존과 204개 앵커 XZ 일치를 확인했다. 상세는 Docs/CAMPUS_SERVER_MAP.md 및 artifacts/server_map_0.4.5.0에 기록한다.
- 미검증/한계: 지면 높이는 시각 투영이며 접근성/주행 승인 아님. WebSocket·센서·차량 제어·Player/실단말/FPS는 이번 범위에 포함하지 않는다.

## 0.4.4.0 — 2026-10-23 · main/decision 통합 및 지도 해시 재현성 수정

- 작업: main의 WheelCollider 차량 제어·Anti-Roll·프리팹/씬과 decision의 지도·경로·배차·배터리·웹 시연을 이력을 보존해 병합했다. 통합 브랜치는 codex/integrate-decision-main이다.
- 이유: 서로 분리된 차량 물리 기반과 Python 알고리즘을 한 검토 기준선에서 보존하고, 새 checkout의 지도 해시 오류를 해결한다.
- 지도 manifest schema_version=2/hash_format=sha256-utf8-lf-v1을 도입했다. 지도 전용 해시는 UTF-8 개행만 정규화하고 실제 내용 변경은 거부한다. JSON/출처 산출물은 LF로 재생성했다. 기존 원시 digest와 과거 실행 증거는 보존한다.
- 버전: 기존 최고 태그 0.4.3.0 이후의 미사용 마이너 버전 0.4.4.0으로 VERSION·Python package/API·Unity bundleVersion·현재 문서를 맞췄다. 다른 브랜치의 서버/알고리즘 작업을 포함한다는 뜻은 아니다.
- 호환성/마이그레이션: 구형 지도 manifest는 재생성이 필요하다. map_version=inha-osm-unity-v2, 운행 설정 schema_version=3, HTTP/Unity schema_version=3 및 Editor 6000.3.21f1은 유지한다. 메모리 상태의 마이그레이션은 없다.
- 검증: Python 205개, Unity EditMode 54개/PlayMode 1개 통과. Ruff src/tests 42파일 및 JS 3파일 구문 검사 통과. Git index 지도 해시 23개와 main 5파일 보존 확인. LF/CRLF checkout·내용 변조·재생성·버전 일치 회귀를 추가했으며 상세는 Docs/INTEGRATION_MAIN_DECISION.md에 기록한다.
- 미검증/한계: Python 가상 시간 완료와 Unity 물리 완료는 미연결이다. WebSocket·SensorRig·실제 차량 경합/접근성·성능 보장은 포함하지 않는다. Unity/플랫폼별 실행 범위는 통합 보고서를 따른다.

## 0.2.4.0 — 2026-10-19 · 분산 운용·배차 비교·A* 및 관제 UI

- 관제·RRT/TTC의 공통 헤더, 활성 탭, 입력/버튼, 카드, 상태 배지와 여백을 정리했다. Freesentation을 유지하고 한 줄 운행 컨트롤 및 상세 펼쳐보기를 보존했다. 브라우저에서 1600×900·1280×720 한 화면 배치, 390px 가로 넘침 없음, 차량 상세/노드 토글/TTC 모드 전환을 확인했다.

- 충전 중 차량을 완충까지 배차에서 제외하던 문제를 수정했다. FIFO/Greedy/Hungarian 공통으로 왕복+15% 예비량 충족 시 후보에 포함하고 선택된 차량만 충전을 중단한다. 필요 잔량 도달 이벤트, 중단 이력과 안내 문구를 추가했다. 전체 backend 196개 통과. 기존 완료 요청 8건·차량 잔량·충전/운송 이벤트를 보존해 실행 서버에 반영했다. 충전 중단은 합성 시간 모델이며 Unity 충전기는 미연결이다.

- 관제 상단 메뉴를 두 개로 정리하고 16:9 한 화면 요약/상세 대화상자·펼쳐보기로 재배치했다. RRT/TTC의 한 시점 그림을 독립 20Hz 운동 실험 및 재생/일시정지/배속/시간 이동으로 개선했다. 정적 RRT 추종, 횡단 TTC 제동/대기/재출발, 센서 만료 및 실패를 기록한다. 전체 backend 191개 통과. 기존 정적 preview API와 관제 상태를 유지하며 Unity/실차·다중 차량 경합 구현은 아니다.
- FIFO 기준선 외 자체 Greedy/Hungarian 배차를 공통 가능성/우선순위/J 비용 및 장기 대기 보호와 연결했다. 동시 요청 batch 접수와 웹 정책 선택, 동일 조건 독립 비교/반복·지표·JSON 저장을 추가했다. 사용자 제공 아이콘을 헤더/파비콘에 포함했다. 전체 backend 187개, Ruff/format check, JS 3개 구문 및 브라우저 확인. demo control dispatch 필드와 비교 endpoint만 확장하며 기존 통신 schema는 유지한다. 실제 차량/통행/Unity 검증은 아니다.
- 웹 FIFO 운행에 자체 A* 왕복 계산/선택을 연결하고 187개 실제 노드 토글·같은 snapshot의 Dijkstra 탐색 비교를 추가했다. 서비스 기본 Dijkstra와 기존 활성 임무는 유지한다. 별도 RRT/TTC 합성 시각화/API는 배차와 격리했다. 통신 기존 경로/버전은 유지하고 demo API 필드/경로만 추가했다. 검증: 전체 backend 147개, Ruff/format check, JS 2개 구문 검사와 데스크톱/390px 브라우저 확인. Unity 센서/제어는 미연결이다.
- 프로젝트 표시명을 Inha Mobil로 정정했다. 웹/Unity UI, Unity productName, README와 API 제목을 맞추며 기존 namespace/package/API 경로는 유지한다. Unity productName 변경에 따른 앱 저장 경로 영향 및 Unity 빌드는 미검증이다.
- Python 센서 관측 검증, 독립 TTC/정지거리 판단과 정적 RRT 기하 후보를 추가했다. 신규 24개/전체 backend 133개 테스트, Ruff/format check 통과. 합성 JSON/SVG와 연결 계획은 `Docs/LOCAL_AVOIDANCE.md`에 기록한다. Unity 센서/통신/제어 및 웹 운행과 미연결이며 동적 회피 완료가 아니다.
- UI에 로컬 Freesentation 400/500/600/700 웹폰트와 SIL OFL 1.1 라이선스를 포함하고 설명 문구 및 중간점 표시를 정리했다. API/운행 계산은 유지한다.
- V01 정문·V02 후문·V03 운동장 옆 비룡주차장을 기본 출발/복귀/가상 충전 거점으로 연결했다. 기존 OSM/Unity 대응 도로 노드만 사용하고 새 직선 연결을 만들지 않는다. 차량 FIFO는 유지한다.
- 설정 schema_version=3의 hubs/home_hub_id, 주차장 polygon·Unity 허브 출처·노드·거점별 14개 Stop 왕복 검사와 해시 검증을 추가했다. 도로 graph/map_version은 유지한다.
- 차량별 픽업/복귀 ETA·배터리와 충전 위치를 계산하고 웹 지도/카드/로그/초기화도 세 거점으로 표시한다. 각 거점의 1,000W 충전 1포트는 합성 가정이다.
- 검증: 전체 pytest 109개, Ruff/format check와 JS 구문 검사, 세 거점 초기 배치·왕복·충전·FIFO 및 잘못된 출처/바인딩 실패를 확인했다. 기존 단일 정문 기준 시각/횟수 기록은 보존한다.
- 호환성/마이그레이션: 구형 설정/지도 묶음을 재생성한다. HTTP/Unity schema_version=3, map_version=inha-osm-unity-v2는 유지하며 메모리 데이터 마이그레이션은 없다.
- 미검증/한계: 실제 주차 베이/진입/통행/충전소·Physics·센서·충돌 회피·수요 재배치는 미구현 또는 미검증이다.

### 함께 포함한 개발 중 충전 수정 (별도 0.2.3.1 릴리스 없음)

- 원인: 기존 정책은 다음 요청 에너지 부족 또는 미배정 SOC 30% 미만에서만 충전하여, 복귀한 차량이 30% 이상이면 충전되지 않았다.
- `charge_when_idle=true`를 기본 운행 설정에 명시해 즉시 배정되지 않은 거점 차량이 잔량 100% 미만이면 충전하도록 수정했다. 대기 요청 즉시 배차를 우선하고, 충전 중에는 배차하지 않으며 완충 후 FIFO 뒤에 넣는다.
- 호환성/마이그레이션: 선택적 battery 설정이며 생략/false이면 기존 정책을 유지한다. 통신/지도/설정 schema_version은 유지하고 설정/버전 변경으로 지도 묶음을 재생성한다. 데이터 마이그레이션은 없다.
- 검증: 복귀 시 SOC 30% 이상인 차량의 충전 시작·잔량 증가·완충·FIFO 재진입과 기존 정책 선택 회귀를 추가했다. 전체 pytest 101개, Ruff 검사/format check 및 웹 충전 상태를 확인한다.
- 한계: 기존의 합성 배터리·정문 독립 충전 3포트/1,000W 가정을 유지한다. 가상 시각이 정지되면 충전도 정지하며 물리 배터리/충전 제어는 아니다.

## 0.2.3.0 — 2026-10-18 · OSM 웹 2D 관제와 배속 시연

- 실제 캐시 OSM 건물/주변 도로와 v2 운행 그래프·14개 거점 후보를 로컬 SVG 지도로 표시한다. 차량 3대는 기존 Dijkstra 간선별 시간에 따라 이동하며 FIFO·왕복·배터리·충전 상태와 운행 기록을 제공한다.
- 독립 메모리 시연 세션과 1~300배속·정지·초기화, 승객/화물 요청·대기 취소, 5개 목적지/18건 충전 시나리오를 추가했다. 기존 HTTP 서비스의 상태와 Unity schema_version=3은 유지한다.
- 사용자 요청에 따라 공통 UI/PC 디자인 문서의 Primary #1677FF·네이비·흰 카드·읽기 쉬운 글자와 자체 SVG 아이콘을 적용했다. 구현하지 않은 관제 수치는 추가하지 않는다.
- 이유: 2026-10-19 팀 시연에서 기존 Python 알고리즘의 흐름을 외부 지도 키/타일/CDN 없이 보여준다. 시작 스크립트·시연 순서·한계를 문서화했다.
- 호환성/마이그레이션: `/demo/`와 `/v1/demo/*`가 추가된다. 기존 요청 API·설정 schema_version=2·map_version=inha-osm-unity-v2는 유지한다. VERSION 변경에 따라 지도 출처 manifest를 재생성했다. 데이터는 메모리이므로 마이그레이션은 없다.
- 검증: Python pytest 99개, Ruff 검사/format check, `node --check` 통과. 브라우저에서 요청→3대 배차→FIFO 대기, 경로 표시, 일시정지·배속, 18건 충전, 데스크톱/390px 화면을 확인했다. Starlette TestClient deprecation 경고 1개.
- 미검증/한계: 타이머·경로 재생이며 Unity Physics/센서/실제 도착 판정은 아니다. 실제 통행·폭·Stop·배터리·충전 시설, 다중 차량 충돌/경합, Python 3.11/다른 OS/실단말/성능은 미검증이다. OSM building relation은 표시하지 않으며 기본 타일/실시간 교통은 사용하지 않는다. 인증/탭별 격리 없이 로컬 시연 세션을 공유한다.

## 0.2.2.0 — 2026-10-16 · OSM/Unity 지도·FIFO·Dijkstra 및 차량 3대·배터리 가상 왕복

- 기본 V01~V03 세 대를 가용 대기열 FIFO로 배차하고 요청도 접수 순서를 따른다. 기존 campus.osm/campus.json과 Unity 출입구 인벤토리에서 OSM way 59개/노드 187개/방향 간선 402개를 구성했다. 14개 Landmark 모두 도로 Stop 후보와 정문 왕복 경로를 제공한다. 왕복 에너지와 15% 예비량을 검사하고 합성 배터리 소모·정문 가상 충전 후 재배차를 제공한다.
- OSM 공유 노드·일방통행·원본 geometry를 보존하고 보행로와 명시적 제한을 제외한다. 좌표는 WGS84→AEQD와 기존 Unity 로컬 그리드 간 명시적 변환을 사용한다. manifest가 원본/생성 코드/설정/산출물 해시와 미검증 가정을 기록하며 잘못된 원본·묶음은 실패시킨다.
- 사용자 요청으로 기준 가상 주행속도를 30km/h로 변경하고 낮은 원본 제한 우선 적용을 검사했다. 비용 snapshot ID에 설정 hash를 포함한다. 사용자 요청으로 확장 OSM에서 고정한 93개 선분 구간을 v2 기본 지도에 병합했다. 하이테크/생활관 1·2·3/역을 연결하고 역은 Unity 중심선 자료의 우회 복귀를 사용한다. 외곽 전체 네트워크는 개방하지 않는다.
- heap/g-score/부모 간선/stale entry 제거를 사용하는 자체 Dijkstra와 방향 멀티그래프, 전체 polyline 복원, 비용 snapshot 및 통행·계단·폐쇄·폭 제약을 구현했다.
- 픽업/운송/복귀 경로의 시간으로 가상 운행을 진행한다. 요청 목적지 도착과 차량 복귀를 분리하고 복귀 시 FIFO 대기열을 재평가한다. 백그라운드 tick, debug 상태 API와 무대기 데모를 추가했다.
- 이유: 실제 도로 형상에서 요청→배차→왕복→재배차를 독립 검증한다. 시간상 완료는 물리 운송 완료가 아니다. 미검증 통행 정보는 별도 `osm_geometry_simulation` 모드의 합성 정책으로만 사용한다.
- 호환성/마이그레이션: 기존 HTTP 입력과 Unity schema_version=3 유지. 기본 차량 수는 3대, 정책 설정 schema_version=2의 vehicles/battery로 단일 vehicle 필드를 대체한다. 기본 지도는 원본 OSM/Unity 기반으로 변경하고 고정 ETA 180초는 실제 형상 길이/가정 속도 기반 ETA로 교체한다. 기존 가상 6거점은 `--synthetic`으로 명시한다. 배정 후 픽업 전 취소는 차량을 즉시 해제하지 않고 원래 복귀 시각까지 점유한다. 지도 원본·설정·생성 코드 변경 시 재생성하며 메모리 상태의 데이터 마이그레이션은 없다.
- 검증: Python 3.14.4에서 pytest 91개 통과(100 합성 OD 독립 참조 비교, 원본/해시·좌표·접근성·미연결·왕복·HTTP 검사 포함), Ruff/format check 통과, 실제 형상 기본/확장 목적지 3대 데모 및 18건 배터리/충전 데모 실행. 검증 의존성을 `backend/requirements-dev.lock`에 기록한다. Starlette TestClient deprecation 경고 1개.
- 미검증/한계: Python 3.11/다른 OS, Unity/Player 주행, 차량 통행/폭/Stop/보행 접근성 승인·Physics·센서·안전·승하차 시간·성능·인증·명령 충돌 방어·영속 저장은 미검증 또는 미구현이다. 새 5곳은 가상 시간 운행에 연결했으나 실제 통행·Stop·보행 접근은 미검증이다. 배터리/충전은 합성 제원·독립 3포트·대기 전원 OFF 가정이다. A*·Greedy/Hungarian·실제 3대 Physics/센서/경합 통합은 포함하지 않는다.

## 0.2.1.1 — 2026-09-24 · 지도·구현 현황 및 UI 디자인 기준 정리

- 지도 데이터 출처, 재현 정보, 검사 범위, 한계와 운송 서비스 사용 가능 여부를 `Docs/MapResearch/PLAN.md` 및 `Docs/implementation_status.md`에 구분해 기록했다. OSM/DSM 후보·시각 Terrain을 검증된 차량/보행 그래프나 접근 가능한 Stop으로 간주하지 않는다.
- 현재 M0 클라이언트와 Python 합성 fixture 서비스, M1~M6 미완료 단계를 구분하고 과거 검증 결과가 재실행된 것으로 오해되지 않게 현황을 갱신했다.
- `f97fa11`에서 추가된 세 차량 프리팹을 M1 주행 구현의 시각 에셋 준비물로 기록했다. 프리팹과 차량 동역학·제원·Collider 검증을 구분했다.
- 공통/PC/모바일 UI 디자인 문서를 구현 명세와 연결하고, 서버 명령이 필요한 population 조절 및 현재 요청 상태 계약에 없는 모바일 하차 요청은 확정 기능으로 간주하지 않도록 검토 결과를 기록했다.
- `UI_DESIGN_SYSTEM.md`, `PC_CLIENT_DESIGN.md`, `MOBILE_CLIENT_DESIGN.md`를 확인하고 구현 명세에서 시각 설계 참조로 연결했다. 서버 명령이 필요한 population 조절과 현재 계약에 없는 모바일 하차 요청은 확정 기능으로 간주하지 않는다.
- `AGENTS.md`에 모든 커밋의 버전 증가, 커밋 본문(description) 요건 및 주석 태그 규칙을 명시했다.
- 버전 정합성: VERSION, Unity bundleVersion, Python package/API, README 및 현황 문서를 0.2.1.1로 맞췄다. schema_version, map_version, 과거 문서/fixture 이력은 별도 버전으로 유지했다.
- 호환성/마이그레이션: 통신 schema_version과 DTO 계약 변경 없음. 런타임 동작 변경 없음.
- 검증: 문서 링크·버전 문자열 및 `git diff --check`를 확인했다. Python/Unity 테스트는 실행하지 않았다.

## 0.1.6.0 — 2026-09-23 · Python 서버 M0 기반

- FastAPI/Pydantic 기반 `backend/`를 추가했다. 합성 Landmark·Stop·차량 fixture를 바탕으로 요청 검증, 이동지원 Stop 선택, 차량 능력 조건의 단순 배차, 요청 취소와 command_id 멱등 처리를 제공한다.
- 서버는 기본적으로 `127.0.0.1:8765`에서만 수신한다. Unity WebSocket transport, 실제 지도/Stop 검증, A*·RRT·배터리·혼잡·센서·Physics 연동은 포함하지 않는다.
- 호환성: Unity 클라이언트의 schema_version=3은 변경하지 않았다. VERSION·Unity bundleVersion·README·구현 현황을 0.1.6.0으로 동기화했다.
- 검증: Python `pytest backend/tests` 4/4 통과, Ruff 검사 통과. Unity 재컴파일, Player/실기기, 성능 측정은 이번 변경 범위에서 수행하지 않았다.

## 0.1.5.0 — 2026-09-22 · Fixture PC·모바일 uGUI 화면

- 기존 IMGUI 개발 HUD를 Input System EventSystem 기반 uGUI로 교체했다. 화면은 런타임에 역할 Scene의 Presenter가 만들며 authoritative 상태는 기존 WorldStateStore가 계속 소유한다.
- PC에는 상단 버전/연결 상태, 차량·요청 집계와 목록, Campus 3D 영역, 선택 차량·Zone inspector, 타임라인과 fixture 제어를 배치했다.
- 모바일에는 Safe Area 대응 헤더, Campus 뷰, 요청 상태·출발/목적·Stop·합성 ETA·배정 차량·진행 단계·상태/사유 안내를 포함한 하단 시트를 배치했다. 다른 요청과 Zone 데이터는 계속 projection에서 제외된다.
- PC·모바일의 사용자 안내, 상태, 버튼 문구를 한국어로 제공한다. Fixture·Zone·Stop·ETA·ID처럼 프로젝트에서 기술 용어로 쓰는 표현은 의미가 어색해지지 않도록 영어를 유지했다.
- 지연 로드되는 Campus 카메라를 감지해 Canvas를 Screen Space Camera로 연결하고, 화면당 Canvas/EventSystem을 하나만 생성한다. snapshot 변경 때만 역할 본문을 갱신하고 연결/stale 표시는 10Hz로 제한한다.
- 검증: Unity 6000.3.21f1 컴파일, PC 1440×900 및 모바일 역할 720×1280 시각 확인. 실제 uGUI 버튼으로 pause/restart/disconnect/reconnect 동작을 확인했다. 최종 자동 테스트 결과와 Player/실단말 제한은 구현 현황에 기록한다.
- 호환성: schema_version=3과 map_version=synthetic-ui-v1 유지. 실제 호출 입력·WebSocket·차량/경로 3D overlay·Player 빌드·실단말 성능은 포함하지 않는다.

## 0.1.4.0 — 2026-09-22 · 합성 클라이언트 재생과 개발 HUD

- IClientDataSource 경계와 45초 합성 FixtureClientDataSource를 추가했다. 0.05초 기록 tick/최대 10Hz snapshot, 일시정지 heartbeat, 수신 중단·복구, 새 run 재시작을 제공한다. 실제 배차·주행·네트워크 알고리즘이 아니다.
- Bootstrap의 단일 runtime host를 역할별 PC/모바일 Presenter에 연결했다. 영어 IMGUI 개발 HUD는 fixture/버전/연결·stale/요청·차량 상태를 표시한다. 개발용 로컬 재생 버튼은 Editor/Development Build에만 표시한다.
- 모바일 snapshot 생성 단계부터 다른 요청·차량·무관 Stop/route·Zone을 제외한다. PC의 관측·EMA unknown과 합성 prior를 구분한다.
- 기존 4개 Bootstrap/역할 씬을 Editor API로 연결하고 재실행 가능한 Configure Fixture HUD 메뉴를 추가했다. CampusTerrain·공유 지도/에셋·빌드 프로필은 변경하지 않았다.
- 검증: Unity 6000.3.21f1 컴파일 성공, EditMode 54/54 및 PlayMode 1/1 통과. PC·모바일 역할 Play smoke에서 표시/소유권·stale/복구·재시작과 구독 해제를 확인했다. Android/Windows Player 빌드·실단말·서버 통합·성능 목표는 미검증이다.
- 호환성: schema_version=3 유지, 독립 합성 map_version=synthetic-ui-v1. JSON/WebSocket·사용자 호출 화면·지도 차량 렌더링은 아직 없다. 독립 fixture 앱 간 실시간 동기화를 제공하지 않는다. VERSION·bundleVersion·현재 문서를 동기화했다.

## 0.1.3.1 — 2026-09-22 · Visual Studio 환경 파일 제외

- 로컬에서 자동 생성되는 루트 `.vsconfig`을 Git 추적 대상에서 제외했다.
- VERSION·Unity bundleVersion·현재 문서 머리말을 0.1.3.1로 동기화했다. 코드·통신 schema_version·map_version은 변경하지 않았다.
- 검증: `git check-ignore -v .vsconfig`으로 ignore 규칙 적용을 확인했다.

## 0.1.3.0 — 2026-09-22 · 클라이언트 데이터 모델과 상태 저장소

- 차량·요청·이동지원·랜드마크·Stop·경로·Zone·snapshot·이벤트/명령 응답의 불변 C# 읽기 모델 및 enum을 추가했다. Domain 어셈블리의 UnityEngine 의존을 제거했다.
- WorldStateStore에 완전한 snapshot 교체, ID 조회, 중복/과거 sequence 무시, run 변경/이전 run 패킷 거부, 참조 검증, 모바일 구독 범위 검사, 실시간 1초 stale 판정을 추가했다.
- Python local metric 좌표↔Unity 축 변환과 heading 변환을 추가했다. 음수 좌표와 미확인 측정값을 보존하며 NaN/Infinity를 거부한다.
- 호환성: 기존 통신 schema_version=3 유지. JSON 직렬화·서버 계약 fixture·delta 이벤트·WebSocket 연결은 미구현이며 모델을 직접 JsonUtility에 전달하지 않는다. 사용법/제약은 Docs/ClientUI/DATA_CONTRACT.md에 기록했다.
- 검증: Unity 6000.3.21f1 컴파일 성공, InhaExpress.Client.Tests.EditMode 34/34 통과(0 실패, 0 생략). 실제 Player 빌드·실기기·서버 통합은 미수행. 기존 외부 Vegetation 셰이더 오류 이력은 해결 범위 밖이다.
- VERSION·Unity bundleVersion·README·클라이언트 문서를 0.1.3.0으로 동기화했다.

## 0.1.2.0 — 2026-09-22 · PC·모바일 클라이언트 실행 골격 추가

- 공통 `CampusWorld`와 역할별 `PC_Operator`, `Mobile_Passenger` 씬을 추가하고 PC·모바일 Bootstrap에서 Additive로 조합하도록 구성했다.
- 기존 `CampusTerrain`을 복제하지 않고 공통 월드에서 Additive로 불러오며, Domain·Networking·Presentation·PC·Mobile 어셈블리 경계를 추가했다.
- Windows와 Android Build Profile을 분리해 각 플랫폼이 올바른 Bootstrap과 역할 씬으로 시작하도록 구성했다.
- VERSION·Unity bundleVersion·README·클라이언트 구현 문서를 0.1.2.0으로 동기화했다. 통신 schema_version과 Unity Editor 6000.3.21f1은 변경하지 않는다.
- 검증: Unity Editor C# 컴파일 성공, 신규 씬 참조와 `.meta` 확인, Windows/Android 프로필별 씬 순서 확인. 실제 Player 빌드·Play Mode UI·서버 통합은 미수행이며 기존 외부 Vegetation Shader 오류는 남아 있다.

## 0.1.1.1 — 2026-09-18 · 씬 보행 연결 현황과 생활관 제한사항 기록

- 제3생활관·정석학술정보관·본관·학생회관의 일반/이동지원 출입구와 보행 연결 authoring 결과를 지도 계획에 반영했다.
- 제1·2·3생활관의 실제 외곽, 출입문, 도로·횡단 연결이 아직 확정되지 않았음을 명시했다. 현재 연결은 시각화 초안이며 차량 Stop·이동지원 경로 승인이 아니다.
- 대표 시설 커버리지, 인하대역 이동지원 출입구, 학생회관 경사, 전체 도로·보행 graph, PC/모바일 UI와 Python 서버가 남은 작업임을 정리했다.
- VERSION·Unity bundleVersion·문서 머리말을 0.1.1.1로 동기화했다. Unity Editor 6000.3.21f1과 통신 schema_version은 변경하지 않는다.
- 검증: 최신 walkway-surface-gradients.csv, 생활관/시설 inventory, 씬 캡처와 계획 문서 대조. 실제 접근성 인증·성능 측정·서버 통합은 미수행이다.

## 0.1.1.0 — 2026-09-17 · PC·모바일 UI 상세 설계 통합

- 사용자 제공 34절 UI 명세를 보존하고 모바일 M01~M13, PC P01~P08의 화면별 적용·검증 계획을 추가했다.
- 최신 제작 순서를 씬 검증 → UI 목업·일부 기능 → Python 서버 연결로 정리했다. 목업과 실제 서버 상태를 구분하고 서버 권위·접근성·요청 소유권 제약은 유지한다.
- 유의미한 설계 보완으로 마이너 버전을 증가시켰다. VERSION·문서 머리말·Unity 앱 버전을 0.1.1.0으로 동기화한다. Unity Editor 6000.3.21f1과 통신 schema_version은 변경하지 않는다.
- 검증: 첨부 원문 보존, 13개 모바일 화면/8개 PC 패널 매핑, 문서 링크·버전 동기화 검사. UI 구현·실기기 실행·서버 통합 검사는 아직 미수행이다.
- 이번 커밋은 명세·계획·버전 관리 범위다. 진행 중인 씬·에셋 변경 전체의 완료 릴리스가 아니다.

## 0.1.0.0 — 2026-09-17 · 맵 수정 전 체크포인트

- 지도 개선 계획과 공개 고도/확장 OSM 자료 확보, 재현 가능한 높이 데이터 가공 추가.
- 사용자 확인에 따라 기숙사를 제1~3생활관으로 정정하고 역을 인하대역으로 확정.
- 사용자 요청으로 기존 설계/작업 기준선 0.2.0.0/0.2.1.0을 이번 체크포인트에서 0.1.0.0으로 재설정했다. 일반 증가 규칙의 일회성 예외다.
- VERSION·문서·가공 manifest·Unity 앱 bundleVersion을 0.1.0.0으로 일치시켰다. Unity Editor는 6000.3.21f1 유지. 과거 빌드 변경이나 새 앱 빌드는 수행하지 않았다.
- 새 지도는 기존 근사 좌표 대신 원점을 공유하는 AEQD를 사용한다. 기존 씬과 혼용 전 재투영/정렬 검증 필요. 통신 schema 변경 없음.
- 검증: 공개 원본 다운로드 hash, GeoTIFF 읽기/재투영, 결측 검사, 3점 좌표 왕복, RAW 양자화 왕복, 비교 이미지 확인. Unity 씬 적용/실행 테스트는 미수행.

## 0.2.0.0 — 설계 기준선

- 네 자리 버전 규칙을 도입한 기존 AGENTS 설계 기준선. 구현 완료 버전이 아님.
