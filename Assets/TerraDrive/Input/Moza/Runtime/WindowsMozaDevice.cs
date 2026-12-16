#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System;
using mozaAPI;

namespace TerraDrive.Input.Moza
{
    /// <summary>Small read-only facade, injectable for tests. No force-feedback methods exist here.</summary>
    public interface IMozaSdkApi
    {
        void Install();
        HIDData Read(ref ERRORCODE error);
        void Remove();
    }

    public interface IMozaSteeringRangeApi { float ReadRange(ref ERRORCODE error); }

    public sealed class NativeMozaSdkApi : IMozaSdkApi, IMozaSteeringRangeApi
    {
        public static int InstallCalls { get; private set; }
        public void Install() { InstallCalls++; mozaAPI.mozaAPI.installMozaSDK(); }
        public HIDData Read(ref ERRORCODE error) => mozaAPI.mozaAPI.getHIDData(ref error);
        public void Remove() => mozaAPI.mozaAPI.removeMozaSDK();
        public float ReadRange(ref ERRORCODE error)
        {
            var limit = mozaAPI.mozaAPI.getMotorLimitAngle(ref error);
            return limit == null ? float.NaN : Math.Abs((float)limit.Item2);
        }
    }

    /// <summary>One explicit SDK session. Install, reads and removal must use one owning thread.</summary>
    public sealed class WindowsMozaDevice : IMozaInputDevice, IMozaButtonDevice
    {
        private static WindowsMozaDevice owner;
        public static bool HasOwner => owner != null;
        public static bool NativeRecoveryRequired { get; private set; }
        private readonly IMozaSdkApi api;
        private bool installed, disposed;
        private long sequence;
        private bool wasConnected;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private ETConstantForce force;
        private double renewAt;

        internal bool WriteForce(IntPtr window, int magnitude, double now)
        {
            if (!ForceFeedbackPolicy.GameOutputEnabled) return false;
            if (api is not NativeMozaSdkApi || !IsStarted || State != MozaDeviceState.Connected || window == IntPtr.Zero)
                return false;
            try
            {
                if (force == null)
                {
                    var error = ERRORCODE.NORMAL;
                    force = mozaAPI.mozaAPI.createWheelbaseETConstantForce(window, ref error);
                    if (force == null || error != ERRORCODE.NORMAL) { StopForce(); return false; }
                    force.setDuration(150);
                    force.setAttackTime(0);
                    force.setFadeTime(25);
                    renewAt = now;
                }
                force.setMagnitude(magnitude);
                if (now >= renewAt)
                {
                    force.start();
                    renewAt = now + .08;
                }
                return true;
            }
            catch (Exception e)
            {
                StopForce();
                Error = "MOZA force feedback: " + e.Message;
                return false;
            }
        }

        internal void StopForce()
        {
            if (!ForceFeedbackPolicy.GameOutputEnabled) return;
            var effect = force;
            force = null;
            if (effect == null) return;
            try { effect.stop(); }
            catch (Exception)
            {
                try { mozaAPI.mozaAPI.stopForceFeedback(); }
                catch (Exception e) { Error = "MOZA effect stop: " + e.Message; }
            }
        }
#endif
        public float SteeringAngleDegrees { get; private set; } = float.NaN;
        public float SteeringRangeDegrees { get; private set; } = float.NaN;
        public bool UsingAngleNormalization { get; private set; }
        public short RawSteeringCount { get; private set; }
        public short RawThrottleCount { get; private set; }
        public short RawBrakeCount { get; private set; }
        public string AxisCounts => State == MozaDeviceState.Connected
            ? $"{RawSteeringCount}/{RawThrottleCount}/{RawBrakeCount}" : "unavailable";
        public string SteeringStatus => UsingAngleNormalization
            ? $"Angle {SteeringAngleDegrees:F1}°, range {SteeringRangeDegrees:F0}° (read only)"
            : "Signed HID axis fallback; physical angle/range not confirmed";
        public bool IsStarted => installed && !disposed;
        public MozaDeviceState State { get; private set; }
        public string Error { get; private set; }
        public MozaButtonFrame Buttons { get; private set; }
        public WindowsMozaDevice(IMozaSdkApi api) => this.api = api ?? throw new ArgumentNullException(nameof(api));
        public bool Start()
        {
            if (disposed) { Error = "Create a new session after disposal."; return false; }
            if (installed) return true;
            if (NativeRecoveryRequired) { State = MozaDeviceState.Faulted; Error = "Native SDK cleanup/initialization was uncertain. Restart the application before another real SDK session."; return false; }
            if (IntPtr.Size != 8) { State = MozaDeviceState.Unsupported; Error = "Windows x64 required."; return false; }
            if (owner != null && owner != this) { State = MozaDeviceState.Faulted; Error = "Another MOZA SDK session owns this application."; return false; }
            owner = this;
            try { api.Install(); installed = true; State = MozaDeviceState.Ready; Error = null; return true; }
            catch (Exception exception) { Fail(exception); return false; }
        }

