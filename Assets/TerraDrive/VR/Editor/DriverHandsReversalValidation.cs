using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Editor-only, parked visual reversal while a receiving hand is already airborne.</summary>
    public static class DriverHandsReversalValidation
    {
        public static string Status {get;private set;}="Not run";
        public static string Result {get;private set;}="Not run";
        private static DriverSteeringHands hands;
        private static int stage,frame;
        private static float reverseAt,maxStep,maxError,maxRotation;
        private static double deadline;
        private static readonly List<object> snapshots=new();
        private static object worstFrame;
        public static void Start()
        {
            if(!EditorApplication.isPlaying||EditorApplication.isPaused)throw new InvalidOperationException("Unpaused Play required.");
            hands=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(Mathf.Abs(hands.WheelAngle)>2||!DriverHandsPreview.Start())throw new InvalidOperationException("Stop car, return wheel to zero.");
            frame=stage=0;maxStep=maxError=maxRotation=0;snapshots.Clear();worstFrame=null;
            DriverHandsPreview.Speed=160;DriverHandsPreview.Target=450;deadline=EditorApplication.timeSinceStartup+35;
            Status="Waiting for airborne LEFT hand";Result="Running";
            EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=OnState;
        }
        public static void Advance()
        {
            if(stage==1){stage=2;DriverHandsPreview.Target=-450;Status="Reversing during transfer";}
            else if(stage==3){stage=4;Status="Completing receiver grip during reversal";}
            else if(stage==5){stage=6;Status="Continuing to opposite lock";}
            else throw new InvalidOperationException("No captured reversal beat to advance.");
            deadline=EditorApplication.timeSinceStartup+35;EditorApplication.isPaused=false;
        }
        private static void Capture(string name)
        {
            snapshots.Add(new{name,pose=DriverHandsValidation.PoseSnapshot()});Status=name;EditorApplication.isPaused=true;
        }
        private static void Tick()
        {
            try
            {
                if(!hands||!EditorApplication.isPlaying)throw new InvalidOperationException("Interrupted");
                if(EditorApplication.isPaused)return;
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException(Status);
                EditorApplication.QueuePlayerLoopUpdate();
                if(frame!=Time.frameCount)
                {
                    frame=Time.frameCount;if(hands.LastPalmStep>maxStep)worstFrame=new{wheel=hands.WheelAngle,phase=hands.Planner.Stage.ToString(),left=hands.Planner.Left.Phase.ToString(),right=hands.Planner.Right.Phase.ToString(),Time.deltaTime};maxStep=Mathf.Max(maxStep,hands.LastPalmStep);
                    maxError=Mathf.Max(maxError,hands.LeftGrip.PositionError,hands.RightGrip.PositionError);
                    maxRotation=Mathf.Max(maxRotation,hands.LeftGrip.RotationError,hands.RightGrip.RotationError);
                    if(hands.Planner.Left.Phase!=DriverHandPhase.Holding&&hands.Planner.Right.Phase!=DriverHandPhase.Holding)throw new InvalidOperationException("Both hands released");
                }
                if(stage==0&&hands.Planner.Left.Phase==DriverHandPhase.Transferring&&hands.Planner.Left.Progress>.35f)
                {reverseAt=hands.WheelAngle;stage=1;Capture("0-before-reversal-left-airborne");}
                else if(stage==2&&hands.WheelAngle<reverseAt-10)
                {stage=3;Capture("1-reversed-while-left-airborne");}
                else if(stage==4&&hands.Planner.Stage==DriverHandoverPhase.SupportReturn&&hands.Planner.Left.Phase==DriverHandPhase.Holding)
                {stage=5;Capture("2-receiver-secured-before-old-support-release");}
                else if(stage==6&&hands.WheelAngle<=-449.9f&&hands.Planner.Stage==DriverHandoverPhase.Turning)
                {
                    Capture("3-opposite-lock-completed");
                    Finish(maxError<.002f&&maxRotation<.15f&&maxStep<.15f?"PASS":"FAIL","Completed");
                }
            }catch(Exception e){Finish("FAIL",e.Message);DriverHandsPreview.Stop();EditorApplication.isPaused=false;}
        }
        private static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)Finish("Interrupted","Play exit");}
        private static void Finish(string status,string message)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,message,maxPalmStep=maxStep,maxGripPositionError=maxError,maxGripRotationError=maxRotation,worstFrame,snapshots});hands=null;
        }
    }
}
