using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using ThrustmasterT16000M;
using UnityEngine;

namespace TerraDrive.Input
{
    [DefaultExecutionOrder(-150)]
    public sealed class GearStick : MonoBehaviour, IVehicleDirectionGuard
    {
        private VehicleInput input;
        private WheelInput source;
        private Buggy car;
        private bool centered;
        public bool CanShift
        {
            get
            {
                if (car == null || car.SpeedKph > .08f)
                {
                    return false;
                }

                float gas = car.CurrentInput.Throttle;
                if (source != null && input.AllowsHardwareDriving)
                {
                    gas = source.GasBeforeBrake;
                }
                return gas <= .02f && car.CurrentInput.Brake >= .2f;
            }
        }

        private void Awake()
        {
            input = GetComponent<VehicleInput>();
            car = GetComponent<Buggy>();
            source = FindFirstObjectByType<WheelInput>();
        }

        private void OnEnable()
        {
            T16000MInput.OnDisconnected += ResetStick;
            ResetStick();
        }

        private void OnDisable()
        {
            T16000MInput.OnDisconnected -= ResetStick;
        }

        private void ResetStick()
        {
            centered = false;
        }

        private void Update()
        {
            bool available = source != null && input.AllowsHardwareDriving;
            if (!available || !Application.isFocused || input.ControlsLocked || Time.timeScale <= 0)
            {
                ResetStick();
                return;
            }

            if (!source.JoystickAvailable)
            {
                ResetStick();
                if (source.TryGetButtons(out var buttons))
                {
                    bool up = buttons.Pressed(MOZA.MozaButton.RightPaddle);
                    bool down = buttons.Pressed(MOZA.MozaButton.LeftPaddle);
                    if (up != down)
                    {
                        Shift(up ? 1 : -1);
                    }
                }
                return;
            }

            float axis = T16000MInput.LongitudinalRaw;
            if (Mathf.Abs(axis) <= .15f)
            {
                centered = true;
                return;
            }
            if (!centered || Mathf.Abs(axis) < .65f)
            {
                return;
            }
            centered = false;
            Shift(axis > 0 ? 1 : -1);
        }

        private void Shift(int step)
        {
            int next = Mathf.Clamp((int)car.Direction + step, -1, 1);
            input.TrySelectDirection((DriveDirection)next);
        }
    }
}
