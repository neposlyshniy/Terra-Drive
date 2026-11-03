using System;
using System.Diagnostics;

namespace TerraDrive.Motion
{
    /// <summary>Same order/units as the imported 4DOF data contract. No output or SDK dependency.</summary>
    public readonly struct MotionChannels
    {
        public readonly double Pitch, Roll, Yaw, Surge, Sway, Heave;
        public MotionChannels(double pitch, double roll, double yaw, double surge, double sway, double heave)
        { Pitch = pitch; Roll = roll; Yaw = yaw; Surge = surge; Sway = sway; Heave = heave; }
        public static MotionChannels Zero => default;
        public double this[int index] => index switch
        {
            0 => Pitch, 1 => Roll, 2 => Yaw, 3 => Surge, 4 => Sway, 5 => Heave,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        public bool IsFinite => Finite(Pitch) && Finite(Roll) && Finite(Yaw)
            && Finite(Surge) && Finite(Sway) && Finite(Heave);
        public static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    public enum MotionPreviewMode { Off, MemoryOnly }
    public enum MotionPreviewState { Stopped, WarmingUp, Fresh, Paused, Stale, MissingBody, DuplicateSource, Faulted }

    /// <summary>Value snapshot. Invalid snapshots expose zero channels, never the last moving frame.</summary>
    public readonly struct MotionFrame
    {
        public readonly MotionChannels Raw, Filtered;
        public readonly long Sequence;
        public readonly double Timestamp;
        public readonly bool Valid;
        public readonly int LimitedChannels;
        public MotionFrame(MotionChannels raw, MotionChannels filtered, long sequence, double timestamp, int limited)
        { Raw = raw; Filtered = filtered; Sequence = sequence; Timestamp = timestamp; Valid = true; LimitedChannels = limited; }
        public bool IsFreshAt(double now, double timeout) => Valid && Sequence > 0 && Raw.IsFinite && Filtered.IsFinite
            && MotionChannels.Finite(now) && MotionChannels.Finite(Timestamp) && MotionChannels.Finite(timeout)
            && timeout > 0 && now >= Timestamp && now - Timestamp <= timeout;
    }

    /// <summary>Independent of timeScale and physics time; all access remains on Unity's main thread.</summary>
    public static class MotionClock
    {
        public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
    }
}
