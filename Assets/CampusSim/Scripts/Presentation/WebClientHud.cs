using System;
using System.Collections;
using System.Collections.Generic;
using InhaExpress.Client.MapClient;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using System.Text;

namespace InhaExpress.Client.Presentation
{
    /// <summary>Shared web visual language; PC transport requests, automatic missions, and mobile map.</summary>
    public sealed class WebClientHud : MonoBehaviour
    {
        private CampusServerMap map;
        private Text connection, session, metrics;
        // Mobile: orthographic half-height (m) of the map while it follows the passenger's dispatched vehicle.
        // Mobile: the bottom sheet covers the screen below this fraction; the map fills the rest.
        private const float MobileSheetTop = .56f;
        private const float MobileMapReturnSeconds = 5f;
        private static string MobileFooter => $"v{Application.version}    © OpenStreetMap contributors";
        private const float PassengerFocusViewMeters = 20f;   // following the car: the street around it reads
        private const float PassengerServiceViewMeters = 8f;  // boarding / alighting: close on the car and the stop
        private string passengerTripStatus;
        // Close view while the car is stopped by its own LiDAR (e.g. someone steps out in front);
        // kept briefly after it drives on so short stops do not make the map pump in and out.
        private float mobileSafetyZoomUntil = -1f;
        private const float SafetyZoomLingerSeconds = 2f;
        private float PassengerViewMeters =>
            passengerTripStatus == "PICKUP_SERVICE" || passengerTripStatus == "DROPOFF_SERVICE" ||
            Time.unscaledTime < mobileSafetyZoomUntil
                ? PassengerServiceViewMeters : PassengerFocusViewMeters;
        private string focusAssignment;
        private string passengerId;
        private string passengerRun;
        private readonly List<Renderer> mobileHiddenRenderers = new List<Renderer>();
        private readonly Dictionary<Rigidbody, bool> mobileBodies = new Dictionary<Rigidbody, bool>();
        [Serializable] private sealed class PendingPassengerRequest { public string server, run, json; }
        private RectTransform desktopMap;
        private readonly Vector3[] mapCorners = new Vector3[4];
        private Text operationLog;
        private readonly List<string> logLines = new List<string>();
        private readonly Dictionary<string, string> observedStates = new Dictionary<string, string>();
        private string logRun;
        private Slider[] batteryIndicators;
        private Text[] batteryLabels;
        private MapPin selectedHub;
        private Image[] fleetSurfaces;
        private Text[] fleetIdLabels;
        private Image[] fleetBatteryTracks;
        private Text[] fleetDetails;
        private Text[] fleetRoutes;
        private CampusRouteOverlay[] routeOverlays;
        private CampusCrowdOverlay crowdOverlay;
        private Text clockLabel;
        private Toggle[] speedToggles;
        private static readonly float[] SpeedChoices = { 1f, 20f, 60f };
        private static readonly string[] SpeedLabels = { "1x", "20x", "60x" };
        private RectTransform logViewport;
        // PC sidebar: request/log card height, and the map's bottom edge above the fleet title.
        private const float SidebarCardHeight = 296, MapBottom = 188;
        // Short-lived alert cards for operator feedback and connection changes.
        private OperatorAlertStack alerts;
        private bool? wasOnline;
        private readonly List<Dropdown> stopDropdowns = new List<Dropdown>();
        private ServerMapAnchor[] dropdownStops;
        private Camera worldCamera;
        private Camera previousCamera;
        private bool previousCameraEnabled, wasActive, wasOrthographic, wasEnabled;
        private Vector3 cameraPosition;
        private Quaternion cameraRotation;
        private float cameraSize, cameraAspect;
        private Rect previousViewport;
        private GameObject canvasRoot;
        private ClientSettingsPanel settingsPanel;
        [SerializeField] private bool showWorldMarkers = false;
        private bool mobile;
        private Button disconnectButton;
        private Text disconnectLabel, disconnectStatus;
        private float nextRefresh;
        private float fittedSize;
        private readonly List<Camera> suspendedCameras = new List<Camera>();
        private sealed class MapPin
        {
            public RectTransform root, label, leader, dot;
            public Transform target;
            public Text caption;
            public string vehicleId;
            public bool hovered;
        }
        private readonly List<MapPin> mapPins = new List<MapPin>();
        private readonly List<Rect> placedLabels = new List<Rect>();
        private static readonly Color BatteryTrackColor = new Color(.87f, .90f, .94f);
        private static readonly Color[] VehicleColors ={ new Color(.086f, .467f, 1), new Color(.486f, .361f, .906f), new Color(.063f, .659f, .584f) };
        private ServerMapMarker[] hubs;
        private RectTransform safeRoot;
        private RectTransform mobileTopSafeFill, mobileBottomSafeFill;
        public PcOperatorControls OperatorControls { get; private set; }
        private Toggle[] vehicleButtons;
        private readonly Dictionary<string, UnityAutonomousClient> automaticClients = new Dictionary<string, UnityAutonomousClient>();
        private Button requestSubmit;
        private Text requestStatus, requestLoad, requestService;
        private Dropdown dispatchDropdown;
        private Dropdown plannerDropdown;
        private bool changingPlanner;
        private Text selectedSpeed, queueDetails;
        private RectTransform queueContent, queueViewport;
        private Toggle[] weatherToggles;
        // Map view mode: 기본 = single map/follow view, 전체 = campus overview plus one chase view per vehicle.
        private Image[] viewModeSurfaces;
        private ViewModeIcon[] viewModeIcons;
        private static readonly Vector2 ViewModeSwitchSize = new Vector2(72, 38);
        private RectTransform fleetLayer;
        private RectTransform[] fleetBadges, fleetDividers;
        private Text[] fleetBadgeLabels, fleetSpeeds;
        private RectTransform[] fleetSpeedPanels;
        private Button pedestrianSpawnButton;
        private Text pedestrianHint, policyHint, crowdToggleLabel;
        private Button crowdToggle;

        private void ToggleCrowd()
        {
            if (crowdOverlay == null) return;
            crowdOverlay.Visible = !crowdOverlay.Visible;
            RefreshCrowdToggle();
            ShowControlFeedback(crowdOverlay.Visible ? "혼잡도 표시를 켰습니다" : "혼잡도 표시를 껐습니다", OperatorAlertLevel.Info);
        }

        private void RefreshCrowdToggle()
        {
            if (crowdToggle == null) return;
            bool on = crowdOverlay == null || crowdOverlay.Visible;
            crowdToggleLabel.text = on ? "● 표시 중" : "○ 숨김";
            crowdToggle.GetComponent<Image>().color = on ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
            crowdToggleLabel.color = on ? Color.white : FixtureUiPalette.Ink;
        }
        private static readonly string[] WeatherKeys = { "clear", "fog", "rain", "snow" };
        private static readonly string[] WeatherLabels = { "맑음", "안개", "비", "눈" };
        private static readonly string[] WeatherRoads = { "dry", "dry", "wet", "snow" };
        private bool changingDispatch;
        [Serializable] private sealed class DispatchControl { public string dispatch; }
        [Serializable] private sealed class PlannerControl { public string planner; }
        [Serializable] private sealed class ChargeSpeedControl { public int charge_speed; }
        private bool syncingChargeSpeed;
        private float nextChargeSpeedSync;
        private ServerMapAnchor pickup, dropoff;
        private bool cargoRequest, submitting;
        private int requestAmount = 1;
        private string pendingRequestJson, pendingRequestRun, submittedRequestId;
        [Serializable] private sealed class TransportOrder
        {
            public string command_id, owner_id = "unity-operator", service_type;
            public string pickup_landmark_id, dropoff_landmark_id;
            public int party_size;
            public float cargo_kg;
            public TransportNeeds service_needs = new TransportNeeds();
        }
        [Serializable] private sealed class TransportNeeds { public bool requires_step_free; public int wheelchair_slots; public bool boarding_assistance; }
        [Serializable] private sealed class TransportAck
        {
            public bool accepted;
            public CampusServerMap.TransportRequest request;
        }
        public UnityAutonomousClient ActiveAutomaticClient => OperatorControls?.SelectedVehicle != null &&
            automaticClients.TryGetValue(OperatorControls.SelectedVehicle.OperatorVehicleId, out var client) ? client : null;
        private Bounds framingBounds;
        private Vector2Int lastScreenSize;
        private Rect lastSafeArea;
        private Rect MapViewport
        {
            get
            {
                if (mobile) return new Rect(0, MobileSheetTop, 1, .92f - MobileSheetTop);
                if (desktopMap == null) return new Rect(0, .49f, 1, .43f);
                desktopMap.GetWorldCorners(mapCorners);
                var safe = Screen.safeArea;
                return new Rect((mapCorners[0].x - safe.x) / safe.width,
                    (mapCorners[0].y - safe.y) / safe.height,
                    (mapCorners[2].x - mapCorners[0].x) / safe.width,
                    (mapCorners[2].y - mapCorners[0].y) / safe.height);
            }
        }

        public void Initialize(CampusServerMap serverMap, bool passenger)
        {
            map = serverMap;
            Build(passenger);
        }

