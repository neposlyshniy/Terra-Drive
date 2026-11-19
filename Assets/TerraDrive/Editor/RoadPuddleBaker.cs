using System;
using System.Collections.Generic;
using System.Globalization;
using TerraDrive.Environment;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    internal static class RoadPuddleBaker
    {
        private static readonly (int x, int z)[] Neighbors = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, 1) };

        public static string Bake(RoadPuddle puddle, string folder)
        {
            Undo.RecordObjects(new UnityEngine.Object[] { puddle.transform, puddle, puddle.GetComponent<MeshFilter>() }, "Refit horizontal puddle");
            var tr = puddle.transform;
            tr.rotation = Quaternion.Euler(0f, tr.eulerAngles.y, 0f);
            Vector2 radii = Vector2.Max(Vector2.one * .1f, puddle.surveyRadii);
            int width = Mathf.Clamp(Mathf.CeilToInt(radii.x * 2f / .075f) + 1, 4, 97);
            int height = Mathf.Clamp(Mathf.CeilToInt(radii.y * 2f / .09f) + 1, 4, 129);
            var grid = new float[width * height];
            var hits = new RaycastHit[32];
            int seed = -1;
            float low = float.PositiveInfinity;
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                Vector3 local = Point(z * width + x, width, height, radii);
                Vector3 world = tr.TransformPoint(local);
                float y = GroundAt(world, hits);
                grid[z * width + x] = y;
                if (Mathf.Abs(local.x) <= .26f && Mathf.Abs(local.z) <= .43f && y < low)
                {
                    seed = z * width + x;
                    low = y;
                }
            }
            if (seed < 0) return Reject(puddle, "no road under the basin");

            var wet = new bool[grid.Length];
            var queue = new int[grid.Length];
            float min = low, max = low + Mathf.Clamp(puddle.desiredDepth, .006f, .06f);
            // Find a level that leaves a dry ring all the way around the seeded component.
            if (Flood(grid, width, height, seed, max, wet, queue, out _)) min = max;
            else
            {
                for (int i = 0; i < 10; i++)
                {
                    float attempt = (min + max) * .5f;
                    if (Flood(grid, width, height, seed, attempt, wet, queue, out _)) min = attempt;
                    else max = attempt;
                }
                min -= .0015f;
            }
            float depth = min - low;
            float cell = (2f * radii.x / (width - 1)) * (2f * radii.y / (height - 1));
            if (depth < .007f || !Flood(grid, width, height, seed, min, wet, queue, out int count) || count * cell < .075f)
                return Reject(puddle, "no closed depression of usable size");

            for (int i = 0; i < grid.Length; i++)
            {
                float d = min - grid[i];
                grid[i] = wet[i] ? d : float.IsFinite(d) && d <= 0f ? Mathf.Max(-.15f, d) : -.002f;
            }
            Vector3 pos = tr.position;
            pos.y = min;
            tr.position = pos;
            puddle.SetBakedDepths(width, height, radii, grid);
            var filter = puddle.GetComponent<MeshFilter>();
            // Duplicate authoring objects get their own mesh even if they originally share a filter.
            string identity = GlobalObjectId.GetGlobalObjectIdSlow(puddle).targetObjectId.ToString(CultureInfo.InvariantCulture);
            string path = folder + "/Water Basin " + identity + ".asset";
            // New scene objects may not yet have a persistent local ID before the first scene save.
            if (identity == "0") path = folder + "/" + puddle.name + ".asset";
            var mesh = filter.sharedMesh;
            if (mesh != null)
            {
                foreach (var other in UnityEngine.Object.FindObjectsByType<RoadPuddle>(FindObjectsSortMode.None))
                    if (other != puddle && other.GetComponent<MeshFilter>().sharedMesh == mesh) { mesh = null; break; }
            }
            if (mesh == null)
            {
                mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null)
                {
                    mesh = new Mesh { name = puddle.name };
                    AssetDatabase.CreateAsset(mesh, path);
                }
            }
            BuildMesh(mesh, grid, width, height, radii, .0025f / Mathf.Max(.01f, tr.lossyScale.y));
            filter.sharedMesh = mesh;
            EditorUtility.SetDirty(mesh);
            return $"{puddle.name}: {count * cell:F2} m², {depth * 100f:F1} cm, water height {min:F3} m";
        }

        private static string Reject(RoadPuddle puddle, string reason)
        {
            puddle.SetBakedDepths(0, 0, Vector2.zero, Array.Empty<float>());
            puddle.GetComponent<MeshFilter>().sharedMesh = null;
            return $"{puddle.name}: omitted ({reason})";
        }

        private static float GroundAt(Vector3 p, RaycastHit[] buffer)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 65f, Vector3.down, buffer, 130f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float y = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (!buffer[i].collider.TryGetComponent<RoadSurfaceSection>(out _)) continue;
                y = float.IsPositiveInfinity(y) ? buffer[i].point.y : Mathf.Max(y, buffer[i].point.y);
            }
            return y;
        }

        internal static bool Flood(float[] grid, int width, int height, int seed, float level,
            bool[] wet, int[] queue, out int count)
        {
            Array.Clear(wet, 0, wet.Length);
            count = 0;
            if (grid[seed] >= level) return true;
            queue[count++] = seed;
            wet[seed] = true;
            for (int i = 0; i < count; i++)
            {
                int idx = queue[i], x = idx % width, z = idx / width;
                if (x == 0 || z == 0 || x == width - 1 || z == height - 1) return false;
                foreach (var offset in Neighbors)
                {
                    int j = idx + offset.x + offset.z * width;
                    if (!float.IsFinite(grid[j])) return false;
                    if (wet[j] || grid[j] >= level) continue;
                    wet[j] = true;
                    queue[count++] = j;
                }
            }
            return true;
        }

        internal static Vector3 Point(int index, int width, int height, Vector2 radii) =>
            new Vector3(Mathf.Lerp(-radii.x, radii.x, (float)(index % width) / (width - 1)), 0f,
                Mathf.Lerp(-radii.y, radii.y, (float)(index / width) / (height - 1)));

        private static void BuildMesh(Mesh mesh, float[] depths, int width, int height, Vector2 radii, float bias)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var colors = new List<Color32>();
            var clipped = new (Vector3 point, float depth)[4];
            for (int z = 0; z < height - 1; z++)
            for (int x = 0; x < width - 1; x++)
            {
                int a = z * width + x, b = a + 1, c = a + width, d = c + 1;
                Clip(a, c, b);
                Clip(b, c, d);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            void Clip(int a, int b, int c)
            {
                if (depths[a] <= 0f && depths[b] <= 0f && depths[c] <= 0f) return;
                int count = 0;
                Edge(a, b); Edge(b, c); Edge(c, a);
                if (count < 3) return;
                int index = vertices.Count;
                for (int i = 0; i < count; i++)
                {
                    var v = clipped[i];
                    vertices.Add(v.point + Vector3.up * bias);
                    colors.Add(new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(v.depth / .024f) * 255f)));
                }
                triangles.Add(index); triangles.Add(index + 1); triangles.Add(index + 2);
                if (count == 4) { triangles.Add(index); triangles.Add(index + 2); triangles.Add(index + 3); }

                void Edge(int first, int second)
                {
                    float d0 = depths[first], d1 = depths[second];
                    bool inside = d0 > 0f, nextInside = d1 > 0f;
                    Vector3 p0 = Point(first, width, height, radii);
                    if (inside) clipped[count++] = (p0, d0);
                    if (inside != nextInside)
                    {
                        Vector3 p1 = Point(second, width, height, radii);
                        clipped[count++] = (Vector3.LerpUnclamped(p0, p1, d0 / (d0 - d1)), 0f);
                    }
                }
            }
        }
    }
}
