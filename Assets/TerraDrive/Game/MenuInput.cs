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
        private TerraDrive.VR.DriverSeatAdjustment seat;
        private TerraDrive.VR.MozaSeatButtons seatButtons;
        private GameFlow flow;
        private int controlsRevision=-1;
        private void Start() { seat=FindFirstObjectByType<TerraDrive.VR.DriverSeatAdjustment>(); seatButtons=FindFirstObjectByType<TerraDrive.VR.MozaSeatButtons>(); flow=GetComponent<GameFlow>() ?? FindFirstObjectByType<GameFlow>(); }
        private bool fresh;
        private readonly float[] repeat = new float[4];
        private readonly bool[] wasHeld = new bool[4];
        private bool suppressUntilRelease;
        private bool wheelNeedsRelease = true;
        private bool usingWheel;

        public void Configure(int[] saved)
        {
            var shared=TerraDrive.Hardware.SimulatorControls.Current;
            if(saved!=null && saved.Length==6 && Array.Exists(saved,n=>n!=0)) shared.SetMenu(saved);
            Buttons=(int[])shared.menu.Clone(); controlsRevision=shared.Revision;
            var used = new HashSet<int>();
            BindingError = Array.Exists(Buttons, n => n < 0 || n > 127 || n != 0 && !used.Add(n))
                ? "Назначьте разные кнопки 1–127. Ноль оставляет действие свободным." : null;
            if (BindingError != null) Array.Clear(Buttons, 0, Buttons.Length);
            fresh = false;
            wheelNeedsRelease = true;
            suppressUntilRelease = true;
            Array.Clear(wasHeld, 0, wasHeld.Length);
        }

        private void Update()
        {
            if(TerraDrive.Hardware.SimulatorControls.Capturing){fresh=false;wheelNeedsRelease=true;suppressUntilRelease=true;return;}
            var shared=TerraDrive.Hardware.SimulatorControls.Current;
            if(controlsRevision!=shared.Revision) Configure(null);
            if(seat!=null&&seat.IsAdjusting || seatButtons!=null&&seatButtons.ConsumedSeatInput) { fresh=false; wheelNeedsRelease=true; suppressUntilRelease=true; return; }
            bool useWheel = source != null && source.UseHardwareMenu;
            if (useWheel != usingWheel)
            {
                usingWheel = useWheel;
                fresh = false;
                wheelNeedsRelease = suppressUntilRelease = true;
                Array.Clear(wasHeld, 0, wasHeld.Length);
            }
            MozaButtonFrame frame = default;
            bool wheelFresh = useWheel && source.TryGetButtons(out frame);
            if (!wheelFresh) { frame = default; fresh = false; wheelNeedsRelease = true; }
            if (wheelFresh && wheelNeedsRelease)
            {
                // An unrelated held wheel button/selector must not block the six menu actions.
                bool mappedHeld = false;
                foreach (int number in Buttons) mappedHeld |= frame.Held(number);
                if (!mappedHeld) wheelNeedsRelease = false;
                else { frame = default; wheelFresh = false; }
            }
            if (wheelFresh && !fresh) { previous = frame; fresh = true; }
            bool newWheelFrame = wheelFresh && frame.Sequence != previous.Sequence;
            var keyboard = useWheel ? null : Keyboard.current;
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
                    if (frame.Held(i) && !previous.Held(i) || newWheelFrame && frame.Pressed(i))
                    {
                        ButtonPressed?.Invoke(i);
                        previous = frame;
                        return;
                    }
            }
            for (int i = 0; i < 6; i++)
            {
                bool held = Held(keyboard, i) || frame.Held(Buttons[i]);
                bool pressed = Pressed(keyboard, i) || frame.Held(Buttons[i]) && !previous.Held(Buttons[i]) || newWheelFrame && frame.Pressed(Buttons[i]);
                if (i < 4)
                {
                    if (!held) repeat[i] = 0f;
                    else if (!wasHeld[i]) repeat[i] = Time.unscaledTime + .38f;
                    else if (Time.unscaledTime >= repeat[i]) { pressed = true; repeat[i] = Time.unscaledTime + .15f; }
                    wasHeld[i] = held;
                }
                // Physical B is Back only; MENU opens pause. Keyboard Esc retains its existing dual role.
                if(i==5 && flow!=null && flow.State==GameFlow.FlowState.Driving) pressed=Pressed(keyboard,i);
                if (pressed && (!Capturing || i == 5))
                {
                    if (flow != null && flow.State != GameFlow.FlowState.Driving)
                        TerraDrive.Hardware.UniversityStation.Note((useWheel ? "MOZA" : "Keyboard") + " menu " + (MenuAction)i + " → " + flow.State);
                    Action?.Invoke((MenuAction)i);
                }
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
