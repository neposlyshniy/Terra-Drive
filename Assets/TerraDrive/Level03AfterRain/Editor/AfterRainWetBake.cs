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

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainWetBake
    {
        private const string Folder = "Assets/TerraDrive/Level03AfterRain";
        private const string Ford = "Assets/TerraDrive/Level02MountainPass/Completion/Materials/";

        [MenuItem("Terra Drive/Level03/Deepen mud and bake water")]
        public static string Bake()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            var car = Object.FindFirstObjectByType<BasicCarController>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null || car == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || route.gameObject.scene != terrain.gameObject.scene ||
                car.gameObject.scene != terrain.gameObject.scene || terrain.gameObject.scene.isDirty ||
                AssetDatabase.GetAssetPath(terrain.terrainData) != Folder + "/After Rain Terrain.asset" || terrain.terrainData.terrainLayers.Length != 4)
                throw new InvalidOperationException("Open the saved rutted Level03 scene on its own.");
            if (Object.FindFirstObjectByType<RoadSurfaceSystem>() != null ||
                AssetDatabase.LoadMainAssetAtPath(Folder + "/Mud field.asset") != null)
                throw new InvalidOperationException("The deepened road is already baked; this tool does not stack cuts.");

            var source = AssetDatabase.LoadAssetAtPath<Material>(Ford + "Moving mountain ford.mat");
            var spray = AssetDatabase.LoadAssetAtPath<Material>(Ford + "Ford wheel spray.mat");
            var mudDroplets = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Surfaces/Wheel Droplets.mat");
            if (source == null || spray == null || mudDroplets == null)
                throw new InvalidOperationException("The shared ford or wheel materials are missing.");

            var layout = new AfterRainLayout(terrain.transform.position, terrain.terrainData.size);
            var mud = new AfterRainMud(layout);
            int changed = DeepenTerrain(terrain, route, layout, mud);
            var collider = terrain.GetComponent<TerrainCollider>();
            var section = Undo.AddComponent<RoadSurfaceSection>(terrain.gameObject);
            section.endDistance = route.Length;

            var root = new GameObject("After Rain - mud and puddles");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, terrain.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(root, "After Rain water and road response");
            var surfaces = root.AddComponent<RoadSurfaceSystem>();
            surfaces.mudField = BakeMudField(route, layout, mud);
            surfaces.mudFieldGround = collider;
            surfaces.mudFieldResponse = Save(ScriptableObject.CreateInstance<RoadSurfaceResponse>(), "Deep mud response.asset");
            surfaces.mudFieldResponse.forwardGrip = .54f;
            surfaces.mudFieldResponse.sidewaysGrip = .61f;
            surfaces.mudFieldResponse.rollingResistance = .18f;
            surfaces.mudFieldResponse.mudDragAtTen = 3.35f;
            surfaces.hydrodynamicWater = true;

            var soup = new MudWaterMesh();
            var waters = new List<RoadPuddle>();
            var captions = new List<string>();
            foreach (var basin in AfterRainMud.Pools)
            {
                var puddle = BakePuddle(basin, terrain, route, layout, root.transform, soup, out string report);
                captions.Add(report);
                if (puddle != null) waters.Add(puddle);
            }
            if (waters.Count < 6) throw new InvalidOperationException("Too few basins held water. " + string.Join(" | ", captions));
            var waterMesh = Save(soup.Build(), "Mud water surfaces.asset");
            var material = new Material(source) { name = "Muddy standing water" };
            material.SetColor("_Shallows", new Color(.49f, .34f, .21f));
            material.SetColor("_Channel", new Color(.22f, .125f, .071f));
            material.SetColor("_ReflectionTint", new Color(.87f, .70f, .53f));
            material.SetColor("_WakeTint", new Color(.81f, .59f, .36f));
            material.SetFloat("_StandingWater", 1f);
            material.SetFloat("_ReflectionStrength", .62f);
            material.SetFloat("_NormalStrength", .22f);
            material.SetFloat("_FlowSpeed", .035f);
            var visual = new GameObject("Muddy water - shared mesh");
            visual.transform.SetParent(root.transform, false);
            visual.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Save(material, "Muddy standing water.mat");
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var body = car.GetComponent<Rigidbody>();
            var drag = root.AddComponent<RoadWaterResistance>();
            drag.body = body;
            drag.waters = waters.ToArray();
            drag.wheelWidth = .25f;
            drag.maximumDeceleration = 3.1f;
            drag.transitionSeconds = .15f;
            var effects = root.AddComponent<MountainFordEffects>();
            effects.vehicle = body;
            effects.connectedPuddles = drag.waters;
            effects.water = renderer;
            effects.dropletMaterial = spray;
            effects.downstream = Vector3.zero;
            effects.sprayTint = new Color(.64f, .43f, .26f);
            effects.fullSprayDepth = .16f;
            effects.sprayIntensity = 1.55f;
            var wheel = root.AddComponent<WheelSurfaceResponse>();
            wheel.vehicle = car;
            wheel.surfaces = surfaces;
            wheel.dropletMaterial = mudDroplets;
            surfaces.CollectPatches();

            EditorUtility.SetDirty(surfaces.mudFieldResponse);
            AssetDatabase.SaveAssetIfDirty(surfaces.mudFieldResponse);
            EditorUtility.SetDirty(terrain.terrainData);
            AssetDatabase.SaveAssetIfDirty(terrain.terrainData);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            EditorSceneManager.SaveScene(terrain.gameObject.scene);
            return $"{changed} in-road height samples, {waters.Count} pools, {waterMesh.vertexCount} water vertices; " + string.Join(" | ", captions);
        }

        private static int DeepenTerrain(Terrain terrain, ForestRoute route, AfterRainLayout layout, AfterRainMud mud)
        {
            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var spacing = data.heightmapScale;
            int n = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, n, n);
            int bound(float p, float o, float step) => Mathf.Clamp(Mathf.RoundToInt((p - o) / step), 0, n - 1);
            int lowX = bound(route.points.Min(p => p.x) - 4f, origin.x, spacing.x);
            int highX = bound(route.points.Max(p => p.x) + 4f, origin.x, spacing.x);
            int lowZ = bound(route.points.Min(p => p.z) - 4f, origin.z, spacing.z);
            int highZ = bound(route.points.Max(p => p.z) + 4f, origin.z, spacing.z);
            int changed = 0;
            for (int z = lowZ; z <= highZ; z++)
            for (int x = lowX; x <= highX; x++)
            {
                var point = new Vector2(origin.x + x * spacing.x, origin.z + z * spacing.z);
                if (!layout.Project(point, out float s, out float lateral) || mud.PreserveEdge(s, lateral) <= 0f) continue;
                float cut = mud.Cut(s, lateral, out _);
                if (Mathf.Abs(cut) < .0004f) continue;
                heights[z, x] -= cut / data.size.y;
                changed++;
            }
            Undo.RegisterCompleteObjectUndo(data, "Deepen the existing After Rain road");
            data.SetHeights(0, 0, heights);
            terrain.Flush();
            Physics.SyncTransforms();
            return changed;
        }

        private static RoadMudField BakeMudField(ForestRoute route, AfterRainLayout layout, AfterRainMud mud)
        {
            const float step = .50f;
            var origin = new Vector2(route.points.Min(p => p.x) - 5f, route.points.Min(p => p.z) - 5f);
            int width = Mathf.CeilToInt((route.points.Max(p => p.x) + 5f - origin.x) / step) + 1;
            int height = Mathf.CeilToInt((route.points.Max(p => p.z) + 5f - origin.y) / step) + 1;
            var grid = new byte[width * height];
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                var point = origin + new Vector2(x, z) * step;
                if (layout.Project(point, out float s, out float lateral))
                    grid[z * width + x] = (byte)Mathf.RoundToInt(mud.MudWeight(s, lateral) * 255f);
            }
            var field = ScriptableObject.CreateInstance<RoadMudField>();
            field.SetGrid(origin, step, width, height, grid);
            return Save(field, "Mud field.asset");
        }

        private static RoadPuddle BakePuddle(AfterRainMud.Basin basin, Terrain terrain, ForestRoute route,
            AfterRainLayout layout, Transform parent, MudWaterMesh mesh, out string report)
        {
            Vector3 forward = route.PointAt(basin.Station + .8f) - route.PointAt(basin.Station - .8f);
            forward.y = 0f;
            var rotation = Quaternion.LookRotation(forward);
            var center = route.PointAt(basin.Station) + rotation * Vector3.right * basin.Offset;
            var radii = new Vector2(AfterRainLayout.HalfWidth(basin.Station) + Mathf.Abs(basin.Offset) + 1.4f, basin.Length + 1.8f);
            const float spacing = .15f;
            int width = Mathf.CeilToInt(radii.x * 2f / spacing) + 1, height = Mathf.CeilToInt(radii.y * 2f / spacing) + 1;
            var ground = new float[width * height];
            var offRoad = new bool[ground.Length];
            float low = float.PositiveInfinity;
            int seed = -1;
            for (int i = 0; i < ground.Length; i++)
            {
                Vector3 local = TerraDrive.Editor.RoadPuddleBaker.Point(i, width, height, radii);
                var p = center + rotation * local;
                float soil = terrain.SampleHeight(p) + terrain.transform.position.y;
                ground[i] = soil;
                offRoad[i] = !layout.Project(new Vector2(p.x, p.z), out float s, out float lateral) ||
                    Mathf.Abs(lateral) > AfterRainLayout.HalfWidth(s) - .12f;
                if (offRoad[i] || Mathf.Abs(local.x) > basin.Width * .82f || Mathf.Abs(local.z) > basin.Length * .51f || soil >= low) continue;
                low = soil;
                seed = i;
            }

            var wet = new bool[ground.Length];
            var queue = new int[ground.Length];
            float bottom = low, top = low + basin.Fill;
            string label = $"Mud pool {basin.Station:000} m";
            report = label + " stays dry";
            if (seed < 0) return null;
            if (Closed(top, out _)) bottom = top;
            else
            {
                for (int i = 0; i < 11; i++)
                {
                    float test = (bottom + top) * .5f;
                    if (Closed(test, out _)) bottom = test;
                    else top = test;
                }
                bottom -= .009f;
            }
            float depth = bottom - low;
            if (depth < .037f || !Closed(bottom, out int count)) return null;
            float area = count * (2f * radii.x / (width - 1)) * (2f * radii.y / (height - 1));
            if (area < .38f) return null;

            for (int i = 0; i < ground.Length; i++)
            {
                float d = bottom - ground[i];
                ground[i] = wet[i] ? d : d > 0f ? -.020f : Mathf.Max(d, -.34f);
            }
            center.y = bottom;
            var patch = new GameObject(label);
            patch.transform.SetParent(parent, false);
            patch.transform.SetPositionAndRotation(center, rotation);
            var puddle = patch.AddComponent<RoadPuddle>();
            puddle.surveyRadii = radii;
            puddle.desiredDepth = basin.Fill;
            puddle.resistanceScale = 1.82f;
            puddle.customWheelSpray = true;
            patch.GetComponent<MeshRenderer>().enabled = false;
            puddle.SetBakedDepths(width, height, radii, ground, .34f);
            mesh.Add(center, rotation, width, height, radii, ground, wet);
            report = $"{label}: {area:F1} m², {depth * 100:F1} cm";
            return puddle;

            bool Closed(float level, out int reached)
            {
                if (!TerraDrive.Editor.RoadPuddleBaker.Flood(ground, width, height, seed, level, wet, queue, out reached)) return false;
                for (int i = 0; i < reached; i++) if (offRoad[queue[i]]) return false;
                return true;
            }
        }

        private static T Save<T>(T asset, string file) where T : Object
        {
            AssetDatabase.CreateAsset(asset, Folder + "/" + file);
            return asset;
        }

        internal sealed class MudWaterMesh
        {
            private readonly List<Vector3> vertices = new();
            private readonly List<int> indices = new();
            private readonly List<Color32> colors = new();
            private readonly List<Vector2> uv = new();

            internal void Add(Vector3 center, Quaternion rotation, int width, int height, Vector2 radii,
                float[] depths, bool[] wet)
            {
                const float tuck = .021f;
                var polygon = new int[4];
                var mapped = Enumerable.Repeat(-1, depths.Length).ToArray();
                for (int z = 0; z < height - 1; z++)
                for (int x = 0; x < width - 1; x++)
                {
                    int a = z * width + x, b = a + 1, c = a + width, d = c + 1;
                    Clip(a, c, b);
                    Clip(b, c, d);
                }

                Vector3 Point(int i) => center + rotation * TerraDrive.Editor.RoadPuddleBaker.Point(i, width, height, radii);
                int Vertex(Vector3 p, float depth)
                {
                    int index = vertices.Count;
                    vertices.Add(p);
                    colors.Add(new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(depth / .32f) * 255f), 0, 0, 255));
                    uv.Add(new Vector2(p.x, p.z));
                    return index;
                }

                void Clip(int a, int b, int c)
                {
                    if (!wet[a] && !wet[b] && !wet[c]) return;
                    int count = 0;
                    Edge(a, b); Edge(b, c); Edge(c, a);
                    for (int i = 1; i + 1 < count; i++)
                    { indices.Add(polygon[0]); indices.Add(polygon[i]); indices.Add(polygon[i + 1]); }

                    void Edge(int first, int second)
                    {
                        float u = depths[first] + tuck, v = depths[second] + tuck;
                        if (u > 0f)
                        {
                            if (mapped[first] < 0) mapped[first] = Vertex(Point(first), depths[first]);
                            polygon[count++] = mapped[first];
                        }
                        if ((u > 0f) != (v > 0f))
                            polygon[count++] = Vertex(Vector3.LerpUnclamped(Point(first), Point(second), u / (u - v)), 0f);
                    }
                }
            }

            internal Mesh Build()
            {
                var mesh = new Mesh { name = "After Rain - horizontal water contours",
                    indexFormat = vertices.Count < 65535 ? IndexFormat.UInt16 : IndexFormat.UInt32 };
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetColors(colors);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
