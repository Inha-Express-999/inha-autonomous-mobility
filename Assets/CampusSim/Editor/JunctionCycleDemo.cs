using System.Collections;
using System.Linq;
using InhaExpress.Client.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

internal static class JunctionCycleDemo
{
    private const string Menu = "Campus/시연/삼거리 차량 3대 교착 재현";
    private const string Endpoint = "http://127.0.0.1:8765/editor-fixture/junction-cycle";
    private static readonly string[] VehicleIds = { "V01", "V02", "V03" };
    private static bool starting;

    [MenuItem(Menu, true)]
    private static bool CanStart() => EditorApplication.isPlaying && !starting;

    [MenuItem(Menu)]
    private static void Start()
    {
        var fleet = Object.FindObjectsByType<VehicleController>(FindObjectsSortMode.None)
            .Where(car => VehicleIds.Contains(car.OperatorVehicleId)).OrderBy(car => car.OperatorVehicleId).ToArray();
        if (fleet.Length != VehicleIds.Length || !fleet.Select(car => car.OperatorVehicleId).SequenceEqual(VehicleIds))
        {
            Debug.LogWarning("Junction cycle: wait for all three PC vehicles to load.");
            return;
        }
        fleet[0].StartCoroutine(Stage(fleet));
    }

    private static IEnumerator Stage(VehicleController[] fleet)
    {
        starting = true;
        try
        {
            using (var ready = UnityWebRequest.Get(Endpoint))
            {
                ready.timeout = 4;
                yield return ready.SendWebRequest();
                if (ready.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("Junction cycle: launch scripts/run_junction_cycle_demo.py on an empty session first.");
                    yield break;
                }
            }

            var center = new Vector3(55.86265f, 0f, -36.36183f);
            const float side = 3.65f;
            var rotation = Quaternion.Euler(0, -20, 0);
            var poses = new[]
            {
                center + rotation * new Vector3(-side / 2, 0, -side * .288675f),
                center + rotation * new Vector3(side / 2, 0, -side * .288675f),
                center + rotation * new Vector3(0, 0, side * .577350f),
            };
            for (int i = 0; i < poses.Length; ++i)
            {
                if (!Physics.Raycast(poses[i] + Vector3.up * 100, Vector3.down, out var hit, 150,
                        ~0, QueryTriggerInteraction.Ignore) || hit.collider.name != "Continuous asphalt network")
                {
                    Debug.LogWarning("Junction cycle: the existing asphalt at the fixture coordinates was not found.");
                    yield break;
                }
                poses[i].y = hit.point.y + .45f;
            }
            for (int i = 0; i < fleet.Length; ++i)
            {
                var body = fleet[i].VehicleBody;
                var heading = Vector3.ProjectOnPlane(poses[(i + 1) % poses.Length] - poses[i], Vector3.up);
                body.position = poses[i];
                body.rotation = Quaternion.LookRotation(heading, Vector3.up);
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                fleet[i].SetDriveCommand(0, 0, true);
            }
            Physics.SyncTransforms();
            yield return new WaitForSecondsRealtime(2.5f);
            for (int attempt = 0; attempt < 8; ++attempt)
            {
                using var start = UnityWebRequest.Post(Endpoint, "{}", "application/json");
                start.timeout = 4;
                yield return start.SendWebRequest();
                if (start.result == UnityWebRequest.Result.Success)
                {
                    Debug.Log("Junction cycle started: " + start.downloadHandler.text);
                    yield break;
                }
                yield return new WaitForSecondsRealtime(.5f);
            }
            Debug.LogWarning("Junction cycle: no fresh, stationary scan was accepted.");
        }
        finally
        {
            starting = false;
        }
    }
}
