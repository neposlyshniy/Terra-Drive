using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using TerraDrive.Level02.Completion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using WaterMesh = TerraDrive.Level03.Editor.AfterRainWetBake.MudWaterMesh;

namespace TerraDrive.Editor
{
    public static class ForestWetRoads
    {
        private const string ScenePath = "Assets/Scenes/Level01_ForestValley.unity";
        private const string Root = "Assets/TerraDrive/ForestValley/Surfaces/";
        private const string WaterName = "Forest puddles - shared water";
        private const float SurveySpacing = .10f;
        private const float MinimumClearance = .09f;

        // Existing puddles in their scene order. Dimensions are half-width, half-length, local cut, water depth.
        private static readonly Vector4[] Basins =
        {
            new(.76f, 2.05f, .091f, .060f),
            new(.80f, 2.32f, .104f, .071f),
            new(.71f, 1.94f, .079f, .056f),
            new(.87f, 2.33f, .100f, .068f),
            new(.95f, 2.54f, .110f, .082f),
            new(.83f, 2.30f, .093f, .065f),
            new(1.04f, 2.81f, .131f, .091f),
            new(.69f, 1.95f, .079f, .056f)
        };

        // Independent dry grooves through the surrounding damp runs.
        private static readonly (float station, float lateral, float width, float length, float cut)[] Grooves =
        {
            (20.2f, .77f, .57f, 2.7f, .045f),
            (129.7f, .82f, .57f, 2.35f, .052f),
            (135.9f, -.85f, .63f, 2.55f, .057f),
            (143f, -.76f, .56f, 2.2f, .047f),
            (231.3f, -.87f, .60f, 2.9f, .056f),
            (238.6f, .79f, .65f, 2.5f, .052f),
            (244.2f, .48f, .49f, 1.9f, .038f),
            (297.8f, 1.0f, .67f, 2.20f, .051f)
        };

        [MenuItem("Tools/Terra Drive/Forest Valley/Fit shallow ruts and puddles")]
        public static string Apply()
        {
            var system = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            RequireForest(system);
            if (system.GetComponentInChildren<MountainFordEffects>() != null ||
                AssetDatabase.LoadMainAssetAtPath(Root + WaterName + ".asset") != null)
                throw new InvalidOperationException("The shallow ruts have already been fitted. Use Rebuild for water and coverage.");

            var route = system.GetComponentInParent<ForestRoute>();
            var terrain = Terrain.activeTerrain;
            var car = Object.FindFirstObjectByType<BasicCarController>();
            if (route == null || terrain == null || car == null || car.gameObject.scene != system.gameObject.scene)
                throw new InvalidOperationException("Forest Valley road, terrain or buggy is missing.");
            var pools = system.GetComponentsInChildren<RoadPuddle>().OrderBy(p => p.name, StringComparer.Ordinal).ToArray();
            if (pools.Length != Basins.Length)
                throw new InvalidOperationException("Expected the eight original Forest Valley puddles.");
            var waterMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/Level03AfterRain/Muddy standing water.mat");
            var sprayMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/TerraDrive/Level02MountainPass/Completion/Materials/Ford wheel spray.mat");
            if (waterMaterial == null || sprayMaterial == null)
                throw new InvalidOperationException("The shared water and spray materials are missing.");

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            var ruts = new List<Rut>();
            for (int i = 0; i < pools.Length; i++)
            {
                var p = pools[i];
                Vector4 basin = Basins[i];
                ruts.Add(new Rut(p.transform.position, p.transform.rotation, basin.x, basin.y, basin.z, i));
                Undo.RecordObject(p, "Adjust the shallow pool survey");
                p.surveyRadii = Vector2.Max(p.surveyRadii, new Vector2(basin.x + .34f, basin.y + .46f));
                p.desiredDepth = basin.w;
                p.resistanceScale = .72f;
            }
            foreach (var (station, lateral, width, length, cut) in Grooves)
            {
                Vector3 forward = Vector3.ProjectOnPlane(route.PointAt(station + 1f) - route.PointAt(station - 1f), Vector3.up).normalized;
                Vector3 centre = route.PointAt(station) + Vector3.Cross(Vector3.up, forward) * lateral;
                ruts.Add(new Rut(centre, Quaternion.LookRotation(forward), width, length, cut, ruts.Count));
            }
            int changed;
            BasinSurvey[] baked;
            try
            {
                changed = CutRoad(route, terrain, ruts);
                var ground = RoadColliders(system);
                baked = pools.Select(p => Survey(p, ground)).ToArray();
            }
            catch
            {
                Undo.RevertAllDownToGroup(undoGroup);
                throw;
            }

            var response = ScriptableObject.CreateInstance<RoadSurfaceResponse>();
            response.name = "Forest Valley soft mud response";
            response.forwardGrip = .82f;
            response.sidewaysGrip = .86f;
            response.rollingResistance = .052f;
            response.mudDragAtTen = .65f;
            AssetDatabase.CreateAsset(response, Root + response.name + ".asset");
            foreach (var patch in system.GetComponentsInChildren<RoadSurfacePatch>().Where(p => p.cover == RoadCover.Mud))
            {
                Undo.RecordObject(patch, "Use the shared load-based mud response on this road");
                patch.response = response;
                patch.roadRoot = route.transform;
            }

            var water = new GameObject(WaterName);
            water.transform.SetParent(pools[0].transform.parent, false);
            Undo.RegisterCreatedObjectUndo(water, "Set up shared puddle rendering");
            var filter = water.AddComponent<MeshFilter>();
            var renderer = water.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ForestWaterMaterial(waterMaterial);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            Mesh mesh = WriteWater(baked);
            AssetDatabase.CreateAsset(mesh, Root + WaterName + ".asset");
            filter.sharedMesh = mesh;
            var body = car.GetComponent<Rigidbody>();
            var resistance = Undo.AddComponent<RoadWaterResistance>(water);
            resistance.body = body;
            resistance.waters = pools;
            resistance.wheelWidth = .24f;
            resistance.dragCoefficient = .68f;
            resistance.maximumDeceleration = 1.1f;
            resistance.transitionSeconds = .16f;
            var effects = Undo.AddComponent<MountainFordEffects>(water);
            effects.vehicle = body;
            effects.connectedPuddles = pools;
            effects.water = renderer;
            effects.dropletMaterial = sprayMaterial;
            effects.downstream = Vector3.zero;
            effects.sprayTint = new Color(.61f, .45f, .31f);
            effects.fullSprayDepth = .072f;
            effects.sprayIntensity = 1.05f;
            Undo.RecordObject(system, "Use the depth-based water resistance");
            system.hydrodynamicWater = true;
            system.CollectPatches();
            Undo.CollapseUndoOperations(undoGroup);
            foreach (var segment in route.GetComponentsInChildren<RoadSurfaceSection>())
                AssetDatabase.SaveAssetIfDirty(segment.GetComponent<MeshFilter>().sharedMesh);
            EditorSceneManager.MarkSceneDirty(system.gameObject.scene);
            return $"{changed} road vertices cut locally; {Grooves.Length} short dry ruts.\n" +
                string.Join("\n", baked.Select(p => p.Description));
        }

