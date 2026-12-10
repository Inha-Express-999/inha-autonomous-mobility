using DistantLands.Cozy;
using UnityEngine;

namespace InhaExpress.Client.Simulation
{
    /// <summary>
    /// Operator time-of-day speed for COZY only (sky, shown clock and the crowd prior that follows it).
    /// 1x is real time (one real second advances the shown clock by one second); 20x and 60x scale that.
    /// Vehicle physics, sensors, control and the server run clock are never changed.
    /// The shared PerennialProfile asset is never modified; the profile speed is replaced at runtime.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CozyOperatorClock : MonoBehaviour
    {
        public static readonly float[] Choices = { 1f, 20f, 60f };
        private const float SecondsPerDay = 86400f;
        private static float scale = 1f;
        private CozyWeather sphere;

        public static float Scale => scale;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetScale() => scale = 1f;

        /// <summary>Attaches the rate override to the active COZY sphere; false when none is active.</summary>
        public static bool Ensure()
        {
            var weather = CozyWeather.instance;
            if (weather == null) return false;
            if (!weather.TryGetComponent<CozyOperatorClock>(out _)) weather.gameObject.AddComponent<CozyOperatorClock>();
            return true;
        }

        /// <summary>Accepts only the offered choices; returns false when no COZY sphere is active.</summary>
        public static bool SetScale(float value)
        {
            if (System.Array.IndexOf(Choices, value) < 0) return false;
            scale = value;
            return Ensure();
        }

        /// <summary>Jumps the shown COZY time of day; the run clock and vehicles are unaffected.</summary>
        public static bool SetTime(int hour, int minute)
        {
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59 || !Ensure()) return false;
            var time = CozyWeather.instance.timeModule;
            if (time == null) return false;
            time.currentTime = new MeridiemTime(hour, minute, 0, 0);
            return true;
        }

        /// <summary>Shown COZY time of day in seconds (0..86400); negative when no COZY sphere is active.</summary>
        public static float ReadSeconds()
        {
            var time = Ensure() ? CozyWeather.instance.timeModule : null;
            if (time == null || time.currentTime == null) return -1f;
            return Mathf.Repeat((float)time.currentTime, 1f) * SecondsPerDay;
        }

        /// <summary>Jumps the shown COZY time to a server time of day in seconds (display/crowd-prior clock only).</summary>
        public static bool SetSeconds(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || !Ensure()) return false;
            var time = CozyWeather.instance.timeModule;
            if (time == null) return false;
            time.currentTime = (MeridiemTime)(Mathf.Repeat(seconds, SecondsPerDay) / SecondsPerDay);
            return true;
        }

        private void Awake() => sphere = GetComponent<CozyWeather>();

        // After COZY's own Update (profile speed); replaces that step with the real-time rate.
        // The net step stays non-negative, and the next COZY Update wraps the day.
        private void LateUpdate()
        {
            if (sphere == null || !sphere.isActiveAndEnabled) return;
            var time = sphere.timeModule;
            if (time == null || time.perennialProfile == null || time.currentTime == null ||
                time.perennialProfile.pauseTime) return;
            time.currentTime += (scale / SecondsPerDay - time.modifiedTimeSpeed) * Time.deltaTime;
        }
    }
}
