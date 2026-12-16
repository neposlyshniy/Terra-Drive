using System;
using System.Collections;
using System.Collections.Generic;
using TerraDrive.Game;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace TerraDrive.VR
{
    /// <summary>
    /// One vehicle, two exclusive views. Windows Player probes the active OpenXR runtime at startup.
    /// The seat anchor carries vehicle motion; only TrackedPoseDriver owns the XR camera pose.
    /// </summary>
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class VehicleXRMode : MonoBehaviour
    {
        public enum ViewMode { Desktop, VirtualReality, HeadPreview }

        [Header("Startup")]
        public ViewMode startMode = ViewMode.Desktop;
        public bool startVRonAndroid = true;
        public bool showDesktopHelp = true;

        [Header("Existing vehicle references (scene overrides)")]
        public Camera desktopCamera;
        public MonoBehaviour desktopCameraFollow;
        public VehicleXRSeatAnchor seatAnchor;

        [Header("Separate seated XR rig")]
        public XROrigin origin;
        public Camera xrCamera;
        public TrackedPoseDriver headTracking;
        [Tooltip("Reserved for a future platform motion-compensation provider. Identity for now.")]
        public Transform motionCompensationSpace;
        public UniversalRenderPipelineAsset pcVRPipeline;
        public UniversalRenderPipelineAsset questPipeline;

        public ViewMode ActiveMode { get; private set; } = ViewMode.Desktop;
        public bool IsTransitioning { get; private set; }
        public bool StartupComplete { get; private set; }
        public ViewMode DesiredViewForTransfer => TrackingRecoveryRequired ||
            IsTransitioning && requestedMode == ViewMode.VirtualReality ? ViewMode.VirtualReality : ActiveMode;
        public string Status { get; private set; } = "Desktop";
        public bool IsCalibrated { get; private set; }
        public bool TrackingRecoveryRequired { get; private set; }
        public bool LiveTrackingAvailable => ActiveMode != ViewMode.VirtualReality || liveTracking;
        internal event Action RenderingModeChanging;
        internal event Action<bool> RenderProfileReady;
        private bool liveTracking;
        private float trackingMissingSince = -1f;
        private float retryTrackingAt;

        private AudioListener desktopListener, xrListener;
        private bool originalDesktopEnabled, originalFollowEnabled, originalListenerEnabled;
        private bool originalDesktopXRRendering;
        private UniversalAdditionalCameraData desktopData, xrData;
        private string originalTag;
        private XRManagerSettings manager;
        // The native OpenXR session belongs to the application, not to an individual
        // scene's camera rig. Only our own session may be adopted after a scene transfer.
        private static XRManagerSettings retainedManager;
        private static bool retainedSession;
        internal static int NativeInitializationCount { get; private set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSessionOwnership()
        { retainedManager = null; retainedSession = false; NativeInitializationCount = 0; }
        private bool ownsLoader, captured, quitting;
        private int previousQuality;
        private RenderPipelineAsset previousPipeline;
        private bool changedQuality;
        private readonly List<XRDisplaySubsystem> displays = new();
        private float previewYaw, previewPitch;
        private Coroutine transition;
        private ViewMode requestedMode;
        private GUIStyle helpStyle;

        private void Awake()
        {
            if (desktopCamera == null || origin == null || xrCamera == null || headTracking == null || seatAnchor == null)
            {
                Status = "XR rig references missing. Existing desktop view retained.";
                enabled = false;
                return;
            }
            desktopListener = desktopCamera.GetComponent<AudioListener>();
            xrListener = xrCamera.GetComponent<AudioListener>();
            originalDesktopEnabled = desktopCamera.enabled;
            originalFollowEnabled = desktopCameraFollow != null && desktopCameraFollow.enabled;
            originalListenerEnabled = desktopListener != null && desktopListener.enabled;
            desktopData = desktopCamera.GetUniversalAdditionalCameraData();
            xrData = xrCamera.GetUniversalAdditionalCameraData();
            originalDesktopXRRendering = desktopData.allowXRRendering;
            originalTag = desktopCamera.tag;
            captured = true;
            // Prevent Unity's automatic camera tracking: TPD is the single head-pose writer.
#pragma warning disable CS0618 // Unity 6 retains this switch to avoid duplicate legacy/TPD camera pose updates.
            XRDevice.DisableAutoXRCameraTracking(xrCamera, true);
#pragma warning restore CS0618
            desktopData.allowXRRendering = false;
            ShowDesktop("Desktop");
        }

        private IEnumerator Start()
        {
            // XR Management requires initialization after graphics and MonoBehaviour.Start.
            yield return null;
            var requested = startMode;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            requested = ViewMode.VirtualReality;
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            if (startVRonAndroid) requested = ViewMode.VirtualReality;
#endif
            foreach (var argument in System.Environment.GetCommandLineArgs())
            {
                if (argument == "-terra-vr") requested = ViewMode.VirtualReality;
                if (argument == "-terra-desktop") requested = ViewMode.Desktop;
                if (argument == "-terra-head-preview") requested = ViewMode.HeadPreview;
            }
            RequestMode(SceneTransfer.PreferredView ?? requested);
            while (IsTransitioning) yield return null;
            StartupComplete = true;
            Debug.Log("Terra Drive XR startup: " + Status, this);
        }

        private void Update()
        {
            MonitorTracking();
            var keyboard = Keyboard.current;
            if (keyboard != null && !IsTransitioning)
            {
                if (keyboard.f8Key.wasPressedThisFrame)
                    RequestMode(ActiveMode == ViewMode.VirtualReality ? ViewMode.Desktop : ViewMode.VirtualReality);
                if (keyboard.f9Key.wasPressedThisFrame)
                    RequestMode(ActiveMode == ViewMode.HeadPreview ? ViewMode.Desktop : ViewMode.HeadPreview);
                if (keyboard.f10Key.wasPressedThisFrame) RecenterSeatedView();
            }
            if (ActiveMode != ViewMode.HeadPreview) return;
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                previewYaw = Mathf.Clamp(previewYaw + delta.x * 0.12f, -150f, 150f);
                previewPitch = Mathf.Clamp(previewPitch - delta.y * 0.12f, -65f, 65f);
                SetPreviewPose(Vector3.zero, Quaternion.Euler(previewPitch, previewYaw, 0));
            }
        }

        private void MonitorTracking()
        {
            if (IsTransitioning) return;
            float now = Time.realtimeSinceStartup;
            if (ActiveMode == ViewMode.VirtualReality)
            {
                SubsystemManager.GetSubsystems(displays);
                bool displayRunning = displays.Exists(display => display.running);
                liveTracking = displayRunning && HasHeadPose();
                if (liveTracking)
                {
                    trackingMissingSince = -1f;
                    if (TrackingRecoveryRequired) Status = "OpenXR — трекинг восстановлен";
                    TrackingRecoveryRequired = false;
                    return;
                }
                if (trackingMissingSince < 0f) trackingMissingSince = now;
                if (now - trackingMissingSince < .25f) return;
                RequireTrackingRecovery();
                Status = "OpenXR — потерян трекинг";
                if (displayRunning && now - trackingMissingSince < 5f) return;
                FailXR("OpenXR — ожидание подключения шлема");
                retryTrackingAt = now + 2f;
            }
            if (TrackingRecoveryRequired && ActiveMode == ViewMode.Desktop && Application.isFocused && now >= retryTrackingAt)
            {
                retryTrackingAt = now + 5f;
                RequestMode(ViewMode.VirtualReality);
            }
        }

        internal void RequireTrackingRecovery()
        {
            if (TrackingRecoveryRequired) return;
            TrackingRecoveryRequired = true;
            retryTrackingAt = Time.realtimeSinceStartup + 5f;
        }

        public void RequestMode(ViewMode mode)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || IsTransitioning) return;
            if (TrackingRecoveryRequired && mode != ViewMode.VirtualReality) return;
            requestedMode = mode;
            transition = StartCoroutine(ChangeMode(mode));
        }

        private IEnumerator ChangeMode(ViewMode mode)
        {
            IsTransitioning = true;
            RenderingModeChanging?.Invoke();
            StopOwnedXR();
            RestorePipeline();
            ShowDesktop("Desktop");
            if (mode == ViewMode.HeadPreview)
            {
                PrepareRig(false);
                previewYaw = previewPitch = 0;
                SetPreviewPose(Vector3.zero, Quaternion.identity);
                ShowXRView(false);
                ActiveMode = mode;
                Status = "Предпросмотр положения головы";
            }
            else if (mode == ViewMode.VirtualReality)
            {
                if (!HasWindowsRuntime())
                    Status = "OpenXR runtime unavailable. Desktop retained.";
                else
                    yield return StartOpenXR();
            }
            if (ActiveMode != ViewMode.VirtualReality) RenderProfileReady?.Invoke(ActiveMode == ViewMode.HeadPreview);
            IsTransitioning = false;
            transition = null;
        }

        private IEnumerator StartOpenXR()
        {
            manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null) { Status = "OpenXR settings missing. Desktop retained."; yield break; }
            bool reuse = manager.activeLoader != null && retainedSession && retainedManager == manager;
            if (manager.activeLoader != null && !reuse)
            {
                Status = "Another XR lifecycle owner is active. Desktop retained.";
                yield break;
            }
            Status = "Starting OpenXR... Desktop remains available until tracking is ready.";
            SelectVRPipeline();
            RenderProfileReady?.Invoke(true);
            OpenXRRuntime.retryInitializationOnFormFactorErrors = false;
            ownsLoader = true;
            string failure = null;
            if (!reuse)
            {
                NativeInitializationCount++;
                var initialize = manager.InitializeLoader();
                while (true)
                {
                    bool more = false;
                    object current = null;
                    try { more = initialize.MoveNext(); if (more) current = initialize.Current; }
                    catch (Exception exception) { failure = exception.Message; }
                    if (failure != null || !more) break;
                    yield return current;
                }
            }
            if (failure != null || manager.activeLoader == null)
            {
                FailXR(failure == null ? "No available OpenXR headset/runtime" : "OpenXR initialization failed: " + failure);
                yield break;
            }
            retainedManager = manager;
            retainedSession = true;
            PrepareRig(true);
            try { if (!reuse) manager.StartSubsystems(); }
            catch (Exception exception) { failure = exception.Message; }
            if (failure != null) { FailXR("OpenXR startup failed: " + failure); yield break; }
            float deadline = Time.realtimeSinceStartup + 10f;
            // Rendering stays on the desktop camera until a real display and tracked head exist.
            while (Time.realtimeSinceStartup < deadline)
            {
                SubsystemManager.GetSubsystems(displays);
                if (displays.Exists(display => display.running) && HasHeadPose())
                {
                    yield return null; // let TPD consume its first full pose
                    CalibrateOrigin();
                    ShowXRView(true);
                    ActiveMode = ViewMode.VirtualReality;
                    liveTracking = true;
                    trackingMissingSince = -1f;
                    TrackingRecoveryRequired = false;
                    Status = "OpenXR";
                    Debug.Log($"Terra Drive OpenXR runtime: {OpenXRRuntime.name}, version {OpenXRRuntime.version}", this);
                    Debug.Log($"Terra Drive XR session: {(reuse ? "reused across scene transfer" : "initialized")}; native initializations {NativeInitializationCount}; graphics {SystemInfo.graphicsDeviceType}; URP scale {((QualitySettings.renderPipeline as UniversalRenderPipelineAsset)?.renderScale ?? 1f):F2}", this);
                    yield break;
                }
                yield return null;
            }
            FailXR("Headset display or head tracking unavailable");
        }

        private void PrepareRig(bool tracked)
        {
            seatAnchor.FollowSeat();
            origin.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            origin.CameraFloorOffsetObject.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            xrCamera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            headTracking.enabled = tracked;
            origin.enabled = tracked;
            origin.gameObject.SetActive(true);
            xrCamera.enabled = false;
            if (xrListener != null) xrListener.enabled = false;
            xrCamera.tag = "Untagged";
            xrData.allowXRRendering = tracked;
            IsCalibrated = false;
        }

        private void ShowXRView(bool stereo)
        {
            desktopCamera.enabled = false;
            if (desktopCameraFollow != null) desktopCameraFollow.enabled = false;
            if (desktopListener != null) desktopListener.enabled = false;
            desktopCamera.tag = "Untagged";
            xrCamera.tag = "MainCamera";
            xrCamera.enabled = true;
            if (xrListener != null) xrListener.enabled = true;
            // Neither FOV nor tracked transforms are modified in VR.
            if (!stereo) xrCamera.fieldOfView = desktopCamera.fieldOfView;
        }

        private void ShowDesktop(string message)
        {
            if (!captured) return;
            // Scene unloading can destroy either camera before this owner is disabled.
            if (xrCamera != null)
            {
                xrCamera.enabled = false;
                xrCamera.tag = "Untagged";
            }
            if (xrListener != null) xrListener.enabled = false;
            if (headTracking != null) headTracking.enabled = false;
            if (origin != null)
            {
                origin.enabled = false;
                origin.gameObject.SetActive(false);
            }
            if (desktopCamera != null)
            {
                desktopCamera.tag = originalTag;
                desktopCamera.enabled = originalDesktopEnabled;
            }
            if (desktopListener != null) desktopListener.enabled = originalListenerEnabled;
            if (desktopCameraFollow != null) desktopCameraFollow.enabled = originalFollowEnabled;
            ActiveMode = ViewMode.Desktop;
            IsCalibrated = false;
            Status = message;
        }

        private bool HasHeadPose()
        {
            var state = headTracking.trackingStateInput.action;
            return state != null && state.enabled && (state.ReadValue<int>() & 3) == 3;
        }

        private void CalibrateOrigin()
        {
            // Cancel only the initial seated position and yaw, retaining pitch/roll and future head motion.
            var rawPosition = origin.transform.InverseTransformPoint(xrCamera.transform.position);
            var rawRotation = Quaternion.Inverse(origin.transform.rotation) * xrCamera.transform.rotation;
            Vector3 forward = rawRotation * Vector3.forward;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            Quaternion alignment = Quaternion.Euler(0, -yaw, 0);
            origin.transform.localRotation = alignment;
            origin.transform.localPosition = -(alignment * rawPosition);
            IsCalibrated = true;
        }

        public void RecenterSeatedView()
        {
            if (ActiveMode == ViewMode.HeadPreview)
            {
                previewYaw = previewPitch = 0;
                SetPreviewPose(Vector3.zero, Quaternion.identity);
                return;
            }
            if (ActiveMode != ViewMode.VirtualReality || !HasHeadPose()) return;
            var vehicleBody = seatAnchor.seat != null ? seatAnchor.seat.GetComponentInParent<Rigidbody>() : null;
            if (vehicleBody != null && vehicleBody.linearVelocity.sqrMagnitude > 0.25f)
            { Status = "Для центрирования взгляда остановите багги."; return; }
            CalibrateOrigin();
            Status = "OpenXR — seated view centered";
        }

        /// <summary>Desktop-only cockpit/pose check, not a simulated OpenXR display.</summary>
        public void SetPreviewPose(Vector3 position, Quaternion rotation)
        {
            if (headTracking.enabled) return;
            xrCamera.transform.SetLocalPositionAndRotation(Vector3.ClampMagnitude(position, 0.35f), rotation);
        }

        private void SelectVRPipeline()
        {
            previousQuality = QualitySettings.GetQualityLevel();
            previousPipeline = QualitySettings.renderPipeline;
#if UNITY_ANDROID && !UNITY_EDITOR
            const string qualityName = "Quest3 VR";
            var pipeline = questPipeline;
#else
            const string qualityName = "PCVR";
            var pipeline = pcVRPipeline;
#endif
            int index = Array.IndexOf(QualitySettings.names, qualityName);
            if (index >= 0) QualitySettings.SetQualityLevel(index, true);
            if (pipeline != null) QualitySettings.renderPipeline = pipeline;
            changedQuality = true;
        }

        private void RestorePipeline()
        {
            if (!changedQuality) return;
            QualitySettings.SetQualityLevel(previousQuality, true);
            QualitySettings.renderPipeline = previousPipeline;
            changedQuality = false;
        }

        private void FailXR(string message)
        {
            RenderingModeChanging?.Invoke();
            StopOwnedXR();
            RestorePipeline();
            ShowDesktop(message + ". Desktop retained.");
            if (!IsTransitioning) RenderProfileReady?.Invoke(false);
            Debug.Log("Terra Drive: " + Status, this);
        }

        private void StopOwnedXR()
        {
            if (!ownsLoader || manager == null) return;
            // Failed InitializeLoader leaves isInitializationComplete false. It must not be deinitialized.
            // DeinitializeLoader already stops subsystems; do not stop the native session twice.
            if (manager.isInitializationComplete) manager.DeinitializeLoader();
            if (retainedManager == manager) { retainedManager = null; retainedSession = false; }
            ownsLoader = false;
        }

        private static bool HasWindowsRuntime()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            // Skip native initialization entirely on PCs without an OpenXR runtime.
            string overridePath = System.Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (!string.IsNullOrEmpty(overridePath)) return System.IO.File.Exists(overridePath);
            try
            {
                return WindowsOpenXRRuntime.IsConfigured();
            }
            catch (Exception) { return false; }
