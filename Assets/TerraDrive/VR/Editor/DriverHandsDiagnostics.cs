using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Input;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Editor-only preview, leases the existing parked-input lock. Never supplies steering to the car.</summary>
    [InitializeOnLoad]
    public static class DriverHandsPreview
    {
        private static readonly object Owner=new();
        private static BuggyRigVisuals rig;
        private static VehicleInput input;
        private static Rigidbody body;
        private static double previous;
        public static float Target,Angle;
        public static float Speed=300;
        public static string Error {get;private set;}
        public static bool Active=>rig!=null;
        static DriverHandsPreview(){EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=_=>Stop();AssemblyReloadEvents.beforeAssemblyReload+=Stop;}
        public static bool Start()
        {
            if(Active)return true;
            if(!EditorApplication.isPlaying||EditorApplication.isPaused){Error="Start Play and stop the vehicle first.";return false;}
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(!h||!h.steering){Error="Hand rig missing";return false;}
            var r=h.steering; var b=r.GetComponent<Rigidbody>();var i=r.GetComponent<VehicleInput>();
            if(!b||!i||b.linearVelocity.sqrMagnitude>.01f||b.angularVelocity.sqrMagnitude>.01f||!i.TryLockControls(Owner)){Error="Stop vehicle / finish seat adjustment first.";return false;}
            rig=r;body=b;input=i;Angle=Target=rig.VisualSteeringAngle;previous=EditorApplication.timeSinceStartup;
            rig.TrySteeringPreview(Owner,Angle);Error=null;return true;
        }
        private static void Tick()
        {
            if(!Active)return;
            if(!EditorApplication.isPlaying||!body||!input||!input.HasControlLock(Owner)||body.linearVelocity.sqrMagnitude>.09f){Stop();return;}
            double now=EditorApplication.timeSinceStartup;float dt=(float)(now-previous);previous=now;
            if(EditorApplication.isPaused)return;
            Target=DriverRegripPlanner.Finite(Target)?Mathf.Clamp(Target,-2160,2160):0;
            Angle=Mathf.MoveTowards(Angle,Target,Mathf.Clamp(Speed,30,900)*Mathf.Min(dt,.05f));
            rig.TrySteeringPreview(Owner,Angle);EditorApplication.QueuePlayerLoopUpdate();
        }
        public static void Stop(){if(rig)rig.EndSteeringPreview(Owner);if(input)input.UnlockControls(Owner);rig=null;input=null;body=null;}
    }
    public sealed class DriverHandsDiagnostics:EditorWindow
    {
        private Vector2 scroll;
        [MenuItem("Tools/Terra Drive/VR/Driver hands diagnostics")]
        public static void Open()=>GetWindow<DriverHandsDiagnostics>("Driver hands");
        private void OnInspectorUpdate()=>Repaint();
        private void OnDisable()=>DriverHandsPreview.Stop();
        private void OnGUI()
        {
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            if(!h){EditorGUILayout.HelpBox("Driver hand rig not installed in this scene.",MessageType.Info);return;}
            scroll=EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Gloved forearms · keyboard / MOZA / Auto",EditorStyles.boldLabel);
            var serialized=new SerializedObject(h);serialized.Update();
            foreach(var name in new[]{"showHands","regripThreshold","regripAnticipation","animationSpeed","transferSeconds","transferClearance","forearmCrossingSeparation"})EditorGUILayout.PropertyField(serialized.FindProperty(name));
            serialized.ApplyModifiedProperties();
            EditorGUILayout.LabelField("Actual visual steering",h.WheelAngle.ToString("F1")+"°");
            if(h.steering){var visual=new SerializedObject(h.steering);visual.Update();EditorGUILayout.PropertyField(visual.FindProperty("steeringVisualRatio"));EditorGUILayout.PropertyField(visual.FindProperty("steeringVisualLimit"));visual.ApplyModifiedProperties();EditorGUILayout.LabelField("Wheel follows applied road steering",h.steering.VisualSteeringAngle.ToString("F1")+"° (no hand feedback)");}
            EditorGUILayout.LabelField("Two-hand coordinator",h.Planner.Stage.ToString());
            EditorGUILayout.LabelField("Observed wheel speed",h.Planner.AngularVelocity.ToString("F0")+"°/s");
            EditorGUILayout.LabelField("Adaptive trigger / spacing",h.Planner.EffectiveThreshold.ToString("F1")+"° / "+h.Planner.EffectiveSpacing.ToString("F1")+"°");
            EditorGUILayout.LabelField("Reverse recovery / extreme speed",h.Planner.Recovering+" / "+h.Planner.HighSpeedFallback);
            EditorGUILayout.LabelField("Handovers completed",h.Planner.CompletedHandovers.ToString());
            DrawHand("LEFT",h.Planner.Left,h.left);DrawHand("RIGHT",h.Planner.Right,h.right);
            EditorGUILayout.LabelField("Left material anchor / error",h.Planner.Left.Anchor.ToString("F1")+"° / "+(h.LeftGrip.PositionError*1000).ToString("F2")+" mm / "+h.LeftGrip.RotationError.ToString("F2")+"°");
            EditorGUILayout.LabelField("Right material anchor / error",h.Planner.Right.Anchor.ToString("F1")+"° / "+(h.RightGrip.PositionError*1000).ToString("F2")+" mm / "+h.RightGrip.RotationError.ToString("F2")+"°");
            EditorGUILayout.LabelField("Left contact (world m)",h.LeftContact.ToString("F3"));EditorGUILayout.LabelField("Right contact (world m)",h.RightContact.ToString("F3"));
            EditorGUILayout.LabelField("Completed regrips",h.Planner.CompletedRegrips.ToString());
            if(!string.IsNullOrEmpty(h.Error))EditorGUILayout.HelpBox(h.Error,MessageType.Warning);
            EditorGUILayout.Space();EditorGUILayout.HelpBox("Visual preview: Play only, stationary buggy, parked-input lock. No road-wheel commands, no SDK. Stop restores the normal wheel writer.",MessageType.Info);
            if(!DriverHandsPreview.Active){if(GUILayout.Button("Start isolated steering preview"))DriverHandsPreview.Start();}
            else {
                DriverHandsPreview.Target=EditorGUILayout.Slider("Target angle",DriverHandsPreview.Target,-2160,2160);
                DriverHandsPreview.Speed=EditorGUILayout.Slider("Speed °/s",DriverHandsPreview.Speed,30,900);
                EditorGUILayout.BeginHorizontal();if(GUILayout.Button("−3 turns"))DriverHandsPreview.Target=-1080;if(GUILayout.Button("Straight"))DriverHandsPreview.Target=0;if(GUILayout.Button("+3 turns"))DriverHandsPreview.Target=1080;EditorGUILayout.EndHorizontal();
                if(GUILayout.Button("Stop preview / restore driving"))DriverHandsPreview.Stop();
            }
            if(DriverHandsPreview.Error!=null)EditorGUILayout.HelpBox(DriverHandsPreview.Error,MessageType.Warning);
            EditorGUILayout.EndScrollView();
        }
        private static void DrawHand(string name,DriverRegripPlanner.Hand hand,DriverArmIK arm)
        {
            EditorGUILayout.LabelField(name,hand.Phase+(hand.Sliding?" · supporting grip sliding":""));
            EditorGUILayout.LabelField("Rim angle / finger grip",hand.Angle.ToString("F1")+"° / "+hand.Grip.ToString("F2"));
            EditorGUILayout.LabelField("Current phase duration",(hand.PhaseDuration*1000).ToString("F0")+" ms");
            EditorGUILayout.LabelField("Contact error / torso reach",(arm.ContactError*1000).ToString("F1")+" mm / "+(arm.ReachAssist*100).ToString("F1")+" cm");
        }
    }
}
