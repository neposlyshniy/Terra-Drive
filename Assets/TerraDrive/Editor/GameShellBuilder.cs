using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TerraDrive.Editor
{
    public static class GameShellBuilder
    {
        private const string Content = "Assets/TerraDrive/Game/Content";



        public static string Install()
        {
            var forest = SceneManager.GetActiveScene();
            if (forest.path != "Assets/Scenes/Level01_ForestValley.unity" || forest.isDirty || EditorApplication.isPlaying)
                throw new InvalidOperationException("Open saved Forest Valley outside Play Mode.");
            if (Object.FindFirstObjectByType<GameFlow>() != null) throw new InvalidOperationException("Game shell already installed.");
            if (!AssetDatabase.IsValidFolder(Content)) AssetDatabase.CreateFolder("Assets/TerraDrive/Game", "Content");


            var catalog = ScriptableObject.CreateInstance<LevelCatalog>();
            catalog.levels = new[]
            {
                new LevelCatalog.Level { id = "forest-valley", title = "Лесная долина", description = "Ознакомительная трасса по лесной местности с грязью и лужами", scenePath = forest.path },
                new LevelCatalog.Level { id = "mountain-pass", title = "Горный перевал", description = "Сложный маршрут с подъёмами, спусками и каменистыми участками" },
                new LevelCatalog.Level { id = "route-three", title = "Третий маршрут", description = "Сложное бездорожье в экстремальных условиях" }
            };
            AssetDatabase.CreateAsset(catalog, Content + "/TerraDrive Levels.asset");
            var bindings = ScriptableObject.CreateInstance<MenuButtonBindings>();
            AssetDatabase.CreateAsset(bindings, Content + "/MOZA Menu Buttons.asset");
            var panelPrefab = CreatePanel();
            var car = Object.FindFirstObjectByType<BasicCarController>();
            var xr = Object.FindFirstObjectByType<VehicleXRMode>();
            var moza = Object.FindFirstObjectByType<MozaDrivingInput>();
            var route = Object.FindFirstObjectByType<ForestRoute>();
            if (car == null || xr == null || moza == null || route == null) throw new InvalidOperationException("Vehicle/XR references missing.");
            var root = new GameObject("Terra Drive - Game Flow");
            var gate = root.AddComponent<VehicleMenuStop>();
            gate.vehicle = car; gate.input = car.GetComponent<VehicleInput>();
            var flow = AttachFlow(root, false, xr, moza, catalog, bindings, panelPrefab);
            flow.vehicleStop = gate;
            var finish = new GameObject("Forest Valley - finish zone");
            finish.transform.SetParent(root.transform, false);
            float station = route.Length - 55f;
            Vector3 tangent = route.PointAt(station + 3f) - route.PointAt(station - 3f);
            tangent.y = 0;
            finish.transform.SetPositionAndRotation(route.PointAt(station) + Vector3.up * 1.5f, Quaternion.LookRotation(tangent));
            var trigger = finish.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(11f, 5f, 2.8f);
            var completion = finish.AddComponent<RouteFinish>();
            completion.vehicle = car; completion.route = route; completion.flow = flow;
            EditorSceneManager.MarkSceneDirty(forest);
            EditorSceneManager.SaveScene(forest);

            Scene menu = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(menu);
            BuildMenuWorld(car);
            var eye = new GameObject("Menu viewpoint - fixed");
            eye.transform.position = new Vector3(0f, 1.60f, -3.8f);
            var cameraObject = new GameObject("Menu desktop camera");
            cameraObject.transform.SetPositionAndRotation(eye.transform.position, eye.transform.rotation);
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 68f; camera.nearClipPlane = .08f; camera.farClipPlane = 150f;
            camera.tag = "MainCamera";
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<UniversalAdditionalCameraData>();
            var rig = Object.Instantiate(xr.gameObject);
            rig.name = "Menu XR - shared VehicleXRMode";
            foreach (var c in rig.GetComponentsInChildren<MonoBehaviour>(true))
                if (c is DriverSeatAdjustment || c is MozaSeatButtons || c is DriverSteeringGripTargets) Object.DestroyImmediate(c);
            foreach (var ui in rig.GetComponentsInChildren<Canvas>(true)) Object.DestroyImmediate(ui.gameObject);
            var menuXr = rig.GetComponent<VehicleXRMode>();
            menuXr.desktopCamera = camera;
            menuXr.desktopCameraFollow = null;
            menuXr.seatAnchor.seat = eye.transform;
            menuXr.showDesktopHelp = false;
            menuXr.seatAnchor.FollowSeat();
            var menuRoot = new GameObject("Terra Drive - Game Flow");
            var inputHost = new GameObject("Menu input - existing MOZA adapter");
            var input = inputHost.AddComponent<VehicleInput>();
            var source = inputHost.AddComponent<MozaDrivingInput>();
            source.vehicleInput = input;
            source.Mode = DrivingInputMode.Keyboard;
            var menuFlow = AttachFlow(menuRoot, true, menuXr, source, catalog, bindings, panelPrefab);
            menuFlow.panel.transform.SetPositionAndRotation(new Vector3(-.83f, 1.65f, -1.5f), Quaternion.identity);
            menuFlow.panel.ConfigureScene(true, camera.transform);
            menuFlow.ShowMain();
            EditorSceneManager.SaveScene(menu, catalog.mainMenuScene);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(catalog.mainMenuScene, true),
                new EditorBuildSettingsScene(forest.path, true)
            }.Concat(EditorBuildSettings.scenes.Where(s => s.path != catalog.mainMenuScene && s.path != forest.path)).ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.CloseScene(menu, true);
            SceneManager.SetActiveScene(forest);
            return "Created MainMenu, shared world-space UI prefab, catalog, saved input bindings and Forest Valley finish/flow.";
        }

        private static GameFlow AttachFlow(GameObject root, bool isMenu, VehicleXRMode xr, MozaDrivingInput source,
            LevelCatalog catalog, MenuButtonBindings bindings, GameObject prefab)
        {
            var flow = root.AddComponent<GameFlow>();
            flow.mainMenu = isMenu; flow.catalog = catalog; flow.view = xr;
            var panel = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            panel.transform.SetParent(root.transform, false);
            flow.panel = panel.GetComponent<MenuPanel>();
            flow.panel.Hide();
            flow.menuInput = root.AddComponent<MenuInput>();
            flow.menuInput.source = source; flow.menuInput.defaults = bindings;
            flow.transfer = root.AddComponent<SceneTransfer>();
            return flow;
        }

        private static GameObject CreatePanel() => GameShellVisuals.BuildPrefab();

        private static void BuildMenuWorld(BasicCarController source)
        {
            var data = new TerrainData { name = "Menu woodland clearing", heightmapResolution = 129 };
            data.size = new Vector3(96, 18, 96);
            var h = new float[129, 129];
            for (int z = 0; z < 129; z++)
            for (int x = 0; x < 129; x++)
            {
                float px = x * 96f / 128f - 48f, pz = z * 96f / 128f - 30f;
                float hills = 1.3f + 4.2f * Mathf.PerlinNoise(px * .037f + 20f, pz * .034f + 47f)
                    + 2.5f * Mathf.Sin(px * .045f + pz * .052f);
                float clearing = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(7f, 22f, new Vector2(px - 1.5f, pz).magnitude));
                h[z, x] = Mathf.Lerp(.13f, Mathf.Max(.2f, hills), clearing) / 18f;
            }
            data.SetHeights(0, 0, h);
            data.terrainLayers = new[] { "Grass", "ForestLitter", "DryEarth", "Rock" }
                .Select(n => AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/TerraDrive/ForestValley/Linear/Terrain/" + n + ".terrainlayer")).ToArray();
            data.alphamapResolution = 128;
            var splat = new float[128, 128, 4];
            for (int z = 0; z < 128; z++)
            for (int x = 0; x < 128; x++)
            {
                float px = x * 96f / 127f - 48f, pz = z * 96f / 127f - 30f;
                float dirt = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4.5f, 11f, new Vector2(px - 2, pz).magnitude))) * .84f;
                float grass = (1f - dirt) * .72f;
                splat[z, x, 0] = grass; splat[z, x, 1] = 1f - dirt - grass; splat[z, x, 2] = dirt;
            }
            data.SetAlphamaps(0, 0, splat);
            AssetDatabase.CreateAsset(data, Content + "/Menu Clearing Terrain.asset");
            var ground = Terrain.CreateTerrainGameObject(data);
            ground.name = "Menu woodland - 96m";
            ground.transform.position = new Vector3(-48f, 0, -30f);
            var terrain = ground.GetComponent<Terrain>();
            terrain.materialTemplate = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Materials/ForestTerrain.mat");
            terrain.drawInstanced = true; terrain.heightmapPixelError = 6;
            Object.DestroyImmediate(ground.GetComponent<TerrainCollider>());
            var environment = new GameObject("Menu forest and hills").transform;
            var random = new System.Random(417);
            for (int i = 0; i < 54; i++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float radius = 17f + (float)random.NextDouble() * 23f;
                float x = Mathf.Cos(angle) * radius, z = Mathf.Sin(angle) * radius + 8f;
                string species = i % 5 == 0 ? "SawtoothOak" : i % 3 == 0 ? "JapaneseCedar" : "Pine";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/" + species + ".prefab");
                var tree = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                tree.transform.SetParent(environment, false);
                tree.transform.position = new Vector3(x, terrain.SampleHeight(new Vector3(x, 0, z)), z);
                tree.transform.rotation = Quaternion.Euler(0, (float)random.NextDouble() * 360f, 0);
                var renderers = tree.GetComponentsInChildren<Renderer>();
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers)
                {
                    bounds.Encapsulate(renderer.bounds);
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(m =>
                        AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Linear/Materials/" + m.name + ".mat") ?? m).ToArray();
                }
                tree.transform.localScale *= (8.5f + (float)random.NextDouble() * 5f) / Mathf.Max(.1f, bounds.size.y);
                foreach (var collider in tree.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
            }
            for (int i = 0; i < 9; i++)
            {
                var rock = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_" + (i % 2 == 0 ? "B" : "C") + ".prefab"));
                rock.transform.SetParent(environment, false);
                float x = i < 4 ? -9f - i * 2.4f : 9f + i * 1.2f, z = 5f + i * 2.1f;
                rock.transform.position = new Vector3(x, terrain.SampleHeight(new Vector3(x, 0, z)) - .2f, z);
                rock.transform.localScale *= .8f + (float)random.NextDouble() * .8f;
                foreach (var collider in rock.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
                foreach (var renderer in rock.GetComponentsInChildren<Renderer>())
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(m =>
                        AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Linear/Materials/" + m.name + ".mat") ?? m).ToArray();
            }
            var showcase = new GameObject("Showcase buggy - visual model only");
            showcase.transform.SetPositionAndRotation(new Vector3(3.1f, .13f, 1.2f), Quaternion.Euler(0, -133f, 0));
            Object.Instantiate(source.transform.Find("Buggy").gameObject, showcase.transform, false);
            foreach (var script in showcase.GetComponentsInChildren<MonoBehaviour>()) Object.DestroyImmediate(script);
            foreach (var collider in showcase.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
            var sunlight = new GameObject("Menu late afternoon sun").AddComponent<Light>();
            sunlight.type = LightType.Directional;
            sunlight.transform.rotation = Quaternion.Euler(36f, -35f, 0f);
            sunlight.color = new Color(1f, .89f, .73f); sunlight.intensity = 1.5f;
            sunlight.shadows = LightShadows.Soft;
            RenderSettings.sun = sunlight;
            RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Materials/ForestSky.mat");
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.56f, .65f, .68f);
            RenderSettings.ambientEquatorColor = new Color(.38f, .43f, .35f);
            RenderSettings.ambientGroundColor = new Color(.22f, .23f, .17f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogColor = new Color(.58f, .64f, .60f); RenderSettings.fogDensity = .0048f;
        }
    }
}
