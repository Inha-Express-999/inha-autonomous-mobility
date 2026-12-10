using System;
using System.Collections;
using InhaExpress.Client.Domain;
using InhaExpress.Client.Networking;
using InhaExpress.Client.MapClient;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace InhaExpress.Client.Presentation
{
    public sealed class ClientBootstrap : MonoBehaviour
    {
        [SerializeField] private string worldScenePath = "Assets/CampusSim/Scenes/CampusWorld.unity";
        [SerializeField] private string roleScenePath;
        [SerializeField] private ClientRole clientRole;
        [SerializeField] private bool useFixture = true;
        [SerializeField] private bool autoStartLocalServer = true;

        private static ClientBootstrap instance;
        // The mobile preview window is sized once per app launch; a settings restart keeps its size and position.
        private static bool windowSized;
        private string bootScenePath;
        public ClientRuntimeHost Runtime { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            windowSized = false;
        }

        public string WorldScenePath => worldScenePath;
        public string RoleScenePath => roleScenePath;

        private void Awake()
        {
#if UNITY_EDITOR
            // MCP queries and Editor tools must not stall the mobile bootstrap between frames.
            Application.runInBackground = true;
#elif UNITY_STANDALONE
            // The shared world and transport must keep updating while the web dashboard has focus.
            if (clientRole == ClientRole.PC_Operator) Application.runInBackground = true;
#endif
            if (instance != null && instance != this)
            {
                enabled = false;
                Destroy(gameObject);
                return;
            }
            instance = this;
            // Remember the bootstrap scene before DontDestroyOnLoad moves this object out of it.
            bootScenePath = gameObject.scene.path;
            DontDestroyOnLoad(gameObject);
        }

        /// <summary>
        /// Settings → restart: drop the loaded world/role scenes and this persistent object, then reload the
        /// bootstrap scene so the startup screen runs again. A PC keeps the local server it launched.
        /// </summary>
        public static bool Restart()
        {
            var current = instance;
            if (current == null || string.IsNullOrEmpty(current.bootScenePath)) return false;
            string path = current.bootScenePath;
            Debug.Log("CAMPUS_CLIENT_RESTART scene=" + path);
            if (current.TryGetComponent<DesktopServerLauncher>(out var launcher)) launcher.RetainServerForRestart();
            current.StopAllCoroutines();
            instance = null;
            Destroy(current.gameObject);
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(path, LoadSceneMode.Single);
#endif
            return true;
        }

        private IEnumerator Start()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--mobile-preview") >= 0)
            {
                clientRole = ClientRole.Mobile_Passenger;
                roleScenePath = "Assets/CampusSim/Scenes/Mobile_Passenger.unity";
                useFixture = false;
            }
            bool mobile = clientRole == ClientRole.Mobile_Passenger;
            ClientServerSettings.MobileMode = mobile && !useFixture;
#if UNITY_STANDALONE
            if (ClientServerSettings.MobileMode && !windowSized &&
                Array.IndexOf(Environment.GetCommandLineArgs(), "-screen-width") < 0)
                Screen.SetResolution(390, 844, FullScreenMode.Windowed);
            windowSized = true;
#endif
            var screen = ClientStartupScreen.Create(transform, mobile);
            screen.Show("시작 준비 중…", 5);
            yield return null;
            DesktopServerLauncher launcher = null;
            if (!useFixture && autoStartLocalServer && !mobile)
            {
                launcher = gameObject.AddComponent<DesktopServerLauncher>();
                launcher.showStatus = false;
                StartCoroutine(launcher.EnsureRunning());
                while (launcher.IsStarting)
                {
                    screen.Show(ServerLaunchHeading(launcher), launcher.IsLaunchingLocalServer ? 30 : 15);
                    yield return null;
                }
                // Each PC boot starts a fresh run, before the world and its vehicles connect.
                if (launcher.Ready)
                {
                    screen.Show("서버 초기화 중…", 35);
                    yield return ResetServerForBoot(launcher.serverUrl);
                }
            }

            screen.Show("캠퍼스 지도 로딩 중…", 40);
            yield return LoadAdditiveSceneIfNeeded(worldScenePath);
            screen.Show(mobile ? "승객 화면 로딩 중…" : "관제 화면 로딩 중…", 55);
            yield return LoadAdditiveSceneIfNeeded(roleScenePath);
            if (!useFixture)
            {
                CampusServerMap map;
                while ((map = FindFirstObjectByType<CampusServerMap>()) == null)
                {
                    screen.Show("캠퍼스 지도 로딩 중…", 60);
                    yield return null;
                }
                map.showStatus = false;
                if (map.Document == null)
                {
                    screen.Show("캠퍼스 지도를 불러올 수 없습니다", 60, map.LastError);
                    yield break;
                }
                yield return WaitForServer(screen, map, launcher, mobile);
                screen.Show("화면 준비 중…", 95);
                yield return null;
                var hud = gameObject.AddComponent<WebClientHud>();
                hud.Initialize(map, mobile);
            }
            else StartFixture();

            screen.Show("준비 완료", 100);
            yield return null;
            CloseStartup(screen);
        }

        // New run with default policies (Greedy dispatch, A*) and the default shared time/weather.
        // A failure is logged and boot continues with the server as it is.
        private static IEnumerator ResetServerForBoot(string serverUrl)
        {
            using (var request = new UnityWebRequest(serverUrl.TrimEnd('/') + "/v1/demo/reset?defaults=true", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(new byte[0]);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = 10;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success) Debug.Log("CAMPUS_BOOT_SERVER_RESET ok");
                else Debug.LogWarning("CAMPUS_BOOT_SERVER_RESET failed: " + request.error + " " + request.downloadHandler?.text);
            }
        }

        private static string ServerLaunchHeading(DesktopServerLauncher launcher) =>
            launcher.IsLaunchingLocalServer ? "서버 실행 중…" : "실행 중인 서버 확인 중…";

        private IEnumerator WaitForServer(ClientStartupScreen screen, CampusServerMap map,
            DesktopServerLauncher launcher, bool mobile)
        {
            // Mobile: find the PC server on the same Wi-Fi when there is no saved address or it stops answering.
            var discovery = mobile ? new LanServerDiscovery() : null;
            float nextSearchAt = 0;
            bool searching = false;
            // PC only: retry the local server. Mobile keeps searching by itself.
            screen.ConfigureRetry(() => { if (launcher != null) StartCoroutine(launcher.EnsureRunning()); });

            while (map.LatestState == null || map.IsFetchingInitialState || !string.IsNullOrEmpty(map.LastError) ||
                (launcher != null && !launcher.Ready))
            {
                bool waitingForServer = !string.IsNullOrEmpty(map.LastError);
                if (discovery != null && !searching && waitingForServer && Time.unscaledTime >= nextSearchAt)
                {
                    searching = true;
                    StartCoroutine(discovery.Search());
                }
                if (searching && !discovery.Running)
                {
                    // Read the result even when the search finished within a single frame.
                    searching = false;
                    nextSearchAt = Time.unscaledTime + 5f;
                    if (discovery.FoundUrl != null)
                    {
                        Debug.Log("CAMPUS_LAN_DISCOVERY_FOUND url=" + discovery.FoundUrl + " probed=" + discovery.Probed);
                        if (!string.IsNullOrEmpty(map.LastError))
                        {
                            try { map.ConnectToServer(discovery.FoundUrl); }
                            catch (ArgumentException failure) { Debug.LogWarning("CAMPUS_LAN_DISCOVERY_REJECTED " + failure.Message); }
                        }
                    }
                    else Debug.Log("CAMPUS_LAN_DISCOVERY_NOT_FOUND probed=" + discovery.Probed + "/" + discovery.Total);
                }

                if (mobile && waitingForServer)
                    screen.Show("서버 찾는 중…", 65);
                else if (launcher != null && launcher.IsStarting)
                    screen.Show(ServerLaunchHeading(launcher), 65);
                else if (launcher != null && !launcher.Ready)
                    screen.Show("PC 서버 시작 확인", 65, launcher.Status, true);
                else if (waitingForServer)
                    screen.Show("서버 연결 확인", 65, map.LastError, launcher != null);
                else if (map.IsFetchingInitialState)
                    screen.Show("첫 운행 상태 수신 중…", 85);
                else
                    screen.Show("서버 연결 중…", 70);
                yield return null;
            }
        }

        private static void CloseStartup(ClientStartupScreen screen)
        {
            screen.gameObject.SetActive(false);
            Destroy(screen.gameObject);
        }

        private void StartFixture()
        {
            Runtime = gameObject.AddComponent<ClientRuntimeHost>();
            string subscriber = clientRole == ClientRole.Mobile_Passenger ? FixtureScenario.PassengerId : null;
            Runtime.Initialize(clientRole, new FixtureClientDataSource(clientRole, Application.version, subscriber), subscriber);
            int boundViews = 0;
            foreach (var root in SceneManager.GetSceneByPath(roleScenePath).GetRootGameObjects())
                foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component is IClientView view)
                    {
                        view.Bind(Runtime);
                        boundViews++;
                    }
            if (boundViews == 0) throw new InvalidOperationException("The role scene has no client view. Configure Fixture HUD first.");
            Runtime.StartSource();
        }

        private void OnDestroy() { if (instance == this) instance = null; }

        public void Configure(string worldPath, string rolePath)
        {
            worldScenePath = worldPath;
            roleScenePath = rolePath;
        }

        private static IEnumerator LoadAdditiveSceneIfNeeded(string scenePath)
        {
            if (string.IsNullOrWhiteSpace(scenePath))
            {
                throw new InvalidOperationException("A bootstrap scene path is not configured.");
            }

            if (SceneManager.GetSceneByPath(scenePath).isLoaded)
            {
                yield break;
            }

#if UNITY_EDITOR
            var operation = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                scenePath, new LoadSceneParameters(LoadSceneMode.Additive));
#else
            var operation = SceneManager.LoadSceneAsync(scenePath, LoadSceneMode.Additive);
#endif
            if (operation == null)
            {
                throw new InvalidOperationException(
                    $"Unable to load '{scenePath}'. Add the scene to the target build profile.");
            }

            yield return operation;
        }
    }
}
