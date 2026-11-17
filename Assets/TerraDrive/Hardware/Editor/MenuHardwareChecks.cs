#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using mozaAPI;

namespace TerraDrive.Hardware.Editor
{
    /// <summary>Real menu input with an injected fake SDK. No physical button assignments saved.</summary>
    public static class MenuHardwareChecks
    {
        static MozaDrivingInput source;static MenuInput menu;static WindowsMozaDevice fakeDevice;static FakeApi api;
        static int[] saved;static int stage,submit,up;static double due;static bool background;
        static readonly List<object> checks=new();public static string Result{get;private set;}="Not run";
        public static void Start()
        {
            if(!EditorApplication.isPlaying||source!=null)throw new InvalidOperationException("Enter Play and finish previous check.");
            if(WindowsMozaDevice.HasOwner||NativeMozaSdkApi.InstallCalls!=0)throw new InvalidOperationException("Offline menu test cannot take over a real SDK session.");
            source=UnityEngine.Object.FindFirstObjectByType<MozaDrivingInput>();menu=UnityEngine.Object.FindFirstObjectByType<MenuInput>();saved=(int[])menu.Buttons.Clone();
            background=Application.runInBackground;Application.runInBackground=true;source.backend=MozaBackend.SoftwareSimulator;source.Mode=DrivingInputMode.MOZA;source.simulatedConnected=false;
            menu.Configure(new[]{10,11,12,13,14,15});menu.Action+=OnAction;stage=submit=up=0;checks.Clear();Result="RUNNING fake-SDK menu checks";due=EditorApplication.timeSinceStartup+.4;
            EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;
        }
        static void Tick()
        {
            EditorApplication.QueuePlayerLoopUpdate();if(EditorApplication.timeSinceStartup<due)return;
            try
            {
                switch(stage++)
                {
                    case 0:
                        source.RetryDevice();api=new FakeApi();api.Hold(10);fakeDevice=new WindowsMozaDevice(api);if(!fakeDevice.Start())throw new InvalidOperationException(fakeDevice.Error);
                        // Test-only injection into the existing facade, matching existing editor XR test conventions.
                        typeof(MozaDrivingInput).GetField("device",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(source,fakeDevice);Delay(.7);break;
                    case 1:Check("held arrow on reconnect cannot repeat into menu",up==0);api.Hold(0);Delay(.2);break;
                    case 2:api.Hold(10);Delay(.25);break;
                    case 3:Check("fresh press reaches shared menu actions",up==1);Delay(.5);break;
                    case 4:Check("navigation repeats only after normal hold",up>1);api.Hold(0);Delay(.2);break;
                    case 5:api.Tap(14);Delay(.25);break;
                    case 6:Check("complete SDK tap emits exactly one submit",submit==1);Delay(.3);break;
                    case 7:Check("tap does not replay from cached frame",submit==1);api.Hold(14);Delay(.8);break;
                    case 8:Check("held submit does not auto-repeat",submit==2);api.Code=ERRORCODE.NODEVICES;Delay(.3);break;
                    case 9:api.Code=ERRORCODE.NORMAL;Delay(.7);break;
                    case 10:Check("reconnect with held submit cannot confirm",submit==2);api.Hold(120);Delay(.25);break;
                    case 11:api.Tap(14);Delay(.25);break;
                    case 12:Check("unrelated held input does not block rearming mapped actions",submit==3);Finish("PASS");break;
                }
            }
            catch(Exception e){Finish("FAIL "+e.Message);}
        }
        static void OnAction(MenuAction action){if(action==MenuAction.Up)up++;if(action==MenuAction.Submit)submit++;}
        static void Check(string name,bool passed){checks.Add(new{name,passed});if(!passed)throw new InvalidOperationException(name);}
        static void Delay(double d)=>due=EditorApplication.timeSinceStartup+d;
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode&&source!=null)Finish("Interrupted");}
        static void Finish(string status)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            if(menu!=null){menu.Action-=OnAction;menu.Configure(saved);}
            if(source!=null){source.RetryDevice();source.Mode=DrivingInputMode.Keyboard;source.backend=MozaBackend.WindowsSdk;}
            fakeDevice?.Dispose();Application.runInBackground=background;
            Result=HardwareReadinessAudit.Save(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name+"-menu-input",new{status,checks,nativeInstallCalls=NativeMozaSdkApi.InstallCalls,realHardwareTested=false});source=null;
        }
        sealed class FakeApi:IMozaSdkApi
        {
            public ERRORCODE Code=ERRORCODE.NORMAL;readonly HIDButton[] buttons=new HIDButton[128];
            public void Install(){}public void Remove(){}
            public void Hold(int button){for(int i=0;i<buttons.Length;i++)buttons[i]=new HIDButton{startValue=i==button&&button>0,changeNum=-1};}
            public void Tap(int button){Hold(0);buttons[button]=new HIDButton{startValue=false,changeNum=2};}
            public HIDData Read(ref ERRORCODE code)
            {code=Code;var copy=(HIDButton[])buttons.Clone();for(int i=0;i<buttons.Length;i++)buttons[i].changeNum=-1;return new HIDData{buttons=copy,throttle=-32768,brake=-32768,handbrake=-32768,fSteeringWheelAngle=float.NaN};}
        }
    }
}
#endif
