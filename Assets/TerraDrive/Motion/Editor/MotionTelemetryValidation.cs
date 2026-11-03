using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Contract tests plus real Play Mode observations. No sender, IPC, sockets or SDK calls.</summary>
    public static class MotionTelemetryValidation
    {
        public static string PlayResult { get; private set; } = "Not run";
        public static string CaptureResult { get; private set; } = "Not run";
        private static readonly List<object> checks = new();
        private sealed class ObservedSample
        {
            public long Sequence;
            public double Timestamp, physicsTime;
            public double[] raw, filtered;
            public int LimitedChannels, grounded;
            public float speedKph, throttle, brake, steer;
        }
        private static readonly List<ObservedSample> samples = new();
        private static VehicleMotionTelemetry source;
        private static MotionCore.Vehicle.Controllers.BasicCarController capturedVehicle;
        private static GameObject temporary;
        private static int stage;
        private static double next;
        private static float priorScale, priorFilter;
        private static bool priorBackground;
        private static long capturedSequence;
        private static readonly double[] rawMin = new double[6], rawMax = new double[6], filteredMin = new double[6], filteredMax = new double[6];

        public static string HardwareAudit()
        {
            var components = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                .Where(c => c != null && c.gameObject.scene.IsValid()
                    && (c.GetType().Namespace == "MOZA" || c.GetType().Name == "CarMotionTelemetrySample"))
                .Select(c => c.GetType().FullName).ToArray();
            return Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                policyApplied = MemoryOnlyHardwarePolicy.Applied,
#if UNITY_EDITOR_WIN
                mozaAutoCreate = MOZA.MozaWheelManager.AutoCreate,
#endif
                hardwareComponents = components,
                nativeSdkModules = NativeSdkModules(),
                physicalOutputAvailable = false
            });
        }

        private static string[] NativeSdkModules()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var names = new List<string>();
            foreach (System.Diagnostics.ProcessModule module in process.Modules)
                if (string.Equals(module.ModuleName, "MOZA_SDK.dll", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(module.ModuleName, "MOZA_API_C.dll", StringComparison.OrdinalIgnoreCase)) names.Add(module.ModuleName);
            return names.ToArray();
        }

        [MenuItem("Tools/Terra Drive/Motion/Run deterministic telemetry checks")]
        private static void RunMathMenu() => Debug.Log(RunMathChecks());

        public static string RunMathChecks()
        {
            var evidence = new List<object>();
            void Assert(string name, bool pass) { evidence.Add(new { name, pass }); if (!pass) throw new InvalidOperationException(name); }
            bool Close(double a, double b) => Math.Abs(a - b) < 0.001;
            var rotation = Quaternion.Euler(12, 40, 8);
            var a = new Vector3(3, 4, 5);
            MotionKinematics.TryCalculate(rotation, rotation * a * 0.02f, Vector3.zero,
                rotation * new Vector3(0, 17 * Mathf.Deg2Rad, 0), 0.02f, out var c, out _);
            Assert("plugin axis/sign/unit mapping at nonzero heading", Close(c.Pitch, 12) && Close(c.Roll, 8)
                && Close(c.Yaw, 17) && Close(c.Surge, 5) && Close(c.Sway, 3) && Close(c.Heave, 4));
            MotionKinematics.TryCalculate(Quaternion.Euler(-10, 0, -7), Vector3.zero, new Vector3(0, 0, 0.1f), Vector3.zero, 0.02f, out c, out _);
            Assert("wrapped negative pitch/roll and braking sign", Close(c.Pitch, -10) && Close(c.Roll, -7) && c.Surge < 0);
            MotionKinematics.TryCalculate(Quaternion.identity, Vector3.zero, Vector3.zero, Vector3.zero, 0.02f, out c, out _);
            Assert("stationary acceleration zero (no artificial gravity offset)", Close(c.Surge, 0) && Close(c.Heave, 0));
            Assert("invalid velocity rejected", !MotionKinematics.TryCalculate(Quaternion.identity, new Vector3(float.NaN, 0, 0), Vector3.zero, Vector3.zero, 0.02f, out _, out _));
            Assert("zero timestep rejected", !MotionKinematics.TryCalculate(Quaternion.identity, Vector3.zero, Vector3.zero, Vector3.zero, 0, out _, out _));
            Assert("invalid quaternion rejected", !MotionKinematics.TryCalculate(new Quaternion(0, 0, 0, 0), Vector3.zero, Vector3.zero, Vector3.zero, 0.02f, out _, out _));
            var settings = new MotionProcessingSettings();
            var processor = new MotionSignalProcessor();
            for (int i = 0; i < 6; i++)
            {
                double[] invalid = new double[6]; invalid[i] = double.NaN;
                var raw = new MotionChannels(invalid[0], invalid[1], invalid[2], invalid[3], invalid[4], invalid[5]);
                Assert("NaN channel " + i, !processor.TryProcess(raw, 0.02, settings, out var zero, out _, out _) && zero.IsFinite && zero[i] == 0);
                invalid[i] = double.PositiveInfinity;
                raw = new MotionChannels(invalid[0], invalid[1], invalid[2], invalid[3], invalid[4], invalid[5]);
                Assert("Infinity channel " + i, !processor.TryProcess(raw, 0.02, settings, out _, out _, out _));
                settings[i].smoothingSeconds = 0.1f; settings[i].testAbsoluteLimit = 2;
            }
            settings.applyTestLimits = false;
            processor.TryProcess(default, 0.02, settings, out _, out _, out _);
            var step = new MotionChannels(10, 10, 10, 10, 10, 10);
            processor.TryProcess(step, 0.02, settings, out c, out _, out _);
            Assert("exponential filter step response", Close(c.Surge, 10 * (1 - Math.Exp(-0.2))));
            processor.TryProcess(step, 0.02, settings, out c, out _, out _);
            var other = new MotionSignalProcessor(); other.TryProcess(default, 0.02, settings, out _, out _, out _);
            other.TryProcess(step, 0.04, settings, out var combined, out _, out _);
            Assert("filter independent of step subdivision", Close(c.Heave, combined.Heave));
            settings.applyTestLimits = true;
            for (int i = 0; i < 6; i++) settings[i].smoothingSeconds = 0;
            processor.Reset(); processor.TryProcess(step, 0.02, settings, out c, out int mask, out _);
            Assert("test limits applied and reported on all channels", mask == 63 && Enumerable.Range(0, 6).All(i => c[i] == 2));
            processor.TryProcess(new MotionChannels(-10, -10, -10, -10, -10, -10), 0.02, settings, out c, out mask, out _);
            Assert("symmetric negative test limits", mask == 63 && c.Pitch == -2 && c.Heave == -2);
            settings.pitch.smoothingSeconds = float.NaN;
            Assert("invalid settings rejected", !processor.TryProcess(default, 0.02, settings, out _, out _, out _));
            var frame = new MotionFrame(default, default, 1, 100, 0);
            Assert("freshness boundaries", frame.IsFreshAt(100.1, 0.25) && !frame.IsFreshAt(100.3, 0.25) && !frame.IsFreshAt(99, 0.25) && !frame.IsFreshAt(double.NaN, 0.25));
            Assert("empty frame invalid", !default(MotionFrame).IsFreshAt(100, 0.25));
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { status = "PASS", checks = evidence });
        }

        public static void StartPlayChecks()
        {
            if (!EditorApplication.isPlaying || source != null) throw new InvalidOperationException("Enter Play Mode and finish previous test.");
            MotionPreviewSetup.Preflight();
            if (NativeSdkModules().Length != 0) throw new InvalidOperationException("MOZA native SDK already loaded; audit before running tests.");
            source = Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            if (source == null) throw new InvalidOperationException("Scene telemetry missing.");
            priorBackground = Application.runInBackground; Application.runInBackground = true;
            priorScale = Time.timeScale; priorFilter = source.processing.pitch.smoothingSeconds;
            stage = 0; checks.Clear(); next = EditorApplication.timeSinceStartup + 1;
            PlayResult = "Checking pause, stop, staleness, duplicate source and error handling";
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayState;
        }

        private static void Tick()
        {
            if (source == null || !EditorApplication.isPlaying) { FinishPlay("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            if (EditorApplication.timeSinceStartup < next) return;
            try
            {
                switch (stage++)
                {
                    case 0:
                        Check("fresh in-memory source", source.Snapshot.Valid && source.State == MotionPreviewState.Fresh && VehicleMotionTelemetry.ActiveSource == source);
                        EditorApplication.isPaused = true;
                        Check("editor pause immediately invalidates snapshot", ZeroState(MotionPreviewState.Paused)); Delay(0.3); break;
                    case 1:
                        Check("paused editor retains zero snapshot", ZeroState(MotionPreviewState.Paused));
                        EditorApplication.isPaused = false; Delay(0.3); break;
                    case 2:
                        Check("resume re-primes sampling", source.Snapshot.Valid);
                        Time.timeScale = 0; Check("timeScale pause invalidates read", ZeroState(MotionPreviewState.Paused)); Delay(0.3); break;
                    case 3:
                        Check("timeScale pause remains invalid", ZeroState(MotionPreviewState.Paused));
                        Time.timeScale = 1; Delay(0.3); break;
                    case 4:
                        Check("timeScale resume", source.Snapshot.Valid);
                        Time.timeScale = 0.001f; Delay(source.staleAfterSeconds + 0.4); break;
                    case 5:
                        Check("real clock detects stalled physics", ZeroState(MotionPreviewState.Stale));
                        Time.timeScale = 1; Delay(0.3); break;
                    case 6:
                        Check("stale recovery takes new velocity baseline", source.Snapshot.Valid);
                        source.StopPreview(); Delay(0.3); break;
                    case 7:
                        Check("explicit stop stays stopped", ZeroState(MotionPreviewState.Stopped) && VehicleMotionTelemetry.ActiveSource == null);
                        source.RestartPreview(); Delay(0.3); break;
                    case 8:
                        Check("explicit restart", source.Snapshot.Valid);
                        temporary = new GameObject("TEMP QA duplicate - memory only"); temporary.SetActive(false);
                        var duplicate = temporary.AddComponent<VehicleMotionTelemetry>(); duplicate.body = source.body; temporary.SetActive(true);
                        Check("duplicate rejected without replacing original", duplicate.State == MotionPreviewState.DuplicateSource && !duplicate.Snapshot.Valid && VehicleMotionTelemetry.ActiveSource == source && source.Snapshot.Valid);
                        Object.DestroyImmediate(temporary); temporary = null;
                        source.enabled = false;
                        Check("component disable releases owner and clears data", ZeroState(MotionPreviewState.Stopped) && VehicleMotionTelemetry.ActiveSource == null);
                        temporary = new GameObject("TEMP QA missing body - memory only");
                        var missing = temporary.AddComponent<VehicleMotionTelemetry>();
                        Check("missing Rigidbody detected", missing.State == MotionPreviewState.MissingBody && !missing.Snapshot.Valid && !string.IsNullOrEmpty(missing.Error));
                        Object.DestroyImmediate(temporary); temporary = null;
                        source.enabled = true; Delay(0.3); break;
                    case 9:
                        Check("component enable re-primes source", source.Snapshot.Valid);
                        source.processing.pitch.smoothingSeconds = float.NaN; Delay(0.15); break;
                    case 10:
                        Check("invalid filter latches fault and invalidates data", ZeroState(MotionPreviewState.Faulted) && !string.IsNullOrEmpty(source.Error));
                        source.processing.pitch.smoothingSeconds = priorFilter;
                        source.RestartPreview(); Delay(0.3); break;
                    case 11:
                        Check("fault reset recovers", source.Snapshot.Valid);
                        Check("no hardware components or native SDK modules", NativeSdkModules().Length == 0
                            && !Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any(c => c != null && (c.GetType().Namespace == "MOZA" || c.GetType().Name == "CarMotionTelemetrySample")));
                        FinishPlay("PASS"); break;
                }
            }
            catch (Exception exception) { FinishPlay("FAIL: " + exception.Message); }
        }

        private static bool ZeroState(MotionPreviewState expected)
        { var f = source.Snapshot; return source.State == expected && !f.Valid && Enumerable.Range(0, 6).All(i => f.Raw[i] == 0 && f.Filtered[i] == 0); }
        private static void Check(string name, bool pass)
        { checks.Add(new { name, pass, state = source.State.ToString() }); if (!pass) throw new InvalidOperationException(name); }
        private static void Delay(double seconds) => next = EditorApplication.timeSinceStartup + seconds;
        private static void OnPlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) FinishPlay("Interrupted"); }
        private static void FinishPlay(string status)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= OnPlayState;
            Time.timeScale = priorScale; EditorApplication.isPaused = false;
            Application.runInBackground = priorBackground;
            if (temporary != null) Object.DestroyImmediate(temporary);
            if (source != null)
            { source.processing.pitch.smoothingSeconds = priorFilter; source.enabled = true; source.RestartPreview(); }
            PlayResult = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, checks = checks.ToArray(), hardware = HardwareAudit() });
            source = null;
        }

        public static void BeginDriveCapture()
        {
            if (!EditorApplication.isPlaying || source != null) throw new InvalidOperationException("Enter Play Mode; complete state checks first.");
            MotionPreviewSetup.Preflight();
            source = Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            if (source == null) throw new InvalidOperationException("No telemetry source.");
            capturedVehicle = Object.FindFirstObjectByType<MotionCore.Vehicle.Controllers.BasicCarController>();
            samples.Clear(); capturedSequence = -1;
            for (int i = 0; i < 6; i++) { rawMin[i] = filteredMin[i] = double.PositiveInfinity; rawMax[i] = filteredMax[i] = double.NegativeInfinity; }
            CaptureResult = "Capturing real Rigidbody telemetry along Forest Valley";
            EditorApplication.update += CaptureTick;
            EditorApplication.playModeStateChanged += CapturePlayState;
        }

        private static void CaptureTick()
        {
            if (source == null) { FinishCapture("Source lost"); return; }
            var frame = source.Snapshot;
            if (frame.Valid && frame.Sequence != capturedSequence)
            {
                capturedSequence = frame.Sequence;
                var raw = Enumerable.Range(0, 6).Select(i => frame.Raw[i]).ToArray();
                var filtered = Enumerable.Range(0, 6).Select(i => frame.Filtered[i]).ToArray();
                for (int i = 0; i < 6; i++)
                { rawMin[i] = Math.Min(rawMin[i], raw[i]); rawMax[i] = Math.Max(rawMax[i], raw[i]); filteredMin[i] = Math.Min(filteredMin[i], filtered[i]); filteredMax[i] = Math.Max(filteredMax[i], filtered[i]); }
                samples.Add(new ObservedSample { Sequence = frame.Sequence, Timestamp = frame.Timestamp, physicsTime = Time.fixedTimeAsDouble,
                    raw = raw, filtered = filtered, LimitedChannels = frame.LimitedChannels,
                    speedKph = capturedVehicle.SpeedKph, throttle = capturedVehicle.CurrentInput.Throttle,
                    brake = capturedVehicle.CurrentInput.Brake, steer = capturedVehicle.CurrentInput.Steer,
                    grounded = capturedVehicle.GroundedWheelCount });
            }
            string drive = TerraDrive.Editor.ForestValleyValidation.Result;
            if (drive.StartsWith("PASS:") || drive.StartsWith("FAIL:")) FinishCapture(drive);
        }

        private static void CapturePlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) FinishCapture("Play stopped"); }
        private static void FinishCapture(string drive)
        {
            EditorApplication.update -= CaptureTick; EditorApplication.playModeStateChanged -= CapturePlayState;
            var braking = samples.Where(s => s.brake > 0.001f && s.speedKph > 1).ToArray();
            var accelerating = samples.Where(s => s.throttle > 0.3f).ToArray();
            CaptureResult = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                drive, samples = samples.Count, rawMin, rawMax, filteredMin, filteredMax,
                brakingSamples = braking.Length,
                minimumSurgeWhileBraking = braking.Length == 0 ? (double?)null : braking.Min(s => s.raw[3]),
                maximumSurgeWhileAccelerating = accelerating.Length == 0 ? (double?)null : accelerating.Max(s => s.raw[3]),
                hardware = HardwareAudit()
            });
            source = null; capturedVehicle = null;
        }
        public static string SamplesJson(int offset = 0, int count = 64) => Newtonsoft.Json.JsonConvert.SerializeObject(new
        { total = samples.Count, offset, items = samples.Skip(Math.Max(0, offset)).Take(Math.Max(0, Math.Min(64, count))).ToArray() });
    }
}
