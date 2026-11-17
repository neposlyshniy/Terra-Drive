using UnityEditor;
using UnityEngine;

namespace TerraDrive.Level02.Completion.Editor
{
    /// <summary>Explicit editor actions. Never rebuilds authored content on load or during Play.</summary>
    public static class CompletionTools
    {
        static bool Ready() => !EditorApplication.isPlaying
            && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Level02_MountainPass";

        [MenuItem("Terra Drive/Level 02 Completion/Select additions")]
        static void SelectAdditions()
        {
            if (Ready()) Selection.activeGameObject = GameObject.Find(CompletionRoads.RootName);
        }

        [MenuItem("Terra Drive/Level 02 Completion/Check preserved main road")]
        static void CheckPreservation()
        {
            if (Ready()) Debug.Log(CompletionSurvey.Verify());
        }

        [MenuItem("Terra Drive/Level 02 Completion/Check roads and environment")]
        static void CheckEnvironment()
        {
            if (!Ready()) return;
            Debug.Log(CompletionMapAudit.Run());
            Debug.Log(CompletionValidation.Landscape());
            Debug.Log(CompletionMapAudit.Horizon());
        }

        [MenuItem("Terra Drive/Level 02 Completion/Rebake selected new puddle")]
        static void RebakePuddle()
        {
            if (Ready()) Debug.Log(CompletionRoads.RebakeSelectedNewPuddle());
        }

        [MenuItem("Terra Drive/Level 02 Completion/Create additions only if absent")]
        static void CreateAbsent()
        {
            if (!Ready()) return;
            if (GameObject.Find(CompletionRoads.RootName) != null)
            {
                Debug.Log("Authored additions already exist. Objects and manual edits are retained.");
                return;
            }
            CompletionSurvey.Baseline();
            CompletionMountains.Build();
            CompletionRoads.Build();
            CompletionWater.Build();
            CompletionForest.Build();
            CompletionForest.DensifyTrails();
            CompletionForest.ReviewSimplifyTrunks();
            CompletionForest.ReviewFarLods();
            CompletionDetails.Build();
        }
    }
}
