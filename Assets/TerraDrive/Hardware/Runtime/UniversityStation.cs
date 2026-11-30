using System;
using System.IO;
using System.Text;
using MotionCore.Vehicle.Core;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using ThrustmasterT16000M;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace TerraDrive.Hardware
{
    // The shipped game has no operator shortcuts unless explicitly launched for the stand.
    [DefaultExecutionOrder(500)]
    public sealed class UniversityStation : MonoBehaviour
    {
        internal static UniversityStationProfile Profile { get; private set; }
        internal static bool UsesFileCalibration { get; private set; }
        private static System.Threading.Mutex stationLease;
        private static bool requiresVr;
        private GameFlow flow;
        private XDOFTelemetryAdapter motion;
        private MozaForceFeedback feedback;
        private bool wasMotionRunning, wasFeedbackArmed;
        private double nextStatus;
        private ulong lastLow, lastHigh;
        private long lastButtonSequence;
        private readonly StringBuilder buttonIds = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            Profile = null;
            UsesFileCalibration = false;
            requiresVr = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartForPlayer()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var args = System.Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-terra-university") < 0) return;
            requiresVr = Array.IndexOf(args, "-terra-vr") >= 0;
            var path = Path.Combine(Path.GetDirectoryName(Application.dataPath), "University-Hardware.json");
            try
            {
                stationLease = new System.Threading.Mutex(true, "TerraDrive_UniversityStation", out bool owner);
                if (!owner)
                {
                    stationLease.Dispose();
                    stationLease = null;
                    throw new InvalidOperationException("Another University session is already open.");
                }
                Profile = JsonUtility.FromJson<UniversityStationProfile>(File.ReadAllText(path));
                if (Profile == null || Profile.schema != 1)
                    throw new FormatException("Expected University-Hardware.json schema 1.");
            }
            catch (Exception e)
            {
                Note("Both outputs locked. Could not load station settings: " + e.Message);
                Profile = null;
            }
            var root = new GameObject("University station");
            DontDestroyOnLoad(root);
            root.AddComponent<UniversityStation>();
            var scenes = new string[SceneManager.sceneCountInBuildSettings];
            for (int i = 0; i < scenes.Length; i++) scenes[i] = SceneUtility.GetScenePathByBuildIndex(i);
            Note("OFF at launch. Packaged scenes: " + string.Join(", ", scenes));
#endif
        }

        internal static void ApplyCalibration(SimulatorControls target)
        {
            UsesFileCalibration = false;
            if (Profile == null) return;
            if (!Profile.ApplyControls(target, out var error))
            {
                Note("Invalid calibration. Both outputs locked: " + error);
                Profile = null;
                return;
            }
            UsesFileCalibration = Profile.controls?.useFileCalibration == true;
        }

        private void OnEnable() => SceneManager.sceneLoaded += BindScene;
        private void OnDisable() => SceneManager.sceneLoaded -= BindScene;
        private void OnDestroy()
        {
            if (stationLease == null) return;
            stationLease.ReleaseMutex();
            stationLease.Dispose();
            stationLease = null;
        }

        private void BindScene(Scene scene, LoadSceneMode mode)
        {
            flow = null;
            motion = null;
            feedback = null;
            wasMotionRunning = wasFeedbackArmed = false;
            lastLow = lastHigh = 0;
            lastButtonSequence = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (flow == null) flow = root.GetComponentInChildren<GameFlow>();
                if (motion == null) motion = root.GetComponentInChildren<XDOFTelemetryAdapter>();
            }
            Note(scene.name + " · outputs disarmed");
        }

        private void Update()
        {
            if (flow == null || flow.Store == null || flow.menuInput.source == null) return;
            var source = flow.menuInput.source;
            if (feedback == null && flow.vehicleStop != null && flow.vehicleStop.vehicle != null)
                feedback = flow.vehicleStop.vehicle.GetComponent<MozaForceFeedback>();
            if (!VrReady())
            {
                if (feedback != null && feedback.Armed) feedback.Disarm();
                if (motion != null && motion.Running) motion.StopOutput();
            }
            LogButtons(source);

            var keys = Keyboard.current;
            if (keys == null || !Application.isFocused ||
                !(keys.leftCtrlKey.isPressed || keys.rightCtrlKey.isPressed) ||
                !(keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed)) return;
            if (keys.f12Key.wasPressedThisFrame)
            {
                feedback?.Disarm();
                motion?.StopOutput();
                Note("Operator disarmed both outputs.");
            }
            else if (keys.f11Key.wasPressedThisFrame) ArmMotion(source);
            else if (keys.f7Key.wasPressedThisFrame) ArmFeedback(source);
        }

        private bool ReadyAtRest(MozaDrivingInput source)
        {
            if (!flow.DrivingOutputsAllowed || !VrReady() || !source.PhysicalControlsReady || flow.vehicleStop == null) return false;
            var car = flow.vehicleStop.vehicle;
            var controls = SimulatorControls.Current;
            return car != null && car.Direction == DriveDirection.Neutral && car.SpeedKph <= controls.stoppedKph &&
                Mathf.Abs(T16000MInput.LongitudinalRaw) <= controls.axisCenter &&
                DrivingInputSelector.Released(source.calibration.Map(source.Raw));
        }

        private bool VrReady() => !requiresVr ||
            flow.view.ActiveMode == TerraDrive.VR.VehicleXRMode.ViewMode.VirtualReality && flow.view.LiveTrackingAvailable;

        private void ArmFeedback(MozaDrivingInput source)
        {
            var config = Profile?.forceFeedback;
            if (config?.IsApproved != true) { Note("FFB blocked: operator approval and valid force limit required."); return; }
            if (!ReadyAtRest(source) || feedback == null)
            { Note("FFB blocked: active route, stationary buggy in N, centred wheel/stick and released pedals required."); return; }
            Note(feedback.ArmAfterBenchApproval(config.maximumFraction, config.invertPolarity)
                ? "FFB armed by operator." : "FFB start rejected (check foreground window and device readiness).");
        }

        private void ArmMotion(MozaDrivingInput source)
        {
            var config = Profile?.motion;
            if (config?.IsApproved != true)
            { Note("4DOF blocked: legacy transport, controller/profile and all operator safety confirmations required."); return; }
            if (!ReadyAtRest(source) || motion == null)
            { Note("4DOF blocked: active route, stationary buggy in N, centred wheel/stick and released pedals required."); return; }
            if (motion.Running) { Note("4DOF already transmitting."); return; }
            motion.hardwareOutputEnabled = motion.formatAndUnitsConfirmed = motion.profileAndSignsConfirmed =
                motion.dataLossResponseConfirmed = true;
            motion.confirmedXDofVersion = config.softwareVersion;
            motion.confirmedProfile = config.profile;
            bool started = motion.StartHardware();
            if (!started) motion.hardwareOutputEnabled = false;
            Note("4DOF: " + motion.Status);
        }

        private void LateUpdate()
        {
            if (flow == null || flow.Store == null || flow.menuInput.source == null) return;
            bool sending = motion != null && motion.Running;
            bool armed = feedback != null && feedback.Armed;
            if (wasMotionRunning && !sending) Note("4DOF disarmed. " + motion.Status);
            if (wasFeedbackArmed && !armed) Note("FFB disarmed.");
            wasMotionRunning = sending;
            wasFeedbackArmed = armed;
            if (Time.unscaledTimeAsDouble < nextStatus) return;
            nextStatus = Time.unscaledTimeAsDouble + 1;
            var source = flow.menuInput.source;
            var sample = source.Raw;
            var mapped = source.WheelAvailable ? source.calibration.Map(sample) : default;
            var state = FormattableString.Invariant(
                $"{flow.State} · {source.Mode}/{source.Selected} · MOZA {source.DeviceState} · {source.SteeringStatus} · raw wheel/gas/brake {sample.Steering:F3}/{sample.Throttle:F3}/{sample.Brake:F3} · mapped {mapped.Steer:F3}/{mapped.Throttle:F3}/{mapped.Brake:F3} · T.16000M {T16000MInput.IsConnected}, Y {T16000MInput.LongitudinalRaw:F3} · XR {flow.view.Status} · FFB {(armed ? "ARMED" : "off")} · 4DOF {(sending ? "SENDING " + motion.Packets : "off")}");
            Note(state);
            var sampleFrame = motion?.source?.Snapshot;
            if (sampleFrame.HasValue && sampleFrame.Value.Valid)
            {
                var raw = sampleFrame.Value.Raw;
                Note(FormattableString.Invariant(
                    $"RAW Pitch/Roll ° {raw.Pitch:F3}/{raw.Roll:F3}, Yaw °/s {raw.Yaw:F3}, Surge/Sway/Heave m/s² {raw.Surge:F3}/{raw.Sway:F3}/{raw.Heave:F3}"));
            }
        }

        private void LogButtons(MozaDrivingInput source)
        {
            if (!source.TryGetButtons(out var frame)) { lastLow = lastHigh = 0; lastButtonSequence = 0; return; }
            if (frame.Sequence == lastButtonSequence) return;
            ulong pressedLow = (frame.Low & ~lastLow) | frame.PressedLow;
            ulong pressedHigh = (frame.High & ~lastHigh) | frame.PressedHigh;
            lastLow = frame.Low;
            lastHigh = frame.High;
            lastButtonSequence = frame.Sequence;
            if ((pressedLow | pressedHigh) == 0) return;
            buttonIds.Clear();
            for (int id = 1; id < 128; id++)
            {
                ulong bits = id < 64 ? pressedLow : pressedHigh;
                if ((bits & (1UL << (id % 64))) == 0) continue;
                if (buttonIds.Length > 0) buttonIds.Append(", ");
                buttonIds.Append(id);
            }
            Note("ES button IDs: " + buttonIds);
        }

        private static void Note(string message) => Debug.Log("[Terra University] " + message);
    }
}
