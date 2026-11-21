using System;
using System.IO;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using TerraDrive.Level02.Completion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerraDrive.Editor
{
    public static class ForestSurfaceAuthoring
    {
        private const string Root = "Assets/TerraDrive/ForestValley/Surfaces";
        private const string Mud = "Assets/mud_forest_4k 1.blend/textures/mud_forest_";
        private const string WaterTextures = "Assets/Environment/OriginalWater/Textures/";

        public static string Install()
        {
            var route = UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            if (route == null || route.gameObject.scene.name != "Level01_ForestValley")
                throw new InvalidOperationException("Open Forest Valley before installing road surfaces.");
            if (UnityEngine.Object.FindFirstObjectByType<RoadSurfaceSystem>() != null)
                throw new InvalidOperationException("The scene already has a surface system. Use Rebuild instead.");
            EnsureFolder();
            var system = Child("SurfaceSystem", route.transform).AddComponent<RoadSurfaceSystem>();
            var loose = Child("Loose dirt", system.transform).transform;
            var wet = Child("Wet dirt", system.transform).transform;
            var mud = Child("Mud", system.transform).transform;
            var puddles = Child("Puddles", system.transform).transform;

            AddPatches(route, loose, RoadCover.LooseDirt, new[]
            {
                (45f,.58f,2.6f,8.8f,.9f),(103f,-.44f,2.3f,5.4f,.79f),
                (167f,.18f,2.75f,12f,.82f),(209f,-.8f,1.85f,7f,.74f),
                (271f,.56f,2.4f,10f,.83f),(324f,-.6f,2.5f,5.9f,.68f)
            });
            AddPatches(route, wet, RoadCover.WetDirt, new[]
            {
                (20.6f,.03f,2.75f,8.8f,.92f),(121.3f,-.78f,1.55f,4.5f,.66f),
                (136.8f,.1f,3.1f,13.2f,.94f),(181f,.73f,1.8f,4.1f,.73f),
                (234.7f,-.02f,3.15f,12.3f,1f),(295.8f,-.43f,2.67f,7.0f,.93f),
                (313.2f,.75f,1.75f,4.5f,.72f)
            });
            AddPatches(route, mud, RoadCover.Mud, new[]
            {
                (18.4f,-1.12f,.66f,3.3f,.72f),(23.8f,1.08f,.55f,2.65f,.69f),
                (136f,-.39f,2.38f,8.6f,.95f),(139.7f,1.16f,.66f,4.4f,.88f),
                (234f,.22f,2.36f,9.2f,1f),(240.8f,-1.1f,.7f,3.8f,.87f),
                (295.7f,-1.07f,.82f,3.9f,.83f),(312.2f,1.11f,.57f,2.25f,.57f)
            });
            var waterMaterial = MaterialAt("Puddle Water", "Terra Drive/Forest Puddle");
            waterMaterial.SetTexture("_RippleNormal", LoadTexture(WaterTextures + "PrimaryNormal.png"));
            waterMaterial.SetColor("_WaterColor", new Color(.29f, .25f, .19f));
            EditorUtility.SetDirty(waterMaterial);
            int i = 0;
            foreach (var (station, side, width, length, depth) in new[]
            {
                (18.25f,-1.12f,.82f,2.25f,.024f),(24f,1.12f,.81f,2.45f,.023f),
                (132.75f,-1.12f,.84f,2.2f,.022f),(139f,1.12f,.88f,2.45f,.025f),
                (235.25f,1.12f,.9f,2.6f,.027f),(240.50f,-1.12f,.91f,2.75f,.027f),
                (295.75f,-1.12f,1.12f,3.25f,.042f),(312f,1.12f,.79f,2.1f,.021f)
            })
            {
                var item = Child($"Puddle {++i:00} - {station:000} m", puddles).AddComponent<RoadPuddle>();
                Place(route, item.transform, station, side, 0f);
                item.surveyRadii = new Vector2(width, length);
                item.desiredDepth = depth;
                var renderer = item.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = waterMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            var vehicle = UnityEngine.Object.FindFirstObjectByType<BasicCarController>();
            if (vehicle == null) throw new InvalidOperationException("Forest Valley buggy is missing.");
            var response = Child("WheelEffects", system.transform).AddComponent<WheelSurfaceResponse>();
            response.vehicle = vehicle;
            response.surfaces = system;
            response.dustMaterial = ParticleMaterial("Wheel Dust", MakeDust());
            response.dropletMaterial = ParticleMaterial("Wheel Droplets", LoadTexture(WaterTextures + "T_Particle_SplashDroplet.png"));
            string result = Rebuild(system);
            Selection.activeGameObject = system.gameObject;
            return result;
        }

        private static void AddPatches(ForestRoute route, Transform parent, RoadCover type,
            (float station, float side, float width, float length, float intensity)[] locations)
        {
            int i = 0;
            foreach (var (station, side, width, length, intensity) in locations)
            {
                var patch = Child($"{type} - {station:000} m", parent).AddComponent<RoadSurfacePatch>();
                patch.cover = type;
                patch.radii = new Vector2(width, length);
                patch.intensity = intensity;
                patch.seed = 11 + i * 17 + (int)type * 23;
                patch.feather = type == RoadCover.Mud ? .49f : .63f;
                patch.irregularity = .09f + (i % 4) * .025f;
                Place(route, patch.transform, station, side, (i++ % 4 - 1.5f) * 4f);
            }
        }

        private static void Place(ForestRoute route, Transform item, float station, float side, float yawOffset)
        {
            Vector3 forward = route.PointAt(station + .5f) - route.PointAt(station - .5f);
            forward.y = 0f;
            Vector3 right = Vector3.Cross(Vector3.up, forward.normalized);
            item.SetPositionAndRotation(route.PointAt(station) + right * side,
                Quaternion.LookRotation(forward) * Quaternion.Euler(0f, yawOffset, 0f));
        }

        public static string Rebuild(RoadSurfaceSystem system)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Rebuild surfaces outside Play Mode.");
            EnsureFolder();
            var route = UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            var roads = UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None);
            if (route == null || roads.Length == 0) throw new InvalidOperationException("Road geometry is missing.");
            Physics.SyncTransforms();
            var reports = new System.Collections.Generic.List<string>();
            var sharedWater = system.gameObject.scene.name == "Level01_ForestValley"
                ? system.GetComponentInChildren<MountainFordEffects>() : null;
            if (sharedWater != null)
                reports.AddRange(ForestWetRoads.RebakeWater(system, sharedWater));
            else
                foreach (var puddle in system.GetComponentsInChildren<RoadPuddle>())
                    reports.Add(RoadPuddleBaker.Bake(puddle, Root));
            BakeCoverage(system, route, roads);
            system.CollectPatches();
            EditorSceneManager.MarkSceneDirty(system.gameObject.scene);
            AssetDatabase.SaveAssets();
            return string.Join("\n", reports);
        }

        private static void BakeCoverage(RoadSurfaceSystem system, ForestRoute route, RoadSurfaceSection[] roads)
        {
            var bounds = new Bounds(route.points[0], Vector3.zero);
            foreach (Vector3 p in route.points) bounds.Encapsulate(p);
            bounds.Expand(14f);
            int width = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(bounds.size.x * 9f)), 256, 2048);
            int height = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(bounds.size.z * 9f)), 256, 2048);
            var pixels = new Color32[width * height];
            float dx = bounds.size.x / width, dz = bounds.size.z / height;
            foreach (var patch in system.GetComponentsInChildren<RoadSurfacePatch>())
            {
                if (!patch.enabled) continue;
                Vector3 center = patch.transform.position;
                Vector3 x = patch.transform.TransformVector(Vector3.right * (patch.radii.x * 1.26f));
                Vector3 z = patch.transform.TransformVector(Vector3.forward * (patch.radii.y * 1.26f));
                float hx = Mathf.Abs(x.x) + Mathf.Abs(z.x), hz = Mathf.Abs(x.z) + Mathf.Abs(z.z);
                int xa = Mathf.Clamp(Mathf.FloorToInt((center.x - hx - bounds.min.x) / dx), 0, width - 1);
                int xb = Mathf.Clamp(Mathf.CeilToInt((center.x + hx - bounds.min.x) / dx), 0, width - 1);
                int za = Mathf.Clamp(Mathf.FloorToInt((center.z - hz - bounds.min.z) / dz), 0, height - 1);
                int zb = Mathf.Clamp(Mathf.CeilToInt((center.z + hz - bounds.min.z) / dz), 0, height - 1);
                for (int row = za; row <= zb; row++)
                for (int col = xa; col <= xb; col++)
                {
                    byte weight = (byte)Mathf.RoundToInt(patch.Weight(new Vector3(bounds.min.x + (col + .5f) * dx,
                        center.y, bounds.min.z + (row + .5f) * dz)) * 255f);
                    ref Color32 p = ref pixels[row * width + col];
                    switch (patch.cover)
                    {
                        case RoadCover.LooseDirt: if (p.r < weight) p.r = weight; break;
                        case RoadCover.WetDirt: if (p.g < weight) p.g = weight; break;
                        case RoadCover.Mud: if (p.b < weight) p.b = weight; break;
                    }
                }
            }
            var mask = SavePixels("Forest Coverage", width, height, pixels, false, TextureWrapMode.Clamp);
            var material = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Forest Covered Road.mat");
            if (material == null)
            {
                var original = AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Materials/BlendedRoad.mat");
                material = new Material(original);
                AssetDatabase.CreateAsset(material, Root + "/Forest Covered Road.mat");
            }
            material.EnableKeyword("_FOREST_SURFACES");
            material.SetFloat("_UseForestSurfaces", 1f);
            material.SetTexture("_CoverageMap", mask);
            material.SetVector("_CoverageRect", new Vector4(bounds.min.x, bounds.min.z, 1f / bounds.size.x, 1f / bounds.size.z));
            material.SetTexture("_MudMap", LoadTexture(Mud + "diff_4k.jpg"));
            material.SetTexture("_MudData", LoadTexture(Root + "/Mud Normal Roughness.png") ?? PackMud());
            material.SetColor("_MudTint", new Color(.83f, .78f, .7f));
            material.SetFloat("_MudScale", .53f);
            EditorUtility.SetDirty(material);
            foreach (var road in roads)
            {
                if (road.gameObject.scene != system.gameObject.scene) continue;
                var renderer = road.GetComponent<MeshRenderer>();
                if (renderer.sharedMaterial == material) continue;
                Undo.RecordObject(renderer, "Apply Forest road coverage");
                renderer.sharedMaterial = material;
            }
        }

        private static Texture2D PackMud()
        {
            const int size = 1024;
            Color[] normals = ReadLinear(LoadTexture(Mud + "nor_gl_4k.exr"), size);
            Color[] roughness = ReadLinear(LoadTexture(Mud + "rough_4k.exr"), size);
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color(normals[i].r, normals[i].g, 1f - roughness[i].r);
            return SavePixels("Mud Normal Roughness", size, size, pixels, false, TextureWrapMode.Repeat);
        }

        private static Color[] ReadLinear(Texture2D source, int size)
        {
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var copy = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true);
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                return copy.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        private static Texture2D MakeDust()
        {
            const int size = 64;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f);
                float rim = 1f - p.magnitude + .12f * (Mathf.PerlinNoise(x * .096f, y * .096f) - .5f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(rim), 1.8f));
            }
            return SavePixels("Dust Soft Mask", size, size, pixels, true, TextureWrapMode.Clamp);
        }

        private static Texture2D SavePixels(string name, int width, int height, Color32[] pixels, bool alpha, TextureWrapMode wrap)
        {
            string path = Root + "/" + name + ".png";
            var image = new Texture2D(width, height, alpha ? TextureFormat.RGBA32 : TextureFormat.RGB24, false, true);
            try
            {
                image.SetPixels32(pixels);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.sRGBTexture = false;
            importer.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.wrapMode = wrap;
            importer.maxTextureSize = Mathf.Max(width, height);
            importer.textureCompression = name == "Forest Coverage" ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            if (name == "Forest Coverage")
            {
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "Android",
                    overridden = true,
                    maxTextureSize = importer.maxTextureSize,
                    format = TextureImporterFormat.ASTC_6x6,
                    compressionQuality = 100
                });
            }
            importer.SaveAndReimport();
            return LoadTexture(path);
        }

        private static Material ParticleMaterial(string label, Texture texture)
        {
            var mat = MaterialAt(label, "Universal Render Pipeline/Particles/Unlit");
            mat.SetTexture("_BaseMap", texture);
            mat.SetFloat("_Surface", 1);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0);
            mat.SetFloat("_Cull", 0);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent + 6;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D LoadTexture(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);

        private static Material MaterialAt(string name, string shader)
        {
            string path = Root + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/TerraDrive/ForestValley", "Surfaces");
        }

        private static GameObject Child(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Undo.RegisterCreatedObjectUndo(go, "Create Forest Valley surfaces");
            return go;
        }
    }

    [CustomEditor(typeof(RoadSurfaceSystem))]
    internal sealed class RoadSurfaceSystemInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("Move patches or place a puddle over an existing depression. Rebuild updates road shading and refits the water to the current road colliders.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                if (GUILayout.Button("Rebuild road coverage and puddles"))
                    Debug.Log(ForestSurfaceAuthoring.Rebuild((RoadSurfaceSystem)target), target);
        }
    }
}
