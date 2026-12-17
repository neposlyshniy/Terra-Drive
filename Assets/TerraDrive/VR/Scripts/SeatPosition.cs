using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.VR
{
    public enum SeatAdjustmentAction
    {
        Toggle,
        Forward,
        Backward,
        Left,
        Right,
        Up,
        Down,
        Confirm,
        Reset,
        Cancel
    }

    [DefaultExecutionOrder(-300)]
    [DisallowMultipleComponent]
    public sealed class SeatPosition : MonoBehaviour
    {
        public VrView xrMode;
        public Transform adjustmentSpace;
        public Buggy vehicle;
        public VehicleInput vehicleInput;
        public Rigidbody body;
        public Canvas menu;
        public Text menuText;
        public DriverSeatLimits limits = new();
        public string profileKey = "TerraDrive.DriverSeat.Buggy.v1";
        public bool loadOnStart = true;
        public bool IsAdjusting { get; private set; }
        public Vector3 Offset { get; private set; }
        public string Status { get; private set; } = "F6 — настройка посадки после остановки";
        public string Error { get; private set; }
        public bool SafelyStopped => body != null && vehicle != null && vehicleInput != null &&
            vehicleInput.isActiveAndEnabled && body.linearVelocity.sqrMagnitude < 0.01f &&
            body.angularVelocity.sqrMagnitude < 0.01f && vehicle.GroundedWheelCount >= 4 &&
            vehicle.AppliedThrottle < 0.02f && Time.timeScale > 0;
        public bool CanOpen => SafelyStopped && quietSince >= 0 && Time.realtimeSinceStartupAsDouble - quietSince >= 0.8 &&
            vehicle.CurrentInput.Throttle <= 0.02f && vehicle.CurrentInput.Brake <= 0.02f &&
            Mathf.Abs(vehicle.CurrentInput.Steer) <= 0.1f;

        private double quietSince = -1, nextText, hintUntil;
        private Vector3 beforeEdit;
        private readonly double[] heldAt = new double[6];
        private void Start()
        {
            if (menu != null)
            {
                menu.gameObject.SetActive(false);
            }
            if (loadOnStart)
            {
                ReloadSaved();
            }
            else
            {
                Apply(Vector3.zero);
            }
        }

        private void Update()
        {
            if (SafelyStopped)
            {
                if (quietSince < 0)
                {
                    quietSince = Time.realtimeSinceStartupAsDouble;
                }
            }
            else
            {
                quietSince = -1;
            }
            if (IsAdjusting && (!SafelyStopped || !vehicleInput.HasControlLock(this)))
            {
                Cancel();
                Status = "Настройка закрыта: автомобиль движется или блокировка потеряна.";
            }
            var keyboard = vehicleInput != null && vehicleInput.AllowsHardwareDriving ? null : Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.f6Key.wasPressedThisFrame)
                {
                    Execute(SeatAdjustmentAction.Toggle);
                }
                else if (IsAdjusting)
                {
                    if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
                    {
                        SaveAndClose();
                    }
                    else if (keyboard.escapeKey.wasPressedThisFrame)
                    {
                        Cancel();
                    }
                    else if (keyboard.rKey.wasPressedThisFrame)
                    {
                        ResetPosition();
                    }
                    else
                    {
                        Vector3 delta = Vector3.zero;
                        if (keyboard.upArrowKey.wasPressedThisFrame)
                        {
                            delta.z += 0.01f;
                        }
                        if (keyboard.downArrowKey.wasPressedThisFrame)
                        {
                            delta.z -= 0.01f;
                        }
                        if (keyboard.leftArrowKey.wasPressedThisFrame)
                        {
                            delta.x -= 0.01f;
                        }
                        if (keyboard.rightArrowKey.wasPressedThisFrame)
                        {
                            delta.x += 0.01f;
                        }
                        if (keyboard.pageUpKey.wasPressedThisFrame)
                        {
                            delta.y += 0.01f;
                        }
                        if (keyboard.pageDownKey.wasPressedThisFrame)
                        {
                            delta.y -= 0.01f;
                        }

                        delta += Held(0, keyboard.upArrowKey.isPressed, Vector3.forward) + Held(1,
                            keyboard.downArrowKey.isPressed, Vector3.back) + Held(2, keyboard.leftArrowKey.isPressed,
                            Vector3.left) + Held(3, keyboard.rightArrowKey.isPressed, Vector3.right) + Held(4,
                            keyboard.pageUpKey.isPressed, Vector3.up) + Held(5, keyboard.pageDownKey.isPressed,
                            Vector3.down);
                        if (delta != Vector3.zero)
                        {
                            Move(delta);
                        }
                    }
                }
            }
            if (IsAdjusting && Time.realtimeSinceStartupAsDouble > nextText)
            {
                UpdateText();
                nextText = Time.realtimeSinceStartupAsDouble + 0.1;
            }
            if (!IsAdjusting && menu != null && menu.gameObject.activeSelf && Time.realtimeSinceStartupAsDouble > hintUntil)
            {
                menu.gameObject.SetActive(false);
            }
        }

        private Vector3 Held(int index, bool pressed, Vector3 direction)
        {
            if (!pressed)
            {
                heldAt[index] = 0;
            }
            else if (heldAt[index] == 0)
            {
                heldAt[index] = Time.realtimeSinceStartupAsDouble;
            }
            else if (Time.realtimeSinceStartupAsDouble - heldAt[index] > 0.3)
            {
                return direction * (Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 0.08f);
            }
            return Vector3.zero;
        }

        public bool TryOpen()
        {
            if (IsAdjusting)
            {
                return true;
            }
            if (!Application.isPlaying || !isActiveAndEnabled || adjustmentSpace == null || xrMode == null ||
                    limits == null || !limits.Valid)
            {
                Error = "Seat references or limits invalid.";
                return false;
            }
            if (!CanOpen)
            {
                ShowNotice("Остановитесь, отпустите педали и руль; подождите устойчивой остановки.");
                return false;
            }
            if (!vehicleInput.TryLockControls(this))
            {
                Status = "Управление уже заблокировано другой системой.";
                return false;
            }
            beforeEdit = Offset;
            IsAdjusting = true;
            Error = null;
            for (int i = 0; i < 6; i++)
            {
                heldAt[i] = 0;
            }
            Status = "Настройка посадки — автомобиль автоматически удерживается";
            PositionMenu();
            if (menu != null)
            {
                menu.gameObject.SetActive(true);
            }
            UpdateText();
            return true;
        }

        public bool Move(Vector3 delta)
        {
            if (!IsAdjusting || !DriverSeatLimits.Finite(delta) || limits == null || !limits.Valid)
            {
                return false;
            }
            Apply(limits.Clamp(Offset + delta));
            return true;
        }

        public void ResetPosition()
        {
            if (IsAdjusting)
            {
                Apply(Vector3.zero);
            }
        }

        public bool SaveAndClose()
        {
            if (!IsAdjusting)
            {
                return false;
            }
            if (!DriverSeatOffsetStore.Save(profileKey, limits, Offset, out var error))
            {
                Error = error;
                return false;
            }
            Error = null;
            Close();
            Status = "Посадка сохранена";
            return true;
        }

        public void Cancel()
        {
            if (!IsAdjusting)
            {
                return;
            }
            Apply(beforeEdit);
            Close();
            Status = "Изменения посадки отменены";
        }

        private void Close()
        {
            IsAdjusting = false;
            if (menu != null)
            {
                menu.gameObject.SetActive(false);
            }
            if (vehicleInput != null)
            {
                vehicleInput.UnlockControls(this);
            }
        }

        public bool ReloadSaved()
        {
            if (IsAdjusting)
            {
                return false;
            }

            bool ok = DriverSeatOffsetStore.TryLoad(profileKey, limits, out var offset, out var error);
            Error = error;
            Apply(offset);
            return ok;
        }

        private void Apply(Vector3 offset)
        {
            Offset = offset;
            if (adjustmentSpace != null)
            {
                adjustmentSpace.localPosition = offset;
            }
        }

        public void Execute(SeatAdjustmentAction action)
        {
            switch (action)
            {
                case SeatAdjustmentAction.Toggle:
                    if (IsAdjusting)
                    {
                        Cancel();
                    }
                    else
                    {
                        TryOpen();
                    }

                    break;
                case SeatAdjustmentAction.Forward:
                    Move(Vector3.forward * 0.01f);
                    break;
                case SeatAdjustmentAction.Backward:
                    Move(Vector3.back * 0.01f);
                    break;
                case SeatAdjustmentAction.Left:
                    Move(Vector3.left * 0.01f);
                    break;
                case SeatAdjustmentAction.Right:
                    Move(Vector3.right * 0.01f);
                    break;
                case SeatAdjustmentAction.Up:
                    Move(Vector3.up * 0.01f);
                    break;
                case SeatAdjustmentAction.Down:
                    Move(Vector3.down * 0.01f);
                    break;
                case SeatAdjustmentAction.Confirm:
                    SaveAndClose();
                    break;
                case SeatAdjustmentAction.Reset:
                    ResetPosition();
                    break;
                case SeatAdjustmentAction.Cancel:
                    Cancel();
                    break;
            }
        }

        private void PositionMenu()
        {
            if (menu == null)
            {
                return;
            }
            var camera = xrMode.ActiveMode == VrView.ViewMode.Desktop ? xrMode.desktopCamera : xrMode.xrCamera;
            menu.worldCamera = camera;
            menu.transform.SetPositionAndRotation(camera.transform.TransformPoint(new Vector3(0, -0.08f, 0.65f)),
                camera.transform.rotation);
        }

        private void UpdateText()
        {
            if (menuText == null)
            {
                return;
            }

            string keys = "Стрелки и PgUp / PgDn   •   Enter сохранить   Esc отменить   R сбросить";
            if (vehicleInput.AllowsHardwareDriving)
            {
                keys = "Крестовина и лепестки   •   A сохранить   B отменить   Home сбросить";
            }

            menuText.text = "ПОСАДКА ВОДИТЕЛЯ\n" +
                $"Вправо {Offset.x * 100:F0} см   Вверх {Offset.y * 100:F0} см   Вперёд {Offset.z * 100:F0} см\n" + keys +
                "\nАвтомобиль удерживается\n" + Error;
        }

        private void ShowNotice(string message)
        {
            Status = message;
            if (menu == null || menuText == null || xrMode == null)
            {
                return;
            }
            PositionMenu();
            menuText.text = "ПОСАДКА ВОДИТЕЛЯ\n\n" + message;
            hintUntil = Time.realtimeSinceStartupAsDouble + 2.5;
            menu.gameObject.SetActive(true);
        }

        private void OnDisable()
        {
            Cancel();
            if (menu != null)
            {
                menu.gameObject.SetActive(false);
            }
        }

        private void OnApplicationQuit() => Cancel();
    }
}
