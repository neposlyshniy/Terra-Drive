using UnityEngine;

namespace TerraDrive.Environment
{
    public enum GroundSurfaceKind { DryEarth, Gravel, Rock, WetEarth, Mud }

    /// <summary>Metadata only: no changes to the existing vehicle's tire physics.</summary>
    public sealed class RoadSurfaceSection : MonoBehaviour
    {
        public GroundSurfaceKind surface = GroundSurfaceKind.DryEarth;
        public float startDistance;
        public float endDistance;
        [Range(0f, 1f)] public float wetness;
        [Min(0f)] public float reservedWaterDepth;
    }
}
