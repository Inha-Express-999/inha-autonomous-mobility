using System;
using System.Collections.Generic;
using InhaExpress.Client.MapClient;
using UnityEngine;

namespace InhaExpress.Client.Presentation
{
    /// <summary>
    /// Presentation only: while a vehicle drives to a passenger pickup, Annyong passengers wait
    /// (Idle) at that Stop's shelter; on PICKUP_SERVICE they switch Idle → Walk and walk from the
    /// shelter into the vehicle's door, and on DROPOFF_SERVICE they step out of the door, stand
    /// (Idle) for a moment, then walk to the nearest Stop shelter before leaving. Without a shelter in reach the curb beside the door is used. The dummies have no
    /// enabled colliders and no LidarTarget, so sensors, Physics and the Python safety loop never
    /// see them, and nothing is sent to the server. Cargo requests show no dummy.
    /// </summary>
    public sealed class PassengerBoardingPresenter : MonoBehaviour
    {
        private const string PrefabPath = "Pedestrians/AnnyongPassenger";
        private const string FallbackPrefabPath = "Pedestrians/CrossingVisual";
        private const float IdleLeadSeconds = .35f;   // Idle pose before the Idle → Walk transition
        private const float WalkSpeed = 1.4f, MaxBoardingSpeed = 2.4f;
        private const float BoardingBudgetSeconds = 2.2f;  // server dwell is 3 s; the poll and rest check eat the rest
        private const float CurbDistance = 2.4f;      // curb-side approach point, measured from the door
        private const float StaggerSeconds = .5f;
        private const float AppearSeconds = .3f, VanishSeconds = .3f, LingerSeconds = .6f;
        private const float DepartureAbortMeters = 1.5f;
        private const float ApproachMeters = 45f;     // waiting passengers appear at the Stop as the vehicle nears it
        private const float ShelterSearchMeters = 25f;
        private const int MaxDummiesPerService = 3;

        private sealed class Dummy
        {
            public GameObject root;
            public Animator[] animators;
            public string vehicleId;
            public Transform vehicle, shelter;
            public Vector3 vehicleAnchor;
            public Vector3[] path;
            public int waypoint;
            public float startAt, walkAt, appearedAt = -1, arrivedAt = -1, vanishAt = -1;
            public float speed = WalkSpeed, appearFrom = 1;
            public bool boarding, walking, waiting;
            public float height;
        }

        // A service waits until the shown vehicle has come to rest, so the door is placed where the
        // vehicle actually stands (the mobile model eases in after the server sample).
        private sealed class PendingService
        {
            public string vehicleId, landmarkId;
            public Transform vehicle;
            public bool boarding;
            public int count;
            public float requestedAt, stillFor;
            public Vector3 lastPosition;
        }
        private const float StillSpeed = .3f, StillSeconds = .15f, MaxWaitSeconds = 4f;
        private readonly List<PendingService> pendingServices = new List<PendingService>();

        private CampusServerMap map;
        private Func<string, Transform> resolveVehicle;
        private GameObject prefab;
        private CampusServerMap.SharedState lastState;
        private string lastRun;
        private readonly Dictionary<string, string> lastPhase = new Dictionary<string, string>();
        private readonly List<Dummy> dummies = new List<Dummy>();
        // Passengers standing at the pickup Stop, per vehicle, and the request they were shown for.
        private readonly Dictionary<string, List<Dummy>> waitingGroups = new Dictionary<string, List<Dummy>>();
        private readonly Dictionary<string, string> waitingShownFor = new Dictionary<string, string>();
        private readonly Dictionary<Transform, Vector2> doorGeometry = new Dictionary<Transform, Vector2>();
        private readonly RaycastHit[] hits = new RaycastHit[16];
        private ServicePointVisual[] shelters;
        private Dictionary<string, string> stopLandmarks;

        public int ActiveDummies => dummies.Count;
        public int BoardingEvents { get; private set; }
        public int AlightingEvents { get; private set; }

