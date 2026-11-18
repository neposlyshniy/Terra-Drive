using UnityEngine;

namespace TerraDrive.Environment
{
    public enum RoadCover { DryDirt, LooseDirt, WetDirt, Mud, ShallowWater }

    [DisallowMultipleComponent]
    public sealed class RoadSurfacePatch : MonoBehaviour
    {
        public RoadCover cover = RoadCover.WetDirt;
        public Vector2 radii = new Vector2(2f, 5f);
        [Range(.05f, .85f)] public float feather = .45f;
        [Range(0f, .25f)] public float irregularity = .12f;
        [Range(0f, 1f)] public float intensity = 1f;
        public int seed;
        [Tooltip("Optional local response. Null preserves the original surface model.")]
        public RoadSurfaceResponse response;
        [Tooltip("Optional road hierarchy. Physics samples this patch only on its colliders.")]
        public Transform roadRoot;

        public float Weight(Vector3 worldPoint)
        {
            worldPoint.y = transform.position.y;
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            float x = local.x / Mathf.Max(.05f, radii.x);
            float z = local.z / Mathf.Max(.05f, radii.y);
            float radiusSquared = x * x + z * z;
            if (radiusSquared >= 1.57f) return 0f;
            float roughEdge = (Mathf.PerlinNoise(x * 3.1f + seed, z * 3.6f + 29.7f) * 2f - 1f) * irregularity;
            return intensity * (1f - Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(1f - feather, 1f, Mathf.Sqrt(radiusSquared) + roughEdge)));
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = cover == RoadCover.Mud ? new Color(.65f, .35f, .15f) : new Color(.8f, .7f, .4f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(radii.x * 2f, .06f, radii.y * 2f));
        }
    }
}
