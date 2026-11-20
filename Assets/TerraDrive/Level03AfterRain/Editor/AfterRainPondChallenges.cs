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
    public static class AfterRainPondChallenges
    {
        private const string MeshName = "After Rain - four expanded original pools";

        [MenuItem("Terra Drive/Level03/Refit four mud challenges")]
        public static string Apply()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            var surface = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            var effects = Object.FindFirstObjectByType<MountainFordEffects>();
            var roadStones = GameObject.Find("Small stones in the road");
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null || surface == null ||
                effects == null || roadStones == null || route.gameObject.scene != terrain.gameObject.scene ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || terrain.gameObject.scene.isDirty)
                throw new InvalidOperationException("Open the saved After Rain forest scene by itself.");
            var output = effects.water.GetComponent<MeshFilter>().sharedMesh;
            if (output.name == MeshName) throw new InvalidOperationException("The four ponds have already been refitted.");
            var changes = Plan.Basins.Select(site => new PoolChange(site, effects.connectedPuddles.Single(p =>
                p.name == $"Mud pool {site.Id:000} m"))).ToArray();
            var data = terrain.terrainData;
            var layout = new AfterRainLayout(terrain.transform.position,data.size);
            var stones = roadStones.GetComponentsInChildren<MeshRenderer>().Select(r => r.bounds).ToArray();
            int n = data.heightmapResolution;
            var before = data.GetHeights(0,0,n,n);
            var edited = (float[,])before.Clone();
            var grid = new MudGrid(surface.mudField);
            foreach (var change in changes)
                change.Shape(terrain,route,layout,stones,edited,grid);

            var mesh = new AfterRainWetBake.MudWaterMesh();
            Undo.RegisterCompleteObjectUndo(data,"Shape the four selected road basins");
            data.SetHeights(0,0,edited);
            terrain.Flush();
            try
            {
                foreach (var change in changes) change.Survey(terrain,route,layout,mesh);
            }
            catch
            {
                data.SetHeights(0,0,before);
                terrain.Flush();
                throw;
            }

            var rebuilt = Merge(output,mesh.Build(),changes);
            foreach (var change in changes) change.Store();
            Undo.RegisterCompleteObjectUndo(new Object[]{output,surface.mudField},"Save selected pool meshes and mud weights");
            grid.Store(surface.mudField);
            EditorUtility.CopySerialized(rebuilt,output);
            Object.DestroyImmediate(rebuilt);
            foreach (var asset in new Object[]{data,output,surface.mudField})
            {
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            EditorSceneManager.SaveScene(terrain.gameObject.scene);
            return string.Join(" | ", changes.Select(c => c.Report));
        }

        private sealed class PoolChange
        {
            private readonly Plan.Basin site;
            private readonly RoadPuddle pool;
            private Vector3 position;
            private Vector2 radii;
            private int width,height;
            private float[] depths;
            internal string Report { get; private set; }

            internal PoolChange(Plan.Basin site,RoadPuddle pool)
            { this.site=site; this.pool=pool; }

            internal bool OldTriangle(Vector3 p) => Mathf.Abs(p.y-pool.transform.position.y) < .001f &&
                Mathf.Abs(pool.transform.InverseTransformPoint(p).x) < pool.surveyRadii.x+.1f &&
                Mathf.Abs(pool.transform.InverseTransformPoint(p).z) < pool.surveyRadii.y+.1f;

            internal void Shape(Terrain terrain,ForestRoute route,AfterRainLayout layout,Bounds[] stones,float[,] heights,MudGrid mud)
            {
                var box=Corridor(route,site.From,Mathf.Max(site.To,site.DryTo),.65f);
                var localStones=stones.Where(b => b.center.x>=box.min.x && b.center.x<=box.max.x &&
                    b.center.z>=box.min.z && b.center.z<=box.max.z).ToArray();
                var origin=terrain.transform.position;
                var data=terrain.terrainData;
                var step=data.heightmapScale;
                int n=data.heightmapResolution;
                int Cell(float p,float o,float spacing)=>Mathf.Clamp(Mathf.FloorToInt((p-o)/spacing),0,n-2);
                for(int z=Cell(box.min.z,origin.z,step.z);z<=Cell(box.max.z,origin.z,step.z)+1;z++)
                for(int x=Cell(box.min.x,origin.x,step.x);x<=Cell(box.max.x,origin.x,step.x)+1;x++)
                {
                    float worldX=origin.x+x*step.x,worldZ=origin.z+z*step.z;
                    if(!layout.Project(new Vector2(worldX,worldZ),out float station,out float lateral)) continue;
                    float half=AfterRainLayout.HalfWidth(station);
                    float poolInfluence=site.BowlInfluence(station,lateral,half);
                    float old=origin.y+heights[z,x]*data.size.y;
                    float bed=site.Level-site.BowlDepth(station,lateral,half);
                    if(site.Heavy && station>=site.To-site.Exit && station<site.To)
                    {
                        // Use a single uphill profile across the wheel paths. Blending each cell
                        // to its own uphill source height would compound the original grade at the lip.
                        float crest=layout.Center(site.To).y+.045f;
                        bed=Mathf.Lerp(bed,crest,Plan.Ease(site.To-site.Exit,site.To,station));
                        poolInfluence=site.Across(station,lateral,half)*(1f-Plan.Ease(site.To-.55f,site.To,station));
                    }
                    float y=Mathf.Lerp(old,Mathf.Min(old,bed),poolInfluence);
                    if(site.Heavy)
                    {
                        float roughness=site.Tail(station)*Plan.Ease(.13f,.45f,half-Mathf.Abs(lateral))*(1f-poolInfluence);
                        float rut=layout.Center(station).y-Plan.RutDepth(station,lateral,half,site);
                        y=Mathf.Lerp(y,Mathf.Min(y,rut),roughness);
                    }
                    // Close low tracks at the two ends within the driveable surface. The surrounding shoulder stays fixed.
                    float distanceToEnd=Mathf.Min(Mathf.Abs(station-(site.From+1.30f)),Mathf.Abs(station-(site.To-1.30f)));
                    float sill=(1f-Plan.Ease(.35f,1.28f,distanceToEnd))*Plan.Ease(.055f,.24f,half-Mathf.Abs(lateral));
                    y=Mathf.Lerp(y,Mathf.Max(y,site.Level+.053f),sill);
                    if (Mathf.Abs(old-y)<.0002f) continue;
                    // Leave the original bedding under existing surface stones while sculpting around them.
                    foreach(var stone in localStones)
                    {
                        float radius = Mathf.Max(stone.extents.x,stone.extents.z);
                        var offset=new Vector3(worldX-stone.center.x,0f,worldZ-stone.center.z);
                        Vector3 along=layout.Center(station+.4f)-layout.Center(station-.4f);along.y=0f;along.Normalize();
                        float ds=Vector3.Dot(offset,along), dx=Vector3.Dot(offset,Vector3.Cross(Vector3.up,along));
                        float dist = Mathf.Sqrt(dx*dx+ds*ds*(site.Heavy?.21f:1f));
                        if (dist > radius+.48f) continue;
                        float anchor = y<old ? Mathf.Clamp(stone.min.y+.038f,y,old) : old;
                        y=Mathf.Lerp(anchor,y,Plan.Ease(radius+.105f,radius+.48f,dist));
                    }
                    heights[z,x]=(y-origin.y)/data.size.y;
                }
                mud.Paint(box,layout,site);
            }

            internal void Survey(Terrain terrain,ForestRoute route,AfterRainLayout layout,AfterRainWetBake.MudWaterMesh mesh)
            {
                var box=Corridor(route,site.From,site.To,2.6f);
                position=new Vector3(box.center.x,site.Level,box.center.z);
                radii=new Vector2(box.extents.x,box.extents.z);
                width=Mathf.CeilToInt(2f*radii.x/.122f)+1;
                height=Mathf.CeilToInt(2f*radii.y/.122f)+1;
                depths=new float[width*height];
                var stations=new float[depths.Length];
                var edge=new float[depths.Length];
                float minimum=float.PositiveInfinity;
                int seed=-1;
                for(int i=0;i<depths.Length;i++)
                {
                    Vector3 p=position+TerraDrive.Editor.RoadPuddleBaker.Point(i,width,height,radii);
                    depths[i]=terrain.SampleHeight(p)+terrain.transform.position.y;
                    if(!layout.Project(new Vector2(p.x,p.z),out float s,out float across)) { stations[i]=-1f; continue; }
                    stations[i]=s;
                    edge[i]=AfterRainLayout.HalfWidth(s)-Mathf.Abs(across);
                    if (s < site.From+2 || s > site.To-2 || edge[i] < .35f || depths[i] >= minimum) continue;
                    minimum=depths[i];seed=i;
                }

                var wet=new bool[depths.Length];
                var queue=new int[depths.Length];
                if(seed<0||!TerraDrive.Editor.RoadPuddleBaker.Flood(depths,width,height,seed,site.Level,wet,queue,out int count)||count==0)
                    throw new InvalidOperationException(pool.name+" does not hold water at the selected level.");
                float area=count*(2f*radii.x/(width-1))*(2f*radii.y/(height-1));
                float start=float.PositiveInfinity,end=float.NegativeInfinity, deepest=0;
                for(int i=0;i<depths.Length;i++)
                {
                    float d=site.Level-depths[i];
                    depths[i]=wet[i]?d:d>0?-.025f:Mathf.Max(-.45f,d);
                    if(!wet[i]||d<.008f)continue;
                    if(stations[i]<site.From-.7f||stations[i]>site.To+.7f||edge[i]<-.14f)
                        throw new InvalidOperationException(pool.name+" overflows the selected road basin at "+stations[i]);
                    start=Mathf.Min(start,stations[i]);end=Mathf.Max(end,stations[i]); deepest=Mathf.Max(deepest,d);
                }
                if(end-start<6.8f||deepest<site.Depth-.057f)
                    throw new InvalidOperationException(pool.name+" is smaller than planned.");
                mesh.Add(position,Quaternion.identity,width,height,radii,depths,wet);
                Report=FormattableString.Invariant($"{pool.name}: wet {start:F1}–{end:F1} m, length {end-start:F1} m, {area:F1} m², max depth {deepest:F2} m; {(site.Heavy?"heavy mud":"existing bumps")} {site.DryFrom:F1}–{site.DryTo:F1} m");
            }

            internal void Store()
            {
                Undo.RecordObjects(new Object[]{pool,pool.transform},"Refit pool depth and pose");
                pool.transform.SetPositionAndRotation(position,Quaternion.identity);
                pool.surveyRadii=radii;
                pool.SetBakedDepths(width,height,radii,depths,.43f);
                EditorUtility.SetDirty(pool);
            }
        }

        private sealed class MudGrid
        {
            private readonly Vector2 origin;
            private readonly float step;
            private readonly int columns,rows;
            private readonly byte[] weights;
            internal MudGrid(RoadMudField field)
            {
                var so=new SerializedObject(field);
                origin=so.FindProperty("origin").vector2Value;
                step=so.FindProperty("step").floatValue;
                columns=so.FindProperty("columns").intValue;
                rows=so.FindProperty("rows").intValue;
                var values=so.FindProperty("weights");
                weights=new byte[values.arraySize];
                for(int i=0;i<weights.Length;i++)weights[i]=(byte)values.GetArrayElementAtIndex(i).intValue;
            }
            internal void Paint(Bounds box,AfterRainLayout layout,Plan.Basin site)
            {
                int Bound(float p,float o,int n)=>Mathf.Clamp(Mathf.FloorToInt((p-o)/step),0,n-1);
                for(int z=Bound(box.min.z,origin.y,rows);z<=Bound(box.max.z,origin.y,rows);z++)
                for(int x=Bound(box.min.x,origin.x,columns);x<=Bound(box.max.x,origin.x,columns);x++)
                {
                    Vector2 p=origin+new Vector2(x,z)*step;
                    if(!layout.Project(p,out float s,out float lateral))continue;
                    int i=z*columns+x;
                    weights[i]=(byte)Mathf.RoundToInt(255f*Plan.MudAt(site,s,lateral,AfterRainLayout.HalfWidth(s),weights[i]/255f));
                }
            }
            internal void Store(RoadMudField field)=>field.SetGrid(origin,step,columns,rows,weights);
        }

        private static Bounds Corridor(ForestRoute route,float first,float last,float padding)
        {
            var box=new Bounds(route.PointAt(first),Vector3.zero);
            for(float s=first;s<last+.5f;s+=.5f)
            {
                Vector3 c=route.PointAt(s);
                Vector3 right=Vector3.Cross(Vector3.up,route.PointAt(s+.5f)-route.PointAt(s-.5f)).normalized;
                box.Encapsulate(c+right*(AfterRainLayout.HalfWidth(s)+padding));
                box.Encapsulate(c-right*(AfterRainLayout.HalfWidth(s)+padding));
            }
            box.Expand(new Vector3(2f*padding,0,2f*padding));
            return box;
        }

        private static Mesh Merge(Mesh original,Mesh replacements,PoolChange[] changes)
        {
            var p=original.vertices;var uv=original.uv;var colors=original.colors32;
            int[] existing=original.triangles;
            var mapped=Enumerable.Repeat(-1,p.Length).ToArray();
            var points=new List<Vector3>();var tex=new List<Vector2>();var mask=new List<Color32>();var triangles=new List<int>();
            for(int i=0;i<existing.Length;i+=3)
            {
                if(changes.Any(c=>c.OldTriangle(p[existing[i]])))continue;
                for(int j=0;j<3;j++)
                {
                    int index=existing[i+j];
                    if(mapped[index]<0){mapped[index]=points.Count;points.Add(p[index]);tex.Add(uv[index]);mask.Add(colors[index]);}
                    triangles.Add(mapped[index]);
                }
            }
            int offset=points.Count;
            points.AddRange(replacements.vertices);tex.AddRange(replacements.uv);mask.AddRange(replacements.colors32);
            triangles.AddRange(replacements.triangles.Select(i=>i+offset));
            Object.DestroyImmediate(replacements);
            var mesh=new Mesh{name=MeshName,indexFormat=points.Count<65535?IndexFormat.UInt16:IndexFormat.UInt32};
            mesh.SetVertices(points);mesh.SetUVs(0,tex);mesh.SetColors(mask);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
            return mesh;
        }
    }
}
