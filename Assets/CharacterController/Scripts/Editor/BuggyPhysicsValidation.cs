using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    /// <summary>Repeatable play-mode driving checks; all temporary changes are restored.</summary>
    public static class BuggyPhysicsValidation
    {
        public static string Result { get; private set; } = "Not run";
        private static BasicCarController car;
        private static VehicleInput input;
        private static Rigidbody body;
        private static int stage;
        private static float start;
        private static Vector3 origin;
        private static Quaternion rotation;
        private static Transform ground;
        private static Vector3 groundScale;
        private static readonly List<string> results = new List<string>();
        private static float peakSpeed;
        private static float minUp;
        private static float maxVisualError;
        private static int minGrounded;
        private static float initialYaw;
        private static bool previousInputEnabled;

        [MenuItem("Tools/Terra Drive/Validate Buggy In Play Mode")]
        public static void Start()
        {
            if (!EditorApplication.isPlaying)
                throw new System.InvalidOperationException("Enter Play Mode first.");
            if (car != null) throw new System.InvalidOperationException("Validation already running.");
            car = Object.FindFirstObjectByType<BasicCarController>();
            if (car == null) throw new System.InvalidOperationException("No buggy controller found.");
            input = car.GetComponent<VehicleInput>();
            previousInputEnabled = input.enabled;
            input.enabled = false;
            body = car.GetComponent<Rigidbody>();
            origin = body.position;
            rotation = body.rotation;
            ground = GameObject.Find("Plane").transform;
            groundScale = ground.localScale;
            ground.localScale = Vector3.one * 100f; // Test only; restored on completion/exit.
            Physics.SyncTransforms();
            stage = 0; start = Time.time;
            peakSpeed = 0f; minUp = 1f; maxVisualError = 0f; minGrounded = 4;
            results.Clear(); Result = "Running: settle";
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void Tick()
        {
            if (car == null || !EditorApplication.isPlaying) { Finish(); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            float elapsed = Time.time - start;
            minUp = Mathf.Min(minUp, Vector3.Dot(car.transform.up, Vector3.up));
            peakSpeed = Mathf.Max(peakSpeed, car.SpeedKph);
            minGrounded = Mathf.Min(minGrounded, car.GroundedWheelCount);
            foreach (var binding in car.GetComponent<BuggyRigVisuals>().wheels)
            {
                binding.wheel.GetWorldPose(out Vector3 pos, out _);
                var tire = binding.visual.GetComponentsInChildren<Transform>().First(t => t.name.StartsWith("wheel_tire_"));
                maxVisualError = Mathf.Max(maxVisualError, Vector3.Distance(pos, tire.position));
            }
            CarInput command = default;
            switch (stage)
            {
                case 0:
                    if (elapsed > 2f) Next("Rest: " + (car.SpeedKph < 0.1f && car.GroundedWheelCount == 4 ? "PASS" : "FAIL"));
                    break;
                case 1:
                    command.Throttle = 1f;
                    if (elapsed > 4f) Next($"Acceleration: {(car.SpeedKph > 25f ? "PASS" : "FAIL")}, {car.SpeedKph:F1} km/h in 4 s");
                    break;
                case 2:
                    command.Brake = 1f;
                    if (car.SpeedKph < 0.5f || elapsed > 4f)
                        Next($"Braking: {(car.SpeedKph < 0.5f ? "PASS" : "FAIL")}, stop time {elapsed:F2} s");
                    break;
                case 3:
                    command.Brake = 1f;
                    if (elapsed > 3f)
                    {
                        Next($"Reverse: {(car.ForwardSpeed < -1f && car.SpeedKph <= 19f ? "PASS" : "FAIL")}, {car.ForwardSpeed * 3.6f:F1} km/h");
                        ResetBody();
                    }
                    break;
                case 4:
                    command.Throttle = 0.55f; command.Steer = 0.6f;
                    if (elapsed > 3f)
                    {
                        float yaw = Mathf.Abs(Mathf.DeltaAngle(initialYaw, body.rotation.eulerAngles.y));
                        Next($"Turning: {(yaw > 10f && Vector3.Dot(car.transform.up, Vector3.up) > 0.9f ? "PASS" : "FAIL")}, yaw {yaw:F1} degrees");
                    }
                    break;
                case 5:
                    command.Handbrake = true;
                    if (elapsed > 3f)
                    {
                        var rear = car.GetComponentsInChildren<WheelCollider>().Where(w => w.name.StartsWith("R")).ToArray();
                        Next($"Handbrake: {(rear.All(w => w.brakeTorque >= 1700f) && car.SpeedKph < 3f ? "PASS" : "FAIL")}, speed {car.SpeedKph:F1} km/h");
                        ResetBody();
                    }
                    break;
                case 6:
                    command.Throttle = 1f;
                    if (elapsed > 22f)
                    {
                        Next($"Speed limit: {(car.SpeedKph > 80f && car.SpeedKph <= 96f ? "PASS" : "FAIL")}, {car.SpeedKph:F1} km/h after 22 s");
                        ResetBody();
                        body.position += Vector3.up * 1f;
                    }
                    break;
                case 7:
                    if (elapsed > 3f)
                    {
                        bool stable = car.GroundedWheelCount == 4
                            && Mathf.Abs(body.linearVelocity.y) < 0.15f
                            && Mathf.Abs(body.position.y - origin.y) < 0.15f
                            && Vector3.Dot(car.transform.up, Vector3.up) > 0.98f;
                        Next($"Landing: {(stable ? "PASS" : "FAIL")}, grounded={car.GroundedWheelCount}, vertical velocity={body.linearVelocity.y:F3} m/s, height error={body.position.y - origin.y:F3} m, rolling speed={car.SpeedKph:F1} km/h");
                        Finish();
                        return;
                    }
                    break;
            }
            car.SetInput(command);
        }

        private static void Next(string result)
        {
            results.Add(result); stage++; start = Time.time;
            initialYaw = body.rotation.eulerAngles.y;
            Result = "Running stage " + stage + ": " + string.Join(" | ", results);
        }

        private static void ResetBody()
        {
            body.position = origin; body.rotation = rotation;
            body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            initialYaw = rotation.eulerAngles.y;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Finish();
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            if (car != null) { car.SetInput(default); ResetBody(); }
            if (input != null) input.enabled = previousInputEnabled;
            if (ground != null) ground.localScale = groundScale;
            Result = string.Join("\n", results)
                + $"\nPeak speed: {peakSpeed:F2} km/h; minimum up dot: {minUp:F4}; maximum sampled visual error: {maxVisualError:F4} m; minimum grounded (includes drop): {minGrounded}";
            car = null;
        }
    }
}
