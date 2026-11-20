using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using TerraDrive.Level02.Completion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Plan = TerraDrive.Level03.Editor.AfterRainDifficultSections;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainPoolRefill
    {
        private const float Freeboard = .014f;
        private const float SurveyStep = .102f;
        private const float MaximumRimLift = .139f;
        private const string ExpandedMeshName = "After Rain - four expanded original pools";
        private const string MeshName = "After Rain - four filled road basins";

        public static string Measure()
        {
            var context = Open();
            return string.Join("\n", context.Grids.Select(g => g.Measure()));
        }

        [MenuItem("Terra Drive/Level03/Fill the four expanded road ponds")]
        public static string Apply()
        {
            var context = Open();
            var terrain = context.Terrain;
            var scene = terrain.gameObject.scene;
            if (scene.isDirty)
                throw new InvalidOperationException("Save the scene before refitting the shorelines.");
            var output = context.Effects.water.GetComponent<MeshFilter>().sharedMesh;
            if (output.name == MeshName)
                return "The four ponds are already filled.";
            if (output.name != ExpandedMeshName)
                throw new InvalidOperationException("Apply the four expanded road basins before refilling them.");
            var data = terrain.terrainData;
            int n = data.heightmapResolution;
            var old = data.GetHeights(0, 0, n, n);
            var updated = (float[,])old.Clone();
            var builder = new AfterRainWetBake.MudWaterMesh();
            foreach (var grid in context.Grids) grid.RefineRim(updated);
            Undo.RegisterCompleteObjectUndo(data, "Seal low points on existing pond edges");
            data.SetHeights(0, 0, updated);
            terrain.Flush();
            Mesh replacement;
            try
            {
                foreach (var grid in context.Grids) grid.Refill(builder);
                replacement = Merge(output, builder.Build(), context.Grids);
            }
            catch
            {
                data.SetHeights(0, 0, old);
                terrain.Flush();
                throw;
            }

            foreach (var grid in context.Grids) grid.Store();
            Undo.RegisterCompleteObjectUndo(output, "Update only the four refilled water surfaces");
            // Rebuild the existing asset's buffers so the renderer does not keep the old geometry.
            output.Clear(false);
            output.name = MeshName;
            output.indexFormat = replacement.indexFormat;
            output.vertices = replacement.vertices;
            output.uv = replacement.uv;
            output.colors32 = replacement.colors32;
            output.triangles = replacement.triangles;
            output.RecalculateBounds();
            Object.DestroyImmediate(replacement);
            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(output);
            AssetDatabase.SaveAssetIfDirty(data);
            AssetDatabase.SaveAssetIfDirty(output);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("The refitted scene could not be saved.");
            return string.Join("\n", context.Grids.Select(g => g.Report));
        }

        private static Context Open()
        {
            var terrain=Terrain.activeTerrain;
            var route=Object.FindFirstObjectByType<ForestRoute>();
            var effects=Object.FindFirstObjectByType<MountainFordEffects>();
            if(EditorApplication.isPlayingOrWillChangePlaymode||terrain==null||route==null||effects==null||
                terrain.gameObject.scene.path!=AfterRainFoundation.ScenePath||terrain.gameObject.scene!=route.gameObject.scene||
                effects.gameObject.scene!=terrain.gameObject.scene)
                throw new InvalidOperationException("Open the saved After Rain scene outside Play Mode.");
            var layout=new AfterRainLayout(terrain.transform.position,terrain.terrainData.size);
            var grids=Plan.Basins.Select(site=>new Contour(terrain,layout,site,effects.connectedPuddles.Single(p=>
                p.name==$"Mud pool {site.Id:000} m"))).ToArray();
            return new Context(terrain,effects,grids);
        }

        private readonly struct Context
        {
            internal readonly Terrain Terrain;
            internal readonly MountainFordEffects Effects;
            internal readonly Contour[] Grids;
            internal Context(Terrain terrain,MountainFordEffects effects,Contour[] grids)
            {Terrain=terrain;Effects=effects;Grids=grids;}
        }

        private sealed class Contour
        {
            private readonly Terrain terrain;
            private readonly AfterRainLayout layout;
            private readonly Plan.Basin site;
            private readonly RoadPuddle pool;
            private readonly int columns,rows;
            private readonly float[] floor,stations,shoulders;
            private readonly bool[] wet;
            private readonly int[] queue;
            private readonly Vector3 previous;
            private readonly Vector2 radii;
            private int seed;
            private float low;
            private readonly float wanted;
            private readonly string before;
            private float level;
            private float[] depths;
            internal string Report { get; private set; }

            internal Contour(Terrain terrain,AfterRainLayout layout,Plan.Basin site,RoadPuddle pool)
            {
                this.terrain=terrain;this.layout=layout;this.site=site;this.pool=pool;
                previous=pool.transform.position;radii=pool.surveyRadii;
                columns=Mathf.CeilToInt(2f*radii.x/SurveyStep)+1;
                rows=Mathf.CeilToInt(2f*radii.y/SurveyStep)+1;
                floor=new float[columns*rows];stations=new float[floor.Length];shoulders=new float[floor.Length];
                wet=new bool[floor.Length];queue=new int[floor.Length];
                wanted=previous.y+(site.Id==53?.115f:site.Id==222?.116f:.123f);
                Sample();
                before=Metrics(previous.y);
            }

            internal void RefineRim(float[,] edited)
            {
                if(FillCeiling(out _)>=wanted+Freeboard)return;
                Vector3 origin=terrain.transform.position;
                var data=terrain.terrainData;
                Vector3 step=data.heightmapScale;
                int n=data.heightmapResolution;
                int Cell(float p,float o,float d)=>Mathf.Clamp(Mathf.FloorToInt((p-o)/d),0,n-2);
                for(int z=Cell(previous.z-radii.y,origin.z,step.z);z<=Cell(previous.z+radii.y,origin.z,step.z)+1;z++)
                for(int x=Cell(previous.x-radii.x,origin.x,step.x);x<=Cell(previous.x+radii.x,origin.x,step.x)+1;x++)
                {
                    Vector2 p=new(origin.x+x*step.x,origin.z+z*step.z);
                    if(!layout.Project(p,out float s,out float lateral))continue;
                    float verge=AfterRainLayout.HalfWidth(s)-Mathf.Abs(lateral);
                    // Only the edges and the two existing end crests can be raised.
                    float sides=Plan.Ease(-.44f,-.07f,verge)*(1f-Plan.Ease(.09f,.62f,verge))*
                        Plan.Ease(site.From-.30f,site.From+.88f,s)*(1f-Plan.Ease(site.To-.90f,site.To+.30f,s));
                    float stop=Mathf.Min(Mathf.Abs(s-(site.From+1.23f)),Mathf.Abs(s-(site.To-1.23f)));
                    float ends=(1f-Plan.Ease(.31f,1.45f,stop))*Plan.Ease(-.15f,.15f,verge);
                    float fit=Mathf.Max(sides,ends);
                    if(fit<=0f)continue;
                    float old=edited[z,x]*data.size.y+origin.y;
                    float seal=Mathf.Min(MaximumRimLift,Mathf.Max(0f,wanted+.032f-old))*fit;
                    if(seal>.001f) edited[z,x]=(old+seal-origin.y)/data.size.y;
                }
            }

            internal void Refill(AfterRainWetBake.MudWaterMesh builder)
            {
                Sample();
                level=Mathf.Min(wanted,FillCeiling(out _)-Freeboard);
                if(level<previous.y+.051f||!Closed(level,out int count,out _)||count==0)
                    throw new InvalidOperationException(pool.name+" cannot be raised enough with a small edge correction. "+Measure());
                Report=FormattableString.Invariant($"{pool.name}: water +{(level-previous.y)*100f:F1} cm, {before} -> {Metrics(level)}");
                depths=new float[floor.Length];
                for(int i=0;i<depths.Length;i++)
                {
                    float d=level-floor[i];
                    depths[i]=wet[i]?d:d>0?-.028f:Mathf.Max(-.49f,d);
                }
                Vector3 center=new(previous.x,level,previous.z);
                builder.Add(center,pool.transform.rotation,columns,rows,radii,depths,wet);
            }

            internal void Store()
            {
                Undo.RecordObjects(new Object[]{pool,pool.transform},"Match water contact to the new filled contour");
                pool.transform.position=new Vector3(previous.x,level,previous.z);
                pool.SetBakedDepths(columns,rows,radii,depths,Mathf.Max(.43f,level-low+.012f));
                EditorUtility.SetDirty(pool);
            }

            internal bool WasSurface(Vector3 v)
            {
                // Store may have moved the transform by the time the asset is saved; use the original plane.
                if(Mathf.Abs(v.y-previous.y)>.001f)return false;
                Vector3 p=Quaternion.Inverse(pool.transform.rotation)*(v-previous);
                return Mathf.Abs(p.x)<radii.x+.05f&&Mathf.Abs(p.z)<radii.y+.05f;
            }

            private void Sample()
            {
                low=float.PositiveInfinity;seed=-1;
                for(int i=0;i<floor.Length;i++)
                {
                    Vector3 p=Point(i);
                    p.y=terrain.SampleHeight(p)+terrain.transform.position.y;
                    floor[i]=p.y;
                    if(!layout.Project(new Vector2(p.x,p.z),out float s,out float lateral))
                    {stations[i]=-1f;shoulders[i]=-100f;continue;}
                    stations[i]=s;
                    shoulders[i]=AfterRainLayout.HalfWidth(s)-Mathf.Abs(lateral);
                    if(floor[i]>=low||shoulders[i]<.20f||s<site.From||s>site.To||pool.DepthAt(p)<.012f)continue;
                    low=floor[i];seed=i;
                }
                if(seed<0)throw new InvalidOperationException("No existing water pocket in "+pool.name);
            }

            private bool Closed(float level,out int count,out int spill)
            {
                spill=-1;
                bool inside=TerraDrive.Editor.RoadPuddleBaker.Flood(floor,columns,rows,seed,level,wet,queue,out count);
                if(!inside)
                {
                    for(int i=0;i<count;i++)
                    {
                        int index=queue[i],x=index%columns,z=index/columns;
                        if(x==0||x==columns-1||z==0||z==rows-1){spill=index;break;}
                    }
                    return false;
                }
                for(int i=0;i<count;i++)
                {
                    int index=queue[i];
                    if(stations[index]>=site.From-.15f&&stations[index]<=site.To+.15f&&shoulders[index]>=-.06f)continue;
                    spill=index;return false;
                }
                return true;
            }

            private float FillCeiling(out int spill)
            {
                float a=low+.01f,b=previous.y+.45f;
                spill=-1;
                for(int i=0;i<13;i++)
                {
                    float h=(a+b)*.5f;
                    if(Closed(h,out _,out int breach))a=h;
                    else { b=h;spill=breach; }
                }
                return a;
            }

            private Vector3 Point(int index)=>previous+pool.transform.rotation*
                TerraDrive.Editor.RoadPuddleBaker.Point(index,columns,rows,radii);

            internal string Measure()
            {
                float ceiling=FillCeiling(out int spill);
                return FormattableString.Invariant($"{pool.name} old {previous.y:F3}, floor {low:F3}, max closed {ceiling:F3} (headroom {ceiling-previous.y:F3}) | spill at {(spill>=0?stations[spill]:0):F2} m, verge {(spill>=0?shoulders[spill]:0):F2}, world {(spill>=0?Point(spill):Vector3.zero)} | before {Metrics(previous.y)}, high {Metrics(ceiling-Freeboard)}");
            }

            private string Metrics(float level)
            {
                if(!Closed(level,out int count,out int spill))return "overflow at "+spill;
                float area=count*2f*radii.x/(columns-1)*2f*radii.y/(rows-1);
                float from=float.MaxValue,to=float.MinValue;
                for(int i=0;i<count;i++)
                {int index=queue[i];if(level-floor[index]<.008f)continue;from=Mathf.Min(from,stations[index]);to=Mathf.Max(to,stations[index]);}
                return FormattableString.Invariant($"{area:F1} m² / {to-from:F1} m / {(level-low)*100f:F1} cm");
            }
        }

        private static Mesh Merge(Mesh source,Mesh refill,IEnumerable<Contour> updated)
        {
            Vector3[] original=source.vertices;
            Vector2[] uv=source.uv;
            Color32[] colors=source.colors32;
            int[] indices=source.triangles;
            var mapped=Enumerable.Repeat(-1,original.Length).ToArray();
            var points=new List<Vector3>();var tex=new List<Vector2>();var mask=new List<Color32>();var tris=new List<int>();
            for(int i=0;i<indices.Length;i+=3)
            {
                if(updated.Any(g=>g.WasSurface(original[indices[i]])))continue;
                for(int j=0;j<3;j++)
                {
                    int at=indices[i+j];
                    if(mapped[at]<0){mapped[at]=points.Count;points.Add(original[at]);tex.Add(uv[at]);mask.Add(colors[at]);}
                    tris.Add(mapped[at]);
                }
            }
            int offset=points.Count;
            points.AddRange(refill.vertices);tex.AddRange(refill.uv);mask.AddRange(refill.colors32);
            tris.AddRange(refill.triangles.Select(i=>i+offset));
            Object.DestroyImmediate(refill);
            var result=new Mesh{name=MeshName,indexFormat=points.Count<65535?IndexFormat.UInt16:IndexFormat.UInt32};
            result.SetVertices(points);result.SetUVs(0,tex);result.SetColors(mask);result.SetTriangles(tris,0);result.RecalculateBounds();
            return result;
        }
    }
}
