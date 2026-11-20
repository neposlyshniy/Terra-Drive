using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using TerraDrive.Level02.Completion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainPoolExtension
    {
        private const float Stretch = 1.23f;

        [MenuItem("Terra Drive/Level03/Extend existing muddy pools once")]
        public static string Apply()
        {
            var terrain = Terrain.activeTerrain;
            var water = Object.FindFirstObjectByType<MountainFordEffects>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || water == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || water.gameObject.scene != terrain.gameObject.scene ||
                terrain.gameObject.scene.isDirty || water.connectedPuddles == null || water.connectedPuddles.Length == 0)
                throw new InvalidOperationException("Open the saved, flooded After Rain scene.");
            var output = water.water.GetComponent<MeshFilter>().sharedMesh;
            if (output.name == "After Rain - extended existing water contours")
                throw new InvalidOperationException("The existing basins have already been extended.");

            var data = terrain.terrainData;
            var layout = new AfterRainLayout(terrain.transform.position, data.size);
            var pools = water.connectedPuddles.Select(p => new Survey(p, terrain, layout)).ToArray();
            var builder = new AfterRainWetBake.MudWaterMesh();
            int n = data.heightmapResolution;
            var original = data.GetHeights(0, 0, n, n);
            var extended = (float[,])original.Clone();
            foreach (var pool in pools) pool.StretchEnds(extended);

            Undo.RegisterCompleteObjectUndo(data, "Lengthen existing After Rain pool ends");
            data.SetHeights(0, 0, extended);
            terrain.Flush();
            try
            {
                foreach (var pool in pools) pool.Refit(builder);
                float originalLength = pools.Sum(p => p.BeforeLength), resultLength = pools.Sum(p => p.AfterLength);
                if (resultLength < originalLength * 1.06f || resultLength > originalLength * 1.23f)
                    throw new InvalidOperationException($"Pool lengths changed by {(resultLength / originalLength - 1f):P1}.");
            }
            catch
            {
                data.SetHeights(0, 0, original);
                terrain.Flush();
                throw;
            }

            foreach (var pool in pools) pool.SaveDepthGrid();
            Undo.RegisterCompleteObjectUndo(output, "Refit one shared water mesh");
            var updated = builder.Build();
            updated.name = "After Rain - extended existing water contours";
            EditorUtility.CopySerialized(updated, output);
            Object.DestroyImmediate(updated);
            EditorUtility.SetDirty(output);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(output);
            AssetDatabase.SaveAssetIfDirty(data);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            EditorSceneManager.SaveScene(terrain.gameObject.scene);
            return string.Join(" | ", pools.Select(p => p.Summary)) +
                $" | total {pools.Sum(p => p.BeforeLength):F2} -> {pools.Sum(p => p.AfterLength):F2} m";
        }

        private sealed class Survey
        {
            private readonly RoadPuddle pool;
            private readonly Terrain terrain;
            private readonly AfterRainLayout layout;
            private readonly int columns, rows;
            private readonly Vector2 radii;
            private readonly float originalDepth, centerZ;
            private readonly int seed;
            private readonly float[] heights;
            private readonly bool[] wet;
            private readonly int[] queue;
            private float afterDepth;
            internal float BeforeLength { get; }
            internal float AfterLength { get; private set; }
            internal string Summary => $"{pool.name}: {BeforeLength:F2} -> {AfterLength:F2} m, {originalDepth:F3} -> {afterDepth:F3} m deep";

            internal Survey(RoadPuddle pool, Terrain terrain, AfterRainLayout layout)
            {
                this.pool = pool;
                this.terrain = terrain;
                this.layout = layout;
                radii = pool.surveyRadii;
                columns = Mathf.CeilToInt(2f * radii.x / .15f) + 1;
                rows = Mathf.CeilToInt(2f * radii.y / .15f) + 1;
                heights = new float[columns * rows];
                wet = new bool[heights.Length];
                queue = new int[heights.Length];
                float start = float.PositiveInfinity, end = float.NegativeInfinity;
                for (int i = 0; i < heights.Length; i++)
                {
                    var local = Point(i);
                    float depth = OldDepth(pool.transform.TransformPoint(local));
                    if (depth > originalDepth) { originalDepth = depth; seed = i; }
                    if (depth <= .006f) continue;
                    start = Mathf.Min(start, local.z);
                    end = Mathf.Max(end, local.z);
                }
                if (originalDepth <= .03f || !float.IsFinite(start) || end <= start)
                    throw new InvalidOperationException("No original standing water in " + pool.name);
                centerZ = (start + end) * .5f;
                BeforeLength = end - start;
            }

            internal void StretchEnds(float[,] target)
            {
                var origin = terrain.transform.position;
                var scale = terrain.terrainData.heightmapScale;
                Quaternion yaw = pool.transform.rotation;
                Vector3 cross = yaw * Vector3.right, forward = yaw * Vector3.forward;
                Vector3 p = pool.transform.position;
                Vector3 extents = new(Mathf.Abs(cross.x) * radii.x + Mathf.Abs(forward.x) * radii.y, 0f,
                    Mathf.Abs(cross.z) * radii.x + Mathf.Abs(forward.z) * radii.y);
                int bound(float coordinate, float offset, float step, int limit) =>
                    Mathf.Clamp(Mathf.FloorToInt((coordinate - offset) / step), 0, limit - 1);
                for (int z = bound(p.z-extents.z, origin.z,scale.z,target.GetLength(0)); z <= bound(p.z+extents.z,origin.z,scale.z,target.GetLength(0)); z++)
                for (int x = bound(p.x-extents.x, origin.x,scale.x,target.GetLength(1)); x <= bound(p.x+extents.x,origin.x,scale.x,target.GetLength(1)); x++)
                {
                    var world = new Vector3(origin.x + scale.x*x, p.y, origin.z + scale.z*z);
                    if (!layout.Project(new Vector2(world.x,world.z), out float station, out float lateral)) continue;
                    float edge = AfterRainLayout.HalfWidth(station) - Mathf.Abs(lateral);
                    if (edge < .18f) continue;

                    var local = pool.transform.InverseTransformPoint(world);
                    float distance = Mathf.Abs(local.z - centerZ);
                    if (distance < .34f * BeforeLength || Mathf.Abs(local.x) >= radii.x || Mathf.Abs(local.z) >= radii.y - .2f) continue;
                    local.z = centerZ + (local.z - centerZ) / Stretch;
                    float sampled = OldDepth(pool.transform.TransformPoint(local));
                    if (sampled <= .001f) continue;
                    float blend = Smooth(.001f,.036f,sampled) * Smooth(.18f,.38f,edge) *
                        Smooth(.34f*BeforeLength,.48f*BeforeLength,distance);
                    float wanted = p.y - Mathf.Min(.72f*sampled, originalDepth) - origin.y;
                    float oldHeight = target[z,x]*terrain.terrainData.size.y;
                    target[z,x] = Mathf.Lerp(oldHeight, Mathf.Min(oldHeight,wanted), blend)/terrain.terrainData.size.y;
                }
            }

            internal void Refit(AfterRainWetBake.MudWaterMesh renderer)
            {
                float level = pool.transform.position.y;
                for (int i=0;i<heights.Length;i++) heights[i] = Ground(pool.transform.TransformPoint(Point(i)));
                if (!TerraDrive.Editor.RoadPuddleBaker.Flood(heights,columns,rows,seed,level,wet,queue,out int count) || count == 0)
                    throw new InvalidOperationException("The extended water would escape " + pool.name);
                float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
                for (int i=0;i<heights.Length;i++)
                {
                    var local = Point(i);
                    float depth = level - heights[i];
                    heights[i] = wet[i] ? depth : depth > 0f ? -.020f : Mathf.Max(depth,-.34f);
                    if (!wet[i]) continue;
                    afterDepth = Mathf.Max(afterDepth, depth);
                    if (depth <= .006f) continue;
                    var p = pool.transform.TransformPoint(local);
                    if (!layout.Project(new Vector2(p.x,p.z), out float s,out float lateral) || Mathf.Abs(lateral) > AfterRainLayout.HalfWidth(s))
                        throw new InvalidOperationException("Water outside the road at " + pool.name);
                    minZ = Mathf.Min(minZ,local.z);
                    maxZ = Mathf.Max(maxZ,local.z);
                }
                AfterLength = maxZ - minZ;
                if (!float.IsFinite(AfterLength) || AfterLength < BeforeLength - .08f || afterDepth > originalDepth + .009f)
                    throw new InvalidOperationException("Unexpected depth or length change in " + pool.name + ": " + Summary);
                renderer.Add(pool.transform.position,pool.transform.rotation,columns,rows,radii,heights,wet);
            }

            internal void SaveDepthGrid()
            {
                Undo.RecordObject(pool, "Refit extended contact footprint");
                pool.SetBakedDepths(columns,rows,radii,heights,.34f);
                EditorUtility.SetDirty(pool);
            }

            private Vector3 Point(int i) => TerraDrive.Editor.RoadPuddleBaker.Point(i,columns,rows,radii);
            private float Ground(Vector3 p) => terrain.SampleHeight(p) + terrain.transform.position.y;
            private float OldDepth(Vector3 p) { p.y = Ground(p); return pool.DepthAt(p); }
            private static float Smooth(float a, float b, float x) => Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,x));
        }
    }
}
