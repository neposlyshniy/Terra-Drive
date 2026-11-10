using System;
using UnityEngine;

namespace MotionCore.Vehicle.Core
{
    public enum EngineState { Off, Starting, Running, Stopping }
    public enum DriveDirection { Neutral = 0, Forward = 1, Reverse = -1 }

    /// <summary>Single-shaft engine with a slipping launch clutch and a continuously variable ratio.</summary>
    [Serializable]
    public sealed class BuggyPowertrain
    {
        private const float RpmToRadians = Mathf.PI / 30f;

        [Header("Engine")]
        [SerializeField, Min(600f)] private float idleRpm = 1450f;
        [SerializeField, Min(2000f)] private float maximumRpm = 6000f;
        [SerializeField, Min(1f)] private float peakTorqueNm = 93f;
        [SerializeField] private AnimationCurve torqueByNormalizedRpm = new AnimationCurve(
            new Keyframe(0f, .48f), new Keyframe(.242f, .62f), new Keyframe(.36f, .87f),
            new Keyframe(.53f, 1f), new Keyframe(.73f, .97f), new Keyframe(.88f, .93f),
            new Keyframe(1f, .86f));
        [SerializeField, Min(.05f)] private float inertia = .27f;
        [SerializeField, Min(1f)] private float frictionTorqueNm = 13f;
        [Tooltip("Additional engine drag at high RPM with the throttle closed.")]
        [SerializeField, Min(0f)] private float closedThrottleDragNm = 45f;
        [SerializeField, Min(.05f)] private float startSeconds = .65f;
        [SerializeField, Min(.05f)] private float stopSeconds = .35f;

        [Header("CVT and clutch")]
        [SerializeField, Min(.1f)] private float minimumRatio = 1.55f;
        [SerializeField, Min(.1f)] private float maximumRatio = 3.1f;
        [SerializeField, Min(.1f)] private float finalDrive = 11.8f;
        [Tooltip("Maximum change per second toward the shorter ratio.")]
        [SerializeField, Min(.1f)] private float ratioChangePerSecond = 2.4f;
        [SerializeField, Min(.1f)] private float upshiftRatioPerSecond = 1.35f;
        [Tooltip("Filters driven-wheel RPM before computing clutch slip and CVT ratio.")]
        [SerializeField, Min(.01f)] private float wheelRpmResponseSeconds = .08f;
        [SerializeField, Range(.1f, 1f)] private float efficiency = .9f;
        [SerializeField, Min(800f)] private float clutchEngagementRpm = 1650f;
        [SerializeField, Min(1000f)] private float clutchFullRpm = 2800f;
        [SerializeField, Min(1f)] private float clutchCapacityNm = 105f;
        [SerializeField, Min(.01f)] private float clutchCoupling = 1.35f;

        public EngineState State { get; private set; }
        public float Rpm { get; private set; }
        public float Ratio { get; private set; }
        public float ClutchLoad01 => Mathf.Clamp01(clutchLoadNm / Mathf.Max(1f, clutchCapacityNm));
        private float transitionElapsed;
        private float transitionRpm;
        private float clutchLoadNm;
        private float filteredWheelRpm;

        private float Idle => Mathf.Max(600f, idleRpm);
        private float Redline => Mathf.Max(Idle + 500f, maximumRpm);
        private float LowestRatio => Mathf.Max(.1f, minimumRatio);
        private float LaunchRatio => Mathf.Max(LowestRatio, maximumRatio);

        public void Reset()
        {
            State = EngineState.Off;
            Rpm = 0f;
            Ratio = LaunchRatio;
            transitionElapsed = transitionRpm = clutchLoadNm = filteredWheelRpm = 0f;
        }

        public void ToggleIgnition()
        {
            if (State == EngineState.Stopping) return;
            State = State == EngineState.Off ? EngineState.Starting : EngineState.Stopping;
            transitionElapsed = 0f;
            transitionRpm = Rpm;
        }

