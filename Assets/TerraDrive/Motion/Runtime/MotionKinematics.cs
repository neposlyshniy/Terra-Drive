using UnityEngine;

namespace TerraDrive.Motion
{
    public static class MotionKinematics
    {
        public static bool Finite(Vector3 v) => MotionChannels.Finite(v.x) && MotionChannels.Finite(v.y) && MotionChannels.Finite(v.z);
        public static bool Finite(Quaternion q) => MotionChannels.Finite(q.x) && MotionChannels.Finite(q.y)
            && MotionChannels.Finite(q.z) && MotionChannels.Finite(q.w)
            && (double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w > 1e-12;

        public static bool TryCalculate(Quaternion rotation, Vector3 velocity, Vector3 previousVelocity,
            Vector3 angularVelocity, float dt, out MotionChannels channels, out string error)
        {
            channels = default;
            if (!Finite(rotation) || !Finite(velocity) || !Finite(previousVelocity) || !Finite(angularVelocity)
                || !MotionChannels.Finite(dt) || dt <= 0)
            { error = "Invalid Rigidbody pose, velocity or physics interval."; return false; }
            Quaternion inverse = Quaternion.Inverse(rotation);
            Vector3 acceleration = Vector3.ClampMagnitude(inverse * ((velocity - previousVelocity) / dt), 20f);
            Vector3 angular = inverse * angularVelocity;
            Vector3 euler = rotation.eulerAngles;
            // Preserve the plugin's actual Euler convention, including the -180..180 representation.
            // Unity +X rotation points the nose down; +Z rotation raises the right side.
            channels = new MotionChannels(Mathf.DeltaAngle(0, euler.x), Mathf.DeltaAngle(0, euler.z),
                angular.y * Mathf.Rad2Deg, acceleration.z, acceleration.x, acceleration.y);
            if (!channels.IsFinite) { channels = default; error = "Rigidbody derivative overflow / non-finite channels."; return false; }
            error = null; return true;
        }
    }
}
