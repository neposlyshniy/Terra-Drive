using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.VR.Editor
{
    public sealed class SteeringPositionTestWindow : EditorWindow, IVehicleInputSource
    {
        private BuggyRigVisuals rig;
        private BasicCarController car;
        private VehicleInput input;
        private MozaDrivingInput keyboardSelector;
        private Rigidbody body;
        private WheelCollider[] frontWheels;
        private float parkedMaximum, movingMaximum, commandAngle, limit;
        private double previousUpdate;
        private string message;

        public bool Active => input != null;
        public float TargetAngle { get; set; }
        public float Speed { get; set; } = 15f;

        [MenuItem("Tools/Terra Drive/VR/Steering position test")]
        public static void Open() => GetWindow<SteeringPositionTestWindow>("Steering position");

        public bool TryStart()
        {
            if (Active) return true;
            var hands = FindFirstObjectByType<DriverSteeringHands>();
            var candidateRig = hands ? hands.steering : null;
            var candidateCar = candidateRig ? candidateRig.GetComponent<BasicCarController>() : null;
            var candidateInput = candidateCar ? candidateCar.GetComponent<VehicleInput>() : null;
            var candidateBody = candidateCar ? candidateCar.GetComponent<Rigidbody>() : null;
            var selector = FindFirstObjectByType<MozaDrivingInput>();
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !candidateInput ||
                !candidateInput.isActiveAndEnabled || !candidateBody || candidateInput.ControlsLocked ||
                candidateBody.linearVelocity.sqrMagnitude > .01f || candidateBody.angularVelocity.sqrMagnitude > .01f ||
                candidateRig.SteeringPreviewActive || !selector || selector.vehicleInput != candidateInput ||
                !selector.OwnsInput || selector.Mode != DrivingInputMode.Keyboard)
            {
                message = "In Play Mode, stop the buggy, select Keyboard and close other steering tests.";
                return false;
            }

            using var settings = new SerializedObject(candidateCar);
            parkedMaximum = settings.FindProperty("steerAngleAtZeroSpeed").floatValue;
            movingMaximum = settings.FindProperty("steerAngleAtTopSpeed").floatValue;
            limit = Mathf.Min(candidateRig.steeringVisualLimit, parkedMaximum * candidateRig.steeringVisualRatio);
            if (!float.IsFinite(limit) || limit <= 0 || movingMaximum <= 0) return false;
            frontWheels = SteeringSynchronizationValidation.FrontWheels(candidateCar);

            // The normal Keyboard selector owns the only input slot. Release it for this
            // Play session through its existing OnDisable/OnEnable ownership lifecycle.
            selector.enabled = false;
            if (!candidateInput.ClaimSource(this))
            {
                selector.enabled = true;
                message = "The vehicle input slot is busy.";
                return false;
            }

            rig = candidateRig;
            car = candidateCar;
            input = candidateInput;
            body = candidateBody;
            keyboardSelector = selector;
            TargetAngle = commandAngle = rig.VisualSteeringAngle;
            previousUpdate = EditorApplication.timeSinceStartup;
            message = null;
            EditorApplication.update += Tick;
            return true;
        }

        public CarInput ReadVehicleInput(CarInput keyboard)
        {
            // Invert BasicCarController's existing speed-dependent input mapping for the
            // requested degrees. The controller still applies its own rates and limits.
            float maximum = Mathf.Lerp(parkedMaximum, movingMaximum, Mathf.Sqrt(car.NormalizedSpeed));
            return new CarInput
            {
                Steer = Mathf.Clamp(-commandAngle / (rig.steeringVisualRatio * maximum), -1f, 1f),
                Handbrake = true // Use the vehicle's existing parked input during the test.
            };
        }

        private void Tick()
        {
            if (!EditorApplication.isPlaying || !input || !input.isActiveAndEnabled || !body ||
                !keyboardSelector || keyboardSelector.enabled || keyboardSelector.Mode != DrivingInputMode.Keyboard ||
                input.ControlsLocked || rig.SteeringPreviewActive || body.linearVelocity.sqrMagnitude > .09f)
            {
                Stop();
                message = "Test released because the vehicle or input state changed.";
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Min((float)(now - previousUpdate), .05f);
            previousUpdate = now;
            if (EditorApplication.isPaused) return;
            TargetAngle = float.IsFinite(TargetAngle) ? Mathf.Clamp(TargetAngle, -limit, limit) : commandAngle;
            if (!float.IsFinite(Speed)) Speed = 15f;
            commandAngle = Mathf.MoveTowards(commandAngle, TargetAngle, Mathf.Clamp(Speed, 1f, 120f) * dt);
            EditorApplication.QueuePlayerLoopUpdate();
            Repaint();
        }

        public void Stop()
        {
            EditorApplication.update -= Tick;
            if (input) input.ReleaseSource(this);
            if (keyboardSelector)
            {
                // Rebind even if someone tried to enable it while the test owned the slot.
                keyboardSelector.enabled = false;
                keyboardSelector.enabled = true;
            }
            input = null;
            keyboardSelector = null;
        }

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayState;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayState;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            Stop();
        }

        private void OnPlayState(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode) Stop();
            Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Play Mode only. Select Keyboard and stop the buggy. Pause Unity to inspect a frame during a regrip.", MessageType.Info);
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            if (!Active)
            {
                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || EditorApplication.isPaused))
                    if (GUILayout.Button("Start steering test")) TryStart();
                return;
            }

            TargetAngle = EditorGUILayout.Slider("Target angle °", TargetAngle, -limit, limit);
            Speed = EditorGUILayout.Slider("Sweep speed °/s", Speed, 1f, 120f);
            EditorGUILayout.LabelField("Actual steering wheel", $"{rig.VisualSteeringAngle:F2}°");
            if (frontWheels.Length == 2)
                EditorGUILayout.LabelField("Front wheels L / R", $"{frontWheels[0].steerAngle:F3}° / {frontWheels[1].steerAngle:F3}°");
            if (GUILayout.Button("Center")) TargetAngle = 0;
            if (GUILayout.Button("Stop test / restore driving")) Stop();
        }
    }
}