        public void Initialize(CampusServerMap serverMap, Func<string, Transform> vehicleResolver)
        {
            map = serverMap;
            resolveVehicle = vehicleResolver;
        }

        private void Update()
        {
            ObserveServerState();
            float now = Time.time;
            for (int i = pendingServices.Count - 1; i >= 0; i--)
            {
                var service = pendingServices[i];
                if (service.vehicle == null || now - service.requestedAt > MaxWaitSeconds) { pendingServices.RemoveAt(i); continue; }
                var position = service.vehicle.position;
                float moved = Vector3.Distance(position, service.lastPosition);
                service.lastPosition = position;
                service.stillFor = moved <= StillSpeed * Mathf.Max(Time.deltaTime, 1e-4f) ? service.stillFor + Time.deltaTime : 0;
                if (service.stillFor < StillSeconds) continue;
                pendingServices.RemoveAt(i);
                StartService(service);
            }
            for (int i = dummies.Count - 1; i >= 0; i--)
                if (!Step(dummies[i], now)) { if (dummies[i].root != null) Destroy(dummies[i].root); dummies.RemoveAt(i); }
        }

        private void ObserveServerState()
        {
            var state = map != null && string.IsNullOrEmpty(map.LastError) ? map.LatestState : null;
            if (state == null || ReferenceEquals(state, lastState)) return;
            lastState = state;
            if (state.run_id != lastRun)
            {
                // A new run starts without history; never animate phases that were already under way.
                lastRun = state.run_id;
                lastPhase.Clear();
                foreach (var id in new List<string>(waitingGroups.Keys)) DismissWaiting(id);
                waitingShownFor.Clear();
            }
            if (state.vehicles == null) return;
            foreach (var vehicle in state.vehicles)
            {
                if (vehicle == null || string.IsNullOrEmpty(vehicle.id)) continue;
                // The transport job phase, not the display phase: a turn shows as MANEUVER while the
                // vehicle is still on its way to the pickup or the (possibly early) dropoff Stop.
                string phase = string.IsNullOrEmpty(vehicle.transport_phase) ? vehicle.phase : vehicle.transport_phase;
                lastPhase.TryGetValue(vehicle.id, out var previous);
                lastPhase[vehicle.id] = phase;
                var request = state.requests == null || string.IsNullOrEmpty(vehicle.request_id) ? null :
                    Array.Find(state.requests, r => r != null && r.id == vehicle.request_id);
                bool passenger = request != null && request.service_type != "CARGO";
                int count = Mathf.Clamp(request != null && request.party_size > 0 ? request.party_size : 1, 1, MaxDummiesPerService);
                var shown = resolveVehicle?.Invoke(vehicle.id);

                if (phase != "TO_PICKUP" && phase != "PICKUP_SERVICE") DismissWaiting(vehicle.id);
                else if (phase == "TO_PICKUP" && passenger && shown != null)
                    ShowWaiting(vehicle, request, shown, count);

                if (previous == null || previous == phase) continue;
                bool boarding = phase == "PICKUP_SERVICE";
                if (!boarding && phase != "DROPOFF_SERVICE") continue;
                if (request != null && request.service_type == "CARGO") continue;
                if (shown == null) continue;
                pendingServices.RemoveAll(p => p.vehicleId == vehicle.id);
                pendingServices.Add(new PendingService
                {
                    vehicleId = vehicle.id, vehicle = shown, boarding = boarding, count = count,
                    landmarkId = request == null ? null : boarding ? request.pickup_landmark_id : request.dropoff_landmark_id,
                    requestedAt = Time.time, lastPosition = shown.position
                });
            }
        }

