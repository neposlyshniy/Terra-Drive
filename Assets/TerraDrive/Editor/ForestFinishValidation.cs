using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Environment;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using TerraDrive.VR;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Editor
{
    /// <summary>Editor-only repeatable whole-route drives. Feeds the existing software MOZA input;
    /// never changes vehicle velocity, engine, tires or telemetry transport.</summary>
    public static class ForestFinishValidation
    {
        [Serializable] public sealed class Result
        {
            public string status, error, profile;
            public float requestedKph, entryKph, stoppingDistance, stopStation, endStation, referenceOffsetAtFinish;
            public float maximumDeceleration, maximumAngularSpeed, maximumLateralError, maximumWheelSlip, minimumUpright = 1;
            public float peakDecelerationStation, peakDecelerationSpeed, peakDecelerationBrake;
            public bool beforeLineUnlocked = true, throttleCut, stoppedInside, withinTerrain = true, menuShown, progressSaved, telemetryFresh;
            public string approachScreenshot, finishScreenshot;
            public List<string> samples = new List<string>();
        }
        public static bool Running { get; private set; }
        public static string LastReport { get; private set; }
        private static Result result;
        private static GameFlow flow;
        private static BasicCarController car;
        private static ForestRoute route;
        private static RouteFinish finish;
        private static MozaDrivingInput source;
        private static Rigidbody body;
        private static WheelCollider[] wheels;
        private static float started, acceptedStation, previousFixedTime, previousSpeed, nextSample;
        private static double deadline;
        private static int phase;
        private static bool wasRunningInBackground, accepted;

        [MenuItem("Tools/Terra Drive/Finish/Play test maximum-speed completion")]
        private static void TestMaximum() => Start(56);
        public static void Start(float approachKph)
        {
            if (!EditorApplication.isPlaying || Running) throw new InvalidOperationException("Enter Play Mode; finish any previous test first.");
            result = new Result { requestedKph = approachKph, profile = "QA_FinishZone_" + Guid.NewGuid().ToString("N") };
            GameSave.ActiveProfile = result.profile;
            wasRunningInBackground = Application.runInBackground; Application.runInBackground = true;
            Running = true; accepted = false; phase = 0; flow = null; previousFixedTime = 0; nextSample = 0;
            deadline = EditorApplication.timeSinceStartup + 180;
            SceneManager.LoadScene("Assets/Scenes/Level01_ForestValley.unity", LoadSceneMode.Single);
            SessionState.SetString("TerraDrive.FinishZoneQA", "Running");
            EditorApplication.update += Tick;
        }
        private static void Tick()
        {
            try
            {
                if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup > deadline) throw new InvalidOperationException("Play stopped or test exceeded 180 seconds.");
                EditorApplication.QueuePlayerLoopUpdate();
                if (flow == null) flow = Object.FindFirstObjectByType<GameFlow>();
                if (flow == null || flow.Store == null || SceneTransfer.Busy) return;
                if (phase == 0)
                {
                    if (Time.timeSinceLevelLoad < 1.2f || flow.view.IsTransitioning) return;
                    car = flow.vehicleStop.vehicle; body = car.GetComponent<Rigidbody>();
                    wheels = car.GetComponentsInChildren<WheelCollider>(); route = Object.FindFirstObjectByType<ForestRoute>(); finish = Object.FindFirstObjectByType<RouteFinish>();
                    source = flow.menuInput.source; source.backend = MozaBackend.SoftwareSimulator; source.simulatedConnected = true;
                    source.simulatedThrottle = source.simulatedBrake = source.simulatedSteering = 0; source.Mode = DrivingInputMode.MOZA;
                    flow.view.RequestMode(VehicleXRMode.ViewMode.HeadPreview); phase = 1; return;
                }
                if (phase == 1)
                {
                    if (flow.view.IsTransitioning || Time.timeSinceLevelLoad < 2f) return;
                    if (flow.view.ActiveMode != VehicleXRMode.ViewMode.HeadPreview) { flow.view.RequestMode(VehicleXRMode.ViewMode.HeadPreview); return; }
                    car.ToggleIgnition(); if (!car.TrySelectDirection(DriveDirection.Forward)) throw new InvalidOperationException("Forward selection rejected at rest.");
                    started = Time.unscaledTime; phase = 2; return;
                }
                if (phase == 2)
                {
                    if (car.IgnitionState != EngineState.Running || Time.unscaledTime - started < 1.5f || source.WaitingForRelease) return;
                    started = Time.unscaledTime; phase = 3;
                }
                int index = route.NearestIndex(body.position); float station = route.distances[index];
                float signed = Vector3.Dot(body.position - finish.transform.position, finish.transform.forward);
                if (flow.State == GameFlow.FlowState.Driving)
                {
                    if (flow.vehicleStop.Active || flow.vehicleStop.input.ControlsLocked) result.beforeLineUnlocked = false;
                    var local = car.transform.InverseTransformPoint(route.PointAt(station + 5f + Mathf.Clamp(car.SpeedKph / 12f, 0, 3)));
                    float angle = Mathf.Atan2(2f * 2.682f * local.x, local.x * local.x + local.z * local.z) * Mathf.Rad2Deg;
                    float available = Mathf.Lerp(32f, 6f, Mathf.Sqrt(Mathf.Clamp01(car.SpeedKph / 95f)));
                    bool approach = station > finish.FinishStation - 85;
                    float desired = approach ? result.requestedKph : Mathf.Lerp(23, 15, Mathf.InverseLerp(5, 20, Mathf.Abs(angle)));
                    float brake = result.requestedKph >= 55 && approach ? 0 : Mathf.Clamp01((car.SpeedKph - desired - 2) * .09f);
                    bool release = source.WaitingForRelease;
                    source.simulatedThrottle = release ? 0 : approach && result.requestedKph >= 55 ? 1 : brake > 0 ? 0 : Mathf.Clamp01(.34f + (desired - car.SpeedKph) * .10f);
                    source.simulatedBrake = release ? 0 : brake; source.simulatedSteering = release ? 0 : Mathf.Clamp(angle / available, -1, 1);
                    float remaining = finish.FinishStation - station;
                    if (remaining < 27 && remaining > 20 && string.IsNullOrEmpty(result.approachScreenshot))
                        result.approachScreenshot = MenuVisualCapture.Save("FinishZone-" + result.requestedKph.ToString("00") + "-CabinApproach");
                    if (Time.unscaledTime - started > 130) throw new InvalidOperationException("Vehicle stalled while traversing route at " + station);
                }
                else if (flow.State == GameFlow.FlowState.Finishing || flow.State == GameFlow.FlowState.Finished)
                {
                    if (!accepted)
                    {
                        accepted = true; acceptedStation = station; result.entryKph = car.SpeedKph; result.referenceOffsetAtFinish = signed;
                        result.endStation = route.Length; nextSample = station;
                        if (signed < -.03f) result.beforeLineUnlocked = false;
                    }
                    source.simulatedThrottle = source.simulatedBrake = source.simulatedSteering = 0;
                    result.throttleCut = car.CurrentInput.Throttle == 0;
                    result.maximumLateralError = Mathf.Max(result.maximumLateralError, Vector3.ProjectOnPlane(body.position - route.PointAt(station), Vector3.up).magnitude);
                    result.minimumUpright = Mathf.Min(result.minimumUpright, Vector3.Dot(car.transform.up, Vector3.up));
                    result.maximumAngularSpeed = Mathf.Max(result.maximumAngularSpeed, body.angularVelocity.magnitude);
                    if (Time.fixedTime > previousFixedTime)
                    {
                        if (previousFixedTime > 0)
                        {
                            float deceleration = (previousSpeed - car.SpeedKph) / 3.6f / (Time.fixedTime - previousFixedTime);
                            if (deceleration > result.maximumDeceleration)
                            { result.maximumDeceleration = deceleration; result.peakDecelerationStation = station; result.peakDecelerationSpeed = car.SpeedKph; result.peakDecelerationBrake = car.CurrentInput.Brake; }
                        }
                        previousFixedTime = Time.fixedTime; previousSpeed = car.SpeedKph;
                    }
                    var terrain = Terrain.activeTerrain; var origin = terrain.transform.position; var size = terrain.terrainData.size;
                    foreach (var wheel in wheels)
                    {
                        Vector3 p = wheel.transform.position;
                        if (p.x < origin.x || p.z < origin.z || p.x > origin.x + size.x || p.z > origin.z + size.z) result.withinTerrain = false;
                        if (wheel.GetGroundHit(out var hit)) result.maximumWheelSlip = Mathf.Max(result.maximumWheelSlip, Mathf.Abs(hit.forwardSlip));
                    }
                    if (station >= nextSample)
                    { result.samples.Add($"s={station:F2}, speed={car.SpeedKph:F2}, brake={car.CurrentInput.Brake:F3}, RPM={car.EngineRpm:F0}"); nextSample = station + 2; }
                    if (flow.State == GameFlow.FlowState.Finished && flow.vehicleStop.Stopped)
                    {
                        result.stopStation = station; result.stoppingDistance = station - acceptedStation;
                        result.stoppedInside = station + 2.8f < route.Length && result.maximumLateralError < 4.5f && car.SpeedKph < .1f;
                        result.menuShown = flow.panel.Visible && flow.panel.Layout == MenuLayout.Finish;
                        result.progressSaved = flow.Store.Data.completed[0] && flow.Store.Unlocked(1);
                        result.telemetryFresh = VehicleMotionTelemetry.ActiveSource != null && VehicleMotionTelemetry.ActiveSource.Snapshot.Valid;
                        result.finishScreenshot = MenuVisualCapture.Save("FinishZone-" + result.requestedKph.ToString("00") + "-Finished");
                        result.status = result.beforeLineUnlocked && result.throttleCut && result.stoppedInside && result.withinTerrain && result.menuShown
                            && result.progressSaved && result.telemetryFresh && result.minimumUpright > .85f ? "PASS" : "FAIL";
                        End();
                    }
                }
            }
            catch (Exception ex) { result.status = "FAIL"; result.error = ex.ToString(); End(); }
        }
        private static void End()
        {
            EditorApplication.update -= Tick; Running = false; Application.runInBackground = wasRunningInBackground;
            if (source != null) { source.simulatedThrottle = source.simulatedBrake = source.simulatedSteering = 0; source.Mode = DrivingInputMode.Keyboard; }
            LastReport = JsonUtility.ToJson(result, true); SessionState.SetString("TerraDrive.FinishZoneQA", LastReport);
            Directory.CreateDirectory("Library/FinishZoneReview"); File.WriteAllText("Library/FinishZoneReview/Test-" + result.requestedKph.ToString("00") + ".json", LastReport);
            Debug.Log("Forest finish validation " + result.requestedKph + " km/h: " + result.status);
        }

        public static string CaptureRoadView()
        {
            var route = Object.FindFirstObjectByType<ForestRoute>(); var finish = Object.FindFirstObjectByType<RouteFinish>();
            float s = route.distances[route.NearestIndex(finish.transform.position)] - 25;
            Vector3 forward = Vector3.ProjectOnPlane(route.PointAt(s + 2) - route.PointAt(s), Vector3.up).normalized;
            Vector3 position = route.PointAt(s) + Vector3.up * 1.7f + Vector3.Cross(Vector3.up, forward) * .5f;
            Vector3 aim = finish.transform.position + Vector3.up * .7f;
            return Capture("FinishZone-Road-25m", position, Quaternion.LookRotation(aim - position), 60f);
        }
        public static string CaptureOverview()
        {
            var route = Object.FindFirstObjectByType<ForestRoute>(); var finish = Object.FindFirstObjectByType<RouteFinish>();
            Vector3 forward = finish.transform.forward;
            Vector3 aim = route.PointAt(ForestFinishAuthoring.LineStation + 10);
            Vector3 position = aim + Vector3.up * 23f - forward * 4f;
            return Capture("FinishZone-Overview", position, Quaternion.LookRotation(aim + forward * 3f - position), 64f);
        }
        private static string Capture(string name, Vector3 position, Quaternion rotation, float fov)
        {
            var go = new GameObject("Temporary finish review camera"); var camera = go.AddComponent<Camera>();
            if (Camera.main != null) camera.CopyFrom(Camera.main);
            camera.enabled = false; camera.fieldOfView = fov; camera.aspect = 16f / 9; camera.transform.SetPositionAndRotation(position, rotation);
            go.AddComponent<UniversalAdditionalCameraData>(); var target = RenderTexture.GetTemporary(1600, 900, 24); var previous = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                texture = new Texture2D(1600, 900, TextureFormat.RGB24, false); texture.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); texture.Apply();
                string path = "Library/FinishZoneReview/" + name + ".png"; Directory.CreateDirectory("Library/FinishZoneReview"); File.WriteAllBytes(path, texture.EncodeToPNG()); return Path.GetFullPath(path);
            }
            finally { camera.targetTexture = null; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); if (texture != null) Object.DestroyImmediate(texture); Object.DestroyImmediate(go); }
        }
    }
}
