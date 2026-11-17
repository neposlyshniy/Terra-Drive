using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionValidation
    {
        public static string Landscape(bool clearOwnTrees=false)
        {
            Directory.CreateDirectory(CompletionSurvey.Review);G.Design();Physics.SyncTransforms(); var terrain=CompletionSurvey.Terrain; var td=terrain.terrainData;
            using var reader=new BinaryReader(File.OpenRead(CompletionSurvey.BaselineFile("alpha-before.bin")));
            int n=reader.ReadInt32(),layers=reader.ReadInt32(); var alpha=td.GetAlphamaps(0,0,n,n);
            int changed=0,outside=0;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                bool different=false;
                for(int k=0;k<layers;k++)if(Mathf.Abs(alpha[z,x,k]-reader.ReadSingle())>.000001f)different=true;
                if(!different)continue;changed++;
                if(!CompletionMountains.InArea(new Vector3(-500+x*1000f/(n-1),0,-500+z*1000f/(n-1))))outside++;
            }
            var paths=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            float Distance(Vector3 p)
            {
                var pr=G.Project(p);float best=pr.distance-G.HalfWidth(pr.station);
                foreach(var path in paths)for(int i=0;i<path.points.Length-1;i++)
                {
                    var a=path.points[i];var d=path.points[i+1]-a;d.y=0;var v=p-a;v.y=0;
                    float u=Mathf.Clamp01(Vector3.Dot(v,d)/Mathf.Max(.001f,d.sqrMagnitude));
                    best=Mathf.Min(best,(v-d*u).magnitude-2.4f);
                }
                return best;
            }
            var forest=GameObject.Find("Conifer forest - instanced LOD groups");
            var boundaryRoot=forest.transform.Find("Safety perimeter - 55m beyond every route");
            var trunks=forest.GetComponentsInChildren<Collider>().Where(c=>!c.transform.IsChildOf(boundaryRoot)).ToArray();
            int relocated=0;
            if(clearOwnTrees)foreach(var collider in trunks)
            {
                if(Distance(collider.bounds.center)>=Mathf.Max(collider.bounds.extents.x,collider.bounds.extents.z)+.8f)continue;
                var tree=collider.GetComponentInParent<LODGroup>().transform;var old=tree.position;bool moved=false;
                for(float radius=8;radius<=24&&!moved;radius+=4)for(int angle=0;angle<360;angle+=30)
                {
                    float radians=angle*Mathf.Deg2Rad;var candidate=old+new Vector3(Mathf.Sin(radians),0,Mathf.Cos(radians))*radius;
                    if(Distance(candidate)<6||td.GetSteepness((candidate.x+500)/1000,(candidate.z+500)/1000)>31)continue;
                    candidate.y=terrain.SampleHeight(candidate)+old.y-terrain.SampleHeight(old);tree.position=candidate;moved=true;relocated++;break;
                }
            }
            if(relocated>0){UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(forest.scene);UnityEditor.SceneManagement.EditorSceneManager.SaveScene(forest.scene);}
            Physics.SyncTransforms();
            var intruders=trunks.Where(c=>Distance(c.bounds.center)<Mathf.Max(c.bounds.extents.x,c.bounds.extents.z)+.8f).Select(c=>c.name).ToArray();
            var perimeter=forest.transform.Find("Safety perimeter - 55m beyond every route").GetComponentsInChildren<BoxCollider>();
            float minimumBoundary=perimeter.Min(c=>Distance(c.bounds.center));
            int conifers=forest.GetComponentsInChildren<LODGroup>().Count(l=>!l.name.Contains("Laurel")&&!l.name.Contains("Eurya"));
            var result=new{status=outside==0&&intruders.Length==0&&minimumBoundary>35?"PASS":"FAIL",terrainLayerChangesOutsideLocalMountains=outside,changedLayerCells=changed,terrainLayers=td.terrainLayers.Select(AssetDatabase.GetAssetPath).ToArray(),conifers,shrubs=forest.GetComponentsInChildren<LODGroup>().Length-conifers,trunkColliders=trunks.Length,relocatedNewTrunks=relocated,roadIntrudingTrunks=intruders,outerBoundarySegments=perimeter.Length,minimumBoundaryDistanceFromRoadEdge=minimumBoundary};
            var json=Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(CompletionSurvey.Review+"/landscape-validation.json",json);return json;
        }
        public static string LegacySurfaces()
        {
            var system=Object.FindFirstObjectByType<RoadSurfaceSystem>();
            if(system==null||system.hydrodynamicWater||system.GetComponentsInChildren<RoadSurfacePatch>().Any(p=>p.response!=null)||Object.FindAnyObjectByType<RoadWaterResistance>()!=null)throw new Exception("Expected unmodified Level01 surface configuration");
            system.CollectPatches();float maximumError=0;int count=0;
            foreach(var route in Object.FindObjectsByType<ForestRoute>(FindObjectsSortMode.None))for(float s=0;s<route.Length;s+=.75f)foreach(float x in new[]{-1.05f,0f,1.05f})
            {
                var p=route.PointAt(s);var d=route.PointAt(Mathf.Min(route.Length,s+.2f))-route.PointAt(Mathf.Max(0,s-.2f));p+=Vector3.Cross(Vector3.up,d.normalized)*x;
                var sample=system.At(p);var grip=sample.Grip;
                float f=Mathf.Min(Mathf.Lerp(Mathf.Lerp(1,.88f,sample.wet),.71f,sample.mud),Mathf.Lerp(1,.82f,sample.water));
                float side=Mathf.Min(Mathf.Lerp(Mathf.Lerp(1,.91f,sample.wet),.79f,sample.mud),Mathf.Lerp(1,.86f,sample.water));
                float rr=Mathf.Lerp(Mathf.Lerp(0,.006f,sample.wet),.045f,sample.mud)+.019f*sample.water;
                maximumError=Mathf.Max(maximumError,Mathf.Abs(f-grip.forwardGripMultiplier),Mathf.Abs(side-grip.sidewaysGripMultiplier),Mathf.Abs(rr-grip.rollingResistance));count++;
            }
            var temp=new GameObject("TEMP legacy depth precision check"){hideFlags=HideFlags.HideAndDontSave};var puddle=temp.AddComponent<RoadPuddle>();
            float[] grid=Enumerable.Range(0,121).Select(i=>(i-12)*.00075f).ToArray();puddle.SetBakedDepths(11,11,new Vector2(2,2),grid);
            var data=new SerializedObject(puddle).FindProperty("depths");int mismatches=0;
            for(int i=0;i<grid.Length;i++)if(data.GetArrayElementAtIndex(i).intValue!=(byte)Mathf.Clamp(Mathf.RoundToInt(grid[i]/.0005f)+128,0,255))mismatches++;
            Object.DestroyImmediate(temp);
            var json=Newtonsoft.Json.JsonConvert.SerializeObject(new{status=maximumError<.0000001f&&mismatches==0?"PASS":"FAIL",sampledWheelPositions=count,maximumLegacyGripDifference=maximumError,legacyDepthByteDifferences=mismatches,hardwareOutputEnabled=false},Newtonsoft.Json.Formatting.Indented);
            File.WriteAllText(CompletionSurvey.Review+"/level01-surface-regression.json",json);return json;
        }
    }
}
