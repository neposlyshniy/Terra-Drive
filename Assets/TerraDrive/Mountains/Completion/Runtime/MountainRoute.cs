using UnityEngine;

namespace TerraDrive.Level02.Completion
{
    public sealed class MountainRoute : MonoBehaviour
    {
        public string routeLabel;
        public float entryStation, exitStation;
        public Vector3[] points;
        public float[] distances;
        public bool heavyMud;
        public float[] basinStations = System.Array.Empty<float>();
        public float Length => distances == null || distances.Length == 0 ? 0 : distances[distances.Length - 1];

        void OnDrawGizmosSelected()
        {
            if (points == null)
            {
                return;
            }

            Gizmos.color = heavyMud ? new Color(.7f, .4f, .15f) : Color.cyan;
            for (int i = 1; i < points.Length; i++)
            {
                Gizmos.DrawLine(points[i - 1], points[i]);
            }
        }
    }
}
