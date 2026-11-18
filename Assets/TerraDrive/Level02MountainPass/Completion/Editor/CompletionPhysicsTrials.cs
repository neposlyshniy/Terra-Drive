using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionPhysicsTrials
    {
        public const string Profile="QA_Level02Completion";
        static BasicCarController car;static MozaDrivingInput input;static VehicleMotionTelemetry telemetry;
        static WheelSurfaceResponse provider;static RoadSurfaceSystem originalSystem,system;static RoadWaterResistance originalWater,water;
        static GameObject root;static RoadSurfacePatch patch;static RoadPuddle puddle;static Rigidbody body;
        static int trial,stage;static double due,began;static float fromZ,startSpeed,maxSpeed,maxSlip,sumSlip,peakMud,peakWater,exitSpeed;static int samples;static bool background;
        static readonly string[] names={"Dry acceleration","Wet acceleration","Deep mud acceleration","Dry coast 35","Deep mud entry 35","Dry coast 15","Ford 6 cm entry 15","Ford 16 cm entry 15","Ford 16 cm entry 35"};
        static bool DeepMud => trial == 2 || trial == 4;
        static bool ShallowWater => trial == 6;
        static bool HasWater => trial >= 6;
        static float TargetSpeed => trial == 3 || trial == 4 || trial == 8 ? 35f : 15f;
        static readonly List<object> results=new();static readonly List<string> csv=new();public static string Status {get;private set;}="Not run";
        public static string Prepare()
        {
            if(EditorApplication.isPlaying||UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)throw new Exception("Save and stop Play");
            var save=new GameSave(Profile);save.Data.controlMode=0;save.Save();EditorSceneManager.OpenScene("Assets/Scenes/Level02_MountainPass.unity");SessionState.SetBool("TerraDrive.CompletionQA",true);return "QA profile queued; no hardware";
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void QA(){if(SessionState.GetBool("TerraDrive.CompletionQA",false)){GameSave.ActiveProfile=Profile;SessionState.SetBool("TerraDrive.CompletionQA",false);}}
        public static void Start()
        {
            if(!EditorApplication.isPlaying||car!=null||NativeMozaSdkApi.InstallCalls!=0)throw new Exception("Offline Play required");
            car=Object.FindFirstObjectByType<BasicCarController>();body=car.GetComponent<Rigidbody>();input=Object.FindFirstObjectByType<MozaDrivingInput>();telemetry=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            var adapter=Object.FindFirstObjectByType<XDOFTelemetryAdapter>();if(adapter.Running||adapter.hardwareOutputEnabled)throw new Exception("Platform output must remain disabled");
            var flow=Object.FindFirstObjectByType<GameFlow>();flow.ReloadProfile(Profile);var controls=SimulatorControls.Current;controls.backend=MozaBackend.SoftwareSimulator;controls.Save(out _);flow.Store.Data.controlMode=2;flow.ApplySettings();
            input.simulatedConnected=true;input.simulatedSteering=input.simulatedThrottle=input.simulatedBrake=0;
            provider=Object.FindFirstObjectByType<WheelSurfaceResponse>();originalSystem=provider.surfaces;originalWater=Object.FindFirstObjectByType<RoadWaterResistance>();originalWater.enabled=false;
            root=new GameObject("TEMP comparison bench - removed after software test");root.SetActive(false);
            var floor=GameObject.CreatePrimitive(PrimitiveType.Cube);floor.name="Identical flat test ground";floor.transform.SetParent(root.transform,false);floor.transform.position=new Vector3(-350,189.5f,-155);floor.transform.localScale=new Vector3(8,1,180);floor.AddComponent<RoadSurfaceSection>();
            system=root.AddComponent<RoadSurfaceSystem>();var area=new GameObject("Comparison surface");area.transform.SetParent(root.transform,false);area.transform.position=new Vector3(-350,190,-150);patch=area.AddComponent<RoadSurfacePatch>();patch.radii=new Vector2(6,110);patch.feather=.1f;
            var wet=new GameObject("Comparison water - existing puddle model");wet.transform.SetParent(root.transform,false);wet.transform.position=new Vector3(-350,190.16f,-169);puddle=wet.AddComponent<RoadPuddle>();puddle.surveyRadii=new Vector2(3.8f,5f);
            puddle.resistanceScale=originalWater.waters.First(w=>w.name.StartsWith("Ford -")).resistanceScale;
            water=root.AddComponent<RoadWaterResistance>();water.body=body;water.waters=new[]{puddle};water.maximumDeceleration=originalWater.maximumDeceleration;water.dragCoefficient=originalWater.dragCoefficient;water.transitionSeconds=originalWater.transitionSeconds;
            root.SetActive(true);provider.surfaces=system;system.CollectPatches();background=Application.runInBackground;Application.runInBackground=true;
            results.Clear();csv.Clear();csv.Add("trial,seconds,metres,kph,rpm,cvt,throttle,brake,slip,waterDepth,dragNewtons,grounded,mudNewtons");trial=0;stage=0;Status="Running controlled physics trials";due=EditorApplication.timeSinceStartup+.6;
            EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;
        }
        static void Tick()
        {
            if(car==null)return;EditorApplication.QueuePlayerLoopUpdate();if(EditorApplication.timeSinceStartup<due)return;
            try
            {
                if(stage==0)
                {
                    telemetry.StopPreview();input.simulatedThrottle=input.simulatedSteering=0;input.simulatedBrake=0;
                    // Initial conditions ONLY. Every measured run thereafter uses forces and normal inputs.
                    body.position=new Vector3(-350,190.43f,-228);body.rotation=Quaternion.identity;body.linearVelocity=body.angularVelocity=Vector3.zero;
                    patch.enabled=trial<3||DeepMud;patch.response=DeepMud?AssetDatabase.LoadAssetAtPath<RoadSurfaceResponse>(CompletionSurvey.Folder+"/Surfaces/Deep mud.asset"):null;patch.cover=DeepMud?RoadCover.Mud:trial==1?RoadCover.WetDirt:RoadCover.DryDirt;patch.intensity=1;
                    patch.transform.position=new Vector3(-350,190,trial==4?-169:-150);
                    patch.radii=new Vector2(6,trial==4?5:110);patch.irregularity=0;
                    float depth=ShallowWater?.06f:.16f;
                    puddle.enabled=HasWater;puddle.transform.position=new Vector3(-350,190+depth,-169);
                    var depths=Enumerable.Range(0,31*31).Select(i=>depth*Mathf.Clamp01(Mathf.Min(i/31,30-i/31)/4f)).ToArray();
                    puddle.SetBakedDepths(31,31,puddle.surveyRadii,depths,.25f);
                    system.hydrodynamicWater=HasWater;water.enabled=HasWater;system.CollectPatches();Physics.SyncTransforms();stage=1;due=EditorApplication.timeSinceStartup+.7;return;
                }
                if(stage==1)
                {
                    if(input.WaitingForRelease){input.simulatedBrake=0;due=EditorApplication.timeSinceStartup+.15;return;}
                    input.simulatedBrake=.7f;if(car.IgnitionState==EngineState.Off)car.ToggleIgnition();telemetry.RestartPreview();stage=2;due=EditorApplication.timeSinceStartup+1.8;return;
                }
                if(stage==2)
                {
                    if(car.SpeedKph>.08f){due=EditorApplication.timeSinceStartup+.2;return;}
                    if(!input.vehicleInput.TrySelectDirection(DriveDirection.Forward))throw new Exception("Test shift denied despite settled brake");
                    input.simulatedBrake=0;input.simulatedThrottle=trial<3?1:.8f;fromZ=body.position.z;began=EditorApplication.timeSinceStartup;maxSpeed=maxSlip=sumSlip=0;samples=0;startSpeed=peakMud=peakWater=exitSpeed=0;stage=3;
                }
                double seconds=EditorApplication.timeSinceStartup-began;float slip=0;foreach(var wheel in car.GetComponentsInChildren<WheelCollider>())if(wheel.GetGroundHit(out var hit))slip=Mathf.Max(slip,Mathf.Abs(hit.forwardSlip));maxSpeed=Mathf.Max(maxSpeed,car.SpeedKph);maxSlip=Mathf.Max(maxSlip,slip);sumSlip+=slip;samples++;
                if(trial>=3&&stage==3&&body.position.z<-176)
                {
                    input.simulatedThrottle=car.SpeedKph<TargetSpeed?.7f:0;input.simulatedBrake=car.SpeedKph>TargetSpeed+1?.12f:0;
                }
                if(trial>=3&&body.position.z>=-176&&stage==3){input.simulatedThrottle=input.simulatedBrake=0;startSpeed=car.SpeedKph;began=EditorApplication.timeSinceStartup;stage=4;seconds=0;maxSlip=sumSlip=0;samples=1;}
                if(stage==4&&exitSpeed==0f&&body.position.z>=-162f)exitSpeed=car.SpeedKph;
                peakMud=Mathf.Max(peakMud,provider.MudDragNewtons);peakWater=Mathf.Max(peakWater,water.DragNewtons);
                if(samples%5==0)csv.Add(string.Join(",",new object[]{trial,seconds,(body.position.z-fromZ),car.SpeedKph,car.EngineRpm,car.CvtRatio,car.CurrentInput.Throttle,car.CurrentInput.Brake,slip,water.Depth,water.DragNewtons,car.GroundedWheelCount,provider.MudDragNewtons}.Select(v=>Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture))));
                bool done=trial<3?seconds>=8:stage==4&&((body.position.z>=-158&&seconds>=1.8)||seconds>=12);
                if(!done&&seconds>35)throw new Exception("Trial did not reach observation zone");
                if(!done){due=EditorApplication.timeSinceStartup+.04;return;}
                results.Add(new{trial=names[trial],duration=seconds,metres=body.position.z-fromZ,entrySpeed=startSpeed,exitSpeed,finalSpeed=car.SpeedKph,maxSpeed,maxSlip,meanSlip=sumSlip/Mathf.Max(1,samples),peakMud,peakWater,waterDepth=water.Depth,waterDrag=water.DragNewtons,mudDrag=provider.MudDragNewtons,rpm=car.EngineRpm,cvt=car.CvtRatio});
                File.WriteAllText(CompletionSurvey.Review+"/physics-trials.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{status="RUNNING",results},Newtonsoft.Json.Formatting.Indented));File.WriteAllLines(CompletionSurvey.Review+"/physics-trials.csv",csv);
                input.simulatedThrottle=0;input.simulatedBrake=.7f;
                if(++trial==names.Length){Finish("PASS");return;}stage=0;due=EditorApplication.timeSinceStartup+1.2;
            }
            catch(Exception e){Finish("FAIL "+e);}
        }
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode&&car!=null)Finish("Interrupted");}
        static void Finish(string status)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            if(input!=null){input.simulatedThrottle=input.simulatedSteering=input.simulatedBrake=0;input.Mode=DrivingInputMode.Keyboard;}
            if(provider!=null)provider.surfaces=originalSystem;if(originalWater!=null)originalWater.enabled=true;if(root!=null)Object.DestroyImmediate(root);
            var flow=Object.FindFirstObjectByType<GameFlow>();if(flow!=null&&GameSave.ActiveProfile==Profile){flow.Store.Data.controlMode=0;flow.Store.Save();}
            Application.runInBackground=background;Status=status;File.WriteAllText(CompletionSurvey.Review+"/physics-trials.json",Newtonsoft.Json.JsonConvert.SerializeObject(new{status,results,initialConditionsWereReset=true,measuredMotionUsesRealPhysics=true,realHardware=false},Newtonsoft.Json.Formatting.Indented));File.WriteAllLines(CompletionSurvey.Review+"/physics-trials.csv",csv);car=null;
        }
    }
}
