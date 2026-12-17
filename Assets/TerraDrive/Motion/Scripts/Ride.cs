using System.Diagnostics;
using UnityEngine;

namespace TerraDrive.Motion
{
    public static class MotionClock
    {
        public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
    }

    public sealed class Ride : MonoBehaviour
    {
        public Rigidbody body;
        public float Pitch { get; private set; }
        public float Roll { get; private set; }
        public float Yaw { get; private set; }
        public float Surge { get; private set; }
        public float Sway { get; private set; }
        public float Heave { get; private set; }

        private Vector3 position;
        private Vector3 velocity;
        private Vector3 acceleration;
        private float turn;
        private float impact;
        private bool started;
        public void Clear()
        {
            started = false;
            acceleration = Vector3.zero;
            turn = impact = 0f;
            Pitch = Roll = Yaw = 0f;
            Surge = Sway = Heave = 0f;
        }

        public bool Sample(float dt)
        {
            if (!body || body.isKinematic || !float.IsFinite(dt) || dt <= 0f || dt > .1f)
            {
                return false;
            }

            Vector3 current = body.linearVelocity;
            if (!float.IsFinite(current.sqrMagnitude) || !float.IsFinite(body.position.sqrMagnitude))
            {
                return false;
            }
            if (!started)
            {
                position = body.position;
                velocity = current;
                started = true;
                return true;
            }
            if ((body.position - position).sqrMagnitude > 9f)
            {
                return false;
            }

            Quaternion local = Quaternion.Inverse(body.rotation);
            Vector3 measured = local * ((current - velocity) / dt);
            Vector3 spin = local * body.angularVelocity;
            if (!float.IsFinite(measured.sqrMagnitude) || !float.IsFinite(spin.sqrMagnitude))
            {
                return false;
            }
            position = body.position;
            velocity = current;
            measured = Vector3.ClampMagnitude(measured, 20f);
            float blend = dt / (.06f + dt);
            acceleration = Vector3.Lerp(acceleration, measured, blend);
            turn = Mathf.Lerp(turn, spin.y * Mathf.Rad2Deg, blend);
            impact = Mathf.Lerp(impact, acceleration.y, dt / (.075f + dt));

            Vector3 angles = body.rotation.eulerAngles;
            if (!float.IsFinite(angles.sqrMagnitude))
            {
                return false;
            }

            float pitch = Mathf.DeltaAngle(0f, angles.x);
            float roll = Mathf.DeltaAngle(0f, angles.z);
            Pitch = Limit(Pitch, pitch, 7.5f, 22.75f * dt);
            Roll = Limit(Roll, roll, 7.5f, 22.75f * dt);
            Yaw = Limit(Yaw, turn, 30f, 90.5f * dt);
            Surge = Limit(Surge, acceleration.z, 1.5f, 5.05f * dt);
            Sway = Limit(Sway, acceleration.x, 1.5f, 5.05f * dt);
            Heave = Limit(Heave, impact, 1.5f, 5.05f * dt);
            return true;
        }

        private static float Limit(float value, float target, float range, float step)
        {
            target = Mathf.Clamp(target, -range, range);
            return Mathf.MoveTowards(value, target, step);
        }
    }
}
