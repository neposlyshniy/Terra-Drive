using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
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
        private static float maxPalmError,maxLocalDrift,maxRotationError,maxStep,maxWristBend,maxBoneStep,minGap,maxActualSpeed;
        private static int samples,transfers;
        private static Quaternion lastL,lastR;
        private static float lastAngle,lastTime;
        private static object worstStep,worstWrist,worstBone;
        private sealed class LockSample
        {
            public bool attached;public int version;public Vector3 point;
        }
        private static readonly LockSample leftSample=new(),rightSample=new();
        private static readonly float[] Targets={450,-450,1080,-1080,0,720,-720,0};
        private static readonly float[] Speeds={180,180,300,300,240,900,900,240};
        public static string MathChecks()
        {
            var evidence=new List<object>();void Check(string name,bool passed){evidence.Add(new{name,passed});if(!passed)throw new InvalidOperationException(name);}
            var p=new DriverRegripPlanner();p.Reset(0);
            Check("reject nonfinite wheel",!p.Step(float.NaN,.02f)&&!p.Step(float.PositiveInfinity,.02f));
            Check("pause preserves grip",!p.Step(100,0)&&p.Right.Anchor==0);
            float wheel=0,drift=0;int frames=0;bool support=true,handshake=true;
            foreach(float target in new[]{1080f,-1080f,0f})
            {
                int timeout=0;float settled=0;
                while(settled<1.5f&&timeout++<16000)
                {
                    var oldStage=p.Stage;var oldSupport=p.Support;
                    float oldLA=p.Left.Anchor,oldRA=p.Right.Anchor;
                    int lv=p.Left.AnchorVersion,rv=p.Right.AnchorVersion;
                    float la=p.Left.Angle,ra=p.Right.Angle;
                    bool l=p.Left.Attached,r=p.Right.Attached;
                    p.WheelWindow(out float min,out float max);
                    float next=Mathf.MoveTowards(wheel,Mathf.Clamp(target,min,max),240*.01f),delta=next-wheel;wheel=next;
                    p.Step(wheel,.01f,target-wheel);frames++;
                    if(l&&p.Left.Attached&&lv==p.Left.AnchorVersion)drift=Mathf.Max(drift,Mathf.Abs(p.Left.Angle-la-delta),Mathf.Abs(p.Left.Anchor-oldLA));
                    if(r&&p.Right.Attached&&rv==p.Right.AnchorVersion)drift=Mathf.Max(drift,Mathf.Abs(p.Right.Angle-ra-delta),Mathf.Abs(p.Right.Anchor-oldRA));
                    support&=p.Left.Phase==DriverHandPhase.Holding||p.Right.Phase==DriverHandPhase.Holding;
                    if(oldStage==DriverHandoverPhase.ReceiverReach&&p.Stage==DriverHandoverPhase.SupportReturn)handshake&=p.Receiver.Phase==DriverHandPhase.Holding&&p.Receiver.Grip>=.999f&&oldSupport.Phase==DriverHandPhase.Releasing;
                    settled=Mathf.Abs(wheel-target)<.01f?settled+.01f:0;
                }
                Check("requested wheel target reached "+target,Mathf.Abs(wheel-target)<.01f);
            }
            Check("material anchors never slide while attached",drift<.001f);
            Check("one fully closed supporting hand always remains",support);
            Check("new hand fully closed before old support releases",handshake);
            Check("repeated coordinated handovers",p.CompletedHandovers>8&&p.Left.Regrips>8&&p.Right.Regrips>8);
            // Holding a turned wheel must not cause the previous periodic home-reset animation.
            p.Reset(0);wheel=0;
            for(int i=0;i<1200;i++){p.WheelWindow(out float min,out float max);wheel=Mathf.MoveTowards(wheel,Mathf.Clamp(450,min,max),2.4f);p.Step(wheel,.01f,450-wheel);}
            int count=p.CompletedRegrips;float anchorL=p.Left.Anchor,anchorR=p.Right.Anchor;
            for(int i=0;i<600;i++)p.Step(wheel,.01f);
            Check("held nonzero steering does not loop reset animations",p.CompletedRegrips==count&&p.Left.Anchor==anchorL&&p.Right.Anchor==anchorR);
            int heldCount=p.CompletedRegrips;
            for(int i=0;i<3000;i++)p.Step(450+Mathf.Sin(i*.1f),.01f);
            Check("one-degree physical jitter cannot retrigger handovers",p.CompletedRegrips==heldCount);
            var a=new DriverRegripPlanner();var b=new DriverRegripPlanner();a.Reset(0);b.Reset(0);float aw=0,bw=0;bool mirror=true;
            for(int i=0;i<1200;i++){a.WheelWindow(out float amin,out float amax);b.WheelWindow(out float bmin,out float bmax);aw=Mathf.MoveTowards(aw,Mathf.Clamp(450,amin,amax),1.8f);bw=Mathf.MoveTowards(bw,Mathf.Clamp(-450,bmin,bmax),1.8f);a.Step(aw,.01f,450-aw);b.Step(bw,.01f,-450-bw);mirror&=a.Left.Phase==b.Right.Phase&&a.Right.Phase==b.Left.Phase&&Mathf.Abs(aw+bw)<.01f;}
            Check("right turn is mirrored left sequence",mirror);
            return Newtonsoft.Json.JsonConvert.SerializeObject(new{status="PASS",checks=evidence,frames,maxMaterialAngularDrift=drift});
        }
        public static void StartVisualSweep()
        {
            if(!DriverHandsPreview.Start())throw new InvalidOperationException(DriverHandsPreview.Error);
            hands=Object.FindFirstObjectByType<DriverSteeringHands>();
            stage=frame=samples=transfers=0;maxPalmError=maxLocalDrift=maxRotationError=maxStep=maxWristBend=maxBoneStep=maxActualSpeed=0;minGap=100;worstStep=worstWrist=worstBone=null;
            leftSample.attached=rightSample.attached=false;checks.Clear();lastAngle=hands.WheelAngle;lastTime=Time.time;
            lastL=hands.left.forearm.rotation;lastR=hands.right.forearm.rotation;
            DriverHandsPreview.Target=Targets[0];DriverHandsPreview.Speed=Speeds[0];due=EditorApplication.timeSinceStartup;deadline=due+160;
            Result="Measuring actual wheel-local palm POSITION AND ROTATION, coordinated handovers and reversals";EditorApplication.update+=Sweep;
        }
        private static void Sample(DriverArmIK arm,DriverRegripPlanner.Hand h,DriverHandContact grip,LockSample old)
        {
            var wheel=hands.steering.steeringWheel;Vector3 point=wheel.InverseTransformPoint(arm.Palm);
            if(h.Attached&&old.attached&&old.version==h.AnchorVersion)
            {
                maxLocalDrift=Mathf.Max(maxLocalDrift,Vector3.Distance(wheel.TransformPoint(point),wheel.TransformPoint(old.point)));
            }
            if(h.Attached)
                maxRotationError=Mathf.Max(maxRotationError,Quaternion.Angle(Quaternion.Inverse(wheel.rotation)*arm.hand.rotation,grip.WheelLocalRotation));
            old.attached=h.Attached;old.version=h.AnchorVersion;old.point=point;
        }
        private static void Sweep()
        {
            try
            {
                if(!EditorApplication.isPlaying||!hands||!DriverHandsPreview.Active)throw new InvalidOperationException("Sweep interrupted");
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Sweep deadline "+stage);
                EditorApplication.QueuePlayerLoopUpdate();
                if(frame!=Time.frameCount)
                {
                    frame=Time.frameCount;samples++;Sample(hands.left,hands.Planner.Left,hands.LeftGrip,leftSample);Sample(hands.right,hands.Planner.Right,hands.RightGrip,rightSample);
                    maxPalmError=Mathf.Max(maxPalmError,hands.left.ContactError,hands.right.ContactError);
                    if(samples>2){if(hands.LastPalmStep>maxStep)worstStep=new{angle=hands.WheelAngle,coordinator=hands.Planner.Stage.ToString(),left=hands.Planner.Left.Phase.ToString(),right=hands.Planner.Right.Phase.ToString(),Time.deltaTime};maxStep=Mathf.Max(maxStep,hands.LastPalmStep);float boneStep=Mathf.Max(Quaternion.Angle(lastL,hands.left.forearm.rotation),Quaternion.Angle(lastR,hands.right.forearm.rotation));if(boneStep>maxBoneStep)worstBone=new{angle=hands.WheelAngle,coordinator=hands.Planner.Stage.ToString(),left=hands.Planner.Left.Phase.ToString(),right=hands.Planner.Right.Phase.ToString(),ldir=(hands.left.hand.position-hands.left.Elbow).normalized.ToString("F3"),rdir=(hands.right.hand.position-hands.right.Elbow).normalized.ToString("F3"),Time.deltaTime};maxBoneStep=Mathf.Max(maxBoneStep,boneStep);}
                    lastL=hands.left.forearm.rotation;lastR=hands.right.forearm.rotation;
                    float wrist=Mathf.Max(Vector3.Angle(hands.left.hand.position-hands.left.forearm.position,hands.left.hand.TransformVector(hands.left.fingerAxisLocal)),Vector3.Angle(hands.right.hand.position-hands.right.forearm.position,hands.right.hand.TransformVector(hands.right.fingerAxisLocal)));
                    if(wrist>maxWristBend)worstWrist=new{angle=hands.WheelAngle,coordinator=hands.Planner.Stage.ToString(),left=hands.Planner.Left.Phase.ToString(),right=hands.Planner.Right.Phase.ToString()};maxWristBend=Mathf.Max(maxWristBend,wrist);
                    if(Time.time>lastTime)maxActualSpeed=Mathf.Max(maxActualSpeed,Mathf.Abs(hands.WheelAngle-lastAngle)/(Time.time-lastTime));
                    lastTime=Time.time;lastAngle=hands.WheelAngle;
                    var l=hands.Planner.Left;var r=hands.Planner.Right;
                    if(l.Phase!=DriverHandPhase.Holding&&r.Phase!=DriverHandPhase.Holding)throw new InvalidOperationException("Both hands released");
                    if(l.Attached&&r.Attached)minGap=Mathf.Min(minGap,Vector3.Distance(hands.left.Palm,hands.right.Palm));
                    if(l.Phase==DriverHandPhase.Transferring||r.Phase==DriverHandPhase.Transferring)transfers++;
                }
                if(Mathf.Abs(hands.WheelAngle-Targets[stage])>.2f){due=EditorApplication.timeSinceStartup;return;}
                if(EditorApplication.timeSinceStartup-due<1.7)return;
                checks.Add(new{angle=Targets[stage],requestedSpeed=Speeds[stage],handovers=hands.Planner.CompletedHandovers});
                if(++stage<Targets.Length){DriverHandsPreview.Target=Targets[stage];DriverHandsPreview.Speed=Speeds[stage];due=EditorApplication.timeSinceStartup;return;}
                if(maxPalmError>.01||maxLocalDrift>.002||maxRotationError>.15||maxStep>.15||maxBoneStep>90||maxWristBend>100||minGap<.09||hands.Planner.CompletedHandovers<8)throw new InvalidOperationException("Contact, continuity, anatomy or handover metric exceeded");
                FinishSweep("PASS",null);
            }catch(Exception e){FinishSweep("FAIL",e.Message);}
        }
        private static void FinishSweep(string status,string error)
        {
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,error,stage,checks,samples,maxPalmError,maxWheelLocalPositionDriftMetres=maxLocalDrift,maxWheelLocalRotationErrorDegrees=maxRotationError,maxPalmStepMetres=maxStep,maxForearmStepDegrees=maxBoneStep,maxWristBendDegrees=maxWristBend,minClosedPalmGapMetres=minGap,maxAppliedWheelSpeed=maxActualSpeed,transferFrames=transfers,handovers=hands?hands.Planner.CompletedHandovers:0,worstStep,worstWrist,worstBone,hardware=TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit()});
            EditorApplication.update-=Sweep;DriverHandsPreview.Stop();
        }

        private static int storyDirection,storyCue;
        public static string StoryStatus {get;private set;}="Not started";
        public static void BeginStoryboard(int direction)
        {
            EditorApplication.isPaused=false;
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(Mathf.Abs(h.WheelAngle)>2)throw new InvalidOperationException("Return the actual wheel to zero first.");
            if(!DriverHandsPreview.Start())throw new InvalidOperationException(DriverHandsPreview.Error);
            storyDirection=direction>=0?1:-1;storyCue=0;DriverHandsPreview.Target=0;DriverHandsPreview.Speed=110;
            StoryStatus="0 straight";EditorApplication.isPaused=true;
        }
        public static void NextStoryboard()
        {
            storyCue++;StoryStatus="Waiting for cue "+storyCue;
            DriverHandsPreview.Target=storyDirection*450;deadline=EditorApplication.timeSinceStartup+35;
            EditorApplication.update-=StoryTick;EditorApplication.update+=StoryTick;EditorApplication.isPaused=false;
        }
        private static void StoryTick()
        {
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(!h||!EditorApplication.isPlaying||EditorApplication.timeSinceStartup>deadline){StoryStatus="Timeout cue "+storyCue;EditorApplication.update-=StoryTick;return;}
            var p=h.Planner;var receiver=storyDirection>0?p.Left:p.Right;var support=storyDirection>0?p.Right:p.Left;
            bool reached=storyCue switch
            {
                1=>Mathf.Abs(h.WheelAngle)>=40,
                2=>p.Stage==DriverHandoverPhase.ReceiverReach&&receiver.Phase==DriverHandPhase.Releasing&&receiver.Time>.035f,
                3=>p.Stage==DriverHandoverPhase.ReceiverReach&&receiver.Phase==DriverHandPhase.Transferring&&receiver.Progress>.2f,
                4=>p.Stage==DriverHandoverPhase.ReceiverReach&&receiver.Phase==DriverHandPhase.Transferring&&receiver.Progress>.72f,
                5=>p.Stage==DriverHandoverPhase.ReceiverReach&&receiver.Phase==DriverHandPhase.Grasping&&receiver.Time>.045f,
                6=>p.Stage==DriverHandoverPhase.SupportReturn&&support.Phase==DriverHandPhase.Releasing&&support.Time>.035f,
                7=>p.Stage==DriverHandoverPhase.SupportReturn&&support.Phase==DriverHandPhase.Transferring&&support.Progress>.45f,
                8=>p.Stage==DriverHandoverPhase.SupportReturn&&support.Phase==DriverHandPhase.Grasping&&support.Time>.045f,
                9=>p.Stage==DriverHandoverPhase.Turning&&p.CompletedHandovers>=1,
                10=>Mathf.Abs(h.WheelAngle)>=330,
                _=>Mathf.Abs(h.WheelAngle)>=449.9f&&p.Stage==DriverHandoverPhase.Turning
            };
            if(reached){StoryStatus="Captured cue "+storyCue;EditorApplication.isPaused=true;EditorApplication.update-=StoryTick;}
        }
        public static string PoseSnapshot()
        {
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();var w=h.steering.steeringWheel;
            object Hand(DriverArmIK arm,DriverRegripPlanner.Hand hand,DriverHandContact grip)=>new{phase=hand.Phase.ToString(),hand.Grip,hand.Anchor,hand.AnchorVersion,angle=hand.Angle,progress=hand.Progress,point=w.InverseTransformPoint(arm.Palm).ToString("F6"),palm=arm.Palm.ToString("F5"),grip.PositionError,grip.RotationError};
            return Newtonsoft.Json.JsonConvert.SerializeObject(new{StoryStatus,paused=EditorApplication.isPaused,wheel=h.WheelAngle,stage=h.Planner.Stage.ToString(),handovers=h.Planner.CompletedHandovers,left=Hand(h.left,h.Planner.Left,h.LeftGrip),right=Hand(h.right,h.Planner.Right,h.RightGrip)});
        }
        // Compatibility with the old one-pose helper. Prefer the ordered storyboard for handovers.
        public static void Showcase(float angle,bool transfer,int specificHand=0)
        {EditorApplication.isPaused=false;if(!DriverHandsPreview.Start())throw new InvalidOperationException(DriverHandsPreview.Error);DriverHandsPreview.Target=angle;DriverHandsPreview.Speed=110;}
    }
}
