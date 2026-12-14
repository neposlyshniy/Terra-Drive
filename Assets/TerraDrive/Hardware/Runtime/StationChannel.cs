using System;
using TerraDrive.Motion;

namespace TerraDrive.Hardware
{
    [Serializable]
    public sealed class StationChannel
    {
        public string source;
        public float scale = 1, offset, absoluteLimit, smoothingSeconds, slewPerSecond;
        public static readonly string[] Names = { "Pitch", "Roll", "Yaw", "Surge", "Sway", "Heave" };
        public static StationChannel[] Legacy()
        {
            var channels = new StationChannel[6];
            for (int i = 0; i < 6; i++) channels[i] = new StationChannel { source = Names[i] };
            return channels;
        }
        public int Index { get { for (int i=0;i<6;i++) if (string.Equals(Names[i], source, StringComparison.OrdinalIgnoreCase)) return i; return -1; } }
        public bool Valid => Index >= 0 && float.IsFinite(scale) && float.IsFinite(offset) &&
            float.IsFinite(absoluteLimit) && absoluteLimit >= 0 && float.IsFinite(smoothingSeconds) &&
            smoothingSeconds >= 0 && float.IsFinite(slewPerSecond) && slewPerSecond >= 0;
    }

    // Only the adapter's output is transformed; Rigidbody and the telemetry source are untouched.
    public sealed class StationChannelProcessor
    {
        readonly double[] previous = new double[6];
        readonly double[] output = new double[6];
        bool primed;
        public void Reset() { primed = false; Array.Clear(previous, 0, 6); }
        public static bool Valid(StationChannel[] channels) => channels != null && channels.Length == 6 &&
            Array.TrueForAll(channels, c => c != null && c.Valid);
        public bool Process(MotionChannels raw, StationChannel[] channels, double dt, out MotionChannels value)
        {
            value = default;
            if (!raw.IsFinite || !Valid(channels) || !MotionChannels.Finite(dt) || dt <= 0) return false;
            for (int i = 0; i < 6; i++)
            {
                var c = channels[i];
                double target = raw[c.Index] * c.scale + c.offset;
                if (!MotionChannels.Finite(target) || Math.Abs(target) > float.MaxValue) return false;
                if (c.absoluteLimit > 0) target = Math.Clamp(target, -c.absoluteLimit, c.absoluteLimit);
                double from = primed ? previous[i] : 0;
                if (c.smoothingSeconds > 0) target = from + (target - from) * (1 - Math.Exp(-dt / c.smoothingSeconds));
                if (c.slewPerSecond > 0) target = Math.Clamp(target, from - c.slewPerSecond * dt, from + c.slewPerSecond * dt);
                if (c.absoluteLimit > 0) target = Math.Clamp(target, -c.absoluteLimit, c.absoluteLimit);
                output[i] = target;
            }
            Array.Copy(output, previous, 6); primed = true;
            value = new MotionChannels(output[0], output[1], output[2], output[3], output[4], output[5]);
            return value.IsFinite;
        }
    }
}
