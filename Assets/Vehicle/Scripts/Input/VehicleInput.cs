using UnityEngine;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Controllers;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;

#endif
namespace MotionCore.Vehicle.Input
{
    public interface IVehicleDirectionGuard
    {
        bool CanShift { get; }
    }

    [DefaultExecutionOrder(-200)]
    public sealed class VehicleInput : MonoBehaviour
    {
        private const string HorizontalAxis = "Horizontal";
        private const string VerticalAxis = "Vertical";
        [SerializeField] private bool readKeyboard = true;
        [SerializeField] private bool readGamepad = true;
        private VehicleBase vehicle;
        private IVehicleInputSource source;
        private IVehicleDirectionGuard directionGuard;
        private int ignitionFrame = -1;
        private object controlLock;
        private bool waitForRelease;
        private CarInput lockedCommand;
        public bool HasSelectedSource => source != null;
        public bool AllowsKeyboardDriving => source is not IVehicleInputRouting routing || routing.AllowsKeyboardDriving;
        public bool AllowsHardwareDriving => source is IVehicleInputRouting routing && routing.AllowsHardwareDriving;
        public bool ControlsLocked => controlLock != null || waitForRelease;

        public bool HasControlLock(object owner) => ReferenceEquals(controlLock, owner);
        public bool TryLockControls(object owner) => TryLockControls(owner, ParkedInput());
        public bool TryLockControls(object owner, CarInput command)
        {
            if (owner == null || (controlLock != null && !ReferenceEquals(controlLock, owner)))
            {
                return false;
            }
            controlLock = owner;
            lockedCommand = command;
            if (vehicle != null)
            {
                vehicle.SetInput(lockedCommand);
            }
            return true;
        }

        public void UpdateLockedCommand(object owner, CarInput command)
        {
            if (!HasControlLock(owner))
            {
                return;
            }
            lockedCommand = command;
            if (vehicle != null)
            {
                vehicle.SetInput(command);
            }
        }

        public void UnlockControls(object owner)
        {
            if (!ReferenceEquals(controlLock, owner))
            {
                return;
            }
            controlLock = null;
            waitForRelease = true;
            if (vehicle != null)
            {
                vehicle.SetInput(ParkedInput());
            }
        }

        private static CarInput ParkedInput() => new CarInput
        {
            Handbrake = true
        };
        private CarInput SelectCommand()
        {
            var command = source == null ? ReadInput() : source.ReadVehicleInput(ReadKeyboardOnly());
            if (controlLock != null)
            {
                return lockedCommand;
            }
            if (!waitForRelease)
            {
                return command;
            }

            bool released = command.Throttle <= 0.02f && !command.Handbrake && (AllowsHardwareDriving ||
                command.Brake <= 0.02f && Mathf.Abs(command.Steer) <= 0.1f);
            if (released)
            {
                waitForRelease = false;
            }
            return ParkedInput();
        }

        public bool ClaimSource(IVehicleInputSource candidate)
        {
            if (candidate == null || (source != null && !ReferenceEquals(source, candidate)))
            {
                return false;
            }
            source = candidate;
            return true;
        }

        public void ReleaseSource(IVehicleInputSource candidate)
        {
            if (!ReferenceEquals(source, candidate))
            {
                return;
            }
            source = null;
            if (vehicle != null)
            {
                vehicle.SetInput(default);
            }
        }

        private void Awake()
        {
            vehicle = GetComponent<VehicleBase>();
            directionGuard = GetComponent<IVehicleDirectionGuard>();
        }

        private void Update()
        {
            if (vehicle == null)
            {
                return;
            }

            bool canOperatePowertrain = !ControlsLocked;
            vehicle.SetInput(SelectCommand());
            if (canOperatePowertrain && readKeyboard && AllowsKeyboardDriving && vehicle is Buggy buggy)
            {
                ReadPowertrainKeys(buggy);
            }
        }

        public bool TrySelectDirection(DriveDirection direction) => isActiveAndEnabled && !ControlsLocked &&
            Time.timeScale > 0f && (directionGuard == null || directionGuard.CanShift) && vehicle is Buggy buggy &&
            buggy.TrySelectDirection(direction);
        public bool TryToggleIgnition()
        {
            if (!isActiveAndEnabled || ControlsLocked || Time.timeScale <= 0 || ignitionFrame == Time.frameCount ||
                    vehicle is not Buggy buggy)
            {
                return false;
            }
            ignitionFrame = Time.frameCount;
            buggy.ToggleIgnition();
            return true;
        }

        private void ReadPowertrainKeys(Buggy buggy)
        {
            if (Time.timeScale <= 0f)
            {
                return;
            }

#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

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
            if (ignition)
            {
                TryToggleIgnition();
            }
            if (neutral)
            {
                TrySelectDirection(DriveDirection.Neutral);
            }
            else if (forward != reverse)
            {
                TrySelectDirection(forward ? DriveDirection.Forward : DriveDirection.Reverse);
            }
        }

        private void FixedUpdate()
        {
            if (vehicle != null && (source != null || ControlsLocked))
            {
                vehicle.SetInput(SelectCommand());
            }
        }

        private void OnDisable()
        {
            if (vehicle != null)
            {
                vehicle.SetInput(default);
            }
        }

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
                input.Nitro = input.Nitro || UnityEngine.Input.GetKey(KeyCode.LeftShift) ||
                    UnityEngine.Input.GetKey(KeyCode.RightShift);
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
