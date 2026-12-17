using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Environment;
using UnityEngine;

namespace TerraDrive.Game
{
    [DefaultExecutionOrder(-220)]
    public sealed class ParkingBrake : MonoBehaviour
    {
        public Buggy vehicle;
        public VehicleInput input;
        [Range(.05f, .4f)]
        public float stoppingBrake = .22f;
        [Min(.3f)]
        public float brakeRiseSeconds = .8f;
        [Min(.5f)]
        public float nominalDeceleration = 2.2f;
        [Range(.05f, 1f)]
        public float finishStoppingBrake = .55f;
        [Min(.3f)]
        public float finishBrakeRiseSeconds = .65f;
        [Min(.5f)]
        public float finishNominalDeceleration = 5f;
        public bool Active { get; private set; }
        public bool Stopped { get; private set; }

        private float brake, steer, settled;
        private ForestRoute runOut;
        private Transform stopTarget;
        private Rigidbody body;
        private void Awake()
        {
            if (vehicle != null)
            {
                body = vehicle.GetComponent<Rigidbody>();
            }
        }

        public bool Begin(ForestRoute finishRunOut = null, Transform finishStopTarget = null)
        {
            if (Active)
            {
                return true;
            }
            steer = vehicle.CurrentInput.Steer;
            if (!input.TryLockControls(this, new CarInput { Steer = steer }))
            {
                return false;
            }
            runOut = finishRunOut;
            stopTarget = finishStopTarget;
            brake = 0f;
            settled = 0f;
            Stopped = false;
            Active = true;
            return true;
        }

        private void FixedUpdate()
        {
            if (!Active)
            {
                return;
            }

            float speed = vehicle.SpeedKph;
            bool quiet = speed < .08f && body.angularVelocity.sqrMagnitude < .08f;
            settled = quiet ? settled + Time.fixedDeltaTime : 0f;
            Stopped = settled >= .3f;
            SlowDown(quiet);
            if (speed < 4f)
            {
                steer = Mathf.MoveTowards(steer, 0f, Time.fixedDeltaTime);
            }
            else if (runOut != null)
            {
                FollowRoad(speed);
            }
            input.UpdateLockedCommand(this, new CarInput { Brake = brake, Steer = steer, Handbrake = Stopped });
        }

        private void SlowDown(bool quiet)
        {
            bool finish = runOut != null;
            float strength = finish ? finishStoppingBrake : stoppingBrake;
            float riseSeconds = finish ? finishBrakeRiseSeconds : brakeRiseSeconds;
            float limit = finish ? finishNominalDeceleration : nominalDeceleration;
            float speed = body.linearVelocity.magnitude;
            float target = 1f;
            float rate = 1f / riseSeconds;
            float creep = 0f;
            if (!quiet)
            {
                float slope = 0f;
                if (speed > .02f)
                {
                    slope = Vector3.Dot(Physics.gravity, body.linearVelocity / speed);
                }

                float demand = Mathf.Min(limit, speed / .8f) + slope;
                creep = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.6f, 1.2f, speed));
                target = Mathf.Clamp(strength * demand / limit, 0f, finish ? 1f : .65f) * (1f - creep);
                rate = strength / riseSeconds;
            }
            if (target < brake)
            {
                rate = .8f;
            }
            brake = Mathf.MoveTowards(brake, target, rate * Time.fixedDeltaTime);
            if (creep > 0f)
            {
                brake = Mathf.Min(brake, strength * (1f - creep));
                Vector3 up = vehicle.transform.up;
                Vector3 velocity = Vector3.ProjectOnPlane(body.linearVelocity, up);
                Vector3 gravity = Vector3.ProjectOnPlane(Physics.gravity, up);
                Vector3 deceleration = Vector3.ClampMagnitude(-velocity / .65f - gravity, 3.5f);
                body.AddForce(deceleration * creep, ForceMode.Acceleration);
            }
        }

        private void FollowRoad(float speed)
        {
            float station = runOut.distances[runOut.NearestIndex(body.position)];
            Vector3 destination = runOut.PointAt(station + 4f + speed * .13f);
            if (stopTarget != null)
            {
                Vector3 end = runOut.PointAt(runOut.Length);
                Vector3 direction = Vector3.ProjectOnPlane(stopTarget.position - end, Vector3.up).normalized;
                destination = stopTarget.position;
                if (Vector3.Dot(destination - body.position, direction) <= .5f)
                {
                    destination = body.position + direction;
                }
            }

            Vector3 forward = Vector3.ProjectOnPlane(vehicle.transform.forward, Vector3.up);
            Vector3 aim = destination - body.position;
            aim.y = 0f;
            float angle = Vector3.SignedAngle(forward, aim, Vector3.up);
            float requested = Mathf.Clamp(angle / 28f, -.7f, .7f);
            steer = Mathf.MoveTowards(steer, requested, Time.fixedDeltaTime * 1.8f);
        }

        public void Resume()
        {
            if (!Active)
            {
                return;
            }
            Active = false;
            Stopped = false;
            input.UnlockControls(this);
        }

        private void OnDisable()
        {
            if (input != null)
            {
                input.UnlockControls(this);
            }
            Active = false;
        }
    }
}
