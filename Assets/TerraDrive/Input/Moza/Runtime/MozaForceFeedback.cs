using MotionCore.Vehicle.Controllers;
using TerraDrive.Game;
using TerraDrive.Motion;
using UnityEngine;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

namespace TerraDrive.Input.Moza
{
    [DisallowMultipleComponent]
    public sealed class MozaForceFeedback : MonoBehaviour
    {
        private GameFlow flow;
        private BasicCarController car;
        private WheelCollider left, right;
        private float previousLoad, previousSteer, output;
        private bool hasSample;
        private double sampledAt;
        public float NormalizedForce => output;
        public bool Armed { get; private set; }
        public string LastStopReason { get; private set; }
        public long SuccessfulWrites { get; private set; }
        public long NonzeroWrites { get; private set; }

        internal static void Attach(GameFlow owner)
        {
            var vehicle = owner.vehicleStop.vehicle;
            if (vehicle == null || !vehicle.TryGetSteeringWheels(out var left, out var right)) return;
            var feedback = vehicle.gameObject.AddComponent<MozaForceFeedback>();
            feedback.flow = owner;
            feedback.car = vehicle;
            feedback.left = left;
            feedback.right = right;
        }

        private void FixedUpdate()
        {
            if (flow == null || !flow.DrivingOutputsAllowed)
            {
                hasSample = false;
                output = 0f;
                return;
            }

            bool leftGrounded = left.GetGroundHit(out var l);
            bool rightGrounded = right.GetGroundHit(out var r);
            float gripLeft = leftGrounded ? LoadedGrip(left, l) : 0f;
            float gripRight = rightGrounded ? LoadedGrip(right, r) : 0f;
            float load = (leftGrounded ? l.force : 0f) - (rightGrounded ? r.force : 0f);
            float steer = car.CurrentInput.Steer;
            float steerRate = hasSample ? (steer - previousSteer) / Time.fixedDeltaTime : 0f;
            float roadKick = hasSample ? Mathf.Clamp((load - previousLoad) / 4000f, -.3f, .3f) : 0f;
            float roadSteer = Mathf.Clamp((left.steerAngle + right.steerAngle) / 60f, -1f, 1f);
            float speed = Mathf.InverseLerp(1f, 45f, Mathf.Abs(car.SpeedKph));
            float grip = (gripLeft + gripRight) * .5f;
            float resistance = -Mathf.Clamp(steerRate * .045f, -.22f, .22f);
            float aligning = -(.6f * roadSteer + .4f * steer) * (.2f + .8f * speed);
            float target = (aligning + resistance) * grip + roadKick * speed;
            if (!float.IsFinite(target))
            {
                hasSample = false;
                output = 0f;
                return;
            }
            output = Mathf.MoveTowards(output, Mathf.Clamp(target, -1f, 1f), 5f * Time.fixedDeltaTime);
            previousLoad = load;
            previousSteer = steer;
            hasSample = true;
            sampledAt = MotionClock.Now;
        }

        private static float LoadedGrip(WheelCollider wheel, WheelHit hit)
        {
            float slip = Mathf.Max(Mathf.Abs(hit.sidewaysSlip), Mathf.Abs(hit.forwardSlip));
            float traction = Mathf.Clamp01(wheel.sidewaysFriction.stiffness);
            return traction * Mathf.Clamp01(hit.force / 1000f) * Mathf.Lerp(1f, .25f, Mathf.InverseLerp(.15f, 1.2f, slip));
        }

        // The station coordinator calls this only after the separate bench approval and rest checks.
        public bool ArmAfterBenchApproval(float maximum, bool invertPolarity)
        {
            if (!ForceFeedbackPolicy.GameOutputEnabled) { Armed = false; LastStopReason = ForceFeedbackPolicy.Reason; return false; }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Armed || !Permitted() || !hasSample || MotionClock.Now - sampledAt > .1 ||
                !float.IsFinite(maximum) || maximum <= 0f || maximum > .1f) return false;
            window = GetActiveWindow();
            if (window == IntPtr.Zero || window != GetForegroundWindow()) return false;
            strength = invertPolarity ? -maximum : maximum;
            LastStopReason = null;
            Armed = true;
            SuccessfulWrites = NonzeroWrites = 0;
            return true;
#else
            return false;
#endif
        }

        public void Disarm()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (ForceFeedbackPolicy.GameOutputEnabled && Armed && flow != null) flow.menuInput.source.StopForce();
#endif
            Armed = false;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        private IntPtr window;
        private float strength;
        private double nextWrite;
        private bool Permitted() => Application.isFocused && flow != null && flow.DrivingOutputsAllowed &&
            flow.menuInput.source.PhysicalControlsReady;

        private void LateUpdate()
        {
            if (!ForceFeedbackPolicy.GameOutputEnabled) { Armed = false; return; }
            if (!Armed) return;
            double now = MotionClock.Now;
            if (!Permitted() || !hasSample || now - sampledAt > .1 || window != GetForegroundWindow())
            {
                LastStopReason = "Driving context, focus or fresh force sample lost";
                Disarm();
                return;
            }
            if (now < nextWrite) return;
            nextWrite = now + .02;
            int force = Mathf.RoundToInt(Mathf.Clamp(output, -1f, 1f) * strength * 10000f);
            if (!flow.menuInput.source.WriteForce(window, force, now))
            {
                LastStopReason = "MOZA SDK rejected force effect: " + flow.menuInput.source.Error;
                Disarm();
            }
            else { SuccessfulWrites++; if (force != 0) NonzeroWrites++; }
        }
#endif
        private void OnApplicationFocus(bool focused) { if (!focused) Disarm(); }
        private void OnApplicationPause(bool paused) { if (paused) Disarm(); }
        private void OnDisable() => Disarm();
        private void OnApplicationQuit() => Disarm();
    }
}
