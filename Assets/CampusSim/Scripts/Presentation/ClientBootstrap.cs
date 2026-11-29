using System;
using System.Collections;
using InhaExpress.Client.Domain;
using InhaExpress.Client.Networking;
using InhaExpress.Client.MapClient;
using UnityEngine;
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
        public ClientRuntimeHost Runtime { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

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
            DontDestroyOnLoad(gameObject);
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
            if (ClientServerSettings.MobileMode && Array.IndexOf(Environment.GetCommandLineArgs(), "-screen-width") < 0)
                Screen.SetResolution(390, 844, FullScreenMode.Windowed);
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

        private static string ServerLaunchHeading(DesktopServerLauncher launcher) =>
            launcher.IsLaunchingLocalServer ? "서버 실행 중…" : "실행 중인 서버 확인 중…";

        private IEnumerator WaitForServer(ClientStartupScreen screen, CampusServerMap map,
            DesktopServerLauncher launcher, bool mobile)
        {
            string addressError = null;
            screen.ConfigureConnection(map.serverUrl, address =>
            {
                if (mobile)
                {
                    try
                    {
                        map.ConnectToServer(address);
                        addressError = null;
                    }
                    catch (ArgumentException error) { addressError = error.Message; }
                }
                else if (launcher != null) StartCoroutine(launcher.EnsureRunning());
            });

            while (map.LatestState == null || map.IsFetchingInitialState || !string.IsNullOrEmpty(map.LastError) ||
                (launcher != null && !launcher.Ready))
            {
                string error = addressError ?? map.LastError;
                if (launcher != null && launcher.IsStarting)
                    screen.Show(ServerLaunchHeading(launcher), 65);
                else if (launcher != null && !launcher.Ready)
                    screen.Show("PC 서버 시작 확인", 65, launcher.Status, true);
                else if (!string.IsNullOrEmpty(error))
                {
                    bool needsAddress = mobile && string.IsNullOrEmpty(map.serverUrl);
                    string message = mobile
                        ? addressError ?? (needsAddress ? "PC 관제 화면에 표시된 서버 주소를 입력하세요."
                            : "PC에 연결할 수 없어요. 서버 주소와 실행 상태를 확인하세요.")
                        : error;
                    screen.Show(needsAddress ? "PC 서버 주소 입력" : "서버 연결 확인", 65, message, mobile || launcher != null);
                }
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
