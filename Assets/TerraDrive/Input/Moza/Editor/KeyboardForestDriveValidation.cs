using System;
using System.Collections.Generic;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using TerraDrive.Motion;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace TerraDrive.Input.Moza.Editor
{
    /// <summary>Full route through synthetic KEYBOARD events and enabled production VehicleInput, never direct driving commands.</summary>
    public static class KeyboardForestDriveValidation
    {
        public static string Result { get; private set; } = "Not run";
        private static ForestRoute route;
        private static BasicCarController car;
        private static MozaDrivingInput router;
        private static VehicleMotionTelemetry motion;
        private static Keyboard keyboard, previousKeyboard;
        private static bool previousBackground;
        private static InputSettings.BackgroundBehavior previousInput;
        private static float began, peakSpeed, peakLateral, minUp, lastProgress, progressAt, peakPitch, peakRoll;
        private static int minGrounded, samples;
        private static long lastSequence;
        private static readonly double[] minimum = new double[6], maximum = new double[6];

        public static void Start()
        {
            if (!EditorApplication.isPlaying || car != null) throw new InvalidOperationException("Enter Play, finish previous drive.");
            router = Object.FindFirstObjectByType<MozaDrivingInput>(); car = Object.FindFirstObjectByType<BasicCarController>();
            route = Object.FindFirstObjectByType<ForestRoute>(); motion = Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            if (router == null || car == null || route == null || motion == null || !router.vehicleInput.enabled || router.Mode != DrivingInputMode.Keyboard)
            { car = null; throw new InvalidOperationException("Keyboard scene input and route required."); }
            previousBackground = Application.runInBackground; Application.runInBackground = true;
            previousInput = InputSystem.settings.backgroundBehavior; InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            previousKeyboard = Keyboard.current; keyboard = InputSystem.AddDevice<Keyboard>("Forest route QA keyboard — temporary");
            minGrounded = 4; minUp = 1; peakSpeed = peakLateral = lastProgress = peakPitch = peakRoll = 0;
            began = progressAt = Time.time; samples = 0; lastSequence = -1;
            for (int i = 0; i < 6; i++) { minimum[i] = double.PositiveInfinity; maximum[i] = double.NegativeInfinity; }
            Result = "Driving using W/A/S/D via production VehicleInput";
            EditorApplication.update += Tick; EditorApplication.playModeStateChanged += OnState;
        }
        private static void Tick()
        {
            if (car == null || !EditorApplication.isPlaying) { Finish("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate(); if (EditorApplication.isPaused) return;
            int nearest = route.NearestIndex(car.transform.position); float station = route.distances[nearest];
            var tangent = route.PointAt(Mathf.Min(route.Length, station + 1)) - route.PointAt(Mathf.Max(0, station - 1)); tangent.y = 0;
            float lateral = Mathf.Abs(Vector3.Dot(car.transform.position - route.points[nearest], Vector3.Cross(Vector3.up, tangent.normalized)));
            peakLateral = Mathf.Max(peakLateral, lateral); peakSpeed = Mathf.Max(peakSpeed, car.SpeedKph);
            if (Time.time - began > 1) minGrounded = Mathf.Min(minGrounded, car.GroundedWheelCount);
            minUp = Mathf.Min(minUp, Vector3.Dot(car.transform.up, Vector3.up));
            peakPitch = Mathf.Max(peakPitch, Mathf.Abs(Mathf.Asin(Mathf.Clamp(car.transform.forward.y, -1, 1)) * Mathf.Rad2Deg));
            peakRoll = Mathf.Max(peakRoll, Mathf.Abs(Mathf.Asin(Mathf.Clamp(car.transform.right.y, -1, 1)) * Mathf.Rad2Deg));
            var frame = motion.Snapshot;
            if (frame.Valid && frame.Sequence != lastSequence)
            { samples++; lastSequence = frame.Sequence; for (int i = 0; i < 6; i++) { minimum[i] = Math.Min(minimum[i], frame.Filtered[i]); maximum[i] = Math.Max(maximum[i], frame.Filtered[i]); } }
            if (station > lastProgress + 0.5f) { lastProgress = station; progressAt = Time.time; }
            if (station >= route.Length - 0.65f) { Finish("PASS"); return; }
            if (Time.time - began > 260 || Time.time - progressAt > 15 || lateral > 3 || minUp < 0.65f || !router.vehicleInput.enabled)
            { Finish("FAIL: route clearance, progress, input or stability"); return; }
            var localTarget = car.transform.InverseTransformPoint(route.PointAt(station + 4.5f + Mathf.Clamp(car.SpeedKph / 8, 0, 2)));
            float desiredAngle = Mathf.Atan2(2 * 2.682f * localTarget.x, localTarget.x * localTarget.x + localTarget.z * localTarget.z) * Mathf.Rad2Deg;
            float desiredSpeed = station < 5 ? 6 : Mathf.Lerp(9, 5.5f, Mathf.InverseLerp(3, 12, Mathf.Abs(desiredAngle)));
            var keys = new List<Key>(3);
            if (car.SpeedKph < desiredSpeed - 0.1f) keys.Add(Key.W);
            else if (car.SpeedKph > desiredSpeed + 0.8f && car.SpeedKph > 3) keys.Add(Key.S);
            if (desiredAngle > 0.5f && car.SteeringAngle < desiredAngle + 0.3f) keys.Add(Key.D);
            else if (desiredAngle < -0.5f && car.SteeringAngle > desiredAngle - 0.3f) keys.Add(Key.A);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys.ToArray()));
            Result = $"Keyboard driving {station:F1}/{route.Length:F1} m, {car.SpeedKph:F1} km/h, lateral {lateral:F2} m, grounded {car.GroundedWheelCount}, steering actual/target {car.SteeringAngle:F1}/{desiredAngle:F1}";
        }
        private static void OnState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode && car != null) Finish("Interrupted"); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= OnState;
            float elapsed = Time.time - began;
            if (keyboard != null) { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.RemoveDevice(keyboard); }
            if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior = previousInput; Application.runInBackground = previousBackground;
            if (car != null) car.SetInput(default); // teardown only, never used to drive
            Result = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, routeLength = route != null ? route.Length : 0, progress = lastProgress,
                elapsed, peakSpeed, peakLateral, minGrounded, minUp, peakPitch, peakRoll, samples, minimum, maximum,
                input = "Synthetic W/A/S/D keyboard through enabled VehicleInput and selector; production Rigidbody/WheelCollider",
                hardware = TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit() });
            car = null; router = null; keyboard = null;
        }
    }
}
