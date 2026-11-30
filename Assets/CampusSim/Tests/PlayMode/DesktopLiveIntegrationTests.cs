#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using InhaExpress.Client.MapClient;
using InhaExpress.Client.Presentation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace InhaExpress.Client.Tests
{
    public sealed class DesktopLiveIntegrationTests
    {
        [Serializable] private sealed class LiveState { public string run_id; public double time_s; public bool paused; }
        [Serializable] private sealed class SensorEnvelope
        {
            public int schema_version;
            public bool sensor_valid, obstacle_detection_enabled;
            public PhysicalLidarFrame lidar;
        }
        [Serializable] private sealed class LiveInfo { public int process_id; public string run_id; }
        [Serializable] private sealed class Evidence
        {
            public string project_version, run_id, http_run_id, geometry_hash;
            public double unity_time_s, web_time_s;
            public int process_id, nodes, hubs, stops, lidar_clients;
            public bool auto_started, reused_without_ownership, duplicate_bootstrap_rejected, vehicle_actuation;
            public string[] loaded_scenes;
        }

        [UnityTest]
        public IEnumerator PcBootstrapAutoStartsRealPythonAndLoadsTheExistingAdditiveStack()
        {
            if (Environment.GetEnvironmentVariable("CAMPUS_SIM_LIVE_TEST") != "1")
                Assert.Ignore("Opt in with CAMPUS_SIM_LIVE_TEST=1 and install backend dependencies.");
            var paths = new[] { "PC_Bootstrap", "CampusWorld", "CampusTerrain", "PC_Operator" }
                .Select(n => "Assets/CampusSim/Scenes/" + n + ".unity").ToArray();
            CampusServerMap map = null;
            ClientBootstrap bootstrap = null;
            DesktopServerLauncher launcher = null;
            GameObject reuseObject = null;
            int serverPid = 0;
            string previousDatabase = Environment.GetEnvironmentVariable("CAMPUS_SIM_RECOVERY_DB");
            Environment.SetEnvironmentVariable("CAMPUS_SIM_RECOVERY_DB",
                Path.GetFullPath(Path.Combine("tmp", "desktop-live-" + Guid.NewGuid().ToString("N") + ".db")));
            bool sawStartup = false;
            bool sawServerLaunch = false;
            bool sawComplete = false;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(paths[0], new LoadSceneParameters(LoadSceneMode.Additive));
                double deadline = Time.realtimeSinceStartupAsDouble + 120;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    bootstrap = UnityEngine.Object.FindFirstObjectByType<ClientBootstrap>();
                    launcher = bootstrap ? bootstrap.GetComponent<DesktopServerLauncher>() : null;
                    map = UnityEngine.Object.FindFirstObjectByType<CampusServerMap>();
                    var startup = GameObject.Find("Inha Mobil Startup");
                    if (startup && !sawStartup)
                    {
                        var artwork = startup.GetComponentInChildren<RawImage>().texture;
                        Assert.That(artwork.name, Is.EqualTo("inha-mobil-startup-pc"));
                        Assert.That(GameObject.Find("Startup Version").GetComponent<Text>().text, Is.EqualTo($"v{Application.version}"));
                        Assert.That(UnityEngine.Object.FindFirstObjectByType<WebClientHud>(), Is.Null);
                        sawStartup = true;
                    }
                    if (startup)
                    {
                        string heading = GameObject.Find("Startup Stage").GetComponent<Text>().text;
                        string percentage = GameObject.Find("Startup Percentage").GetComponent<Text>().text;
                        sawServerLaunch |= heading == "서버 실행 중…" && percentage == "30%";
                        sawComplete |= heading == "준비 완료" && percentage == "100%";
                    }
                    if (!startup && launcher && launcher.Ready && map && !string.IsNullOrEmpty(map.RunId) &&
                        paths.All(p => SceneManager.GetSceneByPath(p).isLoaded) &&
                        UnityEngine.Object.FindFirstObjectByType<WebClientHud>()) break;
                    yield return null;
                }
                Assert.That(launcher, Is.Not.Null);
                Assert.That(launcher.Ready, Is.True, launcher.Status);
                Assert.That(map, Is.Not.Null);
                Assert.That(map.RunId, Is.Not.Null.And.Not.Empty, map.LastError);
                Assert.That(sawStartup, Is.True);
                Assert.That(sawServerLaunch, Is.True);
                Assert.That(sawComplete, Is.True);
                Assert.That(GameObject.Find("Inha Mobil Startup"), Is.Null);
                VerifySettingsAndQuitDialog("PC");
                Assert.That(launcher.OwnsServer, Is.True, "This opt-in test requires a free local port 8765.");
                foreach (string path in paths) Assert.That(SceneManager.GetSceneByPath(path).isLoaded, Is.True, path);
                Assert.That(UnityEngine.Object.FindObjectsByType<CampusServerMap>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
                var document = ServerMapDocument.Parse(map.authoredMap.text);
                Assert.That(map.markers.Length, Is.EqualTo(document.nodes.Length + document.hubs.Length + document.stops.Length));
                foreach (var marker in map.markers)
                {
                    var node = document.nodes.Single(n => n.id == marker.nodeId);
                    Assert.That(marker.transform.position.x, Is.EqualTo(node.position.x).Within(.01));
                    Assert.That(marker.transform.position.z, Is.EqualTo(node.position.z).Within(.01));
                }
                // Actual PC components must attach the same continuous sensor contract to all three cars.
                UnityAutonomousClient[] clients = null;
                deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    clients = UnityEngine.Object.FindObjectsByType<UnityAutonomousClient>(FindObjectsSortMode.None);
                    if (clients.Length == 3 && clients.All(c=>c.Connected && !string.IsNullOrEmpty(c.LatestObservationJson))) break;
                    yield return null;
                }
                Assert.That(clients.Length, Is.EqualTo(3));
                foreach (var client in clients)
                {
                    Assert.That(client.Connected, Is.True, client.Status);
                    var sensor = JsonUtility.FromJson<SensorEnvelope>(client.LatestObservationJson);
                    Assert.That(sensor.schema_version, Is.EqualTo(6));
                    Assert.That(sensor.obstacle_detection_enabled, Is.True);
                    Assert.That(sensor.lidar, Is.Not.Null);
                    Assert.That(sensor.lidar.valid, Is.True, client.VehicleId);
                    Assert.That(sensor.lidar.ranges_mm.Length, Is.EqualTo(2520));
                    Assert.That(sensor.lidar.columns * sensor.lidar.channel_elevations_deg.Length, Is.EqualTo(2520));
                    Assert.That(sensor.sensor_valid, Is.True, client.VehicleId + " wheel/sensor validity");
                }
                var firstTick = JsonUtility.FromJson<SensorEnvelope>(clients[0].LatestObservationJson).lidar.tick;
                yield return new WaitForSecondsRealtime(.5f);
                Assert.That(JsonUtility.FromJson<SensorEnvelope>(clients[0].LatestObservationJson).lidar.tick, Is.GreaterThan(firstTick));
                LiveState state;
                using (var get = UnityWebRequest.Get("http://127.0.0.1:8765/v1/demo/state"))
                {
                    yield return get.SendWebRequest();
                    Assert.That(get.result, Is.EqualTo(UnityWebRequest.Result.Success));
                    state = JsonUtility.FromJson<LiveState>(get.downloadHandler.text);
                }
                Assert.That(state.run_id, Is.EqualTo(map.RunId));
                Assert.That(state.run_id, Is.EqualTo(launcher.RunId));
                Assert.That(state.paused, Is.True);
                Assert.That(map.SimulationTime, Is.EqualTo(state.time_s));
                reuseObject = new GameObject("Existing server reuse check");
                var reuse = reuseObject.AddComponent<DesktopServerLauncher>();
                yield return reuse.EnsureRunning();
                Assert.That(reuse.Ready, Is.True, reuse.Status);
                Assert.That(reuse.OwnsServer, Is.False);
                Assert.That(reuse.RunId, Is.EqualTo(map.RunId));
                UnityEngine.Object.Destroy(reuseObject); reuseObject = null;
                var duplicate = new GameObject("Duplicate PC Bootstrap check");
                duplicate.AddComponent<ClientBootstrap>();
                yield return null;
                Assert.That(UnityEngine.Object.FindObjectsByType<ClientBootstrap>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
                LiveInfo info;
                using (var get = UnityWebRequest.Get("http://127.0.0.1:8765/v1/desktop/info"))
                {
                    yield return get.SendWebRequest();
                    Assert.That(get.result, Is.EqualTo(UnityWebRequest.Result.Success));
                    info = JsonUtility.FromJson<LiveInfo>(get.downloadHandler.text);
                }
                Assert.That(info.process_id, Is.EqualTo(launcher.OwnedProcessId));
                serverPid = info.process_id;
                var evidence = new Evidence
                {
                    project_version = Application.version, run_id = map.RunId, http_run_id = state.run_id,
                    geometry_hash = map.geometryHash, unity_time_s = map.SimulationTime, web_time_s = state.time_s,
                    process_id = info.process_id, nodes = document.nodes.Length, hubs = document.hubs.Length,
                    stops = document.stops.Length, auto_started = true, reused_without_ownership = true,
                    duplicate_bootstrap_rejected = true, vehicle_actuation = false, lidar_clients = clients.Length,
                    loaded_scenes = paths.Select(p => SceneManager.GetSceneByPath(p).name).ToArray()
                };
                Directory.CreateDirectory(".utmp");
                File.WriteAllText(".utmp/desktop-live-ready.json", JsonUtility.ToJson(evidence, true));
                if (Environment.GetEnvironmentVariable("CAMPUS_SIM_BROWSER_HOLD") == "1")
                {
                    deadline = Time.realtimeSinceStartupAsDouble + 180;
                    while (!File.Exists(".utmp/desktop-browser-done") && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return new WaitForSecondsRealtime(1);
                    Assert.That(File.Exists(".utmp/desktop-browser-done"), Is.True, "Browser verification did not finish in time.");
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("CAMPUS_SIM_RECOVERY_DB", previousDatabase);
                if (reuseObject) UnityEngine.Object.DestroyImmediate(reuseObject);
                if (bootstrap) UnityEngine.Object.DestroyImmediate(bootstrap.gameObject);
            }
            // Unload only the scenes this test loaded, in reverse Additive dependency order.
            foreach (string path in paths.Reverse())
                if (SceneManager.GetSceneByPath(path).isLoaded) yield return SceneManager.UnloadSceneAsync(path);
            double stoppedBy = Time.realtimeSinceStartupAsDouble + 15;
            bool stopped = false;
            while (Time.realtimeSinceStartupAsDouble < stoppedBy)
            {
                try { using (var process = Process.GetProcessById(serverPid)) stopped = process.HasExited; }
                catch (ArgumentException) { stopped = true; }
                if (stopped) break;
                yield return null;
            }
            Assert.That(stopped, Is.True, "PC-owned Python did not exit after its stdin pipe closed.");
        }

        [UnityTest]
        public IEnumerator MobileBootstrapWaitsForAddressAndOpensPassengerHudAfterLiveState()
        {
            if (Environment.GetEnvironmentVariable("CAMPUS_SIM_LIVE_TEST") != "1")
                Assert.Ignore("Opt in with CAMPUS_SIM_LIVE_TEST=1 and install backend dependencies.");
            var paths = new[] { "Mobile_Bootstrap", "CampusWorld", "CampusTerrain", "Mobile_Passenger" }
                .Select(n => "Assets/CampusSim/Scenes/" + n + ".unity").ToArray();
            bool hadAddress = PlayerPrefs.HasKey(ClientServerSettings.AddressKey);
            string savedAddress = ClientServerSettings.MobileUrl;
            var serverObject = new GameObject("Mobile startup test server");
            var launcher = serverObject.AddComponent<DesktopServerLauncher>();
            try
            {
                PlayerPrefs.DeleteKey(ClientServerSettings.AddressKey);
                yield return launcher.EnsureRunning();
                Assert.That(launcher.Ready, Is.True, launcher.Status);

                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(paths[0], new LoadSceneParameters(LoadSceneMode.Additive));
                GameObject field = null;
                double deadline = Time.realtimeSinceStartupAsDouble + 120;
                while ((field = GameObject.Find("Startup Server Address")) == null &&
                    Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                Assert.That(field, Is.Not.Null);
                var startup = GameObject.Find("Inha Mobil Startup");
                var artwork = startup.GetComponentInChildren<RawImage>().texture;
                Assert.That(artwork.name, Is.EqualTo("inha-mobil-startup-mobile"));
                Assert.That(GameObject.Find("Startup Version").GetComponent<Text>().text, Is.EqualTo($"v{Application.version}"));
                var startupPercentage = GameObject.Find("Startup Percentage").GetComponent<Text>();
                Assert.That(startupPercentage.text, Is.EqualTo("65%"));
                Assert.That(UnityEngine.Object.FindFirstObjectByType<WebClientHud>(), Is.Null);

                var input = field.GetComponent<InputField>();
                var connect = GameObject.Find("Startup Connect").GetComponent<Button>();
                input.text = "http://0.0.0.0:8765";
                connect.onClick.Invoke();
                yield return null;
                Assert.That(startup.activeInHierarchy, Is.True);
                Assert.That(UnityEngine.Object.FindFirstObjectByType<WebClientHud>(), Is.Null);

                input.text = launcher.serverUrl;
                connect.onClick.Invoke();
                deadline = Time.realtimeSinceStartupAsDouble + 20;
                bool sawInitialState = false;
                bool sawComplete = false;
                while (startup && startup.activeInHierarchy && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    string heading = GameObject.Find("Startup Stage").GetComponent<Text>().text;
                    sawInitialState |= heading == "첫 운행 상태 수신 중…" && startupPercentage.text == "85%";
                    sawComplete |= heading == "준비 완료" && startupPercentage.text == "100%";
                    yield return null;
                }
                Assert.That(sawInitialState, Is.True);
                Assert.That(sawComplete, Is.True);
                var map = UnityEngine.Object.FindFirstObjectByType<CampusServerMap>();
                Assert.That(map.RunId, Is.EqualTo(launcher.RunId), map.LastError);
                Assert.That(UnityEngine.Object.FindFirstObjectByType<WebClientHud>(), Is.Not.Null);
                Assert.That(GameObject.Find("Inha Mobil Startup"), Is.Null);
                Assert.That(PlayerPrefs.GetString(ClientServerSettings.AddressKey), Is.EqualTo(launcher.serverUrl));
                VerifySettingsAndQuitDialog("Mobile");
            }
            finally
            {
                var bootstrap = UnityEngine.Object.FindFirstObjectByType<ClientBootstrap>();
                if (bootstrap) UnityEngine.Object.DestroyImmediate(bootstrap.gameObject);
                UnityEngine.Object.DestroyImmediate(serverObject);
                if (hadAddress) PlayerPrefs.SetString(ClientServerSettings.AddressKey, savedAddress);
                else PlayerPrefs.DeleteKey(ClientServerSettings.AddressKey);
                PlayerPrefs.Save();
            }
            foreach (string path in paths.Reverse())
                if (SceneManager.GetSceneByPath(path).isLoaded) yield return SceneManager.UnloadSceneAsync(path);
        }

        private static void VerifySettingsAndQuitDialog(string role)
        {
            string prefix = "InhaMobil.Settings." + role + ".";
            string[] intKeys = { prefix + "FrameRate", prefix + "ReducedTextures", prefix + "Muted" };
            var original = intKeys.Select(key => (key, exists: PlayerPrefs.HasKey(key), value: PlayerPrefs.GetInt(key))).ToArray();
            string volumeKey = prefix + "Volume";
            bool hadVolume = PlayerPrefs.HasKey(volumeKey);
            float savedVolume = PlayerPrefs.GetFloat(volumeKey);
            var main = GameObject.Find("Main Screen").GetComponent<CanvasGroup>();
            Button FindButton(string name) => GameObject.Find(name).GetComponentInChildren<Button>();
            try
            {
                Assert.That(GameObject.Find("Settings").transform.Find("Button/Icon").GetComponent<Image>().sprite, Is.Not.Null);
                Assert.That(GameObject.Find("Quit").transform.Find("Button/Icon").GetComponent<Image>().sprite, Is.Not.Null);
                FindButton("Settings").onClick.Invoke();
                Assert.That(GameObject.Find("Settings Panel"), Is.Not.Null);
                Assert.That(main.interactable, Is.False);
                FindButton("FPS 30").onClick.Invoke();
                Assert.That(Application.targetFrameRate, Is.EqualTo(30));
                Assert.That(PlayerPrefs.GetInt(prefix + "FrameRate"), Is.EqualTo(30));

                FindButton("Texture Default").onClick.Invoke();
                int textureLimit = QualitySettings.globalTextureMipmapLimit;
                FindButton("Texture Reduced").onClick.Invoke();
                Assert.That(QualitySettings.globalTextureMipmapLimit, Is.EqualTo(textureLimit + 1));

                var mute = FindButton("Mute");
                if (mute.GetComponentInChildren<Text>().text == "음소거 해제") mute.onClick.Invoke();
                GameObject.Find("Master Volume").GetComponent<Slider>().value = .35f;
                Assert.That(AudioListener.volume, Is.EqualTo(.35f).Within(.001f));
                Assert.That(PlayerPrefs.GetFloat(volumeKey), Is.EqualTo(.35f).Within(.001f));
                mute.onClick.Invoke();
                Assert.That(AudioListener.volume, Is.Zero);

                FindButton("Reset Settings").onClick.Invoke();
                Assert.That(PlayerPrefs.GetInt(prefix + "FrameRate"), Is.Zero);
                Assert.That(PlayerPrefs.GetInt(prefix + "Muted"), Is.Zero);
                FindButton("Close Settings").onClick.Invoke();
                Assert.That(main.interactable, Is.True);
                FindButton("Quit").onClick.Invoke();
                Assert.That(GameObject.Find("Quit Dialog"), Is.Not.Null);
                FindButton("Cancel Quit").onClick.Invoke();
                Assert.That(GameObject.Find("Quit Dialog"), Is.Null);
                Assert.That(main.interactable, Is.True);
            }
            finally
            {
                foreach (var previous in original)
                    if (previous.exists) PlayerPrefs.SetInt(previous.key, previous.value);
                    else PlayerPrefs.DeleteKey(previous.key);
                if (hadVolume) PlayerPrefs.SetFloat(volumeKey, savedVolume);
                else PlayerPrefs.DeleteKey(volumeKey);
                PlayerPrefs.Save();
            }
        }
    }
}
#endif
