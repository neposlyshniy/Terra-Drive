using System;
using System.Collections.Generic;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object=UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    public static class DriverHandsInputValidation
    {
        public static string Result {get;private set;}="Not run";
        private static DriverSteeringHands hands;
        private static DriverSeatAdjustment seat;
        private static VehicleXRMode xr;
        private static BasicCarController car;
        private static VehicleInput input;
        private static MozaDrivingInput moza;
        private static MozaBackend oldBackend;
        private static Keyboard keyboard,oldKeyboard;
        private static InputSettings.BackgroundBehavior oldBehavior;
        private static bool oldBackground,hadProfile;
        private static string profile;
        private static Vector3 initialOffset,palmLeft,palmRight,elbow,driveAt;
        private static int stage;
        private static bool holdMeasured;
        private static float heldAngle;
        private static int heldRegrips;
        private static double due,deadline;
        private static readonly List<object> checks=new();
        public static void Start()
        {
            if(!EditorApplication.isPlaying||hands)throw new InvalidOperationException("Start a fresh Play session.");
            hands=Object.FindFirstObjectByType<DriverSteeringHands>();seat=Object.FindFirstObjectByType<DriverSeatAdjustment>();xr=seat.xrMode;
            car=hands.steering.GetComponent<BasicCarController>();input=car.GetComponent<VehicleInput>();moza=Object.FindFirstObjectByType<MozaDrivingInput>();
            DriverHandsPreview.Stop();moza.Mode=DrivingInputMode.Keyboard;oldBackend=moza.backend;
            oldKeyboard=Keyboard.current;keyboard=InputSystem.AddDevice<Keyboard>("Driver hands QA keyboard - temporary");
            oldBehavior=InputSystem.settings.backgroundBehavior;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            oldBackground=Application.runInBackground;Application.runInBackground=true;
            initialOffset=seat.Offset;hadProfile=PlayerPrefs.HasKey(seat.profileKey);profile=PlayerPrefs.GetString(seat.profileKey,"");
            xr.RequestMode(VehicleXRMode.ViewMode.HeadPreview);input.TryLockControls(hands);
            stage=0;checks.Clear();Result="Testing keyboard, simulated MOZA, head independence, seat adjustment and telemetry";
            Delay(2);EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;
        }
        private static void Tick()
        {
            if(!hands||!EditorApplication.isPlaying){Finish("Interrupted");return;}
            EditorApplication.QueuePlayerLoopUpdate();if(EditorApplication.timeSinceStartup<due)return;
            try{
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Stage "+stage);
                switch(stage)
                {
                    case 0:
                        if(car.GroundedWheelCount<4||car.GetComponent<Rigidbody>().linearVelocity.sqrMagnitude>.01f)return;
                        Check("both original skinned forearms render in head preview",hands.Ready&&hands.left.renderer.enabled&&hands.right.renderer.enabled&&xr.ActiveMode==VehicleXRMode.ViewMode.HeadPreview);
                        CheckContact("neutral palms on rim");
                        palmLeft=car.transform.InverseTransformPoint(hands.left.Palm);palmRight=car.transform.InverseTransformPoint(hands.right.Palm);
                        xr.SetPreviewPose(new Vector3(.08f,.04f,.03f),Quaternion.Euler(25,40,8));Delay(.3);break;
                    case 1:
                        Check("head translation/rotation does not carry hands",Vector3.Distance(palmLeft,car.transform.InverseTransformPoint(hands.left.Palm))<.001f&&Vector3.Distance(palmRight,car.transform.InverseTransformPoint(hands.right.Palm))<.001f);
                        xr.SetPreviewPose(Vector3.zero,Quaternion.Euler(30,0,0));input.UnlockControls(hands);Delay(1);break;
                    case 2:
                        if(!seat.CanOpen)return;
                        Check("existing seat adjustment opens",seat.TryOpen());elbow=car.transform.InverseTransformPoint(hands.left.Elbow);
                        Check("seat offset changes through existing API",seat.Move(new Vector3(-.03f,.04f,.08f)));Delay(.3);break;
                    case 3:
                        CheckContact("palms stay on wheel after seat adjustment");
                        Check("forearms adapt to seat, not head",Vector3.Distance(elbow,car.transform.InverseTransformPoint(hands.left.Elbow))>.01f);
                        Check("existing parked input lock active",input.ControlsLocked&&car.CurrentInput.Throttle==0&&car.CurrentInput.Steer==0);
                        seat.Move(seat.limits.maximum-seat.Offset);Delay(.2);break;
                    case 4:
                        CheckContact("palms stay on rim at maximum seat offset");seat.Move(seat.limits.minimum-seat.Offset);Delay(.2);break;
                    case 5:
                        CheckContact("palms stay on rim at minimum seat offset");seat.Cancel();Delay(.3);break;
                    case 6:
                        Check("seat cancel restores user's exact offset",seat.Offset==initialOffset);
                        Check("saved seat preference untouched",PlayerPrefs.HasKey(seat.profileKey)==hadProfile&&PlayerPrefs.GetString(seat.profileKey,"")==profile);
                        Keys();Delay(.25);break;
                    case 7:Keys(Key.D);holdMeasured=false;Delay(4);break;
                    case 8:
                        if(!holdMeasured){if(!AtSteeringPlateau(-1))return;heldAngle=hands.WheelAngle;heldRegrips=hands.Planner.CompletedRegrips;holdMeasured=true;Delay(5);return;}
                        checks.Add(new{hold="D",initial=heldAngle,actual=hands.WheelAngle,requested=hands.steering.RequestedSteeringAngle,road=car.SteeringAngle,before=heldRegrips,after=hands.Planner.CompletedRegrips});
                        Check("D held beyond lock does not spin indefinitely",hands.WheelAngle<-300&&Mathf.Abs(hands.WheelAngle)<=450.1f&&Mathf.Abs(hands.WheelAngle-hands.steering.RequestedSteeringAngle)<15&&hands.Planner.CompletedRegrips==heldRegrips);
                        Check("keyboard D drives existing steering and hand rig",car.CurrentInput.Steer>.9f&&hands.WheelAngle<-100&&!hands.steering.SteeringPreviewActive);
                        CheckContact("keyboard right turn contact");Keys(Key.A);holdMeasured=false;Delay(6.5);break;
                    case 9:
                        if(!holdMeasured){if(!AtSteeringPlateau(1))return;heldAngle=hands.WheelAngle;heldRegrips=hands.Planner.CompletedRegrips;holdMeasured=true;Delay(5);return;}
                        checks.Add(new{hold="A",initial=heldAngle,actual=hands.WheelAngle,requested=hands.steering.RequestedSteeringAngle,road=car.SteeringAngle,before=heldRegrips,after=hands.Planner.CompletedRegrips});
                        Check("A held beyond lock does not spin indefinitely",hands.WheelAngle>300&&Mathf.Abs(hands.WheelAngle)<=450.1f&&Mathf.Abs(hands.WheelAngle-hands.steering.RequestedSteeringAngle)<15&&hands.Planner.CompletedRegrips==heldRegrips);
                        Check("keyboard A reverses wheel and hand animation",car.CurrentInput.Steer<-.9f&&hands.WheelAngle>100);
                        Keys();Delay(.4);break;
                    case 10:driveAt=car.transform.position;Keys(Key.W);Delay(1.2);break;
                    case 11:
                        Check("keyboard throttle still moves original buggy",car.CurrentInput.Throttle>.9f&&Vector3.Distance(driveAt,car.transform.position)>.2f);
                        Check("4DOF telemetry remains fresh while driving",Object.FindFirstObjectByType<VehicleMotionTelemetry>().State==MotionPreviewState.Fresh);
                        Keys();input.TryLockControls(hands);Delay(2);break;
                    case 12:
                        if(car.GetComponent<Rigidbody>().linearVelocity.sqrMagnitude>.01f)return;
                        input.UnlockControls(hands);moza.backend=MozaBackend.SoftwareSimulator;moza.simulatedConnected=true;moza.simulatedSteering=moza.simulatedThrottle=moza.simulatedBrake=0;moza.Mode=DrivingInputMode.MOZA;Delay(.6);break;
                    case 13:
                        Check("MOZA software simulator arms without native SDK",moza.Selected==DrivingInputSource.MOZA&&!moza.WaitingForRelease&&NativeMozaSdkApi.InstallCalls==0);
                        moza.simulatedSteering=.85f;Delay(3);break;
                    case 14:
                        Check("simulated MOZA right turn reaches existing wheel",car.CurrentInput.Steer>.7f&&hands.WheelAngle<-90);
                        CheckContact("MOZA right grip");moza.simulatedSteering=-.85f;Delay(4);break;
                    case 15:
                        Check("simulated MOZA reverse steering drives hands",car.CurrentInput.Steer<-.7f&&hands.WheelAngle>90);
                        CheckContact("MOZA left grip");moza.simulatedSteering=0;moza.Mode=DrivingInputMode.Auto;moza.simulatedConnected=false;Delay(.4);break;
                    case 16:
                        Check("Auto disconnected returns to keyboard",moza.Selected==DrivingInputSource.Keyboard);Keys();Delay(.3);break;
                    case 17:Keys(Key.D);Delay(3);break;
                    case 18:
                        Check("Auto fallback keyboard animates same rig",car.CurrentInput.Steer>.9f&&hands.WheelAngle<-70);
                        Keys();moza.Mode=DrivingInputMode.Keyboard;Delay(.5);break;
                    case 19:
                        Check("no native MOZA session or installation",NativeMozaSdkApi.InstallCalls==0&&!WindowsMozaDevice.HasOwner);
                        Check("no duplicate controller or Animator",hands.GetComponentsInChildren<Animator>().Length==0&&hands.GetComponentsInChildren<Rigidbody>().Length==0);
                        Check("VR head preview still active",xr.ActiveMode==VehicleXRMode.ViewMode.HeadPreview&&xr.xrCamera.enabled&&!xr.desktopCamera.enabled);
                        Finish("PASS");return;
                }
                stage++;
            }catch(Exception e){checks.Add(new{error=e.Message,stage});Finish("FAIL");}
        }
        private static void CheckContact(string name)=>Check(name,hands.left.ContactError<.015f&&hands.right.ContactError<.015f&&string.IsNullOrEmpty(hands.Error));
        private static bool AtSteeringPlateau(int direction)=>direction*hands.WheelAngle>300&&Mathf.Abs(hands.WheelAngle-hands.steering.RequestedSteeringAngle)<3&&hands.Planner.Stage==DriverHandoverPhase.Turning;
        private static void Check(string name,bool passed){checks.Add(new{name,passed});if(!passed)throw new InvalidOperationException(name);}
        private static void Keys(params Key[] keys)=>InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));
        private static void Delay(double seconds){due=EditorApplication.timeSinceStartup+seconds;deadline=due+12;}
        private static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)Finish("Interrupted");}
        private static void Finish(string status)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            if(seat&&seat.IsAdjusting)seat.Cancel();if(input&&hands)input.UnlockControls(hands);
            if(moza){moza.Mode=DrivingInputMode.Keyboard;moza.backend=oldBackend;moza.simulatedConnected=false;moza.simulatedSteering=moza.simulatedThrottle=moza.simulatedBrake=0;}
            if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);if(oldKeyboard!=null&&oldKeyboard.added)oldKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior=oldBehavior;Application.runInBackground=oldBackground;
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,checks,hardware=TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit(),limitation="Software input simulation; no physical MOZA or headset."});hands=null;keyboard=null;
        }
    }
}
