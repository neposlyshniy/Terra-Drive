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

    public sealed class NativeMozaSdkApi : IMozaSdkApi
    {
        public static int InstallCalls { get; private set; }
        public void Install() { InstallCalls++; mozaAPI.mozaAPI.installMozaSDK(); }
        public HIDData Read(ref ERRORCODE error) => mozaAPI.mozaAPI.getHIDData(ref error);
        public void Remove() => mozaAPI.mozaAPI.removeMozaSDK();
    }

    /// <summary>One explicit SDK session, polled on the Unity main thread like the imported manager.</summary>
    public sealed class WindowsMozaDevice : IMozaInputDevice, IMozaButtonDevice
    {
        private static WindowsMozaDevice owner;
        public static bool HasOwner => owner != null;
        public static bool NativeRecoveryRequired { get; private set; }
        private readonly IMozaSdkApi api;
        private bool installed, disposed;
        private long sequence;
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
            try
            {
                var error = ERRORCODE.NORMAL;
                var data = api.Read(ref error);
                if (error != ERRORCODE.NORMAL && error != ERRORCODE.COLLECTIONCYCLEDATALOSS)
                {
                    State = error == ERRORCODE.NODEVICES ? MozaDeviceState.NoDevice
                        : error == ERRORCODE.PITHOUSENOTREADY ? MozaDeviceState.PitHouseNotReady : MozaDeviceState.Faulted;
                    Error = "MOZA SDK: " + error; Buttons = default; return default;
                }
                State = MozaDeviceState.Connected;
                Error = error == ERRORCODE.COLLECTIONCYCLEDATALOSS ? "SDK cycle data loss: axes accepted as in imported manager; button transitions may be lost." : null;
                ulong low = 0, high = 0;
                if (data.buttons != null && error == ERRORCODE.NORMAL)
                    for (int i = 1; i < Math.Min(128, data.buttons.Length); i++)
                        if (data.buttons[i].LastPressState()) { if (i < 64) low |= 1UL << i; else high |= 1UL << (i - 64); }
                Buttons = new MozaButtonFrame(low, high, sequence + 1, now, data.buttons != null && error == ERRORCODE.NORMAL);
                // These exact signed HID conventions are used by the imported MozaWheelManager.
                // Use the axis, not a guessed physical wheel angle/range or a particular device model.
                return new MozaSample(Math.Max(-1, Math.Min(1, data.steeringWheelAxle / 32767f)),
                    Axis01(data.throttle), Axis01(data.brake), Axis01(data.handbrake), data.buttonHandbrake, true, ++sequence, now);
            }
            catch (Exception exception) { Fail(exception); return default; }
        }
        private static float Axis01(short raw) => (raw + 32768f) / 65535f;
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
            disposed = true;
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
