using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using ThrustmasterT16000M;
using UnityEngine;

namespace TerraDrive.Input
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(VehicleInput))]
    [DefaultExecutionOrder(-150)]
    [AddComponentMenu("Terra Drive/Input/T.16000M Direction Selector")]
    public sealed class T16000MDirectionSelector : MonoBehaviour
    {
        [Tooltip("Button number reported by T.16000M Input Tester. Zero leaves the direction unbound.")]
        [SerializeField, Range(0, T16000MInput.ButtonCount)] private int forwardButton;
        [SerializeField, Range(0, T16000MInput.ButtonCount)] private int neutralButton;
        [SerializeField, Range(0, T16000MInput.ButtonCount)] private int reverseButton;

        private VehicleInput vehicleInput;
        private bool armed;

        private void OnEnable()
        {
            vehicleInput = GetComponent<VehicleInput>();
            armed = false;
            T16000MInput.OnConnected += Disarm;
            T16000MInput.OnDisconnected += Disarm;
        }

        private void OnDisable()
        {
            T16000MInput.OnConnected -= Disarm;
            T16000MInput.OnDisconnected -= Disarm;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) Disarm();
        }

        private void Disarm() => armed = false;

        private void Update()
        {
            if (!T16000MInput.IsConnected || !Application.isFocused ||
                !vehicleInput.isActiveAndEnabled || vehicleInput.ControlsLocked || Time.timeScale <= 0f ||
                !BindingsAreDistinct())
            {
                Disarm();
                return;
            }

            if (!armed)
            {
                // A button already held on connection or on leaving the seat menu is not a shift.
                armed = !T16000MInput.GetButton(forwardButton) && !T16000MInput.GetButton(neutralButton) &&
                    !T16000MInput.GetButton(reverseButton);
                return;
            }

            bool forward = T16000MInput.GetButtonDown(forwardButton);
            bool reverse = T16000MInput.GetButtonDown(reverseButton);
            if (T16000MInput.GetButtonDown(neutralButton))
                vehicleInput.TrySelectDirection(DriveDirection.Neutral);
            else if (forward != reverse)
                vehicleInput.TrySelectDirection(forward ? DriveDirection.Forward : DriveDirection.Reverse);
        }

        private bool BindingsAreDistinct() =>
            (forwardButton == 0 || (forwardButton != neutralButton && forwardButton != reverseButton)) &&
            (neutralButton == 0 || neutralButton != reverseButton);
    }
}