        // While the vehicle drives to the pickup, the passengers stand at that Stop's shelter.
        private void ShowWaiting(CampusServerMap.Vehicle vehicle, CampusServerMap.TransportRequest request, Transform shown, int count)
        {
            if (waitingShownFor.TryGetValue(vehicle.id, out var shownFor) && shownFor == request.id) return;
            var routeEnd = vehicle.route_unity != null && vehicle.route_unity.Length > 0
                ? vehicle.route_unity[vehicle.route_unity.Length - 1] : shown.position;
            var shelter = FindShelter(request.pickup_landmark_id, routeEnd);
            if (shelter == null || Flat(shelter.position - shown.position).magnitude > ApproachMeters) return;
            if (!EnsurePrefab()) return;
            DismissWaiting(vehicle.id);
            waitingShownFor[vehicle.id] = request.id;
            var group = new List<Dummy>();
            for (int i = 0; i < count; i++)
            {
                var spot = ShelterSpot(shelter, i, count);
                var dummy = SpawnDummy(vehicle.id, shown, shelter, new[] { spot }, true, Time.time + i * .2f, i);
                dummy.waiting = true;
                dummy.appearFrom = 0;
                var facing = Flat(shelter.forward);
                if (facing.sqrMagnitude > 1e-4f) dummy.root.transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
                group.Add(dummy);
            }
            waitingGroups[vehicle.id] = group;
        }

        private void DismissWaiting(string vehicleId)
        {
            if (!waitingGroups.TryGetValue(vehicleId, out var group)) return;
            waitingGroups.Remove(vehicleId);
            float now = Time.time;
            foreach (var dummy in group)
                if (dummy.waiting && dummy.vanishAt < 0) dummy.vanishAt = now;
        }

        private void StartService(PendingService service)
        {
            var vehicle = service.vehicle;
            if (vehicle == null || !EnsurePrefab()) return;
            var right = Flat(vehicle.right).normalized;
            var forward = Flat(vehicle.forward).normalized;
            if (right.sqrMagnitude < .5f || forward.sqrMagnitude < .5f) return;
            var geometry = DoorGeometry(vehicle);
            waitingGroups.TryGetValue(service.vehicleId, out var waiting);
            if (service.boarding) waitingGroups.Remove(service.vehicleId);
            var shelter = waiting != null && waiting.Count > 0 && waiting[0].shelter != null ? waiting[0].shelter
                : FindShelter(service.landmarkId, vehicle.position);
            // The door faces the Stop: right-hand traffic puts it on the right, but a shelter on the
            // other side wins so nobody walks through the body.
            var side = right;
            if (shelter != null && Vector3.Dot(Flat(shelter.position - vehicle.position), right) < -.5f) side = -right;
            var door = vehicle.position + side * (geometry.x + .15f) + forward * geometry.y;
            var inside = door - side * .45f;
            int count = waiting != null && waiting.Count > 0 ? waiting.Count : service.count;
            for (int i = 0; i < count; i++)
            {
                // Spread a party along the curb so the dummies do not overlap.
                var curb = door + side * CurbDistance + forward * ((i - (count - 1) * .5f) * .9f);
                var step = door + side * .6f;
                float startAt = Time.time + i * StaggerSeconds;
                if (service.boarding)
                {
                    var existing = waiting != null && i < waiting.Count && waiting[i].root != null && waiting[i].vanishAt < 0 ? waiting[i] : null;
                    Vector3[] path;
                    if (existing != null) path = new[] { existing.root.transform.position, curb, step, inside };
                    else if (shelter != null) path = new[] { ShelterSpot(shelter, i, count), curb, step, inside };
                    else path = new[] { curb, step, inside };
                    var dummy = existing ?? SpawnDummy(service.vehicleId, vehicle, shelter, path, true, startAt, i);
                    dummy.path = path;
                    dummy.waypoint = 1;
                    dummy.waiting = false;
                    dummy.vehicle = vehicle;
                    dummy.vehicleAnchor = vehicle.position;
                    // A waiter already stands idle at the shelter; it starts walking at its slot.
                    if (existing != null) { dummy.startAt = Mathf.Max(startAt, dummy.startAt); dummy.walkAt = dummy.startAt; }
                    // Fit the walk into the dwell (brisk at most); a departing vehicle ends it anyway.
                    float budget = Mathf.Max(.8f, BoardingBudgetSeconds - i * StaggerSeconds - (dummy.walkAt - dummy.startAt));
                    dummy.speed = Mathf.Clamp(PathLength(path) / budget, WalkSpeed, MaxBoardingSpeed);
                }
                else
                {
                    var path = shelter != null
                        ? new[] { inside, step, curb, ShelterSpot(shelter, i, count) }
                        : new[] { inside, step, curb, curb + forward * (i % 2 == 0 ? 1.6f : -1.6f) + side * .4f };
                    var dummy = SpawnDummy(service.vehicleId, vehicle, shelter, path, false, startAt, i);
                    dummy.appearFrom = .75f;
                }
            }
            // Anyone left over from a larger waiting group simply leaves the Stop.
            if (service.boarding && waiting != null)
                for (int i = count; i < waiting.Count; i++) if (waiting[i].vanishAt < 0) waiting[i].vanishAt = Time.time;
            if (service.boarding) BoardingEvents++; else AlightingEvents++;
            Debug.Log($"CAMPUS_PASSENGER_{(service.boarding ? "BOARDING" : "ALIGHTING")}_VISUAL vehicle={service.vehicleId} count={count} stop={(shelter != null ? shelter.GetComponent<ServicePointVisual>().pointId : "curb")}");
        }