        private void Build(bool passenger)
        {
            mobile = passenger;
            if (mobile)
            {
                passengerId = ClientServerSettings.PassengerId;
                mobilePedestrianPrefab = Resources.Load<GameObject>("Pedestrians/CrossingVisual");
            }
            if (mobile)
            {
                try
                {
                    var pending = JsonUtility.FromJson<PendingPassengerRequest>(PlayerPrefs.GetString("InhaMobil.Passenger.Pending", "{}"));
                    if (pending != null && pending.server == map.serverUrl)
                    { pendingRequestJson = pending.json; pendingRequestRun = pending.run; }
                }
                catch (ArgumentException) { ClearPendingRequest(); }
            }
            map.showStatus = false;
            canvasRoot = new GameObject("Inha Mobil Web UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasRoot.transform.SetParent(transform, false);
            FixtureUiFactory.EnsureEventSystem(canvasRoot.transform);
            canvasRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            canvasRoot.GetComponent<Canvas>().sortingOrder = 110;
            var scaler = canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = mobile ? new Vector2(390, 844) : new Vector2(1280, 720);
            scaler.matchWidthOrHeight = mobile ? 0 : .5f;
            var safe = FixtureUiFactory.Rect(canvasRoot.transform, "Safe Area", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            safe.gameObject.AddComponent<SafeAreaPanel>();
            var root = FixtureUiFactory.Rect(safe, "Main Screen", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            safeRoot = root;
            var content = root.gameObject.AddComponent<CanvasGroup>();
            alerts = OperatorAlertStack.Create(mobile ? (Transform)safe : canvasRoot.transform, mobile ? 72 : 76, mobile ? 358 : 460);
            if (mobile)
            {
                mobileTopSafeFill = FixtureUiFactory.Rect(canvasRoot.transform, "Mobile Top Safe Fill",
                    new Vector2(0, 1), Vector2.one, Vector2.zero, Vector2.zero);
                mobileTopSafeFill.SetAsFirstSibling();
                var topImg = mobileTopSafeFill.gameObject.AddComponent<Image>();
                topImg.color = FixtureUiPalette.Surface;
                topImg.raycastTarget = false;
                mobileBottomSafeFill = FixtureUiFactory.Rect(canvasRoot.transform, "Mobile Bottom Safe Fill",
                    Vector2.zero, new Vector2(1, 0), Vector2.zero, Vector2.zero);
                mobileBottomSafeFill.SetAsFirstSibling();
                var bottomImg = mobileBottomSafeFill.gameObject.AddComponent<Image>();
                bottomImg.color = FixtureUiPalette.Surface;
                bottomImg.raycastTarget = false;
                BuildMobileHeader(root);
                BuildMobile(root);
                // ODbL attribution (AGENTS §17) stays in the quiet footer instead of over the map.
                session = Label(root, "Version", MobileFooter, 9, .05f, .008f, .95f, .036f);
                session.color = FixtureUiPalette.Muted; session.alignment = TextAnchor.MiddleCenter;
            }
            else BuildOperator(root);
            settingsPanel = ClientSettingsPanel.Create(safe, content, mobile, isOpen =>
                {
                    if (OperatorControls != null) OperatorControls.InputEnabled = !mobile && !isOpen;
                }, () => TryGetComponent<DesktopServerLauncher>(out var launcher) && launcher.OwnsServer);
            if (mobile) StartCoroutine(RediscoverWhenOffline());
            Canvas.ForceUpdateCanvases();
            worldCamera = Camera.main;
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (camera.CompareTag("MainCamera"))
                {
                    if (worldCamera != null && worldCamera != camera)
                    {
                        previousCamera = worldCamera;
                        previousCameraEnabled = previousCamera.enabled;
                        previousCamera.enabled = false;
                    }
                    worldCamera = camera;
                    break;
                }
            if (worldCamera != null)
            {
                previousViewport = worldCamera.rect;
                wasActive = worldCamera.gameObject.activeSelf;
                wasEnabled = worldCamera.enabled;
                wasOrthographic = worldCamera.orthographic;
                cameraPosition = worldCamera.transform.position;
                cameraRotation = worldCamera.transform.rotation;
                cameraSize = worldCamera.orthographicSize;
                cameraAspect = worldCamera.aspect;
                worldCamera.gameObject.SetActive(true);
                worldCamera.enabled = true;
                foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                    if (camera != worldCamera && camera.isActiveAndEnabled && camera.targetTexture == null)
                    {
                        suspendedCameras.Add(camera);
                        camera.enabled = false;
                    }
                var bounds = new Bounds(map.markers[0].transform.position, Vector3.zero);
                foreach (var marker in map.markers) bounds.Encapsulate(marker.transform.position);
                if (mobile)
                {
                    var anchors = Array.FindAll(map.markers, m => m.kind == ServerMapMarker.MarkerKind.Hub);
                    if (anchors.Length > 0)
                    {
                        bounds = new Bounds(anchors[0].transform.position, Vector3.zero);
                        foreach (var anchor in anchors) bounds.Encapsulate(anchor.transform.position);
                        bounds.Expand(new Vector3(160, 60, 160));
                    }
                }
                framingBounds = bounds;
                RefreshViewport();
                hubs = Array.FindAll(map.markers, m => m.kind == ServerMapMarker.MarkerKind.Hub);
                foreach (var hub in hubs)
                    CreateMapPin(hub.transform, hub.displayName, null, Color.white);
            }
            if (worldCamera != null)
            {
                if (crowdOverlay != null && map != null)
                {
                    // The prior follows the server's shared environment clock, which COZY also follows.
                    crowdOverlay.Initialize(map, worldCamera);
                }
                OperatorControls = gameObject.AddComponent<PcOperatorControls>();
                OperatorControls.Initialize(worldCamera, framingBounds, fittedSize, mobile ? 55 : 65, mobile ? 25 : 0);
                if (!mobile && map != null)
                {
                    var serviceMarkers = Array.FindAll(map.markers, m => m.kind == ServerMapMarker.MarkerKind.Hub ||
                        m.kind == ServerMapMarker.MarkerKind.Stop &&
                        !(m.serverId ?? "").StartsWith("dorm_", StringComparison.Ordinal));
                    if (serviceMarkers.Length > 0)
                    {
                        var serviceBounds = new Bounds(serviceMarkers[0].transform.position, Vector3.zero);
                        foreach (var marker in serviceMarkers) serviceBounds.Encapsulate(marker.transform.position);
                        serviceBounds.Expand(new Vector3(70, 0, 70));
                        OperatorControls.SetFleetMapBounds(serviceBounds);
                    }
                }
                OperatorControls.InputEnabled = !mobile;
                foreach (var bound in OperatorControls.Vehicles)
                    if (!mobile && bound is IAutonomousVehicle target && !automaticClients.ContainsKey(target.OperatorVehicleId))
                    {
                        var client = gameObject.AddComponent<UnityAutonomousClient>();
                        automaticClients.Add(target.OperatorVehicleId, client);
                        client.Initialize(map, target);
                    }
            }
            if (OperatorControls != null)
            {
                int vehicleLayer = LayerMask.NameToLayer("Vehicle");
                int colorIndex = 0;
                foreach (var vehicle in OperatorControls.Vehicles)
                {
                    if (vehicle.VehicleTransform == null) continue;
                    if (vehicleLayer >= 0)
                        foreach (var r in vehicle.VehicleTransform.GetComponentsInChildren<Renderer>(true))
                            r.gameObject.layer = vehicleLayer;
                    if (mobile)
                    {
                        // Mobile does not drive vehicles: bodies stay kinematic and the models follow
                        // the server-reported positions (see UpdateMobileVehicles).
                        foreach (var body in vehicle.VehicleTransform.GetComponentsInChildren<Rigidbody>())
                            if (!mobileBodies.ContainsKey(body)) { mobileBodies.Add(body, body.isKinematic); body.isKinematic = true; }
                        var model = vehicle.VehicleTransform;
                        float ground = GroundHeight(model.position);
                        mobileVehicleViews[vehicle.OperatorVehicleId] = new MobileVehicleView
                            { root = model, lift = float.IsNaN(ground) ? 0 : model.position.y - ground };
                    }
                    int index = vehicle.OperatorVehicleId == "V01" ? 0 : vehicle.OperatorVehicleId == "V02" ? 1 : vehicle.OperatorVehicleId == "V03" ? 2 : colorIndex % 3;
                    CreateMapPin(vehicle.VehicleTransform, vehicle.OperatorVehicleId, vehicle.OperatorVehicleId, VehicleColors[index]);
                    colorIndex++;
                }
                // Passenger dummies step into/out of the vehicle on PICKUP/DROPOFF_SERVICE (visual only).
                var controls = OperatorControls;
                gameObject.AddComponent<PassengerBoardingPresenter>().Initialize(map, id =>
                {
                    foreach (var vehicle in controls.Vehicles)
                        if (vehicle != null && !(vehicle is Component gone && gone == null) &&
                            vehicle.OperatorVehicleId == id) return vehicle.VehicleTransform;
                    return null;
                });
            }
            if (!showWorldMarkers)
            {
                foreach (var worldCanvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (worldCanvas.renderMode == RenderMode.WorldSpace) worldCanvas.enabled = false;
                // Importer-owned node/Stop/hub debug cubes are collider-free; hiding them
                // changes presentation only. The scene asset and server map stay untouched.
                foreach (var serverMap in FindObjectsByType<CampusServerMap>(FindObjectsSortMode.None))
                    foreach (Transform child in serverMap.transform)
                        if (child.name.EndsWith(" visual markers", StringComparison.Ordinal))
                            foreach (var renderer in child.GetComponentsInChildren<Renderer>(true))
                                renderer.enabled = false;
            }
            Debug.Log("CAMPUS_WEB_UI_READY role=" + (mobile ? "Mobile" : "PC") + " additive=true camera_navigation=" + !mobile);
        }

        private void RefreshViewport()
        {
            if (worldCamera == null || Screen.width <= 0 || Screen.height <= 0) return;
            var safe = Screen.safeArea;
            var view = MapViewport;
            worldCamera.rect = new Rect((safe.x + view.x * safe.width) / Screen.width,
                (safe.y + view.y * safe.height) / Screen.height,
                view.width * safe.width / Screen.width, view.height * safe.height / Screen.height);
            float aspect = worldCamera.rect.width * Screen.width / (worldCamera.rect.height * Screen.height);
            worldCamera.aspect = aspect;
            float fit = 1;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    for (int z = -1; z <= 1; z += 2)
                    {
                        var corner = framingBounds.center + Vector3.Scale(framingBounds.extents, new Vector3(x, y, z));
                        var local = Quaternion.Inverse(Quaternion.Euler(mobile ? 55 : 65, mobile ? 25 : 0, 0)) * (corner - framingBounds.center);
                        fit = Mathf.Max(fit, Mathf.Abs(local.y), Mathf.Abs(local.x) / aspect);
                    }
            fittedSize = fit * (mobile ? 1.04f : 1.08f);
            if (OperatorControls != null) OperatorControls.Resize(fittedSize);
            if (mobile && Screen.height > 0)
            {
                if (mobileTopSafeFill != null)
                {
                    mobileTopSafeFill.anchorMin = new Vector2(0, safe.yMax / Screen.height);
                    mobileTopSafeFill.anchorMax = Vector2.one;
                    mobileTopSafeFill.offsetMin = mobileTopSafeFill.offsetMax = Vector2.zero;
                }
                if (mobileBottomSafeFill != null)
                {
                    mobileBottomSafeFill.anchorMin = Vector2.zero;
                    mobileBottomSafeFill.anchorMax = new Vector2(1, safe.yMin / Screen.height);
                    mobileBottomSafeFill.offsetMin = mobileBottomSafeFill.offsetMax = Vector2.zero;
                }
            }
            lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            lastSafeArea = safe;
        }

        private void BuildMobileHeader(RectTransform root)
        {
            var header = FixtureUiFactory.Panel(root, "Header", new Vector2(0, .92f), Vector2.one,
                Vector2.zero, Vector2.zero, FixtureUiPalette.Surface);
            var brand = FixtureUiFactory.Rect(header, "Brand", Vector2.zero, Vector2.up,
                new Vector2(48, 0), new Vector2(147, 0));
            TextAt(brand, "Inha Mobil", 21, true);
            var logo = Resources.Load<Texture2D>("inha-mobil-logo");
            if (logo != null)
            {
                var icon = FixtureUiFactory.Rect(header, "Brand Logo", new Vector2(0, .5f), new Vector2(0, .5f),
                    new Vector2(10, -16), new Vector2(42, 16)).gameObject.AddComponent<RawImage>();
                icon.texture = logo;
                icon.raycastTarget = false;
            }
            var network = FixtureUiFactory.Rect(header, "Connection", Vector2.zero, Vector2.one,
                new Vector2(150, 0), new Vector2(-117, 0));
            connection = TextAt(network, "연결 확인 중", 12);
            connection.alignment = TextAnchor.MiddleRight;
            AddHeaderActions(header, 48, 8);
        }

        private void AddHeaderActions(RectTransform header, float width, float margin)
        {
            ClientSettingsPanel.MakeIconButton(HeaderAction(header, "Settings", width, margin + width + 4),
                "settings", "설정", () => settingsPanel?.OpenSettings());
            ClientSettingsPanel.MakeIconButton(HeaderAction(header, "Quit", width, margin),
                "power", "종료", () => settingsPanel?.ConfirmQuit(), danger: true);
        }

        private static RectTransform HeaderAction(RectTransform header, string name, float width, float right) =>
            FixtureUiFactory.Rect(header, name, new Vector2(1, .5f), new Vector2(1, .5f),
                new Vector2(-right - width, -22), new Vector2(-right, 22));

        // The web dashboard grid: 64px header, 328px sidebar, 20px workspace inset,
        // 30/70/flexible/136px rows with 12px gaps. Only the live map remains transparent.
        private void BuildOperator(RectTransform root)
        {
            var paper = FixtureUiPalette.Canvas; paper.a = 1;
            var header = Top(root, "Header", 0, 64, 0, 0);
            Surface(header, Color.white, false);
            var logo = Resources.Load<Texture2D>("inha-mobil-logo");
            if (logo != null)
            {
                var icon = Top(header, "Logo", 12, 40, 24, 0);
                icon.anchorMax = icon.anchorMin = new Vector2(0, 1); icon.sizeDelta = new Vector2(40, 40);
                icon.anchoredPosition = new Vector2(44, -32);
                var raw = icon.gameObject.AddComponent<RawImage>(); raw.texture = logo; raw.raycastTarget = false;
            }
            var brand = TextAt(Top(header, "Brand", 0, 64, 76, 300), "Inha Mobil", 22, true);
            brand.color = FixtureUiPalette.Blue;
            AddHeaderActions(header, 54, 24);
            session = TextAt(RightTop(header, "Version", 0, 68, 64, 148), $"v{Application.version}", 11);
            session.alignment = TextAnchor.MiddleRight; session.color = FixtureUiPalette.Muted;
            var serverUri = new Uri(map.serverUrl);
            var urls = ClientServerSettings.LanUrls(serverUri.Port);
            string address = !serverUri.IsLoopback ? map.serverUrl : urls.Length > 0 ? urls[0] : "LAN 주소 확인";
            var serverLabel = TextAt(RightTop(header, "Server Address", 0, 360, 64, 232), "서버 " + address, 11);
            serverLabel.alignment = TextAnchor.MiddleRight;
            serverLabel.color = FixtureUiPalette.Muted;

            var body = FixtureUiFactory.Rect(root, "Dashboard", Vector2.zero, Vector2.one,
                Vector2.zero, new Vector2(0, -64));
            var workspace = FixtureUiFactory.Rect(body, "Workspace", Vector2.zero, Vector2.one,
                Vector2.zero, new Vector2(-328, 0));
            Surface(Top(workspace, "Workspace Top Background", 0, 184, 0, 0), paper, false);
            Surface(Bottom(workspace, "Workspace Bottom Background", 0, MapBottom, 0, 0), paper, false);
            Surface(FixtureUiFactory.Rect(workspace, "Left Gutter", Vector2.zero, new Vector2(0, 1),
                Vector2.zero, new Vector2(20, 0)), paper, false);
            Surface(FixtureUiFactory.Rect(workspace, "Right Gutter", new Vector2(1, 0), Vector2.one,
                new Vector2(-20, 0), Vector2.zero), paper, false);
            TextAt(Top(workspace, "Title", 16, 30, 20, 260), "캠퍼스 관제", 23, true);
            connection = TextAt(Top(workspace, "Connection", 16, 30, 200, 20), "● 연결 대기", 12);
            connection.alignment = TextAnchor.MiddleRight;
            var stats = Top(workspace, "Summary", 58, 70, 20, 20);
            Surface(stats, Color.white);
            statCards = new Text[4];
            string[] statNames = { "제어 연결 차량", "대기 요청", "운송 완료", "충전 중" };
            for (int i = 0; i < 4; i++)
            {
                var cell = FixtureUiFactory.Rect(stats, "Metric " + i, new Vector2(i / 4f, 0),
                    new Vector2((i + 1) / 4f, 1), new Vector2(16, 8), new Vector2(-16, -8));
                TextAt(Top(cell, "Name", 0, 19, 0, 0), statNames[i], 12).color = FixtureUiPalette.Muted;
                statCards[i] = TextAt(Bottom(cell, "Value", 0, 32, 0, 0), "—", 24, true);
            }
            var mapHeader = Top(workspace, "Map Header", 140, 44, 20, 20);
            Surface(mapHeader, Color.white);
            TextAt(Top(mapHeader, "Map Title", 0, 44, 12, 416), "인하대학교 운행 지도", 13, true);
            BuildEnvironmentControls(mapHeader);
            // Right to left: weather choices (8..216), COZY time of day (224..400).
            // Display only: COZY's visual clock is not the simulation or crowd prior clock.
            var clock = RightTop(mapHeader, "Clock", 5, 176, 34, 224);
            Surface(clock, FixtureUiPalette.Canvas);
            TextAt(Top(clock, "Clock Caption", 0, 34, 12, 104), "현재 시각", 11).color = FixtureUiPalette.Muted;
            // Shown only above 1x, so a fast-running clock is never mistaken for real time.
            clockScaleBadge = FixtureUiFactory.Rect(clock, "Clock Scale", new Vector2(0, .5f), new Vector2(0, .5f),
                new Vector2(72, -9), new Vector2(108, 9));
            Surface(clockScaleBadge, FixtureUiPalette.Blue);
            clockScaleText = FixtureUiFactory.Text(clockScaleBadge, "Label", "", 11, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            clockScaleBadge.gameObject.SetActive(false);
            clockLabel = TextAt(Top(clock, "Clock Value", 0, 34, 112, 12), "—", 16, true);
            clockLabel.alignment = TextAnchor.MiddleRight;
            BuildClockEditor(clock);
            // The map now extends down to the fleet title; the former footer row is gone.
            desktopMap = FixtureUiFactory.Rect(workspace, "Map Viewport", Vector2.zero, Vector2.one,
                new Vector2(20, MapBottom), new Vector2(-20, -184));
            desktopMap.gameObject.AddComponent<RectMask2D>();
            BuildOverviewInset();
            // Crowd prior sits below the vehicle routes. PC only; mobile never builds it.
            var crowdLayer = FixtureUiFactory.Rect(desktopMap, "Crowd Prior Roads", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            crowdOverlay = crowdLayer.gameObject.AddComponent<CampusCrowdOverlay>();
            crowdOverlay.raycastTarget = false;
            routeOverlays = new CampusRouteOverlay[3];
            for (int i = 0; i < 3; i++)
            {
                var layer = FixtureUiFactory.Rect(desktopMap, "V0" + (i + 1) + " Planned Route", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                layer.gameObject.AddComponent<RectMask2D>();
                var route = FixtureUiFactory.Rect(layer, "Clipped route", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                routeOverlays[i] = route.gameObject.AddComponent<CampusRouteOverlay>();
                routeOverlays[i].color = VehicleColors[i];
                routeOverlays[i].raycastTarget = false;
            }
            var speedPanel = Bottom(desktopMap, "Selected Vehicle Speed", 12, 44, 12, 0);
            speedPanel.anchorMax = speedPanel.anchorMin = Vector2.zero;
            speedPanel.sizeDelta = new Vector2(190, 44);
            speedPanel.anchoredPosition = new Vector2(107, 34);
            selectedSpeed = SpeedReadout(speedPanel);
            speedPanel.gameObject.SetActive(false);
            BuildViewModeSwitch();
            TextAt(Bottom(workspace, "Fleet Title", 156, 24, 20, 20), "차량 현황", 15, true);
            var fleetRow = Bottom(workspace, "Fleet", 16, 132, 20, 20);
            fleetCards = new Text[3]; fleetDetails = new Text[3]; fleetSurfaces = new Image[3];
            fleetRoutes = new Text[3];
            vehicleButtons = new Toggle[3];
            batteryIndicators = new Slider[3]; batteryLabels = new Text[3];
            fleetIdLabels = new Text[3]; fleetBatteryTracks = new Image[3];
            var group = fleetRow.gameObject.AddComponent<ToggleGroup>(); group.allowSwitchOff = true;
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var card = FixtureUiFactory.Rect(fleetRow, "Vehicle V0" + (i + 1), new Vector2(i / 3f, 0),
                    new Vector2((i + 1) / 3f, 1), new Vector2(i == 0 ? 0 : 6, 0), new Vector2(i == 2 ? 0 : -6, 0));
                fleetSurfaces[i] = Surface(card, Color.white); fleetSurfaces[i].raycastTarget = true;
                fleetIdLabels[i] = TextAt(Top(card, "Vehicle ID", 10, 24, 14, 14), "V0" + (i + 1), 16, true);
                fleetIdLabels[i].color = VehicleColors[i];
                fleetCards[i] = TextAt(Top(card, "Connection", 38, 22, 14, 14), "미연결", 12);
                fleetDetails[i] = TextAt(Top(card, "State", 58, 18, 14, 14), "—", 12);
                fleetRoutes[i] = TextAt(Top(card, "Route", 78, 30, 14, 14), "", 11);
                fleetRoutes[i].supportRichText = false;
                fleetRoutes[i].resizeTextForBestFit = true;
                fleetRoutes[i].resizeTextMinSize = 9;
                fleetRoutes[i].resizeTextMaxSize = 11;
                var track = Top(card, "Battery", 113, 7, 14, 68);
                fleetBatteryTracks[i] = BatterySurface(track, BatteryTrackColor);
                var fill = FixtureUiFactory.Rect(track, "Fill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                BatterySurface(fill, FixtureUiPalette.Green);
                batteryIndicators[i] = track.gameObject.AddComponent<Slider>();
                batteryIndicators[i].fillRect = fill;
                batteryIndicators[i].interactable = false;
                batteryIndicators[i].transition = Selectable.Transition.None;
                batteryLabels[i] = TextAt(RightTop(card, "Battery Percent", 106, 48, 20, 14), "—", 11);
                batteryLabels[i].alignment = TextAnchor.MiddleRight;
                vehicleButtons[i] = card.gameObject.AddComponent<Toggle>();
                vehicleButtons[i].targetGraphic = fleetSurfaces[i]; vehicleButtons[i].isOn = false;
                vehicleButtons[i].group = group;
                vehicleButtons[i].onValueChanged.AddListener(selected => {
                    if (OperatorControls == null) return;
                    // Fleet view hides the follow camera, so a card press there opens that
                    // vehicle in the single view instead of selecting it invisibly.
                    if (selected) FocusVehicle("V0" + (index + 1));
                    else if (!group.AnyTogglesOn()) OperatorControls.DeselectVehicle();
                });
            }

            var sidebar = FixtureUiFactory.Rect(body, "Sidebar", new Vector2(1, 0), Vector2.one,
                new Vector2(-328, 0), Vector2.zero);
            Surface(sidebar, paper, false);
            var tabs = Top(sidebar, "Request Tabs", 16, 32, 16, 16);
            var form = Top(sidebar, "Operation Log Card", 56, SidebarCardHeight, 16, 16);
            var requestForm = Top(sidebar, "Request Card", 56, SidebarCardHeight, 16, 16);
            BuildRequestForm(requestForm);
            var requestTab = FixtureUiFactory.Rect(tabs, "Request Tab", Vector2.zero, new Vector2(.5f, 1), Vector2.zero, new Vector2(-4, 0));
            var missionTab = FixtureUiFactory.Rect(tabs, "Operation Log Tab", new Vector2(.5f, 0), Vector2.one, new Vector2(4, 0), Vector2.zero);
            var tabGroup = tabs.gameObject.AddComponent<ToggleGroup>();
            tabGroup.allowSwitchOff = false;
            Surface(form, Color.white);
            // One card: waiting requests first (the next thing to happen), received history below.
            TextAt(Top(form, "Queue Title", 12, 22, 16, 160), "요청 대기열", 14, true);
            queue = TextAt(RightTop(form, "Queue Status", 12, 140, 22, 16), "연결 대기", 11);
            queue.alignment = TextAnchor.MiddleRight;
            queue.color = FixtureUiPalette.Muted;
            queueViewport = ScrollArea(Top(form, "Queue Viewport", 38, 56, 16, 16), "Queue Content", out queueContent);
            queueDetails = TextAt(queueContent, "서버 연결 후 대기 요청을 표시합니다", 12);
            queueDetails.alignment = TextAnchor.UpperLeft;
            queueDetails.supportRichText = false;
            Surface(Top(form, "Divider", 102, 1, 16, 16), FixtureUiPalette.Line, false);
            TextAt(Top(form, "Heading", 112, 22, 16, 160), "운행 로그", 14, true);
            var logNote = TextAt(RightTop(form, "Log Note", 112, 150, 22, 16), "상태 변경 · 최근 100건", 11);
            logNote.alignment = TextAnchor.MiddleRight;
            logNote.color = FixtureUiPalette.Muted;
            logViewport = ScrollArea(FixtureUiFactory.Rect(form, "Log Viewport", Vector2.zero, Vector2.one,
                new Vector2(16, 12), new Vector2(-16, -140)), "Log Content", out var logContent);
            operationLog = TextAt(logContent, "운행 이력 대기", 12);
            operationLog.alignment = TextAnchor.UpperLeft;
            operationLog.supportRichText = false;
            operationLog.lineSpacing = 1.1f;
            CreateTab(requestTab, "운송 요청", tabGroup, requestForm, true);
            CreateTab(missionTab, "운행 로그", tabGroup, form, false);
            var controlCard = FixtureUiFactory.Rect(sidebar, "Demo Control Card", Vector2.zero, Vector2.one,
                new Vector2(16, 16), new Vector2(-16, -(56 + SidebarCardHeight + 12)));
            Surface(controlCard, Color.white);
            BuildDemoControls(controlCard);
        }

        // Former queue card position: policy selectors and per-vehicle demo actions in one place.
        private void BuildDemoControls(RectTransform card)
        {
            TextAt(Top(card, "Title", 12, 22, 16, 16), "시연 조작", 14, true);
            policyHint = TextAt(RightTop(card, "Policy Hint", 12, 180, 22, 16), "", 11);
            policyHint.alignment = TextAnchor.MiddleRight; policyHint.color = FixtureUiPalette.Muted;
            dispatchDropdown = PolicyDropdown(Top(card, "Dispatch", 42, 32, 16, 16), "배차 방식",
                "Dispatch Policy Dropdown", new List<string> { "FIFO", "Greedy" });
            dispatchDropdown.onValueChanged.AddListener(index => StartCoroutine(ChangeDispatch(index == 0 ? "fifo" : "greedy")));
            plannerDropdown = PolicyDropdown(Top(card, "Planner", 80, 32, 16, 16), "경로 탐색",
                "Route Planner Dropdown", new List<string> { "A*", "Dijkstra" });
            plannerDropdown.onValueChanged.AddListener(index => StartCoroutine(ChangePlanner(index == 0 ? "astar" : "dijkstra")));
            Surface(Top(card, "Divider", 120, 1, 16, 16), FixtureUiPalette.Line, false);
            // 트리거: scenario events the operator fires during a demo.
            TextAt(Top(card, "Trigger Title", 128, 20, 16, 16), "트리거", 13, true);
            disconnectStatus = TextAt(RightTop(card, "Vehicle Link State", 128, 200, 20, 16), "", 11);
            disconnectStatus.alignment = TextAnchor.MiddleRight;
            disconnectStatus.color = FixtureUiPalette.Muted;
            disconnectStatus.resizeTextForBestFit = true;
            disconnectStatus.resizeTextMinSize = 9;
            disconnectStatus.resizeTextMaxSize = 11;
            var actions = Top(card, "Vehicle Actions", 152, 34, 16, 16);
            pedestrianSpawnButton = UiButton(FixtureUiFactory.Rect(actions, "Pedestrian Spawn", Vector2.zero,
                new Vector2(.5f, 1), Vector2.zero, new Vector2(-4, 0)), "보행자 등장", SpawnPedestrian);
            pedestrianSpawnButton.interactable = false;
            disconnectButton = UiButton(FixtureUiFactory.Rect(actions, "Disconnect Demo", new Vector2(.5f, 0),
                Vector2.one, new Vector2(4, 0), Vector2.zero), "서버 끊김", ToggleServerConnection);
            disconnectLabel = disconnectButton.GetComponentInChildren<Text>();
            // Why the pedestrian action is unavailable, or what it is doing now.
            pedestrianHint = TextAt(Top(card, "Pedestrian Hint", 188, 18, 16, 16), "", 11);
            pedestrianHint.color = FixtureUiPalette.Muted;
            pedestrianHint.resizeTextForBestFit = true; pedestrianHint.resizeTextMinSize = 9; pedestrianHint.resizeTextMaxSize = 11;
            Surface(Top(card, "Legend Divider", 212, 1, 16, 16), FixtureUiPalette.Line, false);
            // Crowd prior display on/off; the roads fade rather than pop (CampusCrowdOverlay).
            TextAt(Top(card, "Crowd Title", 220, 30, 16, 140), "혼잡도", 13, true);
            crowdToggle = UiButton(RightTop(card, "Crowd Toggle", 220, 120, 30, 16), "", ToggleCrowd);
            crowdToggleLabel = crowdToggle.GetComponentInChildren<Text>();
            BuildCrowdLegend(Top(card, "Crowd Legend", 256, 16, 16, 16));
            RefreshCrowdToggle();
        }

        // Display time and charging share the selector. The server run clock is independent.
        private Toggle[] CreateSpeedChoices(RectTransform groupRoot)
        {
            var group = groupRoot.gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            var toggles = new Toggle[SpeedChoices.Length];
            for (int i = 0; i < SpeedChoices.Length; i++)
            {
                float speed = SpeedChoices[i];
                var rect = FixtureUiFactory.Rect(groupRoot, "Speed " + SpeedLabels[i],
                    new Vector2((float)i / SpeedChoices.Length, 0), new Vector2((i + 1f) / SpeedChoices.Length, 1),
                    new Vector2(i == 0 ? 0 : 3, 0), new Vector2(i == SpeedChoices.Length - 1 ? 0 : -3, 0));
                var background = Surface(rect, FixtureUiPalette.Canvas); background.raycastTarget = true;
                var label = TextAt(rect, SpeedLabels[i], 13, true);
                label.alignment = TextAnchor.MiddleCenter;
                var toggle = rect.gameObject.AddComponent<Toggle>();
                toggle.SetIsOnWithoutNotify(false);
                toggle.group = group; toggle.targetGraphic = background;
                toggle.transition = Selectable.Transition.None;
                toggle.onValueChanged.AddListener(on => {
                    if (!on) return;
                    if (PhysicalLidarSource.ApplyClockScale == null || !PhysicalLidarSource.ApplyClockScale(speed))
                        ShowControlFeedback("COZY 시간을 찾지 못해 배속을 적용하지 못했습니다");
                    else
                    {
                        ShowControlFeedback($"표시 시각 및 충전 배속 {speed:0}x", OperatorAlertLevel.Info);
                        StartCoroutine(PostEnvironment("{\"scale\":" + ((int)speed) + "}"));
                    }
                    RefreshEnvironmentControls();
                });
                toggles[i] = toggle;
            }
            return toggles;
        }

        private static Dropdown PolicyDropdown(RectTransform row, string title, string name, List<string> options)
        {
            TextAt(FixtureUiFactory.Rect(row, "Title", Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(76, 0)), title, 12, true);
            var control = DefaultControls.CreateDropdown(new DefaultControls.Resources());
            control.name = name;
            control.transform.SetParent(FixtureUiFactory.Rect(row, "Select", Vector2.zero, Vector2.one, new Vector2(84, 0), Vector2.zero), false);
            var rect = (RectTransform)control.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var dropdown = control.GetComponent<Dropdown>();
            dropdown.ClearOptions(); dropdown.AddOptions(options);
            StyleDropdown(dropdown, 84);
            return dropdown;
        }

        private static RectTransform ScrollArea(RectTransform viewport, string contentName, out RectTransform content)
        {
            viewport.gameObject.AddComponent<RectMask2D>();
            Surface(viewport, Color.white).raycastTarget = true;
            content = Top(viewport, contentName, 0, 0, 0, 0);
            content.pivot = new Vector2(.5f, 1);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return viewport;
        }

        private void BuildEnvironmentControls(RectTransform panel)
        {
            weatherToggles = CreateWeatherChoices(RightTop(panel, "Weather Choices", 3, 208, 38, 8));
            RefreshEnvironmentControls();
        }

        private void SpawnPedestrian()
        {
            if (OperatorControls == null || !OperatorControls.IsFollowing) return;
            var selected = OperatorControls?.SelectedVehicle;
            if (selected == null) return;
            var message = PedestrianScenarioActions.SpawnAhead?.Invoke(selected);
            bool spawned = message != null && message.StartsWith(selected.OperatorVehicleId + " 앞", StringComparison.Ordinal);
            bool pending = PedestrianScenarioActions.IsPending?.Invoke() == true;
            ShowControlFeedback(message ?? "보행자 기능을 준비하고 있습니다",
                spawned ? OperatorAlertLevel.Success : pending ? OperatorAlertLevel.Info : OperatorAlertLevel.Warning);
        }

        // One automatic crossing per server run, ahead of a vehicle that is actually driving.
        // If the spot ahead cannot hold a crossing, the request stays pending (see
        // CampusPedestrianScenario) until the vehicle reaches a road where it can. The event counts
        // as done only once an actor is really placed; a pending request that gives up is retried.
        private const float AutoPedestrianDrivingSeconds = 4f;
        private static readonly string[] AutoPedestrianPhases = { "TO_PICKUP", "TO_DROPOFF", "RETURNING" };
        private string autoPedestrianRun;
        private bool autoPedestrianDone;
        private float autoPedestrianDriven, autoPedestrianCheckedAt = -1;
        private int autoPedestrianSerial = -1;   // SpawnSerial when the request was made; -1 = none
        public bool AutoPedestrianTriggered => autoPedestrianDone;

        private void RefreshAutoPedestrian(CampusServerMap.SharedState state, bool online)
        {
            if (mobile || !online || state?.vehicles == null || OperatorControls == null ||
                PedestrianScenarioActions.SpawnAhead == null) return;
            if (autoPedestrianRun != map.RunId)
            {
                autoPedestrianRun = map.RunId;
                autoPedestrianDone = false;
                autoPedestrianDriven = 0;
                autoPedestrianSerial = -1;
            }
            if (autoPedestrianDone) return;
            // Called on the HUD refresh cadence (not every frame): measure the real interval.
            float now = Time.unscaledTime;
            float elapsed = autoPedestrianCheckedAt < 0 ? 0 : Mathf.Min(now - autoPedestrianCheckedAt, .5f);
            autoPedestrianCheckedAt = now;
            if (autoPedestrianSerial >= 0)
            {
                if (PedestrianScenarioActions.SpawnSerial > autoPedestrianSerial)
                {
                    autoPedestrianDone = true;
                    Debug.Log("CAMPUS_PEDESTRIAN_AUTO_SPAWNED serial=" + PedestrianScenarioActions.SpawnSerial);
                    ShowControlFeedback("운행 중 보행자 이벤트 · 차량 앞에서 보행자가 횡단합니다", OperatorAlertLevel.Info);
                }
                else if (PedestrianScenarioActions.IsBusy?.Invoke() != true) autoPedestrianSerial = -1; // gave up: retry
                return;
            }
            if (PedestrianScenarioActions.IsBusy?.Invoke() == true) return;
            // Prefer the vehicle the operator is watching so the event is on screen; while one is
            // followed, wait for that vehicle rather than placing the actor off screen.
            string followed = OperatorControls.IsFollowing ? OperatorControls.SelectedVehicle?.OperatorVehicleId : null;
            IOperatorVehicle chosen = null;
            foreach (var vehicle in OperatorControls.Vehicles)
            {
                if (vehicle == null || vehicle is Component component && component == null ||
                    vehicle.VehicleTransform == null || vehicle.VehicleBody == null) continue;
                if (followed != null && vehicle.OperatorVehicleId != followed) continue;
                if (!automaticClients.TryGetValue(vehicle.OperatorVehicleId, out var client) || client == null ||
                    !client.IsDriving || client.DemoDisconnected) continue;
                var entry = Array.Find(state.vehicles, v => v.id == vehicle.OperatorVehicleId);
                // The transport job phase: a turn shows as MANEUVER while still on the way.
                string phase = entry == null ? null : string.IsNullOrEmpty(entry.transport_phase) ? entry.phase : entry.transport_phase;
                if (Array.IndexOf(AutoPedestrianPhases, phase) < 0) continue;
                if (Vector3.ProjectOnPlane(vehicle.VehicleBody.linearVelocity, Vector3.up).magnitude < 1.5f) continue;
                chosen = vehicle;
                break;
            }
            // Driving time accumulates across short slowdowns (turns, yields) instead of restarting.
            if (chosen == null) return;
            autoPedestrianDriven += elapsed;
            if (autoPedestrianDriven < AutoPedestrianDrivingSeconds) return;
            int before = PedestrianScenarioActions.SpawnSerial;
            var message = PedestrianScenarioActions.SpawnAhead(chosen);
            if (PedestrianScenarioActions.SpawnSerial == before && PedestrianScenarioActions.IsBusy?.Invoke() != true)
                return; // not placed and not pending (e.g. asset missing): try again on a later frame
            autoPedestrianSerial = before;
            Debug.Log("CAMPUS_PEDESTRIAN_AUTO vehicle=" + chosen.OperatorVehicleId + " message=" + message);
        }

        private Toggle[] CreateWeatherChoices(RectTransform groupRoot)
        {
            var group = groupRoot.gameObject.AddComponent<ToggleGroup>();
            group.allowSwitchOff = false;
            var toggles = new Toggle[WeatherKeys.Length];
            for (int i = 0; i < WeatherKeys.Length; i++)
            {
                int index = i;
                var rect = FixtureUiFactory.Rect(groupRoot, "Weather " + WeatherKeys[i],
                    new Vector2(i / 4f, 0), new Vector2((i + 1f) / 4, 1),
                    new Vector2(2, 0), new Vector2(-2, 0));
                var background = Surface(rect, FixtureUiPalette.Canvas); background.raycastTarget = true;
                var iconRect = Top(rect, "Icon", 2, 20, 14, 14);
                var icon = iconRect.gameObject.AddComponent<OperatorWeatherIcon>();
                icon.Weather = WeatherKeys[i]; icon.raycastTarget = false;
                var label = TextAt(Bottom(rect, "Caption", 1, 14, 0, 0), WeatherLabels[i], 10, true);
                label.alignment = TextAnchor.MiddleCenter;
                var toggle = rect.gameObject.AddComponent<Toggle>();
                toggle.SetIsOnWithoutNotify(false);
                toggle.group = group; toggle.targetGraphic = background;
                toggle.transition = Selectable.Transition.None;
                toggle.onValueChanged.AddListener(on => {
                    if (!on) return;
                    PhysicalLidarSource.ApplyEnvironment?.Invoke(WeatherKeys[index], WeatherRoads[index]);
                    StartCoroutine(PostEnvironment("{\"weather\":\"" + WeatherKeys[index] +
                        "\",\"road_condition\":\"" + WeatherRoads[index] + "\"}"));
                    RefreshEnvironmentControls();
                });
                toggles[i] = toggle;
            }
            return toggles;
        }

        private void RefreshEnvironmentControls()
        {
            if (pedestrianSpawnButton != null)
            {
                bool following = OperatorControls != null && OperatorControls.IsFollowing &&
                    OperatorControls.SelectedVehicle != null;
                // Stays in the control panel; disabled rather than hidden until a vehicle is followed.
                pedestrianSpawnButton.interactable = following && PedestrianScenarioActions.SpawnAhead != null;
                if (pedestrianHint != null)
                    pedestrianHint.text = PedestrianScenarioActions.SpawnAhead == null ? "보행자 기능을 불러오지 못했습니다" :
                        !following ? "차량을 선택해 추적하면 보행자를 등장시킬 수 있습니다" :
                        PedestrianScenarioActions.ReadStatus?.Invoke() ?? "";
            }
            if (clockLabel != null) clockLabel.text = PhysicalLidarSource.ReadClock?.Invoke() ?? "—";
            RefreshClockDropdown();
            if (clockScaleBadge != null)
            {
                float shown = PhysicalLidarSource.ReadClockScale?.Invoke() ?? 1f;
                clockScaleBadge.gameObject.SetActive(shown > 1f);
                clockScaleText.text = "×" + shown.ToString("0");
            }
            if (speedToggles != null)
            {
                float scale = PhysicalLidarSource.ReadClockScale?.Invoke() ?? 1f;
                int active = Mathf.Max(0, Array.IndexOf(SpeedChoices, scale));
                for (int i = 0; i < speedToggles.Length; i++)
                {
                    bool on = i == active;
                    speedToggles[i].SetIsOnWithoutNotify(on);
                    speedToggles[i].interactable = PhysicalLidarSource.ApplyClockScale != null;
                    speedToggles[i].GetComponent<Image>().color = on ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
                    speedToggles[i].GetComponentInChildren<Text>().color = on ? Color.white : FixtureUiPalette.Ink;
                }
            }
            var state = PhysicalLidarSource.ReadEnvironment?.Invoke();
            bool available = state != null && PhysicalLidarSource.ApplyEnvironment != null;
            UpdateEnvironmentChoices(weatherToggles, WeatherKeys, state?.weather, available);
        }

        // Clicking the shown time drops a time-of-day panel below it: hour/minute fields with
        // up/down steps. Clicking the time again or anywhere else folds it. Every change applies
        // at once to COZY's display/crowd-prior clock only; the run clock and vehicles stay as they are.
        private RectTransform clockDropdown, clockBlocker, clockSource, clockScaleBadge;
        private Text clockScaleText;
        private InputField clockHourInput, clockMinuteInput;
        private const int HourStep = 60, MinuteStep = 5;

        private void BuildClockEditor(RectTransform clock)
        {
            var background = clock.GetComponent<Image>();
            background.raycastTarget = true;
            var button = clock.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(ToggleClockDropdown);

            // Full-screen catcher just below the panel: any click outside folds it. Both live at the
            // end of the root canvas (no nested canvases), so they draw above every HUD element.
            clockSource = clock;
            clockBlocker = FixtureUiFactory.Rect(canvasRoot.transform, "Clock Dropdown Blocker",
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var catcher = clockBlocker.gameObject.AddComponent<Image>();
            catcher.color = Color.clear;
            clockBlocker.gameObject.AddComponent<Button>().onClick.AddListener(CloseClockDropdown);
            clockBlocker.gameObject.SetActive(false);

            // Placed under the clock's bottom edge each time it opens.
            clockDropdown = FixtureUiFactory.Rect(canvasRoot.transform, "Clock Dropdown", new Vector2(.5f, .5f),
                new Vector2(.5f, .5f), Vector2.zero, Vector2.zero);
            clockDropdown.pivot = new Vector2(0, 1);
            var surface = Surface(clockDropdown, Color.white); surface.raycastTarget = true;
            var shadow = clockDropdown.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.06f, .14f, .25f, .18f); shadow.effectDistance = new Vector2(0, -3);
            TextAt(Top(clockDropdown, "Caption", 6, 18, 12, 12), "시각 조정", 11).color = FixtureUiPalette.Muted;
            var columns = Top(clockDropdown, "Columns", 28, 104, 10, 10);
            clockHourInput = BuildClockSpinner(columns, "Hour", 0, .44f, HourStep, 23);
            FixtureUiFactory.Text(FixtureUiFactory.Rect(columns, "Colon", new Vector2(.44f, 0),
                new Vector2(.56f, 1), Vector2.zero, Vector2.zero), "Label", ":", 18, FixtureUiPalette.Ink,
                TextAnchor.MiddleCenter, FontStyle.Bold);
            clockMinuteInput = BuildClockSpinner(columns, "Minute", .56f, 1, MinuteStep, 59);
            // Time speed lives with the clock it changes: 1x is real time.
            Surface(Top(clockDropdown, "Speed Divider", 142, 1, 10, 10), FixtureUiPalette.Line, false);
            var speedRow = Top(clockDropdown, "Time Speed", 150, 30, 10, 10);
            TextAt(FixtureUiFactory.Rect(speedRow, "Title", Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(34, 0)), "배속", 12, true);
            speedToggles = CreateSpeedChoices(FixtureUiFactory.Rect(speedRow, "Choices", Vector2.zero, Vector2.one, new Vector2(38, 0), Vector2.zero));
            clockDropdown.gameObject.SetActive(false);
        }

        private InputField BuildClockSpinner(RectTransform columns, string name, float from, float to, int step, int max)
        {
            var column = FixtureUiFactory.Rect(columns, name, new Vector2(from, 0), new Vector2(to, 1), Vector2.zero, Vector2.zero);
            UiButton(FixtureUiFactory.Rect(column, "Up", new Vector2(0, 1), Vector2.one, new Vector2(0, -28), Vector2.zero),
                "▲", () => StepClock(step));
            UiButton(FixtureUiFactory.Rect(column, "Down", Vector2.zero, new Vector2(1, 0), Vector2.zero, new Vector2(0, 28)),
                "▼", () => StepClock(-step));
            var field = DefaultControls.CreateInputField(new DefaultControls.Resources());
            field.name = name + " Input"; field.transform.SetParent(column, false);
            var rect = (RectTransform)field.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(0, 32); rect.offsetMax = new Vector2(0, -32);
            var input = field.GetComponent<InputField>();
            // Visible box on the white panel, matching the other HUD controls.
            var box = field.GetComponent<Image>();
            box.sprite = FixtureUiFactory.RoundedSprite(); box.type = Image.Type.Sliced;
            box.color = FixtureUiPalette.Canvas;
            var colors = input.colors;
            colors.normalColor = Color.white; colors.highlightedColor = new Color(.92f, .95f, 1);
            colors.selectedColor = new Color(.86f, .92f, 1); colors.pressedColor = colors.selectedColor;
            input.colors = colors;
            // The default text rect keeps ~13px of padding; fill the box so the digits are not clipped.
            var digits = input.textComponent;
            digits.rectTransform.offsetMin = new Vector2(4, 0); digits.rectTransform.offsetMax = new Vector2(-4, 0);
            digits.font = FixtureUiFactory.Font;
            digits.fontSize = 20;
            digits.fontStyle = FontStyle.Bold;
            digits.color = FixtureUiPalette.Ink;
            digits.alignment = TextAnchor.MiddleCenter;
            digits.horizontalOverflow = HorizontalWrapMode.Overflow;
            digits.verticalOverflow = VerticalWrapMode.Overflow;
            ((Text)input.placeholder).text = "";
            input.characterLimit = 2;
            input.contentType = InputField.ContentType.IntegerNumber;
            input.onEndEdit.AddListener(value => {
                if (input.wasCanceled) { RefreshClockDropdown(true); return; }
                if (!int.TryParse(value, out int number) || number < 0 || number > max)
                    ShowControlFeedback(max == 23 ? "시는 0~23으로 입력하세요" : "분은 0~59로 입력하세요");
                else if (ReadClockMinutes(out int hour, out int minute))
                    ApplyClockMinutes(max == 23 ? number * 60 + minute : hour * 60 + number);
                RefreshClockDropdown(true);
            });
            return input;
        }

        private void ToggleClockDropdown()
        {
            if (clockDropdown == null) return;
            if (clockDropdown.gameObject.activeSelf) { CloseClockDropdown(); return; }
            var root = (RectTransform)canvasRoot.transform;
            var corners = new Vector3[4];
            clockSource.GetWorldCorners(corners); // 0 bottom-left, 3 bottom-right
            Vector2 left = root.InverseTransformPoint(corners[0]), right = root.InverseTransformPoint(corners[3]);
            clockDropdown.sizeDelta = new Vector2(Mathf.Max(176, right.x - left.x), 190);
            clockDropdown.anchoredPosition = left + new Vector2(0, -6);
            clockBlocker.gameObject.SetActive(true);
            clockBlocker.SetAsLastSibling();
            clockDropdown.gameObject.SetActive(true);
            clockDropdown.SetAsLastSibling();
            RefreshClockDropdown(true);
            Debug.Log("CAMPUS_CLOCK_DROPDOWN open cozy=" + (PhysicalLidarSource.ApplyClockTime != null) +
                " clock=" + (PhysicalLidarSource.ReadClock?.Invoke() ?? "none"));
        }

        private void CloseClockDropdown()
        {
            if (clockDropdown == null) return;
            clockDropdown.gameObject.SetActive(false);
            clockBlocker.gameObject.SetActive(false);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private void StepClock(int minutes)
        {
            if (ReadClockMinutes(out int hour, out int minute)) ApplyClockMinutes(hour * 60 + minute + minutes);
            RefreshClockDropdown(true);
        }

        private void ApplyClockMinutes(int total)
        {
            total = ((total % 1440) + 1440) % 1440;
            if (PhysicalLidarSource.ApplyClockTime == null || !PhysicalLidarSource.ApplyClockTime(total / 60, total % 60))
                ShowControlFeedback("COZY 시간을 찾지 못해 시각을 바꾸지 못했습니다", OperatorAlertLevel.Error);
            else StartCoroutine(PostEnvironment($"{{\"time_of_day\":\"{total / 60:00}:{total % 60:00}\"}}"));
            RefreshEnvironmentControls();
        }

        private static bool ReadClockMinutes(out int hour, out int minute)
        {
            hour = minute = 0;
            string value = PhysicalLidarSource.ReadClock?.Invoke();
            int colon = value?.IndexOf(':') ?? -1;
            return colon > 0 && int.TryParse(value.Substring(0, colon), out hour) &&
                int.TryParse(value.Substring(colon + 1), out minute);
        }

        // Follows the running clock, except in a field that is being typed in.
        private void RefreshClockDropdown(bool force = false)
        {
            if (clockDropdown == null || !clockDropdown.gameObject.activeSelf || !ReadClockMinutes(out int hour, out int minute)) return;
            if (force || !clockHourInput.isFocused) clockHourInput.text = hour.ToString("00");
            if (force || !clockMinuteInput.isFocused) clockMinuteInput.text = minute.ToString("00");
        }

        // Same white outlined speed text for the single follow view and every fleet pane.
        private static Text SpeedReadout(RectTransform panel)
        {
            var speed = TextAt(Top(panel, "Speed", 0, 44, 12, 12), "", 20, true);
            speed.color = Color.white;
            var outline = speed.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, .85f);
            outline.effectDistance = new Vector2(1, -1);
            var shadow = speed.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .35f);
            shadow.effectDistance = new Vector2(2, -2);
            return speed;
        }

        private static string SpeedText(IOperatorVehicle vehicle)
        {
            var body = vehicle?.VehicleBody;
            return (body != null ? (body.linearVelocity.magnitude * 3.6f).ToString("0") : "—") + " km/h";
        }

        // Follow-view minimap: the overview camera renders to a texture shown in a rounded frame
        // (a camera viewport itself cannot have rounded corners). Drawn under routes and pins.
        private RectTransform overviewInset;
        private RawImage overviewInsetImage;

        private void BuildOverviewInset()
        {
            overviewInset = FixtureUiFactory.Rect(desktopMap, "Overview Inset", Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            var border = overviewInset.gameObject.AddComponent<Image>();
            border.sprite = FixtureUiFactory.RoundedSprite(); border.type = Image.Type.Sliced;
            border.pixelsPerUnitMultiplier = .6f;   // larger corner radius
            border.color = Color.white; border.raycastTarget = false;
            var shadow = overviewInset.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.06f, .14f, .25f, .25f); shadow.effectDistance = new Vector2(0, -3);
            var clip = FixtureUiFactory.Rect(overviewInset, "Rounded Clip", Vector2.zero, Vector2.one, new Vector2(2, 2), new Vector2(-2, -2));
            var shape = clip.gameObject.AddComponent<Image>();
            shape.sprite = FixtureUiFactory.RoundedSprite(); shape.type = Image.Type.Sliced;
            shape.pixelsPerUnitMultiplier = .66f; shape.raycastTarget = false;
            clip.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            overviewInsetImage = FixtureUiFactory.Rect(clip, "Overview", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)
                .gameObject.AddComponent<RawImage>();
            overviewInsetImage.raycastTarget = false;
            overviewInset.SetAsFirstSibling();
            overviewInset.gameObject.SetActive(false);
        }

        // Top-right edge of the live map. The switch only changes which cameras draw the map area.
        private Text overviewCaption;

        private void BuildViewModeSwitch()
        {
            fleetLayer = FixtureUiFactory.Rect(desktopMap, "Fleet Views", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            fleetDividers = new RectTransform[3];
            fleetBadges = new RectTransform[3];
            fleetBadgeLabels = new Text[3];
            fleetSpeedPanels = new RectTransform[3];
            fleetSpeeds = new Text[3];
            var paper = FixtureUiPalette.Canvas; paper.a = 1;
            for (int i = 0; i < fleetDividers.Length; i++)
            {
                // Opaque seams: hide sub-pixel gaps between neighbouring camera rects.
                fleetDividers[i] = FixtureUiFactory.Rect(fleetLayer, "Divider " + (i + 1), Vector2.zero, Vector2.up,
                    new Vector2(-2, 0), new Vector2(2, 0));
                Surface(fleetDividers[i], paper, false);
            }
            for (int i = 0; i < fleetBadges.Length; i++)
            {
                int index = i;
                fleetBadges[i] = FixtureUiFactory.Rect(fleetLayer, "Vehicle Badge " + (i + 1), Vector2.up, Vector2.up,
                    new Vector2(10, -38), new Vector2(186, -10));
                var surface = Surface(fleetBadges[i], VehicleColors[i]); surface.raycastTarget = true;
                var shadow = fleetBadges[i].gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(.06f, .14f, .25f, .16f); shadow.effectDistance = new Vector2(0, -2);
                fleetBadgeLabels[i] = FixtureUiFactory.Text(fleetBadges[i], "Name", "", 12, Color.white,
                    TextAnchor.MiddleCenter, FontStyle.Bold);
                fleetBadgeLabels[i].supportRichText = false;
                var button = fleetBadges[i].gameObject.AddComponent<Button>(); button.targetGraphic = surface;
                button.onClick.AddListener(() => {
                    var vehicle = OperatorControls?.FleetPaneVehicle(index);
                    if (vehicle != null) FocusVehicle(vehicle.OperatorVehicleId);
                });
                // Bottom-left of each pane, placed exactly like the single follow view readout.
                fleetSpeedPanels[i] = FixtureUiFactory.Rect(fleetLayer, "Vehicle Speed " + (i + 1), Vector2.zero, Vector2.zero,
                    new Vector2(12, 12), new Vector2(202, 56));
                fleetSpeeds[i] = SpeedReadout(fleetSpeedPanels[i]);
                fleetSpeeds[i].raycastTarget = false;
            }
            fleetLayer.gameObject.SetActive(false);
            var captionRect = FixtureUiFactory.Rect(desktopMap, "Overview caption", Vector2.up, Vector2.up,
                new Vector2(12, -30), new Vector2(190, -8));
            Surface(captionRect, new Color(1, 1, 1, .9f));
            overviewCaption = FixtureUiFactory.Text(captionRect, "Label", "전체 지도", 12,
                FixtureUiPalette.Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
            captionRect.gameObject.SetActive(false);

            // Bottom-right, horizontal: [■] 기본 single view, [▦] 전체 one view per vehicle.
            var holder = FixtureUiFactory.Rect(desktopMap, "View Mode", new Vector2(1, 0), new Vector2(1, 0),
                new Vector2(-8 - ViewModeSwitchSize.x, 8), new Vector2(-8, 8 + ViewModeSwitchSize.y));
            var background = Surface(holder, Color.white); background.raycastTarget = true;
            var holderShadow = holder.gameObject.AddComponent<Shadow>();
            holderShadow.effectColor = new Color(.06f, .14f, .25f, .16f); holderShadow.effectDistance = new Vector2(0, -2);
            string[] names = { "기본", "전체" };
            viewModeSurfaces = new Image[2];
            viewModeIcons = new ViewModeIcon[2];
            for (int i = 0; i < 2; i++)
            {
                bool fleet = i == 1;
                var rect = FixtureUiFactory.Rect(holder, "View Mode " + names[i], Vector2.zero, Vector2.up,
                    new Vector2(4 + i * 34, 4), new Vector2(34 + i * 34, -4));
                var button = UiButton(rect, "", () => SetFleetView(fleet));
                viewModeSurfaces[i] = button.GetComponent<Image>();
                // The label stays as the accessible name; the icon carries the meaning visually.
                var caption = button.GetComponentInChildren<Text>();
                caption.text = names[i]; caption.enabled = false;
                var icon = FixtureUiFactory.Rect(button.transform, "Icon", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero)
                    .gameObject.AddComponent<ViewModeIcon>();
                icon.Fleet = fleet; icon.raycastTarget = false;
                viewModeIcons[i] = icon;
            }
            RefreshFleetView();
        }

        /// <summary>
        /// Selected card inverts: vehicle color fills the card and all text turns white.
        /// The "선택됨" text prefix stays so the state is not carried by color alone.
        /// </summary>
        private void ApplyFleetCardPalette(int i, bool selected, bool lowBattery)
        {
            var soft = new Color(1, 1, 1, .82f);
            var alert = new Color(.8f, .15f, .12f);
            if (fleetSurfaces != null && i < fleetSurfaces.Length) fleetSurfaces[i].color = selected ? VehicleColors[i] : Color.white;
            if (fleetIdLabels != null && i < fleetIdLabels.Length && fleetIdLabels[i] != null)
                fleetIdLabels[i].color = selected ? Color.white : VehicleColors[i];
            fleetCards[i].color = selected ? Color.white : FixtureUiPalette.Ink;
            if (fleetDetails != null && i < fleetDetails.Length)
                fleetDetails[i].color = selected ? (lowBattery ? new Color(1, .86f, .55f) : soft) : (lowBattery ? alert : FixtureUiPalette.Muted);
            if (fleetRoutes != null && i < fleetRoutes.Length) fleetRoutes[i].color = selected ? Color.white : FixtureUiPalette.Ink;
            if (batteryLabels != null && i < batteryLabels.Length && batteryLabels[i] != null)
                batteryLabels[i].color = selected ? Color.white : FixtureUiPalette.Ink;
            if (fleetBatteryTracks != null && i < fleetBatteryTracks.Length && fleetBatteryTracks[i] != null)
                fleetBatteryTracks[i].color = selected ? new Color(1, 1, 1, .3f) : BatteryTrackColor;
            var battery = batteryIndicators != null && i < batteryIndicators.Length ? batteryIndicators[i] : null;
            if (battery != null && battery.fillRect != null && battery.fillRect.TryGetComponent<Image>(out var fill))
                fill.color = lowBattery ? FixtureUiPalette.Amber : selected ? Color.white : FixtureUiPalette.Green;
        }

        /// <summary>Selects and follows a vehicle, leaving the 4-pane fleet view first when it is open.</summary>
        private void FocusVehicle(string id)
        {
            if (OperatorControls == null) return;
            if (OperatorControls.FleetView) SetFleetView(false);
            OperatorControls.SelectVehicle(id);
            RefreshFleetView();
        }

        private void SetFleetView(bool fleet)
        {
            if (OperatorControls == null) return;
            OperatorControls.SetFleetView(fleet);
            RefreshFleetView();
        }

        private void RefreshFleetView()
        {
            if (viewModeSurfaces == null || viewModeSurfaces.Length < 2 || fleetLayer == null) return;
            bool fleet = OperatorControls != null && OperatorControls.FleetView;
            for (int i = 0; i < viewModeSurfaces.Length; i++)
            {
                bool on = (i == 1) == fleet;
                viewModeSurfaces[i].color = on ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
                viewModeIcons[i].color = on ? Color.white : FixtureUiPalette.Ink;
            }
            if (fleetLayer.gameObject.activeSelf != fleet) fleetLayer.gameObject.SetActive(fleet);
            if (overviewCaption != null)
            {
                bool following = OperatorControls != null && OperatorControls.IsFollowing;
                overviewCaption.transform.parent.gameObject.SetActive(fleet || following);
                overviewCaption.text = fleet ? "전체 지도 · 차량 위치" :
                    (OperatorControls?.SelectedVehicle?.OperatorVehicleId ?? "") + " · 현재 위치";
            }
            if (!fleet) return;
            int count = OperatorControls.FleetPaneCount;
            for (int i = 0; i < fleetBadges.Length; i++)
            {
                var vehicle = i < count ? OperatorControls.FleetPaneVehicle(i) : null;
                fleetBadges[i].gameObject.SetActive(vehicle != null);
                fleetDividers[i].gameObject.SetActive(vehicle != null);
                fleetSpeedPanels[i].gameObject.SetActive(vehicle != null);
                if (vehicle == null) continue;
                var corner = new Vector2((float)(i + 1) / (count + 1), 1);
                fleetBadges[i].anchorMin = fleetBadges[i].anchorMax = corner;
                fleetSpeedPanels[i].anchorMin = fleetSpeedPanels[i].anchorMax = new Vector2(corner.x, 0);
                {
                    fleetDividers[i].anchorMin = new Vector2(corner.x, 0);
                    fleetDividers[i].anchorMax = corner;
                }
                string id = vehicle.OperatorVehicleId;
                int color = id == "V01" ? 0 : id == "V02" ? 1 : id == "V03" ? 2 : i % 3;
                fleetBadges[i].GetComponent<Image>().color = VehicleColors[color];
                var pin = mapPins.Find(p => p.vehicleId == id);
                bool present = !(vehicle is Component component && component == null) && vehicle.VehicleTransform != null;
                string caption = pin?.caption != null ? pin.caption.text : id;
                fleetBadgeLabels[i].text = present ? caption : caption + " · 차량 없음";
                fleetSpeeds[i].text = present ? SpeedText(vehicle) : "";
            }
        }

        private void RefreshVehicleReadout()
        {
            if (selectedSpeed == null) return;
            var vehicle = OperatorControls?.SelectedVehicle;
            bool visible = vehicle != null && OperatorControls.IsFollowing && !OperatorControls.FleetView;
            selectedSpeed.transform.parent.parent.gameObject.SetActive(visible);
            if (!visible) return;
            selectedSpeed.text = SpeedText(vehicle);
        }

        private void RefreshQueue(CampusServerMap.SharedState state, bool online)
        {
            if (queueDetails == null) return;
            var orders = online ? state?.queue : null;
            if (queue != null) queue.text = !online ? "연결 대기" : orders == null || orders.Length == 0 ? "대기 없음" : $"대기 요청 {orders.Length}건";
            var lines = new StringBuilder();
            if (!online) lines.Append("서버 연결 후 대기 요청을 표시합니다");
            else if (orders == null || orders.Length == 0) lines.Append("현재 대기 중인 요청이 없습니다");
            else for (int i = 0; i < orders.Length; i++)
            {
                var order = orders[i];
                if (order == null) continue;
                lines.Append(i + 1).Append(". ").Append(LandmarkName(order.pickup_landmark_id)).Append(" → ")
                    .Append(LandmarkName(order.dropoff_landmark_id)).Append(" · ").Append(order.id).Append('\n');
            }
            string details = lines.ToString().TrimEnd('\n');
            if (queueDetails.text != details)
            {
                queueDetails.text = details;
                queueContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                    Mathf.Max(queueViewport.rect.height, queueDetails.preferredHeight));
            }
        }

        private static void UpdateEnvironmentChoices(Toggle[] toggles, string[] keys, string selected, bool available)
        {
            if (toggles == null) return;
            // Set the active choice first so group notification cannot clear it later.
            int active = Array.IndexOf(keys, selected);
            if (active >= 0) toggles[active].SetIsOnWithoutNotify(true);
            for (int i = 0; i < toggles.Length; i++)
            {
                bool on = i == active;
                toggles[i].SetIsOnWithoutNotify(on);
                toggles[i].interactable = available;
                toggles[i].GetComponent<Image>().color = on ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
                toggles[i].GetComponentInChildren<Text>().color = on ? Color.white : FixtureUiPalette.Muted;
                toggles[i].GetComponentInChildren<OperatorWeatherIcon>().color = on ? Color.white : FixtureUiPalette.Muted;
            }
        }

        private static void CreateTab(RectTransform rect, string title, ToggleGroup group, RectTransform panel, bool initial)
        {
            var background = Surface(rect, FixtureUiPalette.Canvas); background.raycastTarget = true;
            var label = TextAt(rect, title, 13, true); label.alignment = TextAnchor.MiddleCenter;
            var toggle = rect.gameObject.AddComponent<Toggle>();
            toggle.SetIsOnWithoutNotify(false);
            toggle.group = group; toggle.targetGraphic = background;
            toggle.transition = Selectable.Transition.None;
            toggle.onValueChanged.AddListener(on => {
                panel.gameObject.SetActive(on);
                background.color = on ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
                label.color = on ? Color.white : FixtureUiPalette.Muted;
            });
            toggle.isOn = initial;
            toggle.onValueChanged.Invoke(initial);
        }

        private static void StyleDropdown(Dropdown dropdown, float height)
        {
            var background = dropdown.GetComponent<Image>();
            background.sprite = FixtureUiFactory.RoundedSprite(); background.type = Image.Type.Sliced;
            background.color = FixtureUiPalette.Canvas;
            var colors = dropdown.colors;
            colors.highlightedColor = new Color(.90f, .94f, 1);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = new Color(.80f, .87f, 1);
            dropdown.colors = colors;
            foreach (var text in dropdown.GetComponentsInChildren<Text>(true))
            { text.font = FixtureUiFactory.Font; text.fontSize = 13; text.color = FixtureUiPalette.Ink; text.raycastTarget = false; }
            dropdown.captionText.rectTransform.offsetMin = new Vector2(12, 4);
            dropdown.captionText.rectTransform.offsetMax = new Vector2(-32, -4);
            var arrow = dropdown.transform.Find("Arrow");
            arrow.GetComponent<Image>().enabled = false;
            FixtureUiFactory.Text(arrow, "Chevron", "▾", 18, FixtureUiPalette.Muted, TextAnchor.MiddleCenter);
            dropdown.template.sizeDelta = new Vector2(0, height);
            var popup = dropdown.template.GetComponent<Image>();
            popup.sprite = FixtureUiFactory.RoundedSprite(); popup.type = Image.Type.Sliced; popup.color = Color.white;
            var shadow = dropdown.template.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.06f, .14f, .25f, .18f); shadow.effectDistance = new Vector2(0, -3);
            var item = dropdown.itemText.GetComponentInParent<Toggle>(true);
            var itemBackground = item.targetGraphic as Image;
            if (itemBackground != null)
            { itemBackground.sprite = FixtureUiFactory.RoundedSprite(); itemBackground.type = Image.Type.Sliced; itemBackground.color = Color.white; }
            var itemColors = item.colors;
            itemColors.normalColor = Color.white;
            itemColors.highlightedColor = new Color(.91f, .95f, 1);
            itemColors.selectedColor = itemColors.highlightedColor;
            itemColors.pressedColor = new Color(.82f, .90f, 1);
            item.colors = itemColors;
            if (item.graphic != null)
            {
                var old = item.graphic; old.enabled = false;
                item.graphic = FixtureUiFactory.Text(old.transform, "Selected", "✓", 14, FixtureUiPalette.Blue, TextAnchor.MiddleCenter);
            }
            var itemRect = (RectTransform)item.transform;
            itemRect.sizeDelta = new Vector2(itemRect.sizeDelta.x, 36);
            var content = (RectTransform)itemRect.parent;
            content.sizeDelta = new Vector2(content.sizeDelta.x, 40);
            var scrollbar = dropdown.template.GetComponentInChildren<Scrollbar>(true);
            if (scrollbar != null)
            {
                var track = scrollbar.GetComponent<Image>(); track.color = FixtureUiPalette.Canvas;
                var handle = scrollbar.targetGraphic as Image;
                if (handle != null) { handle.sprite = FixtureUiFactory.RoundedSprite(); handle.type = Image.Type.Sliced; handle.color = new Color(.70f, .76f, .84f); }
            }
        }

        private void RefreshOperationLog(CampusServerMap.SharedState state)
        {
            if (operationLog == null) return;
            bool changed = false;
            if (logRun != state.run_id)
            { logRun = state.run_id; observedStates.Clear(); logLines.Clear(); changed = true; }
            if (state.vehicles != null) foreach (var vehicle in state.vehicles)
                changed |= ObserveLog("vehicle:" + vehicle.id, vehicle.phase + "|" + vehicle.destination,
                    VehicleLogMessage(vehicle), state.time_s);
            if (state.requests != null) foreach (var request in state.requests)
                changed |= ObserveLog("request:" + request.id, request.status + "|" + request.vehicle_id,
                    RequestLogMessage(request), state.time_s);
            if (!changed) return;
            operationLog.text = string.Join("\n", logLines);
            ((RectTransform)operationLog.transform.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(logViewport != null ? logViewport.rect.height : 0, operationLog.preferredHeight + 8));
        }

        private string VehicleLogMessage(CampusServerMap.Vehicle vehicle)
        {
            string destination = string.IsNullOrEmpty(vehicle.destination) ? "목적지" : LandmarkName(vehicle.destination);
            string description = vehicle.phase switch
            {
                "READY" => "배차 대기",
                "TO_PICKUP" => $"픽업 {destination} 방면 이동",
                "PICKUP_SERVICE" => "출발지 탑승/적재",
                "TO_DROPOFF" => $"{destination} 방면 운송",
                "DROPOFF_SERVICE" => "도착지 하차/하역",
                "RETURN_PENDING" => "복귀 준비",
                "RETURNING" => (string.IsNullOrEmpty(vehicle.home_name) ? "차고지" : vehicle.home_name) + " 방면 복귀",
                "TO_CHARGER" => "충전소 이동",
                "CHARGING" => "배터리 충전",
                "MANEUVER" => "방향 전환",
                "OUT_OF_SERVICE" => "운행 중단",
                _ => "운행 상태 변경"
            };
            return vehicle.id + " " + description;
        }

        private string RequestLogMessage(CampusServerMap.TransportRequest request)
        {
            string vehicle = string.IsNullOrEmpty(request.vehicle_id) ? "차량" : request.vehicle_id + " 차량";
            string description = request.status switch
            {
                "CREATED" => "요청 접수",
                "VALIDATED" => "운송 조건 확인",
                "QUEUED" => "배차 대기",
                "ASSIGNED" => vehicle + " 배정",
                "PICKUP_SERVICE" => "출발지 탑승/적재",
                "IN_TRANSIT" => "목적지 이동",
                "DROPOFF_SERVICE" => "도착지 하차/하역",
                "COMPLETED" => "운송 완료",
                "REJECTED" => "요청 거절",
                "CANCELLED" => "요청 취소",
                "EXPIRED" => "요청 기한 만료",
                "FAILED" => "운송 실패 운영자 확인 필요",
                _ => "요청 상태 변경"
            };
            return $"요청 {request.id} {LandmarkName(request.pickup_landmark_id)} → {LandmarkName(request.dropoff_landmark_id)}\n{description}";
        }

        private bool ObserveLog(string key, string value, string message, double time)
        {
            if (observedStates.TryGetValue(key, out var previous) && previous == value) return false;
            observedStates[key] = value;
            logLines.Insert(0, $"[{TimeSpan.FromSeconds(Math.Max(0, time)):hh\\:mm\\:ss}] {message}");
            if (logLines.Count > 100) logLines.RemoveAt(logLines.Count - 1);
            return true;
        }

        private void BuildRequestForm(RectTransform form)
        {
            Surface(form, Color.white);
            // Compact rows so the card fits SidebarCardHeight and leaves room for the control panel.
            TextAt(Top(form, "Heading", 12, 22, 16, 16), "새 운송 요청", 14, true);
            TextAt(Top(form, "Pickup Label", 42, 18, 16, 16), "출발 거점", 12).color = FixtureUiPalette.Muted;
            CreateStopDropdown(Top(form, "Pickup", 62, 36, 16, 16), "Request Pickup", "출발지 선택", 0, 0, 1, 1, stop => pickup = stop);
            TextAt(Top(form, "Dropoff Label", 106, 18, 16, 16), "도착 거점", 12).color = FixtureUiPalette.Muted;
            CreateStopDropdown(Top(form, "Dropoff", 126, 36, 16, 16), "Request Dropoff", "도착지 선택", 0, 0, 1, 1, stop => dropoff = stop);
            var row = Top(form, "Service and Load", 172, 34, 16, 16);
            var service = FixtureUiFactory.Rect(row, "Service", Vector2.zero, new Vector2(.5f, 1), Vector2.zero, new Vector2(-4, 0));
            requestService = UiButton(service, "승객 이동", () => {
                if (submitting || pendingRequestJson != null) return;
                cargoRequest = !cargoRequest; requestAmount = 1; UpdateRequestLoad();
            }).GetComponentInChildren<Text>();
            var minus = FixtureUiFactory.Rect(row, "Less", new Vector2(.5f, 0), new Vector2(.64f, 1), Vector2.zero, Vector2.zero);
            var amount = FixtureUiFactory.Rect(row, "Amount", new Vector2(.64f, 0), new Vector2(.86f, 1), Vector2.zero, Vector2.zero);
            var plus = FixtureUiFactory.Rect(row, "More", new Vector2(.86f, 0), Vector2.one, Vector2.zero, Vector2.zero);
            requestLoad = TextAt(amount, "1명", 12); requestLoad.alignment = TextAnchor.MiddleCenter;
            UiButton(minus, "−", () => ChangeRequestAmount(-1));
            UiButton(plus, "+", () => ChangeRequestAmount(1));
            requestSubmit = UiButton(Top(form, "Submit Request", 216, 38, 16, 16), "요청 접수", () => StartCoroutine(SubmitTransport()), true);
            requestStatus = TextAt(Top(form, "Request Status", 260, 24, 16, 16), "", 12);
            requestStatus.color = FixtureUiPalette.Muted;
        }

        private IEnumerator ChangeDispatch(string policy)
        {
            if(changingDispatch || string.IsNullOrEmpty(map?.RunId)) yield break;
            changingDispatch = true;
            using(var request = new UnityWebRequest(map.serverUrl.TrimEnd('/')+"/v1/demo/control", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new DispatchControl{dispatch=policy})));
                request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) ShowControlFeedback("배차 방식 변경 실패 · 다시 선택하세요", OperatorAlertLevel.Error);
                else ShowControlFeedback("배차 방식: " + (policy == "fifo" ? "FIFO" : "Greedy"), OperatorAlertLevel.Success);
            }
            changingDispatch = false;
        }

        private IEnumerator ChangePlanner(string planner)
        {
            if (changingPlanner || string.IsNullOrEmpty(map?.RunId)) yield break;
            changingPlanner = true;
            using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/control", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new PlannerControl { planner = planner })));
                request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) ShowControlFeedback("경로 탐색 변경 실패 · 다시 선택하세요", OperatorAlertLevel.Error);
                else ShowControlFeedback("경로 탐색: " + (planner == "astar" ? "A*" : "Dijkstra"), OperatorAlertLevel.Success);
            }
            changingPlanner = false;
        }

        // Shared environment (AGENTS §11): the server owns time of day, its speed and weather;
        // PC and mobile COZY follow it. Display/crowd-prior clock only, never the run clock.
        private int environmentHoldRevision = -1;
        private int environmentPosts;

        private IEnumerator PostEnvironment(string json)
        {
            if (map == null || string.IsNullOrEmpty(map.serverUrl)) yield break;
            environmentPosts++;
            try
            {
                using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/environment", "POST"))
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                    request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                    request.SetRequestHeader("Content-Type", "application/json");
                    yield return request.SendWebRequest();
                    if (request.result != UnityWebRequest.Result.Success)
                        ShowControlFeedback("서버 시각/날씨 공유 실패 · 다시 선택하세요", OperatorAlertLevel.Error);
                    else
                    {
                        var applied = JsonUtility.FromJson<CampusServerMap.EnvironmentState>(request.downloadHandler.text);
                        if (applied != null) environmentHoldRevision = Mathf.Max(environmentHoldRevision, applied.revision);
                    }
                }
            }
            finally { environmentPosts--; }
        }

        private void FollowServerEnvironment(CampusServerMap.EnvironmentState environment, bool online)
        {
            // Wait for our own change to come back so an older snapshot does not undo it.
            if (!online || environment == null || string.IsNullOrEmpty(environment.weather) ||
                environmentPosts > 0 || environment.revision < environmentHoldRevision) return;
            float scale = PhysicalLidarSource.ReadClockScale?.Invoke() ?? 1f;
            if (!Mathf.Approximately(scale, environment.scale))
                PhysicalLidarSource.ApplyClockScale?.Invoke(environment.scale);
            float shown = PhysicalLidarSource.ReadClockSeconds?.Invoke() ?? -1f;
            if (shown >= 0)
            {
                float drift = Mathf.Abs(shown - environment.time_of_day_s);
                drift = Mathf.Min(drift, 86400f - drift);
                // Snapshots arrive every ~0.25-1 s; allow that much clock travel before jumping.
                if (drift > Mathf.Max(20f, environment.scale * 2f))
                    PhysicalLidarSource.ApplyClockSeconds?.Invoke(environment.time_of_day_s);
            }
            var shownEnvironment = PhysicalLidarSource.ReadEnvironment?.Invoke();
            if (shownEnvironment != null && (shownEnvironment.weather != environment.weather ||
                shownEnvironment.road_condition != environment.road_condition))
                PhysicalLidarSource.ApplyEnvironment?.Invoke(environment.weather, environment.road_condition);
        }

        private IEnumerator SyncChargeSpeed(int speed)
        {
            syncingChargeSpeed = true;
            nextChargeSpeedSync = Time.unscaledTime + 1f;
            using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/control", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(
                    new ChargeSpeedControl { charge_speed = speed })));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
            }
            syncingChargeSpeed = false;
        }

        private void ChangeRequestAmount(int delta)
        {
            if (submitting || pendingRequestJson != null) return;
            requestAmount = Mathf.Clamp(requestAmount + delta, 1, cargoRequest ? 100 : 4);
            UpdateRequestLoad();
        }
        private void UpdateRequestLoad()
        {
            requestService.text = cargoRequest ? "물품 배송" : "승객 이동";
            requestLoad.text = requestAmount + (cargoRequest ? "kg" : "명");
        }
        private IEnumerator SubmitTransport()
        {
            if (submitting || map == null || string.IsNullOrEmpty(map.RunId) || !string.IsNullOrEmpty(map.LastError)) yield break;
            if (pendingRequestJson == null)
            {
                if (pickup == null || dropoff == null || string.IsNullOrEmpty(pickup.landmark_id) || string.IsNullOrEmpty(dropoff.landmark_id) || pickup.landmark_id == dropoff.landmark_id)
                { requestStatus.text = "출발과 도착 거점을 다르게 선택하세요"; yield break; }
                pendingRequestRun = map.RunId;
                pendingRequestJson = JsonUtility.ToJson(new TransportOrder { command_id = Guid.NewGuid().ToString("N"),
                    owner_id = mobile ? passengerId : "unity-operator",
                    service_type = cargoRequest ? "CARGO" : "PASSENGER", pickup_landmark_id = pickup.landmark_id,
                    dropoff_landmark_id = dropoff.landmark_id, party_size = cargoRequest ? 0 : requestAmount,
                    cargo_kg = cargoRequest ? requestAmount : 0,
                    service_needs = new TransportNeeds() });
                if (mobile)
                {
                    PlayerPrefs.SetString("InhaMobil.Passenger.Pending", JsonUtility.ToJson(new PendingPassengerRequest { server = map.serverUrl, run = pendingRequestRun, json = pendingRequestJson }));
                    PlayerPrefs.Save();
                }
            }
            submitting = true; submittedRequestId = null; requestStatus.text = "요청 접수 중…";
            using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/requests", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(pendingRequestJson));
                request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("X-Campus-Run-Id", pendingRequestRun);
                yield return request.SendWebRequest();
                if (map.RunId != pendingRequestRun)
                { ClearPendingRequest(); requestStatus.text = "서버 세션이 바뀌었습니다. 요청 상태를 확인하세요"; }
                else if (request.result == UnityWebRequest.Result.Success)
                {
                    TransportAck ack = null;
                    try { ack = JsonUtility.FromJson<TransportAck>(request.downloadHandler.text); } catch (ArgumentException) { }
                    if (ack?.request != null && !string.IsNullOrEmpty(ack.request.id))
                    {
                        submittedRequestId = ack.request.id; ClearPendingRequest();
                        requestStatus.text = TransportStatus(ack.request);
                    }
                    else requestStatus.text = "접수 응답을 확인하지 못했습니다. 같은 요청으로 재시도하세요";
                }
                else if (request.responseCode >= 400 && request.responseCode < 500)
                { ClearPendingRequest(); requestStatus.text = "요청이 거부됐습니다. 거점과 적재 인원을 확인하세요"; }
                else requestStatus.text = "접수를 확인하지 못했어요. 다시 누르면 같은 호출로 확인해요";
            }
            submitting = false;
        }
        private void ClearPendingRequest()
        {
            pendingRequestJson = null;
            if (mobile) { PlayerPrefs.DeleteKey("InhaMobil.Passenger.Pending"); PlayerPrefs.Save(); }
        }

        [Serializable] private sealed class PassengerCancel { public string command_id, owner_id; }
        [Serializable] private sealed class EarlyDropoffPreview
        {
            public string request_id, landmark_id, landmark_name, stop_id;
            public float distance_m, eta_s;
            public bool unchanged;
        }

        private static bool CanCancelStatus(string status) =>
            status == "QUEUED" || status == "ASSIGNED" || status == "PICKUP_SERVICE";

        private static bool CanEarlyDropoff(CampusServerMap.TransportRequest request) =>
            request != null && request.status == "IN_TRANSIT" && !request.early_dropoff;

        private IEnumerator CancelPassengerRequest()
        {
            CloseMobileConfirm();
            if (submitting || submittedRequestId == null || map.LatestState == null || !string.IsNullOrEmpty(map.LastError)) yield break;
            submitting = true;
            string id = submittedRequestId;
            using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/passengers/requests/" + Uri.EscapeDataString(id) + "/cancel", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new PassengerCancel { command_id = "cancel-" + id, owner_id = passengerId })));
                request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    requestStatus.text = "요청 취소됨";
                    alerts?.Show("호출이 취소되었습니다", OperatorAlertLevel.Info, 3.5f);
                }
                else if (request.responseCode == 409)
                {
                    alerts?.Show("운행 단계가 바뀌어 취소할 수 없습니다", OperatorAlertLevel.Warning, 4f);
                    requestStatus.text = "운행 단계가 바뀌어 취소할 수 없어요";
                }
                else
                {
                    alerts?.Show("취소를 확인하지 못했습니다. 다시 시도해 주세요", OperatorAlertLevel.Warning, 4f);
                    requestStatus.text = "취소를 확인하지 못했어요. 호출 상태를 확인해 주세요";
                }
            }
            submitting = false;
        }

        private IEnumerator PreviewEarlyDropoff(string id)
        {
            if (map == null || string.IsNullOrEmpty(id) || !string.IsNullOrEmpty(map.LastError)) yield break;
            string url = map.serverUrl.TrimEnd('/') + "/v1/demo/passengers/requests/" + Uri.EscapeDataString(id) +
                "/early-dropoff?owner_id=" + Uri.EscapeDataString(passengerId);
            using (var request = UnityWebRequest.Get(url))
            {
                request.timeout = 4;
                yield return request.SendWebRequest();
                if (mobileConfirmKind != MobileConfirmKind.EarlyDropoff || mobileConfirmRequestId != id || mobileConfirmBody == null)
                    yield break;
                if (request.result == UnityWebRequest.Result.Success)
                {
                    EarlyDropoffPreview preview = null;
                    try { preview = JsonUtility.FromJson<EarlyDropoffPreview>(request.downloadHandler.text); }
                    catch (ArgumentException) { }
                    if (preview != null && !string.IsNullOrEmpty(preview.landmark_id))
                    {
                        string place = !string.IsNullOrEmpty(preview.landmark_name)
                            ? preview.landmark_name.Replace(" 후보", "")
                            : LandmarkName(preview.landmark_id);
                        string dist = Distance(preview.distance_m);
                        string suffix = string.IsNullOrEmpty(dist) ? "" : $" (약 {dist})";
                        mobileConfirmBody.text = preview.unchanged
                            ? $"현재 목적지인 '{place}' 정류장이 가장 가깝습니다{suffix}.\n그대로 이동해 하차합니다."
                            : $"가장 가까운 '{place}' 정류장{suffix}으로\n목적지를 변경해 안전하게 하차합니다.";
                        yield break;
                    }
                }
                mobileConfirmBody.text = "현재 위치에서 가장 가까운 안전 정류장으로\n목적지를 변경해 하차합니다.";
            }
        }

        private IEnumerator EarlyDropoffPassengerRequest()
        {
            CloseMobileConfirm();
            if (submitting || submittedRequestId == null || map.LatestState == null || !string.IsNullOrEmpty(map.LastError)) yield break;
            submitting = true;
            string id = submittedRequestId;
            using (var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/passengers/requests/" + Uri.EscapeDataString(id) + "/early-dropoff", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new PassengerCancel { command_id = "early-dropoff-" + id, owner_id = passengerId })));
                request.downloadHandler = new DownloadHandlerBuffer(); request.timeout = 5;
                request.SetRequestHeader("Content-Type", "application/json");
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    TransportAck ack = null;
                    try { ack = JsonUtility.FromJson<TransportAck>(request.downloadHandler.text); }
                    catch (ArgumentException) { }
                    string targetId = ack?.request?.dropoff_landmark_id;
                    if (map.LatestState?.requests != null)
                    {
                        var current = Array.Find(map.LatestState.requests, r => r.id == id && r.owner_id == passengerId);
                        if (current != null)
                        {
                            current.early_dropoff = true;
                            if (!string.IsNullOrEmpty(targetId)) current.dropoff_landmark_id = targetId;
                        }
                    }
                    string place = LandmarkName(targetId);
                    alerts?.Show($"가장 가까운 {place} 정류장에서 하차합니다", OperatorAlertLevel.Info, 4.5f);
                }
                else if (request.responseCode == 409)
                {
                    alerts?.Show("지금은 중도 하차할 수 없습니다", OperatorAlertLevel.Warning, 4f);
                }
                else
                {
                    alerts?.Show("중도 하차를 확인하지 못했습니다. 다시 시도해 주세요", OperatorAlertLevel.Warning, 4f);
                }
            }
            submitting = false;
            if (mobile && map?.LatestState != null)
                RefreshMobileSheet(map.LatestState, !string.IsNullOrEmpty(map.RunId) && string.IsNullOrEmpty(map.LastError));
        }

        private void MobilePrimaryAction()
        {
            if (submitting) return;
            var current = map.LatestState?.requests == null ? null : Array.Find(map.LatestState.requests, r => r.id == submittedRequestId && r.owner_id == passengerId);
            if (pendingRequestJson == null && current != null && CanCancelStatus(current.status))
                OpenMobileConfirm(MobileConfirmKind.Cancel, current);
            else if (pendingRequestJson == null && current != null && CanEarlyDropoff(current))
                OpenMobileConfirm(MobileConfirmKind.EarlyDropoff, current);
            else if (pendingRequestJson == null && current != null && IsTerminal(current.status))
            { CloseMobileConfirm(); submittedRequestId = null; lastMobileStatus = null; requestStatus.text = ""; }   // back to a fresh call
            else if (pendingRequestJson != null || current == null)
                StartCoroutine(SubmitTransport());
        }
        private static string TransportStatus(CampusServerMap.TransportRequest request)
        {
            string phase = request.status switch {
                "QUEUED" => "가용 차량 대기", "ASSIGNED" => "출발 거점으로 이동 중", "PICKUP_SERVICE" => "승차·상차 중",
                "IN_TRANSIT" => "목적지로 이동 중", "DROPOFF_SERVICE" => "하차·하역 중", "COMPLETED" => "운송 완료",
                "REJECTED" => "요청 거부", "CANCELLED" => "요청 취소", "FAILED" => "운송 실패", "EXPIRED" => "요청 만료", _ => "요청 접수" };
            return string.IsNullOrEmpty(request.vehicle_id) ? phase : request.vehicle_id + " · " + phase;
        }
        private static bool IsTerminal(string status) => status == "COMPLETED" || status == "REJECTED" || status == "CANCELLED" || status == "FAILED" || status == "EXPIRED";

        private static RectTransform Top(Transform parent, string name, float top, float height, float left, float right) =>
            FixtureUiFactory.Rect(parent, name, new Vector2(0, 1), Vector2.one,
                new Vector2(left, -top - height), new Vector2(-right, -top));
        private static RectTransform Bottom(Transform parent, string name, float bottom, float height, float left, float right) =>
            FixtureUiFactory.Rect(parent, name, Vector2.zero, new Vector2(1, 0),
                new Vector2(left, bottom), new Vector2(-right, bottom + height));
        private static RectTransform RightTop(Transform parent, string name, float top, float width, float height, float right) =>
            FixtureUiFactory.Rect(parent, name, Vector2.one, Vector2.one,
                new Vector2(-right - width, -top - height), new Vector2(-right, -top));
        private static Text TextAt(RectTransform rect, string value, int size, bool bold = false) =>
            FixtureUiFactory.Text(rect, "Label", value, size, FixtureUiPalette.Ink, TextAnchor.MiddleLeft,
                bold ? FontStyle.Bold : FontStyle.Normal);
        private static Button UiButton(RectTransform rect, string value, UnityEngine.Events.UnityAction action, bool primary = false)
        {
            var button = FixtureUiFactory.Button(rect, "Button", value, Color.white, out var text);
            var image = button.GetComponent<Image>();
            image.sprite = FixtureUiFactory.RoundedSprite(); image.type = Image.Type.Sliced;
            image.color = primary ? FixtureUiPalette.Blue : FixtureUiPalette.Canvas;
            var colors = button.colors;
            colors.normalColor = Color.white; colors.highlightedColor = new Color(.9f, .94f, 1);
            colors.selectedColor = colors.highlightedColor; colors.pressedColor = new Color(.8f, .87f, 1);
            colors.disabledColor = new Color(.75f, .78f, .82f, .65f); button.colors = colors;
            text.fontSize = 13; text.color = primary ? Color.white : FixtureUiPalette.Ink;
            button.onClick.AddListener(action);
            return button;
        }
        private static Image Surface(RectTransform rect, Color color, bool roundedCorners = true)
        {
            var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false;
            if (roundedCorners) { image.sprite = FixtureUiFactory.RoundedSprite(); image.type = Image.Type.Sliced; }
            return image;
        }

        private static Sprite batteryCapsule;
        private static Image BatterySurface(RectTransform rect, Color color)
        {
            const int size = 64;
            const float barHeight = 7f;
            if (batteryCapsule == null)
            {
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "Battery capsule",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    float distance = Vector2.Distance(new Vector2(x + .5f, y + .5f), Vector2.one * (size * .5f));
                    texture.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(size * .5f - distance)));
                }
                texture.Apply(false, true);
                batteryCapsule = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f,
                    100, 0, SpriteMeshType.FullRect, Vector4.one * (size * .5f));
            }
            var image = Surface(rect, color, false);
            image.sprite = batteryCapsule;
            image.type = Image.Type.Sliced;
            // Match both end caps to half the bar height; stretch only the middle.
            image.pixelsPerUnitMultiplier = size / barHeight;
            return image;
        }

        private void BuildCrowdLegend(RectTransform legend)
        {
            var caution = FixtureUiFactory.Rect(legend, "Caution Swatch", new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(0, -2), new Vector2(18, 2));
            Surface(caution, CampusCrowdOverlay.CautionColor, false);
            var cautionText = TextAt(FixtureUiFactory.Rect(legend, "Caution Label", new Vector2(0, 0), new Vector2(0, 1), new Vector2(22, 0), new Vector2(66, 0)), "혼잡 주의", 10);
            cautionText.color = FixtureUiPalette.Muted;
            for (int i = 0; i < 3; i++)
            {
                var dash = FixtureUiFactory.Rect(legend, "Avoid Dash " + i, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(72 + i * 7, -2), new Vector2(77 + i * 7, 2));
                Surface(dash, CampusCrowdOverlay.AvoidColor, false);
            }
            var avoidText = TextAt(FixtureUiFactory.Rect(legend, "Avoid Label", new Vector2(0, 0), new Vector2(0, 1), new Vector2(96, 0), new Vector2(140, 0)), "혼잡 회피", 10);
            avoidText.color = FixtureUiPalette.Muted;
        }

        private void ShowControlFeedback(string message, OperatorAlertLevel level = OperatorAlertLevel.Warning)
        {
            alerts?.Show(message, level, level == OperatorAlertLevel.Success ? 3f : 5f);
            RefreshEnvironmentControls();
            if (disconnectButton != null) RefreshDisconnectDemo();
        }

        private Text queue;
        private Text[] statCards;
        private void Zoom(float factor)
        {
            if(OperatorControls!=null) { OperatorControls.Zoom(factor); return; }
        }
        private static void ActionButton(RectTransform root,string name,string value,float x,float y,float right,float top,UnityEngine.Events.UnityAction action)
        {
            var holder=FixtureUiFactory.Rect(root,name+" Bounds",new Vector2(x,y),new Vector2(right,top),Vector2.zero,Vector2.zero);
            var button=FixtureUiFactory.Button(holder,name,value,FixtureUiPalette.Surface,out var label);
            label.color=FixtureUiPalette.Ink; label.fontSize=value.Length>2?12:22;
            button.onClick.AddListener(action);
        }
        private Text[] fleetCards;
        private void CreateStopDropdown(RectTransform root, string name, string placeholder,
            float x, float y, float right, float top, Action<ServerMapAnchor> selected = null)
        {
            var holder = FixtureUiFactory.Rect(root, name + " Bounds", new Vector2(x, y),
                new Vector2(right, top), Vector2.zero, Vector2.zero);
            var control = DefaultControls.CreateDropdown(new DefaultControls.Resources());
            control.name = name;
            control.transform.SetParent(holder, false);
            var rect = (RectTransform)control.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var dropdown = control.GetComponent<Dropdown>();
            StyleDropdown(dropdown, mobile ? 264 : 224);
            if (mobile)
            {
                dropdown.captionText.fontSize = 15; dropdown.itemText.fontSize = 15;
                var item = dropdown.itemText.GetComponentInParent<Toggle>(true).GetComponent<RectTransform>();
                item.sizeDelta = new Vector2(item.sizeDelta.x, 44);
            }
            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string> { placeholder });
            dropdown.interactable = false;
            dropdown.onValueChanged.AddListener(index => selected?.Invoke(
                dropdownStops != null && index > 0 && index <= dropdownStops.Length ? dropdownStops[index - 1] : null));
            stopDropdowns.Add(dropdown);
        }

        private void RefreshStopDropdowns()
        {
            var stops = map.Document?.stops;
            if (ReferenceEquals(stops, dropdownStops)) return;
            var previous = dropdownStops;
            dropdownStops = stops;
            foreach (var dropdown in stopDropdowns)
            {
                string selectedId = previous != null && dropdown.value > 0 && dropdown.value <= previous.Length
                    ? previous[dropdown.value - 1].id : null;
                string placeholder = dropdown.options[0].text;
                dropdown.Hide();
                dropdown.ClearOptions();
                var options = new List<string> { placeholder };
                if (stops != null) foreach (var stop in stops) options.Add(stop.name);
                dropdown.AddOptions(options);
                int index = selectedId == null || stops == null ? -1 : Array.FindIndex(stops, stop => stop.id == selectedId);
                dropdown.SetValueWithoutNotify(index + 1);
                dropdown.RefreshShownValue();
                dropdown.interactable = stops != null && stops.Length > 0;
                dropdown.onValueChanged.Invoke(dropdown.value);
            }
        }

        // Passenger app, taxi-call style: the map on top and one bottom sheet that changes with the
        // trip — pick origin/destination and call, then searching → assigned → arrived → riding → done.
        // All trip facts come from the server's state for the passenger's own request.
        private enum MobileConfirmKind { None, Cancel, EarlyDropoff }
        private RectTransform mobileBody, mobileSteps, mobileRouteCard, mobileVehicleCard, mobileSubmitRect;
        private RectTransform mobileConfirmOverlay, mobileTripSummary;
        private Text mobileSummaryChip, mobileSummaryRoute, mobileSummaryDetail;
        private Image mobileConfirmChipBg, mobileConfirmActionBg;
        private Text mobileConfirmChipText, mobileConfirmTitle, mobileConfirmBody, mobileConfirmDismissText, mobileConfirmActionText;
        private MobileConfirmKind mobileConfirmKind;
        private string mobileConfirmRequestId;
        private Coroutine mobilePreviewCoroutine;
        private float mobileSafetyHoldSince = -1f;
        private string announcedSafetyHoldKey;
        private Image[] mobileStepDots, mobileStepHalos;
        private int mobileCurrentStep = -1;
        private const float CurrentStepScale = 1.6f, CurrentHaloScale = 2.2f;
        private Text[] mobileStepLabels;
        private Text mobileTitle, mobileSubtitle, mobileVehicleBadge, mobileVehicleName, mobileVehicleDetail;
        private Image mobileVehicleCircle;
        private Button mobileSwap;
        private string lastMobileStatus;
        private static readonly string[] MobileStepNames = { "호출", "배정", "탑승", "이동", "도착" };

        private void BuildMobile(RectTransform root)
        {
            // White bottom sheet: its rounded top edge rises a little over the map with a soft shadow.
            var routeLayer = FixtureUiFactory.Rect(root, "Mobile Planned Route",
                new Vector2(0, MobileSheetTop), new Vector2(1, .92f), Vector2.zero, Vector2.zero);
            routeLayer.gameObject.AddComponent<RectMask2D>();
            var route = FixtureUiFactory.Rect(routeLayer, "Clipped route", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            routeOverlays = new[] { route.gameObject.AddComponent<CampusRouteOverlay>() };
            routeOverlays[0].color = VehicleColors[0];
            routeOverlays[0].raycastTarget = false;
            var sheetBackground = FixtureUiFactory.Rect(root, "Sheet Background", Vector2.zero, new Vector2(1, MobileSheetTop),
                new Vector2(0, -24), new Vector2(0, 16));
            Surface(sheetBackground, FixtureUiPalette.Surface);
            var sheetShadow = sheetBackground.gameObject.AddComponent<Shadow>();
            sheetShadow.effectColor = new Color(.06f, .14f, .25f, .10f); sheetShadow.effectDistance = new Vector2(0, 4);
            var viewport = FixtureUiFactory.Rect(root, "Passenger Sheet Viewport", new Vector2(0,.036f), new Vector2(1,MobileSheetTop), Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var sheet = FixtureUiFactory.Rect(viewport, "Passenger Sheet", new Vector2(0,1), Vector2.one, Vector2.zero, Vector2.zero);
            sheet.pivot = new Vector2(.5f,1); sheet.sizeDelta = new Vector2(0,440);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = sheet; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 24;

            // Trip progress: 호출 · 배정 · 탑승 · 이동 · 도착 (hidden before a call).
            mobileSteps = Top(sheet, "Trip Steps", 22, 34, 24, 24);
            Surface(FixtureUiFactory.Rect(mobileSteps, "Track", new Vector2(.1f,1), new Vector2(.9f,1), new Vector2(0,-7), new Vector2(0,-5)),
                FixtureUiPalette.Line, false);
            mobileStepDots = new Image[MobileStepNames.Length]; mobileStepLabels = new Text[MobileStepNames.Length];
            mobileStepHalos = new Image[MobileStepNames.Length];
            for (int i = 0; i < MobileStepNames.Length; i++)
            {
                float x = (i + .5f) / MobileStepNames.Length;
                // Soft halo behind the current step's dot (same 12 px circle, scaled up and translucent).
                var halo = FixtureUiFactory.Rect(mobileSteps, "Step Halo " + i, new Vector2(x,1), new Vector2(x,1), new Vector2(-6,-12), new Vector2(6,0));
                mobileStepHalos[i] = Surface(halo, new Color(FixtureUiPalette.Blue.r, FixtureUiPalette.Blue.g, FixtureUiPalette.Blue.b, .18f));
                halo.localScale = Vector3.zero;
                var dot = FixtureUiFactory.Rect(mobileSteps, "Step " + i, new Vector2(x,1), new Vector2(x,1), new Vector2(-6,-12), new Vector2(6,0));
                mobileStepDots[i] = Surface(dot, FixtureUiPalette.Line);
                mobileStepLabels[i] = FixtureUiFactory.Text(FixtureUiFactory.Rect(mobileSteps, "Step Label " + i, new Vector2(x - .1f,0),
                    new Vector2(x + .1f,0), new Vector2(0,0), new Vector2(0,18)), "Label", MobileStepNames[i], 11, FixtureUiPalette.Muted, TextAnchor.MiddleCenter);
            }
            mobileSteps.gameObject.SetActive(false);

            // Everything below the progress steps; it moves up while the steps are hidden.
            mobileBody = FixtureUiFactory.Rect(sheet, "Body", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            mobileTitle = TextAt(Top(mobileBody, "Title", 62, 32, 20, 20), "어디로 갈까요?", 22, true);
            mobileSubtitle = TextAt(Top(mobileBody, "Subtitle", 96, 22, 20, 20), "출발지와 도착지를 고르고 호출하세요", 13);
            mobileSubtitle.color = FixtureUiPalette.Muted;
            mobileSubtitle.resizeTextForBestFit = true; mobileSubtitle.resizeTextMinSize = 11; mobileSubtitle.resizeTextMaxSize = 13;

            // Route card: origin and destination with a swap button.
            mobileRouteCard = Top(mobileBody, "Route Card", 128, 116, 16, 16);
            Surface(mobileRouteCard, FixtureUiPalette.Surface);
            var routeOutline = mobileRouteCard.gameObject.AddComponent<Outline>();
            routeOutline.effectColor = FixtureUiPalette.Line; routeOutline.effectDistance = new Vector2(1,-1);
            for (int i = 0; i < 4; i++)
                Surface(FixtureUiFactory.Rect(mobileRouteCard, "Route Connector " + i, new Vector2(0,1), new Vector2(0,1),
                    new Vector2(18,-44 - i * 7), new Vector2(20,-40 - i * 7)), FixtureUiPalette.Line, false);
            RouteRow(mobileRouteCard, "Pickup", 10, "출발", FixtureUiPalette.Green, "출발지 선택", stop => pickup = stop);
            RouteRow(mobileRouteCard, "Dropoff", 62, "도착", FixtureUiPalette.Blue, "도착지 선택", stop => dropoff = stop);
            mobileSwap = UiButton(FixtureUiFactory.Rect(mobileRouteCard, "Swap", new Vector2(1,.5f), new Vector2(1,.5f), new Vector2(-50,-20), new Vector2(-10,20)),
                "↕", SwapRoute);
            mobileSwap.GetComponentInChildren<Text>().fontSize = 18;
            mobileSwap.GetComponentInChildren<Text>().color = FixtureUiPalette.BlueStrong;
            mobileSwap.GetComponent<Image>().color = FixtureUiPalette.BlueWash;

            // Finished trip: a receipt-style summary in place of the route fields, so it never reads as a new call.
            mobileTripSummary = Top(mobileBody, "Trip Summary", 128, 116, 16, 16);
            Surface(mobileTripSummary, new Color(.93f, .98f, .95f));
            var summaryOutline = mobileTripSummary.gameObject.AddComponent<Outline>();
            summaryOutline.effectColor = new Color(.75f, .9f, .8f); summaryOutline.effectDistance = new Vector2(1,-1);
            var check = FixtureUiFactory.Rect(mobileTripSummary, "Done Badge", new Vector2(0,.5f), new Vector2(0,.5f), new Vector2(16,-22), new Vector2(60,22));
            Surface(check, FixtureUiPalette.Green);
            var checkSprite = Resources.Load<Sprite>("inha-icon-alert-success");
            if (checkSprite != null)
            {
                var glyph = FixtureUiFactory.Rect(check, "Glyph", Vector2.zero, Vector2.one, new Vector2(8,8), new Vector2(-8,-8));
                var glyphImage = glyph.gameObject.AddComponent<Image>();
                glyphImage.sprite = checkSprite; glyphImage.preserveAspect = true; glyphImage.raycastTarget = false;
            }
            else FixtureUiFactory.Text(check, "Label", "✓", 20, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            mobileSummaryChip = TextAt(Top(mobileTripSummary, "Summary Chip", 18, 18, 76, 16), "이용 완료", 12, true);
            mobileSummaryChip.color = FixtureUiPalette.Green;
            mobileSummaryRoute = TextAt(Top(mobileTripSummary, "Summary Route", 40, 28, 76, 16), "", 17, true);
            mobileSummaryRoute.resizeTextForBestFit = true; mobileSummaryRoute.resizeTextMinSize = 12; mobileSummaryRoute.resizeTextMaxSize = 17;
            mobileSummaryDetail = TextAt(Top(mobileTripSummary, "Summary Detail", 72, 22, 76, 16), "", 12);
            mobileSummaryDetail.color = FixtureUiPalette.Muted;
            mobileTripSummary.gameObject.SetActive(false);

            // Assigned vehicle card (shown once the server assigns one).
            mobileVehicleCard = Top(mobileBody, "Vehicle Card", 256, 64, 16, 16);
            Surface(mobileVehicleCard, Color.white);
            var vehicleOutline = mobileVehicleCard.gameObject.AddComponent<Outline>();
            vehicleOutline.effectColor = FixtureUiPalette.Line; vehicleOutline.effectDistance = new Vector2(1,-1);
            var circle = FixtureUiFactory.Rect(mobileVehicleCard, "Badge", new Vector2(0,.5f), new Vector2(0,.5f), new Vector2(12,-20), new Vector2(52,20));
            mobileVehicleCircle = Surface(circle, FixtureUiPalette.Blue);
            mobileVehicleBadge = FixtureUiFactory.Text(circle, "Label", "", 13, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            mobileVehicleName = TextAt(FixtureUiFactory.Rect(mobileVehicleCard, "Name", new Vector2(0,.5f), new Vector2(1,1), new Vector2(64,0), new Vector2(-12,-8)), "", 15, true);
            mobileVehicleDetail = TextAt(FixtureUiFactory.Rect(mobileVehicleCard, "Detail", Vector2.zero, new Vector2(1,.5f), new Vector2(64,8), new Vector2(-12,0)), "", 12);
            mobileVehicleDetail.color = FixtureUiPalette.Muted;
            mobileVehicleCard.gameObject.SetActive(false);

            mobileSubmitRect = Top(mobileBody, "Submit Passenger Request", 256, 54, 16, 16);
            requestSubmit = UiButton(mobileSubmitRect, "호출하기", MobilePrimaryAction, true);
            requestSubmit.GetComponentInChildren<Text>().fontSize = 17;
            requestStatus = TextAt(Top(mobileBody, "My Request Status", 316, 36, 20, 20), "", 12);
            requestStatus.color = FixtureUiPalette.Muted;
            requestStatus.alignment = TextAnchor.UpperCenter;


            if (alerts == null) alerts = OperatorAlertStack.Create(root, 72, 358);
            BuildMobileConfirmDialog(root);
        }

        private void BuildMobileConfirmDialog(RectTransform root)
        {
            var dim = FixtureUiPalette.Navy;
            dim.a = .44f;
            mobileConfirmOverlay = FixtureUiFactory.Rect(root, "Mobile Confirm Dialog", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var backdrop = FixtureUiFactory.Panel(mobileConfirmOverlay, "Backdrop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, dim);
            var backdropButton = backdrop.gameObject.AddComponent<Button>();
            backdropButton.transition = Selectable.Transition.None;
            backdropButton.navigation = new Navigation { mode = Navigation.Mode.None };
            backdropButton.onClick.AddListener(CloseMobileConfirm);

            var card = FixtureUiFactory.Rect(mobileConfirmOverlay, "Dialog Card", new Vector2(0, .5f), new Vector2(1, .5f),
                new Vector2(22, -108), new Vector2(-22, 108));
            var cardImage = Surface(card, FixtureUiPalette.Surface);
            cardImage.raycastTarget = true;
            var cardShadow = card.gameObject.AddComponent<Shadow>();
            cardShadow.effectColor = new Color(.06f, .14f, .25f, .20f);
            cardShadow.effectDistance = new Vector2(0, -6);
            var cardOutline = card.gameObject.AddComponent<Outline>();
            cardOutline.effectColor = FixtureUiPalette.Line;
            cardOutline.effectDistance = new Vector2(1, -1);

            var chip = FixtureUiFactory.Rect(card, "Kind Chip", new Vector2(0, 1), new Vector2(0, 1), new Vector2(20, -42), new Vector2(96, -18));
            mobileConfirmChipBg = Surface(chip, FixtureUiPalette.DangerWash);
            mobileConfirmChipText = FixtureUiFactory.Text(chip, "Label", "", 11, FixtureUiPalette.DangerStrong, TextAnchor.MiddleCenter, FontStyle.Bold);

            mobileConfirmTitle = TextAt(Top(card, "Confirm Title", 48, 30, 20, 20), "", 20, true);
            mobileConfirmBody = FixtureUiFactory.Text(Top(card, "Confirm Body", 82, 54, 20, 20), "Label", "", 13,
                FixtureUiPalette.Muted, TextAnchor.UpperLeft);
            mobileConfirmBody.lineSpacing = 1.15f;

            var actions = Bottom(card, "Confirm Actions", 18, 46, 20, 20);
            var dismissRect = FixtureUiFactory.Rect(actions, "Dismiss Confirm", Vector2.zero, new Vector2(.5f, 1), Vector2.zero, new Vector2(-5, 0));
            var dismissBtn = UiButton(dismissRect, "돌아가기", CloseMobileConfirm, false);
            mobileConfirmDismissText = dismissBtn.GetComponentInChildren<Text>();
            mobileConfirmDismissText.fontSize = 15;
            mobileConfirmDismissText.fontStyle = FontStyle.Bold;

            var confirmRect = FixtureUiFactory.Rect(actions, "Accept Confirm", new Vector2(.5f, 0), Vector2.one, new Vector2(5, 0), Vector2.zero);
            var confirmBtn = UiButton(confirmRect, "확인", ExecuteMobileConfirm, true);
            mobileConfirmActionBg = confirmBtn.GetComponent<Image>();
            mobileConfirmActionText = confirmBtn.GetComponentInChildren<Text>();
            mobileConfirmActionText.fontSize = 15;
            mobileConfirmActionText.fontStyle = FontStyle.Bold;

            mobileConfirmOverlay.gameObject.SetActive(false);
        }

        private void OpenMobileConfirm(MobileConfirmKind kind, CampusServerMap.TransportRequest request)
        {
            if (mobileConfirmOverlay == null || request == null) return;
            if (mobilePreviewCoroutine != null) { StopCoroutine(mobilePreviewCoroutine); mobilePreviewCoroutine = null; }
            mobileConfirmKind = kind;
            mobileConfirmRequestId = request.id;
            if (kind == MobileConfirmKind.Cancel)
            {
                string id = request.vehicle_id;
                mobileConfirmChipBg.color = FixtureUiPalette.DangerWash;
                mobileConfirmChipText.color = FixtureUiPalette.DangerStrong;
                mobileConfirmChipText.text = "호출 취소";
                mobileConfirmTitle.text = "호출을 취소할까요?";
                mobileConfirmBody.text = request.status == "PICKUP_SERVICE" && !string.IsNullOrEmpty(id)
                    ? $"출발지에 정차 중인 {id} 차량의 호출을 취소합니다.\n차량은 즉시 차고로 복귀합니다."
                    : !string.IsNullOrEmpty(id)
                        ? $"배정된 {id} 차량의 호출을 취소합니다.\n차량은 즉시 차고로 복귀합니다."
                        : "차량 배정을 기다리는 호출을 취소합니다.";
                mobileConfirmDismissText.text = "아니오";
                mobileConfirmActionBg.color = FixtureUiPalette.DangerStrong;
                mobileConfirmActionText.color = Color.white;
                mobileConfirmActionText.text = "예";
            }
            else if (kind == MobileConfirmKind.EarlyDropoff)
            {
                mobileConfirmChipBg.color = FixtureUiPalette.BlueWash;
                mobileConfirmChipText.color = FixtureUiPalette.BlueStrong;
                mobileConfirmChipText.text = "중도 하차";
                mobileConfirmTitle.text = "중도 하차할까요?";
                mobileConfirmBody.text = "현재 위치에서 가장 가까운 정류장을 확인하는 중…";
                mobileConfirmDismissText.text = "아니오";
                mobileConfirmActionBg.color = FixtureUiPalette.BlueStrong;
                mobileConfirmActionText.color = Color.white;
                mobileConfirmActionText.text = "예";
                mobilePreviewCoroutine = StartCoroutine(PreviewEarlyDropoff(request.id));
            }
            mobileConfirmOverlay.SetAsLastSibling();
            mobileConfirmOverlay.gameObject.SetActive(true);
        }

        private void CloseMobileConfirm()
        {
            if (mobilePreviewCoroutine != null) { StopCoroutine(mobilePreviewCoroutine); mobilePreviewCoroutine = null; }
            mobileConfirmKind = MobileConfirmKind.None;
            mobileConfirmRequestId = null;
            if (mobileConfirmOverlay != null) mobileConfirmOverlay.gameObject.SetActive(false);
        }

        private void ExecuteMobileConfirm()
        {
            var kind = mobileConfirmKind;
            if (kind == MobileConfirmKind.Cancel) StartCoroutine(CancelPassengerRequest());
            else if (kind == MobileConfirmKind.EarlyDropoff) StartCoroutine(EarlyDropoffPassengerRequest());
        }

        private void RouteRow(RectTransform card, string name, float top, string label, Color dotColor, string placeholder, Action<ServerMapAnchor> selected)
        {
            var row = Top(card, name + " Row", top, 44, 0, 56);
            Surface(FixtureUiFactory.Rect(row, "Dot", new Vector2(0,.5f), new Vector2(0,.5f), new Vector2(14,-5), new Vector2(24,5)), dotColor);
            var caption = TextAt(FixtureUiFactory.Rect(row, "Caption", Vector2.zero, new Vector2(0,1), new Vector2(30,0), new Vector2(62,0)), label, 12, true);
            caption.color = FixtureUiPalette.Muted;
            CreateStopDropdown(FixtureUiFactory.Rect(row, "Field", Vector2.zero, Vector2.one, new Vector2(64,0), new Vector2(0,0)),
                "Request " + name, placeholder, 0, 0, 1, 1, selected);
            var field = stopDropdowns[stopDropdowns.Count - 1];
            var fieldColors = field.colors;
            fieldColors.selectedColor = fieldColors.normalColor;
            fieldColors.disabledColor = Color.white;
            field.colors = fieldColors;
        }

        private void SwapRoute()
        {
            if (submitting || pendingRequestJson != null || submittedRequestId != null) return;
            var from = stopDropdowns.Find(d => d.name == "Request Pickup");
            var to = stopDropdowns.Find(d => d.name == "Request Dropoff");
            if (from == null || to == null) return;
            int a = from.value, b = to.value;
            from.value = b; to.value = a;   // notifies, so pickup/dropoff follow
            from.onValueChanged.Invoke(from.value); to.onValueChanged.Invoke(to.value);
        }

        // Shows the trip's stops in the (locked) route fields, e.g. after the app restarts mid-trip.
        private void ShowTripStops(CampusServerMap.TransportRequest request)
        {
            if (dropdownStops == null) return;
            foreach (var dropdown in stopDropdowns)
            {
                string landmark = dropdown.name == "Request Pickup" ? request.pickup_landmark_id :
                    dropdown.name == "Request Dropoff" ? request.dropoff_landmark_id : null;
                if (landmark == null) continue;
                int index = Array.FindIndex(dropdownStops, s => s.landmark_id == landmark);
                if (index >= 0 && dropdown.value != index + 1) { dropdown.SetValueWithoutNotify(index + 1); dropdown.RefreshShownValue(); }
            }
        }

        // Remaining length of the vehicle's current leg, as the server measures it.
        private static float RemainingMeters(CampusServerMap.Vehicle vehicle)
        {
            var route = vehicle?.route_unity;
            if (route == null || route.Length < 2) return -1;
            float length = 0;
            for (int i = 1; i < route.Length; i++) length += Vector3.Distance(route[i - 1], route[i]);
            return Mathf.Max(0, length - vehicle.route_progress_m);
        }

        private string etaRequestKey;
        private float etaHeldSeconds = -1, etaHeldAt;
        private const float EtaHoldSeconds = 20f;

        /// <summary>Formats the server's live_eta_s: null = unknown, "" = under 15 s, else "1분 20초".
        /// While the server briefly has no estimate (a turn-around manoeuvre) the last value is held as is.</summary>
        private string EtaText(CampusServerMap.TransportRequest request, string status)
        {
            if (request == null || (status != "ASSIGNED" && status != "IN_TRANSIT")) { etaRequestKey = null; return null; }
            string key = request.id + "/" + status;
            if (key != etaRequestKey) { etaRequestKey = key; etaHeldSeconds = -1; }
            if (!string.IsNullOrEmpty(request.live_eta_basis) && request.live_eta_s >= 0)
            {
                etaHeldSeconds = request.live_eta_s; etaHeldAt = Time.unscaledTime;
            }
            else if (etaHeldSeconds < 0 || Time.unscaledTime - etaHeldAt > EtaHoldSeconds) return null;
            float seconds = etaHeldSeconds;
            if (seconds < 15) return "";
            float fiveSeconds = Mathf.Round(seconds / 5f) * 5;
            if (fiveSeconds < 60) return fiveSeconds.ToString("0") + "초";   // 58 s reads "1분", never "60초"
            int rounded = Mathf.RoundToInt(seconds / 10f) * 10;
            int minutes = rounded / 60, rest = rounded % 60;
            return rest == 0 ? minutes + "분" : minutes + "분 " + rest + "초";
        }

        private static string Distance(float meters) =>
            meters < 0 ? "" : meters >= 1000 ? (meters / 1000f).ToString("0.0") + "km" : Mathf.Max(10, Mathf.Round(meters / 10f) * 10).ToString("0") + "m";

        private void RefreshMobileSheet(CampusServerMap.SharedState state, bool online)
        {
            var found = submittedRequestId == null || state?.requests == null ? null :
                Array.Find(state.requests, r => r.id == submittedRequestId && r.owner_id == passengerId);
            string status = submitting && submittedRequestId == null || pendingRequestJson != null ? "SUBMITTING" : found?.status;
            // The passenger cancelled: back to a fresh call without an extra tap.
            if (status == "CANCELLED")
            {
                CloseMobileConfirm();
                alerts?.Show("호출이 취소되었습니다", OperatorAlertLevel.Info, 3.5f);
                submittedRequestId = null; lastMobileStatus = null; status = null; found = null;
                mobileSafetyHoldSince = -1f; announcedSafetyHoldKey = null;
                requestStatus.text = "";
            }
            if (status != lastMobileStatus)
            {
                string previous = lastMobileStatus;
                lastMobileStatus = status;
                if (status != null && status != "SUBMITTING")
                    AnnounceTrip(status, previous, found);
            }
            var vehicle = found == null || state?.vehicles == null || string.IsNullOrEmpty(found.vehicle_id) ? null :
                Array.Find(state.vehicles, v => v.id == found.vehicle_id);
            string from = LandmarkName(found?.pickup_landmark_id ?? pickup?.landmark_id);
            string to = LandmarkName(found?.dropoff_landmark_id ?? dropoff?.landmark_id);
            string left = Distance(RemainingMeters(vehicle));
            string eta = EtaText(found, status);
            string id = vehicle?.id ?? found?.vehicle_id;
            bool earlyDropoff = found != null && found.early_dropoff;
            int step = status switch { "SUBMITTING" => 0, "QUEUED" => 0, "ASSIGNED" => 1, "PICKUP_SERVICE" => 2,
                "IN_TRANSIT" => 3, "DROPOFF_SERVICE" => 3, "COMPLETED" => 4, _ => -1 };
            bool idle = status == null;
            bool terminal = status != null && status != "SUBMITTING" && IsTerminal(status);
            passengerTripStatus = status;
            if (found != null) ShowTripStops(found);

            (string title, string subtitle) = status switch
            {
                null => online ? ("어디로 갈까요?", "출발지와 도착지를 고르고 호출하세요")
                               : ("서버에 다시 연결하는 중이에요", "잠시만 기다려 주세요"),
                "SUBMITTING" => ("호출하는 중…", from + " → " + to),
                "QUEUED" => ("차량을 찾고 있어요", "배정되면 바로 알려드릴게요"),
                // Waiting for the car: the headline is when it reaches you.
                "ASSIGNED" => (eta == null ? id + " 차량이 오고 있어요" : eta == "" ? "차량이 곧 도착해요" : "약 " + eta + " 뒤 도착 예정",
                               left == "" ? id + " 차량이 " + from + " 정류장으로 오고 있어요" : from + " 정류장까지 " + left + " 남았어요"),
                "PICKUP_SERVICE" => ("차량이 도착했어요", from + " 정류장에서 " + id + " 차량에 탑승하세요"),
                // Riding: the headline is when you reach the destination.
                "IN_TRANSIT" => (eta == null ? to + " 정류장으로 가는 중" : eta == "" ? to + "에 곧 도착해요" : "약 " + eta + " 뒤 " + to + " 도착",
                                 left == "" ? "탑승 중이에요" : "목적지까지 " + left + " 남았어요"),
                "DROPOFF_SERVICE" => (to + "에 도착했어요", "안전하게 하차해 주세요"),
                "COMPLETED" => (earlyDropoff ? "하차했어요" : "도착했어요", "이용해 주셔서 감사합니다"),
                "REJECTED" => ("호출할 수 없어요", "이 구간은 지금 운행할 수 없습니다"),
                "EXPIRED" => ("호출이 만료됐어요", "다시 호출해 주세요"),
                "FAILED" => ("운행이 중단됐어요", "불편을 드려 죄송합니다. 다시 호출해 주세요"),
                _ => ("호출 상태 확인 중", "")
            };
            mobileTitle.text = title;
            mobileSubtitle.text = subtitle;

            bool summary = status == "COMPLETED" && found != null;
            mobileRouteCard.gameObject.SetActive(!summary);
            mobileTripSummary.gameObject.SetActive(summary);
            if (summary)
            {
                mobileSummaryChip.text = earlyDropoff ? "중도 하차 완료" : "이용 완료";
                mobileSummaryRoute.text = earlyDropoff ? from + "에서 출발, 중도 하차" : from + "  →  " + to;
                mobileSummaryDetail.text = (string.IsNullOrEmpty(id) ? "" : id + " 자율주행 셔틀, ") +
                    "승객 " + Mathf.Max(1, found.party_size) + "명";
            }

            mobileSteps.gameObject.SetActive(step >= 0);
            float lift = step >= 0 ? 0 : 34;
            mobileBody.offsetMin = new Vector2(0, lift); mobileBody.offsetMax = new Vector2(0, lift);
            for (int i = 0; i < mobileStepDots.Length; i++)
            {
                bool reached = i <= step;
                mobileStepDots[i].color = reached ? FixtureUiPalette.Blue : FixtureUiPalette.Line;
                mobileStepLabels[i].color = i == step ? FixtureUiPalette.Blue : reached ? FixtureUiPalette.Ink : FixtureUiPalette.Muted;
                mobileStepLabels[i].fontStyle = i == step ? FontStyle.Bold : FontStyle.Normal;
            }
            // The completed final step needs no emphasis: the whole track is then done.
            mobileCurrentStep = step < MobileStepNames.Length - 1 ? step : -1;

            bool showVehicle = vehicle != null && HasDispatchedVehicle(status);
            mobileVehicleCard.gameObject.SetActive(showVehicle);
            if (showVehicle)
            {
                int color = id == "V01" ? 0 : id == "V02" ? 1 : id == "V03" ? 2 : 0;
                mobileVehicleCircle.color = VehicleColors[color];
                mobileVehicleBadge.text = id;
                // Who is coming, not what it is doing: the headline already says that.
                mobileVehicleName.text = "자율주행 셔틀 " + id;
                bool aboard = status == "IN_TRANSIT" || status == "DROPOFF_SERVICE";
                mobileVehicleDetail.text = "승객 " + Mathf.Max(1, found.party_size) + (aboard ? "명 탑승 중" : "명 예약");
            }
            // The call button sits under the vehicle card when there is one.
            float buttonTop = showVehicle ? 332 : 256;
            mobileSubmitRect.offsetMin = new Vector2(16, -buttonTop - 54); mobileSubmitRect.offsetMax = new Vector2(-16, -buttonTop);
            var statusRect = requestStatus.rectTransform.parent as RectTransform;
            float statusTop = buttonTop + 60;
            statusRect.offsetMin = new Vector2(20, -statusTop - 36); statusRect.offsetMax = new Vector2(-20, -statusTop);

            bool canCancel = CanCancelStatus(status);
            bool canEarlyDropoff = CanEarlyDropoff(found);
            if ((mobileConfirmKind == MobileConfirmKind.Cancel && (!online || !canCancel || found?.id != mobileConfirmRequestId)) ||
                (mobileConfirmKind == MobileConfirmKind.EarlyDropoff && (!online || !canEarlyDropoff || found?.id != mobileConfirmRequestId)))
                CloseMobileConfirm();

            bool validRoute = pickup != null && dropoff != null && !string.IsNullOrEmpty(pickup.landmark_id) &&
                !string.IsNullOrEmpty(dropoff.landmark_id) && pickup.landmark_id != dropoff.landmark_id;
            string label; bool enabled;
            Color buttonBg = FixtureUiPalette.Blue, buttonFg = Color.white;
            if (status == "SUBMITTING") { label = submitting ? "호출하는 중…" : "같은 호출 다시 확인"; enabled = !submitting && online; }
            else if (idle) { label = "호출하기"; enabled = online && validRoute && !submitting; }
            else if (canCancel)
            {
                label = submitting ? "취소하는 중…" : "호출 취소";
                enabled = online && !submitting;
                buttonBg = FixtureUiPalette.DangerWash;
                buttonFg = FixtureUiPalette.DangerStrong;
            }
            else if (canEarlyDropoff)
            {
                label = submitting ? "하차 요청 중…" : "중도 하차";
                enabled = online && !submitting;
                buttonBg = FixtureUiPalette.BlueWash;
                buttonFg = FixtureUiPalette.BlueStrong;
            }
            else if (terminal) { label = "새로 호출하기"; enabled = true; }
            else
            {
                label = status == "DROPOFF_SERVICE" ? "하차 중" :
                        status == "IN_TRANSIT" && earlyDropoff ? "중도 하차 이동 중" : "이동 중";
                enabled = false;
                if (status == "IN_TRANSIT" && earlyDropoff)
                {
                    buttonBg = FixtureUiPalette.BlueWash;
                    buttonFg = FixtureUiPalette.BlueStrong;
                }
            }
            if (!enabled && buttonBg == FixtureUiPalette.Blue)
            { buttonBg = new Color(.89f, .91f, .94f); buttonFg = FixtureUiPalette.Muted; }
            requestSubmit.GetComponentInChildren<Text>().text = label;
            requestSubmit.interactable = enabled;
            requestSubmit.GetComponent<Image>().color = buttonBg;
            requestSubmit.GetComponentInChildren<Text>().color = buttonFg;

            bool editable = idle && !submitting && dropdownStops != null && dropdownStops.Length > 0;
            foreach (var dropdown in stopDropdowns) dropdown.interactable = editable;
            mobileSwap.gameObject.SetActive(editable);

            // One quiet line for what the title cannot say: route hints, safety waits, a paused run.
            if (idle)
            {
                if (!online) requestStatus.text = "";
                else if (pickup != null && dropoff != null && pickup.landmark_id == dropoff.landmark_id)
                    requestStatus.text = "출발지와 도착지를 다르게 골라 주세요";
                else if (requestStatus.text == "출발지와 도착지를 다르게 골라 주세요") requestStatus.text = "";
            }
            else if (!terminal && status != "SUBMITTING")
            {
                // Stops and pauses are announced by the alert cards only (RefreshMobileSafetyAlert).
                requestStatus.text = "";
                RefreshMobileSafetyAlert(status, vehicle);
            }
            else if (terminal)
            {
                requestStatus.text = "";
                mobileSafetyHoldSince = -1f;
                announcedSafetyHoldKey = null;
            }
        }

        private void RefreshMobileSafetyAlert(string status, CampusServerMap.Vehicle vehicle)
        {
            if ((status != "ASSIGNED" && status != "IN_TRANSIT") || vehicle == null || vehicle.motion_source != "unity_physics")
            {
                mobileSafetyHoldSince = -1f;
                announcedSafetyHoldKey = null;
                mobileSafetyZoomUntil = -1f;
                return;
            }
            string reason = vehicle.physical_reason ?? "";
            bool safetyStop = (vehicle.physical_status == "YIELDING" || vehicle.physical_status == "EMERGENCY_STOP") &&
                (reason.Contains("LiDAR") || reason.Contains("Raycast stopping-distance"));
            bool yieldPeer = vehicle.physical_status == "YIELDING" &&
                (reason.Contains("Giving way") || reason.Contains("Waiting for"));
            if (!safetyStop && !yieldPeer)
            {
                if (vehicle.physical_status == "DRIVING")
                {
                    mobileSafetyHoldSince = -1f;
                    announcedSafetyHoldKey = null;
                }
                return;
            }
            // Zoom at once: the passenger sees what the car stopped for. Not for giving way to another car.
            if (safetyStop) mobileSafetyZoomUntil = Time.unscaledTime + SafetyZoomLingerSeconds;
            string key = safetyStop ? "safety" : "yield";
            if (mobileSafetyHoldSince < 0f) mobileSafetyHoldSince = Time.unscaledTime;
            if (announcedSafetyHoldKey != key && Time.unscaledTime - mobileSafetyHoldSince >= 1.2f)
            {
                announcedSafetyHoldKey = key;
                if (safetyStop)
                    alerts?.Show("전방 안전을 확인하며 잠시 정차합니다", OperatorAlertLevel.Warning, 4f);
                else
                    alerts?.Show("교행 차량을 양보하며 잠시 대기합니다", OperatorAlertLevel.Info, 4f);
            }
        }

        private void AnnounceTrip(string status, string previousStatus, CampusServerMap.TransportRequest request)
        {
            string id = request?.vehicle_id;
            string from = LandmarkName(request?.pickup_landmark_id ?? pickup?.landmark_id);
            string to = LandmarkName(request?.dropoff_landmark_id ?? dropoff?.landmark_id);
            switch (status)
            {
                case "QUEUED":
                    if (previousStatus == "ASSIGNED" || previousStatus == "PICKUP_SERVICE")
                        alerts?.Show("다른 차량을 다시 배정하고 있습니다", OperatorAlertLevel.Warning, 4f);
                    else
                        alerts?.Show("호출이 접수되어 차량을 찾고 있습니다", OperatorAlertLevel.Info, 3.5f);
                    break;
                case "ASSIGNED":
                    alerts?.Show($"{id} 차량이 배정되어 {from} 정류장으로 이동합니다", OperatorAlertLevel.Success, 4f);
                    break;
                case "PICKUP_SERVICE":
                    alerts?.Show($"{from} 정류장에 차량이 도착했습니다", OperatorAlertLevel.Success, 5f);
                    break;
                case "IN_TRANSIT":
                    alerts?.Show($"승차가 완료되어 {to} 정류장으로 출발합니다", OperatorAlertLevel.Info, 4f);
                    break;
                case "DROPOFF_SERVICE":
                    alerts?.Show($"{to} 정류장에 도착했습니다. 안전하게 하차해 주세요", OperatorAlertLevel.Success, 5f);
                    break;
                case "COMPLETED":
                    alerts?.Show("하차가 완료되었습니다. 이용해 주셔서 감사합니다", OperatorAlertLevel.Success, 4.5f);
                    break;
                case "EXPIRED":
                    alerts?.Show("호출이 만료되었습니다. 다시 호출해 주세요", OperatorAlertLevel.Warning, 5f);
                    break;
                case "FAILED":
                    alerts?.Show("운행이 중단되었습니다. 다시 호출해 주세요", OperatorAlertLevel.Error, 5f);
                    break;
                case "REJECTED":
                    alerts?.Show("이 구간은 현재 호출할 수 없습니다", OperatorAlertLevel.Error, 5f);
                    break;
            }
        }

        private string requestHint;

        private void RefreshOperatorRequest(CampusServerMap.SharedState state, bool online)
        {
            bool validRoute = pickup != null && dropoff != null && !string.IsNullOrEmpty(pickup.landmark_id) &&
                !string.IsNullOrEmpty(dropoff.landmark_id) && pickup.landmark_id != dropoff.landmark_id;
            requestSubmit.interactable = online && !submitting && (pendingRequestJson != null || validRoute);
            requestSubmit.GetComponentInChildren<Text>().text = submitting ? "접수 중…" : pendingRequestJson != null ? "같은 요청 재확인" : "요청 접수";
            foreach (var dropdown in stopDropdowns)
                if (dropdown.name == "Request Pickup" || dropdown.name == "Request Dropoff")
                    dropdown.interactable = !submitting && pendingRequestJson == null && dropdownStops != null && dropdownStops.Length > 0;
            var found = !submitting && submittedRequestId != null && state?.requests != null
                ? Array.Find(state.requests, r => r.id == submittedRequestId) : null;
            if (found != null) { requestStatus.text = TransportStatus(found); requestHint = null; return; }
            // Why the submit button is off. Only replaces an empty line or a previous hint.
            string hint = submitting || pendingRequestJson != null || requestSubmit.interactable ? null :
                !online ? "서버에 연결되면 요청할 수 있습니다" :
                pickup == null || dropoff == null ? "출발과 도착 거점을 선택하세요" : "출발과 도착 거점을 다르게 선택하세요";
            if (string.IsNullOrEmpty(requestStatus.text) || requestStatus.text == requestHint)
            {
                requestStatus.text = hint ?? "";
                requestHint = hint;
            }
        }

        private static bool HasDispatchedVehicle(string status) => status == "ASSIGNED" || status == "PICKUP_SERVICE" ||
            status == "IN_TRANSIT" || status == "DROPOFF_SERVICE";

        // The server decides the assignment; the client only looks up its own request's vehicle.
        private CampusServerMap.Vehicle DispatchedPassengerVehicle(CampusServerMap.SharedState state)
        {
            if (submittedRequestId == null || state?.requests == null || state.vehicles == null) return null;
            var request = Array.Find(state.requests, r => r.id == submittedRequestId && r.owner_id == passengerId);
            if (request == null || string.IsNullOrEmpty(request.vehicle_id) || !HasDispatchedVehicle(request.status)) return null;
            return Array.Find(state.vehicles, v => v.id == request.vehicle_id);
        }

        // Same display point as the mobile pin: server XZ at the local vehicle height (the server reports y = 0).
        private Vector3 ReportedVehiclePosition(CampusServerMap.Vehicle entry)
        {
            var position = entry.position_unity;
            foreach (var pin in mapPins)
                if (pin.vehicleId == entry.id && pin.target != null) { position.y = pin.target.position.y; break; }
            return position;
        }

        /// <summary>
        /// Mobile: the map follows the server-reported position of the vehicle dispatched to the
        /// passenger's own request, and shows the campus overview whenever there is none.
        /// </summary>
        private void RefreshPassengerFocus(CampusServerMap.SharedState state, bool online)
        {
            // Offline: keep the current view and stop following; a stale position is never chased.
            if (OperatorControls == null || !online) return;
            var vehicle = DispatchedPassengerVehicle(state);
            string assignment = vehicle == null ? null : submittedRequestId + "/" + vehicle.id;
            if (assignment != focusAssignment)
            {
                focusAssignment = assignment;
                mobileMapManualUntil = 0;
                mobileMapNeedsReturn = false;
                if (assignment == null) OperatorControls.DeselectVehicle();
            }
            focusVehicleId = vehicle?.id;
            if (routeOverlays != null && routeOverlays.Length > 0)
            {
                bool showRoute = vehicle != null && vehicle.observation_fresh &&
                    vehicle.phase != "READY" && vehicle.phase != "CHARGING";
                if (vehicle != null)
                {
                    int colorIndex = vehicle.id == "V02" ? 1 : vehicle.id == "V03" ? 2 : 0;
                    routeOverlays[0].color = VehicleColors[colorIndex];
                }
                routeOverlays[0].SetRoute(worldCamera, vehicle?.mission_id,
                    vehicle?.route_unity, vehicle?.route_progress_m ?? 0, showRoute);
            }
            // The shown model is interpolated every frame (TrackFocusedVehicle); the raw server
            // position is used only until that model has been placed.
            if (vehicle != null && Time.unscaledTime >= mobileMapManualUntil &&
                !(mobileVehicleViews.TryGetValue(vehicle.id, out var view) && view.root != null && view.placed))
                OperatorControls.TrackMapPoint(ReportedVehiclePosition(vehicle), PassengerViewMeters);
        }

        // Mobile: the PC server is found on the same Wi-Fi (LanServerDiscovery), never typed in.
        private readonly LanServerDiscovery serverDiscovery = new LanServerDiscovery();
        private const float RediscoverAfterOfflineSeconds = 5f, RediscoverIntervalSeconds = 10f;

        private IEnumerator SearchAndConnect()
        {
            yield return serverDiscovery.Search();
            string found = serverDiscovery.FoundUrl;
            Debug.Log(found != null ? "CAMPUS_LAN_DISCOVERY_FOUND url=" + found + " probed=" + serverDiscovery.Probed
                : "CAMPUS_LAN_DISCOVERY_NOT_FOUND probed=" + serverDiscovery.Probed + "/" + serverDiscovery.Total);
            // Same address: the map keeps polling it. A request in flight stays with its server.
            if (found == null || found == map.serverUrl || submitting || pendingRequestJson != null) yield break;
            try { map.ConnectToServer(found); }
            catch (ArgumentException error) { Debug.LogWarning("CAMPUS_LAN_DISCOVERY_REJECTED " + error.Message); yield break; }
            CloseMobileConfirm();
            submittedRequestId = null; lastMobileStatus = null; requestStatus.text = "";
        }

        // If the PC stops answering (e.g. it rejoined Wi-Fi with a new address), look for it again.
        private IEnumerator RediscoverWhenOffline()
        {
            float offlineSince = -1, lastSearch = float.NegativeInfinity;
            while (true)
            {
                yield return new WaitForSecondsRealtime(1f);
                if (string.IsNullOrEmpty(map.LastError)) { offlineSince = -1; continue; }
                float now = Time.unscaledTime;
                if (offlineSince < 0) offlineSince = now;
                if (!serverDiscovery.Running && now - offlineSince >= RediscoverAfterOfflineSeconds &&
                    now - lastSearch >= RediscoverIntervalSeconds && !submitting && pendingRequestJson == null)
                {
                    lastSearch = now;
                    yield return SearchAndConnect();
                }
            }
        }

        private static Sprite pointSprite;
        private static void Panel(Transform root, string name, float x, float y, float right, float top, Color? color = null)
        {
            var rect = FixtureUiFactory.Panel(root, name, new Vector2(x,y), new Vector2(right,top), Vector2.zero, Vector2.zero, color ?? FixtureUiPalette.Surface);
            if (name.Contains("Background") || name == "Header" || name == "Page Title") return;
            var image=rect.GetComponent<Image>(); image.sprite=FixtureUiFactory.RoundedSprite(); image.type=Image.Type.Sliced;
            image.raycastTarget=false;
        }

        private static Text Label(Transform root, string name, string value, int size, float x, float y, float right, float top, bool bold = false)
        {
            var holder = FixtureUiFactory.Rect(root, name + " Bounds", new Vector2(x, y), new Vector2(right, top), Vector2.zero, Vector2.zero);
            return FixtureUiFactory.Text(holder, name, value, size, FixtureUiPalette.Ink, TextAnchor.MiddleLeft, bold ? FontStyle.Bold : FontStyle.Normal);
        }

        private void ToggleServerConnection()
        {
            var launcher = GetComponent<DesktopServerLauncher>();
            if (launcher != null && !launcher.Busy && launcher.CanControlServer)
                launcher.StartCoroutine(launcher.ToggleServerConnection());
        }

        private void RefreshDisconnectDemo()
        {
            var launcher = GetComponent<DesktopServerLauncher>();
            bool controllable = launcher != null && launcher.CanControlServer;
            bool running = controllable && launcher.OwnedServerRunning;
            disconnectButton.interactable = controllable && !launcher.Busy;
            disconnectLabel.text = launcher != null && launcher.Busy ? "처리 중…" : running ? "서버 끊김" : "서버 복구";
            if (!controllable) disconnectStatus.text = "외부 서버 · 실행한 곳에서 관리하세요";
            else if (!string.IsNullOrEmpty(launcher.ControlStatus)) disconnectStatus.text = launcher.ControlStatus;
            else disconnectStatus.text = running ? "" : "서버 응답 없음 · 서버 복구 가능";
        }

        private void Update()
        {
            if (mobile && mobileConfirmKind != MobileConfirmKind.None && !submitting &&
                Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                CloseMobileConfirm();
            if (!mobile) RefreshVehicleReadout();
            if (map == null || Time.unscaledTime < nextRefresh || connection == null) return;
            nextRefresh = Time.unscaledTime + .25f;
            if (!mobile) RefreshEnvironmentControls();
            if (!mobile) RefreshFleetView();
            RefreshStopDropdowns();
            if (disconnectButton != null) RefreshDisconnectDemo();
            bool online = !string.IsNullOrEmpty(map.RunId) && string.IsNullOrEmpty(map.LastError);
            connection.text = online ? "● 서버 연결됨" : "● 연결 대기";
            // Alert only on changes after the first successful connection; start-up is shown by the label.
            if (wasOnline.HasValue || online)
            {
                if (wasOnline.HasValue && wasOnline.Value != online)
                {
                    if (mobile)
                        alerts?.Show(online ? "서버에 다시 연결되었습니다" : "서버 연결이 끊어져 다시 연결하고 있습니다",
                            online ? OperatorAlertLevel.Success : OperatorAlertLevel.Error, online ? 3f : 4.5f);
                    else
                        ShowControlFeedback(online ? "서버에 다시 연결됐습니다" : "서버 연결이 끊겼습니다 · 차량은 제동 후 재연결을 기다립니다",
                            online ? OperatorAlertLevel.Success : OperatorAlertLevel.Error);
                }
                wasOnline = online;
            }
            connection.color = online ? FixtureUiPalette.Green : FixtureUiPalette.Amber;
            if (policyHint != null)
                policyHint.text = !online ? "서버 연결 후 변경할 수 있습니다" :
                    changingDispatch || changingPlanner ? "변경 적용 중…" : "";
            var state = map.LatestState;
            FollowServerEnvironment(state?.environment, online);
            RefreshAutoPedestrian(state, online);
            if (!mobile && online && !syncingChargeSpeed && Time.unscaledTime >= nextChargeSpeedSync &&
                state != null && state.charge_speed > 0 && PhysicalLidarSource.ReadClockScale != null)
            {
                int chargeSpeed = (int)PhysicalLidarSource.ReadClockScale();
                if (state.charge_speed != chargeSpeed) StartCoroutine(SyncChargeSpeed(chargeSpeed));
            }
            if (!mobile) RefreshQueue(state, online);
            if (mobile && online && passengerRun != map.RunId)
            { CloseMobileConfirm(); passengerRun = map.RunId; submittedRequestId = null; lastMobileStatus = null; requestStatus.text = ""; }
            foreach (var pin in mapPins)
            {
                if (pin.vehicleId == null || pin.caption == null) continue;
                var entry = state?.vehicles == null ? null : Array.Find(state.vehicles, v => v.id == pin.vehicleId);
                string phase = !online || entry == null ? "연결 대기" : entry.phase switch
                {
                    "READY" => "대기", "TO_PICKUP" => "픽업 이동", "PICKUP_SERVICE" => "탑승 중",
                    "TO_DROPOFF" => "운송 중", "DROPOFF_SERVICE" => "하차 중",
                    "RETURN_PENDING" => "차고 복귀", "RETURNING" => "차고 복귀",
                    "CHARGING" => "충전 중", "MANEUVER" => "회차 중", _ => entry.phase
                };
                if (online && entry != null && automaticClients.TryGetValue(pin.vehicleId, out var control) &&
                    (entry.phase == "TO_PICKUP" || entry.phase == "TO_DROPOFF" || entry.phase == "RETURNING") && !control.IsDriving)
                    phase = "제동 대기";
                // Mobile: no other vehicle's status, just which one is the passenger's.
                bool focusedMobile = mobile && pin.vehicleId == focusVehicleId;
                pin.caption.text = !mobile ? pin.vehicleId + " · " + phase :
                    focusedMobile ? pin.vehicleId + " 내 차량" : pin.vehicleId;
                if (mobile && pin.label != null)
                    pin.label.sizeDelta = new Vector2(focusedMobile ? 96 : 54, focusedMobile ? 24 : 22);
            }
            if (requestSubmit != null)
            {
                // A restarted passenger app resumes only a trip that is still going.
                if (mobile && online && submittedRequestId == null && state?.requests != null)
                {
                    var active = Array.FindLast(state.requests, r => r.owner_id == passengerId && !IsTerminal(r.status));
                    if (active != null) { submittedRequestId = active.id; lastMobileStatus = active.status; }
                }
                if (!submitting && online && pendingRequestJson != null && pendingRequestRun != map.RunId)
                { ClearPendingRequest(); requestStatus.text = "서버 세션이 바뀌었어요. 다시 호출해 주세요"; }
                if (mobile) RefreshMobileSheet(state, online);
                else RefreshOperatorRequest(state, online);
            }
            if (mobile) RefreshPassengerFocus(state, online);
            session.text = mobile ? MobileFooter : $"v{Application.version}";
            int connectedCount = 0;
            if (!mobile && OperatorControls != null)
            {
                var controls=OperatorControls;
                for(int i=0;i<vehicleButtons.Length;i++)
                {
                    string id="V0"+(i+1); bool bound=controls.HasVehicle(id);
                    vehicleButtons[i].interactable=bound;
                    // In the fleet view every vehicle has its own pane, so no card reads as "selected".
                    bool selected=!controls.FleetView && controls.SelectedVehicle?.OperatorVehicleId==id;
                    vehicleButtons[i].SetIsOnWithoutNotify(selected);
                    automaticClients.TryGetValue(id, out var vehicleClient);
                    bool connected = vehicleClient != null && vehicleClient.Connected;
                    if (connected) connectedCount++;
                    fleetCards[i].text = (selected ? "선택됨 · " : "") + (connected ? "제어 연결됨" : "제어 미연결");
                    if (fleetDetails != null) fleetDetails[i].text = vehicleClient != null
                        ? vehicleClient.Status : "—";
                    var serverVehicle=online && state?.vehicles!=null ? Array.Find(state.vehicles,v=>v.id==id) : null;
                    bool hasBattery = serverVehicle != null && !float.IsNaN(serverVehicle.soc) && !float.IsInfinity(serverVehicle.soc);
                    // A Play-mode script reload can retain the old cards while new
                    // UI fields deserialize as empty arrays. Keep those cards usable.
                    var battery = batteryIndicators != null && i < batteryIndicators.Length ? batteryIndicators[i] : null;
                    var batteryLabel = batteryLabels != null && i < batteryLabels.Length ? batteryLabels[i] : null;
                    if (battery != null) battery.gameObject.SetActive(hasBattery);
                    if (batteryLabel != null) batteryLabel.text = hasBattery ? $"{Mathf.Clamp01(serverVehicle.soc) * 100:F0}%" : "—";
                    if (hasBattery && battery != null)
                    {
                        battery.SetValueWithoutNotify(Mathf.Clamp01(serverVehicle.soc));
                        if (battery.fillRect != null && battery.fillRect.TryGetComponent<Image>(out var fillImage))
                        {
                            fillImage.enabled = battery.value > 0f;
                            fillImage.color = serverVehicle.soc < .15f ? FixtureUiPalette.Amber : FixtureUiPalette.Green;
                        }
                    }
                    if(connected && serverVehicle!=null && fleetDetails!=null)
                    {
                        var label=serverVehicle.phase=="CHARGING"?"충전 중":serverVehicle.phase=="RETURNING"?"차고 복귀":
                            serverVehicle.phase=="READY"?"대기":serverVehicle.phase=="TO_PICKUP"?"픽업 이동":
                            serverVehicle.phase=="TO_DROPOFF"?"운송 중":serverVehicle.phase=="MANEUVER"?"회차 중":serverVehicle.phase;
                        fleetDetails[i].text=label;
                        fleetDetails[i].color=serverVehicle.soc<.15f?new Color(.8f,.15f,.12f):FixtureUiPalette.Muted;
                    }
                    if (fleetRoutes != null && i < fleetRoutes.Length)
                        fleetRoutes[i].text = serverVehicle == null ? "" : VehicleJourney(serverVehicle, state);
                    if (routeOverlays != null && i < routeOverlays.Length)
                        routeOverlays[i].SetRoute(worldCamera, serverVehicle?.mission_id,
                            serverVehicle?.route_unity, serverVehicle?.route_progress_m ?? 0,
                            serverVehicle != null && serverVehicle.observation_fresh &&
                            serverVehicle.phase != "READY" && serverVehicle.phase != "CHARGING");
                    ApplyFleetCardPalette(i, selected, hasBattery && serverVehicle.soc < .15f);
                }
            }
            if (statCards != null) statCards[0].text = connectedCount + " / " + vehicleButtons.Length;
            if (state == null || !online)
            {
                if (statCards != null) for (int i = 1; i < statCards.Length; i++) statCards[i].text = "—";
                if (queue != null) queue.text = "연결 대기";
                if (metrics != null) metrics.text = "연결 대기";
                return;
            }
            RefreshOperationLog(state);
            int queued = state.queue == null ? 0 : state.queue.Length;
            if(dispatchDropdown != null)
            {
                dispatchDropdown.interactable = !changingDispatch && online;
                if(!changingDispatch) dispatchDropdown.SetValueWithoutNotify(state.dispatch=="greedy"?1:0);
            }
            if (plannerDropdown != null)
            {
                plannerDropdown.interactable = !changingPlanner && online;
                if (!changingPlanner) plannerDropdown.SetValueWithoutNotify(state.planner == "dijkstra" ? 1 : 0);
            }
            if(metrics!=null) metrics.text = mobile ? $"차량 {map.VehicleCount}대, 대기 {queued}건, 완료 {map.Completed}건" :
                $"차량   {map.VehicleCount} / 3       대기 요청   {queued}       운송 완료   {map.Completed}       충전 중   {Array.FindAll(state.vehicles, v => v.phase == "CHARGING").Length}";
            if (!mobile)
            {
                if(statCards!=null) { statCards[1].text=queued.ToString(); statCards[2].text=map.Completed.ToString(); statCards[3].text=state.vehicles == null ? "—" : Array.FindAll(state.vehicles,v=>v.phase=="CHARGING").Length.ToString(); }
                if(queue!=null) queue.text=queued==0 ? "대기 없음" : $"대기 요청 {queued}건";
            }
        }

        private string LandmarkName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "거점";
            var stop = map?.Document?.stops == null ? null : Array.Find(map.Document.stops, a => a.landmark_id == id);
            if (stop != null) return stop.name.Replace(" 후보", "");
            var hub = map?.Document?.hubs == null ? null : Array.Find(map.Document.hubs, a => a.id == id);
            return hub?.name ?? id;
        }

        private string VehicleJourney(CampusServerMap.Vehicle vehicle, CampusServerMap.SharedState state)
        {
            if (vehicle.phase == "READY" || vehicle.phase == "CHARGING") return vehicle.home_name;
            var order = state?.requests == null ? null : Array.Find(state.requests, r => r.id == vehicle.request_id);
            if (order != null)
            {
                if (vehicle.phase == "RETURNING" || vehicle.phase == "RETURN_PENDING" ||
                    vehicle.transport_phase == "RETURNING" || vehicle.transport_phase == "RETURN_PENDING")
                    return LandmarkName(order.dropoff_landmark_id) + " → " + vehicle.home_name;
                return LandmarkName(order.pickup_landmark_id) + " → " + LandmarkName(order.dropoff_landmark_id);
            }
            return string.IsNullOrEmpty(vehicle.destination) ? "" : "현재 위치 → " + LandmarkName(vehicle.destination);
        }

        private void CreateMapPin(Transform target, string title, string vehicleId, Color color)
        {
            var pin = new MapPin { target = target, vehicleId = vehicleId };
            pin.root = FixtureUiFactory.Rect(safeRoot, "Map Pin " + (vehicleId ?? title), Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            bool vehicle = vehicleId != null;
            var dotSize = mobile && !vehicle ? 5f : 6f;
            var dot = FixtureUiFactory.Rect(pin.root, "Position", Vector2.zero, Vector2.zero, new Vector2(-dotSize, -dotSize), new Vector2(dotSize, dotSize));
            pin.dot = dot;
            // Mobile shows the vehicle model itself; the dot would cover it.
            if (mobile && vehicle) dot.gameObject.SetActive(false);
            var pointImage = Surface(dot, mobile && !vehicle ? FixtureUiPalette.Blue : color);
            if (pointSprite == null)
            {
                var texture = new Texture2D(24, 24, TextureFormat.RGBA32, false);
                texture.name = "Map point";
                for (int y = 0; y < 24; y++) for (int x = 0; x < 24; x++)
                    texture.SetPixel(x, y, new Color(1, 1, 1,
                        Mathf.Clamp01(11.5f - Vector2.Distance(new Vector2(x, y), new Vector2(11.5f, 11.5f)))));
                texture.Apply();
                pointSprite = Sprite.Create(texture, new Rect(0, 0, 24, 24), Vector2.one * .5f);
            }
            pointImage.sprite = pointSprite; pointImage.type = Image.Type.Simple;
            var outline = dot.gameObject.AddComponent<Outline>(); outline.effectColor = Color.white; outline.effectDistance = mobile && !vehicle ? new Vector2(1.5f, -1.5f) : new Vector2(2, -2);
            if (mobile && !vehicle)
            {
                var dotShadow = dot.gameObject.AddComponent<Shadow>();
                dotShadow.effectColor = new Color(.06f, .14f, .25f, .24f);
                dotShadow.effectDistance = new Vector2(0, -1.5f);
            }
            pin.leader = FixtureUiFactory.Rect(pin.root, "Leader", Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Surface(pin.leader, color, false);
            pin.leader.pivot = new Vector2(0, .5f);
            var caption = vehicle ? title : title.Replace("운동장 서쪽 비룡주차장", "운동장").Replace(" 허브", "");
            if (mobile && vehicle)
            {
                pin.label = FixtureUiFactory.Rect(pin.root, "Badge", Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(54, 22));
                pin.label.pivot = Vector2.zero;
                var background = Surface(pin.label, new Color(1f, 1f, 1f, .94f));
                var border = pin.label.gameObject.AddComponent<Outline>();
                border.effectColor = new Color(.06f, .14f, .25f, .14f);
                border.effectDistance = new Vector2(1, -1);
                var shadow = pin.label.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(.06f, .14f, .25f, .18f);
                shadow.effectDistance = new Vector2(0, -2.5f);
                var badgeDot = FixtureUiFactory.Rect(pin.label, "Dot", new Vector2(0, .5f), new Vector2(0, .5f),
                    new Vector2(7, -4), new Vector2(15, 4));
                var badgeDotImg = Surface(badgeDot, color);
                badgeDotImg.sprite = pointSprite;
                badgeDotImg.type = Image.Type.Simple;
                var textRect = FixtureUiFactory.Rect(pin.label, "Name", Vector2.zero, Vector2.one,
                    new Vector2(19, 0), new Vector2(-6, 0));
                var text = FixtureUiFactory.Text(textRect, "Label", caption, 11, FixtureUiPalette.Ink, TextAnchor.MiddleLeft, FontStyle.Bold);
                pin.caption = text;
            }
            else if (mobile)
            {
                float width = Mathf.Clamp(caption.Length * 11 + 16, 44, 110);
                pin.label = FixtureUiFactory.Rect(pin.root, "Badge", Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(width, 20));
                pin.label.pivot = Vector2.zero;
                Surface(pin.label, new Color(1f, 1f, 1f, .90f));
                var border = pin.label.gameObject.AddComponent<Outline>();
                border.effectColor = new Color(.06f, .14f, .25f, .12f);
                border.effectDistance = new Vector2(1, -1);
                var shadow = pin.label.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(.06f, .14f, .25f, .14f);
                shadow.effectDistance = new Vector2(0, -1.5f);
                var text = FixtureUiFactory.Text(pin.label, "Name", caption, 10, FixtureUiPalette.Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
                pin.caption = text;
            }
            else
            {
                float width = vehicle ? 132 : Mathf.Clamp(caption.Length * 12 + 30, 72, 190);
                pin.label = FixtureUiFactory.Rect(pin.root, "Badge", Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(width, mobile ? 24 : 28));
                pin.label.pivot = Vector2.zero;
                var background = Surface(pin.label, vehicle ? color : Color.white);
                var shadow = pin.label.gameObject.AddComponent<Shadow>(); shadow.effectColor = new Color(.06f, .14f, .25f, .16f); shadow.effectDistance = new Vector2(0, -2);
                var text = FixtureUiFactory.Text(pin.label, "Name", caption, mobile ? 11 : 12, vehicle ? Color.white : FixtureUiPalette.Ink, TextAnchor.MiddleCenter, vehicle ? FontStyle.Bold : FontStyle.Normal);
                pin.caption = text;
                if (vehicle)
                {
                    background.raycastTarget = true;
                    var button = pin.label.gameObject.AddComponent<Button>(); button.targetGraphic = background;
                    button.onClick.AddListener(() => OperatorControls?.SelectVehicle(vehicleId));
                }
            }
            if (!vehicle && !mobile)
            {
                var hit = FixtureUiFactory.Rect(pin.root, "Hub Hit Area", Vector2.zero, Vector2.zero,
                    new Vector2(-16, -16), new Vector2(16, 16));
                Surface(hit, Color.clear).raycastTarget = true;
                var button = hit.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => selectedHub = selectedHub == pin ? null : pin);
                var events = hit.gameObject.AddComponent<EventTrigger>();
                var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                enter.callback.AddListener(_ => pin.hovered = true);
                var leave = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
                leave.callback.AddListener(_ => pin.hovered = false);
                events.triggers.Add(enter); events.triggers.Add(leave);
            }
            pin.label.gameObject.SetActive(vehicle);
            pin.leader.gameObject.SetActive(vehicle);
            // Vehicles get first choice of label positions; hub labels yield when colocated.
            if (vehicle) mapPins.Insert(0, pin); else mapPins.Add(pin);
        }

        // Presentation only: each local model plays back the poses the server reports for it.
        // Samples are stamped with when the server built them (request midpoint minus the pose age),
        // not when they happened to arrive, so network jitter does not become speed changes or jumps.
        // A per-vehicle playback clock runs a little behind the newest sample and is time-warped
        // (at most +-20 % speed) toward its target delay instead of being reset, so corrections are
        // gradual. Height comes from the road/terrain; heading from the server pose when known.
        private struct MobileSample { public Vector3 position; public float time, yaw; public bool hasYaw; }
        private sealed class MobileVehicleView
        {
            public Transform root; public float lift; public bool placed;
            public readonly List<MobileSample> samples = new List<MobileSample>(12);
            public float interval = 1f, jitter = .2f;   // smoothed sample spacing and its deviation
            public float playback = float.NaN;           // local clock that plays the samples back
        }
        private readonly Dictionary<string, MobileVehicleView> mobileVehicleViews = new Dictionary<string, MobileVehicleView>();
        private readonly RaycastHit[] groundHits = new RaycastHit[8];
        private CampusServerMap.SharedState lastMobileState;
        private string focusVehicleId;

        private float GroundHeight(Vector3 point)
        {
            int count = Physics.RaycastNonAlloc(point + Vector3.up * 60, Vector3.down, groundHits, 200, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NaN, nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var body = groundHits[i].collider.attachedRigidbody;
                if (body != null && mobileBodies.ContainsKey(body)) continue;   // not a vehicle
                if (groundHits[i].distance < nearest) { nearest = groundHits[i].distance; best = groundHits[i].point.y; }
            }
            return best;
        }

        private void UpdateMobileVehicles()
        {
            var state = map?.LatestState;
            var vehicles = state?.vehicles;
            if (vehicles == null || !string.IsNullOrEmpty(map.LastError)) return;
            bool fresh = !ReferenceEquals(state, lastMobileState);
            lastMobileState = state;
            float dt = Time.unscaledDeltaTime, turn = 1 - Mathf.Exp(-10f * dt), built = map.LatestStateBuiltAt;
            foreach (var pair in mobileVehicleViews)
            {
                var view = pair.Value;
                if (view.root == null) continue;
                CampusServerMap.Vehicle entry = null;
                foreach (var v in vehicles) if (v.id == pair.Key) { entry = v; break; }
                if (entry == null) continue;
                var target = entry.position_unity;
                var current = view.root.position;
                var sample = new MobileSample
                {
                    position = target, time = built - Mathf.Max(0f, entry.pose_age_s),
                    yaw = entry.heading_unity_deg, hasYaw = entry.heading_known,
                };
                if (!view.placed || Flat(current - target).sqrMagnitude > 400f)
                {
                    float ground0 = GroundHeight(target);
                    target.y = float.IsNaN(ground0) ? current.y : ground0 + view.lift;
                    var rotation0 = sample.hasYaw ? Quaternion.Euler(0, sample.yaw, 0) : view.root.rotation;
                    view.root.SetPositionAndRotation(target, rotation0); view.placed = true;
                    view.samples.Clear(); view.samples.Add(sample); view.playback = sample.time;
                    continue;
                }
                if (fresh) AddMobileSample(view, sample);
                var newest = view.samples[view.samples.Count - 1];
                // Stay behind the newest sample by its spacing plus jitter, so a known next pose is
                // nearly always available; warp the clock toward that target rather than jumping.
                float delay = Mathf.Clamp(view.interval + 2f * view.jitter, .3f, 3f);
                float goal = newest.time - delay;
                if (float.IsNaN(view.playback) || Mathf.Abs(goal - view.playback) > 3f) view.playback = goal;
                else view.playback += dt * Mathf.Clamp(1f + (goal - view.playback) * .5f, .8f, 1.2f);
                view.playback = Mathf.Min(view.playback, newest.time);   // hold, never extrapolate past the server
                var shown = MobileSampleAt(view.samples, view.playback);
                var next = shown.position;
                float ground = GroundHeight(next);
                next.y = float.IsNaN(ground) ? current.y : ground + view.lift;
                var rotation = view.root.rotation;
                if (shown.hasYaw) rotation = Quaternion.Slerp(rotation, Quaternion.Euler(0, shown.yaw, 0), turn);
                else
                {
                    var travel = Flat(next - current);
                    if (travel.sqrMagnitude > 1e-6f)
                        rotation = Quaternion.Slerp(rotation, Quaternion.LookRotation(travel.normalized, Vector3.up), turn);
                }
                view.root.SetPositionAndRotation(next, rotation);
            }
        }

        private sealed class MobilePedestrianState
        {
            public Vector3 samplePos;
            public Vector3 velocity;
            public float sampleTime;
            public float yaw;
            public bool walking;
        }
        private readonly Dictionary<string, GameObject> mobilePedestrianViews = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, MobilePedestrianState> mobilePedestrianTargets = new Dictionary<string, MobilePedestrianState>();
        private GameObject mobilePedestrianPrefab;
        private float nextPedestrianSyncAt;
        private bool syncingPedestrians, lastPedestrianActive;

        private void SyncDisplayPedestrians()
        {
            if (mobile || map == null || string.IsNullOrEmpty(map.serverUrl) || syncingPedestrians) return;
            var pose = PedestrianScenarioActions.ReadActivePose?.Invoke();
            bool active = pose.HasValue;
            if (!active && !lastPedestrianActive) return;
            if (active && Time.unscaledTime < nextPedestrianSyncAt) return;
            lastPedestrianActive = active;
            nextPedestrianSyncAt = Time.unscaledTime + 0.15f;
            string json = active
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{{\"pedestrians\":[{{\"id\":\"pc_crossing\",\"x\":{0:F3},\"y\":{1:F3},\"z\":{2:F3},\"heading_deg\":{3:F2},\"walking\":true}}]}}",
                    pose.Value.position.x, pose.Value.position.y, pose.Value.position.z, pose.Value.headingDeg)
                : "{\"pedestrians\":[]}";
            StartCoroutine(PostDisplayPedestrians(json));
        }

        private IEnumerator PostDisplayPedestrians(string json)
        {
            syncingPedestrians = true;
            try
            {
                using var request = new UnityWebRequest(map.serverUrl.TrimEnd('/') + "/v1/demo/display-pedestrians", "POST");
                request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 2;
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                    Debug.LogWarning("CAMPUS_DISPLAY_PEDESTRIAN_POST_FAILED code=" + request.responseCode + " err=" + request.error);
            }
            finally { syncingPedestrians = false; }
        }

        private void UpdateMobilePedestrians()
        {
            var entries = map?.LatestState?.display_pedestrians;
            float built = map != null ? map.LatestStateBuiltAt : Time.unscaledTime;
            var seen = new HashSet<string>();
            if (entries != null)
            {
                foreach (var entry in entries)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.id)) continue;
                    seen.Add(entry.id);
                    var targetPos = new Vector3(entry.x, entry.y, entry.z);
                    float ground = GroundHeight(targetPos);
                    if (!float.IsNaN(ground)) targetPos.y = ground;
                    if (!mobilePedestrianTargets.TryGetValue(entry.id, out var state))
                    {
                        state = new MobilePedestrianState
                        {
                            samplePos = targetPos,
                            velocity = entry.walking ? Quaternion.Euler(0, entry.heading_deg, 0) * Vector3.forward * 1.3f : Vector3.zero,
                            sampleTime = built,
                            yaw = entry.heading_deg,
                            walking = entry.walking,
                        };
                        mobilePedestrianTargets[entry.id] = state;
                    }
                    else
                    {
                        if (built > state.sampleTime + 1e-3f)
                        {
                            float sampleDt = built - state.sampleTime;
                            Vector3 delta = Flat(targetPos - state.samplePos);
                            if (!entry.walking) state.velocity = Vector3.zero;
                            else if (sampleDt > .05f && sampleDt < 2f && delta.sqrMagnitude > 1e-4f)
                            {
                                Vector3 measured = Vector3.ClampMagnitude(delta / sampleDt, 3.5f);
                                state.velocity = state.velocity.sqrMagnitude > 1e-4f ? Vector3.Lerp(state.velocity, measured, .5f) : measured;
                            }
                            else if (state.velocity.sqrMagnitude < 1e-4f)
                                state.velocity = Quaternion.Euler(0, entry.heading_deg, 0) * Vector3.forward * 1.3f;
                            state.samplePos = targetPos;
                            state.sampleTime = built;
                        }
                        state.yaw = entry.heading_deg;
                        state.walking = entry.walking;
                    }
                    if (!mobilePedestrianViews.TryGetValue(entry.id, out var actor) || actor == null)
                    {
                        var prefab = mobilePedestrianPrefab != null
                            ? mobilePedestrianPrefab
                            : (mobilePedestrianPrefab = Resources.Load<GameObject>("Pedestrians/CrossingVisual"));
                        if (prefab == null) { Debug.LogWarning("CAMPUS_MOBILE_PEDESTRIAN_PREFAB_MISSING"); continue; }
                        actor = Instantiate(prefab, targetPos, Quaternion.Euler(0, entry.heading_deg, 0));
                        Debug.Log("CAMPUS_MOBILE_PEDESTRIAN_SPAWN id=" + entry.id + " pos=" + targetPos);
                        actor.name = "Mobile Display Pedestrian (" + entry.id + ")";
                        foreach (var col in actor.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                        foreach (var anim in actor.GetComponentsInChildren<Animator>(true))
                        {
                            anim.applyRootMotion = false;
                            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                            anim.SetBool("walk", entry.walking);
                            if (entry.walking)
                            {
                                int walk = Animator.StringToHash("Base Layer.Walking");
                                if (anim.HasState(0, walk)) anim.Play(walk, 0, 0);
                            }
                        }
                        mobilePedestrianViews[entry.id] = actor;
                    }
                    else
                    {
                        foreach (var anim in actor.GetComponentsInChildren<Animator>(true))
                            anim.SetBool("walk", entry.walking);
                    }
                }
            }
            var toRemove = new List<string>();
            float dt = Time.unscaledDeltaTime;
            float blend = 1f - Mathf.Exp(-8f * dt);
            float turn = 1f - Mathf.Exp(-10f * dt);
            foreach (var pair in mobilePedestrianViews)
            {
                if (!seen.Contains(pair.Key)) { if (pair.Value != null) Destroy(pair.Value); toRemove.Add(pair.Key); }
                else if (pair.Value != null && mobilePedestrianTargets.TryGetValue(pair.Key, out var state))
                {
                    float age = Mathf.Clamp(Time.unscaledTime - state.sampleTime, 0f, .6f);
                    Vector3 predictedPos = state.samplePos + state.velocity * age;
                    float ground = GroundHeight(predictedPos);
                    if (!float.IsNaN(ground)) predictedPos.y = ground;
                    Vector3 nextPos = Vector3.Lerp(pair.Value.transform.position + state.velocity * dt, predictedPos, blend);
                    nextPos.y = predictedPos.y;
                    pair.Value.transform.SetPositionAndRotation(
                        nextPos,
                        Quaternion.Slerp(pair.Value.transform.rotation, Quaternion.Euler(0, state.yaw, 0), turn));
                }
            }
            foreach (var id in toRemove) { mobilePedestrianViews.Remove(id); mobilePedestrianTargets.Remove(id); }
        }

        private static void AddMobileSample(MobileVehicleView view, MobileSample sample)
        {
            var last = view.samples[view.samples.Count - 1];
            if (sample.time <= last.time + 1e-3f)
            {
                // The pose did not get newer (reporter paused, or a reordered reply): keep time monotonic.
                if (Flat(sample.position - last.position).sqrMagnitude < 1e-4f) return;
                sample.time = last.time + .05f;
            }
            float gap = sample.time - last.time;
            if (gap < 3f)
            {
                view.jitter = Mathf.Lerp(view.jitter, Mathf.Abs(gap - view.interval), .2f);
                view.interval = Mathf.Lerp(view.interval, Mathf.Clamp(gap, .1f, 2f), .2f);
            }
            view.samples.Add(sample);
            if (view.samples.Count > 12) view.samples.RemoveAt(0);
        }

        private static MobileSample MobileSampleAt(List<MobileSample> samples, float time)
        {
            if (time <= samples[0].time) return samples[0];
            for (int i = 1; i < samples.Count; i++)
            {
                var a = samples[i - 1]; var b = samples[i];
                if (time > b.time) continue;
                float u = b.time - a.time <= 1e-4f ? 1f : (time - a.time) / (b.time - a.time);
                return new MobileSample
                {
                    position = Vector3.Lerp(a.position, b.position, u), time = time,
                    yaw = a.hasYaw && b.hasYaw ? Mathf.LerpAngle(a.yaw, b.yaw, u) : b.yaw,
                    hasYaw = b.hasYaw,
                };
            }
            return samples[samples.Count - 1];
        }

        private static Vector3 Flat(Vector3 value) { value.y = 0; return value; }

        // Mobile: every frame, keep the map centered on the shown model of the passenger's vehicle.
        private bool mobilePanning, mobileMousePanning, mobileMapNeedsReturn;
        private float mobileMapManualUntil;

        private void HandleMobileMapGestures()
        {
            if (OperatorControls == null || worldCamera == null || (settingsPanel != null && settingsPanel.IsOpen) ||
                !Application.isFocused)
            {
                mobilePanning = mobileMousePanning = false;
                return;
            }
            var rect = worldCamera.pixelRect;
            var ts = Touchscreen.current;
            if (ts != null)
            {
                UnityEngine.InputSystem.Controls.TouchControl first = null, second = null;
                int count = 0;
                foreach (var touch in ts.touches)
                {
                    if (!touch.isInProgress) continue;
                    if (!rect.Contains(touch.startPosition.ReadValue())) continue;
                    if (count == 0) first = touch;
                    else if (count == 1) second = touch;
                    count++;
                    if (count >= 2) break;
                }
                if (count >= 2)
                {
                    mobilePanning = false;
                    Vector2 p0 = first.position.ReadValue(), p1 = second.position.ReadValue();
                    Vector2 d0 = first.delta.ReadValue(), d1 = second.delta.ReadValue();
                    float prevDist = Vector2.Distance(p0 - d0, p1 - d1);
                    float currDist = Vector2.Distance(p0, p1);
                    if (prevDist > 4f && currDist > 4f && Mathf.Abs(currDist - prevDist) > .25f)
                        OperatorControls.Zoom(prevDist / currDist);
                    Vector2 midDelta = (d0 + d1) * .5f;
                    if (midDelta.sqrMagnitude > .01f) OperatorControls.Pan(midDelta);
                    mobileMapManualUntil = Time.unscaledTime + MobileMapReturnSeconds;
                    mobileMapNeedsReturn = true;
                    return;
                }
                if (count == 1)
                {
                    var phase = first.phase.ReadValue();
                    if (phase == UnityEngine.InputSystem.TouchPhase.Began)
                        mobilePanning = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject(first.touchId.ReadValue());
                    else if (mobilePanning && phase == UnityEngine.InputSystem.TouchPhase.Moved)
                    {
                        Vector2 delta = first.delta.ReadValue();
                        if (delta.sqrMagnitude > .01f)
                        {
                            OperatorControls.Pan(delta);
                            mobileMapManualUntil = Time.unscaledTime + MobileMapReturnSeconds;
                            mobileMapNeedsReturn = true;
                        }
                    }
                    else if (phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                        mobilePanning = false;
                    return;
                }
                mobilePanning = false;
            }
            var mouse = Mouse.current;
            if (mouse == null) { mobileMousePanning = false; return; }
            bool overMap = rect.Contains(mouse.position.ReadValue()) &&
                (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject());
            float wheel = mouse.scroll.ReadValue().y;
            if (overMap && wheel != 0)
            {
                OperatorControls.Zoom(Mathf.Exp(-wheel * .0015f));
                mobileMapManualUntil = Time.unscaledTime + MobileMapReturnSeconds;
                mobileMapNeedsReturn = true;
            }
            if (mouse.leftButton.wasReleasedThisFrame) mobileMousePanning = false;
            if (mouse.leftButton.wasPressedThisFrame) mobileMousePanning = overMap;
            if (mobileMousePanning && mouse.leftButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                if (delta.sqrMagnitude > .01f)
                {
                    OperatorControls.Pan(delta);
                    mobileMapManualUntil = Time.unscaledTime + MobileMapReturnSeconds;
                    mobileMapNeedsReturn = true;
                }
            }
        }

        private void TrackFocusedVehicle()
        {
            if (OperatorControls == null || Time.unscaledTime < mobileMapManualUntil) return;
            if (focusVehicleId != null && string.IsNullOrEmpty(map?.LastError))
            {
                if (mobileVehicleViews.TryGetValue(focusVehicleId, out var view) && view.root != null && view.placed)
                {
                    OperatorControls.TrackMapPoint(view.root.position, PassengerViewMeters, true);
                    mobileMapNeedsReturn = false;
                }
            }
            else if (focusVehicleId == null && mobileMapNeedsReturn)
            {
                OperatorControls.TrackMapPoint(framingBounds.center, fittedSize);
                mobileMapNeedsReturn = false;
            }
        }

        // The current step's dot grows (and its halo fades in) over a short ease instead of jumping.
        private void AnimateMobileSteps()
        {
            if (mobileStepDots == null) return;
            float t = 1 - Mathf.Exp(-12f * Time.unscaledDeltaTime);
            for (int i = 0; i < mobileStepDots.Length; i++)
            {
                bool current = i == mobileCurrentStep;
                var dot = mobileStepDots[i].rectTransform;
                dot.localScale = Vector3.Lerp(dot.localScale, Vector3.one * (current ? CurrentStepScale : 1f), t);
                var halo = mobileStepHalos[i].rectTransform;
                halo.localScale = Vector3.Lerp(halo.localScale, Vector3.one * (current ? CurrentHaloScale : 0f), t);
            }
        }

        private void LateUpdate()
        {
            if (mobile) { HandleMobileMapGestures(); UpdateMobileVehicles(); UpdateMobilePedestrians(); TrackFocusedVehicle(); AnimateMobileSteps(); }
            else SyncDisplayPedestrians();
            if (worldCamera == null || safeRoot == null) return;
            // Map-projected overlays belong to the single overview camera only.
            bool overview = OperatorControls == null || !OperatorControls.IsFollowing && !OperatorControls.FleetView;
            if (crowdOverlay != null) crowdOverlay.ShowOverview = overview;
            if (lastScreenSize != new Vector2Int(Screen.width, Screen.height) || lastSafeArea != Screen.safeArea)
            {
                Canvas.ForceUpdateCanvases();
                RefreshViewport();
            }
            var projectionCamera = worldCamera;
            var view = MapViewport;
            bool inset = !mobile && OperatorControls != null && (OperatorControls.IsFollowing || OperatorControls.FleetView);
            if (inset && OperatorControls.OverviewCamera != null)
            {
                projectionCamera = OperatorControls.OverviewCamera;
                var screenRect = OperatorControls.OverviewScreenRect;
                var safe = Screen.safeArea;
                view = new Rect((screenRect.x * Screen.width - safe.x) / safe.width,
                    (screenRect.y * Screen.height - safe.y) / safe.height,
                    screenRect.width * Screen.width / safe.width, screenRect.height * Screen.height / safe.height);
            }
            if (routeOverlays != null)
            {
                var area = MapViewport;
                for (int i = 0; i < routeOverlays.Length; i++)
                {
                    var overlay = routeOverlays[i];
                    if (overlay == null) continue;
                    overlay.SetProjectionCamera(projectionCamera);
                    overlay.ShowOverview = overview || inset && (OperatorControls.FleetView ||
                        OperatorControls.SelectedVehicle?.OperatorVehicleId == "V0" + (i + 1));
                    var clip = (RectTransform)overlay.transform.parent;
                    if (mobile)
                    {
                        clip.anchorMin = new Vector2(view.x, view.y);
                        clip.anchorMax = new Vector2(view.xMax, view.yMax);
                    }
                    else
                    {
                        clip.anchorMin = new Vector2((view.x - area.x) / area.width, (view.y - area.y) / area.height);
                        clip.anchorMax = new Vector2((view.xMax - area.x) / area.width, (view.yMax - area.y) / area.height);
                    }
                    clip.offsetMin = clip.offsetMax = Vector2.zero;
                }
            }
            if (overviewInset != null)
            {
                var texture = inset ? OperatorControls.OverviewTexture : null;
                overviewInset.gameObject.SetActive(texture != null);
                if (texture != null)
                {
                    var area = MapViewport;
                    overviewInset.anchorMin = new Vector2((view.x - area.x) / area.width, (view.y - area.y) / area.height);
                    overviewInset.anchorMax = new Vector2((view.xMax - area.x) / area.width, (view.yMax - area.y) / area.height);
                    overviewInset.offsetMin = overviewInset.offsetMax = Vector2.zero;
                    if (overviewInsetImage.texture != texture) overviewInsetImage.texture = texture;
                }
            }
            if (inset && overviewCaption != null && desktopMap != null)
            {
                var captionRect = (RectTransform)overviewCaption.transform.parent;
                var area = MapViewport;
                captionRect.anchorMin = captionRect.anchorMax = new Vector2(
                    (view.x - area.x) / area.width, (view.yMax - area.y) / area.height);
                captionRect.offsetMin = new Vector2(2, -22);
                captionRect.offsetMax = new Vector2(desktopMap.rect.width * view.width / area.width - 2, -2);
            }
            var size = safeRoot.rect.size;
            var bounds = new Rect(view.x * size.x + 8, view.y * size.y + 8, view.width * size.x - 16, view.height * size.y - 16);
            placedLabels.Clear();
            // Vehicle labels keep clear of the view mode switch in the map's bottom-right corner.
            if (viewModeSurfaces != null)
                placedLabels.Add(new Rect(view.xMax * size.x - ViewModeSwitchSize.x - 12, view.y * size.y,
                    ViewModeSwitchSize.x + 12, ViewModeSwitchSize.y + 12));
            foreach (var pin in mapPins)
            {
                // Fleet badges remain visible in the PC overview independently
                // of optional hub/debug markers. Follow view stays unobstructed.
                bool fleetOverview = !mobile && pin.vehicleId != null && (overview || inset);
                if ((inset && (pin.vehicleId == null || !OperatorControls.FleetView && pin.vehicleId != OperatorControls.SelectedVehicle?.OperatorVehicleId)) || (!mobile && !showWorldMarkers && !fleetOverview) || pin.target == null)
                { pin.root.gameObject.SetActive(false); pin.hovered = false; continue; }
                var position = pin.target.position;
                if (mobile && pin.vehicleId != null)
                {
                    var entry = map.LatestState?.vehicles == null ? null : Array.Find(map.LatestState.vehicles, v => v.id == pin.vehicleId);
                    if (entry == null || !string.IsNullOrEmpty(map.LastError)) { pin.root.gameObject.SetActive(false); continue; }
                    // The tag rides on the shown model (same smoothing as the map camera), not the raw poll.
                    bool placed = mobileVehicleViews.TryGetValue(pin.vehicleId, out var shown) && shown.placed;
                    if (!placed) { position = entry.position_unity; position.y = pin.target.position.y; }
                }
                var point = projectionCamera.WorldToViewportPoint(position);
                bool visible = point.z > 0 && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
                pin.root.gameObject.SetActive(visible);
                if (!visible) { pin.hovered = false; continue; }
                var anchor = view.position + Vector2.Scale(new Vector2(point.x, point.y), view.size);
                pin.root.anchorMin = pin.root.anchorMax = anchor;
                var origin = Vector2.Scale(anchor, size);
                bool mobileHubOverview = mobile && pin.vehicleId == null && focusVehicleId == null;
                bool showLabel = !inset && (pin.vehicleId != null || mobileHubOverview || (!mobile && (pin.hovered || selectedHub == pin)));
                pin.label.gameObject.SetActive(showLabel);
                pin.leader.gameObject.SetActive(showLabel && !mobile);
                if (!showLabel) continue;
                var labelSize = pin.label.rect.size;
                Rect candidate = default;
                if (mobile && pin.vehicleId != null)
                {
                    // Place mobile vehicle pill behind/beside the vehicle so it never covers the planned route ahead.
                    var ahead = projectionCamera.WorldToViewportPoint(position + pin.target.forward * 5f);
                    var fwdScreen = Vector2.Scale(new Vector2(ahead.x - point.x, ahead.y - point.y), Vector2.Scale(view.size, size));
                    var back = fwdScreen.sqrMagnitude > 1f ? -fwdScreen.normalized : Vector2.up;
                    var side = new Vector2(-back.y, back.x);
                    for (int attempt = 0; attempt < 7; attempt++)
                    {
                        var dir = attempt switch
                        {
                            0 => back,
                            1 => (back + side).normalized,
                            2 => (back - side).normalized,
                            3 => side,
                            4 => -side,
                            5 => Vector2.up,
                            _ => Vector2.down,
                        };
                        float clearance = 22f + Mathf.Abs(dir.x) * labelSize.x * .5f + Mathf.Abs(dir.y) * labelSize.y * .5f;
                        var center = origin + dir * clearance;
                        candidate = new Rect(
                            Mathf.Clamp(center.x - labelSize.x * .5f, bounds.xMin, bounds.xMax - labelSize.x),
                            Mathf.Clamp(center.y - labelSize.y * .5f, bounds.yMin, bounds.yMax - labelSize.y),
                            labelSize.x, labelSize.y);
                        bool overlap = false;
                        foreach (var used in placedLabels) if (used.Overlaps(candidate)) { overlap = true; break; }
                        if (!overlap) break;
                    }
                }
                else if (mobileHubOverview)
                {
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        float dy = attempt switch { 0 => 10f, 1 => -labelSize.y - 10f, 2 => 34f, _ => -labelSize.y - 34f };
                        candidate = new Rect(
                            Mathf.Clamp(origin.x - labelSize.x * .5f, bounds.xMin, bounds.xMax - labelSize.x),
                            Mathf.Clamp(origin.y + dy, bounds.yMin, bounds.yMax - labelSize.y),
                            labelSize.x, labelSize.y);
                        bool overlap = false;
                        foreach (var used in placedLabels) if (used.Overlaps(candidate)) { overlap = true; break; }
                        if (!overlap) break;
                    }
                }
                else
                {
                    // Bounded placement search, no per-frame collections or scene scans.
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        float dx = attempt % 2 == 0 ? 12 : -labelSize.x - 12;
                        float dy = 12 + (attempt / 2) * 32;
                        if (attempt % 4 >= 2) dy = -dy;
                        candidate = new Rect(Mathf.Clamp(origin.x + dx, bounds.xMin, bounds.xMax - labelSize.x),
                            Mathf.Clamp(origin.y + dy, bounds.yMin, bounds.yMax - labelSize.y), labelSize.x, labelSize.y);
                        bool overlap = false;
                        foreach (var used in placedLabels) if (used.Overlaps(candidate)) { overlap = true; break; }
                        if (!overlap) break;
                    }
                }
                pin.label.anchoredPosition = candidate.position - origin;
                placedLabels.Add(new Rect(candidate.x - 3, candidate.y - 3, candidate.width + 6, candidate.height + 6));
                if (!mobile)
                {
                    var end = new Vector2(Mathf.Clamp(origin.x, candidate.xMin, candidate.xMax), Mathf.Clamp(origin.y, candidate.yMin, candidate.yMax)) - origin;
                    pin.leader.sizeDelta = new Vector2(end.magnitude, 1.5f);
                    pin.leader.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(end.y, end.x) * Mathf.Rad2Deg);
                }
            }
        }

        private void OnDestroy()
        {
            foreach (var renderer in mobileHiddenRenderers) if (renderer != null) renderer.enabled = true;
            foreach (var pair in mobileBodies) if (pair.Key != null) pair.Key.isKinematic = pair.Value;
            foreach(var client in automaticClients.Values) if(client!=null) client.enabled=false;
            if (OperatorControls != null) { OperatorControls.ShowMap(); OperatorControls.enabled=false; }
            if (worldCamera != null)
            {
                worldCamera.rect = previousViewport;
                worldCamera.orthographic = wasOrthographic;
                worldCamera.orthographicSize = cameraSize;
                worldCamera.aspect = cameraAspect;
                worldCamera.enabled = wasEnabled;
                worldCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                worldCamera.gameObject.SetActive(wasActive);
            }
            if (previousCamera != null) previousCamera.enabled = previousCameraEnabled;
            foreach (var camera in suspendedCameras) if (camera != null) camera.enabled = true;
            if (map != null) map.showStatus = true;
            if (canvasRoot != null) Destroy(canvasRoot);
        }
    }
}
