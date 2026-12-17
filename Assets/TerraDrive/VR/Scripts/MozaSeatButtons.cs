using System;
using MOZA;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using UnityEngine;

namespace TerraDrive.VR
{
    [DefaultExecutionOrder(-350)]
    public sealed class MozaSeatButtons : MonoBehaviour
    {
        public WheelInput source;
        public SeatPosition seat;
        public bool ConsumedSeatInput { get; private set; }

        private GameFlow flow;
        private readonly float[] held = new float[6];
        private void Start()
        {
            flow = FindFirstObjectByType<GameFlow>();
        }

        private void Update()
        {
            ConsumedSeatInput = seat != null && seat.IsAdjusting;
            if (flow == null || flow.State != GameFlow.FlowState.Driving)
            {
                return;
            }
            if (source == null || !source.TryGetButtons(out var frame))
            {
                return;
            }
            if (ConsumedSeatInput)
            {
                Adjust(frame);
                return;
            }
            if (!source.AllowsHardwareDriving || source.vehicleInput.ControlsLocked)
            {
                return;
            }
            if (frame.Pressed(MozaButton.Start))
            {
                source.vehicleInput.TryToggleIgnition();
            }
            if (seat == null)
            {
                return;
            }
            if (frame.Pressed(MozaButton.X) && seat.xrMode != null)
            {
                seat.xrMode.RecenterSeatedView();
            }
            if (frame.Pressed(MozaButton.Y))
            {
                ConsumedSeatInput = true;
                Array.Clear(held, 0, held.Length);
                seat.Execute(SeatAdjustmentAction.Toggle);
            }
        }

        private void Adjust(MozaButtonFrame frame)
        {
            if (frame.Pressed(MozaButton.B) || frame.Pressed(MozaButton.Y))
            {
                seat.Execute(SeatAdjustmentAction.Cancel);
                return;
            }
            if (frame.Pressed(MozaButton.A))
            {
                seat.Execute(SeatAdjustmentAction.Confirm);
                return;
            }
            if (frame.Pressed(MozaButton.Home))
            {
                seat.Execute(SeatAdjustmentAction.Reset);
                return;
            }
            Move(frame, 0, MozaButton.DpadUp, Vector3.forward);
            Move(frame, 1, MozaButton.DpadDown, Vector3.back);
            Move(frame, 2, MozaButton.DpadLeft, Vector3.left);
            Move(frame, 3, MozaButton.DpadRight, Vector3.right);
            Move(frame, 4, MozaButton.RightPaddle, Vector3.up);
            Move(frame, 5, MozaButton.LeftPaddle, Vector3.down);
        }

        private void Move(MozaButtonFrame frame, int index, MozaButton button, Vector3 direction)
        {
            if (frame.Pressed(button))
            {
                seat.Move(direction * .01f);
                held[index] = 0;
            }
            if (!frame.Held(button))
            {
                held[index] = 0;
                return;
            }

            float delta = Mathf.Min(Time.unscaledDeltaTime, .05f);
            held[index] += delta;
            if (held[index] > .3f)
            {
                seat.Move(direction * (.08f * delta));
            }
        }
    }
}
