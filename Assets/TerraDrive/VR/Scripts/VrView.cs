using System;
using System.Collections;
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
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class VrView : MonoBehaviour
    {
        public enum ViewMode
        {
            Desktop,
            VirtualReality,
            HeadPreview
        }

        public Camera desktopCamera;
        public MonoBehaviour desktopCameraFollow;
        public SeatAnchor seatAnchor;
        public XROrigin origin;
        public Camera xrCamera;
        public TrackedPoseDriver headTracking;
        public UniversalRenderPipelineAsset pcVRPipeline;
        public UniversalRenderPipelineAsset questPipeline;
        public ViewMode ActiveMode { get; private set; } = ViewMode.Desktop;
        public bool IsTransitioning { get; private set; }
        public bool StartupComplete { get; private set; }
        public ViewMode DesiredViewForTransfer => ActiveMode;
        public string Status { get; private set; } = "Монитор";
        public bool IsCalibrated { get; private set; }
        public bool TrackingRecoveryRequired { get; private set; }
        public bool LiveTrackingAvailable => ActiveMode != ViewMode.VirtualReality || liveTracking;

        internal event Action RenderingModeChanging;
        internal event Action<bool> RenderProfileReady;
        private bool liveTracking;
        private float trackingMissingSince = -1f;
        private XRDisplaySubsystem display;
        private AudioListener desktopListener, xrListener;
        private bool originalDesktopEnabled, originalFollowEnabled, originalListenerEnabled;
        private bool originalDesktopXRRendering;
        private UniversalAdditionalCameraData desktopData, xrData;
        private string originalTag;
        private XRManagerSettings manager;
        private static XRManagerSettings retainedManager;
        private static bool retainedSession;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSessionOwnership()
        {
            retainedManager = null;
            retainedSession = false;
        }

        private bool ownsLoader, captured, quitting;
        private int previousQuality;
        private RenderPipelineAsset previousPipeline;
        private bool changedQuality;
        private readonly VRFrameStats frameStats = new();
        internal string PerformanceSummary => frameStats.Summary;

        private float previewYaw, previewPitch;
        private void Awake()
        {
            if (desktopCamera == null || origin == null || xrCamera == null || headTracking == null || seatAnchor == null)
            {
                Status = "Не задана камера или точка посадки";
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
#pragma warning disable CS0618

            XRDevice.DisableAutoXRCameraTracking(xrCamera, true);
#pragma warning restore CS0618
            desktopData.allowXRRendering = false;
            ShowDesktop("Монитор");
        }

        private IEnumerator Start()
        {
            yield return null;
            var requested = ViewMode.Desktop;
            if (Array.IndexOf(System.Environment.GetCommandLineArgs(), "-terra-vr") >= 0)
            {
                requested = ViewMode.VirtualReality;
            }
            RequestMode(SceneTransfer.PreferredView ?? requested);
            while (IsTransitioning)
            {
                yield return null;
            }
            StartupComplete = true;
        }

        private void Update()
        {
            MonitorTracking();
            var keyboard = Keyboard.current;
            if (keyboard != null && StartupComplete && !IsTransitioning && !SceneTransfer.Busy)
            {
                if (keyboard.f10Key.wasPressedThisFrame)
                {
                    RecenterSeatedView();
                }
            }
            if (ActiveMode != ViewMode.HeadPreview)
            {
                return;
            }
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
            if (IsTransitioning || ActiveMode != ViewMode.VirtualReality)
            {
                return;
            }

            bool running = display != null && display.running;
            if (running)
            {
                frameStats.Tick(display);
            }
            liveTracking = running && display.GetRenderPassCount() > 0 && HasHeadPose();
            if (liveTracking)
            {
                trackingMissingSince = -1f;
                if (TrackingRecoveryRequired)
                {
                    Status = "Шлем подключён";
                }
                TrackingRecoveryRequired = false;
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (trackingMissingSince < 0f)
            {
                trackingMissingSince = now;
            }

            float missing = now - trackingMissingSince;
            if (missing < .25f)
            {
                return;
            }
            TrackingRecoveryRequired = true;
            Status = "Потерян трекинг шлема";
            if (!running || missing > 5f)
            {
                FailXR("Шлем отключён. Повторите подключение.");
            }
        }

        internal void SetTrackingRecovery(bool value)
        {
            TrackingRecoveryRequired = value;
        }

        public void RequestMode(ViewMode mode)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || IsTransitioning)
            {
                return;
            }
            if (StartupComplete && SceneTransfer.Busy)
            {
                return;
            }
            TrackingRecoveryRequired = false;
            StartCoroutine(ChangeMode(mode));
        }

        private IEnumerator ChangeMode(ViewMode mode)
        {
            IsTransitioning = true;
            RenderingModeChanging?.Invoke();
            StopOwnedXR();
            RestorePipeline();
            ShowDesktop("Монитор");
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
                {
                    Status = "Запустите Quest Link или SteamVR и включите OpenXR.";
                }
                else
                {
                    yield return StartOpenXR();
                }
            }
            if (ActiveMode != ViewMode.VirtualReality)
            {
                RenderProfileReady?.Invoke(ActiveMode == ViewMode.HeadPreview);
            }
            IsTransitioning = false;
        }

        private IEnumerator StartOpenXR()
        {
            manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null)
            {
                Status = "В проекте отсутствуют настройки OpenXR.";
                yield break;
            }

            bool reuse = manager.activeLoader != null && retainedSession && retainedManager == manager;
            if (manager.activeLoader != null && !reuse)
            {
                Status = "OpenXR уже запущен другим загрузчиком.";
                yield break;
            }
            Status = "Идёт подключение к шлему…";
            SelectVRPipeline();
            RenderProfileReady?.Invoke(true);
            OpenXRRuntime.retryInitializationOnFormFactorErrors = false;
            ownsLoader = true;
            if (!reuse)
            {
                if (!StartDisplay())
                {
                    FailXR("Шлем не найден. Проверьте Link и OpenXR.");
                    yield break;
                }
            }
            retainedManager = manager;
            retainedSession = true;
            PrepareRig(true);
            display = manager.activeLoader.GetLoadedSubsystem<XRDisplaySubsystem>();
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (display != null && display.running && HasHeadPose())
                {
                    if (!xrCamera.enabled)
                    {
                        CalibrateOrigin();
                        ShowXRView(true);
                        yield return null;
                        continue;
                    }
                    if (display.GetRenderPassCount() == 0)
                    {
                        yield return null;
                        continue;
                    }
                    CalibrateOrigin();
                    ActiveMode = ViewMode.VirtualReality;
                    liveTracking = true;
                    trackingMissingSince = -1f;
                    TrackingRecoveryRequired = false;
                    Status = "Шлем подключён";
                    yield break;
                }

                yield return null;
            }
            FailXR("Нет трекинга. Наденьте шлем и повторите подключение.");
        }

        private bool StartDisplay()
        {
            try
            {
                manager.InitializeLoaderSync();
                if (manager.activeLoader == null)
                {
                    return false;
                }
                manager.StartSubsystems();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception.Message);
                return false;
            }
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
            if (xrListener != null)
            {
                xrListener.enabled = false;
            }

            xrCamera.tag = "Untagged";
            xrData.allowXRRendering = tracked;
            IsCalibrated = false;
        }

        private void ShowXRView(bool stereo)
        {
            desktopCamera.enabled = false;
            if (desktopCameraFollow != null)
            {
                desktopCameraFollow.enabled = false;
            }
            if (desktopListener != null)
            {
                desktopListener.enabled = false;
            }

            desktopCamera.tag = "Untagged";
            xrCamera.tag = "MainCamera";
            xrCamera.enabled = true;
            if (xrListener != null)
            {
                xrListener.enabled = true;
            }
            if (!stereo)
            {
                xrCamera.fieldOfView = desktopCamera.fieldOfView;
            }
        }

        private void ShowDesktop(string message)
        {
            if (!captured)
            {
                return;
            }
            if (xrCamera != null)
            {
                xrCamera.enabled = false;
                xrCamera.tag = "Untagged";
            }
            if (xrListener != null)
            {
                xrListener.enabled = false;
            }
            if (headTracking != null)
            {
                headTracking.enabled = false;
            }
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
            if (desktopListener != null)
            {
                desktopListener.enabled = originalListenerEnabled;
            }
            if (desktopCameraFollow != null)
            {
                desktopCameraFollow.enabled = originalFollowEnabled;
            }
            ActiveMode = ViewMode.Desktop;
            frameStats.Reset();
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
            var rawPosition = origin.transform.InverseTransformPoint(xrCamera.transform.position);
            var rawRotation = Quaternion.Inverse(origin.transform.rotation) * xrCamera.transform.rotation;
            Vector3 forward = rawRotation * Vector3.forward;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            Quaternion alignment = Quaternion.Euler(0, -yaw, 0);
            origin.transform.localRotation = alignment;
            origin.transform.localPosition = -(alignment * rawPosition);
            lastHead = xrCamera.transform.localPosition;
            pendingFrames = 0;
            IsCalibrated = true;
        }

        private Vector3 lastHead, pendingHead;
        private int pendingFrames;

        private void OnEnable() => Application.onBeforeRender += GuardHeadPosition;

        // Sample after the pose driver. Compare tracking-space positions, never vehicle movement.
        [BeforeRenderOrder(10000)]
        private void GuardHeadPosition()
        {
            if (ActiveMode != ViewMode.VirtualReality || !IsCalibrated || IsTransitioning || !xrCamera) return;
            FilterHeadPosition(xrCamera.transform, origin.transform, HasHeadPose());
        }

        private void FilterHeadPosition(Transform head, Transform rig, bool tracked)
        {
            var position = head.localPosition;
            if (!tracked || !float.IsFinite(position.sqrMagnitude))
            {
                pendingFrames = 0;
                head.localPosition = lastHead;
                return;
            }
            if ((position - lastHead).sqrMagnitude <= .25f * .25f)
            {
                pendingFrames = 0;
                lastHead = position;
                return;
            }

            // Reject isolated spikes. If the runtime changed its tracking origin, compensate
            // the translation once without overriding head rotation or the saved seat offset.
            if ((position - pendingHead).sqrMagnitude > .08f * .08f) pendingFrames = 0;
            pendingHead = position;
            if (++pendingFrames < 4)
            {
                head.localPosition = lastHead;
                return;
            }
            rig.position += head.parent.TransformVector(lastHead - position);
            lastHead = position;
            pendingFrames = 0;
            Debug.Log("Terra Drive VR: compensated tracking position discontinuity");
        }

        public void RecenterSeatedView()
        {
            if (ActiveMode == ViewMode.HeadPreview)
            {
                previewYaw = previewPitch = 0;
                SetPreviewPose(Vector3.zero, Quaternion.identity);
                return;
            }
            if (ActiveMode != ViewMode.VirtualReality || !HasHeadPose())
            {
                return;
            }
            var vehicleBody = seatAnchor.seat != null ? seatAnchor.seat.GetComponentInParent<Rigidbody>() : null;
            if (vehicleBody != null && vehicleBody.linearVelocity.sqrMagnitude > 0.25f)
            {
                Status = "Для центрирования взгляда остановите багги.";
                return;
            }
            CalibrateOrigin();
            Status = "Взгляд отцентрирован";
        }

        public void SetPreviewPose(Vector3 position, Quaternion rotation)
        {
            if (headTracking.enabled)
            {
                return;
            }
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
            if (index >= 0)
            {
                QualitySettings.SetQualityLevel(index, true);
            }
            if (pipeline != null)
            {
                QualitySettings.renderPipeline = pipeline;
            }
            changedQuality = true;
        }

        private void RestorePipeline()
        {
            if (!changedQuality)
            {
                return;
            }
            QualitySettings.SetQualityLevel(previousQuality, true);
            QualitySettings.renderPipeline = previousPipeline;
            changedQuality = false;
        }

        private void FailXR(string message)
        {
            RenderingModeChanging?.Invoke();
            StopOwnedXR();
            RestorePipeline();
            ShowDesktop(message);
            if (!IsTransitioning)
            {
                RenderProfileReady?.Invoke(false);
            }
        }

        private void StopOwnedXR()
        {
            if (!ownsLoader || manager == null)
            {
                return;
            }
            if (manager.isInitializationComplete)
            {
                manager.DeinitializeLoader();
            }
            if (retainedManager == manager)
            {
                retainedManager = null;
                retainedSession = false;
            }
            ownsLoader = false;
        }

        private static bool HasWindowsRuntime()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            string overridePath = System.Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (!string.IsNullOrEmpty(overridePath))
            {
                return System.IO.File.Exists(overridePath);
            }

            try
            {
                return OpenXRCheck.IsConfigured();
            }
            catch (Exception)
            {
                return false;
            }
#else
            return true;
#endif
        }

        private void OnApplicationQuit()
        {
            quitting = true;
            Shutdown();
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= GuardHeadPosition;
            if (captured && !quitting)
            {
                Shutdown();
            }
        }

        private void Shutdown()
        {
            StopAllCoroutines();
            IsTransitioning = false;
            RenderingModeChanging?.Invoke();
            bool transfer = !quitting && SceneTransfer.Busy && SceneTransfer.PreferredView == ViewMode.VirtualReality &&
                ownsLoader && manager != null && manager.activeLoader != null && retainedManager == manager;
            if (transfer)
            {
                ownsLoader = false;
            }
            else
            {
                StopOwnedXR();
            }
            RestorePipeline();
            ShowDesktop("Монитор");
            if (desktopData != null)
            {
                desktopData.allowXRRendering = originalDesktopXRRendering;
            }
        }
    }
}
