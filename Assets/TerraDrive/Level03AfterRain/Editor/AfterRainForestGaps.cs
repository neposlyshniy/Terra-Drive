using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainForestGaps
    {
        private const float Step = .54f;
        private const float BuggyRadius = 1.28f;
        private const float AllowedVergeSpan = 26f;

        [MenuItem("Terra Drive/Level03/Fill remaining off-road gaps with trees")]
        public static string Apply()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            var stones = GameObject.Find(AfterRainThickets.RockGroup);
            var verge = GameObject.Find("After Rain - roadside trunks");
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null || stones == null || verge == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || terrain.gameObject.scene != route.gameObject.scene ||
                terrain.gameObject.scene.isDirty)
                throw new InvalidOperationException("Open the saved Level03 thickets before filling off-road gaps.");

            var data = terrain.terrainData;
            var trees = data.treeInstances.ToList();
            int before = trees.Count;
            var field = new FloorPlan(terrain, route, trees, stones.GetComponentsInChildren<BoxCollider>(),
                verge.GetComponentsInChildren<CapsuleCollider>());
            var random = new System.Random(81729);
            float first = field.SpanningGaps().Select(g => g.Span).DefaultIfEmpty().Max();
            // Any remaining long component meets the road in more than one place. Fill selected
            // gaps where a buggy can enter it, using visible saplings between existing stems.
            for (int pass = 0; pass < 3; pass++)
            {
                var gaps = field.SpanningGaps().Where(g => g.Span > AllowedVergeSpan).ToArray();
                if (gaps.Length == 0) break;
                int count = trees.Count;
                foreach (var gap in gaps)
                foreach (int index in gap.Portals.OrderBy(_ => random.Next()))
                {
                    if (field.Station(index) <= gap.First + AllowedVergeSpan - 2.5f || !field.CanPlant(index)) continue;
                    var tree = field.Plant(index, random);
                    trees.Add(tree);
                }
                if (count == trees.Count) break;
            }
            float remaining = field.SpanningGaps().Select(g => g.Span).DefaultIfEmpty().Max();
            if (trees.Count != before)
            {
                Undo.RegisterCompleteObjectUndo(data, "Fill vehicle gaps with living trunks");
                data.SetTreeInstances(trees.ToArray(), true);
                terrain.Flush();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
                EditorSceneManager.SaveScene(terrain.gameObject.scene);
            }
            return $"Added {trees.Count - before} visible gap saplings. Off-road rejoin span {first:F1} -> {remaining:F1} m.";
        }

        private sealed class FloorPlan
        {
            private readonly Vector3 origin, size;
            private readonly int columns, rows;
            private readonly byte[] occupied;
            private readonly float[] stations;
            private readonly CapsuleCollider[] trunks;

            internal FloorPlan(Terrain terrain, ForestRoute route, List<TreeInstance> trees, BoxCollider[] rocks, CapsuleCollider[] verge)
            {
                origin = terrain.transform.position;
                size = terrain.terrainData.size;
                columns = Mathf.FloorToInt(size.x / Step);
                rows = Mathf.FloorToInt(size.z / Step);
                occupied = new byte[columns * rows];
                stations = new float[occupied.Length];
                trunks = terrain.terrainData.treePrototypes.Select(p => p.prefab.GetComponent<CapsuleCollider>()).ToArray();
                foreach (var tree in trees) MarkTree(tree);
                foreach (var tree in verge) Mark(tree.bounds.center, tree.radius * tree.transform.lossyScale.x + BuggyRadius);
                foreach (var rock in rocks)
                    Mark(rock.bounds.center, .5f * Mathf.Min(rock.size.x * rock.transform.lossyScale.x,
                        rock.size.z * rock.transform.lossyScale.z) + BuggyRadius);

                var layout = new AfterRainLayout(origin, size);
                for (int i = 0; i < occupied.Length; i++)
                {
                    stations[i] = -1f;
                    if (occupied[i] != 0) continue;
                    var p = Point(i);
                    if (!layout.Project(new Vector2(p.x,p.z), out float s,out float lateral)) continue;
                    float edge = Mathf.Abs(lateral) - AfterRainLayout.HalfWidth(s);
                    if (edge < 1.05f) occupied[i] = 1;
                    else if (edge < 2.3f && s >= 0f && s <= route.Length) stations[i] = s;
                }
            }

            internal float Station(int i) => stations[i];
            internal bool CanPlant(int i) => occupied[i] == 0;

            internal TreeInstance Plant(int i, System.Random random)
            {
                var p = Point(i);
                int type = random.Next(trunks.Length);
                float stature = Mathf.Lerp(.53f,.94f,(float)random.NextDouble());
                var tree = new TreeInstance
                {
                    position = new Vector3((p.x-origin.x)/size.x,0,(p.z-origin.z)/size.z), prototypeIndex = type,
                    widthScale = stature, heightScale = stature * Mathf.Lerp(.90f,1.12f,(float)random.NextDouble()),
                    rotation = 2f*Mathf.PI*(float)random.NextDouble(), color = new Color32(235,255,241,255), lightmapColor = Color.white
                };
                MarkTree(tree);
                return tree;
            }

            internal List<Gap> SpanningGaps()
            {
                var seen = new bool[occupied.Length];
                var work = new Queue<int>();
                var results = new List<Gap>();
                for (int i = 0; i < occupied.Length; i++)
                {
                    if (occupied[i] != 0 || seen[i]) continue;
                    var portals = new List<int>();
                    float first = float.PositiveInfinity, last = float.NegativeInfinity;
                    Enqueue(i);
                    while (work.Count != 0)
                    {
                        int j = work.Dequeue(), x = j % columns, z = j / columns;
                        if (stations[j] >= 0f)
                        {
                            portals.Add(j);
                            first = Mathf.Min(first, stations[j]);
                            last = Mathf.Max(last, stations[j]);
                        }
                        if (x > 0) Enqueue(j - 1);
                        if (x < columns - 1) Enqueue(j + 1);
                        if (z > 0) Enqueue(j - columns);
                        if (z < rows - 1) Enqueue(j + columns);
                    }
                    if (portals.Count > 1) results.Add(new Gap(portals, first, last - first));
                }
                return results;

                void Enqueue(int index)
                {
                    if (occupied[index] != 0 || seen[index]) return;
                    seen[index] = true;
                    work.Enqueue(index);
                }
            }

            private void MarkTree(TreeInstance tree)
            {
                var c = trunks[tree.prototypeIndex];
                var center = new Vector3(c.center.x * tree.widthScale, 0, c.center.z * tree.widthScale);
                var turn = Quaternion.Euler(0, tree.rotation * Mathf.Rad2Deg, 0);
                Mark(origin + Vector3.Scale(tree.position, size) + turn * center, BuggyRadius + c.radius * tree.widthScale);
            }

            private void Mark(Vector3 p,float radius)
            {
                int Bound(float q, float start, int n) => Mathf.Clamp(Mathf.FloorToInt((q - start) / Step),0,n-1);
                for (int z = Bound(p.z-radius,origin.z,rows); z <= Bound(p.z+radius,origin.z,rows); z++)
                for (int x = Bound(p.x-radius,origin.x,columns); x <= Bound(p.x+radius,origin.x,columns); x++)
                {
                    float dx = origin.x + x*Step - p.x, dz = origin.z + z*Step - p.z;
                    if (dx*dx+dz*dz <= radius*radius) occupied[z*columns+x] = 1;
                }
            }

            private Vector3 Point(int index) => new(origin.x + index%columns*Step, 0f, origin.z + index/columns*Step);
        }

        private readonly struct Gap
        {
            internal readonly List<int> Portals;
            internal readonly float First, Span;
            internal Gap(List<int> portals,float first,float span) { Portals=portals; First=first; Span=span; }
        }
    }
}
