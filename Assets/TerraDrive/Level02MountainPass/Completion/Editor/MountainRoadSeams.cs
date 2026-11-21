using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;
using SurfaceArt = TerraDrive.Level02.Editor.MountainSurfaceArt;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static class MountainRoadSeams
    {
        private const string ScenePath = "Assets/Scenes/Level02_MountainPass.unity";
        private const float BuriedMargin = .19f;

        private sealed class Ribbon
        {
            public readonly MeshFilter filter;
            public readonly MeshCollider collider;
            public readonly Mesh mesh;
            public readonly Vector3[] points, normals;
            public readonly Vector2[] coordinates;
            public readonly Vector3[] blends;
            public readonly Vector3[] primaryCover;
            public readonly bool[] moved;
            public float maxMove;
            private bool prepared;

            public Ribbon(RoadSurfaceSection section)
            {
                filter = section.GetComponent<MeshFilter>();
                collider = section.GetComponent<MeshCollider>();
                mesh = filter.sharedMesh;
                if (collider.sharedMesh != mesh)
                    throw new InvalidOperationException($"Different visible and collidable meshes on {section.name}.");
                points = mesh.vertices;
                normals = mesh.normals;
                coordinates = mesh.uv;
                blends = new Vector3[points.Length];
                primaryCover = new Vector3[points.Length];
                moved = new bool[points.Length];
            }

            public void Set(int index, Vector3 point, float groundBlend, float joinBlend, Vector3 cover)
            {
                float displacement = Mathf.Abs(point.y - points[index].y);
                maxMove = Mathf.Max(maxMove, displacement);
                moved[index] = displacement > .0005f;
                points[index] = point;
                blends[index] = new Vector3(groundBlend, joinBlend, .625f);
                primaryCover[index] = cover;
            }

            public void Prepare()
            {
                if (prepared || maxMove <= .0005f) return;
                prepared = true;
                mesh.vertices = points;
                mesh.RecalculateNormals();
                var calculated = mesh.normals;
                var triangles = mesh.triangles;
                var influence = new bool[points.Length];
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (moved[a] || moved[b] || moved[c]) influence[a] = influence[b] = influence[c] = true;
                }
                for (int i = 0; i < points.Length; i++)
                    if (influence[i])
                        normals[i] = calculated[i];
                mesh.RecalculateBounds();
                collider.sharedMesh = null;
                collider.sharedMesh = mesh;
            }

            public void Commit()
            {
                if (maxMove <= .0005f && !blends.Any(blend => blend.x > 0f || blend.y > 0f)) return;
                for (int i = 0; i < blends.Length; i++)
                    blends[i].z = .625f;
                mesh.normals = normals;
                mesh.SetUVs(1, blends);
                mesh.SetUVs(2, primaryCover);
                EditorUtility.SetDirty(mesh);
            }
        }

        [MenuItem("Terra Drive/Level02/Blend road seams and seat the shoulders")]
        private static void FromMenu() => Debug.Log(Bake());

        public static string Bake()
        {
            var scene = SceneManager.GetActiveScene();
            var terrain = Terrain.activeTerrain;
            var mainRoot = GameObject.Find("Road - continuous collidable ribbon");
            var branches = Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != ScenePath || scene.isDirty ||
                terrain == null || terrain.terrainData.terrainLayers.Length != 4 || mainRoot == null || branches.Length != 2)
                throw new InvalidOperationException("Open the saved Mountain Pass scene with both branches.");

            G.Design();
            var main = Ribbons(mainRoot);
            var branchRibbons = branches.ToDictionary(branch => branch, branch => Ribbons(branch.gameObject));
            if (main.Concat(branchRibbons.Values.SelectMany(ribbons => ribbons))
                .Any(ribbon => ribbon.mesh.HasVertexAttribute(VertexAttribute.TexCoord1)))
                return "The saved ribbons already have road seam data.";
            var mainMaterial = main[0].filter.GetComponent<MeshRenderer>().sharedMaterial;
            var branchMaterial = branchRibbons.Values.First()[0].filter.GetComponent<MeshRenderer>().sharedMaterial;
            BindMaterials(terrain, mainMaterial, branchMaterial);
            foreach (var ribbon in main)
            {
                ShapeMain(ribbon);
                ribbon.Prepare();
            }
            Physics.SyncTransforms();
            var foundation = new Bounds[main.Length];
            for (int i = 0; i < main.Length; i++) foundation[i] = main[i].collider.bounds;

            // Read the finished physical primary road first. Branch junctions taper
            // underneath it so the same surface owns visual depth and wheel contact.
            foreach (var pair in branchRibbons)
                foreach (var ribbon in pair.Value)
                    ShapeBranch(ribbon, pair.Key);

            var results = new List<string> { CommitGroup(main, "main") };
            results.AddRange(branchRibbons.Select(pair => CommitGroup(pair.Value, pair.Key.routeLabel)));
            Physics.SyncTransforms();
            AssetDatabase.SaveAssets();
            return string.Join(" | ", results);

            float Ground(Vector3 p) => terrain.SampleHeight(p) + terrain.transform.position.y;

            void ShapeMain(Ribbon ribbon)
            {
                for (int i = 0; i < ribbon.points.Length; i++)
                {
                    var p = ribbon.points[i];
                    float station = ribbon.coordinates[i].y * 4f;
                    float edge = Mathf.Abs(ribbon.coordinates[i].x * 2f - 1f);
                    float ford = 1f - Fade(G.Ford - 32, G.Ford - 26, station) + Fade(G.Ford + 26, G.Ford + 32, station);
                    if (ford <= 0f || edge < .72f) continue;
                    float ground = Ground(p);
                    float cap = Fade(.88f, 1, edge) * ford;
                    p.y = Mathf.Lerp(p.y, Mathf.Min(p.y, ground - BuriedMargin), cap);
                    float merge = Mathf.Max(Fade(.75f, .965f, edge),
                        Fade(.72f, .93f, edge) * (1 - Fade(-.05f, .32f, p.y - ground)));
                    ribbon.Set(i, p, merge * ford, 0f, default);
                }
            }

            void ShapeBranch(Ribbon ribbon, MountainAlternateRoute route)
            {
                float entranceSide = Mathf.Sign(G.Project(CompletionRoads.At(route, 41f)).lateral);
                float exitSide = Mathf.Sign(G.Project(CompletionRoads.At(route, route.Length - 46f)).lateral);
                // Current mesh coordinates are metres along and across the authored route.
                // Cache the centreline relationship per row, including subdivided rows.
                var centreAt = new Dictionary<float, float>();
                for (int i = 0; i < ribbon.points.Length; i++)
                {
                    var p = ribbon.points[i];
                    float s = ribbon.coordinates[i].y * 3f;
                    float lateral = ribbon.coordinates[i].x * 3f - 3.5f;
                    float across = Mathf.Abs(lateral);
                    float endDistance = Mathf.Min(s, route.Length - s);
                    float earth = Ground(p);
                    float bury = Fade(4.3f, 6.65f, across);
                    float blend = Fade(2.18f, 4.35f, across);
                    float mainBlend = 0f;
                    Vector3 cover = default;
                    if (endDistance < 54f)
                    {
                        if (!centreAt.TryGetValue(s, out float centreGap))
                        {
                            var centre = G.Project(CompletionRoads.At(route, s));
                            centreGap = centre.distance - G.HalfWidth(centre.station);
                            centreAt.Add(s, centreGap);
                        }
                        float side = s < route.Length * .5f ? entranceSide : exitSide;
                        var knot = G.Project(p);
                        float margin = knot.distance - G.HalfWidth(knot.station);
                        float signed = knot.lateral * side;
                        float wrongSide = (1 - Fade(-.45f, .45f, signed)) * (1 - Fade(41f, 52f, endDistance));
                        float beforeSplit = (1 - Fade(-1.0f, .60f, centreGap)) * Fade(2.07f, 3.38f, across);
                        float endCap = 1 - Fade(.4f, 3.8f, endDistance);
                        float retire = Mathf.Max(Mathf.Max(wrongSide, beforeSplit), endCap);
                        bury = Mathf.Max(bury, retire);
                        blend = Mathf.Max(blend, retire);
                        mainBlend = (1 - Fade(.12f, 1.6f, margin)) * (1 - retire);
                        cover = SurfaceArt.Cover(knot.station);

                        if (margin < 1.6f && mainBlend > .001f)
                        {
                            float mainHeight = PrimaryHeight(p);
                            float weight = 1f - Fade(.61f, 1.45f, margin);
                            if (float.IsNegativeInfinity(mainHeight))
                            {
                                var near = G.Surface(knot.station, Mathf.Sign(knot.lateral) * (G.HalfWidth(knot.station) + .66f));
                                mainHeight = Mathf.Max(Ground(near), PrimaryHeight(near));
                            }
                            float target = mainHeight - .043f;
                            p.y = Mathf.Lerp(p.y, Mathf.Min(p.y, target), weight);
                        }
                    }
                    p.y = Mathf.Lerp(p.y, Mathf.Min(p.y, earth - BuriedMargin), bury);
                    if (route.heavyMud)
                    {
                        // A high spot in the terrain pokes a few centimetres into
                        // the bank at the first turnoff. Seat that short edge above it.
                        float approach = Fade(26.1f, 27.7f, s) * (1 - Fade(30.3f, 32.15f, s));
                        float verge = Fade(.75f, 1.03f, -lateral) * (1 - Fade(1.82f, 2.65f, -lateral));
                        p.y = Mathf.Lerp(p.y, Mathf.Max(p.y, earth + .065f), approach * verge);
                        blend = Mathf.Max(blend, approach * Fade(1.32f, 1.92f, -lateral));
                    }
                    else
                    {
                        p.y = SeatReturnBank(s, lateral, p.y, earth);
                    }
                    // Where the two heightfields meet, both show the same terrain
                    // layer mix. Keep rut faces and dry tread away from the seam intact.
                    float atGround = (1f - Fade(.023f, .22f, p.y - earth)) * Fade(1.26f, 2.05f, across);
                    blend = Mathf.Max(blend, atGround);
                    ribbon.Set(i, p, blend, mainBlend, cover);
                }
            }

            float PrimaryHeight(Vector3 point)
            {
                float highest = float.NegativeInfinity;
                var ray = new Ray(point + Vector3.up * 9f, Vector3.down);
                for (int i = 0; i < main.Length; i++)
                {
                    var b = foundation[i];
                    if (point.x < b.min.x || point.x > b.max.x || point.z < b.min.z || point.z > b.max.z) continue;
                    if (main[i].collider.Raycast(ray, out var hit, 18f))
                        highest = Mathf.Max(highest, hit.point.y);
                }
                return highest;
            }

            string CommitGroup(Ribbon[] ribbons, string label)
            {
                var knots = new Dictionary<Vector3Int, Vector3>();
                foreach (var ribbon in ribbons)
                {
                    ribbon.Prepare();
                    for (int i = 0; i < ribbon.points.Length; i++)
                    {
                        float blend = ribbon.blends[i].x;
                        if (blend <= .001f && !ribbon.moved[i]) continue;
                        var p = ribbon.points[i];
                        var normal = ribbon.normals[i];
                        if (blend > .001f)
                        {
                            var uv = p - terrain.transform.position;
                            var baseNormal = terrain.terrainData.GetInterpolatedNormal(
                                uv.x / terrain.terrainData.size.x, uv.z / terrain.terrainData.size.z);
                            float land = 1 - Fade(.10f, .65f, Mathf.Abs(p.y - Ground(p)));
                            normal = Vector3.Lerp(normal, baseNormal, blend * land).normalized;
                        }
                        var key = Vector3Int.RoundToInt(p * 1000f);
                        knots.TryGetValue(key, out var sum);
                        knots[key] = sum + normal;
                    }
                }
                foreach (var ribbon in ribbons)
                {
                    for (int i = 0; i < ribbon.points.Length; i++)
                        if ((ribbon.blends[i].x > .001f || ribbon.moved[i]) &&
                            knots.TryGetValue(Vector3Int.RoundToInt(ribbon.points[i] * 1000f), out var sum))
                            ribbon.normals[i] = sum.normalized;
                    ribbon.Commit();
                }
                return $"{label}: {ribbons.Length} meshes, {ribbons.Sum(r => r.moved.Count(changed => changed))} seated vertices";
            }
        }

        private static Ribbon[] Ribbons(GameObject root) =>
            root.GetComponentsInChildren<RoadSurfaceSection>().Select(section => new Ribbon(section)).ToArray();

        private static float SeatReturnBank(float station, float lateral, float height, float ground)
        {
            // A shallow Terrain ridge crosses the inside of the second branch
            // just above its return to the main road.
            float along = Fade(276.5f, 277.9f, station) * (1f - Fade(281.55f, 283.2f, station));
            float across = Fade(-.25f, .14f, lateral) * (1f - Fade(1.43f, 2.18f, lateral));
            return Mathf.Lerp(height, Mathf.Max(height, ground + .063f), along * across);
        }

        private static void BindMaterials(Terrain terrain, Material primary, Material branch)
        {
            var data = terrain.terrainData;
            var layers = data.terrainLayers;
            var origin = terrain.transform.position;
            string[] properties = { "_GroundEarth", "_GroundRock", "_GroundGrass", "_GroundMud" };
            foreach (var material in new[] { primary, branch })
            {
                material.SetTexture("_GroundControl", data.alphamapTextures[0]);
                for (int i = 0; i < layers.Length; i++)
                    material.SetTexture(properties[i], layers[i].diffuseTexture);
                material.SetVector("_GroundRect", new Vector4(origin.x, origin.z, 1f / data.size.x, 1f / data.size.z));
                material.SetVector("_GroundScales", new Vector4(1f / layers[0].tileSize.x, 1f / layers[1].tileSize.x,
                    1f / layers[2].tileSize.x, 1f / layers[3].tileSize.x));
                material.SetVector("_GroundMudTint", layers[3].diffuseRemapMax);
                EditorUtility.SetDirty(material);
            }
            foreach (var slot in new[] { "_Gravel", "_Plate" })
                branch.SetTexture(slot, primary.GetTexture(slot));
            branch.SetTexture("_JoinStone", primary.GetTexture("_Stone"));
            branch.SetTexture("_JoinCoverage", primary.GetTexture("_CoverageMap"));
            foreach (var tint in new[] { "_GravelTint", "_PlateTint" })
                branch.SetColor(tint, primary.GetColor(tint));
            branch.SetColor("_JoinEarthTint", primary.GetColor("_EarthTint"));
            branch.SetColor("_JoinStoneTint", primary.GetColor("_StoneTint"));
            branch.SetVector("_JoinScales", primary.GetVector("_Scales"));
        }

        private static float Fade(float low, float high, float value) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(low, high, value));
    }
}