#else
            return true;
#endif
        }

        private void OnGUI()
        {
            if (!showDesktopHelp || ActiveMode == ViewMode.VirtualReality) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            return; // Desktop IMGUI is not a stereo/world-space VR interface.
#else
            helpStyle ??= new GUIStyle(GUI.skin.box) { wordWrap = true, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(12, 12, Mathf.Min(Screen.width - 24, 680), 44),
                "Terra Drive | " + Status, helpStyle);
#endif
        }

        private void OnApplicationQuit() { quitting = true; Shutdown(); }
        private void OnDisable() { if (captured && !quitting) Shutdown(); }

        private void Shutdown()
        {
            if (transition != null) StopCoroutine(transition);
            transition = null;
            IsTransitioning = false;
            RenderingModeChanging?.Invoke();
            bool transfer = !quitting && SceneTransfer.Busy &&
                SceneTransfer.PreferredView == ViewMode.VirtualReality && ownsLoader &&
                manager != null && manager.activeLoader != null && retainedManager == manager;
            if (transfer)
            {
                // The old rig is destroyed normally. The new scene binds its own tracked
                // camera without destroying/recreating the runtime, swapchains and session.
                ownsLoader = false;
                Debug.Log("Terra Drive XR session retained for scene transfer", this);
            }
            else StopOwnedXR();
            RestorePipeline();
            ShowDesktop("Desktop");
            if (desktopData != null) desktopData.allowXRRendering = originalDesktopXRRendering;
        }
    }
}
