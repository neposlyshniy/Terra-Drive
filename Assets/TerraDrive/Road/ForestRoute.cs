using UnityEngine;

namespace TerraDrive.Environment
{
    public sealed class ForestRoute : MonoBehaviour
    {
        public Vector3[] points = new Vector3[0];
        public float[] distances = new float[0];
        public float[] halfWidths = new float[0];
        public float[] leftLimits = new float[0];
        public float[] rightLimits = new float[0];
        public float designMaxGrade = 12f;
        public float[] inspectionStations = new float[0];
        public float Length => distances.Length == 0 ? 0f : distances[distances.Length - 1];

        public Vector3 PointAt(float distance)
        {
            if (points.Length < 2)
            {
                return transform.position;
            }

            int i = 0;
            while (i < distances.Length - 2 && distances[i + 1] < distance)
            {
                i++;
            }

            float t = Mathf.InverseLerp(distances[i], distances[i + 1], distance);
            return Vector3.Lerp(points[i], points[i + 1], t);
        }

        public int NearestIndex(Vector3 position)
        {
            int best = 0;
            float minimum = float.PositiveInfinity;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 d = points[i] - position;
                d.y = 0f;
                if (d.sqrMagnitude < minimum)
                {
                    minimum = d.sqrMagnitude;
                    best = i;
                }
            }
            return best;
        }
    }
}
