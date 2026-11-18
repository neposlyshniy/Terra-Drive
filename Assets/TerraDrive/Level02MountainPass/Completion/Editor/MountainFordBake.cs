using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;
using Creek = TerraDrive.Level02.Editor.MountainCreekArt;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static class MountainFordBake
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private const string WaterName = "Ford - existing shallow-water provider";
        private const string BanksName = "Creek - curved channel and banks";
        private const string EffectsName = "Ford wheel spray and wakes";
        private const float DepthForRendering = .40f;
        private const float HalfLength = 55.75f;
        private static Vector3 origin, roadDirection, downstream;
        private static Terrain terrain;
        private static float waterLevel;

        private static float Width(float u) =>
            Creek.Half(u) + .47f * (1f - G.Smooth(8, 16, Mathf.Abs(u)));

        private static Vector2 Coordinates(Vector3 world)
        {
            var delta = world - origin;
            return new Vector2(Vector3.Dot(delta, roadDirection), Vector3.Dot(delta, downstream));
        }

        private static Vector3 World(float cross, float along) => origin + cross * roadDirection + along * downstream;

        public static string Apply()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.name != "Level02_MountainPass")
                throw new InvalidOperationException("Open the Mountain Pass scene outside Play Mode.");
            if (GameObject.Find(EffectsName) != null)
                return "Ford already baked; use RebuildWater for visual or drag metadata changes.";

            Prepare();
            var bank = GameObject.Find(BanksName).transform;
            var oldBed = bank.Find("Gravel banks - same visible and collision mesh");
            oldBed.GetComponent<Renderer>().enabled = false;
            oldBed.GetComponent<Collider>().enabled = false;
            var ford = GameObject.Find(WaterName).GetComponent<RoadPuddle>();
            ford.transform.position = World(0, 0) + Vector3.up * (waterLevel - origin.y);
            ford.transform.rotation = Quaternion.LookRotation(downstream);
            ford.desiredDepth = .255f;
            ford.resistanceScale = 1.62f;
            ford.customWheelSpray = true;
            foreach (var reach in bank.GetComponentsInChildren<RoadPuddle>())
            {
                if (!reach.name.StartsWith("Creek reach ", StringComparison.Ordinal)) continue;
                reach.enabled = false;
                reach.GetComponent<Renderer>().enabled = false;
            }

            var changes = ShapeCrossing();
            SculptBanks();
            Physics.SyncTransforms();
            PlaceWettedStones(bank);
            Physics.SyncTransforms();
            BakeWater(ford, bank);

            var system = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            system.CollectPatches();
            var drag = Object.FindFirstObjectByType<RoadWaterResistance>();
            drag.waters = drag.waters.Where(w => w != null && w.enabled).ToArray();
            var effects = CompletionRoads.Group(EffectsName, bank).gameObject.AddComponent<MountainFordEffects>();
            effects.vehicle = drag.body;
            effects.creek = ford;
            effects.water = ford.GetComponent<MeshRenderer>();
            effects.downstream = downstream;
            effects.dropletMaterial = SprayMaterial();
            EditorUtility.SetDirty(terrain.terrainData);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return changes + " ford road vertices shaped; continuous water and contact effects installed.";
        }

        public static string RebuildWater()
        {
            Prepare();
            var ford = GameObject.Find(WaterName).GetComponent<RoadPuddle>();
            waterLevel = ford.transform.position.y;
            BakeWater(ford, GameObject.Find(BanksName).transform);
            var effects = Object.FindFirstObjectByType<MountainFordEffects>();
            if (effects != null) effects.dropletMaterial = SprayMaterial();
            AssetDatabase.SaveAssets();
            var scene = ford.gameObject.scene;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return "Rebaked the single water surface from the current colliders.";
        }

        private static void Prepare()
        {
            G.Design();
            terrain = CompletionSurvey.Terrain;
            origin = G.At(G.Ford);
            roadDirection = G.Forward(G.Ford);
            downstream = G.Right(G.Ford);
            waterLevel = origin.y + .106f;
            Physics.SyncTransforms();
        }

        private static Material SprayMaterial()
        {
            var baseMaterial = Object.FindFirstObjectByType<WheelSurfaceResponse>().dropletMaterial;
            var material = CompletionRoads.Save(new Material(baseMaterial) { name = "Ford wheel spray" },
                "Materials/Ford wheel spray.mat");
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Environment/OriginalWater/Textures/T_Particle_SplashDroplet.png"));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static float RoadDelta(float station, float side)
        {
            float distance = Mathf.Abs(station - G.Ford - .09f * side);
            float basin = -.152f * (1 - G.Smooth(.24f, 2.7f, distance));
            float bank = .154f * Mathf.Exp(-Mathf.Pow((distance - 3.33f) / 1.40f, 2));
            float taper = 1 - G.Smooth(6.4f, 8.4f, Mathf.Abs(station - G.Ford));
            return (basin + bank) * taper;
        }

        private static int ShapeCrossing()
        {
            var original = GameObject.Find("Road - continuous collidable ribbon");
            var section = original.GetComponentsInChildren<RoadSurfaceSection>()
                .Single(s => s.startDistance < G.Ford && s.endDistance > G.Ford);
            var filter = section.GetComponent<MeshFilter>();
            var mesh = Object.Instantiate(filter.sharedMesh);
            mesh.name = "Stone ford · existing road with local entry and exit";
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            int rowWidth = 17;
            int expected = (Mathf.RoundToInt((section.endDistance - section.startDistance) / G.Step) + 1) * rowWidth;
            if (vertices.Length != expected)
                throw new InvalidOperationException("Unexpected source road mesh grid.");
            int changed = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                float station = section.startDistance + i / rowWidth * G.Step;
                if (Mathf.Abs(station - G.Ford) >= 8.4f) continue;
                float side = (i % rowWidth / (rowWidth - 1f) * 2f - 1f) * (G.HalfWidth(station) + .8f);
                vertices[i].y += RoadDelta(station, side);
                float gradient = (RoadDelta(station + .06f, side) - RoadDelta(station - .06f, side)) / .12f;
                float crossGradient = (RoadDelta(station, side + .06f) - RoadDelta(station, side - .06f)) / .12f;
                normals[i] = (normals[i] - G.Forward(station) * gradient - G.Right(station) * crossGradient).normalized;
                changed++;
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            mesh = CompletionRoads.Save(mesh, "Meshes/Ford roadway.asset");
            filter.sharedMesh = mesh;
            var collider = section.GetComponent<MeshCollider>();
            collider.sharedMesh = null;
            collider.sharedMesh = mesh;

            var obstacles = GameObject.Find("Technical obstacles - 112 stones and 3 fallen logs");
            foreach (var stone in obstacles.transform.Cast<Transform>())
            {
                var renderer = stone.GetComponent<Renderer>();
                if (renderer == null) continue;
                var p = G.Project(renderer.bounds.center);
                if (Mathf.Abs(p.station - G.Ford) < 8.4f && p.distance < G.HalfWidth(p.station))
                    stone.position += Vector3.up * RoadDelta(p.station, p.lateral);
            }
            return changed;
        }

        private static void SculptBanks()
        {
            var data = terrain.terrainData;
            var positions = new[] { World(-8,-20), World(8,-20), World(-8,20), World(8,20) };
            var min = positions.Aggregate(Vector3.Min);
            var max = positions.Aggregate(Vector3.Max);
            var p0 = terrain.transform.position;
            var forest = GameObject.Find("Conifer forest - instanced LOD groups");
            var treeRoots = forest.GetComponentsInChildren<LODGroup>()
                .Select(t => t.transform.position)
                .Where(p => p.x >= min.x - 2 && p.x <= max.x + 2 && p.z >= min.z - 2 && p.z <= max.z + 2)
                .ToArray();
            float size = data.size.x;
            float ySize = data.size.y;
            int resolution = data.heightmapResolution;
            var (ix, iz, width, height) = Region(resolution - 1);
            var heights = data.GetHeights(ix, iz, width, height);
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                var p = p0 + new Vector3((ix + x) * size / (resolution - 1), 0, (iz + z) * size / (resolution - 1));
                var q = Coordinates(p);
                float lengthMask = 1 - G.Smooth(12, 19, Mathf.Abs(q.y));
                if (lengthMask <= 0) continue;
                float distance = Mathf.Abs(q.x - Creek.Centre(q.y));
                float mask = lengthMask * (1 - G.Smooth(Width(q.y), Width(q.y) + 2.4f, distance));
                if (mask <= 0f) continue;
                var projected = G.Project(p);
                mask *= G.Smooth(G.HalfWidth(projected.station) + .45f, G.HalfWidth(projected.station) + 1.55f, projected.distance);
                foreach (var tree in treeRoots)
                    mask *= G.Smooth(.85f, 2.1f, new Vector2(p.x - tree.x, p.z - tree.z).magnitude);
                float floor = waterLevel - .38f + .32f * Mathf.Pow(distance / (Width(q.y) + .7f), 1.9f);
                floor += (Mathf.PerlinNoise(q.x * 1.15f + 33, q.y * .56f + 71) - .5f) * .073f;
                float old = heights[z, x] * ySize + p0.y;
                heights[z, x] = (Mathf.Lerp(old, Mathf.Min(floor, old), mask) - p0.y) / ySize;
            }
            data.SetHeights(ix, iz, heights);

            int alphaSize = data.alphamapResolution;
            var (ax, az, aw, ah) = Region(alphaSize - 1);
            var colors = data.GetAlphamaps(ax, az, aw, ah);
            int rock = Array.FindIndex(data.terrainLayers, l => l.name == "Grey Rock");
            int damp = Array.FindIndex(data.terrainLayers, l => l.name == "Wet Mountain Soil");
            if (rock >= 0 && damp >= 0)
            {
                for (int z = 0; z < ah; z++)
                for (int x = 0; x < aw; x++)
                {
                    var p = p0 + new Vector3((ax + x) * size / (alphaSize - 1), 0, (az + z) * size / (alphaSize - 1));
                    var q = Coordinates(p);
                    float distance = Mathf.Abs(q.x - Creek.Centre(q.y));
                    float weight = (1 - G.Smooth(13, 20, Mathf.Abs(q.y))) *
                        (1 - G.Smooth(Width(q.y) - .18f, Width(q.y) + 2f, distance));
                    if (weight <= 0f) continue;
                    float stone = Mathf.Lerp(.38f,.76f, Mathf.PerlinNoise(q.x * .7f + 23, q.y * .55f + 51));
                    for (int layer = 0; layer < data.alphamapLayers; layer++)
                        colors[z, x, layer] *= 1 - weight;
                    colors[z, x, rock] += weight * stone;
                    colors[z, x, damp] += weight * (1 - stone);
                }
                data.SetAlphamaps(ax, az, colors);
            }
            terrain.Flush();

            (int ix, int iz, int width, int height) Region(int subdivisions)
            {
                int firstX = Mathf.Clamp(Mathf.FloorToInt((min.x - p0.x) / size * subdivisions), 0, subdivisions);
                int firstZ = Mathf.Clamp(Mathf.FloorToInt((min.z - p0.z) / size * subdivisions), 0, subdivisions);
                int lastX = Mathf.Clamp(Mathf.CeilToInt((max.x - p0.x) / size * subdivisions), firstX, subdivisions);
                int lastZ = Mathf.Clamp(Mathf.CeilToInt((max.z - p0.z) / size * subdivisions), firstZ, subdivisions);
                return (firstX, firstZ, lastX - firstX + 1, lastZ - firstZ + 1);
            }
        }

        private static void PlaceWettedStones(Transform bank)
        {
            var group = CompletionRoads.Group("Ford · wetted cobble clusters", bank);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_C.prefab")
                .GetComponentsInChildren<MeshFilter>().First();
            int count = 0;
            foreach (float u in new[] { -16.8f, -12.1f, -9.6f, -6.15f, -4.55f, 4.8f, 6.2f, 8.9f, 13.7f, 17.2f })
            {
                float side = count % 3 == 0 ? 1f : -1f;
                float x = Creek.Centre(u) + side * Width(u) * (.63f + .17f * Mathf.Sin(u));
                var p = World(x, u);
                var projected = G.Project(p);
                if (projected.distance < G.HalfWidth(projected.station) + 1.15f) continue;
                p.y = Ground(p, false) - .06f;
                var rock = CompletionRoads.Group("Partly submerged rock " + (++count), group);
                var mesh = source.sharedMesh;
                float size = .51f + .39f * Mathf.Abs(Mathf.Sin(u));
                rock.localScale = new Vector3(size / mesh.bounds.size.x, (.31f + size * .19f) /
                    mesh.bounds.size.y, size * .84f / mesh.bounds.size.z);
                rock.rotation = Quaternion.Euler(0, u * 32, 0);
                rock.position = p - rock.TransformVector(new Vector3(mesh.bounds.center.x, mesh.bounds.min.y, mesh.bounds.center.z));
                rock.gameObject.isStatic = true;
                rock.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                rock.gameObject.AddComponent<MeshRenderer>().sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
                rock.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
        }

        private static float Ground(Vector3 p, bool includeStones)
        {
            float ground = terrain.SampleHeight(p);
            int count = Physics.RaycastNonAlloc(p + Vector3.up * 9, Vector3.down, Hits, 20,
                ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                bool solid = hit.collider is TerrainCollider || hit.collider.TryGetComponent<RoadSurfaceSection>(out _);
                if (includeStones && hit.collider.name.StartsWith("Partly submerged rock", StringComparison.Ordinal))
                    solid = true;
                if (solid) ground = Mathf.Max(ground, hit.point.y);
            }
            return ground;
        }

        private static void BakeWater(RoadPuddle ford, Transform bank)
        {
            const int columns = 67, rows = 449;
            var radii = new Vector2(6.4f, HalfLength);
            ford.surveyRadii = radii;
            var grid = new float[columns * rows];
            var positions = new Vector3[grid.Length];
            var masks = new Color[grid.Length];
            var stones = bank.GetComponentsInChildren<MeshCollider>()
                .Where(c => c.name.Contains("stone") || c.name.Contains("rock"))
                .Select(c => Coordinates(c.bounds.center)).ToList();
            var obstacles = GameObject.Find("Technical obstacles - 112 stones and 3 fallen logs");
            stones.AddRange(obstacles.GetComponentsInChildren<MeshCollider>()
                .Where(c => Mathf.Abs(G.Project(c.bounds.center).station - G.Ford) < 4)
                .Select(c => Coordinates(c.bounds.center)));
            for (int z = 0; z < rows; z++)
            for (int x = 0; x < columns; x++)
            {
                int i = z * columns + x;
                var local = new Vector3(Mathf.Lerp(-radii.x,radii.x,x/(columns-1f)),0,
                    Mathf.Lerp(-radii.y,radii.y,z/(rows-1f)));
                positions[i] = local;
                var p = ford.transform.TransformPoint(local);
                var q = Coordinates(p);
                float cross = Mathf.Abs(q.x - Creek.Centre(q.y));
                float margin = Width(q.y) - cross;
                margin += (Mathf.PerlinNoise(q.x * 1.45f + 12, q.y * .96f + 17) - .5f) * .24f;
                float end = (HalfLength - Mathf.Abs(q.y)) * .10f;
                float nominal = Mathf.Min(margin * .34f, end);
                if (nominal < -.05f) { grid[i] = nominal; continue; }
                float depth = Mathf.Min(nominal, waterLevel - Ground(p, true));
                grid[i] = depth;
                float riffle = 0;
                if (depth > 0f)
                    foreach (var s in stones)
                    {
                        Vector2 d = q - s;
                        if (d.y < -.45f || d.y > 1.4f || Mathf.Abs(d.x) > .72f) continue;
                        riffle = Mathf.Max(riffle, (1 - G.Smooth(.16f,.67f,Mathf.Abs(d.x))) *
                            G.Smooth(-.45f,-.17f,d.y) * (1-G.Smooth(.15f,1.4f,d.y)));
                    }
                masks[i] = new Color(Mathf.Clamp01(depth / DepthForRendering), riffle, 0, 1);
            }

            var vertices = new List<Vector3>(grid.Length);
            var colors = new List<Color>(grid.Length);
            var uv = new List<Vector2>(grid.Length);
            var indices = new List<int>();
            var mapped = Enumerable.Repeat(-1,grid.Length).ToArray();
            var polygon = new int[4];
            for (int z = 0; z < rows - 1; z++)
            for (int x = 0; x < columns - 1; x++)
            {
                int a = z * columns + x, b = a + columns;
                Clip(a,b,a+1);
                Clip(a+1,b,b+1);
            }
            var mesh = new Mesh { name = "Mountain creek · continuous clipped water" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            const string meshFile = "Meshes/Ford continuous water.asset";
            var previous = AssetDatabase.LoadAssetAtPath<Mesh>(CompletionSurvey.Folder + "/" + meshFile);
            if (previous != null)
            {
                EditorUtility.CopySerialized(mesh, previous);
                Object.DestroyImmediate(mesh);
                mesh = previous;
                EditorUtility.SetDirty(mesh);
            }
            else mesh = CompletionRoads.Save(mesh, meshFile);
            var material = CompletionRoads.Save(new Material(Shader.Find("Terra Drive/Level02/Mountain Ford"))
                { name = "Moving mountain ford" }, "Materials/Moving mountain ford.mat");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Phantom Studios/AURW/Resources/Textures/WaterSmooth.png");
            material.SetTexture("_FlowNormal", normal);
            EditorUtility.SetDirty(material);
            ford.GetComponent<MeshFilter>().sharedMesh = mesh;
            ford.GetComponent<MeshRenderer>().sharedMaterial = material;
            ford.SetBakedDepths(columns, rows, radii, grid, .42f);
            EditorUtility.SetDirty(ford);

            int Add(Vector3 p, Color mask)
            {
                int i = vertices.Count;
                vertices.Add(p);
                uv.Add(new Vector2(p.x, p.z));
                colors.Add(mask);
                return i;
            }
            void Clip(int a, int b, int c)
            {
                int count = 0;
                Edge(c,a);
                Edge(a,b);
                Edge(b,c);
                for (int i=2; i<count; i++)
                {
                    indices.Add(polygon[0]);
                    indices.Add(polygon[i-1]);
                    indices.Add(polygon[i]);
                }
                void Edge(int from, int to)
                {
                    bool inside = grid[from] > .002f, next = grid[to] > .002f;
                    if (inside != next)
                    {
                        float f = (grid[from] - .002f) / (grid[from] - grid[to]);
                        polygon[count++] = Add(Vector3.Lerp(positions[from],positions[to],f), Color.black);
                    }
                    if (!next) return;
                    if (mapped[to] < 0) mapped[to] = Add(positions[to], masks[to]);
                    polygon[count++] = mapped[to];
                }
            }
        }
    }
}
