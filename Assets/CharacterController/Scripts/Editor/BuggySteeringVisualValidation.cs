using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    /// <summary>Regression check for the imported steering column leaving the cockpit.</summary>
    public static class BuggySteeringVisualValidation
    {
        public static string Result { get; private set; } = "Not run";
        private static BuggyRigVisuals liveRig;
        private static BasicCarController liveCar;
        private static VehicleInput liveInput;
        private static Transform liveShaft;
        private static Vector3 shaftAxisStart;
        private static Vector3 shaftAxisEnd;
        private static bool previousInputEnabled;
        private static float began;
        private static float rightAngle;
        private static float leftAngle;
        private static float axisError;

        [MenuItem("Tools/Terra Drive/Validate Steering In Play Mode")]
        public static void StartPlayModeSweep()
        {
            if (!EditorApplication.isPlaying || liveRig != null)
                throw new InvalidOperationException("Enter Play Mode and finish any previous visual sweep first.");
            liveRig = UnityEngine.Object.FindFirstObjectByType<BuggyRigVisuals>();
            liveCar = liveRig.GetComponent<BasicCarController>();
            liveInput = liveRig.GetComponent<VehicleInput>();
            previousInputEnabled = liveInput.enabled;
            liveInput.enabled = false;
            liveRig.UpdateSteeringVisual(0f);
            liveShaft = liveRig.GetComponentsInChildren<Transform>(true).Single(t => t.name == "steering_wheel_b");
            shaftAxisStart = liveRig.transform.InverseTransformPoint(liveShaft.position);
            shaftAxisEnd = liveRig.transform.InverseTransformPoint(liveShaft.TransformPoint(Vector3.right));
            began = Time.time;
            rightAngle = leftAngle = axisError = 0f;
            Result = "Play Mode sweep running";
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void Tick()
        {
            if (liveRig == null || !EditorApplication.isPlaying) { FinishSweep(); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            float elapsed = Time.time - began;
            float command = elapsed < 1f ? 0f : elapsed < 3f ? 1f : elapsed < 6f ? -1f : 0f;
            liveCar.SetInput(new CarInput { Steer = command, Handbrake = true });
            rightAngle = Mathf.Max(rightAngle, liveCar.SteeringAngle);
            leftAngle = Mathf.Min(leftAngle, liveCar.SteeringAngle);
            axisError = Mathf.Max(axisError,
                Vector3.Distance(shaftAxisStart, liveRig.transform.InverseTransformPoint(liveShaft.position)),
                Vector3.Distance(shaftAxisEnd, liveRig.transform.InverseTransformPoint(liveShaft.TransformPoint(Vector3.right))));
            Result = $"Running: {elapsed:F1} s, road-wheel angle {liveCar.SteeringAngle:F1}, shaft-axis displacement {axisError:F7} m";
            if (elapsed >= 8f) FinishSweep();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) FinishSweep();
        }

        private static void FinishSweep()
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            bool passed = rightAngle > 31.9f && leftAngle < -31.9f && axisError < 0.0001f;
            Result = $"{(passed ? "PASS" : "FAIL")}: Play Mode road-wheel sweep {leftAngle:F1}..{rightAngle:F1} degrees; maximum shaft-axis displacement {axisError:F7} m.";
            if (liveCar != null) liveCar.SetInput(default);
            if (liveInput != null) liveInput.enabled = previousInputEnabled;
            liveRig = null;
        }

        [MenuItem("Tools/Terra Drive/Validate Steering Visuals")]
        public static void Run()
        {
            if (EditorApplication.isPlaying)
                throw new InvalidOperationException("Run the isolated visual check outside Play Mode.");
            var root = PrefabUtility.LoadPrefabContents("Assets/CharacterController/Prefabs/Buggy_Vehicle.prefab");
            try
            {
                var rig = root.GetComponent<BuggyRigVisuals>();
                var shaft = root.GetComponentsInChildren<Transform>(true)
                    .Single(t => t.name == "steering_wheel_b");
                rig.UpdateSteeringVisual(0f);
                Vector3 shaftStart = shaft.position;
                // Any point on the shaft's local X axis must stay fixed while it spins.
                Vector3 shaftEnd = shaft.TransformPoint(Vector3.right);
                var wheelTransforms = rig.wheels.Select(w => w.wheel.transform).ToArray();
                var wheelPositions = wheelTransforms.Select(t => t.localPosition).ToArray();
                var wheelRotations = wheelTransforms.Select(t => t.localRotation).ToArray();
                float maxAxisError = 0f;
                float maximumRotation = 0f;
                for (int angle = -32; angle <= 32; angle++)
                {
                    rig.UpdateSteeringVisual(angle);
                    maxAxisError = Mathf.Max(maxAxisError, Vector3.Distance(shaftStart, shaft.position),
                        Vector3.Distance(shaftEnd, shaft.TransformPoint(Vector3.right)));
                    maximumRotation = Mathf.Max(maximumRotation,
                        Quaternion.Angle(rig.steeringRestRotation, rig.steeringWheel.localRotation));
                    if (maxAxisError > 0.0001f)
                        throw new InvalidOperationException($"Steering shaft moved off its axis by {maxAxisError:F6} m at {angle} degrees.");
                }
                rig.UpdateSteeringVisual(0f);
                float restError = Quaternion.Angle(rig.steeringRestRotation, rig.steeringWheel.localRotation);
                if (restError > 0.1f
                    || maximumRotation < 159f)
                    throw new InvalidOperationException($"Steering-wheel rotation {maximumRotation:F3} degrees; rest error {restError:F3} degrees.");
                for (int i = 0; i < wheelTransforms.Length; i++)
                    if (wheelTransforms[i].localPosition != wheelPositions[i]
                        || Quaternion.Angle(wheelTransforms[i].localRotation, wheelRotations[i]) > 0.001f)
                        throw new InvalidOperationException("Visual steering unexpectedly changed a physical wheel mount.");
                Result = $"PASS: 65 steering positions (-32..32 degrees), full 160-degree steering-wheel rotation in both directions, shaft axis error {maxAxisError:F7} m, rest pose restored, physical wheel mounts unchanged.";
            }
            finally
            {
                // This is an isolated preview scene; no asset or active scene is saved.
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
