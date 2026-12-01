using System;
using System.IO;
using System.Linq;
using System.Reflection;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Game;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TerraDrive.Editor
{
    public static class GameInterfaceChecks
    {
        public const string Evidence = "Library/TerraDrive/InterfaceQA";
        private const string RestartProfile = "TerraDrive.InterfaceQA.RestartProfile";
        private const string Queued = "TerraDrive.InterfaceQA.Profile";
        private static readonly string[] Scenes = { "Level01_ForestValley", "Level02_MountainPass", "Level03_AfterRain" };
        private static GameFlow flow;
        private static RouteFinish finish;
        private static BasicCarController car;
        private static MozaDrivingInput input;
        private static Vector3 bodySpawn;
        private static int phase, level;
        private static double due, deadline;
        private static string destination;
        private static float entryKph;
        private static bool originalBackground, physicalTrigger;

        public static string Prepare(int index)
        {
            Check(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty, "Editor must be clean and outside Play Mode");
            string profile = "QA_Interface_" + Guid.NewGuid().ToString("N");
            var save = new GameSave(profile);
            save.Data.controlMode = 0;
            save.Data.controlModeExplicit = true;
            for (int i = 0; i < index; i++) save.Complete(i);
            save.Save();
            SessionState.SetString(Queued, profile);
            string scene = index < 0 ? "MainMenu" : Scenes[index];
            EditorSceneManager.OpenScene("Assets/Scenes/" + scene + ".unity");
            return scene;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void UseTestProfile()
        {
            string profile = SessionState.GetString(Queued, "");
            if (string.IsNullOrEmpty(profile)) return;
            GameSave.ActiveProfile = profile;
            SessionState.EraseString(Queued);
        }

        public static string CheckSettings()
        {
            var game = ActiveFlow();
            var menu = game.panel;
            var view = game.view;
            bool desktop = view.ActiveMode == VehicleXRMode.ViewMode.Desktop;
            if (game.mainMenu) game.Handle(MenuAction.Down);
            else
            {
                game.Pause("Interface QA");
                game.Handle(MenuAction.Down);
            }
            game.Handle(MenuAction.Submit);
            Check(menu.Layout == MenuLayout.Settings && !menu.SettingsEditing, "Entering settings starts in navigation");
            float previous = game.Store.Data.masterVolume;
            game.Handle(MenuAction.Right);
            game.Handle(MenuAction.Left);
            Check(menu.Options[menu.Selected].section && game.Store.Data.masterVolume == previous, "Left exits the right column without changing volume");
            game.Handle(MenuAction.Right);
            game.Handle(MenuAction.Submit);
            Check(menu.SettingsEditing && menu.footer.text.Contains("РЕДАКТИРОВАНИЕ"), "A starts visible editing");
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Back);
            Check(!menu.SettingsEditing && menu.Layout == MenuLayout.Settings && game.Store.Data.masterVolume < previous,
                "B finishes and preserves previewed value");
            Check(new GameSave(GameSave.ActiveProfile).Data.masterVolume == game.Store.Data.masterVolume, "B persisted the setting");
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Down);
            Check(menu.Options[menu.Selected].title == "УПРАВЛЕНИЕ", "Left-column vertical navigation opens Controls");
            game.Handle(MenuAction.Right);
            game.Handle(MenuAction.Submit);
            game.Handle(MenuAction.Right);
            Check(game.Store.Data.controlMode == 1 && game.menuInput.source.Mode == DrivingInputMode.Keyboard,
                "Changing the preview control choice keeps the original device until confirmation");
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Submit);
            Check(!menu.SettingsEditing && game.menuInput.source.Mode == DrivingInputMode.Keyboard, "A also confirms and leaves editing");
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Down);
            Check(menu.Options[menu.Selected].title == "ГРАФИКА", "Graphics tab is reachable");
            game.Handle(MenuAction.Right);
            var asset = (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
            float originalClip = Camera.main.farClipPlane;
            float originalLod = QualitySettings.lodBias;
            int originalTextures = QualitySettings.globalTextureMipmapLimit;
            float originalScale = asset.renderScale;
            float originalShadows = asset.shadowDistance;
            int originalShadowResolution = asset.mainLightShadowmapResolution;
            int originalMsaa = asset.msaaSampleCount;
            int originalVsync = QualitySettings.vSyncCount, originalRate = Application.targetFrameRate;
            var terrain = Terrain.activeTerrain;
            float originalGrass = terrain != null ? terrain.detailObjectDistance : 0f;
            Edit(game);
            Check(asset.shadowDistance == 20f && asset.mainLightShadowmapResolution == 512, "Low preset sets authored URP shadow distance and resolution");
            Check(QualitySettings.globalTextureMipmapLimit == 2 && QualitySettings.lodBias < originalLod &&
                Camera.main.farClipPlane < originalClip, "Preset applies mipmaps, LODs and camera draw distance");
            if (terrain != null && originalGrass > 0) Check(terrain.detailObjectDistance < originalGrass, "Preset reduces live vegetation draw distance");
            if (desktop)
            {
                Check(Mathf.Approximately(asset.renderScale, .65f), "URP render scale applied");
                GoToSetting(game, "Сглаживание");
                Edit(game);
                Check(asset.msaaSampleCount == 2 && Camera.main.allowMSAA, "URP MSAA and camera permission applied");
                GoToSetting(game, "Вертикальная синхронизация");
                Edit(game);
                Edit(game);
                Check(QualitySettings.vSyncCount == 1, "VSync applied");
                GoToSetting(game, "Лимит FPS");
                Edit(game);
                Check(Application.targetFrameRate == 30, "FPS limit applied");
            }
            else
            {
                foreach (string title in new[] { "Сглаживание", "Масштаб рендеринга", "Вертикальная синхронизация", "Лимит FPS" })
                    Check(!menu.Options.Single(o => o.title == title).enabled, "VR profile retains " + title);
                Check(asset.msaaSampleCount == originalMsaa && asset.renderScale == originalScale &&
                    QualitySettings.vSyncCount == originalVsync && Application.targetFrameRate == originalRate, "Protected VR rendering settings stay on their profile");
            }
            Check(new GameSave(GameSave.ActiveProfile).Data.graphics.shadows == 0, "Graphical changes persist in the save");
            if (game.mainMenu && desktop)
            {
                GoToSetting(game, "Масштаб рендеринга");
                game.Handle(MenuAction.Submit);
                Capture("Settings-Graphics-Edit");
                game.Handle(MenuAction.Back);
            }
            GoToSetting(game, "Сбросить настройки графики");
            Check(menu.rows[menu.Selected].transform.gameObject.activeSelf, "Keyboard navigation scrolls the graphics list");
            game.Handle(MenuAction.Submit);
            Check(Camera.main.farClipPlane == originalClip && QualitySettings.lodBias == originalLod &&
                QualitySettings.globalTextureMipmapLimit == originalTextures && asset.renderScale == originalScale &&
                asset.shadowDistance == originalShadows && asset.mainLightShadowmapResolution == originalShadowResolution &&
                asset.msaaSampleCount == originalMsaa && QualitySettings.vSyncCount == originalVsync &&
                Application.targetFrameRate == originalRate, "Reset restores effective rendering defaults");
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Down);
            game.Handle(MenuAction.Right);
            Check(menu.Options[menu.Selected].title == "Меню перед взглядом", "VR tab and right column are reachable");
            game.Handle(MenuAction.Back);
            Check(menu.Layout == (game.mainMenu ? MenuLayout.Main : MenuLayout.Buttons), "Back returns to the originating menu");
            return (game.mainMenu ? "Main" : "Pause") + " / " + view.ActiveMode + ": PASS";
        }

        public static string SaveForRestart()
        {
            var game = ActiveFlow();
            Check(game.mainMenu && game.view.ActiveMode == VehicleXRMode.ViewMode.Desktop, "Desktop lobby required");
            game.ShowMain();
            game.Handle(MenuAction.Down);
            game.Handle(MenuAction.Submit);
            game.Handle(MenuAction.Left);
            game.Handle(MenuAction.Down);
            game.Handle(MenuAction.Down);
            game.Handle(MenuAction.Right);
            Edit(game);
            Check(game.Store.Data.graphics.preset == 0, "Low preset saved for restart");
            SessionState.SetString(RestartProfile, GameSave.ActiveProfile);
            return "Saved graphics profile before leaving Play Mode.";
        }

        public static void PrepareRestart()
        {
            string profile = SessionState.GetString(RestartProfile, "");
            Check(!EditorApplication.isPlayingOrWillChangePlaymode && !string.IsNullOrEmpty(profile), "Saved profile required");
            SessionState.SetString(Queued, profile);
            EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        }

        public static string CheckRestart()
        {
            var game = ActiveFlow();
            var asset = (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
            Check(game.Store.Data.graphics.preset == 0 && asset.mainLightShadowmapResolution == 512 &&
                Mathf.Approximately(asset.renderScale, .65f) && QualitySettings.globalTextureMipmapLimit == 2,
                "Saved graphics preset is reapplied on a new Play session");
            return "Persistence across Play sessions: PASS";
        }

        private static void Edit(GameFlow game)
        {
            game.Handle(MenuAction.Submit);
            game.Handle(MenuAction.Right);
            game.Handle(MenuAction.Back);
        }

        private static void GoToSetting(GameFlow game, string title)
        {
            for (int i = 0; i < game.panel.Options.Length; i++)
            {
                if (game.panel.Options[game.panel.Selected].title == title) return;
                game.Handle(MenuAction.Down);
            }
            throw new InvalidOperationException("Could not reach " + title);
        }

        public static void StartFinish()
        {
            flow = ActiveFlow();
            level = flow.CurrentLevel;
            Check(level >= 0 && NativeMozaSdkApi.InstallCalls == 0, "Offline route required");
            car = flow.vehicleStop.vehicle;
            finish = Object.FindFirstObjectByType<RouteFinish>();
            input = flow.menuInput.source;
            input.backend = MozaBackend.SoftwareSimulator;
            input.Mode = DrivingInputMode.MOZA;
            input.simulatedConnected = true;
            phase = 0;
            physicalTrigger = false;
            destination = null;
            entryKph = 0;
            deadline = EditorApplication.timeSinceStartup + 48;
            due = EditorApplication.timeSinceStartup + .6;
            originalBackground = Application.runInBackground;
            Application.runInBackground = true;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            try
            {
                Check(EditorApplication.isPlaying && EditorApplication.timeSinceStartup < deadline, "Finish scenario timed out at phase " + phase);
                if (EditorApplication.timeSinceStartup < due) return;
                switch (phase)
                {
                    case 0:
                        SetupFinalApproach();
                        Advance(2);
                        return;
                    case 1:
                        if (car.IgnitionState != EngineState.Running || car.SpeedKph > .08f) return;
                        // Seed the completed approach in the isolated QA profile. Only the final meters are driven.
                        typeof(RouteFinish).GetField("armed", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(finish, true);
                        typeof(RouteFinish).GetProperty(nameof(RouteFinish.Coverage)).SetValue(finish, finish.FinishStation - 6f);
                        Check(input.vehicleInput.TrySelectDirection(DriveDirection.Forward), "Existing gearbox accepted brake plus forward");
                        input.simulatedBrake = 0;
                        input.simulatedThrottle = .45f;
                        Advance();
                        return;
                    case 2:
                        if (!finish.Completed)
                        {
                            Check(flow.State == GameFlow.FlowState.Driving && !flow.vehicleStop.Active, "Pre-crossing vehicle remains in driver control");
                            return;
                        }
                        entryKph = car.SpeedKph;
                        physicalTrigger = true;
                        input.simulatedThrottle = 0;
                        Check(flow.State is GameFlow.FlowState.Finishing or GameFlow.FlowState.Finished && flow.panel.Layout == MenuLayout.Finish,
                            "Real trigger entered finish and showed the menu");
                        Check(flow.panel.Options.All(o => !o.enabled), "Buttons stay disabled at the instant of crossing");
                        Advance(2.4);
                        return;
                    case 3:
                        Check(flow.panel.Options.All(o => o.enabled), "Finish buttons enabled after the existing delay");
                        Check(new GameSave(GameSave.ActiveProfile).IsCompleted(level), "Finish saved progress");
                        Check(level == 2 ? flow.Store.GameCompleted : flow.Store.Unlocked(level + 1), "Finish unlocked the next route or completed the game");
                        CheckComposition(flow);
                        Capture(Scenes[level] + "-Finish-Desktop");
                        flow.view.RequestMode(VehicleXRMode.ViewMode.HeadPreview);
                        Advance(.5);
                        return;
                    case 4:
                        Check(flow.view.ActiveMode == VehicleXRMode.ViewMode.HeadPreview, "Cockpit preview is active");
                        CheckComposition(flow);
                        Capture(Scenes[level] + "-Finish-Cockpit");
                        flow.Handle(MenuAction.Down);
                        Check(flow.panel.Selected == 1, "Finish buttons can be selected");
                        if (level == 2)
                        {
                            flow.Handle(MenuAction.Back);
                            Check(flow.panel.Layout == MenuLayout.Routes, "Final screen Back opens route list");
                            flow.Handle(MenuAction.Back);
                            Check(flow.panel.Layout == MenuLayout.Finish && flow.panel.heading.text == "ИГРА ПРОЙДЕНА!", "Final screen restored after route list");
                        }
                        destination = level == 0 ? Scenes[1] : level == 1 ? Scenes[1] : "MainMenu";
                        if (level == 0) { flow.Handle(MenuAction.Up); flow.Handle(MenuAction.Submit); }
                        else flow.panel.rows[level].button.onClick.Invoke();
                        Advance(1);
                        return;
                    case 5:
                        if (SceneManager.GetActiveScene().name != destination || SceneTransfer.Busy) return;
                        End("PASS");
                        return;
                }
            }
            catch (Exception e) { End("FAIL: " + e); }
        }

        private static void SetupFinalApproach()
        {
            var body = car.GetComponent<Rigidbody>();
            var route = finish.route;
            float station = finish.FinishStation - 8f;
            bodySpawn = route.PointAt(station);
            if (Physics.Raycast(bodySpawn + Vector3.up * 2f, Vector3.down, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore))
                bodySpawn.y = hit.point.y;
            body.position = bodySpawn + Vector3.up * .55f;
            body.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(finish.transform.forward, Vector3.up), Vector3.up);
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            input.simulatedBrake = .65f;
            car.ToggleIgnition();
        }

        private static void CheckComposition(GameFlow game)
        {
            Canvas.ForceUpdateCanvases();
            var panel = game.panel;
            var camera = Camera.main;
            var texts = new[] { panel.heading, panel.introduction }.Concat(panel.rows.Take(3).Select(r => r.title));
            Vector3[] corners = new Vector3[4];
            foreach (var label in texts)
            {
                Check(!string.IsNullOrEmpty(label.text), "Required finish label present");
                label.rectTransform.GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var point = camera.WorldToViewportPoint(corner);
                    Check(point.z > camera.nearClipPlane && point.x is > .01f and < .99f && point.y is > .01f and < .99f,
                        "Visible finish text bounds: " + label.text);
                }
            }
        }

        private static void Capture(string name)
        {
            Directory.CreateDirectory(Evidence);
            File.Copy(MenuVisualCapture.Save(name), Path.Combine(Evidence, name + ".png"), true);
        }

        private static void Advance(double delay = 0) { phase++; due = EditorApplication.timeSinceStartup + delay; }

        private static void End(string status)
        {
            EditorApplication.update -= Tick;
            Application.runInBackground = originalBackground;
            Directory.CreateDirectory(Evidence);
            File.WriteAllText(Path.Combine(Evidence, Scenes[level] + "-finish.json"),
                Newtonsoft.Json.JsonConvert.SerializeObject(new { status, phase, entryKph, destination, physicalTrigger,
                    initialPoseAndCoverageSeeded = true, realHeadset = false, spawn = new[] { bodySpawn.x, bodySpawn.y, bodySpawn.z } },
                    Newtonsoft.Json.Formatting.Indented));
            Debug.Log(Scenes[level] + " interface QA: " + status);
        }

        private static GameFlow ActiveFlow()
        {
            var game = Object.FindFirstObjectByType<GameFlow>();
            Check(EditorApplication.isPlaying && game != null && game.Store != null &&
                GameSave.ActiveProfile.StartsWith("QA_Interface_", StringComparison.Ordinal), "Start the isolated QA profile first");
            return game;
        }

        private static void Check(bool success, string check)
        {
            if (!success) throw new InvalidOperationException(check);
        }
    }
}
