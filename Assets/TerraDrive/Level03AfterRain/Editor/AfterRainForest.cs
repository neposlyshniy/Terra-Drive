using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainForest
    {
        private const string Folder = "Assets/TerraDrive/Level03AfterRain/Forest";
        private const string Sources = "Assets/Polyeler/EssentialNaturePack/Prefabs/";
        private const string Materials = "Assets/TerraDrive/Level02MountainPass/Completion/Vegetation/";
        private const string StandName = "After Rain - roadside trunks";
        private static readonly string[] Species = { "Pine", "JapaneseCedar", "JapaneseCypress" };

        [MenuItem("Terra Drive/Level03/Plant After Rain forest")]
        public static string Plant()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || terrain.gameObject.scene != route.gameObject.scene ||
                terrain.gameObject.scene.isDirty || terrain.terrainData.treeInstanceCount != 0 || GameObject.Find(StandName) != null)
                throw new InvalidOperationException("Open the saved After Rain scene before planting its first forest.");

            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/TerraDrive/Level03AfterRain", "Forest");
            var types = Species.Select(PrepareTree).ToArray();
            var random = new System.Random(167283);
            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var layout = new AfterRainLayout(origin, data.size);
            var group = new GameObject(StandName).transform;
            Undo.RegisterCreatedObjectUndo(group.gameObject, "Plant After Rain forest");

            var setbacks = new List<float>();
            foreach (float gate in AfterRainLayout.TreeGateStations)
            {
                // Stagger the two trunks longitudinally, leaving room for the rear wheels to track the turn.
                float left = PlaceNear(gate - .8f, -1, .43f, 1.02f);
                float right = PlaceNear(gate + .75f, 1, .46f, .93f);
                setbacks.Add(left + right);
            }
            foreach (var bend in new (float station, int side, float setback)[]
            {
                (37, 1, 1.12f), (70, -1, .74f), (128, 1, .97f), (174, -1, .86f),
                (207, 1, .83f), (245, -1, .93f), (318, 1, .70f), (348, -1, 1.03f),
                (377, -1, .80f), (426, 1, .94f), (480, -1, .81f), (537, 1, .77f),
                (581, 1, .97f), (622, -1, .78f), (663, 1, .80f)
            })
                PlaceNear(bend.station, bend.side, bend.setback, Range(.77f, 1.24f));

            var occupied = new Dictionary<Vector2Int,List<Vector2>>();
            var instances = new List<TreeInstance>();
            const float hashCell = 12f;
            var open = new (Vector2 center, Vector2 radii)[]
            {
                (Flat(route.PointAt(16)) + new Vector2(3,-5), new Vector2(26,25)),
                (Flat(route.PointAt(152)) + new Vector2(18,4), new Vector2(32,25)),
                (Flat(route.PointAt(276)) + new Vector2(-19,-2), new Vector2(42,27)),
                (Flat(route.PointAt(451)) + new Vector2(22,6), new Vector2(33,24)),
                (Flat(route.PointAt(613)) + new Vector2(-21,-9), new Vector2(23,35)),
                (Flat(route.PointAt(698)), new Vector2(24,27))
            };
            for (int attempt = 0; attempt < 26000 && instances.Count < 1270; attempt++)
            {
                var point = new Vector2(origin.x + Range(7, data.size.x - 7), origin.z + Range(7, data.size.z - 7));
                bool nearRoad = layout.Project(point, out float s, out float lateral);
                if (nearRoad && (s < 4f || s > route.Length - 3f || Mathf.Abs(lateral) < AfterRainLayout.HalfWidth(s) + 3.3f)) continue;
                if (group.Cast<Transform>().Any(stem => (Flat(stem.position) - point).sqrMagnitude < 17f)) continue;
                float stand = Mathf.PerlinNoise(point.x * .019f + 38f, point.y * .019f + 57f);
                float detail = Mathf.PerlinNoise(point.x * .043f + 13f, point.y * .043f + 11f);
                float density = Mathf.SmoothStep(.10f,.96f,Mathf.InverseLerp(.26f,.73f,.78f * stand + .22f * detail));
                foreach (var clearing in open)
                {
                    float safe = ((point - clearing.center) / clearing.radii).magnitude;
                    density *= Mathf.Lerp(.035f, 1f, Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.72f,1.22f,safe)));
                }
                if (random.NextDouble() > density) continue;

                float x = (point.x - origin.x) / data.size.x, z = (point.y - origin.z) / data.size.z;
                if (data.GetSteepness(x,z) > 31f) continue;
                float spacing = Mathf.Lerp(16.4f, 6.9f, density) * Range(.81f, 1.21f);
                var cell = new Vector2Int(Mathf.FloorToInt(point.x / hashCell), Mathf.FloorToInt(point.y / hashCell));
                if (!Reserve(cell, point, spacing)) continue;
                float stature = Range(.72f, 1.43f);
                byte tint = (byte)random.Next(223, 255);
                instances.Add(new TreeInstance
                {
                    position = new Vector3(x, 0f, z), prototypeIndex = PickType(), rotation = Range(0, 2 * Mathf.PI),
                    widthScale = stature * Range(.86f, 1.16f), heightScale = stature * Range(.90f, 1.11f),
                    color = new Color32(tint, 255, (byte)Mathf.Min(255,tint+9), 255), lightmapColor = Color.white
                });
            }

            Undo.RegisterCompleteObjectUndo(new Object[] { terrain, data }, "Paint instanced After Rain trees");
            data.treePrototypes = types.Select(prefab => new TreePrototype { prefab = prefab }).ToArray();
            data.SetTreeInstances(instances.ToArray(), true);
            terrain.treeDistance = 235f;
            terrain.treeBillboardDistance = 42f;
            terrain.treeMaximumFullLODCount = 90;
            terrain.Flush();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            EditorSceneManager.SaveScene(terrain.gameObject.scene);
            return $"{instances.Count} Terrain trees, {group.childCount} explicit roadside trunks; gate free spans {string.Join(", ", setbacks.Select(v => v.ToString("F2")))} m";

            float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
            int PickType() { float v = Range(0,1); return v < .46f ? 0 : v < .79f ? 1 : 2; }
            float PlaceNear(float station, int side, float extra, float size)
            {
                var tree = (GameObject)PrefabUtility.InstantiatePrefab(types[PickType()], terrain.gameObject.scene);
                tree.transform.SetParent(group, false);
                tree.name = $"Trunk at {station:000.0} m {(side < 0 ? "left" : "right")}";
                tree.transform.localScale = new Vector3(size, size * Range(.90f,1.18f), size);
                var collider = tree.GetComponent<CapsuleCollider>();
                float radius = collider.radius * size;
                Vector3 horizontal = route.PointAt(station + 1f) - route.PointAt(station - 1f);
                Vector3 right = Vector3.Cross(Vector3.up, horizontal).normalized;
                float setback = AfterRainLayout.HalfWidth(station) + extra + radius;
                Vector3 position = route.PointAt(station) + right * (side * setback);
                position.y = origin.y + terrain.SampleHeight(position) - .06f;
                tree.transform.SetPositionAndRotation(position, Quaternion.Euler(0, Range(0,360), 0));
                return setback - radius;
            }

            bool Reserve(Vector2Int cell, Vector2 p, float separation)
            {
                for (int z=-2;z<=2;z++) for (int x=-2;x<=2;x++)
                    if (occupied.TryGetValue(cell+new Vector2Int(x,z), out var list) &&
                        list.Any(v => (v-p).sqrMagnitude < separation*separation)) return false;
                if (!occupied.TryGetValue(cell, out var bucket)) occupied.Add(cell, bucket = new List<Vector2>());
                bucket.Add(p);
                return true;
            }
        }

        private static GameObject PrepareTree(string species)
        {
            string path = Folder + "/" + species + " - After Rain.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Sources + species + ".prefab");
            if (source == null) throw new InvalidOperationException("Missing tree prefab " + species);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            try
            {
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                var trunk = instance.GetComponent<BoxCollider>();
                if (trunk == null) throw new InvalidOperationException("No tree trunk dimensions for " + species);
                var capsule = instance.AddComponent<CapsuleCollider>();
                capsule.center = trunk.center;
                capsule.radius = Mathf.Max(.14f, Mathf.Min(trunk.size.x,trunk.size.z) * .5f);
                capsule.height = Mathf.Max(trunk.size.y,capsule.radius*2f);
                Object.DestroyImmediate(trunk);
                var lod = instance.GetComponent<LODGroup>();
                var levels = lod.GetLODs();
                levels[0].screenRelativeTransitionHeight = .14f;
                levels[^1].screenRelativeTransitionHeight = .023f;
                foreach (var entry in levels[^1].renderers) entry.shadowCastingMode = ShadowCastingMode.Off;
                lod.SetLODs(levels);
                foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(material =>
                        AssetDatabase.LoadAssetAtPath<Material>(Materials + material.name + " instanced.mat") ?? material).ToArray();
                return PrefabUtility.SaveAsPrefabAsset(instance,path);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        private static Vector2 Flat(Vector3 point) => new(point.x,point.z);
    }
}
