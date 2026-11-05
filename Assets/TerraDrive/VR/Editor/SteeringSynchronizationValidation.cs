using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Observes the real wheel colliders and steering bone AFTER LateUpdate, while a
    /// temporary keyboard drives the existing input path. Does not write vehicle physics or poses.</summary>
    [InitializeOnLoad]
    public static class SteeringSynchronizationValidation
    {
        private sealed class Segment
        {
            public string name;
            public Key key;
            public float seconds;
            public Segment(string name, Key key, float seconds) { this.name=name; this.key=key; this.seconds=seconds; }
        }
        private static readonly Segment[] Sequence = {
            new("neutral",Key.None,.8f), new("short A",Key.A,.12f), new("release A",Key.None,.65f),
            new("short D",Key.D,.12f), new("release D",Key.None,.65f),
            new("hold A to lock",Key.A,1.2f), new("keep A held",Key.A,1), new("center after A",Key.None,.65f),
            new("hold D to lock",Key.D,1.2f), new("keep D held",Key.D,1), new("center after D",Key.None,.65f),
            new("A before reverse",Key.A,.12f), new("A to D",Key.D,.18f), new("D before reverse",Key.D,.65f),
            new("D to A",Key.A,.2f), new("finish A",Key.A,.6f), new("final center",Key.None,.7f)
        };
        private static readonly string[] Conditions = { "hands disabled", "hands hidden but enabled", "hands visible and enabled" };
        private static BuggyRigVisuals rig;
        private static BasicCarController car;
        private static DriverSteeringHands hands;
        private static VehicleInput input;
        private static MozaDrivingInput moza;
        private static WheelCollider[] front;
        private static Keyboard keyboard, previousKeyboard;
        private static InputSettings.BackgroundBehavior previousBehavior;
        private static DrivingInputMode previousMode;
        private static bool previousBackground, previousEnabled, previousVisible, strict;
        private static int condition, segment, frames, totalFrames, lastFrame;
        private static double segmentStart, deadline;
        private static float maxError, maxRotationError, maxSourceError, maxUncommandedDelta;
        private static float previousExpected, previousActual, largestSourceAngle, physicalMaximum;
        private static bool havePrevious;
        private static readonly List<object> measurements = new();
        private static readonly List<string> failures = new();
        public static string Result { get; private set; } = "Not run";
        public static bool Running => rig != null;
        public static string Progress => Running ? Conditions[condition]+" / "+Sequence[segment].name : Result;

        static SteeringSynchronizationValidation()
        {
            AssemblyReloadEvents.beforeAssemblyReload += () => Stop("Interrupted by reload");
            EditorApplication.playModeStateChanged += s => { if(s==PlayModeStateChange.ExitingPlayMode)Stop("Interrupted by Play exit"); };
        }

        public static WheelCollider[] FrontWheels(BasicCarController controller)
        {
            var axleArray=new SerializedObject(controller).FindProperty("axles");
            var result=new List<WheelCollider>();
            for(int i=0;i<axleArray.arraySize;i++)
            {
                var axle=axleArray.GetArrayElementAtIndex(i);
                if(!axle.FindPropertyRelative("steering").boolValue)continue;
                foreach(var name in new[]{"leftWheel","rightWheel"})
                    if(axle.FindPropertyRelative(name).objectReferenceValue is WheelCollider wheel)result.Add(wheel);
            }
            return result.ToArray();
        }

        public static void Start(bool requireSynchronization = true)
        {
            if(Running||!EditorApplication.isPlaying||EditorApplication.isPaused)
                throw new InvalidOperationException("Enter unpaused Play; finish the previous test.");
            TerraDrive.Motion.Editor.MotionPreviewSetup.Preflight();
            var candidate=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(!candidate||!candidate.Ready)throw new InvalidOperationException("Existing hand/steering rig missing.");
            var controller=candidate.steering.GetComponent<BasicCarController>();
            var vehicleInput=controller.GetComponent<VehicleInput>();
            var source=Object.FindFirstObjectByType<MozaDrivingInput>();
            if(!source||source.Mode!=DrivingInputMode.Keyboard||vehicleInput.ControlsLocked)
                throw new InvalidOperationException("Keyboard mode and unlocked input required; no SDK will be started.");
            if(controller.GetComponent<Rigidbody>().linearVelocity.sqrMagnitude>.01f)
                throw new InvalidOperationException("Stop the buggy first.");
            DriverHandsPreview.Stop();
            hands=candidate;rig=hands.steering;car=controller;input=vehicleInput;moza=source;
            front=FrontWheels(car);
            if(front.Length!=2){rig=null;throw new InvalidOperationException("Expected two actual steering WheelColliders.");}
            physicalMaximum=new SerializedObject(car).FindProperty("steerAngleAtZeroSpeed").floatValue;
            previousEnabled=hands.enabled;previousVisible=hands.showHands;previousMode=moza.Mode;
            previousBackground=Application.runInBackground;Application.runInBackground=true;
            previousBehavior=InputSystem.settings.backgroundBehavior;InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            previousKeyboard=Keyboard.current;keyboard=InputSystem.AddDevice<Keyboard>("Steering synchronization QA - temporary keyboard");
            strict=requireSynchronization;condition=strict?0:2;segment=0;totalFrames=0;lastFrame=-1;havePrevious=false;
            maxError=maxRotationError=maxSourceError=maxUncommandedDelta=largestSourceAngle=0;
            measurements.Clear();failures.Clear();Result="Running";
            ApplyCondition();BeginSegment();
            RenderPipelineManager.endFrameRendering+=AfterRender;
            EditorApplication.update+=Watchdog;
        }

        private static void ApplyCondition()
        {
            hands.enabled=condition!=0;hands.showHands=condition==2;
            havePrevious=false;
        }
        private static void BeginSegment()
        {
            frames=0;segmentStart=EditorApplication.timeSinceStartup;deadline=segmentStart+10;
            var key=Sequence[segment].key;
            InputSystem.QueueStateEvent(keyboard,key==Key.None?new KeyboardState(Key.Space):new KeyboardState(key,Key.Space));
        }
        private static void Watchdog()
        {
            if(!Running)return;
            if(!EditorApplication.isPlaying||EditorApplication.isPaused){Stop("Interrupted or paused");return;}
            if(EditorApplication.timeSinceStartup>deadline){Stop("FAIL: no rendered test frames / stage timeout");return;}
            EditorApplication.QueuePlayerLoopUpdate();
        }
        private static void AfterRender(ScriptableRenderContext context, Camera[] cameras)
        {
            if(!Running||lastFrame==Time.frameCount||!cameras.Any(c=>c&&c.cameraType==CameraType.Game))return;
            lastFrame=Time.frameCount;
            try
            {
                float road=(front[0].steerAngle+front[1].steerAngle)*.5f;
                float expected=Mathf.Clamp(-road*rig.steeringVisualRatio,-rig.steeringVisualLimit,rig.steeringVisualLimit);
                float actual=rig.VisualSteeringAngle;
                float error=Mathf.Abs(expected-actual);
                float rotationError=Quaternion.Angle(rig.steeringRestRotation*Quaternion.AngleAxis(expected,Vector3.right),rig.steeringWheel.localRotation);
                float sourceError=Mathf.Max(Mathf.Abs(front[0].steerAngle-car.SteeringAngle),Mathf.Abs(front[1].steerAngle-car.SteeringAngle));
                if(!DriverRegripPlanner.Finite(actual)||!DriverRegripPlanner.Finite(expected))throw new InvalidOperationException("Nonfinite steering");
                maxError=Mathf.Max(maxError,error);maxRotationError=Mathf.Max(maxRotationError,rotationError);maxSourceError=Mathf.Max(maxSourceError,sourceError);
                if(havePrevious)maxUncommandedDelta=Mathf.Max(maxUncommandedDelta,Mathf.Abs((actual-previousActual)-(expected-previousExpected)));
                previousActual=actual;previousExpected=expected;havePrevious=true;
                largestSourceAngle=Mathf.Max(largestSourceAngle,Mathf.Abs(road));frames++;totalFrames++;
                if(strict&&(error>.01f||rotationError>.1f||sourceError>.001f||rig.SteeringPreviewActive))
                    throw new InvalidOperationException("Same-frame wheel/steering mismatch: "+error+" degrees");
                if(EditorApplication.timeSinceStartup-segmentStart<Sequence[segment].seconds||frames<3)return;
                var step=Sequence[segment];
                if(Mathf.Abs(car.CurrentInput.Steer-(step.key==Key.A?-1:step.key==Key.D?1:0))>.01f)
                    throw new InvalidOperationException("Temporary keyboard did not reach existing input: "+step.name);
                if(step.name.StartsWith("short")&&Mathf.Abs(road)<1)throw new InvalidOperationException("Short key press did not steer wheels");
                if((step.name.Contains("to lock")||step.name.StartsWith("keep"))&&Mathf.Abs(road)<physicalMaximum*.95f)
                    throw new InvalidOperationException("Physical full lock not reached");
                if(step.key==Key.None&&Mathf.Abs(road)>.02f)throw new InvalidOperationException("Wheels did not return to center");
                if(strict&&step.key==Key.None&&Mathf.Abs(actual)>.1f)throw new InvalidOperationException("Steering did not return with wheels");
                measurements.Add(new {condition=Conditions[condition],segment=step.name,frames,roadLeft=front[0].steerAngle,roadRight=front[1].steerAngle,controller=car.SteeringAngle,expected,actual,error,rotationError});
                segment++;
                if(segment==Sequence.Length)
                {
                    condition++;segment=0;
                    if(condition==Conditions.Length){Stop(strict?"PASS":"BASELINE OBSERVED");return;}
                    ApplyCondition();
                }
                BeginSegment();
            }
            catch(Exception exception){failures.Add(exception.Message);Stop("FAIL");}
        }
        public static void Stop(string status="Stopped")
        {
            if(!Running)return;
            RenderPipelineManager.endFrameRendering-=AfterRender;EditorApplication.update-=Watchdog;
            if(hands){hands.enabled=previousEnabled;hands.showHands=previousVisible;}
            if(moza)moza.Mode=previousMode;
            if(keyboard!=null&&keyboard.added)InputSystem.RemoveDevice(keyboard);
            if(previousKeyboard!=null&&previousKeyboard.added)previousKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior=previousBehavior;Application.runInBackground=previousBackground;
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new {status,totalFrames,maxError,maxRotationError,maxSourceError,maxUncommandedDelta,largestSourceAngle,physicalMaximum,measurements,failures,hardware=TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit()});
            rig=null;hands=null;car=null;input=null;moza=null;keyboard=null;front=null;
        }
    }

    public sealed class SteeringSynchronizationDiagnostics : EditorWindow
    {
        private BuggyRigVisuals rig;
        private BasicCarController car;
        private WheelCollider[] front;
        private string frameReport="Waiting for Game View";
        [MenuItem("Tools/Terra Drive/VR/Steering synchronization diagnostics")]
        public static void Open()=>GetWindow<SteeringSynchronizationDiagnostics>("Steering sync");
        private void OnEnable()=>RenderPipelineManager.endFrameRendering+=Observe;
        private void OnDisable()=>RenderPipelineManager.endFrameRendering-=Observe;
        private void OnInspectorUpdate()=>Repaint();
        private void Observe(ScriptableRenderContext context,Camera[] cameras)
        {
            if(!rig||front==null||!cameras.Any(c=>c&&c.cameraType==CameraType.Game))return;
            float road=(front[0].steerAngle+front[1].steerAngle)*.5f;
            float expected=Mathf.Clamp(-road*rig.steeringVisualRatio,-rig.steeringVisualLimit,rig.steeringVisualLimit);
            frameReport=$"WheelCollider L/R: {front[0].steerAngle:F3}° / {front[1].steerAngle:F3}°\nApplied controller: {car.SteeringAngle:F3}°\nExpected / visual: {expected:F3}° / {rig.VisualSteeringAngle:F3}°\nSame-frame error: {Mathf.Abs(expected-rig.VisualSteeringAngle):F5}°\nIsolated diagnostic preview: {rig.SteeringPreviewActive}";
        }
        private void OnGUI()
        {
            if(!rig){rig=Object.FindFirstObjectByType<BuggyRigVisuals>();if(rig){car=rig.GetComponent<BasicCarController>();front=SteeringSynchronizationValidation.FrontWheels(car);}}
            if(!rig||front==null||front.Length!=2){EditorGUILayout.HelpBox("Existing buggy and two steering WheelColliders required.",MessageType.Info);return;}
            EditorGUILayout.HelpBox("Read after LateUpdate in a rendered Game frame. Imported model uses negative local-X rotation for positive physical steer. Normal driving must have preview OFF.",MessageType.Info);
            EditorGUILayout.LabelField("Visual ratio / limit",rig.steeringVisualRatio.ToString("F4")+" / ±"+rig.steeringVisualLimit+"°");
            EditorGUILayout.HelpBox(frameReport,MessageType.None);
            var hands=Object.FindFirstObjectByType<DriverSteeringHands>();
            using(new EditorGUI.DisabledScope(!EditorApplication.isPlaying||SteeringSynchronizationValidation.Running))
            {
                if(hands){hands.enabled=EditorGUILayout.Toggle("Hand animation enabled",hands.enabled);hands.showHands=EditorGUILayout.Toggle("Hands visible",hands.showHands);}
                if(GUILayout.Button("Run keyboard checks: disabled / hidden / visible"))SteeringSynchronizationValidation.Start();
            }
            if(SteeringSynchronizationValidation.Running&&GUILayout.Button("Stop and restore test settings"))SteeringSynchronizationValidation.Stop();
            EditorGUILayout.LabelField(SteeringSynchronizationValidation.Running?SteeringSynchronizationValidation.Progress:"Last result available through SteeringSynchronizationValidation.Result",EditorStyles.wordWrappedLabel);
        }
    }
}
