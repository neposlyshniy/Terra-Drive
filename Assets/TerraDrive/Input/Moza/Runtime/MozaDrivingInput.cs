using System;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Motion;
using UnityEngine;

namespace TerraDrive.Input.Moza
{
    [DefaultExecutionOrder(-400)]
    [DisallowMultipleComponent]
    public sealed class MozaDrivingInput : MonoBehaviour, IVehicleInputSource
    {
        public VehicleInput vehicleInput;
        [SerializeField] private DrivingInputMode mode = DrivingInputMode.Keyboard;
        public MozaBackend backend = MozaBackend.WindowsSdk;
        public MozaCalibration calibration = new();
        [Header("SOFTWARE SIMULATOR ONLY — never vendor SDK state")]
        public bool simulatedConnected, freezeSimulator;
        [Range(-1, 1)] public float simulatedSteering;
        [Range(0, 1)] public float simulatedThrottle, simulatedBrake;
        [HideInInspector] public float simulatedHandbrake;
        [HideInInspector] public bool simulatedHandbrakeButton;
        [HideInInspector] public ulong simulatedButtonsLow, simulatedButtonsHigh;
        public bool TryGetButtons(out MozaButtonFrame frame)
        {
            frame = device is IMozaButtonDevice buttons ? buttons.Buttons : default;
            return OwnsInput && mode != DrivingInputMode.Keyboard && !paused && !editorPaused && calibration != null
                && frame.Fresh(MotionClock.Now, calibration.staleAfterSeconds);
        }
        public DrivingInputMode Mode { get => mode; set { if (mode == value) return; mode = value; selector.Reset(); latest = default; if (mode == DrivingInputMode.Keyboard) StopDevice(); } }
        public DrivingInputSource Selected => selector.Selected;
        public bool WaitingForRelease => selector.WaitingForRelease;
        public CarInput Command { get; private set; }
        public MozaSample Raw => latest;
        public string SteeringStatus
        {
            get
            {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (device is WindowsMozaDevice windows) return windows.SteeringStatus;
#endif
                return backend == MozaBackend.SoftwareSimulator ? "Software simulator; no physical degrees" : "SDK not polling";
            }
        }
        public MozaDeviceState DeviceState => device?.State ?? MozaDeviceState.Stopped;
        public string Error => bindingError ?? device?.Error ?? lastDeviceError ?? selector.Error;
        public bool OwnsInput => active == this && bound;
        public string SdkStatus => mode == DrivingInputMode.Keyboard ? "Stopped — Keyboard"
            : backend == MozaBackend.SoftwareSimulator ? "SOFTWARE SIMULATOR — SDK not used"
            : device != null && device.IsStarted ? "Install completed — read-only polling" : startFault ? "Start failed — retry required" : "Stopped";
        private static MozaDrivingInput active;
        public static bool HasOwner => active != null;
        private readonly DrivingInputSelector selector = new();
        private IMozaInputDevice device;
        private MozaSample latest;
        private DrivingInputMode appliedMode;
        private MozaBackend appliedBackend;
        private bool configured, bound, paused, editorPaused, startFault;
        private string bindingError, lastDeviceError;

        private void OnEnable()
        {
            calibration=TerraDrive.Hardware.SimulatorControls.Current.calibration;
            backend=TerraDrive.Hardware.SimulatorControls.Current.backend;
            if (active != null && active != this) { bindingError = "Another MOZA input selector is already active."; return; }
            if (vehicleInput == null || !vehicleInput.ClaimSource(this)) { bindingError = "VehicleInput missing or owned by another input source."; return; }
            active = this; bound = true; bindingError = null;
        }
        private void Update()
        {
            if (!OwnsInput) return;
            if (!configured || mode != appliedMode || backend != appliedBackend)
            {
                if (configured) selector.Reset();
                StopDevice(); startFault = false; lastDeviceError = null;
                appliedMode = mode; appliedBackend = backend; configured = true;
            }
            if (mode == DrivingInputMode.Keyboard || paused || editorPaused || Time.timeScale <= 0 || !vehicleInput.isActiveAndEnabled)
            { StopDevice(); return; }
            if (mode < DrivingInputMode.Keyboard || mode > DrivingInputMode.Auto)
            { StopDevice(); lastDeviceError = "Invalid input mode; SDK start blocked."; return; }
            if (calibration == null || !calibration.Validate(out _)) { StopDevice(); return; }
            if (device == null && !startFault)
            {
                if (HasImportedHardwareComponents()) { startFault = true; lastDeviceError = "Imported MOZA manager/sample exists. Stop Play and resolve the duplicate before using SDK."; return; }
                device = CreateDevice();
                if (device == null || !device.Start()) { lastDeviceError = device?.Error ?? "Native MOZA input requires Windows x64."; device?.Dispose(); device = null; startFault = true; return; }
                lastDeviceError = null;
            }
            if (device is SimulatedMozaDevice sim)
            {
                sim.Connected = simulatedConnected; sim.Steering = simulatedSteering; sim.Throttle = simulatedThrottle;
                sim.Brake = simulatedBrake; sim.Handbrake = simulatedHandbrake; sim.HandbrakeButton = simulatedHandbrakeButton; sim.Freeze = freezeSimulator;
                sim.ButtonsLow = simulatedButtonsLow; sim.ButtonsHigh = simulatedButtonsHigh;
            }
            latest = device?.Poll(MotionClock.Now) ?? default;
        }

        private IMozaInputDevice CreateDevice()
        {
            if (backend == MozaBackend.SoftwareSimulator) return new SimulatedMozaDevice();
            if (backend != MozaBackend.WindowsSdk) { lastDeviceError = "Invalid backend."; return null; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            return new WindowsMozaDevice(new NativeMozaSdkApi());
#else
            return null;
#endif
        }

        public CarInput ReadVehicleInput(CarInput keyboard)
        {
            if (!OwnsInput || !isActiveAndEnabled || paused || editorPaused || Time.timeScale <= 0 || !configured || mode != appliedMode || backend != appliedBackend)
            { Command = default; return Command; }
            var command = selector.Select(mode, keyboard, latest, MotionClock.Now, calibration);
            command.Handbrake = false; // Driver handbrake removed; internal parking locks remain.
            Command = command;
            return Command;
        }
        public void RetryDevice() { StopDevice(); startFault = false; lastDeviceError = null; selector.Reset(); }
        private void StopDevice()
        {
            latest = default; Command = default;
            if (device == null) return;
            device.Dispose();
            if (!string.IsNullOrEmpty(device.Error)) lastDeviceError = device.Error;
            device = null;
        }
        public void StopInput() { StopDevice(); selector.Reset(); }
        public void SetEditorPaused(bool value) { editorPaused = value; StopInput(); }
        private void OnApplicationPause(bool value) { paused = value; StopInput(); }
        private void OnApplicationFocus(bool value) { if (!value && !Application.runInBackground) StopInput(); }
        private void OnDisable()
        {
            StopInput();
            if (bound && vehicleInput != null) vehicleInput.ReleaseSource(this);
            bound = false; if (active == this) active = null; configured = false;
        }
        private void OnDestroy() => StopInput();
        private void OnApplicationQuit() => StopInput();

        public static bool HasImportedHardwareComponents()
        {
            foreach (var c in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                if (c != null && c.gameObject.scene.IsValid() && (c.GetType().Namespace == "MOZA" || c.GetType().Name == "MozaCarControllerSample")) return true;
            return false;
        }
    }
}
