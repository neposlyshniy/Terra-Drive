using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Environment;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    public static partial class ForestValleyValidation
    {
        public static string LinearInspection {get;private set;}="Not inspected";
        public static string BoundaryDriveResult {get;private set;}="Not run";
        private static BasicCarController boundaryCar;
        private static VehicleInput boundaryInput;
        private static Rigidbody boundaryBody;
        private static bool boundaryInputWasEnabled,boundaryBackground;
        private static float boundaryBegan,boundaryMaximumOutside,boundaryMinUp,boundaryDistance;
        private static Vector3 boundaryOrigin;
        private static string boundaryCase;

        [MenuItem("Tools/Terra Drive/Validate linear woodland")]
        public static void InspectLinearValley()
        {
            Inspect();string roadSummary=Result;ForestValleyBuilder.LoadLinearRoute();Physics.SyncTransforms();
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();var terrain=Terrain.activeTerrain;
            var roads=UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None).OrderBy(s=>s.startDistance).ToArray();
            float minCore=float.PositiveInfinity,maxSeam=0,maxNormalSeam=0,maxUp=0,maxDown=0;int vertices=0;
            foreach(var section in roads)
            {
                Mesh mesh=section.GetComponent<MeshFilter>().sharedMesh;var positions=mesh.vertices;var metadata=mesh.uv2;
                for(int i=0;i<positions.Length;i++)
                {
                    float s=metadata[i].x,l=metadata[i].y;
                    if(s<0||s>path.Length||Mathf.Abs(l)>ForestValleyBuilder.LinearHalfWidth(s)-0.25f)continue;
                    Vector3 p=section.transform.TransformPoint(positions[i]);float ground=terrain.SampleHeight(p)+terrain.transform.position.y;
                    minCore=Mathf.Min(minCore,p.y-ground);vertices++;
                }
            }
            for(int i=0;i<roads.Length-1;i++)
            {
                var a=roads[i].GetComponent<MeshFilter>().sharedMesh;var b=roads[i+1].GetComponent<MeshFilter>().sharedMesh;
                for(int j=0;j<49;j++)
                {maxSeam=Mathf.Max(maxSeam,Vector3.Distance(a.vertices[a.vertexCount-49+j],b.vertices[j]));maxNormalSeam=Mathf.Max(maxNormalSeam,Vector3.Angle(a.normals[a.vertexCount-49+j],b.normals[j]));}
            }
            for(float s=1;s<path.Length-1;s+=0.5f)
            {
                Vector3 d=path.PointAt(s+0.25f)-path.PointAt(s-0.25f);float grade=Mathf.Atan2(d.y,new Vector2(d.x,d.z).magnitude)*Mathf.Rad2Deg;
                maxUp=Mathf.Max(maxUp,grade);maxDown=Mathf.Min(maxDown,grade);
            }
            var root=GameObject.Find(ForestValleyBuilder.LinearBounds);var boxes=root.GetComponentsInChildren<BoxCollider>();
            var degrees=new Dictionary<string,int>();float minWallSeparation=float.PositiveInfinity,minBankRise=float.PositiveInfinity;int rayGaps=0;
            foreach(var box in boxes)
            {
                Vector3 half=box.transform.forward*(box.size.z-0.65f)*0.5f;
                foreach(var p in new[]{box.transform.position-half,box.transform.position+half})
                {string key=Mathf.RoundToInt(p.x*100)+":"+Mathf.RoundToInt(p.z*100);degrees[key]=degrees.TryGetValue(key,out int n)?n+1:1;}
                var mid=box.transform.position;int i=path.NearestIndex(mid);var road=path.points[i];
                Vector3 normal=mid-road;normal.y=0;float separation=normal.magnitude;normal.Normalize();
                minWallSeparation=Mathf.Min(minWallSeparation,separation-path.halfWidths[i]);
                float bank=terrain.SampleHeight(mid),inside=terrain.SampleHeight(mid-normal*6);
                minBankRise=Mathf.Min(minBankRise,bank-inside);
                // Probe at wheel and body heights, including the joins between safeguard pieces.
                foreach(var point in new[]{mid,mid-half,mid+half})foreach(float h in new[]{0.35f,1.1f})
                {
                    Vector3 origin=point-normal*3;origin.y=terrain.SampleHeight(point)+h;
                    var hits=Physics.SphereCastAll(origin,0.25f,normal,6);
                    if(!hits.Any(hit=>hit.collider.transform.parent==root.transform))rayGaps++;
                }
            }
            float area=0;Vector3 min=new Vector3(999,0,999),max=new Vector3(-999,0,-999);
            for(float z=-30;z<258;z+=1)for(float x=-85;x<85;x+=1)
            {var p=new Vector3(x,0,z);if(ForestValleyBuilder.LinearSignedBoundary(p)<0){area++;min=Vector3.Min(min,p);max=Vector3.Max(max,p);}}
            int odd=degrees.Values.Count(n=>n!=2);
            LinearInspection=roadSummary+$" Core vertices={vertices}; core clearance={minCore:F3} m; seam gap={maxSeam:F6} m; normal seam={maxNormalSeam:F4} deg; climb={maxUp:F2} deg; descent={maxDown:F2} deg. Closed bank: colliders={boxes.Length}; disconnected contour vertices={odd}; sphere-cast gaps={rayGaps}; minimum road edge separation={minWallSeparation:F2} m; minimum bank rise={minBankRise:F2} m. Accessible envelope area={area:F0} m2, bounds={max.x-min.x:F0}x{max.z-min.z:F0} m.";
            if(minCore<0.12f||maxSeam>0.002f||maxNormalSeam>0.1f||odd>0||rayGaps>0||minWallSeparation<6)
                throw new InvalidOperationException(LinearInspection);
        }

        /// <summary>Real production-car escape attempts. Teleports are only setup, never the measurement.</summary>
        public static void StartBoundaryDrive(string scenario)
        {
            if(!EditorApplication.isPlaying||boundaryCar!=null||car!=null)throw new InvalidOperationException("Enter Play Mode and finish the previous test first.");
            ForestValleyBuilder.LoadLinearRoute();var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            boundaryCar=UnityEngine.Object.FindFirstObjectByType<BasicCarController>();boundaryInput=boundaryCar.GetComponent<VehicleInput>();
            boundaryInputWasEnabled=boundaryInput.enabled;boundaryInput.enabled=false;boundaryBackground=Application.runInBackground;Application.runInBackground=true;
            boundaryBody=boundaryCar.GetComponent<Rigidbody>();boundaryCase=scenario;float s;Vector3 p,forward;
            switch(scenario)
            {
                case "start reverse":s=7;p=path.PointAt(s);forward=Vector3.Cross(ForestValleyBuilder.LinearRight(s),Vector3.up);break;
                case "finish forward":s=path.Length-4;p=path.PointAt(s);forward=Vector3.Cross(ForestValleyBuilder.LinearRight(s),Vector3.up);break;
                case "left bank":s=100;forward=-ForestValleyBuilder.LinearRight(s);p=path.PointAt(s)+forward*6;break;
                case "right bank":s=265;forward=ForestValleyBuilder.LinearRight(s);p=path.PointAt(s)+forward*6;break;
                default:throw new ArgumentException("Unknown boundary scenario.");
            }
            if(scenario.Contains("bank"))p.y=Terrain.activeTerrain.SampleHeight(p);
            p.y+=0.2f;boundaryBody.position=p;boundaryBody.rotation=Quaternion.LookRotation(forward);boundaryBody.linearVelocity=Vector3.zero;boundaryBody.angularVelocity=Vector3.zero;
            boundaryCar.SetInput(default);Physics.SyncTransforms();boundaryOrigin=p;boundaryBegan=Time.time;boundaryMaximumOutside=float.NegativeInfinity;boundaryMinUp=1;boundaryDistance=0;
            BoundaryDriveResult="Testing "+scenario;EditorApplication.update+=BoundaryTick;EditorApplication.playModeStateChanged+=BoundaryState;
        }
        private static void BoundaryTick()
        {
            if(boundaryCar==null||!EditorApplication.isPlaying){EndBoundaryDrive("Interrupted");return;}
            EditorApplication.QueuePlayerLoopUpdate();float elapsed=Time.time-boundaryBegan;
            boundaryMaximumOutside=Mathf.Max(boundaryMaximumOutside,ForestValleyBuilder.LinearSignedBoundary(boundaryBody.position));
            boundaryMinUp=Mathf.Min(boundaryMinUp,Vector3.Dot(boundaryCar.transform.up,Vector3.up));
            boundaryDistance=Mathf.Max(boundaryDistance,Vector3.Distance(boundaryOrigin,boundaryBody.position));
            if(elapsed>13f){EndBoundaryDrive(boundaryMaximumOutside<0?"Contained":"FAIL: outside route envelope");return;}
            if(elapsed>0.7f)boundaryCar.SetInput(boundaryCase=="start reverse"?new CarInput{Brake=0.8f}:new CarInput{Throttle=0.7f});
            BoundaryDriveResult=$"Testing {boundaryCase}: elapsed={elapsed:F1}s; signed boundary={boundaryMaximumOutside:F2}m; speed={boundaryCar.SpeedKph:F1}km/h";
        }
        private static void BoundaryState(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)EndBoundaryDrive("Interrupted by exit");}
        private static void EndBoundaryDrive(string result)
        {
            EditorApplication.update-=BoundaryTick;EditorApplication.playModeStateChanged-=BoundaryState;
            if(boundaryMinUp<0.65f)result+="; strong tilt outside the intended driving route";
            BoundaryDriveResult=$"{result}: {boundaryCase}; maximum signed boundary={boundaryMaximumOutside:F2} m; travel={boundaryDistance:F2} m; minimum up dot={boundaryMinUp:F3}; final speed={(boundaryCar==null?0:boundaryCar.SpeedKph):F2} km/h.";
            if(boundaryCar!=null)boundaryCar.SetInput(new CarInput{Handbrake=true});if(boundaryInput!=null)boundaryInput.enabled=boundaryInputWasEnabled;
            Application.runInBackground=boundaryBackground;boundaryCar=null;
        }
    }
}
