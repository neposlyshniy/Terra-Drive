#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Threading;
using TerraDrive.Game;
using TerraDrive.Input;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using TerraDrive.VR;
using MotionCore.Vehicle.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TerraDrive.Hardware.Editor
{
    // Virtual Input System devices and private MMF only. Never arms real equipment.
    public static class DustboundIntegrationChecks
    {
        const string Dir = "Library/DustboundIntegration", Profile = "QA_DustboundInput";
        static readonly List<object> checks = new();
        static Joystick wheel, stick;
        static void Check(string name, bool pass)
        {
            checks.Add(new { name, pass });
            if (!pass)
            {
                if(flow!=null&&!flow.mainMenu)
                {
                    var shift=flow.vehicleStop.vehicle.GetComponent<T16000MDirectionSelector>();var car=flow.vehicleStop.vehicle;
                    Save("failure-state.json",new {focus=Application.isFocused,flow.State,source.Selected,source.AllowsHardwareDriving,source.CommandGate,
                        car.SpeedKph,car.CurrentInput.Brake,car.CurrentInput.Throttle,car.Direction,source.vehicleInput.ControlsLocked,
                        enabled=shift?.isActiveAndEnabled,shift?.Status,shift?.LastAttempt,shift?.RawAxis,shift?.CanShift,
                        raw=stick?.GetChildControl<AxisControl>("direction").ReadUnprocessedValue()});
                }
                throw new InvalidOperationException(name);
            }
        }
        static bool Near(double a, double b, double tolerance = .00001) => Math.Abs(a-b) < tolerance;
        static void Save(string file, object data) => File.WriteAllText(Dir+"/"+file, Newtonsoft.Json.JsonConvert.SerializeObject(data, Newtonsoft.Json.Formatting.Indented));
        static void Register()
        {
            var controls = new List<string>();
            int offset = 16;
            foreach (string n in new[] {"wheel", "gas", "brake", "direction"})
            { controls.Add($"{{\"name\":\"{n}\",\"layout\":\"Axis\",\"format\":\"FLT\",\"offset\":{offset}}}"); offset += 4; }
            for (int i=1;i<=13;i++) controls.Add($"{{\"name\":\"button{i}\",\"layout\":\"Button\",\"format\":\"BIT\",\"offset\":32,\"bit\":{i-1}}}");
            InputSystem.RegisterLayout("{\"name\":\"DustboundJoystickQA\",\"extend\":\"Joystick\",\"controls\":["+string.Join(",",controls)+"]}",
                name:"DustboundJoystickQA",matches:new InputDeviceMatcher().WithProduct("TerraDrive Dustbound QA.*"));
        }
        static Joystick Connect(string product) => (Joystick)InputSystem.AddDevice(new InputDeviceDescription
            { interfaceName="HID", product="TerraDrive Dustbound QA "+product, manufacturer="SOFTWARE TEST ONLY", serial=product });
        static AxisControl Axis(InputDevice d,string name) => d.GetChildControl<AxisControl>(name);
        static void Value(InputDevice d,string name,float value) => InputSystem.QueueDeltaStateEvent(Axis(d,name),value);
        static void Buttons(uint mask) => InputSystem.QueueDeltaStateEvent(wheel.GetChildControl<ButtonControl>("button1"), (byte)mask);
        static void Flush() => InputSystem.Update();
        static UsbAxesProfile MakeProfile() => new()
        {
            steering=UsbAxisBinding.Capture(Axis(wheel,"wheel"),0,1),
            throttle=UsbAxisBinding.Capture(Axis(wheel,"gas"),0,1),
            brake=UsbAxisBinding.Capture(Axis(wheel,"brake"),0,1),
            direction=UsbAxisBinding.Capture(Axis(stick,"direction"),0,-1)
        };
        static void SetProfile()
        {
            UsbHardware.SaveAxes(MakeProfile());
            var b = new UsbButtonProfile();
            for (int i=0;i<13;i++) b.bindings[i]=new UsbButtonBinding {control=UsbControlAddress.From(wheel.GetChildControl<ButtonControl>("button"+(i+1)))};
            UsbHardware.SaveButtons(b);
            var shared=SimulatorControls.Current; shared.backend=MozaBackend.InputSystem;
            shared.menu=new[]{5,7,8,6,1,2}; shared.ignition=36; shared.pause=38;
            shared.seatToggle=24;shared.seatUp=20;shared.seatDown=21;shared.seatReset=22;shared.recenter=23;
            if(!shared.Save(out var error)) throw new InvalidOperationException(error);
        }
        static void Cleanup()
        {
            if(wheel?.added==true) InputSystem.RemoveDevice(wheel);
            if(stick?.added==true) InputSystem.RemoveDevice(stick);
            wheel=stick=null;
        }
        public static void RunOffline()
        {
            Directory.CreateDirectory(Dir); checks.Clear(); string oldProfile=GameSave.ActiveProfile;
            try
            {
                GameSave.ActiveProfile=Profile; Register(); wheel=Connect("wheel"); stick=Connect("stick"); Flush(); SetProfile();
                Check("real nonsynthetic AxisControl enumeration",UsbHardware.AxisControls().Contains(Axis(wheel,"wheel"))&&!Axis(wheel,"wheel").synthetic);
                Check("neutral calibration arms USB input",UsbHardware.Ready);
                Check("exact dead zone and inverted pedal normalization",Near(UsbAxisBinding.Normalize(.035f,0,1),0)&&Near(UsbAxisBinding.Normalize(-.8f,1,-2),(.9-.035)/.965));
                using(var device=new InputSystemMozaDevice())
                {
                    device.Start(); var first=device.Poll(MotionClock.Now);
                    Thread.Sleep(650); var next=device.Poll(MotionClock.Now);
                    Check("unchanged USB state remains valid after a 650ms frame stall",first.Connected&&next.Fresh(MotionClock.Now,.25)&&next.Sequence>first.Sequence);
                    Value(wheel,"wheel",.6f);Value(wheel,"gas",.8f);Flush(); var sample=device.Poll(MotionClock.Now);
                    Check("raw axes reach calibrated vehicle commands",sample.Calibrated&&sample.Steering>.58f&&sample.Throttle>.79f);
                    Value(wheel,"brake",.7f);Flush();sample=device.Poll(MotionClock.Now);
                    Check("brake priority prevents simultaneous throttle",sample.Brake>.68f&&sample.Throttle==0);
                    Value(wheel,"wheel",0);Value(wheel,"gas",0);Value(wheel,"brake",0);Flush();
                    Buttons(1);Flush();var frame=UsbHardware.ReadButtons(1,MotionClock.Now);
                    Save("button-state.json",new {ready=UsbHardware.MenuButtonsReady,raw=wheel.GetChildControl<ButtonControl>("button1").ReadUnprocessedValue(),pressed=wheel.GetChildControl<ButtonControl>("button1").wasPressedThisFrame,frame.Low,frame.PressedLow,paths=UsbHardware.Buttons.bindings.Select(x=>new {x.control.path,resolved=x.button?.path}).ToArray()});
                    Check("physical control path maps held state to existing logical Dpad up",frame.Held(SimulatorControls.Current.menu[0]));
                    Buttons(0);Flush();
                    InputSystem.RemoveDevice(wheel);
                    Check("actual removal immediately invalidates input",!device.Poll(MotionClock.Now).Connected&&!UsbHardware.Ready);
                    wheel=Connect("wheel");Value(wheel,"gas",.8f);Flush();
                    Check("reconnect with held accelerator requires neutral",!device.Poll(MotionClock.Now).Connected);
                    Value(wheel,"gas",0);Flush();
                    Check("saved fingerprint rebinds after device ID changes",device.Poll(MotionClock.Now).Connected&&UsbHardware.MenuButtonsReady);
                    UsbHardware.Reload(); Check("calibration and buttons reload from local preferences",UsbHardware.Ready&&UsbHardware.MenuButtonsReady);
                }
                var combined=MakeProfile(); combined.brake=UsbAxisBinding.Capture(Axis(wheel,"gas"),0,-1);
                Check("opposite-direction combined pedals supported",combined.Valid);
                combined.brake.travel=1;Check("duplicate same-direction pedal assignment rejected",!combined.Valid);
                CheckMotion();
                Check("FFB permanently disabled",!ForceFeedbackPolicy.GameOutputEnabled);
                Check("native SDK never initialized",NativeMozaSdkApi.InstallCalls==0&&!WindowsMozaDevice.HasOwner);
                Save("offline.json",new {status="PASS",checks,physicalHardwareTested=false});
            }
            catch(Exception e) {Save("offline.json",new {status="FAIL",checks,error=e.ToString()});throw;}
            finally {Cleanup(); GameSave.ActiveProfile=oldProfile;UsbHardware.Reload();}
        }
        static void CheckMotion()
        {
            Check("kinematics accepts finite sample",MotionKinematics.TryCalculate(Quaternion.identity,new Vector3(3,4,0),Vector3.zero,new Vector3(0,1,0),.02f,out var raw,out _));
            Check("local acceleration vector clamped to 20 m/s2",Near(Math.Sqrt(raw.Surge*raw.Surge+raw.Sway*raw.Sway+raw.Heave*raw.Heave),20,.0001));
            Check("yaw radians converted to degrees per second",Near(raw.Yaw,Mathf.Rad2Deg,.0001));
            MotionKinematics.TryCalculate(Quaternion.Euler(-12,0,8),Vector3.zero,Vector3.zero,Vector3.zero,.02f,out raw,out _);
            Check("signed pitch and roll follow body Euler angles",Near(raw.Pitch,-12,.0001)&&Near(raw.Roll,8,.0001));
            var p=new MotionSignalProcessor();var input=new MotionChannels(10,-5,40,8,-4,12);
            Check("reference signal filter accepts sample",p.TryProcessReference(input,.02,out var filtered,out _));
            Check("pitch/roll pass through; yaw/surge/sway use dt/(.06+dt)",Near(filtered.Pitch,10)&&Near(filtered.Roll,-5)&&Near(filtered.Yaw,10)&&Near(filtered.Surge,2)&&Near(filtered.Sway,-1));
            Check("heave retains rising peaks immediately",Near(filtered.Heave,12));
            p.TryProcessReference(default,.02,out filtered,out _);Check("heave decays with tau .12",Near(filtered.Heave,12*6.0/7));
            p.Reset();p.TryProcessReference(default,.02,out filtered,out _);Check("reset clears all filter state",Enumerable.Range(0,6).All(i=>filtered[i]==0));
            Check("nonfinite telemetry rejected",!p.TryProcessReference(new MotionChannels(double.NaN,0,0,0,0,0),.02,out _,out _));
            var c=new SequentialDirectionGesture();c.Sample(0,.15f,.65f);
            Check("one shift per excursion",c.Sample(1,.15f,.65f)==1&&c.Sample(-1,.15f,.65f)==0);
            c.Sample(0,.15f,.65f);Check("centre rearms next reverse gesture",c.Sample(-1,.15f,.65f)==-1);
            var shared=SimulatorControls.Current;
            Check("shift requires full stop, released throttle and service brake",T16000MDirectionSelector.Permitted(0,0,1,shared)&&!T16000MDirectionSelector.Permitted(1,0,1,shared)&&!T16000MDirectionSelector.Permitted(0,.1f,1,shared)&&!T16000MDirectionSelector.Permitted(0,0,0,shared));
            string channel="TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N");
            using var map=MemoryMappedFile.CreateOrOpen(channel,48);using var reader=map.CreateViewAccessor(0,48);
            using var sender=_4DOF.MotionTelemetrySender.CreateDiagnosticSender(channel);
            sender.Data.Set(1,2,3,4,5,6);sender.Start();Thread.Sleep(180);
            var values=new double[6];reader.ReadArray(0,values,0,6);
            Check("independent MMF receiver reads 48-byte six-double order",values.SequenceEqual(new double[]{1,2,3,4,5,6})&&sender.PacketsWritten>2&&_4DOF.MotionTelemetrySender.SendIntervalMs==20);
            sender.Stop();reader.ReadArray(0,values,0,6);Check("stop writes six zeros and joins worker",values.All(x=>x==0)&&!sender.WorkerAlive);
        }

        static readonly string[] Scenes={"MainMenu","Level01_ForestValley","Level02_MountainPass","Level03_AfterRain"};
        static int sceneIndex, phase;static double due;
        static bool pendingTick;
        static GameFlow flow;static MozaDrivingInput source;
        static bool oldOptionsEnabled;static EnterPlayModeOptions oldOptions;
        static InputSettings.BackgroundBehavior oldBackground;
        static readonly List<object> scenes=new();
        public static void RunPlay()
        {
            Directory.CreateDirectory(Dir);checks.Clear();scenes.Clear();sceneIndex=0;
            oldOptionsEnabled=EditorSettings.enterPlayModeOptionsEnabled;oldOptions=EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled=true;EditorSettings.enterPlayModeOptions=EnterPlayModeOptions.DisableDomainReload;
            EditorApplication.playModeStateChanged+=StateChanged;OpenNext();
        }
        static void OpenNext()
        {
            if(sceneIndex==Scenes.Length)
            {Save("play.json",new {status="PASS",checks,scenes,physicalHardwareTested=false,nativeSdkInstalls=NativeMozaSdkApi.InstallCalls});Restore();EditorApplication.Exit(0);return;}
            EditorSceneManager.OpenScene("Assets/Scenes/"+Scenes[sceneIndex]+".unity");
            SessionState.SetBool("TerraDrive.DustboundQA",true);EditorApplication.isPlaying=true;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void TestProfile()
        {
            if(!SessionState.GetBool("TerraDrive.DustboundQA",false))return;
            GameSave.ActiveProfile=Profile;var save=new GameSave(Profile);save.Data.controlMode=1;save.Save();
        }
        static void StateChanged(PlayModeStateChange state)
        {
            if(state==PlayModeStateChange.EnteredPlayMode)
            {
                EditorWindow.GetWindow(Type.GetType("UnityEditor.GameView,UnityEditor")).Focus();
                new GameObject("QA Input System player-loop probe").AddComponent<HardwarePlayProbe>();
                phase=0;pendingTick=false;due=EditorApplication.timeSinceStartup+2;EditorApplication.update+=Tick;
            }
            if(state==PlayModeStateChange.EnteredEditMode)
            {SessionState.SetBool("TerraDrive.DustboundQA",false);sceneIndex++;EditorApplication.delayCall+=OpenNext;}
        }
        static void Tick()
        {
            if(EditorApplication.timeSinceStartup<due || pendingTick)return;
            pendingTick=true; HardwarePlayProbe.Pending=TickInPlayer; EditorApplication.QueuePlayerLoopUpdate();
        }
        static void TickInPlayer()
        {
            pendingTick=false;
            try
            {
                switch(phase++)
                {
                    case 0:
                        oldBackground=InputSystem.settings.backgroundBehavior;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
                        Application.runInBackground=true;
                        flow=Object.FindFirstObjectByType<GameFlow>();source=flow.menuInput.source;
                        flow.ReloadProfile(Profile);Register();wheel=Connect("wheel");stick=Connect("stick");Flush();SetProfile();
                        source.backend=MozaBackend.InputSystem;source.Mode=DrivingInputMode.Auto;source.RetryDevice();break;
                    case 1:
                        Check(Scenes[sceneIndex]+" USB production backend acquires",source.WheelAvailable&&source.JoystickAvailable&&(flow.mainMenu||source.Selected==DrivingInputSource.MOZA));
                        Check(Scenes[sceneIndex]+" one input owner, no SDK or FFB",source.OwnsInput&&NativeMozaSdkApi.InstallCalls==0&&!ForceFeedbackPolicy.GameOutputEnabled);
                        Thread.Sleep(650);break;
                    case 2:
                        Check(Scenes[sceneIndex]+" render stall causes no equipment-loss pause",source.DrivingFault==null&&(flow.mainMenu||flow.State==GameFlow.FlowState.Driving));
                        if(flow.mainMenu)
                        {UsbHardwareSetup.Begin(flow);Check("calibration opens within existing UI",UsbHardwareSetup.IsOpenFor(flow)&&SimulatorControls.Capturing);UsbHardwareSetup.Active.Close();FinishScene();return;}
                        Value(wheel,"brake",1);break;
                    case 3: Value(stick,"direction",0);break;
                    case 4: Value(stick,"direction",-1);break;
                    case 5:
                        Check(Scenes[sceneIndex]+" real raw longitudinal axis selects F",flow.vehicleStop.vehicle.Direction==DriveDirection.Forward);
                        Value(stick,"direction",0);break;
                    case 6: Value(stick,"direction",1);break;
                    case 7:
                        Check(Scenes[sceneIndex]+" centred opposite gesture selects N",flow.vehicleStop.vehicle.Direction==DriveDirection.Neutral);
                        Value(stick,"direction",0);Value(wheel,"brake",0);InputSystem.RemoveDevice(wheel);break;
                    case 8:
                        Check(Scenes[sceneIndex]+" actual USB removal invokes safety pause",flow.State==GameFlow.FlowState.Paused&&source.DrivingFault!=null&&flow.vehicleStop.vehicle.CurrentInput.Throttle==0);
                        Check(Scenes[sceneIndex]+" pause invalidates platform source and writer",!Object.FindFirstObjectByType<XDOFTelemetryAdapter>().Running&&!Object.FindFirstObjectByType<VehicleMotionTelemetry>().Snapshot.Valid);
                        wheel=Connect("wheel");Value(wheel,"gas",.8f);break;
                    case 9:
                        Check(Scenes[sceneIndex]+" held pedal reconnect cannot resume",UsbHardware.Axes.throttle.Value>.7f&&!source.ReadyAfterFault());
                        Value(wheel,"gas",0);break;
                    case 10:
                        flow.Resume();Check(Scenes[sceneIndex]+" deliberate safe resume restores driving",flow.State==GameFlow.FlowState.Driving);break;
                    case 11:
                        Check(Scenes[sceneIndex]+" motion source warms after resume",Object.FindFirstObjectByType<VehicleMotionTelemetry>().Snapshot.Valid);
                        Buttons(128);break;
                    case 12:
                        Check(Scenes[sceneIndex]+" assigned MENU button opens pause",flow.State==GameFlow.FlowState.Paused);
                        Buttons(0);break;
                    case 13: Buttons(128);break;
                    case 14:
                        Check(Scenes[sceneIndex]+" assigned MENU button closes pause",flow.State==GameFlow.FlowState.Driving);
                        Buttons(0);
                        FinishScene();return;
                }
                due=EditorApplication.timeSinceStartup+.7;
            }
            catch(Exception e)
            {EditorApplication.update-=Tick;Save("play.json",new {status="FAIL",sceneIndex,phase,checks,error=e.ToString(),fault=source?.DrivingFault,gate=source?.CommandGate});Cleanup();Restore();Debug.LogException(e);EditorApplication.Exit(1);}
        }
        static void FinishScene()
        {
            EditorApplication.update-=Tick;scenes.Add(new {scene=Scenes[sceneIndex],status="PASS"});
            source.Mode=DrivingInputMode.Keyboard;Cleanup();InputSystem.settings.backgroundBehavior=oldBackground;EditorApplication.isPlaying=false;
        }
        static void Restore()
        {EditorSettings.enterPlayModeOptions=oldOptions;EditorSettings.enterPlayModeOptionsEnabled=oldOptionsEnabled;}
        public static void Build()
        {
            if(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Dir+"/play.json"))["status"]?.ToString()!="PASS")
                throw new InvalidOperationException("Play Mode checks must pass before packaging");
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D11});
            AssetDatabase.SaveAssets();
            const string staging="Builds/University_InputSystem_Staging";
            typeof(SimulatorPreparationChecks).GetMethod("BuildWindowsAt",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{staging});
            foreach(string file in Directory.GetFiles("Builds/University"))
                if(new[]{".md",".json",".txt",".ini"}.Contains(Path.GetExtension(file).ToLowerInvariant()))File.Copy(file,Path.Combine(staging,Path.GetFileName(file)),true);
            File.Copy("Tools/University/INPUTSYSTEM-START.md",Path.Combine(staging,"README-UNIVERSITY.md"),true);
            Save("build.json",new {status="PASS",folder=Path.GetFullPath(staging),scenes=EditorBuildSettings.scenes.Where(x=>x.enabled).Select(x=>x.path).ToArray(),graphics=PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64).Select(x=>x.ToString()).ToArray(),ffb=false});
        }
        public static void FinalChecksAndBuild()
        {
            RunOffline();
            Save("approval-regression.json",Newtonsoft.Json.JsonConvert.DeserializeObject(PlugAndPlayChecks.Run()));
            typeof(UrgentVRHotfixChecks).GetMethod("CheckXrLifetime",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
            Save("xr-lifetime.json",new {status="PASS",test="Fake loader retained on scene transfer and stopped on exit",physicalHeadsetTested=false});
            Build();
        }
    }
}
#endif
