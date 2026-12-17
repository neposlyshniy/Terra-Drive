using System.Collections;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Game
{
    public sealed class SceneTransfer : MonoBehaviour
    {
        public static VrView.ViewMode? PreferredView { get; private set; }
        public static bool Busy { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            PreferredView = null;
            Busy = false;
            GameSave.ActiveProfile = "Player";
        }

        public static void SceneReady() => Busy = false;
        public void Load(string scene, VrView view, MenuPanel panel)
        {
            if (Busy || view.IsTransitioning)
            {
                return;
            }
            Busy = true;
            PreferredView = view.DesiredViewForTransfer;
            StartCoroutine(Transition(scene, view, panel));
        }

        private IEnumerator Transition(string scene, VrView view, MenuPanel panel)
        {
            yield return panel.Fade(0f, .18f);
            panel.Show("ЗАГРУЗКА", "", "Подготавливаем маршрут…", System.Array.Empty<MenuOption>(), "",
                layout: MenuLayout.Loading);
            var camera = view.ActiveMode == VrView.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
            panel.PlaceLoadingAtView(camera);
            panel.group.interactable = false;
            panel.group.alpha = 0f;
            yield return panel.Fade(1f, .15f);
            yield return null;
            AsyncOperation load = SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
            while (!load.isDone)
            {
                panel.SetLoadingProgress(Mathf.Clamp01(load.progress / .9f));
                yield return null;
            }
        }
    }
}
