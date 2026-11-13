using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Editor-only reproducible checks. Driving uses the existing software input backend.
    /// It never changes vehicle transforms, velocities, physics settings or telemetry transport.</summary>
    public static class MountainPassReview
    {
        public const string DirectoryPath="Library/MountainPassRevision2";
        public static string Capture(string name,Vector3 position,Vector3 target,float ortho=0,float fov=65)
        {
            Directory.CreateDirectory(DirectoryPath);var go=new GameObject("Temporary Level02 review camera");var camera=go.AddComponent<Camera>();
            if(Camera.main!=null)camera.CopyFrom(Camera.main);camera.enabled=false;camera.clearFlags=CameraClearFlags.Skybox;camera.nearClipPlane=.08f;camera.farClipPlane=2200;camera.fieldOfView=fov;camera.aspect=16f/9;
            go.transform.SetPositionAndRotation(position,Quaternion.LookRotation(target-position,Vector3.up));
            camera.orthographic=ortho>0;camera.orthographicSize=ortho;go.AddComponent<UniversalAdditionalCameraData>();
            var rt=RenderTexture.GetTemporary(1600,900,24);var before=RenderTexture.active;Texture2D image=null;
            try{camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;image=new Texture2D(1600,900,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1600,900),0,0);image.Apply();string path=DirectoryPath+"/"+name+".png";File.WriteAllBytes(path,image.EncodeToPNG());return Path.GetFullPath(path);}
            finally{camera.targetTexture=null;RenderTexture.active=before;RenderTexture.ReleaseTemporary(rt);if(image!=null)Object.DestroyImmediate(image);Object.DestroyImmediate(go);}
        }
        public static string CaptureCabin(string name)
        {var c=Camera.main;return Capture(name,c.transform.position,c.transform.position+c.transform.forward*20,0,c.fieldOfView);}
        public static string CaptureMap()
        {
            G.Design();var result=new List<string>();
            result.Add(Capture("01-Terrain",new Vector3(0,950,-.01f),new Vector3(0,0,0),535));
            result.Add(Capture("02-Route",new Vector3(-100,780,-120),new Vector3(0,60,0),330));
            result.Add(Capture("03-Climb",G.At(155)+new Vector3(-35,48,-55),G.At(155)));
            result.Add(Capture("04-Switchbacks",G.At(350)+new Vector3(30,130,-60),G.At(350)));
            result.Add(Capture("05-Rocky-descent",G.At(610)-G.Forward(610)*22+G.Right(610)*12+Vector3.up*12,G.At(615)));
            result.Add(Capture("06-Stone-ford",G.At(G.Ford)+new Vector3(-25,19,-23),G.At(G.Ford)));
            result.Add(Capture("07-Fallen-log",G.At(190)-G.Forward(190)*9+G.Right(190)*4+Vector3.up*3.5f,G.At(190)+Vector3.up*.3f));
            result.Add(Capture("08-After-river-climb",G.At(915)+new Vector3(-30,36,-37),G.At(915)));
            return string.Join("\n",result);
        }
        public static string CaptureAnnotatedOverview()
        {
            // Temporary editor-only labels are rendered by Unity at the measured route stations.
            // They are removed immediately and never become game UI or runtime scene content.
            var root=new GameObject("Temporary map review annotations");G.Design();
            var theme=AssetDatabase.LoadAssetAtPath<MenuTheme>("Assets/TerraDrive/Game/Content/Offroad Menu Theme.asset");
            float[] stations={0,150,250,430,620,830,975,1200};string[] captions={"СТАРТ · 0 м","ПОДЪЁМ · 150 м","РАЗВОРОТ 1 · 250 м","РАЗВОРОТ 2 · 430 м","СПУСК · 620 м","ПЕРЕПРАВА · 830 м","РАЗВОРОТ 3 · 975 м","ФИНИШ · 1200 м"};
            try
            {
                for(int i=0;i<stations.Length;i++)
                {
                    var go=new GameObject(captions[i]);go.transform.SetParent(root.transform);var p=G.At(stations[i]);p.y=290;p.x+=i<4?28:-45;p.z+=i==0?-14:12;go.transform.SetPositionAndRotation(p,Quaternion.Euler(90,0,0));
                    var text=go.AddComponent<TextMesh>();text.text=captions[i];text.font=theme.displayFont;text.fontSize=96;text.characterSize=.12f;text.anchor=TextAnchor.MiddleCenter;text.color=new Color(1,.60f,.16f);
                    go.GetComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Finish/Painted trail lettering.mat");go.AddComponent<ForestTrailLettering>();text.font.RequestCharactersInTexture(text.text,96,FontStyle.Normal);var size=go.GetComponent<MeshRenderer>().localBounds.size;if(size.y>.001f)go.transform.localScale=Vector3.one*(12/size.y);
                }
                return Capture("00-Route-annotated",new Vector3(0,950,-.01f),Vector3.zero,295);
            }
            finally{Object.DestroyImmediate(root);}
        }
        public static string GeometryReport()
        {
            G.Design();Physics.SyncTransforms();float maxGrade=0,maxCross=0,minRadius=999,total=0;int noRoad=0;float minRoad=999,maxRoad=0;
            for(float s=.25f;s<1200;s+=.5f)
            {
                var a=G.Surface(s-.25f,0);var b=G.Surface(s+.25f,0);total+=Vector3.Distance(a,b);minRoad=Mathf.Min(minRoad,a.y);maxRoad=Mathf.Max(maxRoad,a.y);
                foreach(float x in new[]{-1.1f,0,1.1f}){var d=G.Surface(s+.25f,x)-G.Surface(s-.25f,x);maxGrade=Mathf.Max(maxGrade,Mathf.Abs(Mathf.Atan2(d.y,new Vector2(d.x,d.z).magnitude)*Mathf.Rad2Deg));}
                var cross=G.Surface(s,1.1f)-G.Surface(s,-1.1f);maxCross=Mathf.Max(maxCross,Mathf.Abs(Mathf.Atan2(cross.y,2.2f)*Mathf.Rad2Deg));
                float turn=Vector3.Angle(G.Forward(s-.5f),G.Forward(s+.5f))*Mathf.Deg2Rad;if(turn>.0001f)minRadius=Mathf.Min(minRadius,1/turn);
                if(s>10&&!Physics.RaycastAll(G.Surface(s,0)+Vector3.up*1.5f,Vector3.down,2f,~0,QueryTriggerInteraction.Ignore).Any(h=>h.collider.GetComponent<RoadSurfaceSection>()!=null))noRoad++;
            }
            var t=Object.FindFirstObjectByType<Terrain>();var h=t.terrainData.GetHeights(0,0,t.terrainData.heightmapResolution,t.terrainData.heightmapResolution);float low=999,high=0;foreach(float v in h){low=Mathf.Min(low,v*280);high=Mathf.Max(high,v*280);}
            var report=new{routeDesign=1200,roadWithMicroProfile=total,runout=45,terrainSize=new float[]{1000,280,1000},terrainHeightMin=low,terrainHeightMax=high,roadHeightMin=minRoad,roadHeightMax=maxRoad,maxWheelTrackGrade=maxGrade,maxCrossGrade=maxCross,minTurnRadius=minRadius,roadRaycastMisses=noRoad,carCount=Object.FindObjectsByType<BasicCarController>(FindObjectsSortMode.None).Length,xrOwners=Object.FindObjectsByType<TerraDrive.VR.VehicleXRMode>(FindObjectsSortMode.None).Length,flowCount=Object.FindObjectsByType<GameFlow>(FindObjectsSortMode.None).Length};
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(report,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(DirectoryPath+"/geometry.json",json);return json;
        }

        static BasicCarController car;static MozaDrivingInput input;static GameFlow flow;static ForestRoute route;static VehicleMotionTelemetry telemetry;static BuggyEngineAudio engineAudio;
        static readonly float[] audioSamples=new float[1024];static float audioPeak;static int stoneContacts,woodContacts;
        static readonly HashSet<string> touchedStones=new HashSet<string>(),touchedLogs=new HashSet<string>();
        static float began,lastProgress,progressAt,peakSpeed,peakLateral,minUp,lastLog,lastSteer,holdBegan=-1;static int groundedMin;static bool held,shot,finished;
        static readonly List<string> records=new List<string>();
        public static string Status {get;private set;}="Not run";
        public static bool FullThrottleFinalApproach {get;set;}
        public static void StartDrive()
        {
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Enter Play Mode first.");
            StopDrive("Restart");
            car=Object.FindFirstObjectByType<BasicCarController>();input=Object.FindFirstObjectByType<MozaDrivingInput>();flow=Object.FindFirstObjectByType<GameFlow>();route=Object.FindFirstObjectByType<ForestRoute>();telemetry=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            engineAudio=Object.FindFirstObjectByType<BuggyEngineAudio>();audioPeak=0;stoneContacts=woodContacts=0;touchedStones.Clear();touchedLogs.Clear();
            flow.ReloadProfile("QA_MountainPass_Revision2");
            input.backend=MozaBackend.SoftwareSimulator;input.Mode=DrivingInputMode.MOZA;input.simulatedConnected=true;input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;
            Application.runInBackground=true;car.TrySelectDirection(DriveDirection.Forward);if(car.IgnitionState==EngineState.Off)car.ToggleIgnition();
            began=progressAt=Time.time;peakSpeed=peakLateral=lastProgress=lastLog=lastSteer=0;minUp=1;groundedMin=4;held=shot=finished=false;holdBegan=-1;records.Clear();
            records.Add("time,station,speed,rpm,cvt,load,throttle,brake,lateral,grounded,up,telemetry,flow,audioPeak,sourceDistance,stoneContacts,woodContacts");
            EditorApplication.update+=DriveTick;EditorApplication.playModeStateChanged+=OnPlayState;Status="Driving through existing software input backend";
        }
        static void DriveTick()
        {
            if(!EditorApplication.isPlaying||car==null){StopDrive("Interrupted");return;}
            EditorApplication.QueuePlayerLoopUpdate();if(EditorApplication.isPaused)return;
            float s=route.distances[route.NearestIndex(car.transform.position)],speed=car.SpeedKph;
            var off=car.transform.position-route.PointAt(s);var forward=route.PointAt(Mathf.Min(route.Length,s+1))-route.PointAt(Mathf.Max(0,s-1));forward.y=0;
            float lateral=Mathf.Abs(Vector3.Dot(off,Vector3.Cross(Vector3.up,forward.normalized)));
            foreach(var wheel in car.GetComponentsInChildren<WheelCollider>())if(wheel.GetGroundHit(out var ground))
            {
                string name=ground.collider.name;
                if(name.StartsWith("Stone ")){stoneContacts++;touchedStones.Add(name);}
                if(name.StartsWith("Fallen wood ")){woodContacts++;if(touchedLogs.Add(name))Debug.Log($"REV2_WOOD_CONTACT {name} station={s:F1} speed={speed:F1}");}
            }
            peakSpeed=Mathf.Max(peakSpeed,speed);peakLateral=Mathf.Max(peakLateral,lateral);minUp=Mathf.Min(minUp,car.transform.up.y);if(Time.time-began>2)groundedMin=Mathf.Min(groundedMin,car.GroundedWheelCount);
            if(s>lastProgress+.5f){lastProgress=s;progressAt=Time.time;}
            if(Time.time-lastLog>.5f)
            {
                AudioListener.GetOutputData(audioSamples,0);float signal=audioSamples.Max(v=>Mathf.Abs(v));audioPeak=Mathf.Max(audioPeak,signal);
                lastLog=Time.time;records.Add(string.Join(",",new object[]{F(Time.time-began),F(s),F(speed),F(car.EngineRpm),F(car.CvtRatio),F(car.EngineLoad01),F(car.CurrentInput.Throttle),F(car.CurrentInput.Brake),F(lateral),car.GroundedWheelCount,F(car.transform.up.y),telemetry.State,flow.State,F(signal),F(Vector3.Distance(engineAudio.transform.position,Camera.main.transform.position)),stoneContacts,woodContacts}));
                File.WriteAllLines(DirectoryPath+"/drive.csv",records);
            }
            Status=$"{s:F1}/1200 m, {speed:F1} km/h, RPM {car.EngineRpm:F0}, CVT {car.CvtRatio:F2}, lateral {lateral:F2}, wheels {car.GroundedWheelCount}, {flow.State}";
            if(flow.State==GameFlow.FlowState.Finished){CaptureCabin("08-Finished-cabin");StopDrive("PASS - actual route completion and stop");return;}
            if(flow.State==GameFlow.FlowState.Finishing){input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;finished=true;return;}
            if(Time.time-began>900||lateral>G.HalfWidth(s)+.2f||car.transform.up.y<.65f||Time.time-progressAt>35&&holdBegan<0){StopDrive("FAIL - progress or stability at "+Status);return;}
            if(!shot&&s>300){CaptureCabin("07-Driving-cabin");shot=true;}
            if(!held&&s>220){holdBegan=Time.time;held=true;}
            if(holdBegan>=0)
            {input.simulatedThrottle=0;input.simulatedBrake=.45f;if(speed<.1f&&Time.time-holdBegan>4){holdBegan=-1;progressAt=Time.time;}return;}
            if(Time.time-began<2){input.simulatedThrottle=0;return;}
            // Editor inspection can stall a frame beyond the production input watchdog.
            // Respect its existing release gate, just as a driver would release both pedals.
            if(input.WaitingForRelease||input.Selected!=DrivingInputSource.MOZA)
            {input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;progressAt=Time.time;return;}
            float target=s<250?17:s<445?10:s<500?17:s<750?10:s<805?13:s<853?7:s<930?16:s<1030?10:s<1155?14:28;
            if(Mathf.Abs(s-190)<12||Mathf.Abs(s-1077)<12)target=7;
            float aimStation=Mathf.Min(route.Length,s+4.3f+speed*.11f);
            var aim=route.PointAt(aimStation)+G.Right(aimStation)*MountainPassObstacles.TestLine(aimStation);
            var local=car.transform.InverseTransformPoint(aim);
            float angle=Mathf.Atan2(2*2.682f*local.x,local.x*local.x+local.z*local.z)*Mathf.Rad2Deg;
            target=Mathf.Min(target,Mathf.Lerp(28,11,Mathf.InverseLerp(3,12,Mathf.Abs(angle))));
            float available=Mathf.Lerp(32,6,Mathf.Sqrt(Mathf.Clamp01(speed/95f)));
            float steer=Mathf.Clamp(angle/available,-1,1);input.simulatedSteering=Mathf.Sign(steer)*(.02f+.98f*Mathf.Abs(steer));
            float error=target-speed;input.simulatedThrottle=error>0?Mathf.Clamp01(.30f+error*.16f):0;input.simulatedBrake=error<-.8f?Mathf.Clamp01((-error-.8f)*.10f):0;
            if(FullThrottleFinalApproach&&s>1135){input.simulatedThrottle=1;input.simulatedBrake=0;}
        }
        static string F(float v)=>v.ToString("F3",System.Globalization.CultureInfo.InvariantCulture);
        static void OnPlayState(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingPlayMode)StopDrive("Stopped Play Mode");}
        public static void StopDrive(string reason="Stopped")
        {
            EditorApplication.update-=DriveTick;EditorApplication.playModeStateChanged-=OnPlayState;
            if(car==null)return;
            if(input!=null){input.simulatedThrottle=input.simulatedSteering=0;input.simulatedBrake=.5f;}
            var result=new{reason,status=Status,elapsed=Time.time-began,progress=lastProgress,peakSpeed,peakLateral,minUp,groundedMin,audioPeak,stoneContacts,woodContacts,distinctStones=touchedStones.Count,logsTouched=touchedLogs.ToArray(),acceptedFinish=finished,stopped=flow!=null&&flow.vehicleStop.Stopped,completed=flow!=null&&flow.Store.Data.completed[1],telemetryHardwareOutput=telemetry!=null&&telemetry.HardwareOutputAvailable};
            Status=Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented);File.WriteAllText(DirectoryPath+"/drive-result.json",Status);car=null;
        }
    }
}


