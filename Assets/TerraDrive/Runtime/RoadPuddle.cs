using UnityEngine;

namespace TerraDrive.Environment
{
    [DisallowMultipleComponent, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class RoadPuddle : MonoBehaviour
    {
        [Tooltip("Half-size of the survey area. Keep the full basin inside this rectangle.")]
        public Vector2 surveyRadii = new Vector2(.85f, 2.5f);
        [Range(.006f, .28f)] public float desiredDepth = .026f;
        [Min(0f), Tooltip("Local drag coefficient scale used by RoadWaterResistance.")]
        public float resistanceScale = 1f;
        [Tooltip("This water uses a dedicated wheel spray effect.")]
        public bool customWheelSpray;
        [HideInInspector, SerializeField] private int columns, rows;
        [HideInInspector, SerializeField] private Vector2 bakedRadii;
        [HideInInspector, SerializeField] private byte[] depths;
        private const float DepthStep = .0005f;
        [HideInInspector,SerializeField] private float depthQuantization=DepthStep;

        public void SetBakedDepths(int width, int height, Vector2 radii, float[] grid, float maximumDepth=.0635f)
        {
            depthQuantization=Mathf.Max(DepthStep,maximumDepth/127f);
            columns = width;
            rows = height;
            bakedRadii = radii;
            depths = new byte[grid.Length];
            for (int i = 0; i < grid.Length; i++)
                depths[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(grid[i] / depthQuantization) + 128, 0, 255);
        }

        public float DepthAt(Vector3 roadPoint)
        {
            float realDepth = transform.position.y - roadPoint.y;
            if (realDepth <= 0f || columns < 2 || rows < 2 || depths == null || depths.Length != columns * rows)
                return 0f;
            Vector3 local = transform.InverseTransformPoint(roadPoint);
            float x = (local.x / bakedRadii.x * .5f + .5f) * (columns - 1);
            float z = (local.z / bakedRadii.y * .5f + .5f) * (rows - 1);
            if (x < 0f || z < 0f || x >= columns - 1 || z >= rows - 1) return 0f;
            int ix = (int)x, iz = (int)z, i = iz * columns + ix;
            float u = x - ix, v = z - iz;
            // Match the diagonal used for the rendered water mesh.
            float depth = u + v <= 1f
                ? depths[i] + u * (depths[i + 1] - depths[i]) + v * (depths[i + columns] - depths[i])
                : depths[i + columns + 1] + (1f - u) * (depths[i + columns] - depths[i + columns + 1])
                    + (1f - v) * (depths[i + 1] - depths[i + columns + 1]);
            return Mathf.Max(0f, Mathf.Min(realDepth, (depth - 128f) * (depthQuantization>0?depthQuantization:DepthStep)));
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(.3f, .7f, .8f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(surveyRadii.x * 2f, .025f, surveyRadii.y * 2f));
        }
    }
}