        /// <returns>Total torque delivered to the driven wheels, before applying direction.</returns>
        public float Step(float dt, float throttle, float wheelRpm, float outputLimitNm)
        {
            float downshiftStep = Mathf.Max(.1f, ratioChangePerSecond) * dt;
            float response = 1f - Mathf.Exp(-dt / Mathf.Max(.01f, wheelRpmResponseSeconds));
            filteredWheelRpm = Mathf.Lerp(filteredWheelRpm, wheelRpm, response);
            if (State != EngineState.Running)
            {
                Ratio = Mathf.MoveTowards(Ratio, LaunchRatio, downshiftStep);
                AdvanceIgnition(dt);
                clutchLoadNm = 0f;
                return 0f;
            }

            // Track the operating band with a higher RPM target as throttle and clutch load rise.
            float load = Mathf.Clamp01(clutchLoadNm / Mathf.Max(1f, clutchCapacityNm));
            float operatingRpm = Mathf.Lerp(Idle, Redline * .82f, Mathf.Max(throttle, load));
            float reduction = Mathf.Max(.1f, finalDrive);
            float shaftRpm = Mathf.Abs(filteredWheelRpm) * reduction;
            float rpmCorrection = Mathf.Clamp((operatingRpm - Rpm) * .25f, -500f, 500f);
            float desiredRatio = Mathf.Clamp((operatingRpm + rpmCorrection) / Mathf.Max(1f, shaftRpm), LowestRatio, LaunchRatio);
            float upshiftStep = Mathf.Max(.1f, upshiftRatioPerSecond) * dt;
            Ratio = Mathf.MoveTowards(Ratio, desiredRatio, desiredRatio < Ratio ? upshiftStep : downshiftStep);

            float normalizedRpm = Mathf.Clamp01(Rpm / Redline);
            float curve = torqueByNormalizedRpm?.Evaluate(normalizedRpm) ?? 1f;
            float limiter = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.95f, 1f, normalizedRpm));
            float drag = frictionTorqueNm * (.25f + .75f * normalizedRpm);
            float idleDrag = frictionTorqueNm * (.25f + .75f * Idle / Redline);
            float idleTorque = Mathf.Clamp(idleDrag + (Idle - Rpm) * .1f, 0f, peakTorqueNm * .35f);
            float combustion = peakTorqueNm * Mathf.Clamp01(curve) * throttle * limiter + idleTorque * (1f - throttle);

            float lowerClutchRpm = Mathf.Max(Idle + 100f, clutchEngagementRpm);
            float upperClutchRpm = Mathf.Max(lowerClutchRpm + 100f, clutchFullRpm);
            float engagement = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(lowerClutchRpm, upperClutchRpm, Rpm))
                * Mathf.InverseLerp(0f, .12f, throttle);
            float effectiveRatio = Ratio * reduction * Mathf.Clamp(efficiency, .1f, 1f);
            float slip = Mathf.Max(0f, (Rpm - filteredWheelRpm * reduction * Ratio) * RpmToRadians);
            float couplingTorque = Mathf.Min(clutchCapacityNm * engagement, slip * clutchCoupling);
            clutchLoadNm = Mathf.Min(couplingTorque, outputLimitNm / effectiveRatio);

            float coastDrag = (1f - throttle) * closedThrottleDragNm * Mathf.Clamp01((Rpm - Idle) / 1800f);
            float angularAcceleration = (combustion - drag - coastDrag - clutchLoadNm) / Mathf.Max(.05f, inertia);
            Rpm = Mathf.Clamp(Rpm + angularAcceleration * dt / RpmToRadians, 0f, Redline);
            return clutchLoadNm * effectiveRatio;
        }

        private void AdvanceIgnition(float dt)
        {
            transitionElapsed += dt;
            if (State == EngineState.Starting)
            {
                float progress = Mathf.Clamp01(transitionElapsed / Mathf.Max(.05f, startSeconds));
                Rpm = Mathf.SmoothStep(transitionRpm, Idle, progress);
                if (progress >= 1f) State = EngineState.Running;
            }
            else if (State == EngineState.Stopping)
            {
                float progress = Mathf.Clamp01(transitionElapsed / Mathf.Max(.05f, stopSeconds));
                Rpm = Mathf.SmoothStep(transitionRpm, 0f, progress);
                if (progress >= 1f) State = EngineState.Off;
            }
        }
    }
}
