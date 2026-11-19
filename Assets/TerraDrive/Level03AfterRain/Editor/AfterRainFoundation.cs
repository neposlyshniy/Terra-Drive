using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using TerraDrive.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainFoundation
    {
        public const string ScenePath = "Assets/Scenes/Level03_AfterRain.unity";
        private const string TerrainPath = "Assets/TerraDrive/Level03AfterRain/After Rain Terrain.asset";
        private const string VehicleSource = "Assets/Scenes/Level02_MountainPass.unity";
        private const string BaseLayers = "Assets/TerraDrive/ForestValley/Linear/Terrain/";
        private static readonly Vector3 TerrainOrigin = new(-192f, 0f, -64f);
        private static readonly Vector3 TerrainSize = new(384f, 64f, 640f);

        [MenuItem("Terra Drive/Level03/Create After Rain foundation")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                AssetDatabase.LoadMainAssetAtPath(ScenePath) || AssetDatabase.LoadMainAssetAtPath(TerrainPath))
                throw new InvalidOperationException("The foundation can only be created once, outside Play Mode.");

            var openScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
            if (openScenes.Any(scene => scene.isDirty))
                throw new InvalidOperationException("Save the open scenes before creating After Rain.");

            Scene source = SceneManager.GetSceneByPath(VehicleSource);
            bool closeSource = !source.isLoaded;
            if (closeSource) source = EditorSceneManager.OpenScene(VehicleSource, OpenSceneMode.Additive);
            var target = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(target);
            try
            {
                var layout = new AfterRainLayout(TerrainOrigin, TerrainSize);
                var terrain = CreateTerrain(layout);
                var route = CreateRoute(layout, terrain);
                CopyDrivingSystems(source, target, route, terrain.GetComponent<TerrainCollider>());
                CreateDaylight();
                if (!EditorSceneManager.SaveScene(target, ScenePath))
                    throw new InvalidOperationException("Could not save the After Rain scene.");
            }
            finally
            {
                if (closeSource) EditorSceneManager.CloseScene(source, true);
            }
        }

        private static Terrain CreateTerrain(AfterRainLayout layout)
        {
            var layers = new[] { "Grass", "ForestLitter", "DryEarth" }
                .Select(name => AssetDatabase.LoadAssetAtPath<TerrainLayer>(BaseLayers + name + ".terrainlayer"))
                .ToArray();
            var material = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/TerraDrive/Level02MountainPass/Materials/Mountain Terrain.mat");
            if (layers.Any(layer => layer == null) || material == null)
                throw new InvalidOperationException("The existing terrain materials are missing.");

            var data = new TerrainData
            {
                name = "After Rain Terrain", heightmapResolution = 2049, alphamapResolution = 1024,
                baseMapResolution = 1024, size = TerrainSize, terrainLayers = layers
            };
            int heightSize = data.heightmapResolution;
            var heights = new float[heightSize, heightSize];
            for (int z = 0; z < heightSize; z++)
            for (int x = 0; x < heightSize; x++)
            {
                Vector2 position = WorldPoint(x, z, heightSize - 1);
                heights[z, x] = layout.Height(position) / TerrainSize.y;
            }
            data.SetHeights(0, 0, heights);
            AssetDatabase.CreateAsset(data, TerrainPath);

            var ground = Terrain.CreateTerrainGameObject(data);
            ground.name = "Terrain - continuous road and shoulders";
            ground.transform.position = TerrainOrigin;
            var terrain = ground.GetComponent<Terrain>();
            terrain.materialTemplate = material;
            terrain.heightmapPixelError = 4f;
            terrain.basemapDistance = 180f;
            PaintTerrain(terrain, layout);
            return terrain;
        }

        internal static void PaintTerrain(Terrain terrain, AfterRainLayout layout)
        {
            var data = terrain.terrainData;
            int resolution = data.alphamapResolution;
            var paint = new float[resolution, resolution, data.terrainLayers.Length];
            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                Vector2 position = WorldPoint(x + .5f, z + .5f, resolution);
                Vector3 weights = layout.Paint(position);
                paint[z, x, 0] = weights.x;
                paint[z, x, 1] = weights.y;
                paint[z, x, 2] = weights.z;
            }
            data.SetAlphamaps(0, 0, paint);
            data.SetBaseMapDirty();
            terrain.Flush();
            // Save the control textures as part of the already persistent TerrainData asset.
            foreach (var control in data.alphamapTextures) EditorUtility.SetDirty(control);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
        }

        private static Vector2 WorldPoint(float x, float z, int resolution) => new(
            TerrainOrigin.x + x * TerrainSize.x / resolution,
            TerrainOrigin.z + z * TerrainSize.z / resolution);

        private static ForestRoute CreateRoute(AfterRainLayout layout, Terrain terrain)
        {
            const int intervals = 1400;
            var route = new GameObject("After Rain - route geometry").AddComponent<ForestRoute>();
            route.points = new Vector3[intervals + 1];
            route.distances = new float[intervals + 1];
            route.halfWidths = new float[intervals + 1];
            route.leftLimits = new float[intervals + 1];
            route.rightLimits = new float[intervals + 1];
            route.designMaxGrade = 10f;
            route.inspectionStations = new[] { 0f, 93f, 160f, 220f, 278f, 326f, 397f, 468f, 518f, 568f, 634f, 700f };

            for (int i = 0; i <= intervals; i++)
            {
                float station = i * AfterRainLayout.Length / intervals;
                Vector3 point = layout.Center(station);
                point.y = terrain.SampleHeight(point);
                route.points[i] = point;
                if (i > 0) route.distances[i] = route.distances[i - 1] + Vector3.Distance(route.points[i - 1], point);
                float halfWidth = AfterRainLayout.HalfWidth(station);
                route.halfWidths[i] = route.leftLimits[i] = route.rightLimits[i] = halfWidth;
            }

            AddLocator(route, "Start", 0f);
            foreach (float station in AfterRainLayout.TreeGateStations)
                AddLocator(route, $"Future tree gap - {station:0} m", station);
            AddLocator(route, "End of measured road", route.Length);
            return route;
        }

        private static void AddLocator(ForestRoute route, string name, float distance)
        {
            var locator = new GameObject(name).transform;
            locator.SetParent(route.transform);
            float first = Mathf.Min(distance, route.Length - 1f);
            locator.SetPositionAndRotation(route.PointAt(distance),
                Quaternion.LookRotation(route.PointAt(first + 1f) - route.PointAt(first)));
        }

        private static void CopyDrivingSystems(Scene source, Scene target, ForestRoute route, TerrainCollider ground)
        {
            // Duplicating the group as one hierarchy preserves its internal vehicle, camera and menu references.
            var original = source.GetRootGameObjects().Single(root => root.name == "ExistingVehicleSystems");
            var systems = Object.Instantiate(original);
            systems.name = original.name;
            SceneManager.MoveGameObjectToScene(systems, target);

            foreach (var finish in systems.GetComponentsInChildren<RouteFinish>(true))
                Object.DestroyImmediate(finish.gameObject);

            var sourceCar = original.GetComponentInChildren<BasicCarController>(true).transform;
            var car = systems.GetComponentInChildren<BasicCarController>(true).transform;
            Physics.SyncTransforms();
            var floor = Physics.RaycastAll(sourceCar.position + Vector3.up * 2f, Vector3.down, 8f,
                    ~0, QueryTriggerInteraction.Ignore)
                .Where(hit => hit.collider.gameObject.scene == source && hit.collider.GetComponentInParent<BasicCarController>() == null)
                .OrderBy(hit => hit.distance).First();
            if (!ground.Raycast(new Ray(route.points[0] + Vector3.up * 2f, Vector3.down), out var start, 4f))
                throw new InvalidOperationException("The road collider is missing at spawn.");

            Vector3 spawn = start.point + Vector3.up * (sourceCar.position.y - floor.point.y);
            Vector3 heading = route.PointAt(4f) - route.points[0];
            heading.y = 0f;
            Quaternion rotation = Quaternion.LookRotation(heading) * Quaternion.Inverse(car.rotation);
            Vector3 pivot = car.position;
            systems.transform.SetPositionAndRotation(spawn + rotation * (systems.transform.position - pivot),
                rotation * systems.transform.rotation);

            foreach (var component in systems.GetComponentsInChildren<Component>(true))
            {
                if (component == null) throw new InvalidOperationException("Missing script in the buggy rig.");
                var property = new SerializedObject(component).GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var referenced = property.objectReferenceValue;
                    var owner = referenced as GameObject ?? (referenced as Component)?.gameObject;
                    if (owner != null && owner.scene.IsValid() && owner.scene != target)
                        throw new InvalidOperationException($"External scene reference on {component.name}.{property.propertyPath}.");
                }
            }
        }

        private static void CreateDaylight()
        {
            var light = new GameObject("Daylight").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            light.shadows = LightShadows.Soft;
            RenderSettings.sun = light;
        }
    }
}
