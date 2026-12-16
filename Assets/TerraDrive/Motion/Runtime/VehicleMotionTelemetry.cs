using UnityEngine;

namespace TerraDrive.Motion
{
    /// <summary>One read-only vehicle source, one in-memory snapshot. No transport exists in this assembly.</summary>
    [DefaultExecutionOrder(500)]
    [DisallowMultipleComponent]
    public sealed class VehicleMotionTelemetry : MonoBehaviour
    {
        public Rigidbody body;
        public MotionPreviewMode mode = MotionPreviewMode.MemoryOnly;
        public MotionProcessingSettings processing = new();
        [Tooltip("Realtime freshness timeout for DEVELOPMENT diagnostics, not a platform watchdog.")]
        [Min(0.02f)] public float staleAfterSeconds = 0.25f;

        public static VehicleMotionTelemetry ActiveSource { get; private set; }
        public MotionPreviewState State { get { RefreshAvailability(); return state; } }
        public string Error { get { RefreshAvailability(); return error; } }
        public MotionFrame Snapshot { get { RefreshAvailability(); return frame; } }
        public double AgeSeconds => sampleEver ? System.Math.Max(0, MotionClock.Now - lastSampleAt) : double.PositiveInfinity;
        public bool HardwareOutputAvailable => false;

        private MotionPreviewState state = MotionPreviewState.Stopped;
        private string error;
        private MotionFrame frame;
        private readonly MotionSignalProcessor processor = new();
        private Rigidbody sampledBody;
        private Vector3 previousVelocity, previousPosition;
        private bool gameSuspended, focusLost;
        private bool haveVelocity, appPaused, editorPaused, faulted, duplicateRejected, previewRequested, sampleEver;
        private double lastSampleAt;
        private long sequence;
        private MotionPreviewMode observedMode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOwnership() => ActiveSource = null;

        private void OnEnable() => RestartPreview();
        private void OnDisable() => StopPreview();
        private void OnDestroy() { if (ActiveSource == this) ActiveSource = null; }
        private void OnApplicationQuit() => StopPreview();
        private void OnApplicationFocus(bool focused)
        { focusLost = !focused; if (!focused) Invalidate(MotionPreviewState.Paused, null); }
        public void SetGameSuspended(bool suspended)
        {
            if (gameSuspended == suspended) return;
            gameSuspended = suspended;
            Invalidate(suspended ? MotionPreviewState.Paused : MotionPreviewState.WarmingUp, null);
        }
        private void OnApplicationPause(bool paused)
        { appPaused = paused; if (paused) Invalidate(MotionPreviewState.Paused, null); }

        public void RestartPreview()
        {
            if (!Application.isPlaying) return;
            if (ActiveSource == this) ActiveSource = null;
            frame = default; processor.Reset(); haveVelocity = false; sampledBody = null;
            faulted = duplicateRejected = sampleEver = false; sequence = 0; observedMode = mode; previewRequested = true;
            state = MotionPreviewState.WarmingUp; error = null;
            RefreshAvailability();
        }

        public void StopPreview()
        {
            previewRequested = false;
            if (ActiveSource == this) ActiveSource = null;
            Invalidate(MotionPreviewState.Stopped, null);
        }

#if UNITY_EDITOR
        public void NotifyEditorPaused(bool paused)
        { editorPaused = paused; if (paused) Invalidate(MotionPreviewState.Paused, null); }
#endif

        private void Update() => RefreshAvailability();

        private void FixedUpdate()
        {
            RefreshAvailability();
            if (state != MotionPreviewState.WarmingUp && state != MotionPreviewState.Fresh && state != MotionPreviewState.Stale) return;
            if (ActiveSource != this || body == null) return;
            if (sampledBody != body)
            { sampledBody = body; haveVelocity = false; processor.Reset(); frame = default; }
            Vector3 velocity = body.linearVelocity;
            if (!MotionKinematics.Finite(velocity)) { Fault("Rigidbody linearVelocity is not finite."); return; }
            // Recovery/teleport must not turn a discontinuity into a platform impulse.
            if (haveVelocity && (body.position - previousPosition).sqrMagnitude >
                Mathf.Pow(Mathf.Max(3f, previousVelocity.magnitude * Time.fixedDeltaTime * 4f), 2))
            { haveVelocity = false; processor.Reset(); frame = default; }
            previousPosition = body.position;
            if (!haveVelocity)
            {
                previousVelocity = velocity; haveVelocity = true;
                state = MotionPreviewState.WarmingUp; return;
            }
            if (!MotionKinematics.TryCalculate(body.rotation, velocity, previousVelocity, body.angularVelocity,
                Time.fixedDeltaTime, out var raw, out var calculationError))
            { Fault(calculationError); return; }
            previousVelocity = velocity;
            if (!processor.TryProcessReference(raw, Time.fixedDeltaTime, out var filtered, out var processingError))
            { Fault(processingError); return; }
            frame = new MotionFrame(raw, filtered, ++sequence, MotionClock.Now, 0);
            lastSampleAt = frame.Timestamp; sampleEver = true;
            state = MotionPreviewState.Fresh; error = null;
        }

        private void RefreshAvailability()
        {
            if (observedMode != mode) { RestartPreview(); return; }
            if (!Application.isPlaying || !isActiveAndEnabled || mode == MotionPreviewMode.Off || !previewRequested)
            { StopPreview(); return; }
            if (faulted || duplicateRejected) return;
            if (!MotionChannels.Finite(staleAfterSeconds) || staleAfterSeconds < 0.02f)
            { Fault("Invalid realtime freshness timeout (minimum 0.02 s)."); return; }
            if (body == null)
            {
                if (ActiveSource == this) ActiveSource = null;
                Invalidate(MotionPreviewState.MissingBody, "Rigidbody is missing. Assign the existing buggy Rigidbody."); return;
            }
            if (ActiveSource != null && ActiveSource != this)
            {
                duplicateRejected = true;
                Invalidate(MotionPreviewState.DuplicateSource, "Another source owns telemetry: " + ActiveSource.name + ". Restart explicitly after resolving duplicates."); return;
            }
            ActiveSource = this;
            if (appPaused || editorPaused || focusLost || gameSuspended || Time.timeScale <= 0)
            { Invalidate(MotionPreviewState.Paused, null); return; }
            if (state == MotionPreviewState.Stopped || state == MotionPreviewState.MissingBody || state == MotionPreviewState.Paused)
            { Invalidate(MotionPreviewState.WarmingUp, null); }
            if (frame.Valid && MotionClock.Now - frame.Timestamp > staleAfterSeconds)
                Invalidate(MotionPreviewState.Stale, "No fresh physics sample within the realtime timeout.");
        }

        private void Fault(string message)
        { faulted = true; Invalidate(MotionPreviewState.Faulted, message); }
        private void Invalidate(MotionPreviewState next, string message)
        {
            frame = default; haveVelocity = false; processor.Reset(); state = next; error = message;
        }
    }
}
