using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Game;
using TerraDrive.Input;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using TerraDrive.VR;
using ThrustmasterT16000M;
using Object=UnityEngine.Object;
namespace TerraDrive.Hardware.Editor
{
    public static class SimulatorPreparationChecks
    {
        public const string Profile="QA_ControlsPreparation_v1",Dir="Library/ControlsPreparation";
        public static void BuildWindows() => BuildWindowsAt("Builds/HardwareValidation/Windows");

        public static void BuildUniversity()
        {
            const string folder = "Builds/University";
            BuildWindowsAt(folder);
            foreach (var fileName in new[] { "README-UNIVERSITY.md", "University-Hardware.json", "Hardware-Parameters.md" })
            {
                var target = Path.Combine(folder, fileName);
                // Preserve any operator's calibration file on subsequent builds.
                if (fileName == "University-Hardware.json" && File.Exists(target)) continue;
                File.Copy(Path.Combine("Tools/University", fileName), target, overwrite: true);
            }
            Debug.Log("Terra Drive University package ready at " + Path.GetFullPath(folder));
        }

        private static void BuildWindowsAt(string folder)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (!HardwareReadinessAudit.Scenes.All(scenes.Contains) || !scenes.Contains("Assets/Scenes/MainMenu.unity"))
                throw new InvalidOperationException("Windows build needs MainMenu and all three routes.");
            Directory.CreateDirectory(folder);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = folder + "/Terra Drive.exe",
                target = BuildTarget.StandaloneWindows64
            });
            if (report == null || report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Windows hardware validation build: " + (report?.summary.result.ToString() ?? "see Unity build log"));
            foreach (var file in new[] { "MOZA_SDK.dll", "MOZA_API_C.dll", "MOZA_API_CSharp.dll",
                "4DOF.dll", "ThrustmasterT16000M.dll", "UnityOpenXR.dll", "openxr_loader.dll" })
                if (!Directory.EnumerateFiles(folder, file, SearchOption.AllDirectories).Any())
                    throw new FileNotFoundException("Windows build lacks " + file);
            Debug.Log("Terra Drive Windows hardware validation: build and MOZA DLL checks passed.");
        }
        static Keyboard keyboard,oldKeyboard;static InputDevice stick;static Joystick oldStick;
        static MozaDrivingInput source;static BasicCarController car;static GameFlow flow;static DriverSeatAdjustment seat;
        static T16000MDirectionSelector selector;static bool background;static InputSettings.BackgroundBehavior inputBackground;
        static Vector3 seatBefore;static float volumeBefore;static int seatMoveButton;
        static Queue<(Action action,double delay)> steps;static double due;static float moved;static Vector3 from;
        static readonly List<object> checks=new();public static string Result {get;private set;}="Not run";
        public static string Prepare(int index)
        {
            if(EditorApplication.isPlaying||UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)throw new InvalidOperationException("Stop Play and save pending edits.");
            var qa=new GameSave(Profile);qa.Data.controlMode=0;qa.Save();
            EditorSceneManager.OpenScene(HardwareReadinessAudit.Scenes[index]);SessionState.SetBool("TerraDrive.ControlsQA",true);return "QA profile queued";
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void ProfileBeforeScene(){if(SessionState.GetBool("TerraDrive.ControlsQA",false)){GameSave.ActiveProfile=Profile;SessionState.SetBool("TerraDrive.ControlsQA",false);}}
        public static void Start()
        {
            if(!EditorApplication.isPlaying||source!=null||WindowsMozaDevice.HasOwner||NativeMozaSdkApi.InstallCalls!=0||T16000MInput.IsConnected)
                throw new InvalidOperationException("Offline Play required with no real device/SDK owner.");
            source=Object.FindFirstObjectByType<MozaDrivingInput>();car=Object.FindFirstObjectByType<BasicCarController>();flow=Object.FindFirstObjectByType<GameFlow>();
            seat=Object.FindFirstObjectByType<DriverSeatAdjustment>();seatBefore=seat.Offset;seatMoveButton=seat.Offset.z<seat.limits.maximum.z-.02f?5:7;selector=car.GetComponent<T16000MDirectionSelector>();
            flow.ReloadProfile(Profile);flow.Store.Data.masterVolume=.65f;source.backend=MozaBackend.SoftwareSimulator;source.Mode=DrivingInputMode.Keyboard;
            var s=SimulatorControls.Current;s.backend=MozaBackend.SoftwareSimulator;s.menu=new[]{5,7,8,6,1,2};s.ignition=36;s.pause=38;s.seatToggle=24;s.seatUp=20;s.seatDown=21;s.seatReset=22;s.recenter=23;
            s.axisCenter=.15f;s.axisEngage=.65f;s.invertLongitudinal=false;s.Save(out _);flow.menuInput.Configure(null);
            background=Application.runInBackground;Application.runInBackground=true;inputBackground=InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            EditorApplication.playModeStateChanged+=OnState;
            oldKeyboard=Keyboard.current;oldStick=Joystick.current;keyboard=InputSystem.AddDevice<Keyboard>("Simulator QA keyboard");
            InputSystem.RegisterLayout("{\"name\":\"TerraDriveAxisQA\",\"extend\":\"Joystick\"}",name:"TerraDriveAxisQA",matches:new InputDeviceMatcher().WithInterface("TerraDriveQA").WithProduct("T\\.16000M AXIS QA"));
            ConnectStick();
            checks.Clear();steps=new();Result="Running";Axis(.9f);Keys();
            source.simulatedConnected=false;source.Mode=DrivingInputMode.MOZA;
            Add(()=>Check("one shared source / vehicle / XR / flow",Object.FindObjectsByType<BasicCarController>(FindObjectsSortMode.None).Length==1&&Object.FindObjectsByType<GameFlow>(FindObjectsSortMode.None).Length==1&&Object.FindObjectsByType<VehicleXRMode>(FindObjectsSortMode.None).Length==1),1);
            Add(()=>Check("explicit MOZA waits for its first snapshot without protective pause",flow.State==GameFlow.FlowState.Driving&&
                source.DrivingFault==null&&source.Selected==DrivingInputSource.None&&car.CurrentInput.Throttle==0));
            Add(()=>{source.simulatedConnected=true;source.simulatedSteering=.45f;Pedals(true,true);});
            Add(()=>Check("held gas on first hardware snapshot cannot reach vehicle",source.WaitingForRelease&&car.CurrentInput.Throttle==0));
            Add(()=>Pedals(true));
            Add(()=>Check("released accelerator allows steering and held service brake without centering",source.AllowsHardwareDriving&&
                car.CurrentInput.Steer>.4f&&car.CurrentInput.Brake>.95f&&car.CurrentInput.Throttle==0));
            Add(()=>{source.simulatedSteering=0;Pedals();});
            Add(()=>Check("held axis on connection does not shift",car.Direction==DriveDirection.Neutral&&T16000MInput.IsConnected&&selector.RawAxis>.8f));
            Add(()=>Pedals(true));Add(()=>Axis(0));Add(()=>Axis(.9f));Add(()=>Check("N forward becomes F",car.Direction==DriveDirection.Forward));
            Add(()=>Axis(-.9f));Add(()=>Check("opposite excursion without centre cannot rearm",car.Direction==DriveDirection.Forward));
            Add(()=>Axis(0));Add(()=>Axis(-.9f));Add(()=>Check("F backward becomes N",car.Direction==DriveDirection.Neutral),.5);
            Add(()=>Check("held backward does not skip N",car.Direction==DriveDirection.Neutral));
            Add(()=>Axis(0));Add(()=>Axis(-.9f));Add(()=>Check("N backward becomes R",car.Direction==DriveDirection.Reverse));
            Add(()=>Axis(0));Add(()=>Axis(.9f));Add(()=>Check("R forward becomes N",car.Direction==DriveDirection.Neutral));
            Add(()=>{Axis(0);Pedals();});Add(()=>Axis(.9f));Add(()=>Check("shift rejected without service brake",car.Direction==DriveDirection.Neutral));
            Add(()=>Pedals(true));Add(()=>Check("pressing brake after rejected gesture does not queue shift",car.Direction==DriveDirection.Neutral));
            Add(()=>Axis(0));Add(()=>Axis(.9f));Add(()=>Check("new centred gesture accepted with brake",car.Direction==DriveDirection.Forward));
            Add(()=>{Axis(0);Pedals(true,true);});Add(()=>Axis(-.9f));Add(()=>Check("throttle blocks neutral shift too",car.Direction==DriveDirection.Forward));
            Add(()=>Pedals(true));Add(()=>Check("release throttle does not execute rejected gesture",car.Direction==DriveDirection.Forward));
            Add(()=>Axis(0));Add(()=>Axis(-.9f));Add(()=>Check("retry after centre reaches N",car.Direction==DriveDirection.Neutral));
            Add(()=>{Axis(0);s.invertLongitudinal=true;s.Save(out _);});Add(()=>Axis(-.9f));Add(()=>Check("axis inversion is shared and effective",car.Direction==DriveDirection.Forward));
            Add(()=>{Axis(0);s.invertLongitudinal=false;s.Save(out _);Pedals();source.Mode=DrivingInputMode.Keyboard;});
            Add(()=>Keys(Key.S,Key.N));Add(()=>Check("keyboard N works with same safety guard",car.Direction==DriveDirection.Neutral));
            Add(()=>Keys());Add(()=>Keys(Key.F));Add(()=>Check("keyboard obeys service-brake requirement",car.Direction==DriveDirection.Neutral));
            Add(()=>Keys(Key.S));Add(()=>Keys(Key.S,Key.F));Add(()=>Check("keyboard F still works when stopped and braked",car.Direction==DriveDirection.Forward));
            Add(()=>Keys(Key.S));Add(()=>Keys(Key.S,Key.N));Add(()=>Keys());Add(()=>Keys(Key.Space));Add(()=>Check("Space no longer commands handbrake",!car.CurrentInput.Handbrake&&car.CurrentInput.Brake==0));
            Add(()=>{Keys();source.simulatedConnected=true;flow.Store.Data.controlMode=2;source.Mode=DrivingInputMode.MOZA;});
            Add(()=>{Check("software MOZA selected without native SDK",source.Selected==DrivingInputSource.MOZA&&NativeMozaSdkApi.InstallCalls==0);Button(36);},.6);
            Add(()=>{Check("SDK START starts existing engine",car.IgnitionState!=EngineState.Off);Button(0);},1.8);
            Add(()=>Check("engine reaches Running",car.IgnitionState==EngineState.Running));
            foreach(float amount in new[]{.2f,.5f,1f})
            {float value=amount;Add(()=>source.simulatedThrottle=value);Add(()=>Check("analog gas "+value,Mathf.Abs(car.CurrentInput.Throttle-s.calibration.throttle.Map(value))<.02f));}
            Add(()=>source.simulatedThrottle=0,.6);
            Add(()=>Button(2));Add(()=>{Check("physical B alone does not pause driving",flow.State==GameFlow.FlowState.Driving);Button(0);});
            Add(()=>Button(38));Add(()=>{Check("SDK MENU opens pause",flow.State==GameFlow.FlowState.Pausing||flow.State==GameFlow.FlowState.Paused);Button(0);},1.5);
            Add(()=>Button(7));Add(()=>{Check("Dpad navigates actual pause rows",flow.panel.Selected==1);Button(0);});
            Add(()=>Button(1));Add(()=>{Check("A opens actual settings",flow.panel.Layout==MenuLayout.Settings);Button(0);volumeBefore=flow.Store.Data.masterVolume;});
            Add(()=>Button(8));Add(()=>{Check("Left returns to the tabs without editing",flow.panel.Options[flow.panel.Selected].section&&flow.Store.Data.masterVolume==volumeBefore);Button(0);});
            Add(()=>Button(7));Add(()=>{Check("Down switches to the controls tab",flow.panel.Options[flow.panel.Selected].title=="УПРАВЛЕНИЕ");Button(0);});
            Add(()=>Button(5));Add(()=>Button(0));
            Add(()=>Button(6));Add(()=>{Check("Right enters the settings column without editing",!flow.panel.Options[flow.panel.Selected].section&&flow.Store.Data.masterVolume==volumeBefore);Button(0);});
            Add(()=>Button(1));Add(()=>{Check("A starts editing a setting",flow.panel.SettingsEditing);Button(0);});
            Add(()=>{Keys(Key.LeftArrow);Button(6);});
            Add(()=>{Keys();Button(0);Check("only the MOZA direction adjusts settings",flow.Store.Data.masterVolume>volumeBefore);});
            Add(()=>Button(2));Add(()=>{Check("B saves the edited setting and returns to navigation",flow.panel.Layout==MenuLayout.Settings&&
                !flow.panel.SettingsEditing&&new GameSave(Profile).Data.masterVolume>volumeBefore);Button(0);});
            Add(()=>Button(2));Add(()=>{Button(0);Check("B returns from settings to pause",flow.panel.Layout==MenuLayout.Buttons);});
            Add(()=>Button(2));Add(()=>{Button(0);Check("B returns from pause",flow.State==GameFlow.FlowState.Driving);},.4);
            Add(()=>Button(24));Add(()=>{Check("assignable ES button opens existing seat mode",seat.IsAdjusting);Button(0);});
            Add(()=>Button(seatMoveButton));Add(()=>{Check("Dpad moves seat through existing API",Mathf.Abs(seat.Offset.z-seatBefore.z)>.005f);Button(0);});
            Add(()=>Button(2));Add(()=>{Button(0);Check("B cancels seat without opening pause",!seat.IsAdjusting&&flow.State==GameFlow.FlowState.Driving);},.4);
            Add(()=>Button(36));Add(()=>{Button(0);Check("START stops existing engine",car.IgnitionState!=EngineState.Running);},1.3);
            Add(()=>{flow.Store.Data.controlMode=0;source.Mode=DrivingInputMode.Keyboard;Keys();});
            Add(()=>Keys(Key.I),1.8);
            Add(()=>Keys(Key.S));
            Add(()=>Keys(Key.S,Key.F));Add(()=>{Keys(Key.W);from=car.transform.position;},1.7);
            Add(()=>{moved=Vector3.Distance(car.transform.position,from);Check("unchanged buggy physically accelerates",moved>.1f&&car.SpeedKph>.1f);Axis(-.9f);},.25);
            Add(()=>{Check("moving vehicle rejects shift",car.Direction==DriveDirection.Forward);Keys(Key.S);},2.5);
            Add(()=>{Keys();Axis(0);source.simulatedConnected=false;source.Mode=DrivingInputMode.Auto;});
            Add(()=>{Check("Auto finds keyboard without MOZA",source.AllowsKeyboardDriving);source.simulatedConnected=true;});
            Add(()=>Check("Auto finds MOZA and Thrustmaster",source.AllowsHardwareDriving&&source.JoystickAvailable));
            var adapter=Object.FindFirstObjectByType<XDOFTelemetryAdapter>();
            var feedback=Object.FindFirstObjectByType<MozaForceFeedback>();
            void StartDiagnostic()
            {
                Check("private motion session starts while driving",
                    adapter.StartDiagnostic("TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N")));
            }
            Add(StartDiagnostic);
            Add(()=>
            {
                Check("live private motion packets",adapter.Packets>0);
                Check("FFB finite and native output blocked in Editor",feedback!=null&&
                    float.IsFinite(feedback.NormalizedForce)&&!feedback.ArmAfterBenchApproval(.01f,false));
                Pedals(false,true);
            });
            Add(()=>source.simulatedConnected=false);
            Add(()=>Check("MOZA loss brakes, drops gas and stops active motion output",
                flow.State!=GameFlow.FlowState.Driving&&car.CurrentInput.Throttle==0&&!adapter.Running));
            Add(()=>{Axis(.9f);source.simulatedConnected=true;},1.8);
            Add(()=>{flow.Resume();Check("reconnect with held controls cannot resume",flow.State==GameFlow.FlowState.Paused);});
            Add(()=>{Pedals();Axis(0);});
            Add(()=>{flow.Resume();Check("neutral controls and explicit resume restore driving",flow.State==GameFlow.FlowState.Driving);});
            Add(StartDiagnostic);
            Add(()=>{InputSystem.RemoveDevice(stick);stick=null;});
            Add(()=>Check("Thrustmaster loss stops motion and selects fallback in Auto",
                flow.State!=GameFlow.FlowState.Driving&&!adapter.Running&&source.Selected==DrivingInputSource.Keyboard));
            Add(()=>{ConnectStick();Axis(0);},1.2);
            Add(()=>{flow.Resume();Check("centred reconnected stick can resume",flow.State==GameFlow.FlowState.Driving);});
            Add(StartDiagnostic);
            var view=flow.view;
            var activeView=typeof(VehicleXRMode).GetProperty(nameof(VehicleXRMode.ActiveMode));
            var recovery=typeof(VehicleXRMode).GetProperty(nameof(VehicleXRMode.TrackingRecoveryRequired));
            Add(()=>activeView.SetValue(view,VehicleXRMode.ViewMode.VirtualReality),1.2);
            Add(()=>
            {
                flow.Resume();
                Check("VR display/pose loss closes motion output and blocks driving",
                    view.TrackingRecoveryRequired&&!adapter.Running&&flow.State==GameFlow.FlowState.Paused);
                // Test seam: simulated successful return of the OpenXR display.
                recovery.SetValue(view,false);
                Check("restored VR does not resume automatically",flow.State==GameFlow.FlowState.Paused);
                flow.Resume();
            });
            Add(StartDiagnostic);
            Add(()=>{Check("finish accepted by existing game flow",flow.CompleteLevel());});
            Add(()=>Check("finish closes private motion output and a paused route cannot start it",
                !adapter.Running&&!adapter.StartDiagnostic("TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N"))));
            Add(()=>{Check("native SDK never installed",NativeMozaSdkApi.InstallCalls==0);Finish("PASS");});
            EditorApplication.update+=Tick;due=EditorApplication.timeSinceStartup+1;
        }
        static void Add(Action a,double delay=.22)=>steps.Enqueue((a,delay));
        static void Tick()
        {
            if(EditorApplication.timeSinceStartup<due)return;
            try{if(steps.Count==0)return;var step=steps.Dequeue();step.action();due=EditorApplication.timeSinceStartup+step.delay;}
            catch(Exception e){Finish("FAIL "+e);}
        }
        static void Check(string name,bool passed){checks.Add(new{name,passed,state=flow.State.ToString(),direction=car.Direction.ToString(),speed=car.SpeedKph,axis=selector.RawAxis,selector.Status,selector.Armed,car.CurrentInput,source.CommandGate,source.DrivingFault,source.WheelAvailable,source.JoystickAvailable,source.WaitingForRelease,readyAfterFault=source.ReadyAfterFault(),flow.vehicleStop.Stopped,focus=Application.isFocused,keyboardId=Keyboard.current?.deviceId,testKeyboardId=keyboard?.deviceId});if(!passed)throw new InvalidOperationException(name);}
        static void Keys(params Key[] keys){keyboard.MakeCurrent();InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));}
        static void Button(int n){source.simulatedButtonsLow=n==0?0:1UL<<n;}
        static void Pedals(bool braking=false,bool throttle=false)
        {
            source.simulatedBrake=braking?1f:0f;
            source.simulatedThrottle=throttle?1f:0f;
        }
        static void Axis(float y)=>InputSystem.QueueStateEvent(stick,new AxisState{stick=new Vector2(0,y)});
        static void ConnectStick()=>stick=InputSystem.AddDevice(
            new UnityEngine.InputSystem.Layouts.InputDeviceDescription{interfaceName="TerraDriveQA",product="T.16000M AXIS QA"});
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode&&source!=null)Finish("Interrupted");}
        static void Finish(string status)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            if(keyboard!=null){Keys();InputSystem.RemoveDevice(keyboard);keyboard=null;}if(stick!=null){InputSystem.RemoveDevice(stick);stick=null;}
            if(oldKeyboard!=null&&oldKeyboard.added)oldKeyboard.MakeCurrent();if(oldStick!=null&&oldStick.added)oldStick.MakeCurrent();
            if(source!=null){Button(0);source.Mode=DrivingInputMode.Keyboard;source.backend=MozaBackend.WindowsSdk;source.simulatedThrottle=source.simulatedBrake=source.simulatedSteering=0;source.simulatedConnected=source.freezeSimulator=false;}
            if(flow!=null&&GameSave.ActiveProfile==Profile){flow.Store.Data.controlMode=0;flow.Store.Save();}
            Application.runInBackground=background;InputSystem.settings.backgroundBehavior=inputBackground;
            Directory.CreateDirectory(Dir);Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,checks,moved,nativeInstalls=NativeMozaSdkApi.InstallCalls,hardwareTested=false},Newtonsoft.Json.Formatting.Indented);
            File.WriteAllText(Dir+"/"+UnityEngine.SceneManagement.SceneManager.GetActiveScene().name+"-controls.json",Result);source=null;
        }
        [StructLayout(LayoutKind.Explicit,Size=12)]
        struct AxisState:IInputStateTypeInfo
        {public FourCC format=>new FourCC('J','O','Y');[FieldOffset(0)] public uint buttons;[FieldOffset(4)] public Vector2 stick;}
    }
}
