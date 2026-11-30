using DistantLands.Cozy;
using UnityEngine;

namespace InhaExpress.Client.Simulation
{
    /// <summary>
    /// Operator time-of-day speed for COZY only (sky, shown clock and the crowd prior that follows it).
    /// Vehicle physics, sensors, control and the server run clock stay at 1x.
    /// The shared PerennialProfile asset is never modified; the extra time is added at runtime.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CozyOperatorClock : MonoBehaviour
    {
        public static readonly float[] Choices = { 1f, 1.5f, 2f };
        private static float scale = 1f;
        private CozyWeather sphere;

        public static float Scale => scale;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetScale() => scale = 1f;

        /// <summary>Accepts only the offered choices; returns false when no COZY sphere is active.</summary>
        public static bool SetScale(float value)
        {
            if (System.Array.IndexOf(Choices, value) < 0) return false;
            scale = value;
            var weather = CozyWeather.instance;
            if (weather == null) return false;
            if (!weather.TryGetComponent<CozyOperatorClock>(out _)) weather.gameObject.AddComponent<CozyOperatorClock>();
            return true;
        }

        private void Awake() => sphere = GetComponent<CozyWeather>();

        // After COZY's own Update (which adds 1x); the next COZY Update wraps the day.
        private void LateUpdate()
        {
            if (scale == 1f || sphere == null || !sphere.isActiveAndEnabled) return;
            var time = sphere.timeModule;
            if (time == null || time.perennialProfile == null || time.currentTime == null) return;
            time.currentTime += time.modifiedTimeSpeed * (scale - 1f) * Time.deltaTime;
        }
    }
}
