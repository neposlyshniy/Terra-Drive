using System;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerraDrive.Level02.Completion.Editor
{
    public static class MountainBranchMud
    {
        [MenuItem("Terra Drive/Level02/Use After Rain response on branch mud")]
        public static string Apply()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != "Assets/Scenes/Level02_MountainPass.unity" || scene.isDirty)
                throw new InvalidOperationException("Open the saved Mountain Pass scene.");
            var response = AssetDatabase.LoadAssetAtPath<RoadSurfaceResponse>("Assets/TerraDrive/Level03AfterRain/Deep mud response.asset");
            var surfaces = Object.FindFirstObjectByType<RoadSurfaceSystem>();
            var branches = Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            if (response == null || surfaces == null || branches.Length != 2 || surfaces.gameObject.scene != scene)
                throw new InvalidOperationException("The After Rain response or the two authored branches are missing.");

            var patches = surfaces.GetComponentsInChildren<RoadSurfacePatch>(true).Where(p => p.cover == RoadCover.Mud &&
                p.roadRoot != null && p.roadRoot.GetComponent<MountainAlternateRoute>() != null).ToArray();
            if (patches.Select(p => p.roadRoot).Distinct().Count() != branches.Length)
                throw new InvalidOperationException("One of the branches has no scoped mud patches.");
            Undo.RecordObjects(patches, "Share After Rain mud response on branch ribbons");
            foreach (var patch in patches)
            {
                patch.response = response;
                EditorUtility.SetDirty(patch);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return string.Join("; ", patches.GroupBy(p => p.roadRoot.name).Select(g => $"{g.Key}: {g.Count()} patches"));
        }
    }
}
