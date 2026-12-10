using System;
using InhaExpress.Client.Presentation;
using UnityEngine;

namespace InhaExpress.Client.Simulation
{
    /// <summary>
    /// Keeps a requested operator crossing pending until the vehicle reaches a road section where
    /// the crossing can be placed, so a request is never dropped with only an error message.
    /// Placement uses the static map and Physics only; nothing is sent to the planner.
    /// </summary>
    public sealed class PedestrianCrossingRetry : MonoBehaviour
    {
        private const float RetrySeconds = .25f;
        // A vehicle that stops or keeps to junctions must not hold the request forever.
        private const float GiveUpSeconds = 60f;
        private float giveUpAt;
        private Func<IOperatorVehicle, bool> attempt;
        private float next;
        public IOperatorVehicle Vehicle { get; private set; }
        public int Attempts { get; private set; }

        public static PedestrianCrossingRetry Schedule(IOperatorVehicle vehicle, Func<IOperatorVehicle, bool> attempt)
        {
            var retry = new GameObject("PC UI Pedestrian Crossing Retry").AddComponent<PedestrianCrossingRetry>();
            retry.Vehicle = vehicle;
            retry.attempt = attempt;
            retry.next = Time.time + RetrySeconds;
            retry.giveUpAt = Time.time + GiveUpSeconds;
            return retry;
        }

        private void Update()
        {
            if (Vehicle == null || Vehicle is Component component && component == null ||
                Vehicle.VehicleTransform == null || attempt == null || Time.time >= giveUpAt)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < next) return;
            next = Time.time + RetrySeconds;
            Attempts++;
            if (attempt(Vehicle)) Destroy(gameObject);
        }
    }
}
