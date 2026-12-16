using TerraDrive.Input;
using UnityEngine;

namespace TerraDrive.Input.Moza
{
    /// <summary>Input-only Unity controls. No SDK, P/Invoke, force effect or worker is opened.</summary>
    public sealed class InputSystemMozaDevice : IMozaInputDevice, IMozaButtonDevice
    {
        public bool IsStarted { get; private set; }
        public MozaDeviceState State { get; private set; }
        public string Error => UsbHardware.Status;
        public MozaButtonFrame Buttons { get; private set; }
        long sequence, buttonSequence;
        int buttonFrame = -1;
        public bool Start() { IsStarted = true; State = MozaDeviceState.Ready; UsbHardware.Sample(); return true; }
        public MozaSample Poll(double now)
        {
            if (!IsStarted) return default;
            bool valid = UsbHardware.TryWheel(out float steer, out float gas, out float brake);
            State = valid ? MozaDeviceState.Connected : UsbHardware.WheelConnected ? MozaDeviceState.Ready : MozaDeviceState.NoDevice;
            return valid ? new MozaSample(steer, gas, brake, 0, false, true, ++sequence, now, true) : default;
        }
        public void CaptureButtons(double now)
        {
            if (buttonFrame == Time.frameCount) return;
            buttonFrame = Time.frameCount;
            Buttons = UsbHardware.ReadButtons(++buttonSequence, now);
        }
        public void Dispose() { IsStarted = false; State = MozaDeviceState.Stopped; Buttons = default; }
    }
}
