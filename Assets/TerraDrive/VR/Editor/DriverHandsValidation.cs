using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object=UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    public static class DriverHandsValidation
    {
        public static string Result {get;private set;}="Not run";
        private static DriverSteeringHands hands;
        private static int stage,frame;
        private static double due,deadline;
        private static readonly List<object> checks=new();
        private static float maxPalmError,maxStep,maxWristBend,maxBoneStep;
        private static int samples,transfers,openFrames,slideFrames;
        private static bool movingRight,movingLeft;
        private static Quaternion lastL,lastR;
        private static float lastAngle;
        private static readonly float[] Targets={55,170,720,1080,-1080,0,1080,-1080,0};
        private static readonly float[] Speeds={120,180,240,240,360,300,900,900,300};
        public static string MathChecks()
        {
            var evidence=new List<object>();
            void Check(string name,bool ok){evidence.Add(new{name,passed=ok});if(!ok)throw new InvalidOperationException(name);}
            var p=new DriverRegripPlanner();p.Reset(0);
            Check("NaN rejected",!p.Step(float.NaN,.02f));Check("Infinity rejected",!p.Step(float.PositiveInfinity,.02f));
            Check("pause does not animate",!p.Step(100,0)&&p.Left.Angle==180&&p.Right.Angle==0);
            float angle=0;float max=0;int releases=0;bool one=true,finite=true;
            foreach(float target in new[]{1080f,-1080f,0f})
            {
                while(Mathf.Abs(angle-target)>.01f)
                {
                    angle=Mathf.MoveTowards(angle,target,300*.01f);float oldL=p.Left.Angle,oldR=p.Right.Angle;p.Step(angle,.01f);
                    max=Mathf.Max(max,Mathf.Abs(p.Left.Angle-oldL),Mathf.Abs(p.Right.Angle-oldR));
                    one&=p.Left.Phase==DriverHandPhase.Holding||p.Right.Phase==DriverHandPhase.Holding;
                    finite&=DriverRegripPlanner.Finite(p.Left.Angle)&&DriverRegripPlanner.Finite(p.Right.Angle);
                    if(p.Left.Grip<.1f||p.Right.Grip<.1f)releases++;
                }
            }
            for(int i=0;i<400;i++)p.Step(0,.01f);
            Check("three turns both directions finite",finite);
            Check("supporting hand always holding",one);
            Check("both hands repeatedly regrip",p.Left.Regrips>3&&p.Right.Regrips>3);
            Check("fingers open during transfers",releases>50);
            Check("continuous hand angles without wrap teleport",max<12);
            Check("neutral grip recovered",Mathf.Abs(p.Left.Angle-180)<1&&Mathf.Abs(p.Right.Angle)<1&&p.Left.Grip>.99f&&p.Right.Grip>.99f);
            return Newtonsoft.Json.JsonConvert.SerializeObject(new{status="PASS",checks=evidence,maxAngularStep=max,leftRegrips=p.Left.Regrips,rightRegrips=p.Right.Regrips});
        }
        public static void StartVisualSweep()
        {
            if(!DriverHandsPreview.Start())throw new InvalidOperationException(DriverHandsPreview.Error);
            hands=Object.FindFirstObjectByType<DriverSteeringHands>();hands.ResetChoreography();
            stage=frame=samples=transfers=openFrames=slideFrames=0;maxPalmError=maxStep=maxWristBend=maxBoneStep=0;movingRight=movingLeft=false;
            checks.Clear();lastAngle=hands.WheelAngle;lastL=hands.left.forearm.rotation;lastR=hands.right.forearm.rotation;
            DriverHandsPreview.Target=Targets[0];DriverHandsPreview.Speed=Speeds[0];due=EditorApplication.timeSinceStartup;deadline=due+100;
            Result="Running visible rig ±3-turn sweep, forward/reverse/fast";EditorApplication.update+=Sweep;
        }
        private static void Sweep()
        {
            try
            {
                if(!EditorApplication.isPlaying||!hands||!DriverHandsPreview.Active)throw new InvalidOperationException("Sweep interrupted");
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Sweep deadline");
                EditorApplication.QueuePlayerLoopUpdate();
                if(frame!=Time.frameCount)
                {
                    frame=Time.frameCount;samples++;
                    maxPalmError=Mathf.Max(maxPalmError,hands.left.ContactError,hands.right.ContactError);
                    if(samples>2){maxStep=Mathf.Max(maxStep,hands.LastPalmStep);maxBoneStep=Mathf.Max(maxBoneStep,Quaternion.Angle(lastL,hands.left.forearm.rotation),Quaternion.Angle(lastR,hands.right.forearm.rotation));}
                    lastL=hands.left.forearm.rotation;lastR=hands.right.forearm.rotation;
                    maxWristBend=Mathf.Max(maxWristBend,Vector3.Angle(hands.left.hand.position-hands.left.forearm.position,hands.left.hand.TransformVector(hands.left.fingerAxisLocal)),Vector3.Angle(hands.right.hand.position-hands.right.forearm.position,hands.right.hand.TransformVector(hands.right.fingerAxisLocal)));
                    var l=hands.Planner.Left;var r=hands.Planner.Right;
                    if(l.Phase!=DriverHandPhase.Holding&&r.Phase!=DriverHandPhase.Holding)throw new InvalidOperationException("Both hands released");
                    if(l.Phase==DriverHandPhase.Transferring||r.Phase==DriverHandPhase.Transferring)transfers++;
                    if(l.Grip<.1||r.Grip<.1)openFrames++;
                    if(l.Sliding||r.Sliding)slideFrames++;
                    movingRight|=hands.WheelAngle>lastAngle+.1f;movingLeft|=hands.WheelAngle<lastAngle-.1f;lastAngle=hands.WheelAngle;
                    var expected=hands.steering.steeringRestRotation*Quaternion.AngleAxis(hands.WheelAngle,Vector3.right);
                    if(Quaternion.Angle(expected,hands.steering.steeringWheel.localRotation)>.1f)throw new InvalidOperationException("Hands angle differs from actual wheel");
                }
                if(Mathf.Abs(hands.WheelAngle-Targets[stage])>.2f){due=EditorApplication.timeSinceStartup;return;}
                if(EditorApplication.timeSinceStartup-due<1.6)return;
                checks.Add(new{angle=Targets[stage],speed=Speeds[stage],leftRegrips=hands.Planner.Left.Regrips,rightRegrips=hands.Planner.Right.Regrips});
                if(++stage<Targets.Length){DriverHandsPreview.Target=Targets[stage];DriverHandsPreview.Speed=Speeds[stage];due=EditorApplication.timeSinceStartup;return;}
                if(maxPalmError>.015||maxStep>.16||maxBoneStep>35||maxWristBend>56||!movingLeft||!movingRight||transfers<20||openFrames<20||hands.Planner.Left.Regrips<4||hands.Planner.Right.Regrips<4)throw new InvalidOperationException("Rig continuity/contact/regrip metric exceeded");
                Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status="PASS",checks,samples,maxPalmError,maxPalmStepMetres=maxStep,maxForearmStepDegrees=maxBoneStep,maxWristBendDegrees=maxWristBend,transferFrames=transfers,fingersOpenFrames=openFrames,supportingSlideFrames=slideFrames,leftRegrips=hands.Planner.Left.Regrips,rightRegrips=hands.Planner.Right.Regrips,hardware=TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit()});
                EditorApplication.update-=Sweep;DriverHandsPreview.Stop();
            }
            catch(Exception e){Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status="FAIL",error=e.Message,stage,samples,maxPalmError,maxStep,maxBoneStep,maxWristBend});EditorApplication.update-=Sweep;DriverHandsPreview.Stop();}
        }

        private static bool pauseForTransfer;
        private static int showcaseHand;
        private static float showcaseTarget;
        public static void Showcase(float target,bool transfer,int specificHand=0)
        {
            EditorApplication.isPaused=false;
            if(!DriverHandsPreview.Start())throw new InvalidOperationException(DriverHandsPreview.Error);
            pauseForTransfer=transfer;showcaseHand=specificHand;showcaseTarget=target;DriverHandsPreview.Speed=130;DriverHandsPreview.Target=target;
            deadline=EditorApplication.timeSinceStartup+20;EditorApplication.update-=ShowcaseTick;EditorApplication.update+=ShowcaseTick;
        }
        private static void ShowcaseTick()
        {
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(!h||!EditorApplication.isPlaying||EditorApplication.timeSinceStartup>deadline){EditorApplication.update-=ShowcaseTick;return;}
            bool reached=pauseForTransfer?((showcaseHand<=0&&h.Planner.Left.Phase==DriverHandPhase.Transferring&&h.Planner.Left.Time>.12f)||(showcaseHand>=0&&h.Planner.Right.Phase==DriverHandPhase.Transferring&&h.Planner.Right.Time>.12f)):Mathf.Abs(h.WheelAngle-showcaseTarget)<.5f;
            if(reached){EditorApplication.isPaused=true;EditorApplication.update-=ShowcaseTick;}
        }
    }
}
