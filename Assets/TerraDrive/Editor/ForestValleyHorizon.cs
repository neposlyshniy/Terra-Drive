using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Editor
{
    public static class ForestValleyHorizon
    {
        private const string ScenePath = "Assets/Scenes/Level01_ForestValley.unity";
        private const string Folder = "Assets/TerraDrive/ForestValley/Horizon";
        private const string Pass = "Assets/TerraDrive/Level02MountainPass";
        internal const string GroupName = "Mountain horizon - distant scenery only";
        private const int Cells = 120;
        private const int Side = Cells + 1;

        // Windows of the existing Mountain Pass heightfield. Coordinates use that map's centre as zero.
        private static readonly Vector4[] SourceRidges =
        {
            new(102, 133, 398, 344),   // Northeast summit and descending shoulders
            new(-426, 54, -172, 311),  // Western ridgeline
            new(-387, -453, -82, -315), // Southern folded foothills
            new(80, -249, 382, 39),    // East-facing mountain spurs
            new(-172, 230, 177, 436)   // Rounded northern slopes
        };

        // Broad ridges overlap at their lower slopes while their high points sit at different distances.
        private static readonly Peak[] Peaks =
        {
            new(-121, -24, 59, 56, 43, 1, -26),
            new(-65, -30, 61, 34, 52, 2, 12),
            new(-9, -33, 49, 27, 38, 4, -16),
            new(48, -29, 56, 36, 46, 3, 19),
            new(113, -13, 51, 68, 49, 0, 33),
            new(126, 48, 44, 59, 35, 4, 159),
            new(119, 108, 46, 66, 59, 3, -11),
            new(133, 173, 52, 62, 43, 1, 20),
            new(113, 224, 58, 62, 62, 0, 36),
            new(64, 239, 54, 34, 47, 2, -9),
            new(6, 246, 52, 30, 34, 4, 15),
            new(-62, 235, 52, 41, 46, 3, 24),
            new(-114, 220, 58, 63, 60, 1, -36),
            new(-130, 158, 46, 66, 33, 4, 16),
            new(-122, 103, 48, 65, 51, 0, 10),
            new(-128, 45, 44, 61, 36, 2, -20)
        };

        [MenuItem("Tools/Terra Drive/Forest Valley/Place the mountain horizon")]
        public static void Place() => Debug.Log(Build());

        public static string Build()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath || scene.isDirty || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open saved Forest Valley outside Play Mode.");
            if (scene.GetRootGameObjects().Any(root => root.name == GroupName))
                throw new InvalidOperationException("The Forest Valley horizon is already placed.");
            var terrain = Find<Terrain>(scene);
            var route = Find<ForestRoute>(scene);
            var source = AssetDatabase.LoadAssetAtPath<TerrainData>(Pass + "/Terrain/MountainPass.asset");
            var rock = AssetDatabase.LoadAssetAtPath<TerrainLayer>(Pass + "/SurfaceArt/Layers/Grey Rock.terrainlayer");
            var moss = AssetDatabase.LoadAssetAtPath<TerrainLayer>(Pass + "/SurfaceArt/Layers/Moss and Grass.terrainlayer");
            var shader = Shader.Find("Terra Drive/Forest Horizon");
            if (terrain == null || route == null || source == null || rock == null || moss == null || shader == null)
                throw new InvalidOperationException("The level's terrain, route, or shared Mountain Pass assets are missing.");
            if (AssetDatabase.IsValidFolder(Folder))
                throw new InvalidOperationException("The horizon's output folder already exists.");

            var profiles = SourceRidges.Select(window => new Ridge(source, window)).ToArray();
            var terrainOrigin = terrain.transform.position;
            var terrainSize = terrain.terrainData.size;
            var trees = ForestStems(scene, terrain);
            var points = new Vector3[Side * Side];
            var rise = new float[points.Length];
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = z * Side + x;
                var p = terrainOrigin + new Vector3(x * terrainSize.x / Cells, 0f, z * terrainSize.z / Cells);
                float ground = terrain.SampleHeight(p) + terrainOrigin.y;
                float relief = Relief(new Vector2(p.x, p.z), profiles);
                if (relief > .5f)
                {
                    float edge = Mathf.Min(Mathf.Min(x, Cells - x), Mathf.Min(z, Cells - z)) * terrainSize.x / Cells;
                    float roadDistance = DistanceToRoute(route, p);
                    relief *= Ease(16f, 42f, roadDistance) * (1f - Ease(39f, 65f, edge));
                    relief *= VegetationClearance(trees, p);
                }
                rise[i] = relief;
                p.y = ground + relief - .39f;
                points[i] = p;
            }

            var normals = new Vector3[points.Length];
            var colors = new Color32[points.Length];
            for (int z = 0; z < Side; z++)
            for (int x = 0; x < Side; x++)
            {
                int i = z * Side + x;
                var dx = points[z * Side + Mathf.Min(x + 1, Cells)] - points[z * Side + Mathf.Max(x - 1, 0)];
                var dz = points[Mathf.Min(z + 1, Cells) * Side + x] - points[Mathf.Max(z - 1, 0) * Side + x];
                var normal = Vector3.Cross(dz, dx).normalized;
                normals[i] = normal;
                Vector3 p = points[i];
                float variation = .58f * Mathf.PerlinNoise(p.x * .046f + 68f, p.z * .052f + 27f) +
                    .42f * Mathf.PerlinNoise(p.x * .022f + 13f, p.z * .024f + 41f);
                float stony = Mathf.Clamp01(.84f * Ease(.72f, .95f, 1f - normal.y + .47f) +
                    .66f * Ease(14f, 58f, rise[i]) + (variation - .45f) * .49f);
                colors[i] = new Color(stony, variation, 0f, 1f);
            }

            AssetDatabase.CreateFolder("Assets/TerraDrive/ForestValley", "Horizon");
            var material = new Material(shader) { name = "Forest horizon - Mountain Pass rock and moss" };
            material.SetTexture("_Rock", rock.diffuseTexture);
            material.SetTexture("_Moss", moss.diffuseTexture);
            AssetDatabase.CreateAsset(material, Folder + "/Forest horizon.mat");

            var root = new GameObject(GroupName);
            Undo.RegisterCreatedObjectUndo(root, "Place Forest Valley mountain horizon");
            string[] sectors = { "Southwest", "South", "Southeast", "West", "Valley", "East", "Northwest", "North", "Northeast" };
            int rendered = 0, triangles = 0;
            for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                const int width = Cells / 3;
                string label = sectors[row * 3 + col];
                var mesh = MakeSector(label, col * width, row * width, width, points, normals, colors, rise);
                if (mesh == null) continue;
                AssetDatabase.CreateAsset(mesh, Folder + "/" + mesh.name + ".asset");
                var chunk = new GameObject(label + " ridges");
                chunk.transform.SetParent(root.transform, false);
                chunk.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = chunk.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                GameObjectUtility.SetStaticEditorFlags(chunk, StaticEditorFlags.OccludeeStatic);
                triangles += (int)mesh.GetIndexCount(0) / 3;
                rendered++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            return $"{rendered} cullable ridge sectors, {triangles} triangles, five terrain profiles from Mountain Pass.";
        }

        private static Mesh MakeSector(string name, int x0, int z0, int width,
            Vector3[] points, Vector3[] normals, Color32[] colors, float[] rise)
        {
            var vertices = new List<Vector3>();
            var vertexNormals = new List<Vector3>();
            var vertexColors = new List<Color32>();
            var indices = new List<int>();
            var mapped = new Dictionary<int, int>();
            for (int z = z0; z < z0 + width; z++)
            for (int x = x0; x < x0 + width; x++)
            {
                int i = z * Side + x;
                Add(i, i + Side, i + 1);
                Add(i + 1, i + Side, i + Side + 1);
            }
            if (indices.Count == 0) return null;
            var mesh = new Mesh { name = name + " mountain silhouette" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(vertexNormals);
            mesh.SetColors(vertexColors);
            mesh.SetTriangles(indices, 0);
            return mesh;

            void Add(int a, int b, int c)
            {
                if (Mathf.Max(rise[a], Mathf.Max(rise[b], rise[c])) <= .31f) return;
                indices.Add(Map(a));
                indices.Add(Map(b));
                indices.Add(Map(c));
            }
            int Map(int index)
            {
                if (mapped.TryGetValue(index, out int local)) return local;
                local = vertices.Count;
                mapped[index] = local;
                vertices.Add(points[index]);
                vertexNormals.Add(normals[index]);
                vertexColors.Add(colors[index]);
                return local;
            }
        }

        private static float Relief(Vector2 p, Ridge[] profiles)
        {
            float height = 0f;
            foreach (var peak in Peaks)
            {
                var v = p - peak.Center;
                if (Mathf.Abs(v.x) > peak.Radii.x + peak.Radii.y || Mathf.Abs(v.y) > peak.Radii.x + peak.Radii.y) continue;
                var q = new Vector2(v.x * peak.Cos - v.y * peak.Sin, v.x * peak.Sin + v.y * peak.Cos) / peak.Radii;
                float radius = q.magnitude;
                if (radius >= 1f) continue;
                float contour = 1f - Ease(.13f, 1f, radius);
                float form = profiles[peak.Profile].At(q);
                float shape = contour * Mathf.Lerp(.23f, 1.05f, form);
                // Use the higher ridge at overlaps, smoothing only the local saddle.
                float candidate = shape * peak.Height;
                if (candidate > .01f)
                    height = Mathf.Max(height, candidate) + Mathf.Min(height, candidate) * .13f;
            }
            return height;
        }

        private static float DistanceToRoute(ForestRoute route, Vector3 position)
        {
            Vector3 p = position - route.points[route.NearestIndex(position)];
            return Mathf.Sqrt(p.x * p.x + p.z * p.z);
        }

        private static Vector2[] ForestStems(Scene scene, Terrain terrain)
        {
            var points = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<LODGroup>())
                .Select(group => new Vector2(group.transform.position.x, group.transform.position.z)).ToList();
            foreach (var tree in terrain.terrainData.treeInstances)
            {
                var p = terrain.transform.position + Vector3.Scale(tree.position, terrain.terrainData.size);
                points.Add(new Vector2(p.x, p.z));
            }
            return points.ToArray();
        }

        private static float VegetationClearance(Vector2[] stems, Vector3 p)
        {
            float nearest = 100f;
            foreach (var stem in stems)
            {
                float x = p.x - stem.x, z = p.z - stem.y;
                nearest = Mathf.Min(nearest, x * x + z * z);
            }
            return Ease(1.7f, 8f, Mathf.Sqrt(nearest));
        }

        private static float Ease(float from, float to, float value) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));

        private static T Find<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().Select(root => root.GetComponentInChildren<T>()).FirstOrDefault(value => value != null);

        private sealed class Ridge
        {
            private const int Resolution = 33;
            private readonly float[,] samples = new float[Resolution, Resolution];
            internal Ridge(TerrainData source, Vector4 window)
            {
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                for (int z = 0; z < Resolution; z++)
                for (int x = 0; x < Resolution; x++)
                {
                    float u = .5f + Mathf.Lerp(window.x, window.z, x / (float)(Resolution - 1)) / source.size.x;
                    float v = .5f + Mathf.Lerp(window.y, window.w, z / (float)(Resolution - 1)) / source.size.z;
                    float y = source.GetInterpolatedHeight(u, v);
                    samples[z, x] = y;
                    min = Mathf.Min(min, y);
                    max = Mathf.Max(max, y);
                }
                for (int z = 0; z < Resolution; z++)
                for (int x = 0; x < Resolution; x++)
                    samples[z, x] = Mathf.InverseLerp(min, max, samples[z, x]);
            }

            internal float At(Vector2 p)
            {
                float x = (p.x * .5f + .5f) * (Resolution - 1);
                float z = (p.y * .5f + .5f) * (Resolution - 1);
                int ix = Mathf.Clamp((int)x, 0, Resolution - 2), iz = Mathf.Clamp((int)z, 0, Resolution - 2);
                return Mathf.Lerp(Mathf.Lerp(samples[iz, ix], samples[iz, ix + 1], x - ix),
                    Mathf.Lerp(samples[iz + 1, ix], samples[iz + 1, ix + 1], x - ix), z - iz);
            }
        }

        private readonly struct Peak
        {
            internal readonly Vector2 Center, Radii;
            internal readonly float Height, Cos, Sin;
            internal readonly int Profile;
            internal Peak(float x, float z, float rx, float rz, float height, int profile, float rotation)
            {
                Center = new Vector2(x, z);
                Radii = new Vector2(rx, rz);
                Height = height;
                Profile = profile;
                Cos = Mathf.Cos(rotation * Mathf.Deg2Rad);
                Sin = Mathf.Sin(rotation * Mathf.Deg2Rad);
            }
        }
    }
}
