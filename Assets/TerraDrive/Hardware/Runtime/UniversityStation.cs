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
    // The ordinary Windows executable owns diagnostics and the approved platform output. FFB is disabled.
    [DefaultExecutionOrder(500)]
    public sealed class UniversityStation : MonoBehaviour
    {
        internal static UniversityStationProfile Profile { get; private set; }
        internal static bool UsesFileCalibration { get; private set; }
        internal static UniversityStation Active { get; private set; }
        internal static StationApprovalStore ApprovalStore { get; private set; }
        internal static bool SetupMode { get; private set; }
        bool setupDismissed;
        double nextSetupOffer;
        internal void BeginSetup() { SetupMode = true; feedback?.Disarm(); motion?.StopOutput(); }
        internal void EndSetup()
        {
            feedback?.Disarm(); motion?.StopOutput(); SetupMode = false; setupDismissed = true;
            feedbackAttempted = motionAttempted = false;
        }
        internal GameFlow Flow => flow;
        internal MozaForceFeedback Feedback => feedback;
        internal XDOFTelemetryAdapter Motion => motion;
        internal bool CanStartTrial => stationAuthorized && !operatorStopped && flow != null && flow.DrivingOutputsAllowed &&
            flow.menuInput.source.PhysicalControlsReady && ReadyAtRest(flow.menuInput.source) && Application.isFocused;
        internal bool SafeTrialContext => stationAuthorized && !operatorStopped && flow != null && flow.DrivingOutputsAllowed &&
            flow.menuInput.source.PhysicalControlsReady && Application.isFocused && flow.vehicleStop.vehicle.SpeedKph <= 3f;
        internal string ReceiverFingerprint { get; private set; }
        internal bool TrialReceiverAvailable => Profile?.motion != null && ReceiverAvailable(Profile.motion.receiverProcessName) &&
            !string.IsNullOrWhiteSpace(ReceiverFingerprint);
        internal void SaveDraft()
        {
            ApprovalStore.SaveConfiguration();
            stationAuthorized = stationLease != null && ApprovalStore.Error == null;
        }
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
            Active = null; ApprovalStore = null; SetupMode = false;
            UsesFileCalibration = false;
            stationAuthorized = explicitlyRequiresVr = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartForPlayer()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            explicitlyRequiresVr = Array.IndexOf(System.Environment.GetCommandLineArgs(), "-terra-vr") >= 0;
            SetupMode = Array.IndexOf(System.Environment.GetCommandLineArgs(), "-terra-hardware-setup") >= 0;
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
                ApprovalStore = new StationApprovalStore(path, Path.Combine(Application.persistentDataPath, "Hardware", "Approvals-v2.json"), SystemInfo.deviceUniqueIdentifier);
                ApprovalStore.Load(); Profile = ApprovalStore.Configuration;
                stationAuthorized = ApprovalStore.Error == null;
                Note("Automatic local approval receipts. Setup mode: " + SetupMode + ". " + (ApprovalStore.Error ?? "Unverified outputs remain locked."));
                Note("Operator receipts: " + ApprovalStore.ReceiptPath);
            }
            catch (Exception e)
            {
                Note("Using built-in input defaults. FFB and 4DOF locked. Bench profile: " + e.Message);
                Profile = null;
                ApprovalStore = null;
            }
            var root = new GameObject("University station");
            DontDestroyOnLoad(root);
            Active = root.AddComponent<UniversityStation>();
            if (SetupMode && ApprovalStore != null) root.AddComponent<HardwareCommissioning>();
            var scenes = new string[SceneManager.sceneCountInBuildSettings];
            for (int i = 0; i < scenes.Length; i++) scenes[i] = SceneUtility.GetScenePathByBuildIndex(i);
            Note("OFF at launch. Packaged scenes: " + string.Join(", ", scenes));
            Note("Automatic hardware diagnostics. Player log: " + Application.consoleLogPath);
            Note(ForceFeedbackPolicy.Reason);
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
            if (Active == this) Active = null;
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
            if (!SetupMode && !setupDismissed && flow.mainMenu && Profile != null && ApprovalStore != null && Time.unscaledTimeAsDouble >= nextSetupOffer)
            {
                nextSetupOffer = Time.unscaledTimeAsDouble + 1;
                bool receiverReady = ReceiverAvailable(Profile.motion.receiverProcessName);
                if (!ApprovalStore.Approved(true, ReceiverFingerprint) && (source.WheelAvailable || receiverReady))
                {
                    var setup = GetComponent<HardwareCommissioning>() ?? gameObject.AddComponent<HardwareCommissioning>();
                    setup.ShowOffer();
                }
            }

            var keys = Keyboard.current;
            if (keys != null && Application.isFocused && keys.f12Key.wasPressedThisFrame &&
                (keys.leftCtrlKey.isPressed || keys.rightCtrlKey.isPressed) &&
                (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed))
            {
                operatorStopped = true;
                Note("Operator disarmed both outputs for this launch.");
            }

            if (SetupMode) { feedbackGate = motionGate = "Explicit hold-to-run operator setup; automatic outputs disabled"; return; }

            bool driving = flow.State == GameFlow.FlowState.Driving;
            if (driving && !wasDriving)
            {
                feedbackAttempted = motionAttempted = false;
                ForgetReceiver();
            }
            wasDriving = driving;
            string gate = operatorStopped ? "Operator stop latched for this launch"
                : !stationAuthorized || Profile == null ? "Hardware configuration unavailable or invalid"
                : !driving ? "No active driving session"
                : !Application.isFocused ? "Player window is unfocused"
                : explicitlyRequiresVr && flow.view.ActiveMode != TerraDrive.VR.VehicleXRMode.ViewMode.VirtualReality
                    ? "The explicit VR launch requires a live headset"
                : !flow.DrivingOutputsAllowed ? "Vehicle/scene locked or XR transitioning/tracking unavailable"
                : !source.PhysicalControlsReady ? "Fresh physical MOZA and Thrustmaster controls required"
                : null;
            if (gate != null)
            {
                motionGate = gate;
                feedbackGate = ForceFeedbackPolicy.GameOutputEnabled ? gate : ForceFeedbackPolicy.Reason;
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
                Mathf.Abs(source.backend == MozaBackend.InputSystem ? TerraDrive.Input.UsbHardware.Longitudinal : T16000MInput.LongitudinalRaw) <= controls.axisCenter &&
                DrivingInputSelector.Released(source.calibration.Map(source.Raw));
        }

        private void UpdateFeedback(MozaDrivingInput source)
        {
            if (!ForceFeedbackPolicy.GameOutputEnabled)
            { feedback?.Disarm(); feedbackGate = ForceFeedbackPolicy.Reason; return; }
            var config = Profile.forceFeedback;
            config.operatorApproved = ApprovalStore?.Approved(false) == true;
            if (config?.IsApproved != true) { feedbackGate = "Run Hardware Setup once: verified local FFB receipt required"; return; }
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
            bool available = ReceiverAvailable(config.receiverProcessName);
            bool approved = available && ApprovalStore?.Approved(true, ReceiverFingerprint) == true;
            config.operatorApproved = config.channelOrderUnitsAndSignsConfirmed = config.controllerLimitsConfirmed =
                config.dataLossAndNeutralConfirmed = config.emergencyStopConfirmed = approved;
            if (config?.IsApproved != true)
            {
                if (motion != null && motion.Running) motion.StopOutput();
                motionGate = "Waiting for X-DOF and verified local profile receipt; use Hardware Setup for first approval"; return;
            }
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
            motion.outputChannels = config.channels;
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
                var candidates = FindReceivers(name);
                if (candidates.Length != 1)
                {
                    foreach (var candidate in candidates) candidate.Dispose();
                    return receiverAvailable = false;
                }
                receiver = candidates[0];
                ReceiverFingerprint = StationApprovalStore.HashFile(receiver.MainModule.FileName);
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
            ReceiverFingerprint = null;
            nextReceiverCheck = 0;
        }

        internal static System.Diagnostics.Process[] FindReceivers(string preferred)
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            var found = new System.Collections.Generic.List<System.Diagnostics.Process>();
            foreach (var process in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    bool match = string.IsNullOrWhiteSpace(preferred)
                        ? process.ProcessName.IndexOf("xdof", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          process.ProcessName.IndexOf("x-dof", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          process.MainWindowTitle.IndexOf("X-DOF", StringComparison.OrdinalIgnoreCase) >= 0
                        : string.Equals(process.ProcessName, preferred, StringComparison.OrdinalIgnoreCase);
                    if (match && process.Id != self.Id && process.SessionId == self.SessionId && !process.HasExited)
                    { found.Add(process); continue; }
                }
                catch { }
                process.Dispose();
            }
            return found.ToArray();
        }

        internal bool PrepareReceiver()
        {
            if (Profile?.motion == null) return false;
            if (!ReceiverAvailable(Profile.motion.receiverProcessName)) return false;
            if (string.IsNullOrWhiteSpace(Profile.motion.receiverProcessName)) Profile.motion.receiverProcessName = receiver.ProcessName;
            if (string.IsNullOrWhiteSpace(Profile.motion.softwareVersion))
                Profile.motion.softwareVersion = receiver.MainModule.FileVersionInfo.FileVersion;
            return true;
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
            bool usb = source.backend == MozaBackend.InputSystem;
            string stickName = usb ? TerraDrive.Input.UsbHardware.Axes?.direction.control?.path ?? "not calibrated" : T16000MInput.DeviceName;
            float stickAxis = usb ? TerraDrive.Input.UsbHardware.Longitudinal : T16000MInput.LongitudinalRaw;
            var state = FormattableString.Invariant(
                $"{flow.State} · {source.Mode}/{source.Selected} · focus {Application.isFocused} · MOZA {source.DeviceState}, {source.SdkStatus} · {source.SteeringStatus} · input {source.SdkAxisCounts}, normalized {sample.Steering:F3}/{sample.Throttle:F3}/{sample.Brake:F3}, mapped {mapped.Steer:F3}/{mapped.Throttle:F3}/{mapped.Brake:F3} · gate: {source.CommandGate} · T.16000M {source.JoystickAvailable} {stickName}, axis {stickAxis:F3}, {shifter?.Status}, last: {shifter?.LastAttempt} · XR {flow.view.Status} · FFB {(armed ? "ARMED" : "off")} ({feedbackGate}) · 4DOF {(sending ? "SENDING " + motion.Packets : "off")} ({motionGate})");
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
