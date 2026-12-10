using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace InhaExpress.Client.MapClient
{
    /// <summary>PC Bootstrap owns this process; additive/map/mobile scenes never start another server.</summary>
    public sealed class DesktopServerLauncher : MonoBehaviour
    {
        public string serverUrl = "http://127.0.0.1:8765";
        public string serverRoot;
        public string pythonExecutable;
        public bool showStatus = true;
        public bool Ready { get; private set; }
        public bool IsStarting { get; private set; }
        public bool IsLaunchingLocalServer { get; private set; }
        public bool OwnsServer => ownedProcess != null;
        public int OwnedProcessId => ownedProcess == null ? 0 : ownedProcess.Id;
        public string Status { get; private set; } = "Not started";
        public string RunId { get; private set; }
        public bool LanEnabled { get; private set; }
        private Process ownedProcess;
        private UnityWebRequest request;
        private bool starting;
        private ProcessStartInfo launchInfo;
        private string launchUrl;
        public bool Busy => starting;
        public bool CanControlServer => launchInfo != null;
        public bool OwnedServerRunning => ownedProcess != null && !ownedProcess.HasExited;
        public string ControlStatus { get; private set; } = "";

        // An app restart keeps the server it launched: the next Bootstrap adopts it instead of starting another.
        private static Process retainedProcess;
        private static ProcessStartInfo retainedLaunchInfo;
        private static string retainedLaunchUrl;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            retainedProcess = null;
            retainedLaunchInfo = null;
            retainedLaunchUrl = null;
        }

        private void Awake()
        {
            if (retainedLaunchInfo == null) return;
            if (retainedProcess != null && !retainedProcess.HasExited) ownedProcess = retainedProcess;
            else retainedProcess?.Dispose();
            launchInfo = retainedLaunchInfo;
            launchUrl = retainedLaunchUrl;
            serverUrl = launchUrl ?? serverUrl;
            retainedProcess = null;
            retainedLaunchInfo = null;
            retainedLaunchUrl = null;
        }

        /// <summary>Hands the owned server to the next Bootstrap so OnDestroy does not shut it down.</summary>
        public void RetainServerForRestart()
        {
            if (request != null) { request.Abort(); request.Dispose(); request = null; }
            retainedProcess = ownedProcess;
            retainedLaunchInfo = launchInfo;
            retainedLaunchUrl = launchUrl;
            ownedProcess = null;
        }

        public IEnumerator ToggleServerConnection()
        {
            if (starting || !CanControlServer) yield break;
            starting = true;
            try
            {
                if (OwnedServerRunning)
                {
                    ControlStatus = "서버 종료 중 · 차량 제동 대기";
                    bool sent = false;
                    try
                    {
                        ownedProcess.StandardInput.WriteLine("shutdown");
                        ownedProcess.StandardInput.Flush();
                        sent = true;
                    }
                    catch (Exception error) { ControlStatus = "서버 종료 실패: " + error.Message; }
                    if (!sent) yield break;
                    double deadline = Time.realtimeSinceStartupAsDouble + 10;
                    while (OwnedServerRunning && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return new WaitForSecondsRealtime(.1f);
                    if (OwnedServerRunning) { ControlStatus = "서버 종료 지연 · 중복 실행하지 않음"; yield break; }
                    Ready = false;
                    ControlStatus = "서버 끊김 · 제동 유지 · 서버 복구 가능";
                }
                else
                {
                    Ready = false;
                    ControlStatus = "서버 복구 중 · 저장 상태 읽기";
                    yield return StartOrReuse();
                    ControlStatus = Ready ? "서버 재연결 · 새 차량 관측 후 운행 복원" : "서버 복구 실패 · " + Status;
                }
            }
            finally { starting = false; IsLaunchingLocalServer = false; }
        }

        [Serializable] private sealed class Info
        {
            public string service_id, project_version, run_id, geometry_hash, listen_host;
            public int schema_version, map_schema_version;
            public bool simulation_only;
        }

        public IEnumerator EnsureRunning()
        {
            if (starting || Ready) yield break;
            starting = true; IsStarting = true;
            try { yield return StartOrReuse(); }
            finally { starting = false; IsStarting = false; IsLaunchingLocalServer = false; }
        }

        private IEnumerator StartOrReuse()
        {
            if (ownedProcess != null && ownedProcess.HasExited)
            { ownedProcess.Dispose(); ownedProcess = null; }
            if (launchInfo != null) serverUrl = launchUrl;
            Ready = false; RunId = null; LanEnabled = false;
            Status = "Checking local PC server";
            Uri url;
            if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out url) || url.Scheme != "http" ||
                !url.IsLoopback || url.AbsolutePath != "/")
            { Status = "Auto-start requires a loopback HTTP URL."; yield break; }
            if (ownedProcess != null && ownedProcess.HasExited)
            {
                ownedProcess.Dispose();
                ownedProcess = null;
            }
            yield return Probe();
            if (Ready) yield break;
            // An occupied endpoint with a different service must not be replaced.
            if (lastHttpResponse)
            {
                if (Status == "Checking local PC server")
                    Status = "Port is occupied by an incompatible server: " + serverUrl;
                yield break;
            }
            if (OwnedServerRunning) { Status = "Owned server is still running; refusing a duplicate process."; yield break; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN || UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
            IsLaunchingLocalServer = true;
            try
            {
                if (launchInfo == null)
                {
                    string root = ResolveRoot(serverRoot);
                    string python = ResolvePython(root, pythonExecutable);
                    var info = new ProcessStartInfo
                    {
                        FileName = python,
                        Arguments = "-m campus_sim.desktop_server --parent-pipe --host 0.0.0.0 --port " + url.Port,
                        WorkingDirectory = root,
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true
                    };
                    string paths = Path.Combine(root, "backend", "src");
                    string localDependencies = Path.Combine(root, ".utmp", "fifo-dijkstra-deps");
                    if (Directory.Exists(localDependencies)) paths += Path.PathSeparator + localDependencies;
                    string previous = Environment.GetEnvironmentVariable("PYTHONPATH");
                    if (!string.IsNullOrEmpty(previous)) paths += Path.PathSeparator + previous;
                    info.EnvironmentVariables["PYTHONPATH"] = paths;
                    // Keep a stable checkpoint across Play sessions; never reset it at startup.
                    string database = Environment.GetEnvironmentVariable("CAMPUS_SIM_RECOVERY_DB");
                    if (string.IsNullOrWhiteSpace(database))
                        database = Application.isEditor ? Path.Combine(root, "tmp", "pc-auto-recovery.db") :
                            Path.Combine(Application.persistentDataPath, "pc-auto-recovery.db");
                    else if (!Path.IsPathRooted(database)) database = Path.Combine(root, database);
                    info.EnvironmentVariables["CAMPUS_SIM_RECOVERY_DB"] = Path.GetFullPath(database);
                    launchInfo = info;
                    launchUrl = serverUrl;
                }
                ownedProcess = Process.Start(launchInfo);
                if (ownedProcess == null) throw new InvalidOperationException("Python process did not start.");
                Status = "Starting local server (PID " + ownedProcess.Id + ")";
            }
            catch (Exception error) { Status = "Local server startup failed: " + error.Message; yield break; }
            double deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (!Ready && Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (ownedProcess.HasExited) { Status = "Python exited. Check server root, dependencies and map hashes."; yield break; }
                yield return new WaitForSecondsRealtime(.25f);
                yield return Probe();
            }
            if (!Ready) Status = "Server startup timed out. Check local Python/server configuration.";
#else
            Status = "Automatic local server launch is supported on Windows and macOS.";
#endif
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private void LaunchServer(int port)
        {
            string root = ResolveRoot(serverRoot);
            string python = ResolvePython(root, pythonExecutable);
            var info = new ProcessStartInfo
            {
                FileName = python,
                Arguments = "-m campus_sim.desktop_server --parent-pipe --host 0.0.0.0 --port " + port,
                WorkingDirectory = root,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true
            };
            string paths = Path.Combine(root, "backend", "src");
            string localDependencies = Path.Combine(root, ".utmp", "fifo-dijkstra-deps");
            if (Directory.Exists(localDependencies)) paths += Path.PathSeparator + localDependencies;
            string previous = Environment.GetEnvironmentVariable("PYTHONPATH");
            if (!string.IsNullOrEmpty(previous)) paths += Path.PathSeparator + previous;
            info.EnvironmentVariables["PYTHONPATH"] = paths;
            ownedProcess = Process.Start(info) ?? throw new InvalidOperationException("Python process did not start.");
        }
#endif

        private bool lastHttpResponse;
        private IEnumerator Probe()
        {
            request = UnityWebRequest.Get(serverUrl.TrimEnd('/') + "/v1/desktop/info");
            request.timeout = 2;
            yield return request.SendWebRequest();
            lastHttpResponse = request.responseCode != 0;
            try
            {
                if (request.result == UnityWebRequest.Result.Success)
                {
                    var info = JsonUtility.FromJson<Info>(request.downloadHandler.text);
                    if (info != null && info.service_id == "inha-mobil-local-demo" && info.simulation_only &&
                        info.schema_version == 1 && info.map_schema_version == 1 && !string.IsNullOrEmpty(info.run_id))
                    {
#if UNITY_EDITOR
                        string snapshot = Path.Combine(Application.dataPath, "CampusSim/Data/server_map.json");
                        if (File.Exists(snapshot) && ServerMapDocument.Parse(File.ReadAllText(snapshot)).geometry_hash != info.geometry_hash)
                        { Status = "Server map differs from edited locations. Stop Play and apply locations again."; yield break; }
#endif
                        Ready = true; RunId = info.run_id; Status = ownedProcess == null ? "Reusing existing local server" : "Local server ready";
                        LanEnabled = info.listen_host == "0.0.0.0";
                        if (!LanEnabled) Status += " / LAN listening not confirmed; restart the old server for mobile access";
                    }
                }
            }
            catch (Exception error) { Status = "Server identity check failed: " + error.Message; }
            finally { request.Dispose(); request = null; }
        }

        public static string ResolveRoot(string configured)
        {
            string root = string.IsNullOrWhiteSpace(configured) ? Environment.GetEnvironmentVariable("CAMPUS_SIM_SERVER_ROOT") : configured;
            if (string.IsNullOrWhiteSpace(root))
            {
                var parent = Directory.GetParent(Application.dataPath);
                if (Application.isEditor) root = parent.FullName;
                else if (Application.platform == RuntimePlatform.OSXPlayer)
                {
                    // The classroom build stays in the checkout with its matching Python server and map.
                    for (var directory = parent; directory != null; directory = directory.Parent)
                    {
                        if (!HasServerFiles(directory.FullName)) continue;
                        root = directory.FullName;
                        break;
                    }
                    if (root == null)
                        throw new DirectoryNotFoundException("Keep the macOS demo app in the checkout or set CAMPUS_SIM_SERVER_ROOT.");
                }
                else root = Path.Combine(parent.FullName, "CampusServer");
            }
            root = Path.GetFullPath(root);
            if (!HasServerFiles(root))
                throw new DirectoryNotFoundException("Set CAMPUS_SIM_SERVER_ROOT to the repository/server bundle root: " + root);
            return root;
        }

        private static bool HasServerFiles(string root) =>
            File.Exists(Path.Combine(root, "backend", "src", "campus_sim", "desktop_server.py")) &&
            File.Exists(Path.Combine(root, "maps", "inha_osm_runtime", "manifest.json"));

        public static string ResolvePython(string root, string configured)
        {
            string executable = string.IsNullOrWhiteSpace(configured) ? Environment.GetEnvironmentVariable("CAMPUS_SIM_PYTHON") : configured;
            if (!string.IsNullOrWhiteSpace(executable)) return executable;
            if (Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer)
            {
                string python = Path.Combine(root, ".venv", "bin", "python");
                if (File.Exists(python)) return python;
                throw new FileNotFoundException("Create .venv with Python 3.11 or later in the checkout, or set CAMPUS_SIM_PYTHON.", python);
            }
            foreach (string path in new[] { ".venv/Scripts/python.exe", "backend/.venv/Scripts/python.exe" })
            {
                string candidate = Path.Combine(root, path);
                if (File.Exists(candidate)) return candidate;
            }
            return "python.exe";
        }

        private void OnDestroy()
        {
            if (request != null) { request.Abort(); request.Dispose(); request = null; }
            if (ownedProcess == null) return;
            try
            {
                if (!ownedProcess.HasExited)
                {
                    ownedProcess.StandardInput.WriteLine("shutdown"); ownedProcess.StandardInput.Flush();
                    ownedProcess.StandardInput.Close();
                }
            }
            catch (Exception error) { UnityEngine.Debug.LogWarning("Owned server shutdown: " + error.Message); }
            finally { ownedProcess.Dispose(); ownedProcess = null; }
        }

        private void OnGUI()
        {
            if (showStatus && !Ready) GUI.Label(new Rect(12, 195, 850, 45), "PC server: " + Status);
        }
    }
}
