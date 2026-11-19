using UnityEngine;

namespace TerraDrive.Environment
{
    // A compact author-time map of mud intensity. Each contact is sampled in constant time.
    public sealed class RoadMudField : ScriptableObject
    {
        [SerializeField] private Vector2 origin;
        [SerializeField] private float step;
        [SerializeField] private int columns, rows;
        [SerializeField] private byte[] weights;

        public void SetGrid(Vector2 start, float spacing, int width, int height, byte[] values)
        {
            origin = start;
            step = spacing;
            columns = width;
            rows = height;
            weights = values;
        }

        public float Weight(Vector3 position)
        {
            if (weights == null || step <= 0f) return 0f;
            float x = (position.x - origin.x) / step;
            float z = (position.z - origin.y) / step;
            if (x < 0f || z < 0f || x >= columns - 1 || z >= rows - 1) return 0f;
            int ix = (int)x, iz = (int)z, index = iz * columns + ix;
            float a = Mathf.Lerp(weights[index], weights[index + 1], x - ix);
            float b = Mathf.Lerp(weights[index + columns], weights[index + columns + 1], x - ix);
            return Mathf.Lerp(a, b, z - iz) / 255f;
        }
    }
}
