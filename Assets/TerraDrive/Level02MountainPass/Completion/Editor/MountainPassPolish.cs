using System;
using System.Collections.Generic;
using System.IO;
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
    public static class MountainPassPolish
    {
        private static readonly float[] ForestMudStations = { 43f, 109f, 169f, 224f, 267f };
        private static readonly RaycastHit[] HitBuffer = new RaycastHit[32];

        private struct Vertex
        {
            public Vector3 point;
            public Vector2 uv;
            public Color blend;
            public float clearance;
        }

        public static string Apply()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.name != "Level02_MountainPass" || EditorApplication.isPlaying)
                throw new InvalidOperationException("Open Mountain Pass outside Play Mode.");

            G.Design();
            CompletionRoads.Materials();
            var terrain = CompletionSurvey.Terrain;
            var mainRoad = GameObject.Find("Road - continuous collidable ribbon").transform;
            var system = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            var areas = system.transform.Find("Alternative surface areas - editable");
            if (areas.Find("Polish - local mud bands") != null)
                throw new InvalidOperationException("The local polish has already been baked.");

            var branchMaterial = BranchMaterial();
            var paths = Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            var additions = CompletionRoads.Group("Polish - local mud bands", areas);
            var before = paths.ToDictionary(p => p.routeLabel, p => JsonUtility.ToJson(p));
            foreach (var path in paths)
            {
                foreach (var patch in areas.GetComponentsInChildren<RoadSurfacePatch>())
                {
                    bool wetRut = patch.name.StartsWith("Deep wet ruts ");
                    bool forestSoil = patch.name.StartsWith("Forest soil ");
                    if (path.heavyMud ? !wetRut : !forestSoil) continue;
                    patch.roadRoot = path.transform;
                    if (forestSoil) patch.intensity *= .55f;
                }
                if (!path.heavyMud) AddForestMud(path, additions);
                foreach (var filter in path.GetComponentsInChildren<MeshFilter>()
                    .Where(f => f.name.StartsWith("Trail ribbon ")))
                    RefineRibbon(path, filter, terrain, mainRoad, branchMaterial);
            }
            if (paths.Any(p => before[p.routeLabel] != JsonUtility.ToJson(p)))
                throw new InvalidOperationException("An authored route definition changed.");

            Physics.SyncTransforms();
            var first = paths.Single(p => p.heavyMud);
            var second = paths.Single(p => !p.heavyMud);
            var guards = AddSafety(first, terrain);
            RefineWater(second, system, areas, terrain);
            system.CollectPatches();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return "Both route definitions identical. Safety clusters: " + guards;
        }

        private static Material BranchMaterial()
        {
            var material = new Material(Shader.Find("Terra Drive/Level02/Mountain Road"))
            {
                name = "Mixed forest earth and mud",
                enableInstancing = true
            };
            material.SetTexture("_Earth", CompletionRoads.Earth.GetTexture("_BaseMap"));
            material.SetTexture("_EarthNormal", CompletionRoads.Earth.GetTexture("_BumpMap"));
            material.SetTexture("_Stone", CompletionRoads.Mud.GetTexture("_BaseMap"));
            material.SetTexture("_StoneNormal", CompletionRoads.Mud.GetTexture("_BumpMap"));
            material.SetTexture("_Shoulder", CompletionRoads.Earth.GetTexture("_BaseMap"));
            material.SetTexture("_ShoulderNormal", CompletionRoads.Earth.GetTexture("_BumpMap"));
            material.SetColor("_EarthTint", new Color(.85f, .82f, .75f));
            material.SetColor("_StoneTint", new Color(.74f, .68f, .57f));
            material.SetVector("_Scales", new Vector4(.6f, 1f, .64f, .3f));
            return CompletionRoads.Save(material, "Materials/Mixed branch earth.mat");
        }

        private static void AddForestMud(MountainAlternateRoute path, Transform root)
        {
            foreach (float station in ForestMudStations)
            {
                var patch = CompletionRoads.Group("Forest mud " + station, root).gameObject.AddComponent<RoadSurfacePatch>();
                patch.transform.SetPositionAndRotation(CompletionRoads.At(path, station),
                    Quaternion.LookRotation(Vector3.ProjectOnPlane(CompletionRoads.Forward(path, station), Vector3.up)));
                patch.roadRoot = path.transform;
                patch.radii = new Vector2(2.85f, 10f);
                patch.cover = RoadCover.Mud;
                patch.response = CompletionRoads.Deep;
                patch.intensity = .9f;
                patch.feather = .49f;
                patch.irregularity = .19f;
                patch.seed = (int)station;
            }
        }

        private static void RefineRibbon(MountainAlternateRoute path, MeshFilter filter, Terrain terrain,
            Transform mainRoad, Material material)
        {
            var source = filter.sharedMesh;
            var points = source.vertices;
            var uv = source.uv;
            const int columns = 31;
            var grid = new Vertex[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                float station = uv[i].y * 3f;
                float side = (i % columns - 15) * .5f;
                float width = Mathf.Abs(side);
                float rough = Mathf.PerlinNoise(station * .32f + 127f, side * 1.7f);
                var nearest = G.Project(p);
                float mainMargin = nearest.distance - G.HalfWidth(nearest.station);
                float earth = terrain.SampleHeight(p);
                float dryShoulder = G.Smooth(2.3f, 6.9f, width);
                if (width > 2.5f)
                    p.y = Mathf.Lerp(p.y, earth - .28f, G.Smooth(2.5f, 7.35f, width));

                if (path.heavyMud && width <= 2.5f)
                {
                    float gate = G.Smooth(35, 52, station) * (1 - G.Smooth(216, 229, station))
                        * G.Smooth(1.8f, 4f, mainMargin);
                    gate *= G.Smooth(5, 8, Mathf.Abs(station - 84));
                    float rut = Mathf.Exp(-Mathf.Pow((width - 1.05f - .06f * Mathf.Sin(station * .17f)) / .43f, 2));
                    float climb = G.Smooth(105, 119, station) * (1 - G.Smooth(197, 212, station));
                    float broken = (.036f + .028f * climb) * (rough - .5f) - (.028f + .022f * climb) * rut;
                    p.y = Mathf.Lerp(p.y, Mathf.Max(earth + .019f, p.y + broken), gate);
                }

                if (mainMargin < 1.45f && (path.heavyMud || width > 2.5f || mainMargin < .32f))
                {
                    var roadPoint = G.Surface(nearest.station, nearest.lateral);
                    float mainY = Ground(roadPoint, terrain, mainRoad);
                    // Join below the existing ribbon where they overlap. Become coplanar
                    // only at the buried edge, where terrain covers both surfaces.
                    p.y = Mathf.Lerp(mainY - .055f, p.y, G.Smooth(.26f, 1.45f, mainMargin));
                }

                float wet = path.heavyMud ? .62f + .22f * Mathf.Sin(station * .108f) + .28f * (rough - .5f)
                    : ForestMudStations.Max(s => 1f - G.Smooth(3f, 10f + rough * 2f, Mathf.Abs(s - station)));
                float grooves = Mathf.Exp(-Mathf.Pow((width - 1.05f - .09f * Mathf.Sin(station * .3f)) / .49f, 2));
                wet *= G.Smooth(1.45f, 4.5f, mainMargin) * (1 - G.Smooth(1.48f + .32f * rough, 2.95f, width));
                wet *= .60f + .53f * grooves;
                grid[i] = new Vertex { point = p, uv = uv[i], clearance = mainMargin + .08f,
                    blend = new Color(0, Mathf.Clamp01(wet), 0, .5f * dryShoulder) };
            }

            var vertices = new List<Vector3>(points.Length);
            var colors = new List<Color>(points.Length);
            var tex = new List<Vector2>(points.Length);
            var indices = new List<int>();
            foreach (var v in grid) Push(v);
            for (int i = 0; i < grid.Length - columns; i++)
            {
                if (i % columns == columns - 1) continue;
                Clip(i, i + columns, i + 1);
                Clip(i + 1, i + columns, i + columns + 1);
            }
            source.SetVertices(vertices);
            source.SetColors(colors);
            source.SetUVs(0, tex);
            source.subMeshCount = 1;
            source.SetTriangles(indices, 0);
            source.RecalculateNormals();
            source.RecalculateBounds();
            var collider = filter.GetComponent<MeshCollider>();
            collider.sharedMesh = null;
            collider.sharedMesh = source;
            filter.GetComponent<MeshRenderer>().sharedMaterials = new[] { material };
            EditorUtility.SetDirty(source);

            int Push(Vertex v)
            {
                int index = vertices.Count;
                vertices.Add(v.point); colors.Add(v.blend); tex.Add(v.uv);
                return index;
            }
            void Clip(int a, int b, int c)
            {
                if (grid[a].clearance >= 0 && grid[b].clearance >= 0 && grid[c].clearance >= 0)
                { indices.Add(a); indices.Add(b); indices.Add(c); return; }
                if (grid[a].clearance < 0 && grid[b].clearance < 0 && grid[c].clearance < 0) return;
                var polygon = new List<int>(4);
                Edge(c, a); Edge(a, b); Edge(b, c);
                for (int j = 2; j < polygon.Count; j++)
                { indices.Add(polygon[0]); indices.Add(polygon[j - 1]); indices.Add(polygon[j]); }
                void Edge(int from, int to)
                {
                    var p = grid[from]; var q = grid[to];
                    if ((p.clearance >= 0) != (q.clearance >= 0))
                    {
                        float f = p.clearance / (p.clearance - q.clearance);
                        polygon.Add(Push(new Vertex { point = Vector3.Lerp(p.point,q.point,f),
                            blend = Color.Lerp(p.blend,q.blend,f), uv = Vector2.Lerp(p.uv,q.uv,f) }));
                    }
                    if (q.clearance >= 0) polygon.Add(to);
                }
            }
        }

        private static float Ground(Vector3 point, Terrain terrain, Transform onlyRoad = null)
        {
            float y = onlyRoad == null ? terrain.SampleHeight(point) : float.NegativeInfinity;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * 12, Vector3.down, HitBuffer, 30, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var h = HitBuffer[i];
                if (onlyRoad != null ? h.collider.transform.IsChildOf(onlyRoad)
                    : h.collider is TerrainCollider || h.collider.TryGetComponent<RoadSurfaceSection>(out _))
                    y = Mathf.Max(y, h.point.y);
            }
            return float.IsNegativeInfinity(y) ? point.y : y;
        }

        private static string AddSafety(MountainAlternateRoute path, Terrain terrain)
        {
            var root = CompletionRoads.Group("Polish - broken rock verge", path.transform);
            var sample = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_C.prefab")
                .GetComponentsInChildren<MeshFilter>().First();
            int count = 0;
            // The depression lies between A 166–190 and main stations 150–174.
            foreach (float s in new[] { 165f, 169f, 173f, 177f, 181f, 185f, 189f })
            {
                var p = CompletionRoads.At(path, s);
                var other = G.At(G.Project(p).station);
                Make(p, other, 3.65f, s);
            }
            foreach (float s in new[] { 151f, 155f, 159f, 163f, 167f, 171f })
            {
                var p = G.At(s);
                var other = path.points.OrderBy(v=>new Vector2(v.x-p.x,v.z-p.z).sqrMagnitude).First();
                Make(p, other, G.HalfWidth(s)+1.15f, s);
            }
            // Probe the outside shoulders of the original hairpins. Only guard verified
            // drops, beyond the road's existing shoulder and away from the new branch.
            foreach (float station in new[] { 284f, 291f, 297f, 304f, 312f, 369f, 377f, 385f, 394f, 404f })
            foreach (int side in new[] { -1, 1 })
            {
                var p = G.At(station);
                var dir = G.Right(station) * side;
                float margin = G.HalfWidth(station);
                var edge = p + dir * (margin + 1.2f);
                var beyond = p + dir * (margin + 4f);
                if (terrain.SampleHeight(edge) - terrain.SampleHeight(beyond) > 1.9f)
                    Make(p, p + dir * 10, margin + 1.45f, station);
            }
            return count + " collidable rocks";

            void Make(Vector3 from, Vector3 toward, float offset, float seed)
            {
                var direction = Vector3.ProjectOnPlane(toward - from, Vector3.up).normalized;
                var p = from + direction * offset;
                var original = G.Project(p);
                if (original.distance < G.HalfWidth(original.station) + .98f ||
                    path.points.Any(v => new Vector2(v.x-p.x,v.z-p.z).sqrMagnitude < 3.35f*3.35f)) return;
                p.y = Ground(p, terrain) - .18f;
                var rock = CompletionRoads.Group("Embedded verge rock " + (++count), root);
                rock.rotation = Quaternion.Euler(0, seed * 89f, 0);
                var mesh = sample.sharedMesh;
                var size = new Vector3(1.95f, 1.10f + .23f * Mathf.Sin(seed), 1.65f);
                rock.localScale = new Vector3(size.x/mesh.bounds.size.x,size.y/mesh.bounds.size.y,size.z/mesh.bounds.size.z);
                rock.position = p - rock.TransformVector(new Vector3(mesh.bounds.center.x,mesh.bounds.min.y,mesh.bounds.center.z));
                rock.gameObject.isStatic = true;
                rock.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                rock.gameObject.AddComponent<MeshRenderer>().sharedMaterials = sample.GetComponent<MeshRenderer>().sharedMaterials;
                var collider = rock.gameObject.AddComponent<BoxCollider>();
                collider.center = mesh.bounds.center;
                collider.size = mesh.bounds.size * .79f;
            }
        }

        private static void RefineWater(MountainAlternateRoute second,
            RoadSurfaceSystem system, Transform areas, Terrain terrain)
        {
            var drag = Object.FindFirstObjectByType<RoadWaterResistance>();
            var creekOrigin = G.At(G.Ford);
            var across = G.Forward(G.Ford);
            var along = G.Right(G.Ford);
            var riverMaterial = AssetDatabase.LoadAssetAtPath<Material>(CompletionSurvey.Folder + "/Materials/Polished creek.mat");
            if (riverMaterial == null)
                riverMaterial = CompletionRoads.Save(new Material(AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/TerraDrive/Level02MountainPass/SurfaceArt/Materials/Flowing Creek.mat")),
                    "Materials/Polished creek.mat");
            riverMaterial.SetColor("_WaterColor", new Color(.33f,.37f,.29f,.93f));
            riverMaterial.SetFloat("_SkyReflection", .32f);
            riverMaterial.SetFloat("_RippleStrength", .145f);
            CompletionRoads.Water.SetColor("_WaterColor",new Color(.32f,.205f,.103f,.97f));
            CompletionRoads.Water.SetFloat("_SkyReflection", .09f);
            CompletionRoads.Water.SetFloat("_FlowSpeed", .02f);
            CompletionRoads.Water.SetFloat("_RippleStrength", .07f);
            EditorUtility.SetDirty(riverMaterial);
            EditorUtility.SetDirty(CompletionRoads.Water);

            foreach (var water in system.GetComponentsInChildren<RoadPuddle>())
            {
                bool river = water.name.StartsWith("Ford") || water.name.StartsWith("Creek");
                var relative = "Meshes/Polished " + water.name + ".asset";
                if (river)
                {
                    CompletionRoads.BakePuddle(water, riverMaterial, relative, point =>
                    {
                        var d = point - creekOrigin;
                        float u = Vector3.Dot(d, along), x = Vector3.Dot(d, across);
                        return (Creek.Half(u) - Mathf.Abs(x - Creek.Centre(u))) * .19f;
                    });
                }
                else
                {
                    var radii = water.surveyRadii;
                    CompletionRoads.BakePuddle(water, CompletionRoads.Water, relative,
                        point => PuddleShape(water, radii, point));
                }
            }

            // Add only to naturally level portions of an existing wheel rut on B.
            var selected = new List<float>();
            foreach (float target in new[] { 109f, 169f, 224f })
            {
                var candidates = Enumerable.Range((int)target - 6, 13).Select(s => (float)s)
                    .Select(s =>
                    {
                        var p = CompletionRoads.At(second, s);
                        var f = Vector3.ProjectOnPlane(CompletionRoads.Forward(second, s), Vector3.up).normalized;
                        p += Vector3.Cross(Vector3.up, f) * (selected.Count % 2 == 0 ? -1.04f : 1.04f);
                        p.y = Ground(p, terrain);
                        float uneven = Mathf.Abs(Ground(p + f * .9f, terrain) - Ground(p - f * .9f, terrain));
                        return (s, p, f, uneven);
                    }).Where(c=>c.uneven < .07f).OrderBy(c=>c.uneven).ToArray();
                if (candidates.Length == 0) continue;
                var c = candidates[0];
                var puddle = CompletionRoads.Group("Polished forest rut " + c.s, areas).gameObject.AddComponent<RoadPuddle>();
                puddle.transform.SetPositionAndRotation(c.p + Vector3.up * .035f, Quaternion.LookRotation(c.f));
                puddle.surveyRadii = new Vector2(.51f,1.35f);
                puddle.desiredDepth = .035f;
                puddle.resistanceScale = .7f;
                CompletionRoads.BakePuddle(puddle, CompletionRoads.Water, "Meshes/" + puddle.name + ".asset",
                    point => PuddleShape(puddle, puddle.surveyRadii, point));
                selected.Add(c.s);
            }
            drag.waters = system.GetComponentsInChildren<RoadPuddle>();
            EditorUtility.SetDirty(drag);
        }

        private static float PuddleShape(RoadPuddle water, Vector2 radii, Vector3 point)
        {
            var p = water.transform.InverseTransformPoint(point);
            float x = p.x / radii.x, z = p.z / radii.y;
            float noise = Mathf.PerlinNoise(point.x * 3.1f, point.z * 2.2f) - .5f;
            return (.91f - x * x - z * z + .32f * noise) * .13f;
        }
    }
}

