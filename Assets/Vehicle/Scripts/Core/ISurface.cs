using UnityEngine;

namespace MotionCore.Vehicle.Core
{
    public struct SurfaceProperties
    {
        public float forwardGripMultiplier;
        public float sidewaysGripMultiplier;
        public float rollingResistance;
        public static SurfaceProperties Default => new SurfaceProperties
        {
            forwardGripMultiplier = 1f,
            sidewaysGripMultiplier = 1f
        };
    }

    public interface ISurface
    {
        SurfaceProperties GetSurface(WheelCollider wheel, in WheelHit hit);
    }
}
