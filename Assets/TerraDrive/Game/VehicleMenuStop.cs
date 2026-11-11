using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using UnityEngine;

namespace TerraDrive.Game
{
    [DefaultExecutionOrder(-220)]
    public sealed class VehicleMenuStop : MonoBehaviour
    {
        public BasicCarController vehicle;
        public VehicleInput input;
        [Range(.05f, .4f)] public float stoppingBrake = .22f;
        [Min(.3f)] public float brakeRiseSeconds = .8f;
        [Min(.5f)] public float nominalDeceleration = 2.2f;
        public bool Active { get; private set; }
        public bool Stopped { get; private set; }
        private float brake, steer, settled;
        private float approachDistance, approachBrake;
        private float approachTick = -1f;
        private Vector3 approachForward;
        private System.Func<CarInput, CarInput> approachFilter;
        private Rigidbody body;
        private void Awake()
        {
            if (vehicle != null) body = vehicle.GetComponent<Rigidbody>();
            approachFilter = FilterApproach;
        }

        public void PrepareApproach(float distance, Vector3 forward)
        {
            if (Active) return;
            approachDistance = Mathf.Max(0f, distance);
            approachForward = forward.normalized;
            input.TrySetCommandFilter(this, approachFilter);
        }
        public void ClearApproach() { approachBrake = 0f; approachTick = -1f; input.ClearCommandFilter(this); }
        private CarInput FilterApproach(CarInput command)
        {
            if (Vector3.Dot(body.linearVelocity, approachForward) <= 0f) return command;
            // A short finish run-out cannot safely absorb full road speed. Preserve the
            // driver's steering and progressively reduce the approach speed before the line.
            float allowed = Mathf.Sqrt(1.4f * 1.4f + 2f * nominalDeceleration * Mathf.Max(0f, approachDistance - 2f));
            float excess = vehicle.SpeedKph / 3.6f - allowed;
            float target = excess > 0f ? Mathf.Clamp(stoppingBrake * (1f + excess * .3f), 0f, .45f) : 0f;
            if (approachTick != Time.fixedTime)
            {
                approachTick = Time.fixedTime;
                approachBrake = Mathf.MoveTowards(approachBrake, target, stoppingBrake * Time.fixedDeltaTime / brakeRiseSeconds);
            }
            if (excess > -.25f) command.Throttle = 0f;
            command.Brake = Mathf.Max(command.Brake, approachBrake);
            return command;
        }

        public bool Begin()
        {
            if (Active) return true;
            ClearApproach();
            steer = vehicle.CurrentInput.Steer;
            if (!input.TryLockControls(this, new CarInput { Steer = steer })) return false;
            brake = settled = 0f;
            Stopped = false;
            Active = true;
            return true;
        }
        private void FixedUpdate()
        {
            if (!Active) return;
            float speed = vehicle.SpeedKph;
            bool quiet = speed < .08f && body.angularVelocity.sqrMagnitude < .08f;
            settled = quiet ? settled + Time.fixedDeltaTime : 0f;
            Stopped = settled >= .30f;
            float metresPerSecond = body.linearVelocity.magnitude;
            float desiredDeceleration = Mathf.Min(nominalDeceleration, metresPerSecond / .8f);
            float gravityAlongTravel = metresPerSecond > .02f
                ? Vector3.Dot(Physics.gravity, body.linearVelocity / metresPerSecond) : 0f;
            float creepBlend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.6f, 1.2f, metresPerSecond));
            float target = quiet ? 1f : Mathf.Clamp(stoppingBrake
                * Mathf.Max(0f, desiredDeceleration + gravityAlongTravel) / nominalDeceleration, 0f, .65f) * (1f - creepBlend);
            // Ease off pressure near rest before applying the holding brakes.
            float rate = target < brake ? .8f : quiet ? 1f / brakeRiseSeconds : stoppingBrake / brakeRiseSeconds;
            brake = Mathf.MoveTowards(brake, target, rate * Time.fixedDeltaTime);
            if (!quiet && creepBlend > 0f)
            {
                brake = Mathf.Min(brake, stoppingBrake * (1f - creepBlend));
                Vector3 tangentVelocity = Vector3.ProjectOnPlane(body.linearVelocity, vehicle.transform.up);
                Vector3 gravity = Vector3.ProjectOnPlane(Physics.gravity, vehicle.transform.up);
                // WheelCollider's static brake transition is abrupt near zero. A bounded
                // continuous force eases the last metre before the holding brakes take over.
                Vector3 deceleration = Vector3.ClampMagnitude(-tangentVelocity / .65f - gravity, 3.5f);
                body.AddForce(deceleration * body.mass * creepBlend, ForceMode.Force);
            }
            if (speed < 4f) steer = Mathf.MoveTowards(steer, 0f, Time.fixedDeltaTime);
            input.UpdateLockedCommand(this, new CarInput { Brake = brake, Steer = steer, Handbrake = Stopped });
        }
        public void Resume()
        {
            if (!Active || !Stopped) return;
            Active = false;
            Stopped = false;
            input.UnlockControls(this); // Existing release gate also checks the analogue pedals.
        }
        private void OnDisable()
        {
            if (input != null) { input.UnlockControls(this); input.ClearCommandFilter(this); }
            Active = false;
        }
    }
}
