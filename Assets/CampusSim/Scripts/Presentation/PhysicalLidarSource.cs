using System;
using UnityEngine;
namespace InhaExpress.Client.Presentation
{
    /// <summary>
    /// Physical protocol 6 raw range image. ranges_mm is channel-major
    /// (channel * columns + column), 0 = no return. No labels or pre-filtered hits:
    /// Python segments ground from geometry only. Offsets are in the world-leveled
    /// ego frame (right, forward, up) relative to the vehicle localization origin;
    /// ground_* is the measured wheel-contact plane (proprioception).
    /// </summary>
    [Serializable] public sealed class PhysicalLidarFrame
    {
        public int tick, columns;
        public bool valid;
        public float max_range_m, azimuth_start_deg, azimuth_span_deg;
        public float[] channel_elevations_deg;
        public float sensor_lateral_m, sensor_forward_m, sensor_up_m;
        public float ground_up_m, ground_grade_forward, ground_grade_lateral;
        public int[] ranges_mm;
        // Synthetic weather/road experiment condition (week8 policy) carried with the raw scan.
        public string weather = "clear", road_condition = "dry";
        public bool observation_complete = true;
    }
    public interface IPhysicalLidarSource
    {
        PhysicalLidarFrame Capture(int tick);
        void SetSafetyFeedback(bool blocked);
    }
    public sealed class PhysicalEnvironmentState
    {
        public string weather, road_condition, visual_weather_status;
        public int sensor_count, matching_sensor_count;
        public float min_range_m;
    }

    // Simulation registers the concrete sensor, avoiding a Presentation/Simulation assembly cycle.
    public static class PhysicalLidarSource
    {
        public static Func<Transform, string, Bounds, IPhysicalLidarSource> Create;
        public static Func<PhysicalEnvironmentState> ReadEnvironment;
        public static Func<string, string, bool> ApplyEnvironment;
        // COZY time of day as "HH:mm" for display only; null when no COZY sphere is active.
        public static Func<string> ReadClock;
        // COZY time-of-day speed (1x real time, 20x, 60x). Never changes physics, sensors or the server run clock.
        public static Func<float> ReadClockScale;
        public static Func<float, bool> ApplyClockScale;
        // Jumps COZY time of day to (hour, minute); display/crowd-prior clock only.
        public static Func<int, int, bool> ApplyClockTime;
        // Seconds-precision COZY time of day used to follow the server's shared clock; negative when unavailable.
        public static Func<float> ReadClockSeconds;
        public static Func<float, bool> ApplyClockSeconds;
    }
}
