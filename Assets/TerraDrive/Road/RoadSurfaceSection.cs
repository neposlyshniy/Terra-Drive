using UnityEngine;

namespace TerraDrive.Environment
{
    public enum GroundSurfaceKind
    {
        DryEarth,
        Gravel,
        Rock,
        WetEarth,
        Mud
    }

    public sealed class RoadSurfaceSection : MonoBehaviour
    {
        public GroundSurfaceKind surface = GroundSurfaceKind.DryEarth;
        public float startDistance;
        public float endDistance;
        [Range(0f, 1f)]
        public float wetness;
        [Min(0f)]
        public float reservedWaterDepth;
    }
}
