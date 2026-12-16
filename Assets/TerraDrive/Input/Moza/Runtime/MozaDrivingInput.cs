using System;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Hardware;
using TerraDrive.Motion;
using ThrustmasterT16000M;
using UnityEngine;

namespace TerraDrive.Input.Moza
{
    [DefaultExecutionOrder(-400)]
    [DisallowMultipleComponent]
    public sealed class MozaDrivingInput : MonoBehaviour, IVehicleInputSource, IVehicleInputRouting
    {
        public VehicleInput vehicleInput;
        [SerializeField] private DrivingInputMode mode = DrivingInputMode.Keyboard;
        public MozaBackend backend = MozaBackend.InputSystem;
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
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            frame = device is BufferedMozaDevice ? publishedButtons : device is IMozaButtonDevice buttons ? buttons.Buttons : default;
#else
            frame = device is IMozaButtonDevice buttons ? buttons.Buttons : default;
#endif
            return OwnsInput && mode != DrivingInputMode.Keyboard && !paused && !editorPaused && calibration != null
                && frame.Fresh(MotionClock.Now, calibration.staleAfterSeconds);
        }
        public DrivingInputMode Mode
        {
            get => mode;
            set
            {
                if (mode == value) return;
                mode = value;
                selector.Reset();
                latest = default;
                if (mode == DrivingInputMode.Keyboard)
                {
                    wheelUsed = joystickUsed = false;
                    StopDevice();
                }
            }
        }
        public DrivingInputSource Selected => selector.Selected;
        public bool WaitingForRelease => selector.WaitingForRelease;
        public CarInput Command { get; private set; }
        public MozaSample Raw => CurrentSample;
        private MozaSample CurrentSample
        {
            get
            {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (device is BufferedMozaDevice buffered) return buffered.Poll(MotionClock.Now);
#endif
                return latest;
            }
        }
        public bool WheelAvailable => calibration != null && CurrentSample.Fresh(MotionClock.Now, calibration.staleAfterSeconds);
        public bool JoystickAvailable => backend == MozaBackend.InputSystem ? UsbHardware.DirectionConnected && float.IsFinite(UsbHardware.Longitudinal) : T16000MInput.IsConnected && float.IsFinite(T16000MInput.LongitudinalRaw);
        public bool AllowsKeyboardDriving => Selected == DrivingInputSource.Keyboard && !WaitingForRelease && DrivingFault == null;
        public bool AllowsHardwareDriving => Selected == DrivingInputSource.MOZA && !WaitingForRelease && DrivingFault == null && WheelAvailable;
        public bool UseHardwareMenu => WheelAvailable && mode != DrivingInputMode.Keyboard && (backend == MozaBackend.SoftwareSimulator || UsbHardware.MenuButtonsReady);
        public string DrivingFault { get; private set; }
        internal bool ProtectDriving { get; set; }
        public bool PhysicalControlsReady => AllowsHardwareDriving && JoystickAvailable && backend == MozaBackend.InputSystem && UsbHardware.Ready;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        internal bool WriteForce(System.IntPtr window, int magnitude, double now) =>
            ForceFeedbackPolicy.GameOutputEnabled && AllowsHardwareDriving && device is WindowsMozaDevice windows && windows.WriteForce(window, magnitude, now);
        internal void StopForce() { if (device is WindowsMozaDevice windows) windows.StopForce(); }
#endif
        private bool wheelUsed, joystickUsed;
        private BasicCarController car;
        public string CommandGate => DrivingFault ?? (mode == DrivingInputMode.Keyboard ? "Keyboard selected"
            : !WheelAvailable ? Error ?? "Waiting for a fresh MOZA snapshot"
            : WaitingForRelease ? "Waiting for released throttle on source handoff"
            : Selected == DrivingInputSource.Keyboard && !JoystickAvailable ? "Auto fallback: Thrustmaster axis unavailable"
            : Selected == DrivingInputSource.Keyboard ? "Auto fallback in use until vehicle is stationary"
            : "Ready");
        public string SdkAxisCounts
        {
            get
            {
                if (backend == MozaBackend.InputSystem) return UsbHardware.Configured ? "Input System: " + UsbHardware.Status : "USB-калибровка не сохранена";
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (device is BufferedMozaDevice buffered) return buffered.AxisCounts;
                if (device is WindowsMozaDevice windows) return windows.AxisCounts;
#endif
                return "unavailable";
            }
        }
        public string SteeringStatus
        {
            get
            {
                if (backend == MozaBackend.InputSystem) return "Raw AxisControl, signed calibration travel, dead zone 0.035";
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (device is BufferedMozaDevice buffered) return buffered.SteeringStatus;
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
            : device != null && device.IsStarted ? PollingStatus : startFault ? "Start failed — retry required" : "Stopped";
        private string PollingStatus
        {
            get
            {
                if (backend == MozaBackend.InputSystem) return "Unity Input System — ReadUnprocessedValue (SDK disabled)";
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (device is BufferedMozaDevice buffered) return buffered.Diagnostics;
#endif
                return "Install completed — read-only polling";
            }
        }
        private static MozaDrivingInput active;
        public static MozaDrivingInput ActiveSource => active;
        public static bool HasOwner => active != null;
        private readonly DrivingInputSelector selector = new();
        private IMozaInputDevice device;
        private MozaSample latest;
        private MozaButtonFrame publishedButtons;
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
            car = vehicleInput.GetComponent<BasicCarController>();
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
                if (HasImportedHardwareComponents()) { startFault = true; lastDeviceError = "Imported MOZA SDK manager/sample exists. Remove the conflicting SDK component before using USB input."; return; }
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
            if (device is InputSystemMozaDevice inputSystem) inputSystem.CaptureButtons(MotionClock.Now);
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (device is BufferedMozaDevice buffered) publishedButtons = buffered.CaptureButtons();
#endif
            if (device != null && !device.IsStarted)
            {
                StopDevice();
                startFault = true;
            }
        }

        private IMozaInputDevice CreateDevice()
        {
            if (backend == MozaBackend.SoftwareSimulator) return new SimulatedMozaDevice();
            if (backend != MozaBackend.InputSystem) { lastDeviceError = "Invalid backend."; return null; }
            return new InputSystemMozaDevice();
        }

        public CarInput ReadVehicleInput(CarInput keyboard)
        {
            if (SimulatorControls.Capturing) { Command = default; return Command; }
            if (!OwnsInput || !isActiveAndEnabled || paused || editorPaused || Time.timeScale <= 0 || !configured || mode != appliedMode || backend != appliedBackend)
            { Command = default; return Command; }
            // FixedUpdate precedes Update after a slow rendered frame. Read the actual
            // completed acquisition sample rather than faulting on last frame's cache.
            latest = device is InputSystemMozaDevice usb ? usb.Poll(MotionClock.Now) : CurrentSample;
            bool wheel = mode != DrivingInputMode.Keyboard && WheelAvailable;
            bool joystick = JoystickAvailable;
            if (ProtectDriving && mode != DrivingInputMode.Keyboard)
            {
                // A missing startup sample is acquisition, not loss of an active driver.
                if (wheelUsed && joystickUsed && !joystick)
                    DrivingFault ??= "Потерян сигнал джойстика Thrustmaster.";
                else if (!wheel && wheelUsed)
                    DrivingFault ??= "Потерян сигнал руля или педалей MOZA.";
            }
            bool keyboardMoving = DrivingFault == null && Selected == DrivingInputSource.Keyboard &&
                car != null && car.SpeedKph > SimulatorControls.Current.stoppedKph;
            bool fallback = mode == DrivingInputMode.Auto && (!wheel || !joystick || keyboardMoving);
            var routedMode = fallback ? DrivingInputMode.Keyboard : mode;
            var previous = Selected;
            var command = selector.Select(routedMode, keyboard, latest, MotionClock.Now, calibration);
            if (Selected != previous)
                UniversityStation.Note($"Input source {previous} → {Selected} ({mode}). {CommandGate}");
            if (ProtectDriving && AllowsHardwareDriving)
            {
                wheelUsed = true;
                joystickUsed |= joystick;
            }
            command.Handbrake = false; // Driver handbrake removed; internal parking locks remain.
            Command = DrivingFault == null ? command : default;
            return Command;
        }
        public bool ReadyAfterFault()
        {
            if (backend == MozaBackend.InputSystem && UsbHardware.WheelConnected &&
                (!UsbHardware.Ready || !float.IsFinite(UsbHardware.Axes.throttle.Value) ||
                 UsbHardware.Axes.throttle.Value > SimulatorControls.Current.releasedThrottle)) return false;
            if (Selected == DrivingInputSource.Keyboard)
                return mode != DrivingInputMode.MOZA && DrivingInputSelector.Released(vehicleInput.ReadKeyboardOnly());
            if (Selected != DrivingInputSource.MOZA || !WheelAvailable || !DrivingInputSelector.ThrottleReleased(calibration.Map(latest)))
                return false;
            if (!JoystickAvailable) return !joystickUsed;
            var controls = SimulatorControls.Current;
            float axis = backend == MozaBackend.InputSystem ? UsbHardware.Longitudinal : T16000MInput.LongitudinalRaw;
            return Mathf.Abs(axis) <= controls.axisCenter;
        }

        public void AcknowledgeDrivingFault()
        {
            DrivingFault = null;
            wheelUsed = Selected == DrivingInputSource.MOZA;
            selector.Reset();
        }
        public void RetryDevice() { StopDevice(); startFault = false; lastDeviceError = null; selector.Reset(); }
        private void StopDevice()
        {
            latest = default; publishedButtons = default; Command = default;
            if (device == null) return;
            device.Dispose();
            if (!string.IsNullOrEmpty(device.Error)) lastDeviceError = device.Error;
            device = null;
        }
        public void StopInput() { StopDevice(); selector.Reset(); }
        public void SetEditorPaused(bool value) { editorPaused = value; StopInput(); }
        private void OnApplicationPause(bool value) { paused = value; StopInput(); }
        private void OnApplicationFocus(bool value)
        {
            if (value || !OwnsInput) return;
            if (ProtectDriving && wheelUsed) DrivingFault ??= "Окно игры потеряло фокус во время аппаратного управления.";
            if (!Application.runInBackground) StopInput();
        }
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
