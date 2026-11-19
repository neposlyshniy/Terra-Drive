using System;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainSurface
    {
        private const string LocalFolder = "Assets/TerraDrive/Level03AfterRain";
        private const string TerrainPath = LocalFolder + "/After Rain Terrain.asset";
        private const string LayerFolder = LocalFolder + "/Terrain Layers";
        private const string MountainLayers = "Assets/TerraDrive/Level02MountainPass/SurfaceArt/Layers/";
        private const string ForestLayers = "Assets/TerraDrive/ForestValley/Linear/Terrain/";

        [MenuItem("Terra Drive/Level03/Apply rutted surface to foundation")]
        public static string Bake()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || terrain.gameObject.scene != route.gameObject.scene ||
                AssetDatabase.GetAssetPath(terrain.terrainData) != TerrainPath || Mathf.Abs(route.Length - AfterRainLayout.Length) > .1f)
                throw new InvalidOperationException("Open the original After Rain foundation outside Play Mode.");

            var data = terrain.terrainData;
            if (data.terrainLayers.Length != 3)
                throw new InvalidOperationException("The foundation has already been painted or edited. The bake does not stack cuts.");

            var layout = new AfterRainLayout(terrain.transform.position, data.size);
            var ruts = new AfterRainRuts(layout);
            int n = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, n, n);
            var origin = terrain.transform.position;
            var size = data.size;
            float minX = route.points.Min(p => p.x) - 4f;
            float maxX = route.points.Max(p => p.x) + 4f;
            float minZ = route.points.Min(p => p.z) - 4f;
            float maxZ = route.points.Max(p => p.z) + 4f;
            float maxCut = 0f, maxLip = 0f;
            int changed = 0;
            for (int z = Index(minZ, origin.z, size.z, n); z <= Index(maxZ, origin.z, size.z, n) + 1; z++)
            for (int x = Index(minX, origin.x, size.x, n); x <= Index(maxX, origin.x, size.x, n) + 1; x++)
            {
                var point = Point(origin, size, x, z, n - 1);
                if (!layout.Project(point, out float station, out float lateral)) continue;
                float change = ruts.HeightChange(station, lateral);
                if (change == 0f) continue;
                heights[z, x] += change / size.y;
                changed++;
                maxCut = Mathf.Max(maxCut, -change);
                maxLip = Mathf.Max(maxLip, change);
            }

            int m = data.alphamapResolution;
            var paint = new float[m, m, 4];
            for (int z = 0; z < m; z++)
            for (int x = 0; x < m; x++)
            {
                Vector4 weights = ruts.Paint(Point(origin, size, x + .5f, z + .5f, m));
                for (int layer = 0; layer < 4; layer++) paint[z, x, layer] = weights[layer];
            }

            TerrainLayer[] layers = CreateLayers();
            Undo.RegisterCompleteObjectUndo(new Object[] { data, terrain }, "Bake After Rain road surface");
            data.SetHeights(0, 0, heights);
            data.terrainLayers = layers;
            data.SetAlphamaps(0, 0, paint);
            terrain.heightmapPixelError = 1.5f;
            data.SetBaseMapDirty();
            terrain.Flush();
            foreach (var control in data.alphamapTextures) EditorUtility.SetDirty(control);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            if (!EditorSceneManager.SaveScene(terrain.gameObject.scene))
                throw new InvalidOperationException("Could not save After Rain.");

            string summary = $"{changed} height samples, deepest cut {maxCut:F3} m, highest soil lip {maxLip:F3} m";
            Debug.Log("After Rain surface saved. " + summary, terrain);
            return summary;
        }

        private static TerrainLayer[] CreateLayers()
        {
            if (!AssetDatabase.IsValidFolder(LayerFolder)) AssetDatabase.CreateFolder(LocalFolder, "Terrain Layers");
            return new[]
            {
                LocalLayer(MountainLayers + "Moss and Grass", "Rain-darkened grass", 5.4f, .085f, .61f,
                    new Vector4(.60f, .82f, .54f, 1f)),
                LocalLayer(MountainLayers + "Mountain Earth", "Damp earth and litter", 5.8f, .14f, .66f,
                    new Vector4(.83f, .69f, .55f, 1f)),
                LocalLayer(ForestLayers + "DryEarth", "Wet stony track", 4.9f, .22f, .64f,
                    new Vector4(.65f, .49f, .39f, 1f)),
                LocalLayer(MountainLayers + "Wet Mountain Soil", "Churned brown mud", 4.1f, .33f, .60f,
                    new Vector4(.64f, .53f, .45f, 1f))
            };
        }

        private static TerrainLayer LocalLayer(string sourcePath, string name, float tile, float smoothness,
            float normalStrength, Vector4 tint)
        {
            string destination = LayerFolder + "/" + name + ".terrainlayer";
            var existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(destination);
            if (existing != null) return existing;
            var source = AssetDatabase.LoadAssetAtPath<TerrainLayer>(sourcePath + ".terrainlayer");
            if (source == null) throw new InvalidOperationException("Missing terrain layer " + sourcePath);
            var copy = Object.Instantiate(source);
            copy.name = name;
            copy.tileSize = Vector2.one * tile;
            copy.diffuseRemapMax = tint;
            copy.smoothnessSource = TerrainLayerSmoothnessSource.Constant;
            copy.smoothness = smoothness;
            copy.normalScale = normalStrength;
            AssetDatabase.CreateAsset(copy, destination);
            return copy;
        }

        private static int Index(float point, float origin, float size, int n) =>
            Mathf.Clamp(Mathf.FloorToInt((point - origin) * (n - 1) / size), 0, n - 2);

        private static Vector2 Point(Vector3 origin, Vector3 size, float x, float z, int divisions) =>
            new Vector2(origin.x + size.x * x / divisions, origin.z + size.z * z / divisions);
    }
}
