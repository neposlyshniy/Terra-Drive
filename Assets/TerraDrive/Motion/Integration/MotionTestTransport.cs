using UnityEngine;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using TerraDrive.Motion.Windows;
#endif

namespace TerraDrive.Motion
{
    /// <summary>Explicit-start TEST IPC bridge. Component remains present but unsupported on non-Windows builds.</summary>
    [DefaultExecutionOrder(600)]
    [DisallowMultipleComponent]
    public sealed class MotionTestTransport : MonoBehaviour
    {
        public VehicleMotionTelemetry source;
        [Tooltip("Only TerraDrive_4DOF_TEST and its ASCII-suffixed variants are accepted. Hardware channels are forbidden.")]
        public string testChannel = "TerraDrive_4DOF_TEST";
        [Range(5, 100)] public int nominalHz = 50;
        [Range(0.05f, 5)] public float maximumSampleAge = 0.25f;
        public string StartError { get; private set; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private WindowsTestMotionSender sender;
        public WindowsTestMotionSender Sender => sender;
        public string ActiveChannel => sender != null && !sender.Completed ? sender.Channel : testChannel;
        public TestTransportSnapshot Diagnostics => sender == null ? default : sender.Snapshot;
        public bool Running => sender != null && !sender.Completed;
#else
        public bool Running => false;
        public string ActiveChannel => testChannel;
#endif
        private bool applicationPaused, editorPaused;

        public bool StartTest()
        {
            if (!Application.isPlaying || !isActiveAndEnabled) { StartError = "Enter Play Mode first."; return false; }
            if (source == null) { StartError = "Telemetry source missing."; return false; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (Running) { StartError = "Sender is already running or closing."; return false; }
            var next = new WindowsTestMotionSender();
            if (!next.Start(testChannel, nominalHz, maximumSampleAge, out var error)) { StartError = error; return false; }
            sender = next; StartError = null; Feed(); return true;
#else
            StartError = "TEST shared-memory transport requires Windows x64."; return false;
#endif
        }

        public void StopTest()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            sender?.RequestStop();
#endif
        }
        private void Update() => Feed();
        private void FixedUpdate() => Feed();
        private void Feed()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (!Running) return;
            bool permitted = isActiveAndEnabled && !applicationPaused && !editorPaused && Time.timeScale > 0 && source != null && source.isActiveAndEnabled;
            var frame = permitted ? source.Snapshot : default;
            sender.Submit(frame, permitted && frame.Valid, source != null ? source.staleAfterSeconds : maximumSampleAge);
#endif
        }
#if UNITY_EDITOR
        public void NotifyEditorPaused(bool paused) { editorPaused = paused; Feed(); }
#endif
        private void OnApplicationPause(bool paused) { applicationPaused = paused; Feed(); }
        private void OnDisable() => StopTest();
        private void OnDestroy() => StopTest();
        private void OnApplicationQuit() => StopTest();
    }
}
