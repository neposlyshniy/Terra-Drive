using System;
using System.Collections;
using TerraDrive.Hardware;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TerraDrive.Game
{
    public sealed partial class GameFlow : MonoBehaviour
    {
        public enum FlowState
        {
            MainMenu,
            Driving,
            Paused,
            Finishing,
            Finished,
            Loading
        }

        private enum Screen
        {
            Main,
            Levels,
            Settings,
            Pause,
            Finish,
            Message,
            Quit,
            ResetAudio
        }

        public bool mainMenu;
        public LevelCatalog catalog;
        public MenuPanel panel;
        public MenuInput menuInput;
        public VrView view;
        public ParkingBrake vehicleStop;
        public SceneTransfer transfer;
        public FlowState State { get; private set; }
        public GameSave Store { get; private set; }
        public int CurrentLevel { get; private set; }

        private Screen screen, messageParent;
        private bool initialized, pauseRequiresSafeStop;
        private VrView.ViewMode shownView;
        private bool shownVR, shownLock, shownRig, shownReady, shownWheel, shownStick;
        private bool finishMenuShownReady;
        private double finishMenuReadyAt;
        private float statusAfter;
        private bool HasVR => view.ActiveMode == VrView.ViewMode.VirtualReality;
        private bool FinishOptionsAvailable => (State == FlowState.Finishing || State == FlowState.Finished) &&
            Time.unscaledTimeAsDouble >= finishMenuReadyAt;

        public bool DrivingOutputsAllowed
        {
            get
            {
                if (!initialized || State != FlowState.Driving || SceneTransfer.Busy)
                {
                    return false;
                }
                if (vehicleStop == null || vehicleStop.input.ControlsLocked || menuInput.source.DrivingFault != null)
                {
                    return false;
                }
                return !view.TrackingRecoveryRequired && !view.IsTransitioning && view.LiveTrackingAvailable;
            }
        }

        private void Awake()
        {
            panel.input = menuInput;
        }

        private IEnumerator Start()
        {
            SceneTransfer.SceneReady();
            Store = new GameSave(GameSave.ActiveProfile);
            CurrentLevel = catalog.FindScene(gameObject.scene.path);
            menuInput.Action += Handle;
            panel.BackRequested += PanelBack;
            panel.SelectedChanged += OnSettingsSelection;
            panel.SettingsEditEnded += CommitSetting;
            view.RenderingModeChanging += graphics.Restore;
            view.RenderProfileReady += BeginGraphicsProfile;
            panel.ConfigureScene(mainMenu, view.desktopCamera.transform);
            panel.ConfigureFeedback(transform);
            menuInput.source.ProtectDriving = !mainMenu;
            ApplySettings();
            BeginGraphicsProfile(view.ActiveMode != VrView.ViewMode.Desktop);
            State = mainMenu ? FlowState.MainMenu : FlowState.Driving;
            SceneAmbience.Attach(this);
            VestFeedback.Attach(this);
            bool startVR = SceneTransfer.PreferredView == VrView.ViewMode.VirtualReality;
            bool holding = !mainMenu && startVR && vehicleStop.input.TryLockControls(this);
            if (mainMenu)
            {
                ShowMain();
                if (startVR)
                {
                    panel.SetHelp("Восстанавливаем соединение со шлемом…");
                }

                panel.group.interactable = false;
                FadeIn();
            }
            else
            {
                panel.Hide();
                TerraDrive.Environment.ImpactSound.Attach(vehicleStop.vehicle);
            }

            while (view.isActiveAndEnabled && !view.StartupComplete)
            {
                yield return null;
            }
            if (holding)
            {
                vehicleStop.input.UnlockControls(this);
            }
            SelectVrControls();
            initialized = true;
            if (mainMenu)
            {
                if (shownView != view.ActiveMode)
                {
                    RefreshView(0);
                }
                else
                {
                    panel.SetHelp(HomeStatus());
                    panel.group.interactable = true;
                }
            }
            else if (startVR && view.ActiveMode != VrView.ViewMode.VirtualReality)
            {
                view.SetTrackingRecovery(true);
                Pause();
            }
        }

        public void Pause()
        {
            if (!initialized || State != FlowState.Driving || vehicleStop == null || !vehicleStop.Begin())
            {
                return;
            }
            State = FlowState.Paused;
            pauseRequiresSafeStop = Rig.Enabled || view.TrackingRecoveryRequired || menuInput.source.DrivingFault != null;
            ShowPause();
            PlacePauseAtView();
        }

        private bool CanResume()
        {
            if (view.TrackingRecoveryRequired || view.IsTransitioning || !view.LiveTrackingAvailable)
            {
                return false;
            }
            if (pauseRequiresSafeStop && !vehicleStop.Stopped)
            {
                return false;
            }
            return menuInput.source.DrivingFault == null || vehicleStop.Stopped && menuInput.source.ReadyAfterFault();
        }

        public void Resume()
        {
            if (State != FlowState.Paused || !CanResume())
            {
                return;
            }
            if (menuInput.source.DrivingFault != null)
            {
                menuInput.source.AcknowledgeDrivingFault();
            }
            vehicleStop.Resume();
            State = FlowState.Driving;
            panel.Hide();
            DetachPausePanel();
        }

        private Camera pauseCamera;
        private Transform pauseOriginalParent;
        private Vector3 pauseSeatOffset;
        private Camera PauseViewCamera => view.ActiveMode == VrView.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
        private Transform PauseSeat => view.seatAnchor.seat != null ? view.seatAnchor.seat : view.seatAnchor.transform;

        private void PlacePauseAtView()
        {
            var camera = PauseViewCamera;
            if (pauseCamera == null)
            {
                pauseOriginalParent = panel.transform.parent;
            }
            pauseCamera = camera;
            if (camera == view.desktopCamera)
            {
                panel.transform.SetParent(camera.transform, false);
            }
            else
            {
                panel.transform.SetParent(null, true);
                Vector3 look = camera.transform.forward;
                Vector3 forward = Vector3.ProjectOnPlane(look, Vector3.up);
                if (forward.sqrMagnitude < .01f)
                {
                    forward = Vector3.ProjectOnPlane(PauseSeat.forward, Vector3.up);
                }
                if (forward.sqrMagnitude < .01f)
                {
                    forward = Vector3.forward;
                }
                forward.Normalize();
                float distance = panel.theme.cockpitDistance;
                float height = Mathf.Clamp(look.y / Mathf.Max(.1f, Vector3.Dot(look, forward)), -.45f, .45f) * distance;
                Vector3 center = camera.transform.position + forward * distance + Vector3.up * height;
                pauseSeatOffset = center - PauseSeat.position;
                panel.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward, Vector3.up));
            }
            UpdatePausePlacement();
        }

        private void UpdatePausePlacement()
        {
            if (pauseCamera != view.desktopCamera)
            {
                panel.transform.position = PauseSeat.position + pauseSeatOffset;
                return;
            }

            float distance = Mathf.Max(panel.theme.cockpitDistance, pauseCamera.nearClipPlane + .05f);
            var center = pauseCamera.ViewportToWorldPoint(new Vector3(.5f, .5f, distance));
            panel.transform.SetPositionAndRotation(center, pauseCamera.transform.rotation);
            float height = 2f * distance * Mathf.Tan(pauseCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            float fit = .94f * Mathf.Min(height / 1040f, height * pauseCamera.aspect / 1600f);
            panel.transform.localScale = Vector3.one * Mathf.Min(panel.theme.worldScale, fit);
        }

        private void LateUpdate()
        {
            if (mainMenu && view.ActiveMode == VrView.ViewMode.Desktop)
            {
                var camera = view.desktopCamera;
                float aspect = Mathf.Max(.5f, camera.aspect);
                float horizontal = Camera.VerticalToHorizontalFieldOfView(68f, 16f / 9f);
                float angle = Mathf.Max(68f, Camera.HorizontalToVerticalFieldOfView(horizontal, aspect));
                if (!Mathf.Approximately(camera.fieldOfView, angle))
                {
                    camera.fieldOfView = angle;
                }
                return;
            }
            if (State != FlowState.Paused || view.IsTransitioning)
            {
                return;
            }
            if (pauseCamera != PauseViewCamera)
            {
                PlacePauseAtView();
            }
            else
            {
                UpdatePausePlacement();
            }
        }

        private void DetachPausePanel()
        {
            if (pauseCamera == null)
            {
                return;
            }
            panel.transform.SetParent(pauseOriginalParent, true);
            pauseCamera = null;
        }

        public bool CompleteLevel(TerraDrive.Environment.ForestRoute runOut = null, Transform stopTarget = null)
        {
            if (State != FlowState.Driving || CurrentLevel < 0 || vehicleStop == null || !vehicleStop.Begin(runOut,
                    stopTarget))
            {
                return false;
            }
            finishMenuReadyAt = Time.unscaledTimeAsDouble + 2.0;
            Store.Complete(CurrentLevel);
            State = FlowState.Finishing;
            PlaceAtView();
            ShowFinish();
            FadeIn();
            return true;
        }

        private void ShowFinish()
        {
            screen = Screen.Finish;
            int next = CurrentLevel + 1;
            bool ready = FinishOptionsAvailable;
            finishMenuShownReady = ready;
            bool last = next >= catalog.levels.Length;
            string heading = last && Store.GameCompleted ? "ИГРА ПРОЙДЕНА!" : "МАРШРУТ ЗАВЕРШЁН!";
            panel.Show(heading, "", catalog.levels[CurrentLevel].title, new[]
            {
                Option(last ? "ВЫБОР МАРШРУТА" : "СЛЕДУЮЩИЙ МАРШРУТ", NextRoute, enabled: ready, icon: MenuIcon.Arrow),
                Option("ПОВТОРИТЬ МАРШРУТ", () => Load(gameObject.scene.path), enabled: ready, icon: MenuIcon.Restart),
                Option("В ГЛАВНОЕ МЕНЮ", () => Load(catalog.mainMenuScene), enabled: ready, icon: MenuIcon.Home)
            }, ready ? "" : "Плавное торможение…", layout: MenuLayout.Finish);
            PlaceFinish();
            void NextRoute()
            {
                if (last)
                {
                    ShowLevels();
                }
                else
                {
                    ChooseLevel(next);
                }
            }
        }

        private void PlaceFinish()
        {
            bool cockpitView = view.ActiveMode != VrView.ViewMode.Desktop;
            panel.PlaceFinishAtView(cockpitView ? view.xrCamera : view.desktopCamera, cockpitView);
        }

        private void Update()
        {
            Rig.CheckStop();
            if (!initialized || State == FlowState.Loading || view.IsTransitioning)
            {
                return;
            }

            if (Rig.Enabled && view.ActiveMode != VrView.ViewMode.VirtualReality)
            {
                Rig.Enabled = false;
            }
            if (view.TrackingRecoveryRequired && view.ActiveMode == VrView.ViewMode.Desktop &&
                (mainMenu || State == FlowState.Paused))
            {
                view.SetTrackingRecovery(false);
            }
            bool fault = menuInput.source.DrivingFault != null || view.TrackingRecoveryRequired;
            if (State == FlowState.Driving)
            {
                if (fault)
                {
                    var seat = view.GetComponent<SeatPosition>();
                    if (seat != null && seat.IsAdjusting)
                    {
                        seat.Cancel();
                    }
                    Pause();
                }
                return;
            }
            if (State == FlowState.Finishing && vehicleStop.Stopped)
            {
                State = FlowState.Finished;
            }
            if (!panel.group.interactable)
            {
                return;
            }
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f8Key.wasPressedThisFrame && (screen == Screen.Main || screen == Screen.Pause))
            {
                ToggleVR();
                return;
            }
            bool stick = menuInput.UseStick;
            if (shownWheel != menuInput.UseWheel || shownStick != stick)
            {
                shownWheel = menuInput.UseWheel;
                shownStick = stick;
                panel.RefreshControls();
                if (screen == Screen.Settings)
                {
                    RefreshSettingsHelp();
                }
            }
            if (State == FlowState.Paused && fault)
            {
                pauseRequiresSafeStop = true;
            }
            if (mainMenu && shownView != view.ActiveMode)
            {
                if (screen == Screen.Settings)
                {
                    panel.EndSettingsEdit();
                    Store.Save();
                }
                RefreshView(1);
            }
            if (screen == Screen.Finish)
            {
                if (!finishMenuShownReady && FinishOptionsAvailable)
                {
                    ShowFinish();
                }
                PlaceFinish();
            }
            if (screen == Screen.Settings && shownStereoSettings != stereoSettings)
            {
                panel.EndSettingsEdit();
                ShowSettings(panel.Selected);
            }
            if (screen == Screen.Main || screen == Screen.Pause)
            {
                bool ready = mainMenu ? !view.TrackingRecoveryRequired : CanResume();
                bool rigChanged = shownLock != Rig.Locked || shownRig != Rig.Enabled;
                if (shownReady != ready || rigChanged || shownVR != HasVR)
                {
                    ShowHome(panel.Selected);
                }
            }
            if (Time.unscaledTime < statusAfter)
            {
                return;
            }
            statusAfter = Time.unscaledTime + .3f;
            if (screen == Screen.Main || screen == Screen.Pause)
            {
                panel.SetHelp(HomeStatus());
            }
            else if (screen == Screen.Settings && !panel.SettingsEditing)
            {
                RefreshSettingsHelp();
            }
        }

        private void FadeIn()
        {
            panel.group.alpha = 0f;
            StartCoroutine(panel.Fade(1f, .28f));
        }

        public void PlaceAtView()
        {
            Camera camera = view.ActiveMode == VrView.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
            Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f)
            {
                forward = camera.transform.forward;
            }
            if (!mainMenu)
            {
                panel.transform.SetParent(view.seatAnchor.transform, true);
            }
            panel.transform.SetPositionAndRotation(camera.transform.position +
                forward * panel.theme.cockpitDistance - Vector3.up * .06f, Quaternion.LookRotation(forward, Vector3.up));
            panel.MarkManualPlacement();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                Store?.Save();
            }
        }

        private void OnApplicationQuit() => Store?.Save();
        private void OnDestroy()
        {
            graphics.Restore();
            if (view != null)
            {
                view.RenderingModeChanging -= graphics.Restore;
                view.RenderProfileReady -= BeginGraphicsProfile;
            }
            if (menuInput == null)
            {
                return;
            }

            menuInput.Action -= Handle;
            panel.BackRequested -= PanelBack;
            panel.SelectedChanged -= OnSettingsSelection;
            panel.SettingsEditEnded -= CommitSetting;
        }
    }
}