        private bool EnsurePrefab()
        {
            if (prefab == null) prefab = Resources.Load<GameObject>(PrefabPath) ?? Resources.Load<GameObject>(FallbackPrefabPath);
            return prefab != null;
        }

        private Dummy SpawnDummy(string vehicleId, Transform vehicle, Transform shelter, Vector3[] path, bool boarding, float startAt, int index)
        {
            var root = new GameObject((boarding ? "Boarding" : "Alighting") + " Passenger Visual " + index);
            var visual = Instantiate(prefab, root.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            // Presentation only: must never become a LiDAR return or a Physics obstacle.
            foreach (var collider in root.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var animators = root.GetComponentsInChildren<Animator>(true);
            foreach (var animator in animators)
            {
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }
            var dummy = new Dummy
            {
                root = root, animators = animators, vehicleId = vehicleId, vehicle = vehicle, shelter = shelter,
                vehicleAnchor = vehicle.position, path = path, waypoint = 1, startAt = startAt,
                walkAt = startAt + IdleLeadSeconds, boarding = boarding,
                appearFrom = boarding ? 0 : 1
            };
            float reference = shelter != null && Flat(path[0] - shelter.position).magnitude < 3f ? shelter.position.y : vehicle.position.y;
            dummy.height = SurfaceHeight(dummy, path[0], reference);
            if (float.IsNaN(dummy.height)) dummy.height = reference;
            root.transform.position = new Vector3(path[0].x, dummy.height, path[0].z);
            var facing = path.Length > 1 ? Flat(path[1] - path[0]) : Vector3.zero;
            if (facing.sqrMagnitude > 1e-4f) root.transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
            root.SetActive(false);
            dummies.Add(dummy);
            return dummy;
        }

        /// <returns>false once the dummy is finished and should be removed.</returns>
        private bool Step(Dummy dummy, float now)
        {
            if (dummy.root == null) return false;
            // The vehicle left (service cancelled or ended early): passengers still walking to it fade out.
            if (dummy.boarding && !dummy.waiting && dummy.vanishAt < 0 && (dummy.vehicle == null ||
                Vector3.Distance(dummy.vehicle.position, dummy.vehicleAnchor) > DepartureAbortMeters))
                dummy.vanishAt = now;
            if (now < dummy.startAt && dummy.vanishAt < 0) return true;
            var actor = dummy.root.transform;
            if (dummy.appearedAt < 0)
            {
                dummy.appearedAt = now;
                dummy.root.SetActive(true);
            }
            bool moving = !dummy.waiting && dummy.arrivedAt < 0 && dummy.vanishAt < 0 && now >= dummy.walkAt;
            if (moving != dummy.walking) SetWalking(dummy, moving);
            float scale = Mathf.Lerp(dummy.appearFrom, 1, Mathf.Clamp01((now - dummy.appearedAt) / AppearSeconds));
            if (moving)
            {
                var position = actor.position;
                float remaining = dummy.speed * Time.deltaTime;
                var flat = new Vector3(position.x, 0, position.z);
                while (remaining > 0 && dummy.waypoint < dummy.path.Length)
                {
                    var target = dummy.path[dummy.waypoint]; target.y = 0;
                    float distance = Vector3.Distance(flat, target);
                    if (distance > remaining)
                    {
                        var heading = target - flat;
                        flat = Vector3.MoveTowards(flat, target, remaining);
                        if (heading.sqrMagnitude > 1e-4f)
                            actor.rotation = Quaternion.Slerp(actor.rotation,
                                Quaternion.LookRotation(heading.normalized, Vector3.up), 1 - Mathf.Exp(-10f * Time.deltaTime));
                        remaining = 0;
                        break;
                    }
                    flat = target;
                    remaining -= distance;
                    dummy.waypoint++;
                }
                float ground = SurfaceHeight(dummy, flat, dummy.height);
                if (!float.IsNaN(ground)) dummy.height = Mathf.Lerp(dummy.height, ground, 1 - Mathf.Exp(-15f * Time.deltaTime));
                actor.position = new Vector3(flat.x, dummy.height, flat.z);
                if (dummy.waypoint >= dummy.path.Length)
                {
                    dummy.arrivedAt = now;
                    SetWalking(dummy, false);
                    // Boarding: disappear into the door at once. Alighting: pause at the Stop, then leave.
                    dummy.vanishAt = dummy.boarding ? now : now + LingerSeconds;
                }
            }
            if (dummy.vanishAt >= 0 && now >= dummy.vanishAt)
            {
                float t = (now - dummy.vanishAt) / VanishSeconds;
                if (t >= 1) return false;
                scale *= 1 - t;
            }
            actor.localScale = Vector3.one * Mathf.Max(.01f, scale);
            return true;
        }

        // Standing spots spread along the shelter platform, just in front of the bench.
        private static Vector3 ShelterSpot(Transform shelter, int index, int count) =>
            shelter.TransformPoint(new Vector3(Mathf.Clamp((index - (count - 1) * .5f) * .75f, -1f, 1f), 0, .15f));

        // Stop shelter model of the request's landmark nearest the given point; any Stop shelter
        // within reach otherwise. Shelters are collider-free presentation models.
        private Transform FindShelter(string landmarkId, Vector3 near)
        {
            if (shelters == null || Array.Exists(shelters, s => s == null))
                shelters = Array.FindAll(FindObjectsByType<ServicePointVisual>(FindObjectsInactive.Include, FindObjectsSortMode.None),
                    v => v.pointKind == ServerMapMarker.MarkerKind.Stop);
            if (stopLandmarks == null && map != null && map.Document?.stops != null)
            {
                stopLandmarks = new Dictionary<string, string>();
                foreach (var stop in map.Document.stops) if (stop != null) stopLandmarks[stop.id] = stop.landmark_id;
            }
            Transform best = null, bestAny = null;
            float bestDistance = ShelterSearchMeters, bestAnyDistance = ShelterSearchMeters;
            foreach (var shelter in shelters)
            {
                float distance = Flat(shelter.transform.position - near).magnitude;
                if (distance < bestAnyDistance) { bestAnyDistance = distance; bestAny = shelter.transform; }
                if (!string.IsNullOrEmpty(landmarkId) && stopLandmarks != null &&
                    stopLandmarks.TryGetValue(shelter.pointId ?? "", out var landmark) && landmark == landmarkId &&
                    distance < bestDistance) { bestDistance = distance; best = shelter.transform; }
            }
            return best != null ? best : bestAny;
        }

        // Ground under a point, lifted onto the shelter platform while standing on it.
        private float SurfaceHeight(Dummy dummy, Vector3 point, float reference)
        {
            float ground = GroundHeight(point, reference);
            if (dummy.shelter == null) return ground;
            var local = dummy.shelter.InverseTransformPoint(new Vector3(point.x, dummy.shelter.position.y, point.z));
            if (Mathf.Abs(local.x) > 1.35f || Mathf.Abs(local.z) > .65f) return ground;
            float platform = dummy.shelter.position.y + .12f;
            return float.IsNaN(ground) ? platform : Mathf.Max(ground, platform);
        }

        private static Vector3 Flat(Vector3 value) { value.y = 0; return value; }

        private static float PathLength(Vector3[] path)
        {
            float length = 0;
            for (int i = 1; i < path.Length; i++) length += Flat(path[i] - path[i - 1]).magnitude;
            return length;
        }

        private static void SetWalking(Dummy dummy, bool walking)
        {
            dummy.walking = walking;
            // The Walk cycle is authored for a normal pace; a brisk boarding walk plays it faster.
            float playback = walking ? Mathf.Clamp(dummy.speed / WalkSpeed, 1f, 1.7f) : 1f;
            foreach (var animator in dummy.animators)
                if (animator != null && animator.runtimeAnimatorController != null)
                {
                    animator.SetBool("walk", walking);
                    animator.speed = playback;
                }
        }

        // Highest walkable static surface near the expected height (curb, sidewalk or road), ignoring
        // every rigidbody: vehicles and sensor-visible pedestrians are never stood on.
        private float GroundHeight(Vector3 point, float reference)
        {
            int count = Physics.RaycastNonAlloc(new Vector3(point.x, reference + 2f, point.z), Vector3.down, hits, 5f,
                ~0, QueryTriggerInteraction.Ignore);
            float best = float.NaN;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider.attachedRigidbody != null || hits[i].normal.y < .7f) continue;
                if (Mathf.Abs(hits[i].point.y - reference) > 1.2f) continue;
                if (float.IsNaN(best) || hits[i].point.y > best) best = hits[i].point.y;
            }
            return float.IsNaN(best) ? float.NaN : best + .02f;
        }

