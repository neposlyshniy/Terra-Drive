using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Editor;
using TerraDrive.Environment;
using TerraDrive.Level03.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Geometry = TerraDrive.Level02.Editor.MountainPassGeometry;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static class MountainBranchMud
    {
        private const string RootName = "Branch ruts - standing water and wheel effects";
        private const string Folder = "Assets/TerraDrive/Level02MountainPass/Completion";
        private const string AfterRain = "Assets/TerraDrive/Level03AfterRain/";
        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        private readonly struct Rut
        {
            public readonly float start, end, from, to, width, depth;
            public Rut(float start, float end, float from, float to, float width, float depth)
            { this.start = start; this.end = end; this.from = from; this.to = to; this.width = width; this.depth = depth; }

            public float Cut(float station, float across)
            {
                if (station <= start || station >= end) return 0f;
                float t = (station - start) / (end - start);
                float line = Mathf.Lerp(from, to, t) + .29f * Mathf.Sin(station * .28f + start);
                float half = width * (.8f + .2f * Mathf.Sin(station * .61f + end));
                float profile = Mathf.Clamp01(1f - Mathf.Abs(across - line) / half);
                float ends = Fade(0, .16f, t) * (1f - Fade(.76f, 1, t));
                return depth * ends * Mathf.SmoothStep(0, 1, profile) * (.76f + .24f * Mathf.Sin(station * .43f));
            }
        }

        // Distances are along the two existing branches. Separate runs leave firmer
        // transitions and form intersecting wheel lines without touching their edges.
        private static readonly Rut[] A =
        {
            new(27,49,-.95f,1.45f,.84f,.15f), new(30,56,1.2f,-1.2f,.69f,.14f),
            new(43,76,-1.36f,-.48f,.76f,.15f), new(50,84,1.35f,.22f,1.02f,.16f),
            new(66,85,-1.0f,.85f,.74f,.16f), new(88,112,.83f,-1.12f,.97f,.16f),
            new(99,123,-1.13f,.78f,.71f,.16f), new(111,139,.95f,1.5f,.67f,.14f),
            new(127,153,-1.42f,.65f,.86f,.19f), new(134,159,1.2f,-1.22f,.83f,.17f),
            new(150,179,-1.3f,-.51f,.71f,.15f), new(165,190,.98f,-.96f,.77f,.16f),
            new(174,206,-.95f,1.22f,.98f,.18f), new(192,220,1.4f,-.76f,.77f,.15f),
            new(203,225,-1.17f,.32f,.75f,.14f)
        };

        private static readonly Rut[] B =
        {
            new(27,53,-1.36f,.85f,.78f,.16f), new(33,56,.96f,-1.05f,.96f,.16f),
            new(70,94,-1.17f,-.67f,.69f,.13f), new(88,122,.9f,-1.2f,.92f,.17f),
            new(99,125,-1.16f,1.02f,.8f,.18f), new(132,156,1.15f,-.82f,.86f,.15f),
            new(142,163,-1.2f,.94f,.66f,.16f), new(153,182,-.99f,1.18f,1.02f,.18f),
            new(167,197,1.36f,-.82f,.78f,.15f), new(186,207,-1.1f,.8f,.78f,.16f),
            new(211,236,.98f,-.96f,1.01f,.18f), new(219,242,-1.36f,.85f,.7f,.15f),
            new(248,280,1.2f,-.96f,.84f,.16f), new(259,284,-1.38f,.6f,.66f,.15f)
        };

        private readonly struct Pool
        {
            public readonly float station, fill;
            public readonly Vector3 center;
            public readonly Quaternion rotation;
            public readonly Vector2 size;
            public Pool(MountainAlternateRoute route, float station, float across, float width, float length, float fill)
            {
                this.station = station;
                this.fill = fill;
                rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(CompletionRoads.Forward(route, station), Vector3.up));
                center = CompletionRoads.At(route, station) + rotation * (Vector3.right * across);
                size = new Vector2(width, length);
            }

            public float Cut(Vector3 point)
            {
                if ((point - center).sqrMagnitude > 40f) return 0f;
                Vector3 local = Quaternion.Inverse(rotation) * (point - center);
                float skew = .23f * Mathf.Sin(local.z * 1.05f);
                float radius = new Vector2((local.x - skew) / size.x, local.z / size.y).magnitude;
                return .213f * (1f - Fade(.22f, 1, radius));
            }
        }

        [MenuItem("Terra Drive/Level02/Bake mud on the two existing branches")]
        private static void BakeFromMenu() => Debug.Log(Apply());

        public static string Apply()
        {
            var scene = SceneManager.GetActiveScene();
            var system = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            var terrain = Terrain.activeTerrain;
            var drag = Object.FindFirstObjectByType<RoadWaterResistance>();
            var branches = Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            var areas = system != null ? system.transform.Find("Alternative surface areas - editable") : null;
            var waterMaterial = AssetDatabase.LoadAssetAtPath<Material>(AfterRain + "Muddy standing water.mat");
            var spray = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Materials/Ford wheel spray.mat");
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/Level02_MountainPass.unity" ||
                scene.isDirty || terrain == null || drag == null || areas == null || branches.Length != 2 ||
                waterMaterial == null || spray == null || areas.Find(RootName) != null)
                throw new InvalidOperationException("Open the saved, unbaked Mountain Pass scene with both existing branches.");

            var root = CompletionRoads.Group(RootName, areas);
            var pending = new List<(MeshFilter filter, MeshCollider collider, Mesh source, Mesh draft)>();
            var waters = new List<RoadPuddle>();
            var report = new List<string>();
            var shores = new AfterRainWetBake.MudWaterMesh();
            bool surveyed = false;
            Geometry.Design();
            try
            {
                foreach (var branch in branches.OrderBy(b => b.entryStation))
                {
                    var pools = branch.heavyMud
                        ? new[] { new Pool(branch, 32.5f, .95f, 1.08f, 1.69f, .115f),
                                  new Pool(branch, 84f, -.22f, 1.57f, 3.25f, .145f),
                                  new Pool(branch, 77.7f, -1.0f, 1.06f, 1.42f, .105f) }
                        : new[] { new Pool(branch, 149.8f, -.27f, 1.33f, 2.39f, .135f),
                                  new Pool(branch, 192f, .46f, 1.12f, 2.55f, .11f),
                                  new Pool(branch, 226f, -.19f, 1.57f, 3.65f, .145f) };
                    foreach (var filter in branch.GetComponentsInChildren<MeshFilter>())
                    {
                        var collider = filter.GetComponent<MeshCollider>();
                        var source = filter.sharedMesh;
                        if (collider == null || !filter.name.StartsWith("Trail ribbon ", StringComparison.Ordinal)) continue;
                        if (source == null || collider.sharedMesh != source)
                            throw new InvalidOperationException("The visible ribbon and its collider must use the same mesh.");
                        var draft = Shape(source, branch, terrain, pools);
                        pending.Add((filter, collider, source, draft));
                        filter.sharedMesh = collider.sharedMesh = draft;
                    }
                    Physics.SyncTransforms();
                    int before = waters.Count;
                    foreach (var pool in pools)
                    {
                        var puddle = BakePool(branch, pool, root, shores, out string stats);
                        report.Add(stats);
                        if (puddle != null) waters.Add(puddle);
                    }
                    if (waters.Count == before)
                        throw new InvalidOperationException("No basin on the branch retains water. " + string.Join(" | ", report));
                }
                surveyed = true;
            }
            catch
            {
                Object.DestroyImmediate(root.gameObject);
                throw;
            }
            finally
            {
                foreach (var item in pending)
                {
                    item.filter.sharedMesh = item.collider.sharedMesh = item.source;
                    if (!surveyed) Object.DestroyImmediate(item.draft);
                }
            }

            foreach (var (filter, collider, source, draft) in pending)
            {
                source.vertices = draft.vertices;
                source.uv = draft.uv;
                source.colors = draft.colors;
                source.triangles = draft.triangles;
                source.RecalculateNormals();
                source.RecalculateBounds();
                collider.sharedMesh = null;
                collider.sharedMesh = source;
                EditorUtility.SetDirty(source);
                Object.DestroyImmediate(draft);
            }

            var response = ScriptableObject.CreateInstance<RoadSurfaceResponse>();
            response.forwardGrip = .74f;
            response.sidewaysGrip = .79f;
            response.rollingResistance = .095f;
            response.mudDragAtTen = 1.45f;
            AssetDatabase.CreateAsset(response, Folder + "/Surfaces/Mountain branch mud.asset");
            foreach (var patch in areas.GetComponentsInChildren<RoadSurfacePatch>())
            {
                if (patch.cover != RoadCover.Mud || !branches.Any(b => b.transform == patch.roadRoot)) continue;
                patch.response = response;
                EditorUtility.SetDirty(patch);
            }
            var forest = branches.Single(b => !b.heavyMud);
            foreach (float station in new[] { 150f, 192f })
            {
                var patch = CompletionRoads.Group("Mud beside pool " + station, root).gameObject.AddComponent<RoadSurfacePatch>();
                patch.transform.SetPositionAndRotation(CompletionRoads.At(forest, station),
                    Quaternion.LookRotation(Vector3.ProjectOnPlane(CompletionRoads.Forward(forest, station), Vector3.up)));
                patch.roadRoot = forest.transform;
                patch.cover = RoadCover.Mud;
                patch.response = response;
                patch.radii = new Vector2(2.3f, 9f);
                patch.intensity = .87f;
            }

            var oldPools = areas.GetComponentsInChildren<RoadPuddle>()
                .Where(p => !p.transform.IsChildOf(root)).ToArray();
            foreach (var old in oldPools) old.gameObject.SetActive(false);
            drag.waters = drag.waters.Where(p => !oldPools.Contains(p)).Concat(waters).ToArray();
            EditorUtility.SetDirty(drag);

            var art = CompletionRoads.Group("Muddy water - shared mesh", root);
            var waterMesh = shores.Build();
            waterMesh.name = "Mountain branch water contours";
            AssetDatabase.CreateAsset(waterMesh, Folder + "/Meshes/Mountain branch water.asset");
            art.gameObject.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            var renderer = art.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = waterMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var effects = root.gameObject.AddComponent<MountainFordEffects>();
            effects.vehicle = drag.body;
            effects.connectedPuddles = waters.ToArray();
            effects.water = renderer;
            effects.dropletMaterial = spray;
            effects.downstream = Vector3.zero;
            effects.sprayTint = new Color(.64f, .43f, .26f);
            effects.fullSprayDepth = .115f;
            effects.sprayIntensity = 1.35f;
            system.CollectPatches();
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene);
            return string.Join(" | ", report);
        }

        private static Mesh Shape(Mesh source, MountainAlternateRoute branch, Terrain terrain, Pool[] pools)
        {
            // Give grooves an extra sample only in the interior. Split both faces
            // sharing a refined edge, keeping the original joins and shoulders planar.
            var points = source.vertices.ToList();
            var uv = source.uv.ToList();
            var colors = source.colors.ToList();
            var midpoints = new Dictionary<(int, int), int>();
            var triangles = new List<int>();
            var original = source.triangles;
            for (int i = 0; i < original.Length; i += 3)
            {
                int a = original[i], b = original[i + 1], c = original[i + 2];
                int ab = Midpoint(a, b), bc = Midpoint(b, c), ca = Midpoint(c, a);
                if (ab >= 0 && bc >= 0 && ca >= 0)
                {
                    Add(a, ab, ca); Add(ab, b, bc); Add(ca, bc, c); Add(ab, bc, ca);
                }
                else if (ab >= 0) Split(a, b, c, ab, bc, ca);
                else if (bc >= 0) Split(b, c, a, bc, ca, ab);
                else if (ca >= 0) Split(c, a, b, ca, ab, bc);
                else Add(a, b, c);
            }
            var tracks = branch.heavyMud ? A : B;
            for (int i = 0; i < points.Count; i++)
            {
                float station = uv[i].y * 3f, across = uv[i].x * 3f - 3.5f;
                float edge = 1f - Fade(1.62f, 2.37f, Mathf.Abs(across));
                float ends = Fade(24, 29, station) * (1f - Fade(branch.Length - 21, branch.Length - 13, station));
                if (edge * ends <= 0f) continue;
                Vector3 p = points[i];
                var main = Geometry.Project(p);
                float separation = Fade(.5f, 2.5f, main.distance - Geometry.HalfWidth(main.station));
                if (separation <= 0f) continue;

                float cut = 0f;
                foreach (var track in tracks)
                {
                    float groove = track.Cut(station, across);
                    cut = Mathf.Max(cut, groove) + .3f * Mathf.Min(cut, groove);
                }
                foreach (var pool in pools)
                    cut = Mathf.Max(cut, pool.Cut(p));
                cut = Mathf.Min(.213f, cut) * edge * ends * separation;
                float floor = terrain.SampleHeight(p) + terrain.transform.position.y + .025f;
                p.y -= Mathf.Min(cut, Mathf.Max(0f, p.y - floor));
                points[i] = p;

                // The green blend channel already samples After Rain's mud textures.
                float brokenSoil = Mathf.PerlinNoise(station * .21f, 51f + across * 2.13f);
                float wet = Mathf.Clamp01(cut * 5.5f) * Mathf.Lerp(.71f, 1.05f, brokenSoil);
                Color tint = colors[i];
                tint.g = Mathf.Lerp(tint.g * .69f, Mathf.Max(tint.g * .69f, wet), edge * ends * separation);
                colors[i] = tint;
            }
            var draft = Object.Instantiate(source);
            draft.SetVertices(points);
            draft.SetColors(colors);
            draft.SetUVs(0, uv);
            draft.SetTriangles(triangles, 0);
            draft.RecalculateNormals();
            draft.RecalculateBounds();
            return draft;

            int Midpoint(int a, int b)
            {
                Vector2 m = (uv[a] + uv[b]) * .5f;
                if (Mathf.Abs(m.x * 3f - 3.5f) > 2.45f || m.y * 3f < 24f || m.y * 3f > branch.Length - 13f) return -1;
                var key = (Mathf.Min(a, b), Mathf.Max(a, b));
                if (midpoints.TryGetValue(key, out int found)) return found;
                int index = points.Count;
                midpoints.Add(key, index);
                points.Add((points[a] + points[b]) * .5f);
                colors.Add((colors[a] + colors[b]) * .5f);
                uv.Add(m);
                return index;
            }

            void Add(int a, int b, int c)
            { triangles.Add(a); triangles.Add(b); triangles.Add(c); }

            void Split(int a, int b, int c, int ab, int bc, int ca)
            {
                if (bc >= 0) { Add(a, ab, bc); Add(ab, b, bc); Add(a, bc, c); }
                else if (ca >= 0) { Add(a, ab, ca); Add(ab, b, c); Add(ab, c, ca); }
                else { Add(a, ab, c); Add(ab, b, c); }
            }
        }

        private static RoadPuddle BakePool(MountainAlternateRoute branch, Pool pool, Transform parent,
            AfterRainWetBake.MudWaterMesh mesh, out string stats)
        {
            var radii = pool.size + new Vector2(.85f, 1.35f);
            const int columns = 35, rows = 57;
            var ground = new float[columns * rows];
            var offBranch = new bool[ground.Length];
            var wet = new bool[ground.Length];
            var queue = new int[ground.Length];
            float low = float.PositiveInfinity;
            int seed = -1;
            for (int i = 0; i < ground.Length; i++)
            {
                var local = RoadPuddleBaker.Point(i, columns, rows, radii);
                var point = pool.center + pool.rotation * local;
                int found = Physics.RaycastNonAlloc(point + Vector3.up * 5f, Vector3.down, Hits, 10f, ~0, QueryTriggerInteraction.Ignore);
                float height = float.NegativeInfinity;
                bool branchGround = false;
                for (int j = 0; j < found; j++)
                {
                    var hit = Hits[j];
                    if (hit.point.y <= height || (hit.collider is not TerrainCollider &&
                        !hit.collider.TryGetComponent<RoadSurfaceSection>(out _))) continue;
                    height = hit.point.y;
                    branchGround = hit.collider.transform.IsChildOf(branch.transform);
                }
                ground[i] = height;
                offBranch[i] = !branchGround;
                if (!branchGround || Mathf.Abs(local.x) > pool.size.x * .75f || Mathf.Abs(local.z) > pool.size.y * .7f || height >= low) continue;
                low = height;
                seed = i;
            }
            string label = (branch.heavyMud ? "A" : "B") + $" - mud pool {pool.station:0.#} m";
            stats = label + " dry";
            if (seed < 0) return null;
            float water = low, top = low + pool.fill;
            if (Closed(top, out _)) water = top;
            else
            {
                for (int i = 0; i < 12; i++)
                {
                    float test = (water + top) * .5f;
                    if (Closed(test, out _)) water = test;
                    else top = test;
                }
                water -= .009f;
            }
            float depth = water - low;
            if (depth < .043f || !Closed(water, out int count))
            {
                stats += $" ({depth * 100:F1} cm to spill)";
                return null;
            }
            float area = count * (2f * radii.x / (columns - 1)) * (2f * radii.y / (rows - 1));
            if (area < .46f)
            {
                stats += $" ({area:F2} m² at {depth * 100:F1} cm)";
                return null;
            }
            for (int i = 0; i < ground.Length; i++)
            {
                float d = water - ground[i];
                ground[i] = wet[i] ? d : d > 0 ? -.024f : Mathf.Max(d, -.25f);
            }
            var center = pool.center;
            center.y = water;
            var node = CompletionRoads.Group(label, parent);
            node.SetPositionAndRotation(center, pool.rotation);
            var puddle = node.gameObject.AddComponent<RoadPuddle>();
            puddle.surveyRadii = radii;
            puddle.desiredDepth = depth;
            puddle.resistanceScale = 1.12f;
            puddle.customWheelSpray = true;
            node.GetComponent<MeshRenderer>().enabled = false;
            puddle.SetBakedDepths(columns, rows, radii, ground, .21f);
            mesh.Add(center, pool.rotation, columns, rows, radii, ground, wet);
            stats = label + $": {area:F1} m², {depth * 100:F1} cm";
            return puddle;

            bool Closed(float level, out int reached)
            {
                if (!RoadPuddleBaker.Flood(ground, columns, rows, seed, level, wet, queue, out reached)) return false;
                for (int i = 0; i < reached; i++) if (offBranch[queue[i]]) return false;
                return true;
            }
        }

        private static float Fade(float low, float high, float value) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(low, high, value));
    }
}
