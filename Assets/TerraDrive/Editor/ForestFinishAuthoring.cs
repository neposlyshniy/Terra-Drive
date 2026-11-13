using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using TerraDrive.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TerraDrive.Editor
{
    /// <summary>One-time, local finish authoring. Existing road sections and imported assets are retained.</summary>
    public static class ForestFinishAuthoring
    {
        public const string Root = "Assets/TerraDrive/ForestValley/Finish";
        public const string Group = "Forest finish clearing";
        public const float LineStation = 323.05f;
        private const float ApronStart = 316f;
        private static ForestRoute route;
        private static Terrain terrain;
        private static float oldLength, endStation;
        private static Vector3 end, tail;
        private static MeshCollider[] oldRoads;
        private static Material timber, board, road, tracks, paint;

        [MenuItem("Tools/Terra Drive/Finish/Create local Forest finish clearing")]
        public static void Install()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/Level01_ForestValley.unity" || scene.isDirty)
                throw new InvalidOperationException("Open saved Forest Valley outside Play Mode.");
            if (GameObject.Find(Group) != null) throw new InvalidOperationException("Finish clearing exists; preserve manual edits.");
            route = Object.FindFirstObjectByType<ForestRoute>(); terrain = Terrain.activeTerrain;
            var finish = Object.FindFirstObjectByType<RouteFinish>();
            if (route == null || terrain == null || finish == null) throw new InvalidOperationException("Missing existing route/finish/Terrain.");
            oldLength = route.Length; end = route.points.Last();
            tail = Vector3.ProjectOnPlane(end - route.points[route.points.Length - 3], Vector3.up).normalized;
            endStation = oldLength + 15f;
            oldRoads = route.GetComponentsInChildren<RoadSurfaceSection>().Select(x => x.GetComponent<MeshCollider>()).Where(x => x != null).ToArray();
            EnsureFolder("Assets/TerraDrive/ForestValley", "Finish");
            int undo = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Create local forest finish clearing");
            var root = Child(Group, GameObject.Find(ForestValleyBuilder.LinearGroup).transform);
            PrepareMaterials();
            SculptLocalClearing(root.transform);
            var apron = Child("Compacted earth - widened apron and 15 m extension", root.transform);
            var apronMesh = Ribbon("Finish apron", ApronStart, endStation, 32, Width, (s, x) => Height(s, x),
                (s, x) => new Color(.10f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.80f, 1f, Mathf.Abs(x) / Width(s))), 0, 1));
            RenderMesh(apron, apronMesh, road, true);
            var section = apron.AddComponent<RoadSurfaceSection>(); section.surface = GroundSurfaceKind.DryEarth;
            section.startDistance = ApronStart; section.endDistance = endStation;
            var trackRoot = Child("Existing wheel ruts continue into clearing", root.transform);
            foreach (float side in new[] { -1f, 1f })
            {
                float offset = side * 1.12f;
                var mesh = Ribbon(side < 0 ? "Left tire traces" : "Right tire traces", 319f, endStation - 3f, 2,
                    s => .15f, (s, x) => Height(s, offset + x) + .008f, (s, x) => new Color(.12f, 0, 0, 1), offset);
                RenderMesh(Child(side < 0 ? "Left wheel track" : "Right wheel track", trackRoot.transform), mesh, tracks, false);
            }
            CreateGate(root.transform);
            CreateFencesAndSigns(root.transform);
            CreateNature(root.transform);
            CreateBackdrop(root.transform);
            OpenBackdropCentre(root.transform);
            RefitApron(root.transform);
            ExtendGuide();
            Undo.RecordObject(finish.transform, "Align finish trigger to wooden gate");
            finish.transform.SetPositionAndRotation(At(LineStation) + Vector3.up * 1.5f, Quaternion.LookRotation(Forward(LineStation)));
            Undo.RecordObject(finish.GetComponent<BoxCollider>(), "Tight finish zone");
            finish.GetComponent<BoxCollider>().size = new Vector3(7.2f, 4f, .3f);
            PrefabUtility.RecordPrefabInstancePropertyModifications(finish.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(finish.GetComponent<BoxCollider>());
            Physics.SyncTransforms(); AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); Undo.CollapseUndoOperations(undo);
            Debug.Log($"Forest finish: line {LineStation:F2} m, original end {oldLength:F2} m, run-out {endStation - LineStation:F2} m. Original Terrain asset retained; only a local copy is sculpted.");
            Selection.activeGameObject = root;
        }

        private static Vector3 At(float s) => s <= oldLength ? route.PointAt(s) : end + tail * (s - oldLength);
        private static Vector3 Forward(float s) => Vector3.ProjectOnPlane(At(s + .3f) - At(s - .3f), Vector3.up).normalized;
        private static Vector3 Right(float s) => Vector3.Cross(Vector3.up, Forward(s));
        private static float Width(float s) => Mathf.Lerp(3.8f, 5.8f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(ApronStart, 328, s))) + .10f * Mathf.Sin(s * .7f);
        private static float Height(float s, float lateral)
        {
            var p = At(s) + Right(s) * lateral;
            float h = At(s).y - .0035f * lateral * lateral + .008f * Mathf.Sin(s * 2f + lateral);
            if (s < 331f)
                foreach (var collider in oldRoads)
                    if (collider.Raycast(new Ray(p + Vector3.up * 25f, Vector3.down), out var hit, 50f) && Mathf.Abs(hit.point.y - At(s).y) < .3f)
                        return Mathf.Lerp(hit.point.y, h, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(327, 331, s))) + .018f;
            return h + .018f;
        }
        private static (float station, float lateral, float distance) Project(Vector3 p)
        {
            float best = float.MaxValue, station = ApronStart, lateral = 0;
            for (float s = ApronStart; s <= endStation + .5f; s += .5f)
            {
                Vector3 d = p - At(Mathf.Min(s, endStation)); d.y = 0;
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; station = Mathf.Min(s, endStation); lateral = Vector3.Dot(d, Right(station)); }
            }
            return (station, lateral, Mathf.Sqrt(best));
        }
        private static void SculptLocalClearing(Transform parent)
        {
            var source = terrain.terrainData;
            var anchors = new List<(Transform transform, float height)>();
            var linear = parent.parent;
            foreach (Transform group in linear)
                if (group.name.Contains("forest") || group.name.Contains("woodland") || group.name.Contains("Forest floor") || group.name.Contains("Natural banks"))
                    foreach (Transform item in group)
                        if (Project(item.position).distance < 12f) anchors.Add((item, terrain.SampleHeight(item.position)));
            var data = Object.Instantiate(source); data.name = "ForestValleyTerrain - local finish clearing";
            AssetDatabase.CreateAsset(data, Root + "/Finish clearing Terrain.asset");
            Undo.RecordObject(terrain, "Use local finish Terrain copy"); terrain.terrainData = data;
            var terrainCollider = terrain.GetComponent<TerrainCollider>(); Undo.RecordObject(terrainCollider, "Use matching finish Terrain collision"); terrainCollider.terrainData = data;
            int resolution = data.heightmapResolution;
            Vector3 min = Vector3.Min(At(ApronStart), At(endStation)) - Vector3.one * 12;
            Vector3 max = Vector3.Max(At(ApronStart), At(endStation)) + Vector3.one * 12;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - terrain.transform.position.x) / data.size.x * (resolution - 1)), 0, resolution - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((min.z - terrain.transform.position.z) / data.size.z * (resolution - 1)), 0, resolution - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - terrain.transform.position.x) / data.size.x * (resolution - 1)), 0, resolution - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((max.z - terrain.transform.position.z) / data.size.z * (resolution - 1)), 0, resolution - 1);
            var heights = data.GetHeights(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            for (int z = 0; z < heights.GetLength(0); z++) for (int x = 0; x < heights.GetLength(1); x++)
            {
                var p = terrain.transform.position + new Vector3((x + x0) * data.size.x / (resolution - 1), 0, (z + z0) * data.size.z / (resolution - 1));
                var q = Project(p);
                float approach = Vector3.Dot(p - At(ApronStart), Forward(ApronStart));
                float weight = (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(6.3f, 9.2f, q.distance)))
                    * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 4f, approach));
                if (weight <= 0) continue;
                float target = (At(q.station).y - .12f - .0035f * q.lateral * q.lateral - terrain.transform.position.y) / data.size.y;
                heights[z, x] = Mathf.Lerp(heights[z, x], target, weight);
            }
            data.SetHeights(x0, z0, heights); terrain.Flush();
            int moved = 0, opened = 0;
            foreach (var anchor in anchors)
            {
                var q = Project(anchor.transform.position); var position = anchor.transform.position;
                Undo.RecordObject(anchor.transform, "Fit existing final clearing vegetation");
                if (q.station > oldLength - 2f && q.distance < 6.9f)
                {
                    position = At(Mathf.Min(q.station, endStation - 5f)) + Right(q.station) * (q.lateral < 0 ? -8.5f : 8.5f);
                    position.z = Mathf.Min(position.z, 253f); moved++;
                }
                position.y = terrain.SampleHeight(position) + (anchor.transform.position.y - anchor.height);
                anchor.transform.position = position; PrefabUtility.RecordPrefabInstancePropertyModifications(anchor.transform);
            }
            foreach (var c in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
            {
                if (!c.enabled || !c.name.StartsWith("Buried bank safeguard")) continue;
                var q = Project(c.transform.position);
                if (q.station > oldLength - 2f && q.distance < 8f)
                { Undo.RecordObject(c, "Open old dead-end safeguard only inside new clearing"); c.enabled = false; opened++; }
            }
            Debug.Log($"Local finish terrain: moved {moved} interfering vegetation roots; opened {opened} old end safeguards. Remaining route untouched.");
        }

        private static void PrepareMaterials()
        {
            timber = CopyMaterial("Assets/TerraDrive/ForestValley/Linear/Materials/Decayed_wood.mat", "Weathered finish timber");
            board = CopyMaterial("Assets/TerraDrive/ForestValley/Linear/Materials/Decayed_wood.mat", "Finish sign planks");
            board.SetColor("_BaseColor", new Color(.48f, .39f, .27f)); board.SetFloat("_Smoothness", .10f);
            road = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Surfaces/Forest Covered Road.mat");
            tracks = new Material(road) { name = "Compacted tire impressions", enableInstancing = true };
            tracks.SetColor("_BaseColor", new Color(.73f, .68f, .61f)); AssetDatabase.CreateAsset(tracks, Root + "/Compacted tire impressions.mat");
            paint = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Faded chalk line", enableInstancing = true };
            paint.SetColor("_BaseColor", new Color(.61f, .56f, .40f)); paint.SetFloat("_Smoothness", .05f);
            AssetDatabase.CreateAsset(paint, Root + "/Faded chalk line.mat");
        }
        private static Material CopyMaterial(string source, string name)
        {
            var mat = new Material(AssetDatabase.LoadAssetAtPath<Material>(source)) { name = name, enableInstancing = true };
            AssetDatabase.CreateAsset(mat, Root + "/" + name + ".mat"); return mat;
        }
        private static void CreateGate(Transform parent)
        {
            var gate = Child("Wooden finish gate - clear width 7.2 m, height 4.2 m", parent).transform;
            gate.SetPositionAndRotation(At(LineStation), Quaternion.LookRotation(Forward(LineStation)));
            foreach (float side in new[] { -1f, 1f })
            {
                Log("Timber support", gate, new Vector3(side * 3.8f, 2.5f, 0), new Vector3(.32f, 5f, .34f), timber, true);
                var brace = Log("Knee brace", gate, new Vector3(side * 3.3f, 4.12f, .03f), new Vector3(.18f, 1.35f, .20f), timber, true);
                brace.transform.localRotation = Quaternion.Euler(0, 0, -side * 43f);
            }
            Log("Upper crossbeam", gate, new Vector3(0, 4.92f, 0), new Vector3(8.25f, .24f, .30f), timber, true);
            Log("Finish inscription board", gate, new Vector3(0, 4.63f, -.02f), new Vector3(6.5f, .84f, .25f), board, true);
            Label("ФИНИШ", gate, new Vector3(0, 4.64f, -.154f), 4.5f);
            AddLowFinishMarkers(gate);
            var line = Child("Faded finish line - trigger plane", gate);
            var mesh = Ribbon("Finish line", LineStation - .09f, LineStation + .09f, 2, s => 3.58f,
                (s, x) => Height(s, x) + .014f, (s, x) => Color.black);
            // Ribbon vertices are world-space; keep it outside the gate's local transform.
            line.transform.SetParent(parent, false); RenderMesh(line, mesh, paint, false);
        }
        private static void CreateFencesAndSigns(Transform parent)
        {
            var group = Child("Low timber rails and trail signs", parent).transform;
            foreach (float side in new[] { -1f, 1f })
            {
                for (float s = 321; s < endStation - 2; s += 5.8f)
                {
                    var a = At(s) + Right(s) * (side * 6.3f); var b = At(Mathf.Min(s + 4.8f, endStation - 2)) + Right(s) * (side * 6.3f);
                    a.y = terrain.SampleHeight(a); b.y = terrain.SampleHeight(b);
                    foreach (var p in new[] { a, b }) Log("Low fence post", group, p + Vector3.up * .6f, new Vector3(.17f, 1.2f, .18f), timber, true);
                    foreach (float y in new[] { .46f, .94f }) Beam("Weathered edge rail", group, a + Vector3.up * y, b + Vector3.up * y, .13f, timber);
                }
            }
            var oldSign = GameObject.Find("Wooden trail sign - finish");
            if (oldSign != null)
            {
                Undo.RecordObject(oldSign.transform, "Place existing end marker at clearing edge");
                Vector3 p = At(endStation - 7) + Right(endStation - 7) * 6.7f; p.y = terrain.SampleHeight(p);
                oldSign.transform.SetPositionAndRotation(p, Quaternion.LookRotation(Forward(endStation - 7)));
            }
            foreach (var item in new[] { (s: LineStation - 24, side: -1f, text: "ФИНИШ\n25 м"), (s: LineStation + 8, side: 1f, text: "ФИНИШНАЯ\nПЛОЩАДКА") })
            {
                var sign = Child(item.text.Replace('\n', ' '), group).transform;
                Vector3 p = At(item.s) + Right(item.s) * (item.side * (item.s < LineStation ? 4.6f : 6.5f)); p.y = terrain.SampleHeight(p);
                sign.SetPositionAndRotation(p, Quaternion.LookRotation(Forward(item.s)));
                Log("Sign support", sign, new Vector3(0, .9f, .06f), new Vector3(.12f, 1.8f, .13f), timber, true);
                Log("Wooden direction board", sign, new Vector3(0, 1.64f, 0), new Vector3(1.6f, .58f, .14f), board, true);
                Label(item.text, sign, new Vector3(0, 1.64f, -.08f), 1.35f);
            }
        }
        private static GameObject Log(string name, Transform parent, Vector3 position, Vector3 size, Material material, bool collide)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); Undo.RegisterCreatedObjectUndo(go, "Finish timber");
            go.name = name; go.transform.SetParent(parent, false); go.transform.localPosition = position; go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!collide) Object.DestroyImmediate(go.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic); return go;
        }
        private static void Beam(string name, Transform parent, Vector3 a, Vector3 b, float width, Material material)
        { var go = Log(name, parent, (a + b) * .5f, new Vector3(width, width, Vector3.Distance(a, b)), material, true); go.transform.rotation = Quaternion.LookRotation(b - a); }
        private static void Label(string text, Transform parent, Vector3 position, float width)
        {
            var go = Child("Inscription - " + text.Replace('\n', ' '), parent); go.transform.localPosition = position;
            var tm = go.AddComponent<TextMesh>(); tm.text = text; tm.fontSize = 96; tm.characterSize = .12f;
            tm.font = AssetDatabase.LoadAssetAtPath<MenuTheme>("Assets/TerraDrive/Game/Content/Offroad Menu Theme.asset").bodyFont;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = new Color(.94f, .88f, .68f);
            if (text == "ФИНИШ") tm.fontStyle = FontStyle.Bold;
            go.GetComponent<MeshRenderer>().sharedMaterial = LetteringMaterial();
            go.AddComponent<ForestTrailLettering>();
            tm.font.RequestCharactersInTexture(text, tm.fontSize, FontStyle.Normal);
            var size = go.GetComponent<MeshRenderer>().localBounds.size;
            if (size.x > .001f && size.y > .001f)
                go.transform.localScale = Vector3.one * Mathf.Min(width / size.x, (text == "ФИНИШ" ? .64f : .46f) / size.y);
        }

        public static void FitInscriptions()
        {
            var root = GameObject.Find(Group);
            foreach (var text in root.GetComponentsInChildren<TextMesh>())
            {
                Undo.RecordObject(text.transform, "Fit finish inscription to planks");
                if (text.text == "ФИНИШ") text.fontStyle = FontStyle.Bold;
                text.GetComponent<MeshRenderer>().sharedMaterial = LetteringMaterial();
                if (text.GetComponent<ForestTrailLettering>() == null) Undo.AddComponent<ForestTrailLettering>(text.gameObject);
                var size = text.GetComponent<MeshRenderer>().localBounds.size;
                if (size.x > .001f && size.y > .001f)
                    text.transform.localScale = Vector3.one * Mathf.Min((text.transform.parent.name.StartsWith("Low finish marker") ? 1.95f : text.text == "ФИНИШ" ? 4.5f : 1.35f) / size.x, (text.text == "ФИНИШ" ? .64f : .46f) / size.y);
            }
            var scene = root.scene; EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        }
        public static void RefinePresentation()
        {
            route = Object.FindFirstObjectByType<ForestRoute>(); terrain = Terrain.activeTerrain;
            oldRoads = route.GetComponentsInChildren<RoadSurfaceSection>().Select(x => x.GetComponent<MeshCollider>()).Where(x => x != null).ToArray();
            endStation = route.Length; oldLength = endStation - 15f; end = route.PointAt(oldLength);
            tail = Vector3.ProjectOnPlane(route.PointAt(oldLength) - route.PointAt(oldLength - 1), Vector3.up).normalized;
            var root = GameObject.Find(Group);
            board = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Finish sign planks.mat");
            timber = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Weathered finish timber.mat");
            var gate = root.GetComponentsInChildren<Transform>().First(x => x.name.StartsWith("Wooden finish gate"));
            Undo.RecordObject(gate, "Align visible gate to final finish line"); gate.SetPositionAndRotation(At(LineStation), Quaternion.LookRotation(Forward(LineStation)));
            gate.name = "Wooden finish gate - clear width 7.2 m, height 4.2 m";
            foreach (Transform child in gate)
            {
                Undo.RecordObject(child, "Lift gate lettering above driver's roll cage sightline");
                var p = child.localPosition;
                if (child.name == "Timber support") { p.y = 2.5f; child.localScale = new Vector3(.32f, 5f, .34f); }
                if (child.name == "Knee brace") p.y = 4.12f;
                if (child.name == "Upper crossbeam") p.y = 4.92f;
                if (child.name == "Finish inscription board") p.y = 4.63f;
                if (child.name.StartsWith("Inscription")) p.y = 4.64f;
                child.localPosition = p;
            }
            if (gate.Find("Low finish marker left") == null) AddLowFinishMarkers(gate);
            var finish = Object.FindFirstObjectByType<RouteFinish>(); Undo.RecordObject(finish.transform, "Align finish trigger to gate plane");
            finish.transform.SetPositionAndRotation(At(LineStation) + Vector3.up * 1.5f, Quaternion.LookRotation(Forward(LineStation)));
            var line = root.transform.Find("Faded finish line - trigger plane");
            line.GetComponent<MeshFilter>().sharedMesh = Ribbon("Finish line", LineStation - .09f, LineStation + .09f, 2, s => 3.58f, (s, x) => Height(s, x) + .014f, (s, x) => Color.black);
            foreach (var item in new[] { (name: "ФИНИШ 25 м", s: LineStation - 24f, side: -4.6f), (name: "ФИНИШНАЯ ПЛОЩАДКА", s: LineStation + 8f, side: 6.5f) })
            {
                var sign = root.GetComponentsInChildren<Transform>().First(x => x.name == item.name); Undo.RecordObject(sign, "Update distance signs for final gate location");
                Vector3 p = At(item.s) + Right(item.s) * item.side; p.y = terrain.SampleHeight(p); sign.SetPositionAndRotation(p, Quaternion.LookRotation(Forward(item.s)));
            }
            var plank = root.GetComponentsInChildren<Transform>().First(x => x.name == "Finish inscription board");
            Undo.RecordObject(plank, "Improve readable finish inscription"); plank.localScale = new Vector3(6.5f, .84f, .25f);
            if (root.transform.Find("Woodland backdrop behind usable run-out") == null) CreateBackdrop(root.transform);
            OpenBackdropCentre(root.transform);
            RefitApron(root.transform);
            AssetDatabase.SaveAssets();
            FitInscriptions();
        }
        private static void AddLowFinishMarkers(Transform gate)
        {
            // The real roll cage hides the overhead sign from a seated eye. Low side markers
            // remain below that occlusion band without moving the camera or reducing clearance.
            foreach (float side in new[] { -1f, 1f })
            {
                var marker = Child(side < 0 ? "Low finish marker left" : "Low finish marker right", gate).transform;
                marker.localPosition = new Vector3(side * 4.85f, 1.4f, 0);
                Log("Finish marker plank", marker, Vector3.zero, new Vector3(2.2f, .7f, .13f), board, true);
                Log("Marker timber bracket", marker, new Vector3(-side * .65f, -.24f, .04f), new Vector3(1.3f, .12f, .15f), timber, true);
                Label("ФИНИШ", marker, new Vector3(0, 0, -.075f), 1.95f);
            }
        }
        private static void RefitApron(Transform root)
        {
            var apron = root.GetComponentsInChildren<RoadSurfaceSection>().Single();
            var mesh = Ribbon("Finish apron", ApronStart, endStation, 32, Width, Height,
                (s, x) => new Color(.10f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.80f, 1f, Mathf.Abs(x) / Width(s))), 0, 1));
            apron.GetComponent<MeshFilter>().sharedMesh = mesh;
            var collider = apron.GetComponent<MeshCollider>(); collider.sharedMesh = null; collider.sharedMesh = mesh;
            // The original final tile has an upward lip beyond its authored centreline.
            // It is now completely covered by the apron; retain the object/asset, disable its duplicate surface.
            foreach (var section in route.GetComponentsInChildren<RoadSurfaceSection>().Where(s => s.startDistance >= 330f))
            {
                Undo.RecordObject(section.GetComponent<MeshRenderer>(), "Retain replaced final road tile without overlapping surfaces");
                Undo.RecordObject(section.GetComponent<MeshCollider>(), "Remove old run-out lip from collision");
                section.GetComponent<MeshRenderer>().enabled = false; section.GetComponent<MeshCollider>().enabled = false;
            }
            var traceMaterial = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Compacted tire impressions.mat");
            Undo.RecordObject(traceMaterial, "Subtle compacted wheel traces"); traceMaterial.SetColor("_BaseColor", new Color(.86f, .82f, .77f)); EditorUtility.SetDirty(traceMaterial);
            foreach (float side in new[] { -1f, 1f })
            {
                float offset = side * 1.12f;
                Ribbon(side < 0 ? "Left tire traces" : "Right tire traces", 319, endStation - 3, 2,
                    s => .13f + .025f * Mathf.Sin(s * .63f), (s, x) => Height(s, offset + x) + .008f, (s, x) => new Color(.12f, 0, 0, 1), offset);
            }
        }
        private static Material LetteringMaterial()
        {
            string path = Root + "/Painted trail lettering.mat"; var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Terra Drive/Forest Trail Lettering")) { name = "Painted trail lettering", enableInstancing = true };
            AssetDatabase.CreateAsset(material, path); return material;
        }
        private static void CreateBackdrop(Transform parent)
        {
            var group = Child("Woodland backdrop behind usable run-out", parent).transform;
            var random = new System.Random(552316);
            for (int i = 0; i < 7; i++)
            {
                float offset = -5.4f + i * 1.8f;
                Vector3 p = At(endStation - .4f) + Right(endStation) * offset; p.z = Mathf.Min(p.z, 253.7f); p.y = terrain.SampleHeight(p);
                Plant(i % 2 == 0 ? "JapaneseCedar" : "Pine", p, 11f + (float)random.NextDouble() * 3, group, random);
                Vector3 rock = At(endStation - .9f) + Right(endStation) * (offset + .3f); rock.y = terrain.SampleHeight(rock); rock.z = Mathf.Min(rock.z, 253.7f);
                Plant(i % 2 == 0 ? "Rock_A" : "Rock_D", rock, 1.4f + (float)random.NextDouble() * .7f, group, random);
            }
        }
        private static void OpenBackdropCentre(Transform root)
        {
            var group = root.Find("Woodland backdrop behind usable run-out");
            var right = Right(LineStation); int moved = 0;
            foreach (Transform rock in group)
            {
                if (!rock.name.StartsWith("Rock_")) continue;
                float side = Vector3.Dot(rock.position - At(endStation), right);
                if (Mathf.Abs(side) >= 5f) continue;
                Undo.RecordObject(rock, "Keep decorative stones outside the stopping lane");
                Vector3 p = At(endStation - 3.5f - moved * .25f) + right * ((side < 0 ? -1 : 1) * (7f + moved * .25f));
                p.z = Mathf.Min(p.z, 253.7f); p.y = terrain.SampleHeight(p); rock.position = p;
                PrefabUtility.RecordPrefabInstancePropertyModifications(rock); moved++;
            }
        }
        private static void CreateNature(Transform parent)
        {
            var group = Child("Clearing edges - local rocks shrubs and grass", parent).transform;
            var random = new System.Random(316550);
            int index = 0;
            foreach (float side in new[] { -1f, 1f }) for (float s = 319; s < endStation - 3; s += 3.7f)
            {
                float offset = side * (7.0f + (float)random.NextDouble() * 1.1f);
                Vector3 p = At(s) + Right(s) * offset; p.z = Mathf.Min(p.z, 253f); p.y = terrain.SampleHeight(p);
                Plant(index % 3 == 0 ? "Rock_" + (index % 2 == 0 ? "A" : "C") : index % 3 == 1 ? "JapaneseEurya" : "JapaneseLaurel", p,
                    index % 3 == 0 ? .55f : 1.0f, group, random);
                for (int j = 0; j < 2; j++)
                {
                    Vector3 g = At(s + j * 1.2f) + Right(s) * (side * (5.9f + (float)random.NextDouble() * 1.0f));
                    g.z = Mathf.Min(g.z, 253f); g.y = terrain.SampleHeight(g);
                    Plant(j == 0 ? "Mugwort" : "ViolaGrypoceras", g, j == 0 ? .40f : .22f, group, random);
                }
                index++;
            }
        }
        private static void Plant(string species, Vector3 position, float height, Transform parent, System.Random random)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/" + species + ".prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab); Undo.RegisterCreatedObjectUndo(go, "Finish edge vegetation");
            go.transform.SetParent(parent, false); go.transform.SetPositionAndRotation(position, Quaternion.Euler(0, (float)random.NextDouble() * 360, 0));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) { c.enabled = false; PrefabUtility.RecordPrefabInstancePropertyModifications(c); }
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Linear/Materials/" + m.name + ".mat") ?? m).ToArray();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            var renderers = go.GetComponentsInChildren<Renderer>().Where(x => x.enabled).ToArray();
            if (renderers.Length > 0)
            {
                Bounds bounds = renderers[0].bounds; foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                go.transform.localScale *= height / Mathf.Max(.001f, bounds.size.y);
            }
            var lod = go.GetComponent<LODGroup>();
            if (lod == null) { lod = go.AddComponent<LODGroup>(); lod.SetLODs(new[] { new LOD(.015f, renderers) }); }
            lod.RecalculateBounds(); PrefabUtility.RecordPrefabInstancePropertyModifications(lod); PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
        }
        private static void ExtendGuide()
        {
            Undo.RecordObject(route, "Extend existing run-out guide without changing its original points");
            var points = route.points.ToList(); var distances = route.distances.ToList();
            var widths = route.halfWidths.ToList(); var left = route.leftLimits.ToList(); var right = route.rightLimits.ToList();
            for (float s = oldLength + .65f; s < endStation + .65f; s += .65f)
            {
                float station = Mathf.Min(s, endStation); points.Add(At(station)); distances.Add(station); widths.Add(5.8f); left.Add(8.4f); right.Add(8.4f);
                if (station == endStation) break;
            }
            route.points = points.ToArray(); route.distances = distances.ToArray(); route.halfWidths = widths.ToArray(); route.leftLimits = left.ToArray(); route.rightLimits = right.ToArray();
        }
        private static Mesh Ribbon(string name, float from, float to, int columns, Func<float, float> halfWidth, Func<float, float, float> height, Func<float, float, Color> color, float offset = 0)
        {
            int rows = Mathf.Max(1, Mathf.CeilToInt((to - from) / .5f)); var vertices = new List<Vector3>(); var colors = new List<Color>(); var triangles = new List<int>();
            for (int row = 0; row <= rows; row++)
            {
                float s = Mathf.Lerp(from, to, row / (float)rows);
                for (int col = 0; col <= columns; col++)
                {
                    float x = Mathf.Lerp(-halfWidth(s), halfWidth(s), col / (float)columns);
                    Vector3 p = At(s) + Right(s) * (x + offset); p.y = height(s, x); vertices.Add(p); colors.Add(color(s, x));
                    if (row < rows && col < columns)
                    { int a = row * (columns + 1) + col, b = a + columns + 1; triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 }); }
                }
            }
            string path = Root + "/" + name + ".asset"; var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null; if (create) mesh = new Mesh { name = name }; else { Undo.RecordObject(mesh, "Update finish mesh"); mesh.Clear(); }
            mesh.SetVertices(vertices); mesh.uv = vertices.Select(v => new Vector2(v.x, v.z)).ToArray(); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh); return mesh;
        }
        private static void RenderMesh(GameObject go, Mesh mesh, Material material, bool collide)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (collide) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
        }
        private static GameObject Child(string name, Transform parent)
        { var go = new GameObject(name); Undo.RegisterCreatedObjectUndo(go, "Finish clearing"); go.transform.SetParent(parent, false); return go; }
        private static void EnsureFolder(string parent, string name)
        { if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name); }
    }
}
