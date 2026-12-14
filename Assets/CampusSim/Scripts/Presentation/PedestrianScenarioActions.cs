using System;
using UnityEngine;

namespace InhaExpress.Client.Presentation
{
    // Editor/simulation actions only. No pedestrian pose or control decision crosses this bridge.
    public static class PedestrianScenarioActions
    {
        public static Func<IOperatorVehicle, string> SpawnAhead;
        public static Func<string> ReadStatus;
        // True while a requested crossing waits for a placeable road section ahead of the vehicle.
        public static Func<bool> IsPending;
        // True while a crossing is pending or its actor is still in the scene.
        public static Func<bool> IsBusy;
        // Number of crossing actors actually placed in the scene (manual, retried or automatic).
        public static int SpawnSerial;
        // Display-only pose of the currently active triggered pedestrian for mobile presentation sync.
        public static Func<(Vector3 position, float headingDeg, bool walking)?> ReadActivePose;
    }
}
