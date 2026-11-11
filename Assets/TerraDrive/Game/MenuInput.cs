using System;
using System.Collections.Generic;
using TerraDrive.Input.Moza;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TerraDrive.Game
{
    public enum MenuAction { Up, Down, Left, Right, Submit, Back }

    [DefaultExecutionOrder(-250)]
    public sealed class MenuInput : MonoBehaviour
    {
        public MozaDrivingInput source;
        public MenuButtonBindings defaults;
        public event Action<MenuAction> Action;
        public event Action<int> ButtonPressed;
        public int[] Buttons { get; private set; } = new int[6];
        public string BindingError { get; private set; }
        public bool Capturing { get; set; }
        private MozaButtonFrame previous;
        private bool fresh;
        private readonly float[] repeat = new float[4];
        private readonly bool[] wasHeld = new bool[4];
        private bool suppressUntilRelease;

        public void Configure(int[] saved)
        {
            Buttons = saved != null && saved.Length == 6 ? (int[])saved.Clone()
                : defaults != null && defaults.buttons.Length == 6 ? (int[])defaults.buttons.Clone() : new int[6];
            var used = new HashSet<int>();
            BindingError = Array.Exists(Buttons, n => n < 0 || n > 127 || n != 0 && !used.Add(n))
                ? "Назначьте разные кнопки 1–127. Ноль оставляет действие свободным." : null;
            if (BindingError != null) Array.Clear(Buttons, 0, Buttons.Length);
            fresh = false;
            suppressUntilRelease = true;
            Array.Clear(wasHeld, 0, wasHeld.Length);
        }

        private void Update()
        {
            MozaButtonFrame frame = default;
            bool wheelFresh = source != null && source.TryGetButtons(out frame);
            if (!wheelFresh) { frame = default; fresh = false; }
            if (wheelFresh && !fresh) { previous = frame; fresh = true; }
            var keyboard = Keyboard.current;
            bool any = false;
            for (int i = 0; i < 6; i++) any |= frame.Held(Buttons[i]) || Held(keyboard, i);
            if (suppressUntilRelease)
            {
                if (!any) suppressUntilRelease = false;
                previous = frame;
                return;
            }
            if (wheelFresh && Capturing)
            {
                for (int i = 1; i < 128; i++)
                    if (frame.Held(i) && !previous.Held(i))
                    {
                        ButtonPressed?.Invoke(i);
                        previous = frame;
                        return;
                    }
            }
            for (int i = 0; i < 6; i++)
            {
                bool held = Held(keyboard, i) || frame.Held(Buttons[i]);
                bool pressed = Pressed(keyboard, i) || frame.Held(Buttons[i]) && !previous.Held(Buttons[i]);
                if (i < 4)
                {
                    if (!held) repeat[i] = 0f;
                    else if (!wasHeld[i]) repeat[i] = Time.unscaledTime + .38f;
                    else if (Time.unscaledTime >= repeat[i]) { pressed = true; repeat[i] = Time.unscaledTime + .15f; }
                    wasHeld[i] = held;
                }
                if (pressed && (!Capturing || i == 5)) Action?.Invoke((MenuAction)i);
            }
            previous = frame;
        }

        private static Key KeyFor(int action) => action switch
        {
            0 => Key.UpArrow, 1 => Key.DownArrow, 2 => Key.LeftArrow, 3 => Key.RightArrow,
            4 => Key.Enter, _ => Key.Escape
        };
        private static bool Held(Keyboard keyboard, int i) => keyboard != null && keyboard[KeyFor(i)].isPressed;
        private static bool Pressed(Keyboard keyboard, int i) => keyboard != null && keyboard[KeyFor(i)].wasPressedThisFrame;
    }
}
