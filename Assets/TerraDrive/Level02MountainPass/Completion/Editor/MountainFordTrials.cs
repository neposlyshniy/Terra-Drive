using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEngine;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    /// <summary>Short offline crossings of the actual ford with simulated steering and pedals.</summary>
    public static class MountainFordTrials
    {
        private const string Output = "Library/Level02Ford";
        private static readonly List<object> Results = new();
        private static BasicCarController car;
        private static Rigidbody body;
        private static MozaDrivingInput input;
        private static MountainFordEffects effects;
        private static RoadWaterResistance water;
        private static WheelCollider[] wheels;
        private static BoxCollider hull;
        private static int trial, stage, originalEmissions, originalWakes, minGrounded, peakParticles;
        private static float clock, start, entry, submerged, drag, deepestWheel, highDryWheel, lowestClearance;
        private static float progressAt, firstWetAt, wetEnteredStation, wetExitedStation;
        private static bool background, midShot, entryShot, wetReached, captureOnly;

        public static void Start(bool captureOnly = false)
        {
            if (!EditorApplication.isPlaying || car != null || NativeMozaSdkApi.InstallCalls != 0)
                throw new InvalidOperationException("Offline Play Mode required.");
            var adapter = Object.FindFirstObjectByType<XDOFTelemetryAdapter>();
            if (adapter.hardwareOutputEnabled || adapter.Running)
                throw new InvalidOperationException("Hardware output must remain off.");
            G.Design();
            Directory.CreateDirectory(Output);
            car = Object.FindFirstObjectByType<BasicCarController>();
            body = car.GetComponent<Rigidbody>();
            wheels = car.GetComponentsInChildren<WheelCollider>();
            hull = car.GetComponentsInChildren<BoxCollider>().First(c => !c.isTrigger && c.attachedRigidbody == body);
            input = Object.FindFirstObjectByType<MozaDrivingInput>();
            effects = Object.FindObjectsByType<MountainFordEffects>(FindObjectsSortMode.None)
                .Single(candidate => candidate.creek != null);
            water = Object.FindFirstObjectByType<RoadWaterResistance>();
            var flow = Object.FindFirstObjectByType<GameFlow>();
            flow.ReloadProfile(CompletionPhysicsTrials.Profile);
            var settings = SimulatorControls.Current;
            settings.backend = MozaBackend.SoftwareSimulator;
            settings.Save(out _);
            flow.Store.Data.controlMode = 2;
            flow.ApplySettings();
            input.simulatedConnected = true;
            input.simulatedThrottle = input.simulatedBrake = input.simulatedSteering = 0;
            background = Application.runInBackground;
            Application.runInBackground = true;
            Results.Clear();
            MountainFordTrials.captureOnly = captureOnly;
            trial = captureOnly ? 2 : 0;
            stage = 0;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnState;
            Write("RUNNING");
        }

        private static void Tick()
        {
            if (car == null) return;
            EditorApplication.QueuePlayerLoopUpdate();
            if (EditorApplication.isPaused) return;
            try
            {
                bool reverse = trial == 1;
                bool fast = trial == 2;
                float direction = reverse ? -1 : 1;
                float time = Time.time;
                if (stage == 0)
                {
                    float station = fast ? 802 : reverse ? 851 : 808;
                    var forward = G.Forward(station) * direction;
                    body.position = G.At(station) + Vector3.up * .42f;
                    body.rotation = Quaternion.LookRotation(forward);
                    body.angularVelocity = Vector3.zero;
                    body.linearVelocity = Vector3.zero;
                    input.simulatedThrottle = input.simulatedSteering = 0;
                    input.simulatedBrake = .72f;
                    Physics.SyncTransforms();
                    originalEmissions = effects.EmittedDroplets;
                    originalWakes = effects.EmittedWakes;
                    clock = start = progressAt = time;
                    entry = submerged = drag = peakParticles = 0;
                    highDryWheel = deepestWheel = 0;
                    lowestClearance = float.PositiveInfinity;
                    minGrounded = 4;
                    midShot = entryShot = wetReached = false;
                    stage = 1;
                    return;
                }
                if (stage == 1)
                {
                    if (input.WaitingForRelease || input.Selected != DrivingInputSource.MOZA)
                    {
                        input.simulatedBrake = 0;
                        return;
                    }
                    input.simulatedBrake = .72f;
                    if (car.IgnitionState == EngineState.Off) car.ToggleIgnition();
                    if (time - clock < 2.15f || car.IgnitionState != EngineState.Running || car.SpeedKph > .08f) return;
                    if (!input.vehicleInput.TrySelectDirection(DriveDirection.Forward))
                        throw new InvalidOperationException("Physical shift preconditions not met.");
                    input.simulatedBrake = 0;
                    start = time;
                    stage = 2;
                }

                var projection = G.Project(body.position);
                float s = projection.station;
                if (time - start > 37f || Mathf.Abs(projection.lateral) > 1.95f)
                    throw new InvalidOperationException($"Crossing left the test line at {s:F2} m, lateral {projection.lateral:F2} m, speed {car.SpeedKph:F2} km/h.");
                float speed = car.SpeedKph;
                var target = G.At(s + direction * (3.35f + speed * .10f));
                var local = car.transform.InverseTransformPoint(target);
                float angle = Mathf.Atan2(2 * 2.682f * local.x, local.x * local.x + local.z * local.z) * Mathf.Rad2Deg;
                input.simulatedSteering = Mathf.Clamp(angle / 27f, -1, 1);
                float error = (fast ? 40f : 12f) - speed;
                input.simulatedThrottle = error > 0 ? Mathf.Clamp01(.33f + error * .15f) : 0;
                input.simulatedBrake = error < -1.5f ? Mathf.Clamp01((-error - 1.5f) * .115f) : 0;
                if (input.WaitingForRelease || input.Selected != DrivingInputSource.MOZA)
                    input.simulatedThrottle = input.simulatedBrake = input.simulatedSteering = 0f;
                submerged = Mathf.Max(submerged, effects.WetWheelDepth);
                drag = Mathf.Max(drag, water.DragNewtons);
                peakParticles = Mathf.Max(peakParticles, effects.LiveDroplets);
                if (effects.WetWheelDepth > .016f)
                {
                    if (!wetReached)
                    {
                        entry = speed;
                        firstWetAt = time;
                        wetEnteredStation = s;
                    }
                    wetReached = true;
                    wetExitedStation = s;
                    minGrounded = Mathf.Min(minGrounded, car.GroundedWheelCount);
                    lowestClearance = Mathf.Min(lowestClearance, hull.bounds.min.y - effects.creek.transform.position.y);
                    progressAt = time;
                }
                if (Mathf.Abs(s - G.Ford) < 12f)
                    foreach (var wheel in wheels)
                    {
                        if (!wheel.GetGroundHit(out var hit)) continue;
                        if (!wetReached)
                            highDryWheel = Mathf.Max(highDryWheel, hit.point.y);
                        else if (effects.creek.DepthAt(hit.point) > .045f)
                            deepestWheel = deepestWheel == 0 ? hit.point.y : Mathf.Min(deepestWheel, hit.point.y);
                    }

                if (fast && !entryShot && effects.LiveDroplets >= 5)
                {
                    entryShot = true;
                    Photograph("Ford-04-entry-spray", new Vector3(-4,1.65f,-3.6f));
                }
                if (fast && !midShot && effects.WetWheelDepth > .12f && effects.LiveDroplets >= 16)
                {
                    midShot = true;
                    Photograph("Ford-03-buggy-in-water", new Vector3(4.6f,1.65f,2.2f));
                }
                if ((!reverse && s < 840f) || (reverse && s > 820f)) return;
                if (!wetReached || deepestWheel == 0)
                    throw new InvalidOperationException("No verified wet wheel contact through the ford.");
                Results.Add(new
                {
                    trial = fast ? "powered fast crossing" : reverse ? "powered opposite bank" : "powered towards finish",
                    entryKph = entry, exitKph = speed, maxWheelImmersion = submerged, peakWaterNewtons = drag,
                    wetWheelContactsMinimum = minGrounded, wheelDropFromDryLip = highDryWheel - deepestWheel,
                    minBodyClearanceAboveWater = lowestClearance, peakParticles, droplets = effects.EmittedDroplets - originalEmissions,
                    wakes = effects.EmittedWakes - originalWakes, wetSeconds = progressAt - firstWetAt,
                    wettedTravelMetres = Mathf.Abs(wetExitedStation - wetEnteredStation),
                    particleCountAtExit = effects.LiveDroplets, exitStation = s, waterNewtonsAfterExit = water.DragNewtons,
                    secondsSinceLastWetContact = time - progressAt, lateralMetres = projection.lateral
                });
                input.simulatedThrottle = input.simulatedSteering = 0;
                input.simulatedBrake = .7f;
                trial++;
                if (trial == 3) Finish("PASS");
                else { stage = 0; Write("RUNNING"); }
            }
            catch (Exception e) { Finish("FAIL: " + e.Message); }
        }

        private static void Photograph(string name, Vector3 offset)
        {
            var eye = car.transform.TransformPoint(offset);
            TerraDrive.Level02.Editor.MountainPassReview.Capture(name, eye,
                body.position + Vector3.up * .38f, 0, 55);
        }

        private static void Write(string status) =>
            File.WriteAllText(Output + (captureOnly ? "/visual-crossing.json" : "/crossings.json"), Newtonsoft.Json.JsonConvert.SerializeObject(
                new { status, results = Results }, Newtonsoft.Json.Formatting.Indented));

        private static void Finish(string status)
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnState;
            input.simulatedThrottle = input.simulatedSteering = 0;
            input.simulatedBrake = .7f;
            Application.runInBackground = background;
            Write(status);
            car = null;
        }

        private static void OnState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode && car != null) Finish("INTERRUPTED");
        }
    }
}
