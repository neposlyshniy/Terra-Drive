using System;
using MotionCore.Vehicle.Core;
using UnityEngine;

namespace TerraDrive.Input.Moza
{
    public enum DrivingInputMode { Keyboard, MOZA, Auto }
    public enum MozaBackend { InputSystem = 0, SoftwareSimulator = 1, WindowsSdk = 0 } // 0 migrates existing scene/JSON values without starting SDK.
    public enum MozaDeviceState { Stopped, Ready, Connected, NoDevice, PitHouseNotReady, Faulted, Unsupported }
    public enum DrivingInputSource { None, Keyboard, MOZA }

    public readonly struct MozaButtonFrame
    {
        public readonly ulong Low, High;
        public readonly ulong PressedLow, PressedHigh;
        public readonly long Sequence;
        public readonly double Timestamp;
        public readonly bool Valid;
        public MozaButtonFrame(ulong low, ulong high, long sequence, double timestamp, bool valid, ulong pressedLow = 0, ulong pressedHigh = 0)
        { Low = low; High = high; Sequence = sequence; Timestamp = timestamp; Valid = valid; PressedLow = pressedLow; PressedHigh = pressedHigh; }
        public bool Held(int number) => number > 0 && number < 128 && (number < 64 ? (Low & (1UL << number)) != 0 : (High & (1UL << (number - 64))) != 0);
        public bool Pressed(int number) => number > 0 && number < 128 && (number < 64 ? (PressedLow & (1UL << number)) != 0 : (PressedHigh & (1UL << (number - 64))) != 0);
        public bool Fresh(double now, double timeout) => Valid && Sequence > 0 && MozaSample.Finite(now) && MozaSample.Finite(Timestamp) && now >= Timestamp && now - Timestamp <= timeout;
    }
    public interface IMozaButtonDevice { MozaButtonFrame Buttons { get; } }

