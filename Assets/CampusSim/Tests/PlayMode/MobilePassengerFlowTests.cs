using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using InhaExpress.Client.MapClient;
using InhaExpress.Client.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace InhaExpress.Client.Tests
{
    public sealed class MobilePassengerFlowTests
    {
        private static FieldInfo Field(string name) => typeof(WebClientHud).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        private static void Call(WebClientHud hud, string method, params object[] args) =>
            typeof(WebClientHud).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hud, args);

        [UnityTest]
        public IEnumerator MobileSelectsLandmarksSendsRealHttpOrderAndShowsItsOwnStatus()
        {
            var root = new GameObject("Mobile HTTP flow test"); root.SetActive(false);
            var asset = new TextAsset(File.ReadAllText(Path.Combine(Application.dataPath, "CampusSim/Data/server_map.json")));
            var document = ServerMapDocument.Parse(asset.text);
            string savedPending = PlayerPrefs.GetString("InhaMobil.Passenger.Pending", "");
            PlayerPrefs.DeleteKey("InhaMobil.Passenger.Pending");
            using (var server = new PassengerServer(asset.text, document.map_version))
            try
            {
                var map = root.AddComponent<CampusServerMap>();
                map.authoredMap = asset; map.geometryHash = document.geometry_hash; map.mapVersion = document.map_version;
                map.serverUrl = server.Url; map.pollSeconds = .5f; map.showStatus = false;
                var hud = root.AddComponent<WebClientHud>();
                Field("mobile").SetValue(hud, true); Field("passengerId").SetValue(hud, "mobile-test"); Field("map").SetValue(hud, map);
                var canvas = new GameObject("Mobile Canvas", typeof(RectTransform), typeof(Canvas)); canvas.transform.SetParent(root.transform);
                var rect = (RectTransform)canvas.transform;
                Call(hud, "BuildMobile", rect);
                var vegetation = Array.Find(root.GetComponentsInChildren<Toggle>(true), t => t.name == "Mobile Vegetation");
                Assert.That(vegetation, Is.Not.Null);
                bool savedVegetation = VegetationDisplaySettings.MobileVisible;
                try
                {
                    vegetation.isOn = !savedVegetation;
                    Assert.That(VegetationDisplaySettings.MobileVisible, Is.EqualTo(!savedVegetation));
                    vegetation.isOn = savedVegetation;
                    Assert.That(VegetationDisplaySettings.MobileVisible, Is.EqualTo(savedVegetation));
                }
                finally { VegetationDisplaySettings.SetMobileVisible(savedVegetation); }

                Field("connection").SetValue(hud, FixtureUiFactory.Text(rect, "Connection", "", 12, Color.black));
                Field("session").SetValue(hud, FixtureUiFactory.Text(rect, "Session", "", 12, Color.black));
                root.SetActive(true);
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while (map.RunId == null && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(map.RunId, Is.EqualTo("mobile-fixture"), map.LastError);
                Call(hud, "RefreshStopDropdowns");
                var dropdowns = root.GetComponentsInChildren<Dropdown>();
                Assert.That(dropdowns.Length, Is.EqualTo(2));
                dropdowns[0].value = 1;
                int destination = Array.FindIndex(document.stops, s => s.landmark_id != document.stops[0].landmark_id) + 1;
                dropdowns[1].value = destination;
                Assert.That(Field("pickup").GetValue(hud), Is.Not.Null);
                Assert.That(Field("dropoff").GetValue(hud), Is.Not.Null);
                var submit = (Button)Field("requestSubmit").GetValue(hud);
                until = Time.realtimeSinceStartupAsDouble + 3;
                while (!submit.interactable && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(submit.interactable, Is.True);
                submit.onClick.Invoke();
                until = Time.realtimeSinceStartupAsDouble + 10;
                while (server.PostCount == 0 && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(server.PostCount, Is.EqualTo(1));
                Assert.That(server.Order.owner_id, Is.EqualTo("mobile-test"));
                Assert.That(server.Order.pickup_landmark_id, Is.EqualTo(document.stops[0].landmark_id));
                Assert.That(server.Order.dropoff_landmark_id, Is.EqualTo(document.stops[destination - 1].landmark_id));
                until = Time.realtimeSinceStartupAsDouble + 5;
                var status = (Text)Field("requestStatus").GetValue(hud);
                while ((!status.text.Contains("가용 차량 대기") || submit.GetComponentInChildren<Text>().text != "요청 취소") && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(status.text, Does.Contain("가용 차량 대기"));
                Assert.That(submit.interactable, Is.True);
                Assert.That(submit.GetComponentInChildren<Text>().text, Is.EqualTo("요청 취소"));
                var scroll = root.GetComponentInChildren<ScrollRect>();
                Assert.That(scroll, Is.Not.Null, "Compact screens can scroll to connection settings.");
                Assert.That(scroll.horizontal, Is.False);
                Assert.That(submit.transform.parent.GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(48));
                map.enabled = false;
                yield return new WaitForSecondsRealtime(.4f);
                Assert.That(map.RunId, Is.Null, "Disabled connections must not appear online.");
                Assert.That(submit.interactable, Is.False, "Do not cancel or submit against stale state.");
                map.enabled = true;
                until = Time.realtimeSinceStartupAsDouble + 10;
                while ((!submit.interactable || map.RunId == null) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(map.RunId, Is.EqualTo("mobile-fixture"));
                Assert.That(submit.GetComponentInChildren<Text>().text, Is.EqualTo("요청 취소"));
                Assert.That(server.PostCount, Is.EqualTo(1), "Reconnect must recover the request without resubmitting.");
                submit.onClick.Invoke();
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (!status.text.Contains("요청 취소") && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(server.PostCount, Is.EqualTo(1), "The second action cancels instead of submitting another order.");
                Assert.That(server.CancelCount, Is.EqualTo(1));
                Assert.That(status.text, Does.Contain("요청 취소"));
            }
            finally
            {
                PlayerPrefs.SetString("InhaMobil.Passenger.Pending", savedPending); PlayerPrefs.Save();
                UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [UnityTest]
        public IEnumerator MobileMapStaysOnOverviewUntilDispatchThenFollowsTheAssignedVehicle()
        {
            var root = new GameObject("Mobile vehicle focus test"); root.SetActive(false);
            var cameraObject = new GameObject("Mobile vehicle focus camera");
            var asset = new TextAsset(File.ReadAllText(Path.Combine(Application.dataPath, "CampusSim/Data/server_map.json")));
            var document = ServerMapDocument.Parse(asset.text);
            string savedPending = PlayerPrefs.GetString("InhaMobil.Passenger.Pending", "");
            PlayerPrefs.DeleteKey("InhaMobil.Passenger.Pending");
            using (var server = new PassengerServer(asset.text, document.map_version))
            try
            {
                // The passenger's request already exists on the server and is still waiting for a vehicle.
                server.Order = new OrderData { owner_id = "mobile-test" };
                var map = root.AddComponent<CampusServerMap>();
                map.authoredMap = asset; map.geometryHash = document.geometry_hash; map.mapVersion = document.map_version;
                map.serverUrl = server.Url; map.pollSeconds = .5f; map.showStatus = false;
                var hud = root.AddComponent<WebClientHud>();
                Field("mobile").SetValue(hud, true); Field("passengerId").SetValue(hud, "mobile-test"); Field("map").SetValue(hud, map);
                var canvas = new GameObject("Mobile Canvas", typeof(RectTransform), typeof(Canvas)); canvas.transform.SetParent(root.transform);
                var rect = (RectTransform)canvas.transform;
                Call(hud, "BuildMobile", rect);
                Field("connection").SetValue(hud, FixtureUiFactory.Text(rect, "Connection", "", 12, Color.black));
                Field("session").SetValue(hud, FixtureUiFactory.Text(rect, "Session", "", 12, Color.black));
                var camera = cameraObject.AddComponent<Camera>();
                var controls = root.AddComponent<PcOperatorControls>();
                controls.Initialize(camera, new Bounds(Vector3.zero, new Vector3(600, 10, 600)), 300, 55, 25);
                controls.InputEnabled = false;
                typeof(WebClientHud).GetProperty("OperatorControls").SetValue(hud, controls);
                root.SetActive(true);
                var offset = Quaternion.Euler(55, 25, 0) * Vector3.forward * 1000;
                var status = (Text)Field("requestStatus").GetValue(hud);
                Assert.That(Array.Find(root.GetComponentsInChildren<Button>(true), b => b.transform.parent.name == "Map Overview"),
                    Is.Null, "The map view is chosen by the assignment alone; there is no manual toggle.");

                double until = Time.realtimeSinceStartupAsDouble + 10;
                while (!status.text.Contains("가용 차량 대기") && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(status.text, Does.Contain("가용 차량 대기"), map.LastError);
                yield return new WaitForSecondsRealtime(.6f);
                var overview = camera.transform.position;
                Assert.That(controls.IsTrackingPoint, Is.False, "A waiting request keeps the campus overview.");
                Assert.That(Vector3.Distance(-offset, overview), Is.LessThan(.01f));

                server.VehiclesJson = "{\"id\":\"V01\",\"phase\":\"TO_PICKUP\",\"position_unity\":{\"x\":120,\"y\":0,\"z\":-80}}";
                server.DispatchedStatus = "ASSIGNED";
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (!controls.IsTrackingPoint && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(controls.IsTrackingPoint, Is.True, "Dispatch focuses the assigned vehicle.");
                yield return new WaitForSecondsRealtime(4);
                Assert.That(Vector3.Distance(new Vector3(120, 0, -80) - offset, camera.transform.position), Is.LessThan(.5f));
                Assert.That(camera.orthographicSize, Is.EqualTo(45).Within(.5f));

                server.VehiclesJson = "{\"id\":\"V01\",\"phase\":\"TO_DROPOFF\",\"position_unity\":{\"x\":150,\"y\":0,\"z\":-60}}";
                server.DispatchedStatus = "IN_TRANSIT";
                yield return new WaitForSecondsRealtime(5);
                Assert.That(Vector3.Distance(new Vector3(150, 0, -60) - offset, camera.transform.position), Is.LessThan(.5f),
                    "The focus follows the reported vehicle position.");

                server.DispatchedStatus = "COMPLETED";
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (controls.IsTrackingPoint && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Assert.That(controls.IsTrackingPoint, Is.False, "A finished trip returns to the overview.");
                yield return null;
                yield return null; // Allow the Cinemachine LateUpdate to drive the output camera.
                Assert.That(Vector3.Distance(overview, camera.transform.position), Is.LessThan(.01f));
            }
            finally
            {
                PlayerPrefs.SetString("InhaMobil.Passenger.Pending", savedPending); PlayerPrefs.Save();
                UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [UnityTest]
        public IEnumerator MobileConfirmDialogRequiresConfirmationForCancelAndEarlyDropoff()
        {
            var root = new GameObject("Mobile confirm dialog test"); root.SetActive(false);
            var asset = new TextAsset(File.ReadAllText(Path.Combine(Application.dataPath, "CampusSim/Data/server_map.json")));
            var document = ServerMapDocument.Parse(asset.text);
            string savedPending = PlayerPrefs.GetString("InhaMobil.Passenger.Pending", "");
            PlayerPrefs.DeleteKey("InhaMobil.Passenger.Pending");
            using (var server = new PassengerServer(asset.text, document.map_version))
            try
            {
                server.Order = new OrderData { owner_id = "mobile-test", pickup_landmark_id = "main_gate", dropoff_landmark_id = "dorm_3" };
                server.DispatchedStatus = "PICKUP_SERVICE";
                server.VehiclesJson = "{\"id\":\"V01\",\"phase\":\"PICKUP_SERVICE\",\"position_unity\":{\"x\":0,\"y\":0,\"z\":0}}";
                var map = root.AddComponent<CampusServerMap>();
                map.authoredMap = asset; map.geometryHash = document.geometry_hash; map.mapVersion = document.map_version;
                map.serverUrl = server.Url; map.pollSeconds = .5f; map.showStatus = false;
                var hud = root.AddComponent<WebClientHud>();
                Field("mobile").SetValue(hud, true); Field("passengerId").SetValue(hud, "mobile-test"); Field("map").SetValue(hud, map);
                var canvas = new GameObject("Mobile Canvas", typeof(RectTransform), typeof(Canvas)); canvas.transform.SetParent(root.transform);
                var rect = (RectTransform)canvas.transform;
                Call(hud, "BuildMobile", rect);
                Field("connection").SetValue(hud, FixtureUiFactory.Text(rect, "Connection", "", 12, Color.black));
                Field("session").SetValue(hud, FixtureUiFactory.Text(rect, "Session", "", 12, Color.black));
                root.SetActive(true);

                var submit = (Button)Field("requestSubmit").GetValue(hud);
                var dialog = (RectTransform)Field("mobileConfirmOverlay").GetValue(hud);
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while (submit.GetComponentInChildren<Text>().text != "호출 취소" && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(submit.GetComponentInChildren<Text>().text, Is.EqualTo("호출 취소"));
                Assert.That(dialog.gameObject.activeSelf, Is.False);

                // Tapping cancel opens confirmation dialog first; dismissing ('아니오') does not send POST /cancel.
                submit.onClick.Invoke();
                Assert.That(dialog.gameObject.activeSelf, Is.True);
                Assert.That(server.CancelCount, Is.EqualTo(0));
                var dismiss = dialog.Find("Dialog Card/Confirm Actions/Dismiss Confirm/Button").GetComponent<Button>();
                var accept = dialog.Find("Dialog Card/Confirm Actions/Accept Confirm/Button").GetComponent<Button>();
                Assert.That(dismiss.GetComponentInChildren<Text>().text, Is.EqualTo("아니오"));
                Assert.That(accept.GetComponentInChildren<Text>().text, Is.EqualTo("예"));
                dismiss.onClick.Invoke();
                Assert.That(dialog.gameObject.activeSelf, Is.False);
                Assert.That(server.CancelCount, Is.EqualTo(0));

                // Transition to IN_TRANSIT -> announces boarding complete, button becomes '중도 하차'.
                server.DispatchedStatus = "IN_TRANSIT";
                server.VehiclesJson = "{\"id\":\"V01\",\"phase\":\"TO_DROPOFF\",\"position_unity\":{\"x\":20,\"y\":0,\"z\":20}}";
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (submit.GetComponentInChildren<Text>().text != "중도 하차" && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(submit.GetComponentInChildren<Text>().text, Is.EqualTo("중도 하차"));
                Assert.That(Array.Exists(root.GetComponentsInChildren<Text>(true), t => t.text.Contains("승차가 완료되어")), Is.True);

                submit.onClick.Invoke();
                Assert.That(dialog.gameObject.activeSelf, Is.True);
                var body = (Text)Field("mobileConfirmBody").GetValue(hud);
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (!body.text.Contains("비룡플라자") && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(body.text, Does.Contain("비룡플라자"));
                Assert.That(accept.GetComponentInChildren<Text>().text, Is.EqualTo("예"));
                accept.onClick.Invoke();
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (server.EarlyDropoffCount == 0 && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(server.EarlyDropoffCount, Is.EqualTo(1));
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (submit.GetComponentInChildren<Text>().text != "중도 하차 이동 중" && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(submit.GetComponentInChildren<Text>().text, Is.EqualTo("중도 하차 이동 중"));
                Assert.That(submit.interactable, Is.False);
                Assert.That(Array.Exists(root.GetComponentsInChildren<Text>(true),
                    t => t.text == "가장 가까운 비룡플라자 정류장에서 하차합니다"), Is.True);

                // Arrival for alighting (DROPOFF_SERVICE) and completion (COMPLETED) emit passenger system messages.
                server.DispatchedStatus = "DROPOFF_SERVICE";
                until = Time.realtimeSinceStartupAsDouble + 5;
                while (!Array.Exists(root.GetComponentsInChildren<Text>(true),
                    t => t.text.Contains("비룡플라자 정류장에 도착했습니다. 안전하게 하차해 주세요")) && Time.realtimeSinceStartupAsDouble < until)
                    yield return null;
                Assert.That(Array.Exists(root.GetComponentsInChildren<Text>(true),
                    t => t.text.Contains("비룡플라자 정류장에 도착했습니다. 안전하게 하차해 주세요")), Is.True);
            }
            finally
            {
                PlayerPrefs.SetString("InhaMobil.Passenger.Pending", savedPending); PlayerPrefs.Save();
                UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Serializable] private sealed class OrderData { public string command_id, owner_id, pickup_landmark_id, dropoff_landmark_id; }
        private sealed class PassengerServer : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly Thread worker;
            private readonly string map, version;
            private volatile bool stopped;
            public volatile int PostCount;
            public volatile int CancelCount;
            public volatile int EarlyDropoffCount;
            public OrderData Order;
            public string Url { get; }
            public PassengerServer(string map, string version)
            {
                this.map = map; this.version = version; listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                worker = new Thread(Serve) { IsBackground = true }; worker.Start();
            }
            /// <summary>Server-side dispatch result for the request; null keeps it QUEUED without a vehicle.</summary>
            public volatile string DispatchedStatus;
            /// <summary>JSON vehicle entries of the shared state (comma separated).</summary>
            public volatile string VehiclesJson = "";
            private string Request
            {
                get
                {
                    if (Order == null) return "";
                    string dispatched = DispatchedStatus;
                    string dropoff = EarlyDropoffCount > 0 ? "biryong_plaza" : (Order.dropoff_landmark_id ?? "hitech");
                    return "{\"id\":\"mobile-request\",\"owner_id\":\"mobile-test\",\"status\":\"" +
                        (CancelCount > 0 ? "CANCELLED" : dispatched ?? "QUEUED") + "\"" +
                        ",\"pickup_landmark_id\":\"" + (Order.pickup_landmark_id ?? "main_gate") + "\"" +
                        ",\"dropoff_landmark_id\":\"" + dropoff + "\"" +
                        (EarlyDropoffCount > 0 ? ",\"early_dropoff\":true" : "") +
                        (dispatched != null ? ",\"vehicle_id\":\"V01\"" : "") + "}";
                }
            }
            private void Serve()
            {
                try
                {
                    while (!stopped)
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true))
                    {
                        stream.ReadTimeout = 5000;
                        string line = reader.ReadLine(); if (line == null) continue;
                        int length = 0; string header;
                        while (!string.IsNullOrEmpty(header = reader.ReadLine()))
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(header.Substring(15).Trim());
                        string response;
                        if (line.StartsWith("POST "))
                        {
                            var body = new char[length]; int read = 0;
                            while (read < length) { int count = reader.Read(body, read, length - read); if (count == 0) break; read += count; }
                            if (line.Contains("/cancel ")) Interlocked.Increment(ref CancelCount);
                            else if (line.Contains("/early-dropoff ")) Interlocked.Increment(ref EarlyDropoffCount);
                            else { Order = JsonUtility.FromJson<OrderData>(new string(body)); Interlocked.Increment(ref PostCount); }
                            response = "{\"accepted\":true,\"request\":" + Request + "}";
                        }
                        else if (line.Contains("/early-dropoff"))
                            response = "{\"request_id\":\"mobile-request\",\"landmark_id\":\"biryong_plaza\",\"landmark_name\":\"비룡플라자\",\"stop_id\":\"biryong_plaza_road_candidate\",\"distance_m\":120,\"eta_s\":24,\"unchanged\":false}";
                        else if (line.Contains("/unity-map ")) response = map;
                        else response = "{\"run_id\":\"mobile-fixture\",\"map_version\":\"" + version + "\",\"simulation_only\":true,\"vehicles\":[" + VehiclesJson + "],\"queue\":[],\"requests\":[" + Request + "]}";
                        byte[] bytes = Encoding.UTF8.GetBytes(response);
                        byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + bytes.Length + "\r\n\r\n");
                        stream.Write(head, 0, head.Length); stream.Write(bytes, 0, bytes.Length);
                    }
                }
                catch (SocketException) { } catch (IOException) { } catch (ObjectDisposedException) { }
            }
            public void Dispose() { stopped = true; listener.Stop(); worker.Join(1000); }
        }
    }
}
