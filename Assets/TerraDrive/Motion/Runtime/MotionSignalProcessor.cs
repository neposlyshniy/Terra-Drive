using System;
using UnityEngine;

namespace TerraDrive.Motion
{
    [Serializable]
    public sealed class MotionChannelSettings
    {
        [Min(0)] public float smoothingSeconds = 0.08f;
        [Tooltip("TEST absolute limit only. Not a confirmed hardware safety limit.")]
        [Min(0.001f)] public float testAbsoluteLimit;
        public MotionChannelSettings(float limit) => testAbsoluteLimit = limit;
    }

    [Serializable]
    public sealed class MotionProcessingSettings
    {
        [Tooltip("All limits below apply only to this in-memory test. They do not certify any equipment.")]
        public bool applyTestLimits = true;
        public MotionChannelSettings pitch = new(90);
        public MotionChannelSettings roll = new(90);
        public MotionChannelSettings yaw = new(360);
        public MotionChannelSettings surge = new(30);
        public MotionChannelSettings sway = new(30);
        public MotionChannelSettings heave = new(30);
        public MotionChannelSettings this[int i] => i switch
        {
            0 => pitch, 1 => roll, 2 => yaw, 3 => surge, 4 => sway, 5 => heave,
            _ => throw new ArgumentOutOfRangeException(nameof(i))
        };

        public bool Validate(out string error)
        {
            for (int i = 0; i < 6; i++)
            {
                var c = this[i];
                if (c == null || !MotionChannels.Finite(c.smoothingSeconds) || c.smoothingSeconds < 0
                    || !MotionChannels.Finite(c.testAbsoluteLimit) || c.testAbsoluteLimit <= 0)
                { error = "Invalid filter/test limit in channel " + i + "."; return false; }
            }
            error = null; return true;
        }
    }

    /// <summary>Deterministic independent-channel exponential filters; no threads, I/O, vehicle writes.</summary>
    public sealed class MotionSignalProcessor
    {
        private MotionChannels previous;
        private bool primed;
        public void Reset() { previous = default; primed = false; }

        // DUSTBOUND stand reference: angles pass through; local accelerations and yaw
        // use dt/(tau+dt), and vertical peaks are retained immediately.
        public bool TryProcessReference(MotionChannels raw, double dt, out MotionChannels filtered, out string error)
        {
            filtered = default;
            if (!raw.IsFinite || !MotionChannels.Finite(dt) || dt <= 0)
            { error = "Invalid reference telemetry sample."; Reset(); return false; }
            double weight = dt / (.06 + dt), heaveWeight = dt / (.12 + dt);
            double Mix(double from, double to, double alpha) => from + (to - from) * alpha;
            double heave = Math.Abs(raw.Heave) > Math.Abs(previous.Heave) ? raw.Heave : Mix(previous.Heave, raw.Heave, heaveWeight);
            filtered = new MotionChannels(raw.Pitch, raw.Roll, Mix(previous.Yaw, raw.Yaw, weight),
                Mix(previous.Surge, raw.Surge, weight), Mix(previous.Sway, raw.Sway, weight), heave);
            if (!filtered.IsFinite) { error = "Non-finite reference filter result."; Reset(); return false; }
            previous = filtered; primed = true; error = null; return true;
        }

        public bool TryProcess(MotionChannels raw, double dt, MotionProcessingSettings settings,
            out MotionChannels filtered, out int limitedChannels, out string error)
        {
            filtered = default; limitedChannels = 0;
            if (!raw.IsFinite || !MotionChannels.Finite(dt) || dt <= 0)
            { error = "Non-finite telemetry or invalid sample interval."; Reset(); return false; }
            if (settings == null) { error = "Processing settings missing."; Reset(); return false; }
            if (!settings.Validate(out error)) { Reset(); return false; }
            int mask = 0;
            double Channel(int i)
            {
                var config = settings[i];
                double target = raw[i];
                if (settings.applyTestLimits)
                {
                    double capped = Math.Max(-config.testAbsoluteLimit, Math.Min(config.testAbsoluteLimit, target));
                    if (capped != target) mask |= 1 << i;
                    target = capped;
                }
                double alpha = config.smoothingSeconds == 0 ? 1 : 1 - Math.Exp(-dt / config.smoothingSeconds);
                double value = primed ? previous[i] + (target - previous[i]) * alpha : target;
                // Also bound existing filter state if the inspector limit changes while running.
                return settings.applyTestLimits
                    ? Math.Max(-config.testAbsoluteLimit, Math.Min(config.testAbsoluteLimit, value)) : value;
            }
            filtered = new MotionChannels(Channel(0), Channel(1), Channel(2), Channel(3), Channel(4), Channel(5));
            limitedChannels = mask;
            if (!filtered.IsFinite) { filtered = default; error = "Filter produced a non-finite value."; Reset(); return false; }
            previous = filtered; primed = true; error = null; return true;
        }
    }
}
