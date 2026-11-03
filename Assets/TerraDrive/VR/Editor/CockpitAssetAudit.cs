using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Read-only mesh/rig measurements in vehicle metres, including baked skin and material parts.</summary>
    public static class CockpitAssetAudit
    {
        public static float[] V(Vector3 v) => new[] { v.x, v.y, v.z };
        public static object B(Bounds b) => new { min = V(b.min), max = V(b.max), size = V(b.size), center = V(b.center) };
        public static string Inspect()
        {
            var car = Object.FindFirstObjectByType<BasicCarController>();
            var xr = Object.FindFirstObjectByType<VehicleXRMode>();
            var visual = car.GetComponent<BuggyRigVisuals>();
            var all = new List<Vector3>(); var parts = new List<object>();
            var wheelPoints = new List<Vector3>();
            foreach (var renderer in car.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var baked = new Mesh();
                try
                {
                    renderer.BakeMesh(baked, true);
                    var vertices = baked.vertices;
                    var points = vertices.Select(p => car.transform.InverseTransformPoint(renderer.transform.TransformPoint(p))).ToArray();
                    all.AddRange(points);
                    parts.Add(new { cockpitIslands = CockpitIslands(points, renderer.sharedMesh.triangles) });
                    parts.Add(new { renderer.name, vertices = vertices.Length, bounds = B(BoundsOf(points)), mesh = renderer.sharedMesh.name,
                        bones = renderer.bones.Select(b => b == null ? "null" : b.name).ToArray() });
                    var materials = renderer.sharedMaterials;
                    for (int i = 0; i < renderer.sharedMesh.subMeshCount; i++)
                    {
                        var used = renderer.sharedMesh.GetTriangles(i).Distinct().Select(index => points[index]).ToArray();
                        parts.Add(new { material = i < materials.Length && materials[i] != null ? materials[i].name : "null", submesh = i, bounds = B(BoundsOf(used)) });
                    }
                    var weights = renderer.sharedMesh.boneWeights;
                    bool SteeringBone(int index) => index >= 0 && index < renderer.bones.Length && renderer.bones[index] != null
                        && (renderer.bones[index] == visual.steeringWheel || renderer.bones[index].IsChildOf(visual.steeringWheel));
                    for (int i = 0; i < weights.Length; i++)
                    {
                        var w = weights[i];
                        float influence = (SteeringBone(w.boneIndex0) ? w.weight0 : 0) + (SteeringBone(w.boneIndex1) ? w.weight1 : 0)
                            + (SteeringBone(w.boneIndex2) ? w.weight2 : 0) + (SteeringBone(w.boneIndex3) ? w.weight3 : 0);
                        if (influence > 0.5f) wheelPoints.Add(visual.steeringWheel.InverseTransformPoint(renderer.transform.TransformPoint(vertices[i])));
                    }
                }
                finally { Object.DestroyImmediate(baked); }
            }
            foreach (var filter in car.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null) all.AddRange(filter.sharedMesh.vertices.Select(p => car.transform.InverseTransformPoint(filter.transform.TransformPoint(p))));
            var parentScales = new List<object>();
            for (var t = xr.xrCamera.transform; t != null; t = t.parent)
                parentScales.Add(new { t.name, localScale = V(t.localScale), lossyScale = V(t.lossyScale), localPosition = V(t.localPosition) });
            var models = AssetDatabase.FindAssets("t:Model").Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray();
            var inventory = models.Select(path =>
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var avatars = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().ToArray();
                return new { path, humanAvatars = avatars.Count(a => a.isHuman), skinned = go != null ? go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length : 0,
                    armNames = go != null ? go.GetComponentsInChildren<Transform>(true).Where(t => new[] { "hand", "upperarm", "forearm", "mixamorig", "humerus" }.Any(s => t.name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)).Select(t => t.name).ToArray() : Array.Empty<string>() };
            }).ToArray();
            var wheelBounds = BoundsOf(wheelPoints);
            float radius = wheelPoints.Count == 0 ? 0 : wheelPoints.Max(p => new Vector2(p.y - wheelBounds.center.y, p.z - wheelBounds.center.z).magnitude);
            var rim = wheelPoints.Where(p => new Vector2(p.y - wheelBounds.center.y, p.z - wheelBounds.center.z).magnitude > radius * 0.9f).Select(p => p.x).OrderBy(x => x).ToArray();
            var rimCenter = new Vector3(rim.Length == 0 ? 0 : rim[rim.Length / 2], wheelBounds.center.y, wheelBounds.center.z);
            return Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                car = car.name, vehicleScale = V(car.transform.lossyScale), bounds = B(BoundsOf(all)), parts,
                seatEye = V(car.transform.InverseTransformPoint(xr.seatAnchor.seat.position)),
                wheelPivot = V(car.transform.InverseTransformPoint(visual.steeringWheel.position)), wheelLocalBounds = B(wheelBounds), wheelRadiusBoneLocal = radius,
                wheelRadiusMetres = visual.steeringWheel.TransformVector(Vector3.up * radius).magnitude,
                rimCenterBoneLocal = V(rimCenter), rimCenterVehicleLocal = V(car.transform.InverseTransformPoint(visual.steeringWheel.TransformPoint(rimCenter))),
                eyeToRimMetres = Vector3.Distance(xr.seatAnchor.seat.position, visual.steeringWheel.TransformPoint(rimCenter)),
                parentScales,
                colliders = car.GetComponentsInChildren<Collider>(true).Select(c => new { c.name, type = c.GetType().Name, c.enabled, bounds = B(c.bounds) }).ToArray(),
                models = inventory, animations = AssetDatabase.FindAssets("t:AnimationClip").Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray(),
                humanoidAvatars = AssetDatabase.FindAssets("t:Avatar").Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray()
            });
        }
        private static Bounds BoundsOf(IEnumerable<Vector3> points)
        {
            var list = points.ToArray(); if (list.Length == 0) return default;
            var b = new Bounds(list[0], Vector3.zero); foreach (var p in list) b.Encapsulate(p); return b;
        }
        private static object[] CockpitIslands(Vector3[] vertices, int[] triangles)
        {
            var parent = Enumerable.Range(0, vertices.Length).ToArray();
            int Root(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
            void Join(int a, int b) { a = Root(a); b = Root(b); if (a != b) parent[b] = a; }
            var welded = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < vertices.Length; i++)
            {
                var p = vertices[i]; var key = new Vector3Int(Mathf.RoundToInt(p.x * 10000), Mathf.RoundToInt(p.y * 10000), Mathf.RoundToInt(p.z * 10000));
                if (welded.TryGetValue(key, out var other)) Join(i, other); else welded.Add(key, i);
            }
            for (int i = 0; i < triangles.Length; i += 3) { Join(triangles[i], triangles[i + 1]); Join(triangles[i], triangles[i + 2]); }
            return Enumerable.Range(0, vertices.Length).GroupBy(Root).Where(g => g.Count() >= 20).Select(g => new { count = g.Count(), bounds = BoundsOf(g.Select(i => vertices[i])) })
                .Where(g => Mathf.Abs(g.bounds.center.x) < 0.65f && g.bounds.center.z > -1.5f && g.bounds.center.z < 0.7f && g.bounds.size.z < 2 && g.bounds.size.x < 1.5f)
                .Select(g => (object)new { g.count, bounds = B(g.bounds) }).ToArray();
        }
    }
}
