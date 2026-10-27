using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Editor
{
    public static class Level01MountainRunBuilder
    {
        private const string ScenePath = "Assets/Scenes/Level01_MountainRun.unity";
        private const string TerrainPath = "Assets/Hill Rock Mountain Terrain/Prefab/mountain_terrain_02.prefab";
        private const string RockPath = "Assets/Hill Rock Mountain Terrain/Prefab/rock_set_01.prefab";
        private const string TreePath = "Assets/Hill Rock Mountain Terrain/Prefab/tree_02.prefab";
        private const string BuggyPath = "Assets/Apocalyptic Off Road Buggy/soure/Buggy.fbx";

        [MenuItem("Tools/Terra Drive/Build Level 01 - Mountain Run")]
        public static void Build()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Level01_MountainRun";

            Transform levelRoot = new GameObject("LEVEL 01 - MOUNTAIN RUN").transform;
            Material roadMaterial = CreateMaterial("Level01 Dirt Road", new Color(0.20f, 0.115f, 0.055f));
            Material markerMaterial = CreateMaterial("Level01 Route Marker", new Color(1f, 0.3f, 0.035f), 2.5f);
            Material finishMaterial = CreateMaterial("Level01 Finish Beacon", new Color(0.08f, 0.85f, 1f), 3.5f);
            Material campMaterial = CreateMaterial("Level01 Camp Metal", new Color(0.16f, 0.18f, 0.2f));

            GameObject terrain = InstantiateRequired(TerrainPath, "Mountain Terrain", levelRoot);
            terrain.transform.position = Vector3.zero;
            Physics.SyncTransforms();

            Bounds terrainBounds = GetBounds(terrain);
            Vector3[] route = CreateRoute(terrainBounds);
            for (int index = 0; index < route.Length; index++)
            {
                route[index] = Ground(route[index], terrainBounds.max.y + 300f) + Vector3.up * 0.18f;
            }

            CreateLighting(levelRoot);
            CreateCourse(route, roadMaterial, markerMaterial, levelRoot);
            CreateStartCamp(route[0], roadMaterial, campMaterial, markerMaterial, levelRoot);
            CreateFinish(route[route.Length - 1], finishMaterial, levelRoot);
            CreateScenery(route, terrainBounds, levelRoot);
            CreatePlayerSpawn(route[0], levelRoot);
            CreateCamera(route[0], route[1], levelRoot);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log($"Terra Drive: Level 01 created at {ScenePath}");
        }

        private static Vector3[] CreateRoute(Bounds bounds)
        {
            float centerX = bounds.center.x;
            float centerZ = bounds.center.z;
            float width = bounds.size.x;
            float length = bounds.size.z;
            return new[]
            {
                new Vector3(centerX - width * 0.18f, 0f, centerZ - length * 0.38f),
                new Vector3(centerX + width * 0.06f, 0f, centerZ - length * 0.26f),
                new Vector3(centerX - width * 0.13f, 0f, centerZ - length * 0.10f),
                new Vector3(centerX + width * 0.14f, 0f, centerZ + length * 0.05f),
                new Vector3(centerX - width * 0.04f, 0f, centerZ + length * 0.20f),
                new Vector3(centerX + width * 0.18f, 0f, centerZ + length * 0.36f)
            };
        }

        private static void CreateCourse(IReadOnlyList<Vector3> route, Material roadMaterial, Material markerMaterial, Transform parent)
        {
            Transform course = new GameObject("Route - Canyon Sprint").transform;
            course.SetParent(parent);
            for (int index = 0; index < route.Count - 1; index++)
            {
                CreateRoadSegment(route[index], route[index + 1], roadMaterial, course);
            }

            for (int index = 1; index < route.Count - 1; index++)
            {
                CreateGate($"Checkpoint {index:00}", route[index], route[index - 1], route[index + 1], markerMaterial, course);
            }
        }

        private static void CreateRoadSegment(Vector3 start, Vector3 end, Material material, Transform parent)
        {
            Vector3 direction = end - start;
            float length = direction.magnitude;
            GameObject road = GameObject.CreatePrimitive(PrimitiveType.Cube);
            road.name = "Driveable Route";
            road.transform.SetParent(parent);
            road.transform.position = (start + end) * 0.5f - Vector3.up * 0.12f;
            road.transform.rotation = Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.z).normalized, Vector3.up);
            road.transform.localScale = new Vector3(7f, 0.24f, length + 3f);
            road.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static void CreateGate(string name, Vector3 point, Vector3 previous, Vector3 next, Material material, Transform parent)
        {
            Vector3 direction = (next - previous).normalized;
            Quaternion rotation = Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.z).normalized, Vector3.up);
            Transform gate = new GameObject(name).transform;
            gate.SetParent(parent);
            gate.position = point;
            gate.rotation = rotation;

            CreatePrimitive(PrimitiveType.Cylinder, "Marker Left", gate, new Vector3(-4.1f, 2f, 0f), new Vector3(0.28f, 2f, 0.28f), material);
            CreatePrimitive(PrimitiveType.Cylinder, "Marker Right", gate, new Vector3(4.1f, 2f, 0f), new Vector3(0.28f, 2f, 0.28f), material);
            CreatePrimitive(PrimitiveType.Cube, "Marker Header", gate, new Vector3(0f, 4.05f, 0f), new Vector3(8.7f, 0.25f, 0.28f), material);
        }

        private static void CreateStartCamp(Vector3 position, Material roadMaterial, Material campMaterial, Material markerMaterial, Transform parent)
        {
            Transform camp = new GameObject("Start Camp - Dust Station").transform;
            camp.SetParent(parent);
            camp.position = position;
            CreatePrimitive(PrimitiveType.Cube, "Start Pad", camp, new Vector3(0f, -0.22f, -7f), new Vector3(15f, 0.32f, 12f), roadMaterial);
            CreatePrimitive(PrimitiveType.Cube, "Supply Container A", camp, new Vector3(-7f, 1f, -7f), new Vector3(2.2f, 2f, 5f), campMaterial);
            CreatePrimitive(PrimitiveType.Cube, "Supply Container B", camp, new Vector3(7f, 0.75f, -5f), new Vector3(3.5f, 1.5f, 2.5f), campMaterial);
            CreatePrimitive(PrimitiveType.Cylinder, "Start Beacon", camp, new Vector3(0f, 2f, -10f), new Vector3(0.35f, 2f, 0.35f), markerMaterial);
            CreateGate("START - MOUNTAIN RUN", new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 1f), markerMaterial, camp);
        }

        private static void CreateFinish(Vector3 position, Material material, Transform parent)
        {
            Transform finish = new GameObject("Finish - Signal Beacon").transform;
            finish.SetParent(parent);
            finish.position = position;
            CreatePrimitive(PrimitiveType.Cylinder, "Beacon Base", finish, new Vector3(0f, 0.75f, 0f), new Vector3(2f, 0.75f, 2f), material);
            CreatePrimitive(PrimitiveType.Cylinder, "Beacon Tower", finish, new Vector3(0f, 6f, 0f), new Vector3(0.38f, 5f, 0.38f), material);
            CreatePrimitive(PrimitiveType.Sphere, "Beacon Light", finish, new Vector3(0f, 11.5f, 0f), Vector3.one * 1.2f, material);
        }

        private static void CreateScenery(IReadOnlyList<Vector3> route, Bounds terrainBounds, Transform parent)
        {
            GameObject rockPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RockPath);
            GameObject treePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TreePath);
            Transform scenery = new GameObject("Set Dressing").transform;
            scenery.SetParent(parent);

            for (int index = 0; index < route.Count; index++)
            {
                Vector3 side = Vector3.Cross(Vector3.up, (route[Mathf.Min(index + 1, route.Count - 1)] - route[Mathf.Max(index - 1, 0)]).normalized);
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    Vector3 rockPosition = Ground(route[index] + side * direction * 10f, terrainBounds.max.y + 300f);
                    InstantiateDecor(rockPrefab, $"Rock {index}-{direction}", rockPosition, 0.75f + index * 0.08f, scenery);
                    Vector3 treePosition = Ground(route[index] + side * direction * 18f + Vector3.forward * (index % 2 == 0 ? 5f : -5f), terrainBounds.max.y + 300f);
                    InstantiateDecor(treePrefab, $"Tree {index}-{direction}", treePosition, 0.75f, scenery);
                }
            }
        }

        private static void CreatePlayerSpawn(Vector3 start, Transform parent)
        {
            Transform spawn = new GameObject("Player Vehicle Spawn").transform;
            spawn.SetParent(parent);
            spawn.position = start + new Vector3(0f, 1f, -4f);
            spawn.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

            GameObject buggy = AssetDatabase.LoadAssetAtPath<GameObject>(BuggyPath);
            if (buggy != null)
            {
                GameObject preview = (GameObject)PrefabUtility.InstantiatePrefab(buggy, spawn);
                preview.name = "Buggy Visual Preview - replace with Buggy_Vehicle prefab";
                preview.transform.localPosition = Vector3.zero;
                preview.transform.localRotation = Quaternion.identity;
            }
        }

        private static void CreateCamera(Vector3 start, Vector3 next, Transform parent)
        {
            Vector3 direction = (next - start).normalized;
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(parent);
            cameraObject.transform.position = start - direction * 18f + Vector3.up * 9f;
            cameraObject.transform.LookAt(start + direction * 15f + Vector3.up * 1.5f);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 65f;
            cameraObject.AddComponent<AudioListener>();
        }

        private static void CreateLighting(Transform parent)
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.28f, 0.36f, 0.46f);
            RenderSettings.ambientEquatorColor = new Color(0.35f, 0.23f, 0.16f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.06f, 0.05f);
            RenderSettings.fog = true;
            RenderSettings.fogColor = new Color(0.42f, 0.33f, 0.26f);
            RenderSettings.fogDensity = 0.0035f;

            GameObject sun = new GameObject("Sunset Directional Light");
            sun.transform.SetParent(parent);
            sun.transform.rotation = Quaternion.Euler(38f, -32f, 0f);
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.35f;
            light.color = new Color(1f, 0.72f, 0.48f);
            light.shadows = LightShadows.Soft;
        }

        private static GameObject InstantiateRequired(string assetPath, string name, Transform parent)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                throw new System.InvalidOperationException($"Terra Drive: missing asset {assetPath}");
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(parent);
            return instance;
        }

        private static void InstantiateDecor(GameObject prefab, string name, Vector3 position, float scale, Transform parent)
        {
            if (prefab == null)
            {
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(parent);
            instance.transform.position = position;
            instance.transform.rotation = Quaternion.Euler(0f, (position.x * 17f + position.z * 11f) % 360f, 0f);
            instance.transform.localScale = Vector3.one * scale;
        }

        private static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 localScale, Material material)
        {
            GameObject primitive = GameObject.CreatePrimitive(type);
            primitive.name = name;
            primitive.transform.SetParent(parent, false);
            primitive.transform.localPosition = localPosition;
            primitive.transform.localScale = localScale;
            primitive.GetComponent<Renderer>().sharedMaterial = material;
            return primitive;
        }

        private static Material CreateMaterial(string name, Color color, float emission = 0f)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material material = new Material(shader) { name = name, color = color };
            if (emission > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emission);
            }

            return material;
        }

        private static Bounds GetBounds(GameObject gameObject)
        {
            Renderer[] renderers = gameObject.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                throw new System.InvalidOperationException("Terra Drive: terrain has no renderer.");
            }

            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }

            return bounds;
        }

        private static Vector3 Ground(Vector3 point, float rayStart)
        {
            Vector3 origin = new Vector3(point.x, rayStart, point.z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, rayStart * 2f))
            {
                return hit.point;
            }

            return new Vector3(point.x, 0f, point.z);
        }

        private static void AddToBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int index = 0; index < scenes.Count; index++)
            {
                if (scenes[index].path == ScenePath)
                {
                    scenes[index].enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                    return;
                }
            }

            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
