using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionMapAudit
    {
        public static string Run()
        {
            Directory.CreateDirectory(CompletionSurvey.Review);G.Design();Physics.SyncTransforms();var paths=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);int misses=0;float maxRoadGrade=0,maxFill=0;var counts=new System.Collections.Generic.List<object>();
            foreach(var path in paths)
            {
                int missing=0;float grade=CompletionRoutePlanner.Grade(path.points);
                for(float s=2;s<path.Length-2;s+=1)
                {
                    var p=CompletionRoads.At(path,s);var right=Vector3.Cross(Vector3.up,CompletionRoads.Forward(path,s)).normalized;
                    foreach(float side in new[]{-.96f,.96f})if(!Physics.RaycastAll(p+right*side+Vector3.up*3,Vector3.down,7,~0,QueryTriggerInteraction.Ignore).Any(h=>h.collider.GetComponent<RoadSurfaceSection>()!=null))missing++;
                    maxFill=Mathf.Max(maxFill,p.y-CompletionSurvey.Terrain.SampleHeight(p));
                }
                misses+=missing;maxRoadGrade=Mathf.Max(maxRoadGrade,grade);counts.Add(new{path.routeLabel,path.entryStation,path.exitStation,path.Length,maxCentrelineGrade=grade,raycastMisses=missing});
            }
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();int missingScripts=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Sum(t=>GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
            var result=new{status=misses==0&&missingScripts==0?"PASS":"FAIL",paths=counts,missingScripts,totalRoadRayMisses=misses,maximumEmbankment=maxFill,mainRoadLength=CompletionSurvey.Route.Length,terrainSize=CompletionSurvey.Terrain.terrainData.size.ToString(),vegetationLodGroups=GameObject.Find("Conifer forest - instanced LOD groups").GetComponentsInChildren<LODGroup>().Length,waters=Object.FindObjectsByType<RoadPuddle>(FindObjectsSortMode.None).Length,waterResistanceComponents=Object.FindObjectsByType<RoadWaterResistance>(FindObjectsSortMode.None).Length};
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(CompletionSurvey.Review+"/map-audit.json",json);return json;
        }
        public static string Horizon()
        {
            Directory.CreateDirectory(CompletionSurvey.Review);var terrain=CompletionSurvey.Terrain;var collider=terrain.GetComponent<TerrainCollider>();var rows=new System.Collections.Generic.List<object>();
            foreach(float station in new[]{0f,55f,285f,305f,325f})
            {
                var eye=CompletionSurvey.Route.PointAt(station)+Vector3.up*1.35f;int exposed=0,total=0;
                for(float bearing=125;bearing<=235;bearing+=2.5f)
                {
                    float r=bearing*Mathf.Deg2Rad;var dir=new Vector3(Mathf.Sin(r),0,Mathf.Cos(r));float boundary=float.PositiveInfinity;
                    if(dir.x>0)boundary=Mathf.Min(boundary,(499-eye.x)/dir.x);else if(dir.x<0)boundary=Mathf.Min(boundary,(-499-eye.x)/dir.x);
                    if(dir.z>0)boundary=Mathf.Min(boundary,(499-eye.z)/dir.z);else if(dir.z<0)boundary=Mathf.Min(boundary,(-499-eye.z)/dir.z);
                    var edge=eye+dir*boundary;edge.y=terrain.SampleHeight(edge)+.05f;var v=edge-eye;
                    bool blocked=collider.Raycast(new Ray(eye,v.normalized),out var hit,v.magnitude-8);if(!blocked)exposed++;total++;
                }
                rows.Add(new{station,checkedBearings="125..235 degrees (southern start opening)",total,edgeSightLines=exposed});
            }
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(rows,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(CompletionSurvey.Review+"/horizon.json",json);return json;
        }
    }
}
