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
    // The ordinary Windows executable owns diagnostics and the two independently approved outputs.
    [DefaultExecutionOrder(500)]
    public sealed class UniversityStation : MonoBehaviour
    {
        internal static UniversityStationProfile Profile { get; private set; }
        internal static bool UsesFileCalibration { get; private set; }
        private static System.Threading.Mutex stationLease;
        private static bool stationAuthorized, explicitlyRequiresVr;
        private GameFlow flow;
        private XDOFTelemetryAdapter motion;
        private MozaForceFeedback feedback;
        private TerraDrive.Input.T16000MDirectionSelector shifter;
        private System.Diagnostics.Process receiver;
        private bool wasMotionRunning, wasFeedbackArmed;
        private bool receiverAvailable;
        private bool wasDriving, feedbackAttempted, motionAttempted, operatorStopped;
        private double nextReceiverCheck;
        private string feedbackGate = "Waiting for a route", motionGate = "Waiting for a route";
        private double nextStatus;
        private ulong lastLow, lastHigh;
        private long lastButtonSequence;
        private readonly StringBuilder buttonIds = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            Profile = null;
            UsesFileCalibration = false;
            stationAuthorized = explicitlyRequiresVr = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartForPlayer()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            explicitlyRequiresVr = Array.IndexOf(System.Environment.GetCommandLineArgs(), "-terra-vr") >= 0;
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
                stationAuthorized = Profile.IsApprovedComputer(System.Environment.MachineName);
                Note(stationAuthorized ? "Bench profile matches this computer." : "No bench approval for this computer. FFB and 4DOF locked.");
            }
            catch (Exception e)
            {
                Note("Using built-in input defaults. FFB and 4DOF locked. Bench profile: " + e.Message);
                Profile = null;
            }
            var root = new GameObject("University station");
            DontDestroyOnLoad(root);
            root.AddComponent<UniversityStation>();
            var scenes = new string[SceneManager.sceneCountInBuildSettings];
            for (int i = 0; i < scenes.Length; i++) scenes[i] = SceneUtility.GetScenePathByBuildIndex(i);
            Note("OFF at launch. Packaged scenes: " + string.Join(", ", scenes));
            Note("Automatic hardware diagnostics. Player log: " + Application.consoleLogPath);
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
            ForgetReceiver();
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
            shifter = null;
            ForgetReceiver();
            wasDriving = feedbackAttempted = motionAttempted = false;
            feedbackGate = motionGate = "Waiting for a route";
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
            var car = flow.vehicleStop?.vehicle;
            if (car != null)
            {
                if (feedback == null) feedback = car.GetComponent<MozaForceFeedback>();
                if (shifter == null) shifter = car.GetComponent<TerraDrive.Input.T16000MDirectionSelector>();
            }
            LogButtons(source);

            var keys = Keyboard.current;
            if (keys != null && Application.isFocused && keys.f12Key.wasPressedThisFrame &&
                (keys.leftCtrlKey.isPressed || keys.rightCtrlKey.isPressed) &&
                (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed))
            {
                operatorStopped = true;
                Note("Operator disarmed both outputs for this launch.");
            }

            bool driving = flow.State == GameFlow.FlowState.Driving;
            if (driving && !wasDriving)
            {
                feedbackAttempted = motionAttempted = false;
                ForgetReceiver();
            }
            wasDriving = driving;
            string gate = operatorStopped ? "Operator stop latched for this launch"
                : !stationAuthorized || Profile == null ? "No approved bench profile for this computer"
                : !driving ? "No active driving session"
                : !Application.isFocused ? "Player window is unfocused"
                : explicitlyRequiresVr && flow.view.ActiveMode != TerraDrive.VR.VehicleXRMode.ViewMode.VirtualReality
                    ? "The explicit VR launch requires a live headset"
                : !flow.DrivingOutputsAllowed ? "Vehicle/scene locked or XR transitioning/tracking unavailable"
                : !source.PhysicalControlsReady ? "Fresh physical MOZA and Thrustmaster controls required"
                : null;
            if (gate != null)
            {
                feedbackGate = motionGate = gate;
                if (feedback != null && feedback.Armed) feedback.Disarm();
                if (motion != null && motion.Running) motion.StopOutput();
                return;
            }

            UpdateFeedback(source);
            UpdateMotion(source);
        }

        private bool ReadyAtRest(MozaDrivingInput source)
        {
            if (flow.vehicleStop == null) return false;
            var car = flow.vehicleStop.vehicle;
            var controls = SimulatorControls.Current;
            return car != null && car.Direction == DriveDirection.Neutral && car.SpeedKph <= controls.stoppedKph &&
                Mathf.Abs(T16000MInput.LongitudinalRaw) <= controls.axisCenter &&
                DrivingInputSelector.Released(source.calibration.Map(source.Raw));
        }

        private void UpdateFeedback(MozaDrivingInput source)
        {
            var config = Profile.forceFeedback;
            if (config?.IsApproved != true) { feedbackGate = "Operator approval and a valid force limit required"; return; }
            if (feedback == null) { feedbackGate = "Force feedback component missing"; return; }
            if (feedback.Armed) { feedbackGate = "Running within approved force limit"; return; }
            if (feedbackAttempted) { feedbackGate = "Stopped for this driving session. " + feedback.LastStopReason; return; }
            if (!ReadyAtRest(source))
            { feedbackGate = "Waiting for stationary N, centred wheel/stick and released pedals"; return; }
            if (!feedback.ArmAfterBenchApproval(config.maximumFraction, config.invertPolarity))
            { feedbackGate = "Waiting for active foreground window, fresh force sample and device"; return; }
            feedbackAttempted = true;
            Note("FFB armed by the approved bench profile.");
        }

        private void UpdateMotion(MozaDrivingInput source)
        {
            var config = Profile.motion;
            if (config?.IsApproved != true)
            { motionGate = "Verified X-DOF receiver, format, controller/profile and safety confirmations required"; return; }
            if (motion == null) { motionGate = "Motion adapter missing"; return; }
            if (motion.Running)
            {
                if (!ReceiverAvailable(config.receiverProcessName))
                {
                    motion.StopOutput();
                    motionGate = "Approved X-DOF receiver process disappeared";
                    Note("4DOF stopped: " + motionGate);
                }
                else motionGate = "Writing legacy map; reader acknowledgement unavailable";
                return;
            }
            if (motionAttempted) { motionGate = "Stopped for this driving session. " + motion.Status; return; }
            if (!ReceiverAvailable(config.receiverProcessName))
            { motionGate = "Waiting for approved X-DOF receiver in this Windows session"; return; }
            if (!ReadyAtRest(source))
            { motionGate = "Waiting for stationary N, centred wheel/stick and released pedals"; return; }
            var telemetry = motion.source;
            if (telemetry == null || !telemetry.Snapshot.IsFreshAt(TerraDrive.Motion.MotionClock.Now, telemetry.staleAfterSeconds))
            { motionGate = "Waiting for fresh vehicle telemetry"; return; }
            motion.hardwareOutputEnabled = motion.formatAndUnitsConfirmed = motion.profileAndSignsConfirmed =
                motion.dataLossResponseConfirmed = true;
            motion.confirmedXDofVersion = config.softwareVersion;
            motion.confirmedProfile = config.profile;
            motionAttempted = true;
            if (!motion.StartHardware()) motion.hardwareOutputEnabled = false;
            motionGate = motion.Status;
            Note("4DOF: " + motion.Status);
        }

        private bool ReceiverAvailable(string name)
        {
            double now = Time.unscaledTimeAsDouble;
            if (now < nextReceiverCheck) return receiverAvailable;
            nextReceiverCheck = now + .25;
            try
            {
                // Pin the original process. A replacement must wait until the next driving session.
                if (receiver != null) return receiverAvailable = !receiver.HasExited;
                using var player = System.Diagnostics.Process.GetCurrentProcess();
                foreach (var candidate in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    if (receiver == null && candidate.Id != player.Id && candidate.SessionId == player.SessionId &&
                        !candidate.HasExited) receiver = candidate;
                    else candidate.Dispose();
                }
                return receiverAvailable = receiver != null;
            }
            catch (Exception e)
            {
                Note("X-DOF process check failed: " + e.Message);
                ForgetReceiver();
                nextReceiverCheck = now + 1;
                return false;
            }
        }

        private void ForgetReceiver()
        {
            receiver?.Dispose();
            receiver = null;
            receiverAvailable = false;
            nextReceiverCheck = 0;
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
            var car = flow.vehicleStop?.vehicle;
            var received = car == null ? default : car.CurrentInput;
            var state = FormattableString.Invariant(
                $"{flow.State} · {source.Mode}/{source.Selected} · focus {Application.isFocused} · MOZA {source.DeviceState}, {source.SdkStatus} · {source.SteeringStatus} · raw signed counts (wheel/gas/brake) {source.SdkAxisCounts}, normalized {sample.Steering:F3}/{sample.Throttle:F3}/{sample.Brake:F3}, mapped {mapped.Steer:F3}/{mapped.Throttle:F3}/{mapped.Brake:F3} · gate: {source.CommandGate} · T.16000M {T16000MInput.IsConnected} {T16000MInput.DeviceName}, Y {T16000MInput.LongitudinalRaw:F3}, {shifter?.Status}, last: {shifter?.LastAttempt} · XR {flow.view.Status} · FFB {(armed ? "ARMED" : "off")} ({feedbackGate}) · 4DOF {(sending ? "SENDING " + motion.Packets : "off")} ({motionGate})");
            Note(state);
            if (car != null)
                Note(FormattableString.Invariant($"Vehicle: steering/gas/brake {received.Steer:F3}/{received.Throttle:F3}/{received.Brake:F3}, lock {flow.vehicleStop.input.ControlsLocked}, ignition {car.IgnitionState}, gear {car.Direction}, speed {car.SpeedKph:F2} km/h"));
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

        internal static void Note(string message) => Debug.Log("[Terra University] " + message);
    }
}
