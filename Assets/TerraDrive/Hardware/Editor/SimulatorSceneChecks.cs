using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using TerraDrive.VR;
using ThrustmasterT16000M;
using MotionCore.Vehicle.Controllers;
using Object=UnityEngine.Object;
namespace TerraDrive.Hardware.Editor
{
    public static class SimulatorSceneChecks
    {
        static int stage,managerId;static double due,timeout;
        static SimulatorControls shared;static string saved;static List<object> checks;
        static readonly string[] targets={"Assets/Scenes/Level02_MountainPass.unity","Assets/Scenes/Level01_ForestValley.unity","Assets/Scenes/MainMenu.unity","Assets/Scenes/Level02_MountainPass.unity"};
        public static string Result {get;private set;}="Not run";
        public static void Start()
        {
            if(!EditorApplication.isPlaying||GameSave.ActiveProfile!=SimulatorPreparationChecks.Profile||NativeMozaSdkApi.InstallCalls!=0)throw new InvalidOperationException("Offline QA profile required");
            shared=SimulatorControls.Current;shared.backend=MozaBackend.SoftwareSimulator;shared.axisEngage=.72f;shared.Save(out _);saved=JsonUtility.ToJson(shared);
            managerId=Object.FindFirstObjectByType<T16000MManager>().GetInstanceID();stage=0;checks=new();Result="Running";
            Load();EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;
        }
        static void Load()
        {
            var flow=Object.FindFirstObjectByType<GameFlow>();flow.Store.Data.controlMode=2;flow.Store.Save();
            flow.transfer.Load(targets[stage],flow.view,flow.panel);due=EditorApplication.timeSinceStartup+1.5;timeout=due+18;
        }
        static void Tick()
        {
            if(EditorApplication.timeSinceStartup<due)return;
            try
            {
                if(SceneManager.GetActiveScene().path!=targets[stage]||SceneTransfer.Busy)
                {if(EditorApplication.timeSinceStartup>timeout)throw new InvalidOperationException("Transition timeout");return;}
                bool menu=targets[stage].Contains("MainMenu");
                var motion=Object.FindFirstObjectByType<VehicleMotionTelemetry>();
                if(!menu&&(motion==null||!motion.Snapshot.IsFreshAt(MotionClock.Now,motion.staleAfterSeconds)))
                {if(EditorApplication.timeSinceStartup>timeout)throw new InvalidOperationException("No fresh telemetry in new scene");return;}
                var flow=Object.FindFirstObjectByType<GameFlow>();var moza=Object.FindFirstObjectByType<MozaDrivingInput>();var input=Object.FindFirstObjectByType<MenuInput>();
                var adapter=Object.FindFirstObjectByType<XDOFTelemetryAdapter>();
                bool pass=SimulatorControls.Current==shared&&JsonUtility.ToJson(shared)==saved&&
                    Object.FindObjectsByType<GameFlow>(FindObjectsSortMode.None).Length==1&&Object.FindObjectsByType<VehicleXRMode>(FindObjectsSortMode.None).Length==1&&
                    Object.FindObjectsByType<T16000MManager>(FindObjectsSortMode.None).Length==1&&Object.FindFirstObjectByType<T16000MManager>().GetInstanceID()==managerId&&
                    input.Buttons.SequenceEqual(shared.menu)&&NativeMozaSdkApi.InstallCalls==0&&
                    (moza==null||ReferenceEquals(moza.calibration,shared.calibration)&&moza.backend==MozaBackend.SoftwareSimulator&&moza.Mode==DrivingInputMode.MOZA)&&
                    (menu||Object.FindObjectsByType<BasicCarController>(FindObjectsSortMode.None).Length==1&&adapter!=null&&!adapter.Running&&!adapter.hardwareOutputEnabled&&motion.body==Object.FindFirstObjectByType<BasicCarController>().GetComponent<Rigidbody>());
                checks.Add(new{scene=targets[stage],pass,sharedInstance=SimulatorControls.Current.GetInstanceID(),managerId,menuBindings=input.Buttons,axisEngage=shared.axisEngage,backend=moza?.backend.ToString(),mode=moza?.Mode.ToString(),telemetryFresh=menu||(motion?.Snapshot.Valid??false)});
                if(!pass)throw new InvalidOperationException("Scene dependency/configuration comparison failed");
                if(++stage==targets.Length){Finish("PASS");return;}Load();
            }
            catch(Exception e){Finish("FAIL "+e);}
        }
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)Finish("Interrupted");}
        static void Finish(string status)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            var flow=Object.FindFirstObjectByType<GameFlow>();if(flow!=null){flow.Store.Data.controlMode=0;flow.Store.Save();flow.ApplySettings();}
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,checks,nativeInstalls=NativeMozaSdkApi.InstallCalls},Newtonsoft.Json.Formatting.Indented);
            File.WriteAllText(SimulatorPreparationChecks.Dir+"/scene-transitions.json",Result);
        }
    }
}
