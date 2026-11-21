using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Environment;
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
        [Header("Confirmed finish only (pause settings above stay independent)")]
        [Range(.05f, 1f)] public float finishStoppingBrake = .55f;
        [Min(.3f)] public float finishBrakeRiseSeconds = .65f;
        [Min(.5f)] public float finishNominalDeceleration = 5f;
        public bool Active { get; private set; }
        public bool Stopped { get; private set; }
        private float brake, steer, settled;
        private ForestRoute runOut;
        private Transform stopTarget;
        private Rigidbody body;
        private void Awake()
        {
            if (vehicle != null) body = vehicle.GetComponent<Rigidbody>();
        }

        public bool Begin(ForestRoute finishRunOut = null, Transform finishStopTarget = null)
        {
            if (Active) return true;
            steer = vehicle.CurrentInput.Steer;
            if (!input.TryLockControls(this, new CarInput { Steer = steer })) return false;
            runOut = finishRunOut;
            stopTarget = finishStopTarget;
            brake = settled = 0f;
            Stopped = false;
            Active = true;
            return true;
        }
        private void FixedUpdate()
        {
            if (!Active) return;
            float strength = runOut != null ? finishStoppingBrake : stoppingBrake;
            float riseSeconds = runOut != null ? finishBrakeRiseSeconds : brakeRiseSeconds;
            float decelerationLimit = runOut != null ? finishNominalDeceleration : nominalDeceleration;
            float speed = vehicle.SpeedKph;
            bool quiet = speed < .08f && body.angularVelocity.sqrMagnitude < .08f;
            settled = quiet ? settled + Time.fixedDeltaTime : 0f;
            Stopped = settled >= .30f;
            float metresPerSecond = body.linearVelocity.magnitude;
            float desiredDeceleration = Mathf.Min(decelerationLimit, metresPerSecond / .8f);
            float gravityAlongTravel = metresPerSecond > .02f
                ? Vector3.Dot(Physics.gravity, body.linearVelocity / metresPerSecond) : 0f;
            float creepBlend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.6f, 1.2f, metresPerSecond));
            float target = quiet ? 1f : Mathf.Clamp(strength
                * Mathf.Max(0f, desiredDeceleration + gravityAlongTravel) / decelerationLimit, 0f, runOut != null ? 1f : .65f) * (1f - creepBlend);
            // Ease off pressure near rest before applying the holding brakes.
            float rate = target < brake ? .8f : quiet ? 1f / riseSeconds : strength / riseSeconds;
            brake = Mathf.MoveTowards(brake, target, rate * Time.fixedDeltaTime);
            if (!quiet && creepBlend > 0f)
            {
                brake = Mathf.Min(brake, strength * (1f - creepBlend));
                Vector3 tangentVelocity = Vector3.ProjectOnPlane(body.linearVelocity, vehicle.transform.up);
                Vector3 gravity = Vector3.ProjectOnPlane(Physics.gravity, vehicle.transform.up);
                // WheelCollider's static brake transition is abrupt near zero. A bounded
                // continuous force eases the last metre before the holding brakes take over.
                Vector3 deceleration = Vector3.ClampMagnitude(-tangentVelocity / .65f - gravity, 3.5f);
                body.AddForce(deceleration * body.mass * creepBlend, ForceMode.Force);
            }
            if (runOut != null && speed >= 4f)
            {
                // Only after accepted completion: follow the existing road while braking.
                float station = runOut.distances[runOut.NearestIndex(body.position)];
                Vector3 forward = Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up);
                Vector3 destination = runOut.PointAt(station + 4f + speed * .13f);
                if (stopTarget != null)
                {
                    // Look through the existing stopping area without turning back towards the route end.
                    Vector3 direction = Vector3.ProjectOnPlane(stopTarget.position - runOut.PointAt(runOut.Length), Vector3.up).normalized;
                    if (Vector3.Dot(stopTarget.position - body.position, direction) > .5f)
                        destination = stopTarget.position;
                    else
                        destination = body.position + direction;
                }
                Vector3 aim = destination - body.position;
                aim.y = 0f;
                float requested = Mathf.Clamp(Vector3.SignedAngle(forward, aim, Vector3.up) / 28f, -.7f, .7f);
                steer = Mathf.MoveTowards(steer, requested, Time.fixedDeltaTime * 1.8f);
            }
            else if (speed < 4f) steer = Mathf.MoveTowards(steer, 0f, Time.fixedDeltaTime);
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
            if (input != null) input.UnlockControls(this);
            Active = false;
        }
    }
}