        internal static string[] RebakeWater(RoadSurfaceSystem system, MountainFordEffects effects)
        {
            RequireForest(system);
            Physics.SyncTransforms();
            var colliders = RoadColliders(system);
            var baked = effects.connectedPuddles.Select(p => Survey(p, colliders)).ToArray();
            var destination = effects.water.GetComponent<MeshFilter>().sharedMesh;
            Undo.RegisterCompleteObjectUndo(destination, "Refit shared Forest Valley water");
            var replacement = WriteWater(baked);
            // Update the existing mesh buffers explicitly so the Scene view also refreshes.
            destination.Clear(false);
            destination.indexFormat = replacement.indexFormat;
            destination.vertices = replacement.vertices;
            destination.uv = replacement.uv;
            destination.colors32 = replacement.colors32;
            destination.triangles = replacement.triangles;
            destination.RecalculateBounds();
            Object.DestroyImmediate(replacement);
            EditorUtility.SetDirty(destination);
            return baked.Select(p => p.Description).ToArray();
        }

        private static void RequireForest(RoadSurfaceSystem system)
        {
            if (system == null || system.gameObject.scene.path != ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open Forest Valley outside Play Mode.");
        }

        internal static Material ForestWaterMaterial(Material source)
        {
            const string name = "Shallow forest water";
            string path = Root + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var material = new Material(source) { name = name };
            material.SetFloat("_StandingWater", 1f);
            material.SetColor("_Channel", new Color(.14f, .080f, .047f));
            material.SetColor("_Shallows", new Color(.36f, .27f, .18f));
            material.SetFloat("_ReflectionStrength", .75f);
            material.SetFloat("_NormalStrength", .17f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static int CutRoad(ForestRoute route, Terrain terrain, List<Rut> ruts)
        {
            const int rowWidth = 49;
            int changed = 0;
            var changedRoads = new List<(Mesh mesh, Vector3[] oldNormals, Vector4[] oldTangents, bool[] affected)>();
            var roads = route.GetComponentsInChildren<RoadSurfaceSection>().OrderBy(road => road.startDistance);
            foreach (var road in roads)
            {
                var collider = road.GetComponent<MeshCollider>();
                if (collider == null || !collider.enabled) continue;
                var mesh = road.GetComponent<MeshFilter>().sharedMesh;
                if (mesh.vertexCount % rowWidth != 0 || mesh.uv2.Length != mesh.vertexCount) continue;
                var transform = road.transform;
                var vertices = mesh.vertices;
                bool[] cut = new bool[vertices.Length];
                bool[] affected = new bool[vertices.Length];
                int count = 0;
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 p = transform.TransformPoint(vertices[i]);
                    float depth = ruts.Max(rut => rut.Cut(p));
                    if (depth < .0005f) continue;
                    depth = Mathf.Min(depth, p.y - terrain.SampleHeight(p) - terrain.transform.position.y - MinimumClearance);
                    if (depth < .0005f) continue;
                    p.y -= depth;
                    vertices[i] = transform.InverseTransformPoint(p);
                    cut[i] = true;
                    count++;
                }
                if (count == 0) continue;
                changed += count;
                var tris = mesh.triangles;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    if (cut[a] || cut[b] || cut[c]) affected[a] = affected[b] = affected[c] = true;
                }
                changedRoads.Add((mesh, mesh.normals, mesh.tangents, affected));
                Undo.RegisterCompleteObjectUndo(mesh, "Cut shallow ruts in the existing road");
                mesh.vertices = vertices;
                mesh.RecalculateBounds();
                mesh.RecalculateNormals();
                var normals = mesh.normals;
                var before = changedRoads[^1].oldNormals;
                for (int i = 0; i < normals.Length; i++)
                    if (!affected[i]) normals[i] = before[i];
                mesh.normals = normals;
                collider.sharedMesh = null;
                collider.sharedMesh = mesh;
            }
            // A change around 19 m straddles a join. Both meshes keep the original shared row positions.
            for (int i = 1; i < changedRoads.Count; i++)
            {
                var left = changedRoads[i - 1];
                var right = changedRoads[i];
                int tail = left.mesh.vertexCount - rowWidth;
                if ((left.mesh.vertices[tail] - right.mesh.vertices[0]).sqrMagnitude > .000001f) continue;
                var a = left.mesh.normals;
                var b = right.mesh.normals;
                for (int col = 0; col < rowWidth; col++)
                {
                    if (!left.affected[tail + col] && !right.affected[col]) continue;
                    a[tail + col] = b[col] = (a[tail + col] + b[col]).normalized;
                    left.affected[tail + col] = right.affected[col] = true;
                }
                left.mesh.normals = a;
                right.mesh.normals = b;
            }
            foreach (var item in changedRoads)
            {
                item.mesh.RecalculateTangents();
                var tangents = item.mesh.tangents;
                for (int i = 0; i < tangents.Length; i++)
                    if (!item.affected[i]) tangents[i] = item.oldTangents[i];
                item.mesh.tangents = tangents;
                EditorUtility.SetDirty(item.mesh);
            }
            Physics.SyncTransforms();
            return changed;
        }

        private static MeshCollider[] RoadColliders(RoadSurfaceSystem system) =>
            system.GetComponentInParent<ForestRoute>().GetComponentsInChildren<RoadSurfaceSection>()
                .Select(r => r.GetComponent<MeshCollider>()).Where(c => c != null && c.enabled).ToArray();

        private sealed class BasinSurvey
        {
            internal RoadPuddle Pool;
            internal Vector2 Radii;
            internal Quaternion Rotation;
            internal Vector3 Center;
            internal int Columns, Rows;
            internal float[] Depths;
            internal bool[] Wet;
            internal string Description;
        }

        private static BasinSurvey Survey(RoadPuddle pool, MeshCollider[] allRoads)
        {
            Vector3 origin = pool.transform.position;
            Quaternion rotation = Quaternion.Euler(0, pool.transform.eulerAngles.y, 0);
            Vector2 radii = Vector2.Max(pool.surveyRadii, Vector2.one * .25f);
            int width = Mathf.Clamp(Mathf.CeilToInt(2f * radii.x / SurveySpacing) + 1, 5, 121);
            int height = Mathf.Clamp(Mathf.CeilToInt(2f * radii.y / SurveySpacing) + 1, 5, 151);
            var grid = new float[width * height];
            var wet = new bool[grid.Length];
            var queue = new int[grid.Length];
            float low = float.PositiveInfinity;
            int seed = -1;
            var extent = new Bounds(origin, new Vector3((radii.x + radii.y) * 2f, 10f, (radii.x + radii.y) * 2f));
            var roads = allRoads.Where(c => c.bounds.Intersects(extent)).ToArray();
            for (int i = 0; i < grid.Length; i++)
            {
                Vector3 local = RoadPuddleBaker.Point(i, width, height, radii);
                Vector3 p = origin + rotation * local;
                var ray = new Ray(p + Vector3.up * 3f, Vector3.down);
                float top = float.NegativeInfinity;
                foreach (var road in roads)
                    if (road.Raycast(ray, out var hit, 6f)) top = Mathf.Max(top, hit.point.y);
                grid[i] = float.IsNegativeInfinity(top) ? float.PositiveInfinity : top;
                if (Mathf.Abs(local.x) <= .42f && Mathf.Abs(local.z) <= .95f && grid[i] < low)
                {
                    low = grid[i];
                    seed = i;
                }
            }
            if (seed < 0) throw new InvalidOperationException(pool.name + " is outside the road.");

            float target = low + Mathf.Clamp(pool.desiredDepth, .017f, .14f);
            float level = target;
            if (!RoadPuddleBaker.Flood(grid, width, height, seed, target, wet, queue, out _))
            {
                float min = low, max = target;
                for (int iteration = 0; iteration < 12; iteration++)
                {
                    float middle = (min + max) * .5f;
                    if (RoadPuddleBaker.Flood(grid, width, height, seed, middle, wet, queue, out _)) min = middle;
                    else max = middle;
                }
                level = min - .006f;
            }
            if (!RoadPuddleBaker.Flood(grid, width, height, seed, level, wet, queue, out int count) ||
                level - low < .016f || count < 30)
                throw new InvalidOperationException(pool.name + " lacks a closed depression. Keep the survey over an existing rut.");
            for (int i = 0; i < grid.Length; i++)
            {
                float depth = level - grid[i];
                grid[i] = wet[i] ? depth : depth <= 0f ? Mathf.Max(-.20f, depth) : -.026f;
            }
            origin.y = level;
            float area = count * 4f * radii.x * radii.y / ((width - 1) * (height - 1));
            return new BasinSurvey { Pool = pool, Center = origin, Rotation = rotation, Radii = radii, Rows = height,
                Columns = width, Wet = wet, Depths = grid, Description = $"{pool.name}: {area:F2} m², {(level - low) * 100f:F1} cm" };
        }

        private static Mesh WriteWater(BasinSurvey[] baked)
        {
            var builder = new WaterMesh();
            foreach (var entry in baked)
            {
                var pool = entry.Pool;
                var renderer = pool.GetComponent<MeshRenderer>();
                Undo.RecordObjects(new Object[] { pool, pool.transform, renderer }, "Use the surveyed water contour");
                pool.transform.SetPositionAndRotation(entry.Center, entry.Rotation);
                pool.SetBakedDepths(entry.Columns, entry.Rows, entry.Radii, entry.Depths, .16f);
                pool.customWheelSpray = true;
                renderer.enabled = false;
                builder.Add(entry.Center, entry.Rotation, entry.Columns, entry.Rows, entry.Radii, entry.Depths, entry.Wet);
            }
            var mesh = builder.Build();
            // The shared mesh builder encodes up to 32 cm of water. Use more of that
            // visual range for the shallow forest pools, without changing physical depths.
            var mask = mesh.colors32;
            for (int i = 0; i < mask.Length; i++)
                mask[i].r = (byte)Mathf.Min(255, Mathf.RoundToInt(mask[i].r * 3.6f));
            mesh.colors32 = mask;
            mesh.name = WaterName;
            return mesh;
        }

        private readonly struct Rut
        {
            private readonly Vector3 center;
            private readonly Quaternion inverse;
            private readonly float width, length, depth, phase;

            internal Rut(Vector3 center, Quaternion rotation, float width, float length, float depth, int variation)
            {
                this.center = center;
                inverse = Quaternion.Inverse(rotation);
                this.width = width;
                this.length = length;
                this.depth = depth;
                phase = variation * 2.4f;
            }

            internal float Cut(Vector3 world)
            {
                Vector3 d = world - center;
                if (Mathf.Abs(d.x) > length + width || Mathf.Abs(d.z) > length + width) return 0f;
                Vector3 p = inverse * d;
                float t = p.z / length;
                float bend = .13f * Mathf.Sin(t * 3.1f + phase) + .11f * t * Mathf.Sin(phase + 1.7f);
                float span = width * (1f + .12f * Mathf.Sin(t * 4.7f + phase));
                float across = (p.x - bend) / span;
                float radius = t * t + across * across;
                return depth * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, 1f, radius)));
            }
        }
    }
}
