using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using TerraDrive.Game;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Editor-only observations, using the existing software driver and production physics.</summary>
    public static class MountainSurfaceTest
    {
        public static string Validate()
        {
            G.Design();var terrain=UnityEngine.Object.FindFirstObjectByType<Terrain>();
            int vertices=0,xzChanges=0,centreChanges=0,triangleChanges=0,colliderMismatch=0;float relief=0;
            foreach(var section in GameObject.Find("Road - continuous collidable ribbon").GetComponentsInChildren<RoadSurfaceSection>())
            {
                var mesh=section.GetComponent<MeshFilter>().sharedMesh;var baseline=AssetDatabase.LoadAssetAtPath<Mesh>(MountainSurfaceArt.Baselines+"/"+mesh.name.Replace('/','_')+".asset");
                var a=baseline.vertices;var b=mesh.vertices;vertices+=b.Length;
                for(int i=0;i<a.Length;i++){if(a[i].x!=b[i].x||a[i].z!=b[i].z)xzChanges++;if(i%17==8&&a[i].y!=b[i].y)centreChanges++;relief=Mathf.Max(relief,Mathf.Abs(a[i].y-b[i].y));}
                if(!baseline.triangles.SequenceEqual(mesh.triangles))triangleChanges++;
                if(section.GetComponent<MeshCollider>().sharedMesh!=mesh)colliderMismatch++;
            }
            var old=AssetDatabase.LoadAssetAtPath<TerrainData>(MountainSurfaceArt.Baselines+"/TerrainBeforeSurfaces.asset");int n=old.heightmapResolution,changed=0,roadHeights=0;var before=old.GetHeights(0,0,n,n);var after=terrain.terrainData.GetHeights(0,0,n,n);
            float cell=old.size.x/(n-1);
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)if(Mathf.Abs(before[z,x]-after[z,x])>.0000001f)
            {changed++;var p=terrain.transform.position+new Vector3(x*cell,0,z*cell);var q=G.Project(p);if(q.distance<G.HalfWidth(q.station)+1.39f)roadHeights++;}
            var origin=G.At(G.Ford);var along=G.Right(G.Ford);var across=G.Forward(G.Ford);float overflow=0,maxDepth=0;int waterVertices=0,waterColliders=0,downFaces=0;
            foreach(var puddle in UnityEngine.Object.FindObjectsByType<RoadPuddle>(FindObjectsSortMode.None))
            {
                var mesh=puddle.GetComponent<MeshFilter>().sharedMesh;waterColliders+=puddle.GetComponents<Collider>().Length;
                var points=mesh.vertices;foreach(var v in points){var p=puddle.transform.TransformPoint(v);var d=p-origin;float u=Vector3.Dot(d,along),x=Vector3.Dot(d,across);overflow=Mathf.Max(overflow,Mathf.Abs(x-MountainCreekArt.Centre(u))-MountainCreekArt.Half(u));waterVertices++;}
                foreach(var c in mesh.colors)maxDepth=Mathf.Max(maxDepth,c.a*.055f);
                var tri=mesh.triangles;for(int i=0;i<tri.Length;i+=3)if(Vector3.Cross(points[tri[i+1]]-points[tri[i]],points[tri[i+2]]-points[tri[i]]).y<=0)downFaces++;
            }
            var report=new{roadVerticesChecked=vertices,roadXZChanged=xzChanges,roadCentreYChanged=centreChanges,roadTriangleSetsChanged=triangleChanges,roadColliderMismatch=colliderMismatch,maxAddedReliefMetres=relief,terrainHeightSamplesChanged=changed,terrainChangesInsideProtectedRoad=roadHeights,waterVertices,waterFootprintMaxOverflowMetres=overflow,waterBlockingColliders=waterColliders,waterDownFaces=downFaces,waterProviderMaxEncodedDepth=.0635f,actualRoadFordDepth=G.At(G.Ford).y+.055f-G.Surface(G.Ford,0).y};
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(report,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(MountainSurfaceAudit.Review+"/surface-validation.json",json);return json;
        }
        static BasicCarController car;static ForestRoute route;static RoadPuddle[] puddles;static float last;
        static readonly List<string> samples=new List<string>();static bool platesShot,fordShot;static int reliefContacts,waterContacts;static float peakSlip,maxWaterDepth,maxSuspensionTravel,minSuspensionTravel;
        public static void Start()
        {
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Enter Play Mode first.");
            G.Design();
            MountainPassReview.FullThrottleFinalApproach=true;MountainPassReview.StartDrive();
            car=UnityEngine.Object.FindFirstObjectByType<BasicCarController>();route=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();puddles=UnityEngine.Object.FindObjectsByType<RoadPuddle>(FindObjectsSortMode.None);
            samples.Clear();samples.Add("time,station,wheel,contactCollider,forwardSlip,sidewaysSlip,suspension01,waterDepth");
            platesShot=fordShot=false;reliefContacts=waterContacts=0;peakSlip=maxWaterDepth=maxSuspensionTravel=0;minSuspensionTravel=1;last=-1;
            EditorApplication.update-=Observe;EditorApplication.update+=Observe;EditorApplication.playModeStateChanged-=OnState;EditorApplication.playModeStateChanged+=OnState;
        }
        static void Observe()
        {
            if(!EditorApplication.isPlaying||car==null){Stop();return;}
            float station=route.distances[route.NearestIndex(car.transform.position)];
            if(!platesShot&&station>550&&station<600){Shot("08-plates-cabin");platesShot=true;}
            if(!fordShot&&station>827&&station<841){Shot("09-ford-cabin");fordShot=true;}
            if(Time.time-last>.1f)
            {
                last=Time.time;
                foreach(var wheel in car.GetComponentsInChildren<WheelCollider>())if(wheel.GetGroundHit(out var hit))
                {
                    float depth=puddles.Max(p=>p.DepthAt(hit.point));peakSlip=Mathf.Max(peakSlip,Mathf.Abs(hit.forwardSlip));maxWaterDepth=Mathf.Max(maxWaterDepth,depth);
                    var projected=G.Project(hit.point);float signed=Vector3.Dot(hit.point-G.At(projected.station),G.Right(projected.station));
                    if(hit.collider.GetComponent<RoadSurfaceSection>()!=null&&MountainSurfaceArt.MicroHeight(projected.station,signed/(G.HalfWidth(projected.station)+.8f))>.002f)reliefContacts++;
                    if(depth>0)waterContacts++;
                    wheel.GetWorldPose(out var hub,out var rotation);var top=wheel.transform.TransformPoint(wheel.center);float travel=Vector3.Dot(top-hub,wheel.transform.up)/Mathf.Max(.001f,wheel.suspensionDistance);minSuspensionTravel=Mathf.Min(minSuspensionTravel,travel);maxSuspensionTravel=Mathf.Max(maxSuspensionTravel,travel);
                    samples.Add(string.Join(",",new[]{F(Time.time),F(station),wheel.name,hit.collider.name.Replace(',',';'),F(hit.forwardSlip),F(hit.sidewaysSlip),F(travel),F(depth)}));
                }
            }
            if(MountainPassReview.Status.StartsWith("{"))Stop();
        }
        static string F(float f)=>f.ToString("F4",System.Globalization.CultureInfo.InvariantCulture);
        static void Shot(string name){string p=MountainPassReview.CaptureCabin("surface-"+name);File.Copy(p,MountainSurfaceAudit.Review+"/"+name+".png",true);}
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)Stop();}
        public static void Stop()
        {
            EditorApplication.update-=Observe;EditorApplication.playModeStateChanged-=OnState;
            File.WriteAllLines(MountainSurfaceAudit.Review+"/wheel-observations.csv",samples);
            File.WriteAllText(MountainSurfaceAudit.Review+"/wheel-result.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{reliefContactSamples=reliefContacts,waterContactSamples=waterContacts,maxWaterDepth,peakSlip,minSuspensionTravel,maxSuspensionTravel,platesCabinCaptured=platesShot,fordCabinCaptured=fordShot},Newtonsoft.Json.Formatting.Indented));
            if(File.Exists(MountainPassReview.DirectoryPath+"/drive-result.json"))File.Copy(MountainPassReview.DirectoryPath+"/drive-result.json",MountainSurfaceAudit.Review+"/drive-result.json",true);
            if(File.Exists(MountainPassReview.DirectoryPath+"/drive.csv"))File.Copy(MountainPassReview.DirectoryPath+"/drive.csv",MountainSurfaceAudit.Review+"/drive.csv",true);car=null;
        }
    }
}
