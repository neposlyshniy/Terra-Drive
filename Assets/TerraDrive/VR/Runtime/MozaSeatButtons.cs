using System;
using System.Collections.Generic;
using TerraDrive.Input.Moza;
using UnityEngine;

namespace TerraDrive.VR
{
    [Serializable]
    public sealed class SeatButtonBindings
    {
        [Tooltip("0 = UNASSIGNED. SDK numbers 1..127, confirm on the actual rim; no model defaults.")]
        public int toggle, forward, backward, left, right, up, down, confirm, reset, cancel;
        public int[] ToArray() => new[] { toggle, forward, backward, left, right, up, down, confirm, reset, cancel };
    }
    /// <summary>Consumes existing SDK poll snapshots only. No SDK installation or extra hardware read.</summary>
    [DefaultExecutionOrder(-350)]
    public sealed class MozaSeatButtons : MonoBehaviour
    {
        public MozaDrivingInput source;
        public DriverSeatAdjustment seat;
        public SeatButtonBindings bindings = new();
        public string Error { get; private set; }
        private int[] numbers;
        private bool dirty = true, wasFresh;
        private MozaButtonFrame previous;
        private readonly float[] heldSeconds = new float[10];
        private static readonly SeatAdjustmentAction[] Actions = { SeatAdjustmentAction.Toggle, SeatAdjustmentAction.Forward, SeatAdjustmentAction.Backward,
            SeatAdjustmentAction.Left, SeatAdjustmentAction.Right, SeatAdjustmentAction.Up, SeatAdjustmentAction.Down,
            SeatAdjustmentAction.Confirm, SeatAdjustmentAction.Reset, SeatAdjustmentAction.Cancel };
        private void OnValidate() => dirty = true;
        public void Revalidate() => dirty = true;
        private void OnEnable() { dirty = true; wasFresh = false; }
        private void Update()
        {
            if (dirty)
            {
                dirty = false; Error = null; numbers = bindings?.ToArray();
                var seen = new HashSet<int>();
                if (numbers == null || Array.Exists(numbers, n => n < 0 || n > 127 || (n != 0 && !seen.Add(n))))
                    Error = "MOZA seat buttons: use unique numbers 1..127 or 0 (unassigned).";
                wasFresh = false;
            }
            if (Error != null || source == null || seat == null || !source.TryGetButtons(out var frame))
            { wasFresh = false; previous = default; return; }
            if (!wasFresh) { previous = frame; wasFresh = true; Array.Clear(heldSeconds, 0, heldSeconds.Length); return; } // no synthetic reconnect edge
            for (int i = 0; i < numbers.Length; i++)
            {
                bool held = frame.Held(numbers[i]);
                bool pressed = held && !previous.Held(numbers[i]);
                if (pressed) seat.Execute(Actions[i]);
                if (!held) heldSeconds[i] = 0;
                else
                {
                    heldSeconds[i] += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                    if (!pressed && heldSeconds[i] > 0.3f && i >= 1 && i <= 6 && seat.IsAdjusting)
                    {
                        Vector3 direction = i == 1 ? Vector3.forward : i == 2 ? Vector3.back : i == 3 ? Vector3.left : i == 4 ? Vector3.right : i == 5 ? Vector3.up : Vector3.down;
                        seat.Move(direction * (Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 0.08f));
                    }
                }
            }
            previous = frame;
        }
    }
}
