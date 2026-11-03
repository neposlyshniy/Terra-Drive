using System;
using System.Linq;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Input.Moza.Editor
{
    [InitializeOnLoad]
    public static class MozaInputSetup
    {
        static MozaInputSetup()
        {
            TerraDrive.Motion.MemoryOnlyHardwarePolicy.Apply(); // Keep vendor auto-bootstrap disabled.
            EditorApplication.pauseStateChanged += state => { foreach (var i in Sources()) i.SetEditorPaused(state == PauseState.Paused); };
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                {
                    TerraDrive.Motion.MemoryOnlyHardwarePolicy.Apply();
                    if (MozaDrivingInput.HasImportedHardwareComponents())
                    { EditorApplication.isPlaying = false; Debug.LogError("Imported MOZA manager/controller found; use only Terra Drive input selector."); }
                }
                if (state == PlayModeStateChange.ExitingPlayMode) foreach (var i in Sources()) i.StopInput();
            };
            AssemblyReloadEvents.beforeAssemblyReload += () => { foreach (var i in Sources()) i.StopInput(); };
        }
        private static MozaDrivingInput[] Sources() => Resources.FindObjectsOfTypeAll<MozaDrivingInput>().Where(i => i.gameObject.scene.IsValid()).ToArray();

        public static void InstallInForestValley()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != "Assets/Scenes/Level01_ForestValley.unity")
                throw new InvalidOperationException("Open saved Forest Valley outside Play Mode.");
            if (Sources().Length != 0) throw new InvalidOperationException("Input selector already exists.");
            var input = Object.FindFirstObjectByType<VehicleInput>();
            if (input == null) throw new InvalidOperationException("Existing VehicleInput missing.");
            var go = new GameObject("Buggy input - Keyboard MOZA Auto"); go.SetActive(false);
            Undo.RegisterCreatedObjectUndo(go, "Add MOZA input selector");
            var selector = go.AddComponent<MozaDrivingInput>(); selector.vehicleInput = input;
            selector.Mode = DrivingInputMode.Keyboard; selector.backend = MozaBackend.WindowsSdk;
            go.SetActive(true); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject = go;
        }
    }
}
