using System;
using MOZA;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using ThrustmasterT16000M;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TerraDrive.Game
{
    public enum MenuAction
    {
        Up,
        Down,
        Left,
        Right,
        Submit,
        Back
    }

    [DefaultExecutionOrder(-250)]
    public sealed class MenuInput : MonoBehaviour
    {
        public WheelInput source;
        public event Action<MenuAction> Action;
        private static readonly MozaButton[] buttons =
        {
            MozaButton.DpadUp,
            MozaButton.DpadDown,
            MozaButton.DpadLeft,
            MozaButton.DpadRight,
            MozaButton.A,
            MozaButton.B
        };
        private bool InVR => flow != null && flow.view.ActiveMode == VrView.ViewMode.VirtualReality;
        public bool UseWheel => source != null && (source.WheelAvailable || source.UseHardwareMenu ||
            InVR && source.Mode != DrivingInputMode.Keyboard);
        public bool UseStick => UseWheel && (source.JoystickAvailable || InVR && !source.WheelAvailable);

        private static readonly Key[] keys =
        {
            Key.UpArrow,
            Key.DownArrow,
            Key.LeftArrow,
            Key.RightArrow,
            Key.Enter,
            Key.Escape
        };
        private GameFlow flow;
        private SeatPosition seat;
        private MozaSeatButtons seatButtons;
        private bool waitForRelease = true;
        private readonly float[] repeat = new float[4];
        private void Start()
        {
            seat = FindFirstObjectByType<SeatPosition>();
            seatButtons = FindFirstObjectByType<MozaSeatButtons>();
            flow = FindFirstObjectByType<GameFlow>();
        }

        private void Update()
        {
            bool adjusting = seat != null && seat.IsAdjusting;
            bool seatHandled = seatButtons != null && seatButtons.ConsumedSeatInput;
            if (adjusting || seatHandled || !Application.isFocused)
            {
                waitForRelease = true;
                return;
            }
            var keyboard = Keyboard.current;
            bool stick = source != null && source.Mode != DrivingInputMode.Keyboard && T16000MInput.IsConnected;
            MozaButtonFrame frame = default;
            if (UseWheel)
            {
                source.TryGetButtons(out frame);
            }
            if (waitForRelease)
            {
                waitForRelease = Held(keyboard, frame, stick);
                Array.Clear(repeat, 0, repeat.Length);
                return;
            }

            bool driving = flow != null && flow.State == GameFlow.FlowState.Driving;
            bool back = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            back |= stick && T16000MInput.GetButtonDown(6);
            back |= frame.Pressed(MozaButton.Menu) && flow != null && !flow.mainMenu;
            if (!driving)
            {
                back |= frame.Pressed(MozaButton.B) || stick && T16000MInput.GetButtonDown(2);
            }
            if (back)
            {
                Action?.Invoke(MenuAction.Back);
                return;
            }
            if (driving)
            {
                return;
            }

            bool submit = keyboard != null && (keyboard.enterKey.wasPressedThisFrame ||
                keyboard.numpadEnterKey.wasPressedThisFrame);
            submit |= frame.Pressed(MozaButton.A) || stick && T16000MInput.GetButtonDown(1);
            if (submit)
            {
                Action?.Invoke(MenuAction.Submit);
                return;
            }

            int hat = stick ? HatAction(T16000MInput.HatVector) : -1;
            for (int i = 0; i < repeat.Length; i++)
            {
                var button = buttons[i];
                bool held = frame.Held(button) || hat == i || keyboard != null && keyboard[keys[i]].isPressed;
                bool pressed = frame.Pressed(button) || keyboard != null && keyboard[keys[i]].wasPressedThisFrame;
                if (Repeat(i, held) || pressed)
                {
                    Action?.Invoke((MenuAction)i);
                    return;
                }
            }
        }

        private bool Held(Keyboard keyboard, MozaButtonFrame frame, bool stick)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                if (frame.Held(buttons[i]) || keyboard != null && keyboard[keys[i]].isPressed)
                {
                    return true;
                }
            }
            if (!stick)
            {
                return false;
            }
            return T16000MInput.HatVector.sqrMagnitude > .36f || T16000MInput.GetButton(1) || T16000MInput.GetButton(2) ||
                T16000MInput.GetButton(6);
        }

        private bool Repeat(int i, bool held)
        {
            if (!held)
            {
                repeat[i] = 0;
                return false;
            }
            if (Time.unscaledTime < repeat[i])
            {
                return false;
            }

            float delay = repeat[i] == 0 ? .38f : .15f;
            repeat[i] = Time.unscaledTime + delay;
            return true;
        }

        private static int HatAction(Vector2 hat)
        {
            if (hat.sqrMagnitude < .36f)
            {
                return -1;
            }
            if (Mathf.Abs(hat.x) > Mathf.Abs(hat.y))
            {
                return hat.x < 0 ? 2 : 3;
            }
            return hat.y > 0 ? 0 : 1;
        }
    }
}
