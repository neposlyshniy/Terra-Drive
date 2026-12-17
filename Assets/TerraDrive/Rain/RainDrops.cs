using TerraDrive.Environment;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerraDrive.Level03
{
    [DisallowMultipleComponent, DefaultExecutionOrder(350)]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class RainDrops : MonoBehaviour
    {
        [SerializeField] private VrView view;
        [SerializeField] private WaterDrag water;
        private const int Count = 8;
        private const float Rim = .27f;
        private readonly Vector3[] vertices = new Vector3[Count * 4];
        private readonly Vector2[] timing = new Vector2[Count * 4];
        private readonly System.Random random = new();
        private Mesh rings;
        private MeshRenderer display;
        private float nextDrop, visibleUntil;
        private int slot;
        private void Awake()
        {
            var uv = new Vector2[vertices.Length];
            var indices = new int[Count * 6];
            for (int i = 0; i < Count; i++)
            {
                int v = i * 4;
                uv[v] = Vector2.zero;
                uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.up;
                uv[v + 3] = Vector2.one;
                int j = i * 6;
                indices[j] = v;
                indices[j + 1] = v + 2;
                indices[j + 2] = v + 1;
                indices[j + 3] = v + 1;
                indices[j + 4] = v + 2;
                indices[j + 5] = v + 3;
            }
            rings = new Mesh
            {
                name = "After Rain · canopy drip rings"
            };
            rings.MarkDynamic();
            rings.vertices = vertices;
            rings.uv = uv;
            rings.uv2 = timing;
            rings.triangles = indices;
            GetComponent<MeshFilter>().sharedMesh = rings;
            display = GetComponent<MeshRenderer>();
            display.shadowCastingMode = ShadowCastingMode.Off;
            display.receiveShadows = false;
            display.enabled = false;
            nextDrop = Time.time + .3f;
        }

        private void OnDisable()
        {
            if (display != null)
            {
                display.enabled = false;
            }
        }

        private void OnDestroy()
        {
            if (rings != null)
            {
                Destroy(rings);
            }
        }

        private void LateUpdate()
        {
            float now = Time.time;
            if (display.enabled && now >= visibleUntil)
            {
                display.enabled = false;
            }
            if (now < nextDrop || view == null || water == null || water.waters == null)
            {
                return;
            }
            var camera = view.ActiveMode == VrView.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
            if (camera == null)
            {
                return;
            }
            nextDrop = now + Range(.62f, 1.22f);
            if (!FindSurface(camera.transform, out var point))
            {
                return;
            }
            AddRing(point, now);
            if (random.NextDouble() < .30 && FindSurface(camera.transform, out var other) &&
                    (other - point).sqrMagnitude > .32f)
            {
                AddRing(other, now + Range(.12f, .37f));
            }

            rings.vertices = vertices;
            rings.uv2 = timing;
            rings.RecalculateBounds();
            display.enabled = true;
        }

        private bool FindSurface(Transform eye, out Vector3 point)
        {
            point = default;
            float best = float.PositiveInfinity;
            Vector3 viewForward = Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
            foreach (var pool in water.waters)
            {
                if (pool == null || !pool.isActiveAndEnabled)
                {
                    continue;
                }

                float reach = 14f + Mathf.Max(pool.surveyRadii.x, pool.surveyRadii.y);
                if ((pool.transform.position - eye.position).sqrMagnitude > reach * reach)
                {
                    continue;
                }
                var near = pool.transform.InverseTransformPoint(eye.position + viewForward * Range(4f, 7f));
                for (int i = 0; i < 9; i++)
                {
                    var local = new Vector3(Mathf.Clamp(near.x, -.75f * pool.surveyRadii.x, .75f * pool.surveyRadii.x) +
                        Range(-1.8f, 1.8f), 0, Mathf.Clamp(near.z, -.78f * pool.surveyRadii.y, .78f * pool.surveyRadii.y) +
                        Range(-2.2f, 2.2f));
                    var top = pool.transform.TransformPoint(local);
                    var fromEye = top - eye.position;
                    float distance = fromEye.magnitude;
                    if (distance < 2.25f || distance > 13f || Vector3.Dot(fromEye, viewForward) < .48f * distance)
                    {
                        continue;
                    }

                    float score = Mathf.Abs(distance - 5.4f) + Range(0, 2.4f);
                    if (score >= best || !InsideWater(pool, top))
                    {
                        continue;
                    }
                    point = top + Vector3.up * .008f;
                    best = score;
                }
            }
            return !float.IsPositiveInfinity(best);
        }

        private static bool InsideWater(RoadPuddle pool, Vector3 top)
        {
            var sample = top - Vector3.up * .20f;
            return pool.DepthAt(sample) > .023f && pool.DepthAt(sample - Vector3.right * Rim) > .010f &&
                pool.DepthAt(sample + Vector3.right * Rim) > .010f && pool.DepthAt(sample - Vector3.forward * Rim) > .010f &&
                pool.DepthAt(sample + Vector3.forward * Rim) > .010f;
        }

        private void AddRing(Vector3 world, float start)
        {
            Vector3 center = transform.InverseTransformPoint(world);
            int i = slot * 4;
            float radius = Range(.20f, Rim);
            var life = new Vector2(start, Range(1.15f, 1.55f));
            vertices[i] = center + new Vector3(-radius, 0f, -radius);
            vertices[i + 1] = center + new Vector3(radius, 0f, -radius);
            vertices[i + 2] = center + new Vector3(-radius, 0f, radius);
            vertices[i + 3] = center + new Vector3(radius, 0f, radius);
            for (int vertex = i; vertex < i + 4; vertex++)
            {
                timing[vertex] = life;
            }
            visibleUntil = Mathf.Max(visibleUntil, start + life.y);
            slot = (slot + 1) % Count;
        }

        private float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
    }
}
