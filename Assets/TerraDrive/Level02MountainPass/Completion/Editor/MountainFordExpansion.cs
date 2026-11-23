using System;
using System.Linq;
using TerraDrive.Environment;
using TerraDrive.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Creek = TerraDrive.Level02.Editor.MountainCreekArt;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static partial class MountainFordBake
    {
        private const float ExpandedSurveyHalfWidth = 12.5f;
        private const float ExpandedSurveyHalfLength = 59f;
        private const float FordDepth = .29f;

        [MenuItem("Terra Drive/Level02/Expand existing ford")]
        public static void ExpandExisting()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.name != "Level02_MountainPass" || scene.isDirty)
                throw new InvalidOperationException("Open the saved Mountain Pass scene outside Play Mode.");
            Prepare();
            var ford = GameObject.Find(WaterName).GetComponent<RoadPuddle>();
            if (ford.surveyRadii.x >= ExpandedSurveyHalfWidth) return;
            if (!Mathf.Approximately(ford.surveyRadii.x, SurveyHalfWidth))
                throw new InvalidOperationException("Expected the previously fitted ford.");
            waterLevel = ford.transform.position.y;
            var banks = GameObject.Find(BanksName).transform;
            var road = GameObject.Find("Road - continuous collidable ribbon").transform;

            var objects = banks.GetComponentsInChildren<MeshCollider>()
                .Where(c => c.enabled && c.GetComponent<Renderer>() != null)
                .Select(c => (c.transform, site: c.bounds.center, former: Ground(c.bounds.center, false)))
                .ToArray();
            var forest = GameObject.Find("Conifer forest - instanced LOD groups");
            var trees = forest.GetComponentsInChildren<LODGroup>()
                .Where(t => TerrainWeight(Coordinates(t.transform.position)) > 0f)
                .Select(t => (t.transform, former: terrain.SampleHeight(t.transform.position))).ToArray();

            foreach (var section in road.GetComponentsInChildren<RoadSurfaceSection>())
                if (section.startDistance < G.Ford + 17f && section.endDistance > G.Ford - 17f)
                    FitRoad(section);
            Physics.SyncTransforms();
            FitTerrain();
            terrain.Flush();
            Physics.SyncTransforms();

            // Keep the existing stones and trees at their XZ locations, seated on the new bed.
            foreach (var entry in objects)
            {
                if (TerrainWeight(Coordinates(entry.site)) <= 0f) continue;
                float delta = Ground(entry.site, false) - entry.former;
                if (Mathf.Abs(delta) > .035f) entry.transform.position += Vector3.up * delta;
            }
            foreach (var tree in trees)
            {
                float delta = terrain.SampleHeight(tree.transform.position) - tree.former;
                if (Mathf.Abs(delta) > .035f) tree.transform.position += Vector3.up * delta;
            }
            Physics.SyncTransforms();
            ford.surveyRadii = new Vector2(ExpandedSurveyHalfWidth, ExpandedSurveyHalfLength);
            BakeWater(ford, banks);
            RepositionRiverAudio();
            EditorUtility.SetDirty(terrain.terrainData);
            AssetDatabase.SaveAssetIfDirty(terrain.terrainData);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static float ExpandedShore(Vector2 q)
        {
            float remaining = HalfLength - Mathf.Abs(q.y);
            float endTaper = Mathf.Lerp(.30f, 1f, G.Smooth(0f, 11f, remaining));
            float half = PreviousWidth(q.y) * 2.93f * endTaper;
            float centre = Creek.Centre(q.y);
            float variation = (Mathf.PerlinNoise(12 + q.y * .18f, q.x * .17f + 28) - .5f) * .36f;
            float bank = Mathf.Abs(q.x - centre) - half + variation;
            // Round the dry closure into the sides instead of joining at a right angle.
            const float rounding = .65f;
            float mix = Mathf.Max(rounding - Mathf.Abs(bank + remaining), 0f) / rounding;
            return Mathf.Max(bank, -remaining) + mix * mix * rounding * .25f;
        }

        private static float TerrainWeight(Vector2 q) => 1f - G.Smooth(1.1f, 5.15f, ExpandedShore(q));

        private static float ChannelHeight(Vector2 q)
        {
            float shore = ExpandedShore(q);
            float height = shore <= 0f
                ? -FordDepth * Mathf.Sin(Mathf.Clamp01(-shore / 4.75f) * Mathf.PI * .5f)
                : .228f * Mathf.Sin(Mathf.Clamp01(shore / 3.72f) * Mathf.PI * .5f);
            float gravel = (Mathf.PerlinNoise(32 + q.x * 1.1f, 61 + q.y * .94f) - .5f) * .039f
                * G.Smooth(.34f, 1.8f, Mathf.Abs(shore));
            return waterLevel + height + gravel;
        }

        private static void FitRoad(RoadSurfaceSection section)
        {
            var filter = section.GetComponent<MeshFilter>();
            var collider = section.GetComponent<MeshCollider>();
            var mesh = filter.sharedMesh;
            if (mesh != collider.sharedMesh) throw new InvalidOperationException("The ford must share its render and collision mesh.");
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var frame = filter.transform;
            bool touched = false;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = frame.TransformPoint(vertices[i]);
                float d = RoadDelta(p);
                if (Mathf.Abs(d) < .0001f) continue;
                touched = true;
                Vector3 n = frame.TransformDirection(normals[i]);
                float grade = Mathf.Max(.1f, n.y);
                Vector3 probeX = new(.085f, -.085f * n.x / grade, 0f);
                Vector3 probeZ = new(0f, -.085f * n.z / grade, .085f);
                float slopeX = (RoadDelta(p + probeX) - RoadDelta(p - probeX)) / .17f;
                float slopeZ = (RoadDelta(p + probeZ) - RoadDelta(p - probeZ)) / .17f;
                vertices[i] = frame.InverseTransformPoint(p + Vector3.up * d);
                normals[i] = frame.InverseTransformDirection((n - new Vector3(slopeX * n.y, 0, slopeZ * n.y)).normalized);
            }
            if (!touched) return;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            collider.sharedMesh = null;
            collider.sharedMesh = mesh;
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);

            float RoadDelta(Vector3 p)
            {
                var q = Coordinates(p);
                if (Mathf.Abs(q.x) > 16f || Mathf.Abs(q.y) > 8f) return 0f;
                // Preserve the profile outside the crossing and merge into its original road grade.
                float blend = TerrainWeight(q);
                if (blend == 0f) return 0f;
                float cobble = .018f * Mathf.Sin(q.x * 2.3f + q.y * 2.1f)
                    * G.Smooth(.38f, 1.7f, Mathf.Abs(ExpandedShore(q)));
                return (ChannelHeight(q) + cobble - p.y) * blend;
            }
        }

        private static void FitTerrain()
        {
            var data = terrain.terrainData;
            var corner = terrain.transform.position;
            var bounds = new Bounds(origin, Vector3.zero);
            foreach (float cross in new[] { -17f, 17f })
            foreach (float along in new[] { -63f, 63f })
                bounds.Encapsulate(World(cross, along));

            int cells = data.heightmapResolution - 1;
            var (region, step) = Region(cells, data.heightmapScale.x, data.heightmapScale.z);
            var h = data.GetHeights(region.x, region.y, region.width, region.height);
            for (int z = 0; z < region.height; z++)
            for (int x = 0; x < region.width; x++)
            {
                var p = GridPoint(region, step, x, z);
                var q = Coordinates(p);
                float blend = TerrainWeight(q);
                if (blend <= 0f) continue;
                float old = h[z, x] * data.size.y + corner.y;
                float target = ChannelHeight(q);
                var projection = G.Project(p);
                if (Mathf.Abs(projection.station - G.Ford) < 16f)
                {
                    float shoulder = G.HalfWidth(projection.station) - projection.distance;
                    target -= .14f * G.Smooth(-.60f, .32f, shoulder);
                }
                h[z, x] = (Mathf.Lerp(old, target, blend) - corner.y) / data.size.y;
            }
            data.SetHeights(region.x, region.y, h);

            int rock = Array.FindIndex(data.terrainLayers, l => l.name == "Grey Rock");
            int damp = Array.FindIndex(data.terrainLayers, l => l.name == "Wet Mountain Soil");
            if (rock < 0 || damp < 0) return;
            cells = data.alphamapResolution - 1;
            (region, step) = Region(cells, data.size.x / cells, data.size.z / cells);
            var colors = data.GetAlphamaps(region.x, region.y, region.width, region.height);
            for (int z = 0; z < region.height; z++)
            for (int x = 0; x < region.width; x++)
            {
                var q = Coordinates(GridPoint(region, step, x, z));
                float blend = .85f * (1f - G.Smooth(.10f, 1.75f, ExpandedShore(q)));
                if (blend <= 0f) continue;
                var gravel = Mathf.Lerp(.40f, .79f, Mathf.PerlinNoise(23 + q.x * .66f, 51 + q.y * .47f));
                for (int l = 0; l < data.alphamapLayers; l++) colors[z, x, l] *= 1f - blend;
                colors[z, x, rock] += blend * gravel;
                colors[z, x, damp] += blend * (1f - gravel);
            }
            data.SetAlphamaps(region.x, region.y, colors);

            (RectInt, Vector2) Region(int max, float dx, float dz)
            {
                int x0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.x - corner.x) / dx), 0, max);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((bounds.min.z - corner.z) / dz), 0, max);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.x - corner.x) / dx), x0, max);
                int z1 = Mathf.Clamp(Mathf.CeilToInt((bounds.max.z - corner.z) / dz), z0, max);
                return (new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1), new Vector2(dx, dz));
            }
            Vector3 GridPoint(RectInt area, Vector2 spacing, int x, int z) =>
                corner + new Vector3((area.x + x) * spacing.x, 0f, (area.y + z) * spacing.y);
        }

        private static void RepositionRiverAudio()
        {
            var library = Resources.Load<SceneAmbienceLibrary>("TerraDrive/SceneAmbienceLibrary");
            if (library == null) return;
            var profile = library.profiles.SingleOrDefault(p => p.sceneName == "Level02_MountainPass");
            if (profile == null) return;
            foreach (var layer in profile.layers)
            {
                float along;
                switch (layer.label)
                {
                    case "River upstream": along = -35f; break;
                    case "River at the ford": along = 0f; break;
                    case "River downstream": along = 35f; break;
                    default: continue;
                }
                var point = World(Creek.Centre(along), along);
                point.y = waterLevel + .18f;
                layer.position = point;
                layer.range = along == 0f ? 62f : 50f;
            }
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }
    }
}
