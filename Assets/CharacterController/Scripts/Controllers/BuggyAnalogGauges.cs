using System;
using MotionCore.Vehicle.Core;
using UnityEngine;

namespace MotionCore.Vehicle.Controllers
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BasicCarController))]
    public sealed class BuggyAnalogGauges : MonoBehaviour
    {
        [Serializable]
        private sealed class Gauge
        {
            [SerializeField] private Transform needle;
            [Tooltip("Rotation axis in the needle's original local coordinates.")]
            [SerializeField] private Vector3 localAxis = Vector3.right;
            [Tooltip("Angle offsets from the original pose, in degrees.")]
            [SerializeField] private float zeroAngle;
            [SerializeField] private float fullAngle;
            [SerializeField, Min(1f)] private float fullValue;
            [SerializeField, Min(.1f)] private float response = 18f;

            private Quaternion restRotation;
            public float Position { get; private set; }

            public Gauge(float zeroAngle, float fullAngle, float fullValue)
            {
                this.zeroAngle = zeroAngle;
                this.fullAngle = fullAngle;
                this.fullValue = fullValue;
            }

            public void CaptureRestPose()
            {
                if (needle != null) restRotation = needle.localRotation;
            }

            public void MoveToValue(float value, float deltaTime)
            {
                float target = float.IsFinite(value) ? Mathf.Clamp01(value / Mathf.Max(1f, fullValue)) : 0f;
                float next = Mathf.Lerp(Position, target, 1f - Mathf.Exp(-Mathf.Max(.1f, response) * deltaTime));
                SetPosition(Mathf.Abs(next - target) < .0002f ? target : next);
            }

            public void SetPosition(float fraction)
            {
                Position = Mathf.Clamp01(fraction);
                if (needle == null) return;
                Vector3 axis = localAxis.sqrMagnitude > .000001f ? localAxis.normalized : Vector3.right;
                needle.localRotation = restRotation * Quaternion.AngleAxis(Mathf.Lerp(zeroAngle, fullAngle, Position), axis);
            }
        }

        [SerializeField] private Gauge speedometer = new Gauge(-141f, 125f, 190f);
        [SerializeField] private Gauge tachometer = new Gauge(-126f, 126f, 6000f);
        [Header("Ignition sweep")]
        [SerializeField] private bool sweepOnStartup = true;
        [SerializeField, Min(.05f)] private float sweepRiseSeconds = .48f;
        [SerializeField, Min(.05f)] private float sweepReturnSeconds = .60f;

        private enum SweepPhase { Idle, Rising, Returning }

        private BasicCarController car;
        private EngineState previousEngineState;
        private SweepPhase sweepPhase;
        private float sweepElapsed;
        private float speedSweepStart;
        private float rpmSweepStart;

        private void Awake()
        {
            car = GetComponent<BasicCarController>();
            speedometer.CaptureRestPose();
            tachometer.CaptureRestPose();
        }

        private void OnEnable()
        {
            previousEngineState = EngineState.Off;
            sweepPhase = SweepPhase.Idle;
            speedometer.SetPosition(0f);
            tachometer.SetPosition(0f);
        }

        private void LateUpdate()
        {
            EngineState state = car.IgnitionState;
            if (sweepOnStartup && state == EngineState.Starting && previousEngineState != EngineState.Starting)
            {
                speedSweepStart = speedometer.Position;
                rpmSweepStart = tachometer.Position;
                sweepElapsed = 0f;
                sweepPhase = SweepPhase.Rising;
            }
            previousEngineState = state;

            // A normal startup can reach Running before the sweep finishes.
            if (!sweepOnStartup || state == EngineState.Off || state == EngineState.Stopping)
                sweepPhase = SweepPhase.Idle;

            float deltaTime = Time.deltaTime;
            if (sweepPhase != SweepPhase.Idle)
            {
                AdvanceSweep(deltaTime);
                return;
            }

            speedometer.MoveToValue(Mathf.Abs(car.SpeedKph), deltaTime);
            tachometer.MoveToValue(state == EngineState.Off ? 0f : car.EngineRpm, deltaTime);
        }

        private void AdvanceSweep(float deltaTime)
        {
            bool rising = sweepPhase == SweepPhase.Rising;
            float duration = Mathf.Max(.05f, rising ? sweepRiseSeconds : sweepReturnSeconds);
            sweepElapsed += deltaTime;
            float progress = Mathf.Clamp01(sweepElapsed / duration);
            float eased = Mathf.SmoothStep(0f, 1f, progress);
            speedometer.SetPosition(rising ? Mathf.Lerp(speedSweepStart, 1f, eased) : 1f - eased);
            tachometer.SetPosition(rising ? Mathf.Lerp(rpmSweepStart, 1f, eased) : 1f - eased);
            if (progress < 1f) return;
            sweepElapsed = 0f;
            sweepPhase = rising ? SweepPhase.Returning : SweepPhase.Idle;
        }
    }
}
