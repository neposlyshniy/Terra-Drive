using System.Collections;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Game
{
    public sealed class SceneTransfer : MonoBehaviour
    {
        public static VehicleXRMode.ViewMode? PreferredView { get; private set; }
        public static bool Busy { get; private set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { PreferredView = null; Busy = false; GameSave.ActiveProfile = "Player"; }
        public static void SceneReady() => Busy = false;

        public void Load(string scene, VehicleXRMode view, MenuPanel panel)
        {
            if (Busy || !Application.CanStreamedLevelBeLoaded(scene)) return;
            Busy = true;
            PreferredView = view.TrackingRecoveryRequired ? VehicleXRMode.ViewMode.VirtualReality : view.ActiveMode;
            StartCoroutine(Transition(scene, view, panel));
        }
        private IEnumerator Transition(string scene, VehicleXRMode view, MenuPanel panel)
        {
            yield return panel.Fade(0f, .18f);
            panel.Show("ЗАГРУЗКА", "", "Подготавливаем маршрут…", System.Array.Empty<MenuOption>(), "", layout: MenuLayout.Loading);
            panel.PlaceLoadingAtView(view.ActiveMode == VehicleXRMode.ViewMode.Desktop ? view.desktopCamera : view.xrCamera);
            panel.group.alpha = 0f;
            yield return panel.Fade(1f, .15f);
            yield return null;
            // Single-mode activation disposes the old XR owner before the new scene starts.
            AsyncOperation load = SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
            while (!load.isDone)
            {
                panel.SetLoadingProgress(Mathf.Clamp01(load.progress / .9f));
                yield return null;
            }
        }
    }
}
