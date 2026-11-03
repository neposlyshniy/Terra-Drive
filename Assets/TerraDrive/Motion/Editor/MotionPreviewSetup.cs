using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Motion.Editor
{
    [InitializeOnLoad]
    public static class MotionPreviewSetup
    {
        public const string RootName = "Buggy motion telemetry - MEMORY ONLY";
        static MotionPreviewSetup()
        {
            MemoryOnlyHardwarePolicy.Apply();
            EditorApplication.playModeStateChanged += OnPlayState;
            EditorApplication.pauseStateChanged += OnPause;
        }

        public static string Preflight()
        {
            MemoryOnlyHardwarePolicy.Apply();
            // Reject rather than enable/disable imported components. They can initialize SDKs in OnEnable/Start.
            var unsafeComponents = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                .Where(c => c != null && c.gameObject.scene.IsValid()
                    && (c.GetType().Name == "CarMotionTelemetrySample" || c.GetType().Namespace == "MOZA"))
                .Select(c => c.GetType().FullName + " on " + c.name).ToArray();
            if (unsafeComponents.Length != 0)
                throw new InvalidOperationException("Memory-only phase blocks hardware components, including inactive ones: " + string.Join(", ", unsafeComponents));
#if UNITY_EDITOR_WIN
            if (MOZA.MozaWheelManager.AutoCreate) throw new InvalidOperationException("MOZA auto-start was not suppressed.");
#endif
            return "PASS: MOZA bootstrap suppressed; no imported hardware components. Only explicitly started test-namespace IPC is permitted.";
        }

        private static void OnPlayState(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                try { Preflight(); }
                catch (Exception exception) { EditorApplication.isPlaying = false; Debug.LogError(exception.Message); }
            }
            if (change == PlayModeStateChange.ExitingPlayMode)
            {
                foreach (var transport in Resources.FindObjectsOfTypeAll<MotionTestTransport>().Where(t => t.gameObject.scene.IsValid())) transport.StopTest();
                var sources = Sources();
                foreach (var source in sources) source.StopPreview();
                SessionState.SetString("TerraDrive.Motion.StopAudit", Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    sourceCount = sources.Length,
                    ownerReleased = VehicleMotionTelemetry.ActiveSource == null,
                    allSnapshotsInvalid = sources.All(s => !s.Snapshot.Valid),
                    allChannelsZero = sources.All(s => Enumerable.Range(0, 6).All(i => s.Snapshot.Raw[i] == 0 && s.Snapshot.Filtered[i] == 0))
                }));
            }
            if (change == PlayModeStateChange.EnteredPlayMode)
                OnPause(EditorApplication.isPaused ? PauseState.Paused : PauseState.Unpaused);
        }

        private static void OnPause(PauseState state)
        {
            foreach (var source in Sources()) source.NotifyEditorPaused(state == PauseState.Paused);
            foreach (var transport in Resources.FindObjectsOfTypeAll<MotionTestTransport>().Where(t => t.gameObject.scene.IsValid())) transport.NotifyEditorPaused(state == PauseState.Paused);
        }

        private static VehicleMotionTelemetry[] Sources() => Resources.FindObjectsOfTypeAll<VehicleMotionTelemetry>()
            .Where(s => s != null && s.gameObject.scene.IsValid()).ToArray();

        [MenuItem("Tools/Terra Drive/Motion/Add memory-only telemetry to Forest Valley")]
        public static void AddToForestValley()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/Level01_ForestValley.unity" || scene.isDirty)
                throw new InvalidOperationException("Open a saved Forest Valley scene; do not overwrite unsaved changes.");
            if (Sources().Length != 0) throw new InvalidOperationException("Telemetry already exists. Do not duplicate it.");
            Preflight();
            var car = UnityEngine.Object.FindFirstObjectByType<MotionCore.Vehicle.Controllers.BasicCarController>();
            if (car == null || car.GetComponent<Rigidbody>() == null) throw new InvalidOperationException("Existing buggy Rigidbody missing.");
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Add memory-only motion telemetry");
            var source = root.AddComponent<VehicleMotionTelemetry>();
            source.body = car.GetComponent<Rigidbody>();
            source.mode = MotionPreviewMode.MemoryOnly;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject = root;
            MotionTelemetryWindow.Open();
        }

        [MenuItem("Tools/Terra Drive/Motion/Add TEST shared-memory transport")]
        public static void AddTestTransport()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
            var scene = SceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/Level01_ForestValley.unity" || scene.isDirty)
                throw new InvalidOperationException("Open a saved Forest Valley scene.");
            Preflight();
            var source = Sources().Single();
            if (source.GetComponent<MotionTestTransport>() != null) throw new InvalidOperationException("TEST transport already exists.");
            var transport = Undo.AddComponent<MotionTestTransport>(source.gameObject);
            transport.source = source;
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject = source.gameObject;
        }
    }
}