        public MozaSample Poll(double now)
        {
            if (!installed || disposed) return default;
            double began = TerraDrive.Motion.MotionClock.Now;
            try
            {
                var error = ERRORCODE.NORMAL;
                var data = api.Read(ref error);
                double received = now + (TerraDrive.Motion.MotionClock.Now - began);
                if (error != ERRORCODE.NORMAL && error != ERRORCODE.COLLECTIONCYCLEDATALOSS)
                {
                    State = error == ERRORCODE.NODEVICES ? MozaDeviceState.NoDevice
                        : error == ERRORCODE.PITHOUSENOTREADY ? MozaDeviceState.PitHouseNotReady : MozaDeviceState.Faulted;
                    Error = "MOZA SDK: " + error; Buttons = default; wasConnected = false;
                    UsingAngleNormalization = false; SteeringAngleDegrees = SteeringRangeDegrees = float.NaN; return default;
                }
                State = MozaDeviceState.Connected;
                if (!wasConnected)
                {
                    SteeringRangeDegrees = float.NaN;
                    if (api is IMozaSteeringRangeApi range)
                    {
                        // Optional read-only metadata must not disable otherwise valid HID axes.
                        try
                        {
                            var rangeError = ERRORCODE.NORMAL;
                            float value = range.ReadRange(ref rangeError);
                            if (rangeError == ERRORCODE.NORMAL && MozaSample.Finite(value) && value > 0) SteeringRangeDegrees = value;
                        }
                        catch (Exception) { SteeringRangeDegrees = float.NaN; }
                    }
                }
                wasConnected = true; SteeringAngleDegrees = data.fSteeringWheelAngle;
                UsingAngleNormalization = MozaSample.Finite(SteeringRangeDegrees) && MozaSample.Finite(SteeringAngleDegrees);
                Error = error == ERRORCODE.COLLECTIONCYCLEDATALOSS ? "SDK cycle data loss: axes accepted as in imported manager; button transitions may be lost." : null;
                ulong low = 0, high = 0, pressedLow = 0, pressedHigh = 0;
                if (data.buttons != null && error == ERRORCODE.NORMAL)
                    for (int i = 1; i < Math.Min(128, data.buttons.Length); i++)
                    {
                        var button = data.buttons[i];
                        if (button.LastPressState()) { if (i < 64) low |= 1UL << i; else high |= 1UL << (i - 64); }
                        int changes = Math.Max(0, button.changeNum);
                        int presses = button.startValue ? changes / 2 : (changes + 1) / 2;
                        if (presses > 0) { if (i < 64) pressedLow |= 1UL << i; else pressedHigh |= 1UL << (i - 64); }
                    }
                bool hasHat = data.leftRocker5_8.rockerDatas?.Length > 0 || data.rightRocker9_12.rockerDatas?.Length > 0;
                if (error == ERRORCODE.NORMAL)
                {
                    if (data.leftRocker5_8.rockerDatas?.Length > 0) low |= RockerBits(data.leftRocker5_8.LastDir(), 5);
                    if (data.rightRocker9_12.rockerDatas?.Length > 0) low |= RockerBits(data.rightRocker9_12.LastDir(), 9);
                }
                // A collection-cycle overrun preserves the last good button frame until it expires.
                // Consumers track its sequence, so lost events never replay as new presses.
                // Receipt precedes optional metadata/processing: those must not rejuvenate HID data.
                if (error == ERRORCODE.NORMAL)
                    Buttons = new MozaButtonFrame(low, high, sequence + 1, received, data.buttons != null || hasHat, pressedLow, pressedHigh);
                RawSteeringCount = data.steeringWheelAxle;
                RawThrottleCount = data.throttle;
                RawBrakeCount = data.brake;
                float steering = UsingAngleNormalization ? data.fSteeringWheelAngle / (SteeringRangeDegrees * .5f) : data.steeringWheelAxle / 32767f;
                return new MozaSample(Math.Max(-1, Math.Min(1, steering)),
                    Axis01(data.throttle), Axis01(data.brake), Axis01(data.handbrake), data.buttonHandbrake, true, ++sequence, received);
            }
            catch (Exception exception) { Fail(exception); return default; }
        }
        private static float Axis01(short raw) => (raw + 32768f) / 65535f;
        // SDK logical button numbers, taken from imported MozaWheelManager; not ES bindings.
        private static ulong RockerBits(ROCKEREDIR d, int first)
        {
            ulong b = 0;
            if (d == ROCKEREDIR.UP || d == ROCKEREDIR.LEFTUP || d == ROCKEREDIR.RIGHTUP) b |= 1UL << first;
            if (d == ROCKEREDIR.RIGHT || d == ROCKEREDIR.RIGHTUP || d == ROCKEREDIR.RIGHTDOWM) b |= 1UL << (first + 1);
            if (d == ROCKEREDIR.DOWM || d == ROCKEREDIR.RIGHTDOWM || d == ROCKEREDIR.LEFTDOWM) b |= 1UL << (first + 2);
            if (d == ROCKEREDIR.LEFT || d == ROCKEREDIR.LEFTUP || d == ROCKEREDIR.LEFTDOWM) b |= 1UL << (first + 3);
            return b;
        }
        private void Fail(Exception exception)
        {
            if (api is NativeMozaSdkApi && !installed && exception is not DllNotFoundException && exception is not BadImageFormatException && exception is not EntryPointNotFoundException)
                NativeRecoveryRequired = true; // install returns void; partial native initialization cannot be queried
            string message = exception.GetType().Name + ": " + exception.Message;
            Dispose(); State = MozaDeviceState.Faulted; Error = message + (Error == null ? "" : "; " + Error);
        }
        public void Dispose()
        {
            if (disposed) return;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            StopForce();
#endif
            disposed = true;
            wasConnected = false; UsingAngleNormalization = false;
            SteeringAngleDegrees = SteeringRangeDegrees = float.NaN;
            Buttons = default;
            try { if (installed) api.Remove(); }
            catch (Exception exception)
            {
                if (api is NativeMozaSdkApi) NativeRecoveryRequired = true;
                Error = "SDK cleanup: " + exception.Message;
            }
            finally { installed = false; if (owner == this) owner = null; State = MozaDeviceState.Stopped; }
        }
    }
}
#endif
