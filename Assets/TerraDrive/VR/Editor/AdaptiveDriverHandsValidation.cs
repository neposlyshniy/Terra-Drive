using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Real keyboard/physics/render observations. Never writes steering, physics or hand poses.</summary>
    [InitializeOnLoad]
    public static class AdaptiveDriverHandsValidation
    {
        private sealed class Case
        {
            public string name;
            public int direction;
            public DriverHandoverPhase stage;
            public DriverHandPhase phase;
            public bool reverse,full,tiny;
        }
        private static readonly List<Case> cases=new();
        private static readonly List<object> evidence=new(),captures=new();
        private static readonly HashSet<string> captured=new();
        private static DriverSteeringHands hands;
        private static BasicCarController car;
        private static WheelCollider[] front;
        private static Keyboard keyboard,oldKeyboard;
        private static InputSettings.BackgroundBehavior oldBehavior;
        private static bool oldBackground,previousAttachedL,previousAttachedR;
        private static int index,stage,frames,lastFrame,versionL,versionR,regripsAtHold,caseRegrips,caseHandovers;
        private static double due,deadline,stageStart,returnStarted;
        private static float maxSync,maxDrift,maxRotationDrift,maxPalmError,maxStep,maxWrist,maxStrain,maxPhysicsSpeed;
        private static float lastWheel,lastPhysicsTime,maxPoseLag,maxBoneStep;
        private static float maxFreeStep,maxRegularStep;
        private static Vector3 lastPalmL,lastPalmR;
        private static object worstStep;
        private static Vector3 pointL,pointR;
        private static Quaternion rotL,rotR,lastForearmL,lastForearmR;
        private static bool heldSampled;
        private static bool writeScreenshots;
        private sealed class CapturedImage {public string path;public byte[] pixels;public int width,height;public bool flipY;}
        private static readonly List<CapturedImage> images=new();
        private static string requestedPhase,appliedPhase;
        private static int appliedDirection;
        public static string Result {get;private set;}="Not run";
        public static bool Running=>hands;

        static AdaptiveDriverHandsValidation()
        {
            EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.ExitingPlayMode)Finish("Interrupted");};
            AssemblyReloadEvents.beforeAssemblyReload+=()=>Finish("Interrupted by reload");
        }
        public static void Start(bool captureScreenshots=false)
        {
            if(Running||!EditorApplication.isPlaying||EditorApplication.isPaused)throw new InvalidOperationException("Fresh unpaused Play required.");
            TerraDrive.Motion.Editor.MotionPreviewSetup.Preflight();
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            var moza=Object.FindFirstObjectByType<MozaDrivingInput>();
            if(!h||!h.Ready||!h.enabled||!h.showHands||moza.Mode!=DrivingInputMode.Keyboard||h.steering.SteeringPreviewActive)
                throw new InvalidOperationException("Visible enabled hands, Keyboard and no diagnostic steering preview required.");
            car=h.steering.GetComponent<BasicCarController>();
            if(car.GetComponent<MotionCore.Vehicle.Input.VehicleInput>().ControlsLocked||car.GetComponent<Rigidbody>().linearVelocity.sqrMagnitude>.01f)
                throw new InvalidOperationException("Stop vehicle and release other test locks.");
            hands=h;front=SteeringSynchronizationValidation.FrontWheels(car);
            oldKeyboard=Keyboard.current;keyboard=InputSystem.AddDevice<Keyboard>("Adaptive hands QA keyboard - temporary");
            oldBehavior=InputSystem.settings.backgroundBehavior;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            oldBackground=Application.runInBackground;Application.runInBackground=true;
            var xr=Object.FindFirstObjectByType<VehicleXRMode>();xr.RequestMode(VehicleXRMode.ViewMode.HeadPreview);xr.SetPreviewPose(Vector3.zero,Quaternion.Euler(30,0,0));
            cases.Clear();writeScreenshots=captureScreenshots;images.Clear();
            foreach(int direction in new[]{1,-1})
            {
                if(!captureScreenshots)cases.Add(new Case{name="tiny turn "+direction,direction=direction,tiny=true});
                cases.Add(new Case{name="full hold and center "+direction,direction=direction,full=true});
                if(captureScreenshots)continue;
                foreach(var handover in new[]{DriverHandoverPhase.ReceiverReach,DriverHandoverPhase.SupportReturn})
                foreach(var phase in new[]{DriverHandPhase.Releasing,DriverHandPhase.Transferring,DriverHandPhase.Grasping})
                foreach(bool reverse in new[]{false,true})cases.Add(new Case{name=(reverse?"reverse":"release")+" "+direction+" "+handover+" "+phase,direction=direction,stage=handover,phase=phase,reverse=reverse});
            }
            index=stage=frames=0;lastFrame=-1;maxSync=maxDrift=maxRotationDrift=maxPalmError=maxStep=maxWrist=maxStrain=maxPhysicsSpeed=maxPoseLag=maxBoneStep=0;
            evidence.Clear();captures.Clear();captured.Clear();previousAttachedL=previousAttachedR=false;
            lastWheel=h.WheelAngle;lastPhysicsTime=Time.fixedTime;
            lastForearmL=h.left.forearm.rotation;lastForearmR=h.right.forearm.rotation;
            lastPalmL=car.transform.InverseTransformPoint(h.left.Palm);lastPalmR=car.transform.InverseTransformPoint(h.right.Palm);
            maxFreeStep=maxRegularStep=0;worstStep=null;
            Directory.CreateDirectory("Library/AdaptiveHandsQA/Screenshots/Final");
            Result="Running real keyboard handovers, phase interruptions, return and head preview";
            BeginCase();RenderPipelineManager.endFrameRendering+=Observe;EditorApplication.update+=Watchdog;
        }
        private static void Keys(int direction)=>InputSystem.QueueStateEvent(keyboard,direction==0?new KeyboardState(Key.Space):new KeyboardState(direction>0?Key.A:Key.D,Key.Space));
        private static void BeginCase(){Keys(0);stage=0;due=EditorApplication.timeSinceStartup+.8;deadline=due+12;heldSampled=false;requestedPhase=appliedPhase=null;appliedDirection=0;}
        private static void Watchdog()
        {
            if(!Running)return;
            if(!EditorApplication.isPlaying||EditorApplication.isPaused){Finish("Interrupted or paused");return;}
            if(EditorApplication.timeSinceStartup>deadline){Finish("FAIL: timeout "+cases[index].name+" stage "+stage);return;}
            EditorApplication.QueuePlayerLoopUpdate();
        }
        private static void Contact(DriverArmIK arm,DriverRegripPlanner.Hand hand,ref bool oldAttached,ref int version,ref Vector3 point,ref Quaternion rotation)
        {
            var w=hands.steering.steeringWheel;var p=w.InverseTransformPoint(arm.Palm);var r=Quaternion.Inverse(w.rotation)*arm.hand.rotation;
            if(hand.Attached&&oldAttached&&version==hand.AnchorVersion)
            {maxDrift=Mathf.Max(maxDrift,w.TransformVector(p-point).magnitude);maxRotationDrift=Mathf.Max(maxRotationDrift,Quaternion.Angle(r,rotation));}
            oldAttached=hand.Attached;version=hand.AnchorVersion;point=p;rotation=r;
        }
        private static float HomeError()=>Mathf.Max(Mathf.Abs(Mathf.DeltaAngle(180,hands.Planner.Left.Angle)),Mathf.Abs(Mathf.DeltaAngle(0,hands.Planner.Right.Angle)));
        private static void Observe(ScriptableRenderContext context,Camera[] cameras)
        {
            if(!Running||lastFrame==Time.frameCount||!cameras.Any(c=>c&&c.cameraType==CameraType.Game))return;
            lastFrame=Time.frameCount;
            try
            {
                frames++;var p=hands.Planner;var c=cases[index];float angle=hands.steering.VisualSteeringAngle;
                float expected=Mathf.Clamp(-(front[0].steerAngle+front[1].steerAngle)*.5f*14.0625f,-450,450);
                maxSync=Mathf.Max(maxSync,Mathf.Abs(angle-expected));maxPoseLag=Mathf.Max(maxPoseLag,Mathf.Abs(angle-hands.WheelAngle));
                if(Time.fixedTime>lastPhysicsTime&&Mathf.Abs(angle-lastWheel)>.01f)maxPhysicsSpeed=Mathf.Max(maxPhysicsSpeed,Mathf.Abs(angle-lastWheel)/(Time.fixedTime-lastPhysicsTime));
                if(Mathf.Abs(angle-lastWheel)>.01f){lastPhysicsTime=Time.fixedTime;lastWheel=angle;}
                Contact(hands.left,p.Left,ref previousAttachedL,ref versionL,ref pointL,ref rotL);Contact(hands.right,p.Right,ref previousAttachedR,ref versionR,ref pointR,ref rotR);
                maxPalmError=Mathf.Max(maxPalmError,hands.left.ContactError,hands.right.ContactError);
                if(frames>2)
                {
                    if(hands.LastPalmStep>maxStep)worstStep=new{angle,Time.deltaTime,wheelStep=hands.LastWheelStep,left=p.Left.Phase.ToString(),right=p.Right.Phase.ToString()};
                    maxStep=Mathf.Max(maxStep,hands.LastPalmStep);maxBoneStep=Mathf.Max(maxBoneStep,Quaternion.Angle(lastForearmL,hands.left.forearm.rotation),Quaternion.Angle(lastForearmR,hands.right.forearm.rotation));
                    if(Time.deltaTime<.025f)maxRegularStep=Mathf.Max(maxRegularStep,hands.LastPalmStep);
                    var l=car.transform.InverseTransformPoint(hands.left.Palm);var r=car.transform.InverseTransformPoint(hands.right.Palm);
                    if(!p.Left.Attached)maxFreeStep=Mathf.Max(maxFreeStep,Vector3.Distance(l,lastPalmL));
                    if(!p.Right.Attached)maxFreeStep=Mathf.Max(maxFreeStep,Vector3.Distance(r,lastPalmR));
                }
                lastPalmL=car.transform.InverseTransformPoint(hands.left.Palm);lastPalmR=car.transform.InverseTransformPoint(hands.right.Palm);
                lastForearmL=hands.left.forearm.rotation;lastForearmR=hands.right.forearm.rotation;
                maxWrist=Mathf.Max(maxWrist,Vector3.Angle(hands.left.hand.position-hands.left.Elbow,hands.left.hand.TransformVector(hands.left.fingerAxisLocal)),Vector3.Angle(hands.right.hand.position-hands.right.Elbow,hands.right.hand.TransformVector(hands.right.fingerAxisLocal)));
                if(p.Left.Attached)maxStrain=Mathf.Max(maxStrain,Mathf.Abs(p.Left.Strain));if(p.Right.Attached)maxStrain=Mathf.Max(maxStrain,Mathf.Abs(p.Right.Strain));
                if(maxSync>.01f||maxPoseLag>.01f||maxPalmError>.015f||!DriverRegripPlanner.Finite(hands.LastPalmStep))throw new InvalidOperationException("Steering synchronization, finite pose or contact failed");
                if(p.Left.Phase!=DriverHandPhase.Holding&&p.Right.Phase!=DriverHandPhase.Holding)throw new InvalidOperationException("No closed supporting hand");
                if(writeScreenshots&&c.full&&stage==1)CaptureProgress(c);
                double now=EditorApplication.timeSinceStartup;
                if(stage==0)
                {
                    if(now<due||Mathf.Abs(angle)>.01f||p.Stage!=DriverHandoverPhase.Turning||HomeError()>3)return;
                    caseRegrips=p.CompletedRegrips;caseHandovers=p.CompletedHandovers;Keys(c.direction);stage=1;stageStart=now;deadline=now+8;
                    if(c.full)Capture("neutral",c);
                }
                else if(stage==1)
                {
                    if(c.tiny)
                    {if(Mathf.Abs(angle)<10)return;Keys(0);stage=3;returnStarted=now;due=now+.15;deadline=now+3;return;}
                    if(c.full)
                    {
                        if(Mathf.Abs(angle)<440)return;
                        if(!heldSampled){due=now+1.8;heldSampled=true;return;}
                        if(now<due)return;
                        if(p.Stage!=DriverHandoverPhase.Turning||HomeError()>3)return;
                        regripsAtHold=p.CompletedRegrips;stage=2;due=now+1;Capture("held lock",c);return;
                    }
                    var active=p.Stage==DriverHandoverPhase.SupportReturn?p.Support:p.Receiver;
                    if(p.Stage!=c.stage||active==null||active.Phase!=c.phase)return;
                    requestedPhase=p.Stage+" / "+active.Phase;
                    Keys(c.reverse?-c.direction:0);appliedDirection=c.reverse?-c.direction:-c.direction;
                    stage=2;due=now+.65;stageStart=now;
                }
                else if(stage==2)
                {
                    if(!c.full&&appliedPhase==null&&Mathf.Sign(p.AngularVelocity)==appliedDirection&&Mathf.Abs(p.AngularVelocity)>100)
                        appliedPhase=p.Stage+" / "+p.Left.Phase+" / "+p.Right.Phase;
                    if(now<due)return;
                    if(c.full&&p.CompletedRegrips!=regripsAtHold)throw new InvalidOperationException("Repeated handovers while holding lock");
                    Keys(0);stage=3;returnStarted=now;due=now+.15;deadline=now+3;
                }
                else if(stage==3)
                {
                    if(now<due)return;
                    if(Mathf.Abs(angle)>.01f||p.Stage!=DriverHandoverPhase.Turning||HomeError()>3)return;
                    if(c.tiny&&p.CompletedRegrips!=caseRegrips)throw new InvalidOperationException("Tiny turn unnecessarily regripped");
                    evidence.Add(new {name=c.name,requestedPhase,firstAppliedReversePhase=appliedPhase,homeError=HomeError(),returnToHomeSeconds=now-returnStarted,regrips=p.CompletedRegrips-caseRegrips,headPreview=Object.FindFirstObjectByType<VehicleXRMode>().ActiveMode.ToString()});
                    if(c.full)Capture("center recovered",c);
                    if(++index==cases.Count){Finish("PASS");return;}
                    BeginCase();
                }
            }
            catch(Exception e){evidence.Add(new{error=e.Message,scenario=cases[index].name,stage});Finish("FAIL");}
        }
        private static void CaptureProgress(Case c)
        {
            var p=hands.Planner;
            if(p.CompletedHandovers-caseHandovers>1)return;
            if(p.Left.Phase==DriverHandPhase.Holding&&p.Right.Phase==DriverHandPhase.Holding&&Mathf.Abs(hands.WheelAngle)>10&&Mathf.Abs(hands.WheelAngle)<60)Capture("both follow",c);
            var active=p.Stage==DriverHandoverPhase.SupportReturn?p.Support:p.Receiver;
            if(active==null)return;
            string key=p.Stage+" "+active.Phase;
            if(active.Phase==DriverHandPhase.Transferring)key+=active.Progress<.5f?" early":" late";
            Capture(key,c);
        }
        private static void Capture(string name,Case c)
        {
            if(!writeScreenshots)return;
            string key=c.direction+" "+name;if(!captured.Add(key))return;
            string side=c.direction>0?"Left":"Right";
            string path="Library/AdaptiveHandsQA/Screenshots/Final/"+side+"-"+captures.Count.ToString("D2")+"-"+name.Replace(' ','_')+".png";
            // Copy the rendered Game buffer asynchronously. Defer PNG encoding/disk I/O until
            // after all motion measurements, so screenshots cannot slow a handover to 10 FPS.
            int width=Screen.width,height=Screen.height;
            var target=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32);target.Create();
            ScreenCapture.CaptureScreenshotIntoRenderTexture(target);
            bool flipY=SystemInfo.graphicsUVStartsAtTop;
            AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32,request=>
            {
                if(!request.hasError)images.Add(new CapturedImage{path=path,pixels=request.GetData<byte>().ToArray(),width=width,height=height,flipY=flipY});
                target.Release();Object.DestroyImmediate(target);
            });
            captures.Add(new {path,frame=Time.frameCount,requestedCapture=name,wheel=hands.WheelAngle,velocity=hands.Planner.AngularVelocity,phase=hands.Planner.Stage.ToString(),left=hands.Planner.Left.Phase.ToString(),right=hands.Planner.Right.Phase.ToString(),leftGrip=hands.Planner.Left.Grip,rightGrip=hands.Planner.Right.Grip});
        }
        public static void Finish(string status)
        {
            if(!Running)return;
            RenderPipelineManager.endFrameRendering-=Observe;EditorApplication.update-=Watchdog;
            if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);if(oldKeyboard!=null&&oldKeyboard.added)oldKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior=oldBehavior;Application.runInBackground=oldBackground;
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,frames,completedCases=evidence.Count,evidence,maxSync,maxPoseLag,maxWheelLocalDriftMetres=maxDrift,maxWheelLocalRotationDriftDegrees=maxRotationDrift,maxPalmError,maxPalmStepMetres=maxStep,maxFreePalmStepMetres=maxFreeStep,maxRegularFramePalmStepMetres=maxRegularStep,worstStep,maxForearmStepDegrees=maxBoneStep,maxWristBendDegrees=maxWrist,maxAttachedStrainDegrees=maxStrain,maxObservedPhysicsWheelSpeed=maxPhysicsSpeed,captures,hardware=TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit(),limitation="Keyboard software input, real vehicle and rendering. Screenshot requests execute at Game frame end; no physical MOZA or headset."});
            File.WriteAllText("Library/AdaptiveHandsQA/Last-Play-Result.json",Result);
            if(writeScreenshots)AsyncGPUReadback.WaitAllRequests();
            foreach(var image in images)
            {
                if(image.flipY)
                {
                    int rowBytes=image.width*4;var row=new byte[rowBytes];
                    for(int y=0;y<image.height/2;y++)
                    {
                        int a=y*rowBytes,b=(image.height-1-y)*rowBytes;
                        Array.Copy(image.pixels,a,row,0,rowBytes);Array.Copy(image.pixels,b,image.pixels,a,rowBytes);Array.Copy(row,0,image.pixels,b,rowBytes);
                    }
                }
                var texture=new Texture2D(image.width,image.height,TextureFormat.RGBA32,false);
                texture.LoadRawTextureData(image.pixels);File.WriteAllBytes(image.path,texture.EncodeToPNG());Object.DestroyImmediate(texture);
            }
            images.Clear();
            hands=null;car=null;keyboard=null;front=null;
        }
    }
}