        // x = half width of the body, y = longitudinal door position, both in the vehicle's frame.
        private Vector2 DoorGeometry(Transform vehicle)
        {
            if (doorGeometry.TryGetValue(vehicle, out var cached)) return cached;
            float halfWidth = 0, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var renderer in vehicle.GetComponentsInChildren<Renderer>())
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                var local = renderer.localBounds;
                if (local.size.magnitude > 12f) continue;   // not part of the body (e.g. debug geometry)
                for (int corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                    var world = renderer.transform.TransformPoint(local.center + Vector3.Scale(local.extents, offset));
                    var p = vehicle.InverseTransformPoint(world);
                    if (Mathf.Abs(p.x) > 3f || Mathf.Abs(p.z) > 5f) continue;
                    halfWidth = Mathf.Max(halfWidth, Mathf.Abs(p.x));
                    minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
                }
            }
            var result = halfWidth > .3f && maxZ > minZ
                ? new Vector2(Mathf.Clamp(halfWidth, .6f, 1.6f), Mathf.Clamp((minZ + maxZ) * .5f, -2f, 2f))
                : new Vector2(.95f, 0);
            doorGeometry[vehicle] = result;
            return result;
        }

        private void OnDestroy()
        {
            foreach (var dummy in dummies) if (dummy.root != null) Destroy(dummy.root);
            dummies.Clear();
            waitingGroups.Clear();
        }
    }
}
