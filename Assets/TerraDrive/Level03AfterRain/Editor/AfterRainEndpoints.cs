using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainEndpoints
    {
        internal const string RootName = "After Rain - start and finish";
        private const string ForestFolder = "Assets/TerraDrive/Level03AfterRain/Forest/";
        private const string RocksFolder = "Assets/Polyeler/EssentialNaturePack/Prefabs/";

        // Width, depth and height are the stone's full mesh dimensions in metres.
        private static readonly Stone[] StartStones =
        {
            new(-.75f,5.75f,4.7f,3.45f,2.65f,12,'C'),
            new(2.8f,7.2f,3.4f,3.6f,1.6f,-36,'A'),
            new(-3.7f,4.65f,3.5f,3.2f,1.65f,-32,'C'),
            new(5.18f,5.5f,3.0f,2.5f,1.38f,47,'D'),
            new(-5.6f,2.8f,2.66f,3.0f,1.42f,54,'A'),
            new(4.86f,2.35f,2.35f,3.25f,1.18f,-18,'C'),
            new(-4.38f,-.15f,2.5f,3.3f,1.37f,14,'C'),
            new(4.07f,-1.85f,2.45f,2.9f,1.18f,19,'A'),
            new(-7.55f,6.0f,2.6f,3f,1.85f,-34,'D'),
            new(7.2f,7.65f,3.0f,2.9f,2.25f,38,'C'),
            new(1.65f,8.35f,2.5f,2.35f,1.3f,-18,'D')
        };

        private static readonly Stone[] FinishStones =
        {
            new(-1.75f,17.9f,5.6f,3.8f,2.64f,-17,'C'),
            new(2.1f,18.9f,3.6f,3.5f,1.45f,34,'D'),
            new(-4.7f,15.85f,3.7f,3.6f,1.95f,34,'C'),
            new(5.05f,16.6f,3.85f,3.6f,2.04f,29,'A'),
            new(-6.4f,12.5f,3.06f,4.2f,1.52f,-26,'A'),
            new(5.2f,10.95f,2.4f,3.3f,1.24f,-24,'C'),
            new(-5.6f,7.85f,2.1f,3.45f,1.22f,14,'D'),
            new(5.2f,6.9f,1.9f,3.0f,1.44f,16,'A'),
            new(-6.0f,4.0f,2.65f,3.5f,1.28f,-23,'C'),
            new(4.95f,2.65f,2.5f,3.75f,1.65f,-19,'C'),
            new(-4.94f,-1.15f,2.55f,3.1f,1.48f,16,'A'),
            new(1.0f,19.8f,3.2f,2.2f,1.22f,-34,'D')
        };

        private static readonly Vector2[] StartTrunks =
        {
            new(-4.48f,1.72f), new(4.32f,.55f), new(4.28f,4.3f), new(-6.1f,4.85f)
        };
        private static readonly Vector2[] FinishTrunks =
        {
            new(-5.48f,1.25f), new(-5.05f,5.95f), new(-5.04f,10.07f), new(-5.2f,12.5f),
            new(4.69f,4.55f), new(4.65f,8.67f), new(4.75f,13.0f), new(5.06f,14.6f)
        };

        [MenuItem("Terra Drive/Level03/Place forest start and finish")]
        public static string Apply()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath ||
                route.gameObject.scene != terrain.gameObject.scene || terrain.gameObject.scene.isDirty)
                throw new InvalidOperationException("Open the saved After Rain scene outside Play Mode.");
            var previouslyPlaced = GameObject.Find(RootName);
            if (previouslyPlaced != null)
            {
                int added = PlantStartUnderstorey(terrain, At(route, true), previouslyPlaced.transform);
                if (added > 0) SaveScene(terrain);
                return added == 0 ? "Start and finish already placed." : $"Added {added} young conifers behind the start.";
            }

            var data = terrain.terrainData;
            if (data.terrainLayers.Length != 4 || !data.terrainLayers[2].name.StartsWith("Wet stony track", StringComparison.Ordinal))
                throw new InvalidOperationException("The After Rain surface layers are missing or reordered.");
            var start = At(route, true);
            var finish = At(route, false);
            var roots = data.treeInstances.Select(tree => terrain.transform.position +
                Vector3.Scale(tree.position, data.size)).ToList();
            roots.AddRange(Object.FindObjectsByType<CapsuleCollider>(FindObjectsSortMode.None)
                .Where(c => c.gameObject.scene == terrain.gameObject.scene && c.height > 5f)
                .Select(c => c.transform.position));
            var material = AssetDatabase.LoadAssetAtPath<Material>(ForestFolder + "Woodland rock.mat");
            if (material == null) throw new InvalidOperationException("The woodland stone material is missing.");
            var models = "ACD".ToDictionary(c => c, c =>
                AssetDatabase.LoadAssetAtPath<GameObject>(RocksFolder + $"Rock_{c}.prefab").GetComponentInChildren<MeshFilter>().sharedMesh);

            var endpointRoot = new GameObject(RootName).transform;
            Undo.RegisterCreatedObjectUndo(endpointRoot.gameObject, "Place forest start and finish");
            var parking = Child("Finish - forest stopping area", endpointRoot);
            var rear = Child("Start - woodland closure", endpointRoot);
            int startTrees = PlaceZone(rear, start, StartStones, true);
            int finishTrees = PlaceZone(parking, finish, FinishStones, false);
            startTrees += PlantStartUnderstorey(terrain, start, endpointRoot);

            Undo.RegisterCompleteObjectUndo(data.alphamapTextures, "Blend existing dirt into the forest ends");
            Paint(terrain, start, true);
            Paint(terrain, finish, false);
            data.SetBaseMapDirty();
            terrain.Flush();
            foreach (var control in data.alphamapTextures) EditorUtility.SetDirty(control);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            SaveScene(terrain);
            return $"Start: {StartStones.Length} boulders and {startTrees} trees. Finish: {FinishStones.Length} boulders and {finishTrees} trees.";

            int PlaceZone(Transform zone, Axes axes, Stone[] boulders, bool isStart)
            {
                var rockGroup = Child("Boulders and exposed rock", zone);
                var forest = Child("Pines, cedars and cypresses", zone);
                foreach (var stone in boulders) PlaceStone(rockGroup, axes, stone);

                var random = new System.Random(isStart ? 32759 : 98461);
                var species = data.treePrototypes.Select(p => p.prefab).ToArray();
                int placed = 0;
                foreach (var location in isStart ? StartTrunks : FinishTrunks)
                {
                    var p = axes.Point(location.x, location.y);
                    var ray = new Ray(p + Vector3.up * 8f, Vector3.down);
                    if (roots.All(root => FlatDelta(root, p).sqrMagnitude >= 1.0f) &&
                        rockGroup.GetComponentsInChildren<MeshCollider>().All(c => !c.Raycast(ray, out _, 12f)))
                        Plant(p, species[random.Next(species.Length)], Range(1.20f, 1.57f));
                }
                for (int attempt = 0; attempt < 440 && placed < (isStart ? 73 : 47); attempt++)
                {
                    float x = Range(-15.5f, 15.5f);
                    float depth = Range(isStart ? 2.7f : 1.0f, isStart ? 32f : 29f);
                    if (isStart && depth < 8.5f && Mathf.Abs(x) < 3.4f ||
                        !isStart && depth < 16.2f && Mathf.Abs(x) < 4.9f)
                        continue;
                    if (boulders.Any(rock => new Vector2((x - rock.X) / (.6f + rock.Width * .48f),
                            (depth - rock.Depth) / (.6f + rock.Length * .48f)).sqrMagnitude < 1f))
                        continue;
                    var p = axes.Point(x, depth);
                    float spacing = Mathf.Lerp(1.90f, 2.85f, Mathf.InverseLerp(7f, 29f, depth)) * Range(.84f, 1.10f);
                    if (roots.Any(root => FlatDelta(root, p).sqrMagnitude < spacing * spacing)) continue;
                    float stature = depth > 9f && random.NextDouble() < .27 ? Range(.35f, .62f) : Range(.73f, 1.46f);
                    Plant(p, species[random.Next(species.Length)], stature);
                }
                return placed;

                void Plant(Vector3 p, GameObject prefab, float stature)
                {
                    var tree = (GameObject)PrefabUtility.InstantiatePrefab(prefab, zone.gameObject.scene);
                    tree.transform.SetParent(forest, false);
                    p.y = TerrainHeight(terrain, p) - .045f;
                    tree.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, Range(0f, 360f), 0f));
                    tree.transform.localScale = new Vector3(stature, stature * Range(.83f, 1.14f), stature);
                    tree.name = $"{prefab.name.Split(' ')[0]} {++placed:00}";
                    roots.Add(p);
                }
                float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
            }

            void PlaceStone(Transform parent, Axes axes, Stone stone)
            {
                var mesh = models[stone.Model];
                var rotation = Quaternion.LookRotation(axes.Outward) * Quaternion.Euler(0f, stone.Yaw, 0f);
                var size = mesh.bounds.size;
                var scale = new Vector3(stone.Width / size.x, stone.Height / size.y, stone.Length / size.z);
                var footing = new Vector3(mesh.bounds.center.x, mesh.bounds.min.y, mesh.bounds.center.z);
                var rock = Child($"Embedded boulder {parent.childCount + 1:00}", parent);
                rock.localScale = scale;
                rock.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                rock.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
                var collision = rock.gameObject.AddComponent<MeshCollider>();
                collision.sharedMesh = mesh;
                float outward = Mathf.Sign(stone.X);
                var offsets = new[] { Vector2.zero, new Vector2(outward * .56f, .35f),
                    new Vector2(outward * .85f, -.62f), new Vector2(outward * 1.08f, .6f) };
                foreach (var offset in offsets)
                {
                    var position = axes.Point(stone.X + offset.x, stone.Depth + offset.y);
                    float baseHeight = TerrainHeight(terrain, position);
                    for (int i = 0; i < 8; i++)
                    {
                        float angle = i * Mathf.PI / 4f;
                        var edge = position + rotation * new Vector3(Mathf.Cos(angle) * stone.Width * .36f,
                            0f, Mathf.Sin(angle) * stone.Length * .36f);
                        baseHeight = Mathf.Min(baseHeight, TerrainHeight(terrain, edge));
                    }
                    position.y = baseHeight - .07f;
                    rock.SetPositionAndRotation(position - rotation * Vector3.Scale(footing, scale), rotation);
                    Physics.SyncTransforms();
                    if (!roots.Any(root => FlatDelta(root, position).sqrMagnitude < 14f &&
                        collision.Raycast(new Ray(root + Vector3.up * 4f, Vector3.down), out var hit, 5f) &&
                        hit.point.y - TerrainHeight(terrain, root) > .38f))
                        break;
                }
            }
        }

        private static int PlantStartUnderstorey(Terrain terrain, Axes start, Transform endpoints)
        {
            var rear = endpoints.Find("Start - woodland closure");
            const string GroveName = "Young conifers behind the rocks";
            if (rear.Find(GroveName) != null) return 0;
            var pines = terrain.terrainData.treePrototypes.Select(t => t.prefab)
                .Where(prefab => prefab.name.StartsWith("Pine", StringComparison.Ordinal) ||
                    prefab.name.StartsWith("JapaneseCypress", StringComparison.Ordinal)).ToArray();
            var grove = Child(GroveName, rear);
            Undo.RegisterCreatedObjectUndo(grove.gameObject, "Fill the understory behind the start");
            var roots = terrain.terrainData.treeInstances.Select(tree => terrain.transform.position +
                Vector3.Scale(tree.position, terrain.terrainData.size)).ToList();
            roots.AddRange(rear.GetComponentsInChildren<CapsuleCollider>().Select(c => c.transform.position));
            var clusters = new[] { new Vector2(-10f,12f), new Vector2(8f,12f), new Vector2(-5f,19f),
                new Vector2(4f,18f), new Vector2(-15f,23f), new Vector2(14f,22f), new Vector2(1f,27f) };
            var random = new System.Random(25316);
            foreach (var cluster in clusters)
            {
                int planted = 0;
                for (int i = 0; i < 20 && planted < 4; i++)
                {
                    float Range(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
                    float angle = Range(0f, Mathf.PI * 2f);
                    float spread = Range(0f, 3.3f);
                    var p = start.Point(cluster.x + Mathf.Cos(angle) * spread, cluster.y + Mathf.Sin(angle) * spread);
                    if (roots.Any(root => FlatDelta(root, p).sqrMagnitude < 1.65f)) continue;
                    var tree = (GameObject)PrefabUtility.InstantiatePrefab(pines[random.Next(pines.Length)], terrain.gameObject.scene);
                    tree.transform.SetParent(grove, false);
                    p.y = TerrainHeight(terrain, p) - .04f;
                    tree.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, Range(0f, 360f), 0f));
                    float size = Range(.30f, .53f);
                    tree.transform.localScale = new Vector3(size * Range(1f, 1.24f), size, size);
                    tree.name = $"Young conifer {grove.childCount:00}";
                    roots.Add(p);
                    planted++;
                }
            }
            return grove.childCount;
        }

        private static void SaveScene(Terrain terrain)
        {
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            if (!EditorSceneManager.SaveScene(terrain.gameObject.scene))
                throw new InvalidOperationException("Could not save the forest start and finish.");
        }

        private static void Paint(Terrain terrain, Axes axes, bool isStart)
        {
            var data = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            Vector3 size = data.size;
            int n = data.alphamapResolution;
            int x0 = Mathf.Max(0, Mathf.FloorToInt((axes.Origin.x - 24f - origin.x) / size.x * n));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((axes.Origin.z - 24f - origin.z) / size.z * n));
            int w = Mathf.Min(n - x0, Mathf.CeilToInt(48f / size.x * n) + 2);
            int h = Mathf.Min(n - z0, Mathf.CeilToInt(48f / size.z * n) + 2);
            var weights = data.GetAlphamaps(x0, z0, w, h);
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                var point = origin + new Vector3((x0 + x) * size.x / (n - 1), 0f, (z0 + z) * size.z / (n - 1));
                Vector2 local = axes.Local(point);
                float across = Mathf.Abs(local.x);
                float u = local.y;
                if (u <= 0f || u >= 22f || across > 6f) continue;
                float noise = Mathf.PerlinNoise(point.x * .63f, point.z * .63f);
                float blend = Ease(0f, isStart ? 3.6f : 2.4f, u) *
                    (1f - Ease(4.6f, 6f, across)) * (1f - Ease(19.1f, 22f, u));
                float earth = 0f;
                if (!isStart)
                {
                    float edge = 3.25f + .98f * Ease(0f, 6f, u) - .26f * Ease(12f, 16f, u) + (noise - .5f) * .52f;
                    earth = (1f - Ease(edge - .52f, edge + .43f, across)) *
                        (1f - Ease(12.2f, 16.65f, u)) * Mathf.Lerp(.86f, .98f, noise);
                }
                float litter = (1f - earth) * Mathf.Lerp(.38f, .62f, noise);
                weights[z,x,0] = Mathf.Lerp(weights[z,x,0], 1f - litter - earth, blend);
                weights[z,x,1] = Mathf.Lerp(weights[z,x,1], litter, blend);
                weights[z,x,2] = Mathf.Lerp(weights[z,x,2], earth, blend);
                weights[z,x,3] *= 1f - blend;
            }
            data.SetAlphamaps(x0, z0, weights);
        }

        internal static float TerrainHeight(Terrain terrain, Vector3 p) => terrain.SampleHeight(p) + terrain.transform.position.y;

        private static Vector3 FlatDelta(Vector3 a, Vector3 b)
        {
            Vector3 delta = a - b;
            delta.y = 0f;
            return delta;
        }

        private static float Ease(float from, float to, float value) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));

        private static Transform Child(string name, Transform parent)
        {
            var result = new GameObject(name).transform;
            result.SetParent(parent, false);
            return result;
        }

        internal static Axes At(ForestRoute route, bool atStart)
        {
            var origin = atStart ? route.points[0] : route.points[^1];
            var inner = route.PointAt(atStart ? 2f : route.Length - 2f);
            return new Axes(origin, FlatDelta(origin, inner).normalized);
        }

        internal readonly struct Axes
        {
            internal readonly Vector3 Origin, Outward, Side;
            internal Axes(Vector3 origin, Vector3 outward)
            {
                Origin = origin;
                Outward = outward;
                Side = Vector3.Cross(Vector3.up, outward);
            }
            internal Vector3 Point(float x, float z) => Origin + Side * x + Outward * z;
            internal Vector2 Local(Vector3 point) => new(Vector3.Dot(point - Origin, Side), Vector3.Dot(point - Origin, Outward));
        }

        private readonly struct Stone
        {
            internal readonly float X, Depth, Width, Length, Height, Yaw;
            internal readonly char Model;
            internal Stone(float x, float depth, float width, float length, float height, float yaw, char model)
            {
                X = x;
                Depth = depth;
                Width = width;
                Length = length;
                Height = height;
                Yaw = yaw;
                Model = model;
            }
        }
    }
}
