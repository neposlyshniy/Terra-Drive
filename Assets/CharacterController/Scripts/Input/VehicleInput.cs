using UnityEngine;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Controllers;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace MotionCore.Vehicle.Input
{
    [DefaultExecutionOrder(-200)]
    public sealed class VehicleInput : MonoBehaviour
    {
        private const string HorizontalAxis = "Horizontal";
        private const string VerticalAxis = "Vertical";

        [Header("Keyboard And Gamepad")]
        [SerializeField] private bool readKeyboard = true;
        [SerializeField] private bool readGamepad = true;

        private VehicleControllerBase vehicle;
        private IVehicleInputSource source;
        private object controlLock;
        private bool waitForRelease;
        private CarInput lockedCommand;
        private object filterOwner;
        private System.Func<CarInput, CarInput> commandFilter;
        public bool TrySetCommandFilter(object owner, System.Func<CarInput, CarInput> filter)
        {
            if (owner == null || filter == null || filterOwner != null && !ReferenceEquals(filterOwner, owner)) return false;
            filterOwner = owner;
            commandFilter = filter;
            return true;
        }
        public void ClearCommandFilter(object owner)
        {
            if (!ReferenceEquals(filterOwner, owner)) return;
            filterOwner = null;
            commandFilter = null;
        }
        public bool HasSelectedSource => source != null;
        public bool ControlsLocked => controlLock != null || waitForRelease;
        public bool HasControlLock(object owner) => ReferenceEquals(controlLock, owner);
        public bool TryLockControls(object owner) => TryLockControls(owner, ParkedInput());
        public bool TryLockControls(object owner, CarInput command)
        {
            if (owner == null || (controlLock != null && !ReferenceEquals(controlLock, owner))) return false;
            controlLock = owner;
            lockedCommand = command;
            if (vehicle != null) vehicle.SetInput(lockedCommand);
            return true;
        }
        public void UpdateLockedCommand(object owner, CarInput command)
        {
            if (!HasControlLock(owner)) return;
            lockedCommand = command;
            if (vehicle != null) vehicle.SetInput(command);
        }
        public void UnlockControls(object owner)
        {
            if (!ReferenceEquals(controlLock, owner)) return;
            controlLock = null; waitForRelease = true;
            if (vehicle != null) vehicle.SetInput(ParkedInput());
        }
        private static CarInput ParkedInput() => new CarInput { Handbrake = true };
        private CarInput SelectCommand()
        {
            var command = source == null ? ReadInput() : source.ReadVehicleInput(ReadKeyboardOnly());
            if (commandFilter != null) command = commandFilter(command);
            if (controlLock != null) return lockedCommand;
            if (!waitForRelease) return command;
            if (command.Throttle <= 0.02f && command.Brake <= 0.02f && Mathf.Abs(command.Steer) <= 0.1f && !command.Handbrake)
                waitForRelease = false;
            return ParkedInput(); // one final neutral step before normal driving
        }

        public bool ClaimSource(IVehicleInputSource candidate)
        {
            if (candidate == null || (source != null && !ReferenceEquals(source, candidate))) return false;
            source = candidate; return true;
        }

        public void ReleaseSource(IVehicleInputSource candidate)
        {
            if (!ReferenceEquals(source, candidate)) return;
            source = null;
            if (vehicle != null) vehicle.SetInput(default);
        }

        private void Awake()
        {
            vehicle = GetComponent<VehicleControllerBase>();
        }

        private void Update()
        {
            if (vehicle == null)
            {
                return;
            }

            bool canOperatePowertrain = !ControlsLocked;
            vehicle.SetInput(SelectCommand());
            if (canOperatePowertrain && readKeyboard && vehicle is BasicCarController buggy)
                ReadPowertrainKeys(buggy);
        }

        public bool TrySelectDirection(DriveDirection direction) =>
            isActiveAndEnabled && !ControlsLocked && Time.timeScale > 0f &&
            vehicle is BasicCarController buggy && buggy.TrySelectDirection(direction);

        private void ReadPowertrainKeys(BasicCarController buggy)
        {
            if (Time.timeScale <= 0f) return;
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            bool ignition = keyboard.iKey.wasPressedThisFrame;
            bool forward = keyboard.fKey.wasPressedThisFrame;
            bool neutral = keyboard.nKey.wasPressedThisFrame;
            bool reverse = keyboard.bKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            bool ignition = UnityEngine.Input.GetKeyDown(KeyCode.I);
            bool forward = UnityEngine.Input.GetKeyDown(KeyCode.F);
            bool neutral = UnityEngine.Input.GetKeyDown(KeyCode.N);
            bool reverse = UnityEngine.Input.GetKeyDown(KeyCode.B);
#else
            bool ignition = false, forward = false, neutral = false, reverse = false;
#endif
            if (ignition) buggy.ToggleIgnition();
            if (neutral) TrySelectDirection(DriveDirection.Neutral);
            else if (forward != reverse) TrySelectDirection(forward ? DriveDirection.Forward : DriveDirection.Reverse);
        }

        // Recheck expiry before physics resumes after a long frame. No SDK call occurs here.
        private void FixedUpdate()
        {
            if (vehicle != null && (source != null || ControlsLocked)) vehicle.SetInput(SelectCommand());
        }

        private void OnDisable() { if (vehicle != null) vehicle.SetInput(default); }

        public CarInput ReadKeyboardOnly()
        {
            CarInput input = default;
#if ENABLE_INPUT_SYSTEM
            ApplyKeyboardInput(ref input, Keyboard.current);
#elif ENABLE_LEGACY_INPUT_MANAGER
            input.Throttle = UnityEngine.Input.GetKey(KeyCode.W) || UnityEngine.Input.GetKey(KeyCode.UpArrow) ? 1 : 0;
            input.Brake = UnityEngine.Input.GetKey(KeyCode.S) || UnityEngine.Input.GetKey(KeyCode.DownArrow) ? 1 : 0;
            input.Steer = (UnityEngine.Input.GetKey(KeyCode.D) || UnityEngine.Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                - (UnityEngine.Input.GetKey(KeyCode.A) || UnityEngine.Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            input.Handbrake = UnityEngine.Input.GetKey(KeyCode.Space);
#endif
            return input;
        }

        private CarInput ReadInput()
        {
            CarInput input = default;

#if ENABLE_INPUT_SYSTEM
            if (readKeyboard)
            {
                ApplyKeyboardInput(ref input, Keyboard.current);
            }

            if (readGamepad)
            {
                ApplyGamepadInput(ref input, Gamepad.current);
            }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
            if (readKeyboard || readGamepad)
            {
                float vertical = GetAxisOrDefault(VerticalAxis);
                input.Throttle = Mathf.Max(input.Throttle, Mathf.Clamp01(vertical));
                input.Brake = Mathf.Max(input.Brake, Mathf.Clamp01(-vertical));

                input.Steer = Dominant(input.Steer, GetAxisOrDefault(HorizontalAxis));
                input.Handbrake = input.Handbrake || (readKeyboard && UnityEngine.Input.GetKey(KeyCode.Space));
                input.Nitro = input.Nitro || UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            }
#endif

            input.Throttle = Mathf.Clamp01(input.Throttle);
            input.Brake = Mathf.Clamp01(input.Brake);
            input.Steer = Mathf.Clamp(input.Steer, -1f, 1f);
            return input;
        }

#if ENABLE_INPUT_SYSTEM
        private static void ApplyKeyboardInput(ref CarInput input, Keyboard keyboard)
        {
            if (keyboard == null)
            {
                return;
            }

            float keyboardSteer = 0f;

            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            {
                keyboardSteer -= 1f;
            }

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            {
                keyboardSteer += 1f;
            }

            input.Throttle = Mathf.Max(input.Throttle, keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f);
            input.Brake = Mathf.Max(input.Brake, keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
            input.Steer = Dominant(input.Steer, keyboardSteer);
            input.Handbrake = input.Handbrake || keyboard.spaceKey.isPressed;
            input.Nitro = input.Nitro || keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
        }

        private static void ApplyGamepadInput(ref CarInput input, Gamepad gamepad)
        {
            if (gamepad == null)
            {
                return;
            }

            input.Throttle = Mathf.Max(input.Throttle, gamepad.rightTrigger.ReadValue());
            input.Brake = Mathf.Max(input.Brake, gamepad.leftTrigger.ReadValue());
            input.Steer = Dominant(input.Steer, gamepad.leftStick.ReadValue().x);
            input.Nitro = input.Nitro || gamepad.rightShoulder.isPressed;
        }
#endif

        private static float GetAxisOrDefault(string axisName)
        {
            if (string.IsNullOrWhiteSpace(axisName))
            {
                return 0f;
            }

            try
            {
                return UnityEngine.Input.GetAxisRaw(axisName);
            }
            catch (System.ArgumentException)
            {
                return 0f;
            }
        }

        private static float Dominant(float current, float candidate)
        {
            return Mathf.Abs(candidate) > Mathf.Abs(current) ? candidate : current;
        }
    }
}
