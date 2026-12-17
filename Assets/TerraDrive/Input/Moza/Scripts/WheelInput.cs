using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using ThrustmasterT16000M;
using UnityEngine;

namespace TerraDrive.Input.Moza
{
    [DefaultExecutionOrder(-400)]
    public sealed class WheelInput : MonoBehaviour, IVehicleInputSource, IVehicleInputRouting
    {
        public VehicleInput vehicleInput;
        private Buggy car;
        private DrivingInputMode mode = DrivingInputMode.Auto;
        private MozaDevice device;
        private float nextCheck;
        private WheelFrame wheel;
        private MozaButtonFrame buttons;
        private bool usedWheel;
        private bool usedStick;
        private bool paused;
        public DrivingInputMode Mode
        {
            get => mode;
            set
            {
                if (mode == value)
                {
                    return;
                }
                mode = value;
                ResetSource();
                if (mode == DrivingInputMode.Keyboard)
                {
                    StopWheel();
                }
            }
        }

        public DrivingInputSource Selected { get; private set; }
        public string DrivingFault { get; private set; }
        public CarInput Command { get; private set; }
        public bool ProtectDriving { get; set; }
        public bool WheelAvailable => wheel.Fresh;
        public bool JoystickAvailable => T16000MInput.IsConnected && float.IsFinite(T16000MInput.LongitudinalRaw);
        public bool UseHardwareMenu => buttons.Fresh && Application.isFocused && !paused;
        public float GasBeforeBrake => wheel.Input.Throttle;
        public bool WaitingForRelease { get; private set; }
        private bool Ready => !WaitingForRelease && DrivingFault == null && !paused;
        public bool AllowsHardwareDriving => Ready && Selected == DrivingInputSource.MOZA && WheelAvailable;
        public bool AllowsKeyboardDriving => (Ready && Selected == DrivingInputSource.Keyboard) || (AllowsHardwareDriving &&
            !JoystickAvailable);
        public bool PhysicalControlsReady => AllowsHardwareDriving && JoystickAvailable;
        private bool StickCentered => !JoystickAvailable || Mathf.Abs(T16000MInput.LongitudinalRaw) <= .15f;

        public bool AtRest
        {
            get
            {
                if (Mode == DrivingInputMode.MOZA && !WheelAvailable)
                {
                    return false;
                }
                if (Mode != DrivingInputMode.Keyboard && !StickCentered)
                {
                    return false;
                }
                if (WheelAvailable && !Released(wheel.Input))
                {
                    return false;
                }
                return vehicleInput != null && Released(vehicleInput.ReadKeyboardOnly());
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void UseSingleReader()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            MOZA.MozaWheelManager.AutoCreate = false;
#endif
        }

        private void OnEnable()
        {
            if (vehicleInput == null || !vehicleInput.ClaimSource(this))
            {
                enabled = false;
                return;
            }
            car = vehicleInput.GetComponent<Buggy>();
            ResetSource();
        }

        private void Update()
        {
            if (mode == DrivingInputMode.Keyboard || paused)
            {
                return;
            }
            if (device == null)
            {
                device = MozaDevice.Shared;
                device.TakeButtons();
                nextCheck = 0f;
            }
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 1f;
                device.Check();
            }
            wheel = device.ReadAxes();
            buttons = device.TakeButtons();
        }

        internal bool TryGetButtons(out MozaButtonFrame frame)
        {
            frame = default;
            if (!UseHardwareMenu)
            {
                return false;
            }
            frame = buttons;
            return true;
        }

        public CarInput ReadVehicleInput(CarInput keyboard)
        {
            Command = default;
            if (paused || Time.timeScale <= 0)
            {
                return Command;
            }
            if (device != null)
            {
                wheel = device.ReadAxes();
            }
            CheckConnection();
            var target = SelectSource();
            if (target != Selected)
            {
                Selected = target;
                WaitingForRelease = true;
            }
            if (DrivingFault != null || Selected == DrivingInputSource.None)
            {
                return Command;
            }

            bool hardware = Selected == DrivingInputSource.MOZA;
            var input = hardware ? wheel.Input : keyboard;
            if (hardware && vehicleInput.ControlsLocked && input.Throttle > .02f)
            {
                WaitingForRelease = true;
            }
            if (WaitingForRelease)
            {
                WaitingForRelease = !Released(input) || hardware && !StickCentered;
                return Command;
            }
            if (hardware)
            {
                if (ProtectDriving && !vehicleInput.ControlsLocked)
                {
                    usedWheel = true;
                    usedStick |= JoystickAvailable;
                }
                if (input.Brake > .05f)
                {
                    input.Throttle = 0;
                }
            }
            Command = input;
            return Command;
        }

        private void CheckConnection()
        {
            if (!ProtectDriving || !usedWheel)
            {
                return;
            }
            if (!WheelAvailable)
            {
                DrivingFault ??= "Потерян сигнал руля или педалей MOZA.";
            }
            else if (usedStick && !JoystickAvailable)
            {
                DrivingFault ??= "Потерян сигнал джойстика Thrustmaster.";
            }
        }

        private DrivingInputSource SelectSource()
        {
            if (mode == DrivingInputMode.Keyboard)
            {
                return DrivingInputSource.Keyboard;
            }
            if (mode == DrivingInputMode.MOZA)
            {
                return WheelAvailable ? DrivingInputSource.MOZA : DrivingInputSource.None;
            }

            bool moving = car != null && car.SpeedKph > .08f;
            if (!WheelAvailable || Selected == DrivingInputSource.Keyboard && moving)
            {
                return DrivingInputSource.Keyboard;
            }
            return DrivingInputSource.MOZA;
        }

        private static bool Released(CarInput input)
        {
            return input.Throttle <= .02f && Mathf.Abs(input.Steer) <= .1f;
        }

        public bool ReadyAfterFault()
        {
            return !paused && AtRest;
        }

        public void AcknowledgeDrivingFault()
        {
            DrivingFault = null;
            ResetSource();
        }

        private void ResetSource()
        {
            Selected = DrivingInputSource.None;
            WaitingForRelease = true;
            Command = default;
            usedWheel = false;
            usedStick = false;
        }

        private void StopWheel()
        {
            device = null;
            wheel = default;
            buttons = default;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && ProtectDriving && usedWheel)
            {
                DrivingFault ??= "Окно игры потеряло фокус во время управления рулём.";
            }
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused)
            {
                OnApplicationFocus(false);
                StopWheel();
                ResetSource();
            }
        }

        private void OnDisable()
        {
            StopWheel();
            ResetSource();
            if (vehicleInput != null)
            {
                vehicleInput.ReleaseSource(this);
            }
        }
    }
}
