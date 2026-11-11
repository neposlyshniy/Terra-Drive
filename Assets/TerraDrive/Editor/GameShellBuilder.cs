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
        private static Font font;
        private static Sprite rounded;

        public static string Install()
        {
            var forest = SceneManager.GetActiveScene();
            if (forest.path != "Assets/Scenes/Level01_ForestValley.unity" || forest.isDirty || EditorApplication.isPlaying)
                throw new InvalidOperationException("Open saved Forest Valley outside Play Mode.");
            if (Object.FindFirstObjectByType<GameFlow>() != null) throw new InvalidOperationException("Game shell already installed.");
            if (!AssetDatabase.IsValidFolder(Content)) AssetDatabase.CreateFolder("Assets/TerraDrive/Game", "Content");
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            rounded = MakeRounded();
            var catalog = ScriptableObject.CreateInstance<LevelCatalog>();
            catalog.levels = new[]
            {
                new LevelCatalog.Level { id = "forest-valley", title = "Лесная долина", description = "Лесная грунтовка, подъёмы и неглубокие лужи.", scenePath = forest.path },
                new LevelCatalog.Level { id = "mountain-pass", title = "Горный перевал", description = "Каменистые склоны и выбор траектории." },
                new LevelCatalog.Level { id = "route-three", title = "Маршрут 3", description = "Следующее испытание. Название уточняется." }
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
            float station = route.Length - 3f;
            Vector3 tangent = route.PointAt(route.Length) - route.PointAt(route.Length - 6f);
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
            menuFlow.panel.group.alpha = 1f;
            menuFlow.panel.heading.text = "TERRA DRIVE";
            menuFlow.panel.eyebrow.text = "OFF-ROAD • VR EXPERIENCE";
            menuFlow.panel.introduction.text = "Выберите маршрут. Почувствуйте дорогу.";
            menuFlow.panel.footer.text = "↑ ↓ — выбор     Enter — подтвердить     Esc — назад";
            for (int i = 0; i < menuFlow.panel.rows.Length; i++)
            {
                var row = menuFlow.panel.rows[i];
                row.transform.gameObject.SetActive(i < 3);
                if (i >= 3) continue;
                row.transform.anchoredPosition = new Vector2(0f, -i * 116f);
                row.transform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 104f);
                row.title.text = new[] { "Начать игру", "Настройки", "Выход" }[i];
                row.caption.text = new[] { "Лесные маршруты и новые испытания", "Звук, управление и размещение меню", "Завершить сеанс" }[i];
                row.value.text = (i + 1).ToString("00");
            }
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

        private static GameObject CreatePanel()
        {
            var go = new GameObject("Terra Drive - world menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(1100f, 900f);
            rect.localScale = Vector3.one * .00155f;
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 30;
            var panel = go.AddComponent<MenuPanel>();
            var cockpit = AssetDatabase.LoadAssetAtPath<Material>(Content + "/Cockpit Menu.mat");
            if (cockpit == null)
            {
                cockpit = new Material(Shader.Find("Terra Drive/Cockpit World Menu"));
                AssetDatabase.CreateAsset(cockpit, Content + "/Cockpit Menu.mat");
            }
            panel.cockpitMaterial = cockpit;
            panel.canvas = canvas;
            panel.group = go.GetComponent<CanvasGroup>();
            panel.group.alpha = 0f;
            Box("Panel", rect, new Vector2(0, 0), new Vector2(1100, 900), new Color(.025f, .052f, .041f, .97f));
            Box("Top accent", rect, new Vector2(-445, 415), new Vector2(110, 5), new Color(.70f, .82f, .39f));
            panel.eyebrow = Label("Eyebrow", rect, new Vector2(0, 369), new Vector2(996, 42), 22, new Color(.71f, .81f, .60f));
            panel.heading = Label("Heading", rect, new Vector2(0, 292), new Vector2(996, 104), 65, new Color(.96f, .96f, .89f));
            panel.heading.fontStyle = FontStyle.Bold;
            panel.introduction = Label("Introduction", rect, new Vector2(0, 200), new Vector2(996, 87), 25, new Color(.69f, .76f, .69f));
            var content = new GameObject("Buttons", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(rect, false); content.sizeDelta = new Vector2(996, 1); content.anchoredPosition = new Vector2(0, 96);
            panel.rows = new MenuPanel.Row[8];
            for (int i = 0; i < 8; i++)
            {
                var box = Box("Menu item " + (i + 1), content, new Vector2(0, -i * 74), new Vector2(996, 62), new Color(.095f, .135f, .119f));
                var rowRect = box.rectTransform;
                rowRect.pivot = new Vector2(.5f, 1f);
                var button = box.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = box;
                var marker = Box("Focus", rowRect, new Vector2(-485, -31), new Vector2(5, 43), new Color(.70f, .82f, .39f, 0));
                var title = Label("Title", rowRect, new Vector2(-91, -25), new Vector2(740, 44), 30, Color.white);
                title.fontStyle = FontStyle.Bold;
                var caption = Label("Description", rowRect, new Vector2(-91, -61), new Vector2(740, 33), 20, new Color(.64f, .72f, .65f));
                var value = Label("State", rowRect, new Vector2(380, -30), new Vector2(180, 45), 22, new Color(.72f, .84f, .50f));
                value.alignment = TextAnchor.MiddleRight;
                var progress = Box("Value bar", rowRect, new Vector2(-85, -59), new Vector2(740, 3), new Color(.70f, .82f, .39f));
                progress.type = Image.Type.Filled;
                progress.fillMethod = Image.FillMethod.Horizontal;
                progress.gameObject.SetActive(false);
                panel.rows[i] = new MenuPanel.Row { transform = rowRect, button = button, background = box, marker = marker,
                    title = title, caption = caption, value = value, progress = progress };
                var lockImage = Box("Lock", rowRect, new Vector2(274, -31), new Vector2(28, 28), new Color(.52f, .59f, .51f));
                lockImage.type = Image.Type.Simple;
                lockImage.sprite = MakeLock();
                panel.rows[i].lockIcon = lockImage;
                foreach (var child in rowRect.GetComponentsInChildren<RectTransform>())
                    if (child != rowRect) child.anchorMin = child.anchorMax = new Vector2(.5f, 1f);
            }
            panel.footer = Label("Help", rect, new Vector2(0, -423), new Vector2(996, 48), 17, new Color(.60f, .68f, .60f));
            var saved = PrefabUtility.SaveAsPrefabAsset(go, Content + "/World Menu.prefab");
            Object.DestroyImmediate(go);
            return saved;
        }

        private static Image Box(string name, RectTransform parent, Vector2 position, Vector2 size, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.sizeDelta = size;
            image.rectTransform.anchoredPosition = position;
            image.sprite = rounded;
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
        private static Text Label(string name, RectTransform parent, Vector2 position, Vector2 size, int pointSize, Color color)
        {
            var text = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(parent, false);
            text.rectTransform.sizeDelta = size;
            text.rectTransform.anchoredPosition = position;
            text.font = font; text.fontSize = pointSize; text.color = color;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }
        private static Sprite MakeRounded()
        {
            var tex = new Texture2D(40, 40, TextureFormat.RGBA32, false) { name = "Menu corners" };
            var pixels = new Color32[1600];
            for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++)
            {
                float dx = Mathf.Max(8f - x, Mathf.Max(x - 31f, 0f));
                float dy = Mathf.Max(8f - y, Mathf.Max(y - 31f, 0f));
                pixels[y * 40 + x] = new Color(1, 1, 1, Mathf.Clamp01(8.5f - Mathf.Sqrt(dx * dx + dy * dy)));
            }
            tex.SetPixels32(pixels); tex.Apply();
            AssetDatabase.CreateAsset(tex, Content + "/Menu Corners.asset");
            var sprite = Sprite.Create(tex, new Rect(0, 0, 40, 40), Vector2.one * .5f, 100f, 0, SpriteMeshType.FullRect, Vector4.one * 10f);
            sprite.name = "Menu rounded rectangle";
            AssetDatabase.AddObjectToAsset(sprite, tex);
            return sprite;
        }
        private static Sprite lockSprite;
        private static Sprite MakeLock()
        {
            if (lockSprite != null) return lockSprite;
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "Menu lock" };
            var pixels = new Color32[4096];
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                int dx = x - 32, dy = y - 38;
                bool body = x >= 15 && x <= 49 && y >= 8 && y <= 35;
                bool arc = dx * dx + dy * dy <= 225 && dx * dx + dy * dy >= 100 && y >= 32;
                bool hole = (x - 32) * (x - 32) + (y - 23) * (y - 23) < 10 || x >= 31 && x <= 33 && y >= 16 && y <= 23;
                pixels[y * 64 + x] = new Color(1, 1, 1, (body || arc) && !hole ? 1 : 0);
            }
            tex.SetPixels32(pixels); tex.Apply();
            AssetDatabase.AddObjectToAsset(tex, Content + "/Menu Corners.asset");
            lockSprite = Sprite.Create(tex, new Rect(0, 0, 64, 64), Vector2.one * .5f);
            lockSprite.name = "Lock";
            AssetDatabase.AddObjectToAsset(lockSprite, Content + "/Menu Corners.asset");
            return lockSprite;
        }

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
