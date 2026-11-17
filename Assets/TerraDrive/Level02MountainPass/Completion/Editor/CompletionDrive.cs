using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionDrive
    {
        static BasicCarController car;static Rigidbody body;static MozaDrivingInput input;static GameFlow flow;static ForestRoute route;static VehicleMotionTelemetry telemetry;
        static Vector3[] path;static float[] distances;static bool[] muddy,branch;static int index,stage;static float began,lastProgress,progressAt,logged,maxSpeed,maxLateral,minUp;static bool background,shotA,shotB,shotFord,shotTurn;
        static readonly List<string> csv=new();public static string Status {get;private set;}="Not run";
        public static void Start(bool alternatives=true)
        {
            if(!EditorApplication.isPlaying||car!=null||NativeMozaSdkApi.InstallCalls!=0)throw new Exception("Offline Play required");
            car=Object.FindFirstObjectByType<BasicCarController>();body=car.GetComponent<Rigidbody>();input=Object.FindFirstObjectByType<MozaDrivingInput>();flow=Object.FindFirstObjectByType<GameFlow>();route=CompletionSurvey.Route;telemetry=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            if(Object.FindFirstObjectByType<XDOFTelemetryAdapter>().hardwareOutputEnabled)throw new Exception("Physical output must remain disabled");
            flow.ReloadProfile(CompletionPhysicsTrials.Profile);var settings=SimulatorControls.Current;settings.backend=MozaBackend.SoftwareSimulator;settings.Save(out _);flow.Store.Data.controlMode=2;flow.ApplySettings();input.simulatedConnected=true;input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;
            G.Design();var list=new List<Vector3>();var mud=new List<bool>();var detour=new List<bool>();
            var routes=alternatives?Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None).OrderBy(r=>r.entryStation).ToArray():Array.Empty<MountainAlternateRoute>();
            float station=0;
            foreach(var alternate in routes)
            {
                while(station<alternate.entryStation){AddMain(station);station+=1;}
                for(int i=0;i<alternate.points.Length;i++){list.Add(alternate.points[i]);mud.Add(alternate.heavyMud);detour.Add(true);}station=alternate.exitStation+1;
            }
            while(station<=route.Length){AddMain(station);station+=1;}
            void AddMain(float s){list.Add(route.PointAt(s)+G.Right(s)*TerraDrive.Level02.Editor.MountainPassObstacles.TestLine(s));mud.Add(false);detour.Add(false);}
            path=list.ToArray();distances=CompletionRoutePlanner.Distances(path);muddy=mud.ToArray();branch=detour.ToArray();index=stage=0;began=progressAt=Time.time;lastProgress=logged=maxSpeed=maxLateral=0;minUp=1;shotA=shotB=shotFord=shotTurn=false;background=Application.runInBackground;Application.runInBackground=true;
            csv.Clear();csv.Add("time,pathStation,mainStation,kph,rpm,cvt,throttle,brake,lateral,up,grounded,waterDrag,flow,coverage");
            EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;Status="Driving from original spawn; no pose or velocity writes";
        }
        static Vector3 At(float s)
        {int i=Array.BinarySearch(distances,s);if(i<0)i=Mathf.Max(0,~i-1);i=Mathf.Min(i,path.Length-2);return Vector3.Lerp(path[i],path[i+1],Mathf.InverseLerp(distances[i],distances[i+1],s));}
        static void Tick()
        {
            if(car==null)return;EditorApplication.QueuePlayerLoopUpdate();if(EditorApplication.isPaused)return;
            try
            {
                if(stage==0)
                {
                    if(input.WaitingForRelease||input.Selected!=DrivingInputSource.MOZA){input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;return;}
                    input.simulatedBrake=.65f;if(car.IgnitionState==EngineState.Off)car.ToggleIgnition();
                    if(Time.time-began>2&&car.SpeedKph<.08f&&car.IgnitionState==EngineState.Running)
                    {if(!input.vehicleInput.TrySelectDirection(DriveDirection.Forward))throw new Exception("Start shift rejected");input.simulatedBrake=0;stage=1;progressAt=Time.time;Cabin("04-Cabin-start");Cabin("05-Cabin-start-back",true);}return;
                }
                float best=float.MaxValue;int closest=index;
                for(int i=Mathf.Max(0,index-8);i<Mathf.Min(path.Length,index+85);i++){var v=path[i]-body.position;v.y=0;if(v.sqrMagnitude<best){best=v.sqrMagnitude;closest=i;}}
                index=closest;float s=distances[index],main=route.distances[route.NearestIndex(body.position)],speed=car.SpeedKph;var tangent=path[Mathf.Min(index+1,path.Length-1)]-path[Mathf.Max(0,index-1)];tangent.y=0;float lateral=Mathf.Abs(Vector3.Dot(body.position-path[index],Vector3.Cross(Vector3.up,tangent.normalized)));
                maxSpeed=Mathf.Max(maxSpeed,speed);maxLateral=Mathf.Max(maxLateral,lateral);minUp=Mathf.Min(minUp,car.transform.up.y);
                if(s>lastProgress+.4f){lastProgress=s;progressAt=Time.time;}
                if(Time.time-logged>.5f)
                {
                    logged=Time.time;var stop=Object.FindFirstObjectByType<RouteFinish>();var drag=Object.FindFirstObjectByType<RoadWaterResistance>();
                    string F(float v)=>v.ToString("F3",System.Globalization.CultureInfo.InvariantCulture);
                    csv.Add(string.Join(",",new[]{F(Time.time-began),F(s),F(main),F(speed),F(car.EngineRpm),F(car.CvtRatio),F(car.CurrentInput.Throttle),F(car.CurrentInput.Brake),F(lateral),F(car.transform.up.y),car.GroundedWheelCount.ToString(),F(drag.DragNewtons),flow.State.ToString(),F(stop.Coverage)}));
                    File.WriteAllLines(CompletionSurvey.Review+"/drive.csv",csv);File.WriteAllText(CompletionSurvey.Review+"/drive-status.txt",$"{s:F1}/{distances.Last():F1}m, main {main:F0}, {speed:F1} km/h, lateral {lateral:F2}, {flow.State}");
                }
                if(flow.State==GameFlow.FlowState.Finished){Cabin("10-Finished-from-cabin");Finish("PASS - accepted finish and physical stop");return;}
                if(flow.State==GameFlow.FlowState.Finishing){input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;return;}
                if(Time.time-began>1200||Time.time-progressAt>45||lateral>(branch[index]?5:4)||car.transform.up.y<.65f)throw new Exception("Progress/stability: "+File.ReadAllText(CompletionSurvey.Review+"/drive-status.txt"));
                if(!shotA&&branch[index]&&muddy[index]&&s>100){Cabin("06-Cabin-mud-branch");shotA=true;}
                if(!shotB&&branch[index]&&!muddy[index]){Cabin("08-Cabin-forest-branch");shotB=true;}
                if(!shotTurn&&main>292&&main<320){Cabin("07-Cabin-start-hairpin");Cabin("07b-Cabin-hairpin-back",true);shotTurn=true;}
                if(!shotFord&&main>815&&main<840){Cabin("09-Cabin-creek");shotFord=true;}
                if(input.WaitingForRelease||input.Selected!=DrivingInputSource.MOZA){input.simulatedThrottle=input.simulatedBrake=input.simulatedSteering=0;progressAt=Time.time;return;}
                var aim=At(Mathf.Min(distances.Last(),s+4.0f+speed*.09f));var local=car.transform.InverseTransformPoint(aim);float angle=Mathf.Atan2(2*2.682f*local.x,local.x*local.x+local.z*local.z)*Mathf.Rad2Deg;
                float target=muddy[index]?8:branch[index]?11:main>810&&main<850?10:main>1160?18:13;
                if(Mathf.Abs(angle)>12)target=Mathf.Min(target,7);if(Mathf.Abs(main-190)<12||Mathf.Abs(main-1077)<12)target=7;
                float available=Mathf.Lerp(32,6,Mathf.Sqrt(Mathf.Clamp01(speed/95)));float steer=Mathf.Clamp(angle/available,-1,1);input.simulatedSteering=Mathf.Sign(steer)*(.02f+.98f*Mathf.Abs(steer));
                float error=target-speed;input.simulatedThrottle=error>0?Mathf.Clamp01(.34f+error*.18f):0;input.simulatedBrake=error<-.8f?Mathf.Clamp01((-error-.8f)*.13f):0;
                if(muddy[index]&&speed<3&&error>1)input.simulatedThrottle=1f;
            }
            catch(Exception e){Finish("FAIL "+e.Message);}
        }
        static void Cabin(string name,bool backward=false)
        {var c=Camera.main;CompletionSurvey.Capture(name,c.transform.position,c.transform.position+(backward?-c.transform.forward:c.transform.forward)*20);}
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode&&car!=null)Finish("Interrupted");}
        static void Finish(string reason)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            if(input!=null){input.simulatedThrottle=input.simulatedSteering=0;input.simulatedBrake=.6f;}
            Status=reason;File.WriteAllText(CompletionSurvey.Review+"/drive-result.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{reason,elapsed=Time.time-began,progress=lastProgress,total=distances.Last(),maxSpeed,maxLateral,minUp,completed=flow.State==GameFlow.FlowState.Finished,coverage=Object.FindFirstObjectByType<RouteFinish>().Coverage,realHardware=false,poseAndVelocityWritesDuringDrive=0},Newtonsoft.Json.Formatting.Indented));File.WriteAllLines(CompletionSurvey.Review+"/drive.csv",csv);Application.runInBackground=background;car=null;
        }
    }
}