    public readonly struct MozaSample
    {
        public readonly float Steering, Throttle, Brake, Handbrake;
        public readonly bool Connected, HandbrakeButton;
        public readonly bool Calibrated;
        public readonly long Sequence;
        public readonly double Timestamp;
        public MozaSample(float steering, float throttle, float brake, float handbrake, bool button, bool connected, long sequence, double timestamp, bool calibrated = false)
        { Steering = steering; Throttle = throttle; Brake = brake; Handbrake = handbrake; HandbrakeButton = button; Connected = connected; Sequence = sequence; Timestamp = timestamp; Calibrated = calibrated; }
        public bool Fresh(double now, double timeout) => Connected && Sequence > 0 && Finite(now) && Finite(Timestamp)
            && now >= Timestamp && now - Timestamp <= timeout && Finite(Steering) && Finite(Throttle) && Finite(Brake) && Finite(Handbrake);
        public static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    [Serializable]
    public sealed class PedalCalibration
    {
        [Tooltip("Normalized SDK axis at low/high travel; signed HID is converted to 0..1 first.")]
        public float minimum = 0, maximum = 1;
        public bool invert;
        [Range(0, 0.45f)] public float deadZone = 0.03f;
        public bool Valid => MozaSample.Finite(minimum) && MozaSample.Finite(maximum) && maximum - minimum >= 0.001f
            && minimum >= 0 && maximum <= 1 && MozaSample.Finite(deadZone) && deadZone >= 0 && deadZone < 0.5f;
        public float Map(float value)
        {
            float t = Mathf.Clamp01((value - minimum) / (maximum - minimum));
            if (invert) t = 1 - t;
            return Mathf.Clamp01((t - deadZone) / (1 - deadZone));
        }
    }

    [Serializable]
    public sealed class MozaCalibration
    {
        [Tooltip("Signed normalized HID steering endpoints. Not degrees; calibrate with live raw diagnostics.")]
        public float steeringLeft = -1, steeringCenter = 0, steeringRight = 1;
        [Range(0, 0.45f)] public float steeringDeadZone = 0.02f;
        [Range(0.1f, 3)] public float steeringSensitivity = 1;
        public bool invertSteering;
        public PedalCalibration throttle = new(), brake = new();
        [HideInInspector] public PedalCalibration handbrake = new();
        // Legacy serialized data only. Driver handbrake is always disabled.
        [HideInInspector] public bool useHandbrake;
        [HideInInspector, Range(0.05f, 1)] public float handbrakeThreshold = 0.5f;
        [Range(0.05f, 1)] public float staleAfterSeconds = 0.25f;
        public bool Validate(out string error)
        {
            bool ok = MozaSample.Finite(steeringLeft) && MozaSample.Finite(steeringCenter) && MozaSample.Finite(steeringRight)
                && steeringLeft >= -1 && steeringRight <= 1 && steeringCenter - steeringLeft >= 0.001f && steeringRight - steeringCenter >= 0.001f
                && MozaSample.Finite(steeringDeadZone) && steeringDeadZone >= 0 && steeringDeadZone < 0.5f
                && MozaSample.Finite(steeringSensitivity) && steeringSensitivity >= 0.1f && steeringSensitivity <= 3
                && throttle != null && throttle.Valid && brake != null && brake.Valid && handbrake != null && handbrake.Valid
                && MozaSample.Finite(handbrakeThreshold) && handbrakeThreshold >= 0.05f && handbrakeThreshold <= 1
                && MozaSample.Finite(staleAfterSeconds) && staleAfterSeconds >= 0.05f && staleAfterSeconds <= 1;
            error = ok ? null : "Invalid calibration: check finite values, ordered endpoints, dead zones and timeout."; return ok;
        }
        public CarInput Map(MozaSample raw)
        {
            if (raw.Calibrated) return new CarInput { Steer = Mathf.Clamp(raw.Steering, -1, 1), Throttle = Mathf.Clamp01(raw.Throttle), Brake = Mathf.Clamp01(raw.Brake), Handbrake = false };
            float delta = raw.Steering - steeringCenter;
            float steer = Mathf.Clamp(delta / (delta < 0 ? steeringCenter - steeringLeft : steeringRight - steeringCenter), -1, 1);
            steer = Mathf.Sign(steer) * Mathf.Clamp01((Mathf.Abs(steer) - steeringDeadZone) / (1 - steeringDeadZone));
            steer = Mathf.Clamp(steer * steeringSensitivity, -1, 1) * (invertSteering ? -1 : 1);
            return new CarInput { Steer = steer, Throttle = throttle.Map(raw.Throttle), Brake = brake.Map(raw.Brake),
                Handbrake = false };
        }
    }

    /// <summary>No hardware references. Each real handoff requires released controls, never held-over throttle.</summary>
    public sealed class DrivingInputSelector
    {
        public DrivingInputSource Selected { get; private set; }
        public bool WaitingForRelease { get; private set; }
        public string Error { get; private set; }
        private bool initialized;
        public void Reset() { initialized = true; Selected = DrivingInputSource.None; WaitingForRelease = true; Error = null; }
        public CarInput Select(DrivingInputMode mode, CarInput keyboard, MozaSample sample, double now, MozaCalibration calibration)
        {
            Error = null;
            if (mode < DrivingInputMode.Keyboard || mode > DrivingInputMode.Auto)
            { Reset(); Error = "Invalid input mode."; return default; }
            bool wheelValid = false;
            CarInput wheel = default;
            if (mode != DrivingInputMode.Keyboard)
            {
                if (calibration == null) { Reset(); Error = "Calibration missing."; return default; }
                if (!calibration.Validate(out var invalid)) { Reset(); Error = invalid; return default; }
                wheelValid = sample.Fresh(now, calibration.staleAfterSeconds);
                if (wheelValid)
                {
                    wheel = calibration.Map(sample);
                    wheel.Handbrake = false;
                }
                else Error = "MOZA not connected, invalid or stale.";
            }
            var target = mode == DrivingInputMode.Keyboard || (mode == DrivingInputMode.Auto && !wheelValid)
                ? DrivingInputSource.Keyboard : wheelValid ? DrivingInputSource.MOZA : DrivingInputSource.None;
            if (target != Selected)
            {
                bool gate = initialized || target == DrivingInputSource.MOZA;
                Selected = target; initialized = true; WaitingForRelease = gate;
                if (gate) return default;
            }
            var command = target == DrivingInputSource.Keyboard ? keyboard : target == DrivingInputSource.MOZA ? wheel : default;
            if (WaitingForRelease)
            {
                if (target == DrivingInputSource.MOZA && ThrottleReleased(command) ||
                    target == DrivingInputSource.Keyboard && Released(command)) WaitingForRelease = false;
                return default;
            }
            return command;
        }
        // Steering and the service brake cannot initiate traction. Both are usable on handoff.
        public static bool ThrottleReleased(CarInput input) => input.Throttle <= 0.02f && !input.Handbrake;
        public static bool Released(CarInput input) => ThrottleReleased(input) && input.Brake <= 0.02f && Mathf.Abs(input.Steer) <= 0.1f;
    }

    public interface IMozaInputDevice : IDisposable
    {
        bool IsStarted { get; }
        MozaDeviceState State { get; }
        string Error { get; }
        bool Start();
        MozaSample Poll(double now);
    }

    /// <summary>Isolated software data; never uses vendor static state or calls the SDK.</summary>
    public sealed class SimulatedMozaDevice : IMozaInputDevice, IMozaButtonDevice
    {
        public bool IsStarted => State != MozaDeviceState.Stopped;
        public MozaDeviceState State { get; private set; }
        public string Error => null;
        public float Steering, Throttle, Brake, Handbrake;
        public bool Connected, HandbrakeButton, Freeze;
        public ulong ButtonsLow, ButtonsHigh;
        public MozaButtonFrame Buttons { get; private set; }
        private long sequence;
        private MozaSample last;
        public bool Start() { State = MozaDeviceState.Ready; return true; }
        public MozaSample Poll(double now)
        {
            if (Freeze) return last;
            State = Connected ? MozaDeviceState.Connected : MozaDeviceState.NoDevice;
            Buttons = new MozaButtonFrame(ButtonsLow, ButtonsHigh, sequence + 1, now, Connected);
            return last = new MozaSample(Steering, Throttle, Brake, Handbrake, HandbrakeButton, Connected, ++sequence, now);
        }
        public void Dispose() { State = MozaDeviceState.Stopped; last = default; Buttons = default; }
    }
}
