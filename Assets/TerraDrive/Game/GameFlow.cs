using System;
using System.Collections;
using System.Collections.Generic;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Game
{
    public sealed class GameFlow : MonoBehaviour
    {
        public enum FlowState { MainMenu, Driving, Pausing, Paused, Finishing, Finished, Loading }
        private enum Screen { Main, Levels, Settings, Bindings, Pause, Finish, Message, Quit, ResetAudio }
        private enum SettingsTab { Audio, Controls, Graphics, VR }
        private const int SettingsTabCount = 4;
        public bool mainMenu;
        public LevelCatalog catalog;
        public MenuPanel panel;
        public MenuInput menuInput;
        public VehicleXRMode view;
        public VehicleMenuStop vehicleStop;
        public SceneTransfer transfer;
        public FlowState State { get; private set; }
        public GameSave Store { get; private set; }
        public int CurrentLevel { get; private set; }
        public bool DrivingOutputsAllowed => initialized && State == FlowState.Driving && !SceneTransfer.Busy &&
            vehicleStop != null && !vehicleStop.input.ControlsLocked && menuInput.source.DrivingFault == null &&
            !view.TrackingRecoveryRequired && !view.IsTransitioning && view.LiveTrackingAvailable;
        private Screen screen, settingsParent, messageParent;
        private int bindingCapture = -1;
        private SettingsTab settingsTab;
        private readonly GameGraphics graphics = new();
        private bool stereoSettings, shownStereoSettings;
        private bool initialized, stopReported;
        private const double FinishMenuDelay = 2.0;
        private double finishMenuReadyAt;
        private bool finishMenuShownReady;
        private bool FinishOptionsAvailable =>
            (State == FlowState.Finishing || State == FlowState.Finished) &&
            Time.unscaledTimeAsDouble >= finishMenuReadyAt;
        private float statusAfter;
        private readonly string[] actions = { "Вверх", "Вниз", "Влево", "Вправо", "Подтверждение", "Назад / отмена" };

        private IEnumerator Start()
        {
            SceneTransfer.SceneReady();
            Store = new GameSave(GameSave.ActiveProfile);
            CurrentLevel = catalog.FindScene(gameObject.scene.path);
            menuInput.Action += Handle;
            menuInput.ButtonPressed += BindPressed;
            panel.BackRequested += PanelBack;
            panel.SelectedChanged += OnSettingsSelection;
            panel.SettingsEditEnded += CommitSetting;
            view.RenderingModeChanging += graphics.Restore;
            view.RenderProfileReady += BeginGraphicsProfile;
            panel.ConfigureScene(mainMenu, view.desktopCamera.transform);
            panel.ConfigureFeedback(transform);
            menuInput.source.ProtectDriving = !mainMenu;
            ConfigureMenuButtons();
            ApplySettings();
            BeginGraphicsProfile(view.ActiveMode != VehicleXRMode.ViewMode.Desktop);
            State = mainMenu ? FlowState.MainMenu : FlowState.Driving;
            SceneAmbience.Attach(this);
            if (mainMenu) ShowMain();
            else
            {
                panel.UseCockpitMaterial();
                panel.Hide();
                MozaForceFeedback.Attach(this);
                TerraDrive.Environment.VehicleCollisionAudio.Attach(vehicleStop.vehicle);
            }
            initialized = true;
            if (mainMenu) FadeIn();
            bool needsPreviousVr = SceneTransfer.PreferredView == VehicleXRMode.ViewMode.VirtualReality;
            bool holdingForVr = needsPreviousVr && !mainMenu && vehicleStop.input.TryLockControls(this);
            while (view.isActiveAndEnabled && !view.StartupComplete) yield return null;
            if (holdingForVr) vehicleStop.input.UnlockControls(this);
            if (needsPreviousVr && !mainMenu && view.ActiveMode != VehicleXRMode.ViewMode.VirtualReality)
            {
                view.RequireTrackingRecovery();
                Pause("OpenXR did not recover after the scene transition: " + view.Status);
            }
        }

        public void ReloadProfile(string profile)
        {
            GameSave.ActiveProfile = profile;
            Store = new GameSave(profile);
            ConfigureMenuButtons();
            ApplySettings();
            if (mainMenu) ShowMain();
        }

        private void ConfigureMenuButtons()
        {
            _ = SimulatorControls.Current;
            menuInput.Configure(UniversityStation.UsesFileCalibration ||
                PlayerPrefs.HasKey("TerraDrive.SimulatorControls.v1." + GameSave.ActiveProfile) ? null : Store.Data.menuButtons);
        }

        public void Handle(MenuAction action)
        {
            if (TerraDrive.Input.UsbHardwareSetup.IsOpenFor(this))
            { if (action == MenuAction.Back) TerraDrive.Input.UsbHardwareSetup.Active.Close(); return; }
            if (!initialized || SceneTransfer.Busy || State == FlowState.Loading) return;
            if (State == FlowState.Driving)
            {
                var seat = view.GetComponent<DriverSeatAdjustment>();
                if (seat != null && seat.IsAdjusting) return;
                if (action == MenuAction.Back) Pause("Back / Escape");
                return;
            }
            if (bindingCapture >= 0)
            {
                if (action == MenuAction.Back) { bindingCapture = -1; menuInput.Capturing = false; ShowBindings(); }
                return;
            }
            switch (action)
            {
                case MenuAction.Up: panel.Move(-1); break;
                case MenuAction.Down: panel.Move(1); break;
                case MenuAction.Left:
                case MenuAction.Right: panel.Adjust(action == MenuAction.Left ? -1 : 1); break;
                case MenuAction.Submit:
                    panel.Activate(panel.Selected);
                    if (screen == Screen.Settings) RefreshSettingsHelp();
                    break;
                case MenuAction.Back: if (!panel.EndSettingsEdit()) Back(); break;
            }
        }

        private MenuOption Option(string title, Action click, string caption = "", string value = "", bool enabled = true, MenuIcon icon = MenuIcon.None) =>
            new MenuOption { title = title, caption = caption, value = value, click = click, enabled = enabled, icon = icon };
        private void PanelBack() => Handle(MenuAction.Back);

        public void ShowMain()
        {
            screen = Screen.Main;
            panel.Show("TERRA DRIVE", "", "", new[]
            {
                Option("НАЧАТЬ ИГРУ", ShowLevels, icon: MenuIcon.Play),
                Option("НАСТРОЙКИ", () => Settings(Screen.Main), icon: MenuIcon.Gear),
                Option("ВЫХОД", ShowQuit, icon: MenuIcon.Power)
            }, "", layout: MenuLayout.Main);
        }

        public void ShowLevels()
        {
            screen = Screen.Levels;
            var options = new MenuOption[catalog.levels.Length];
            for (int i = 0; i < catalog.levels.Length; i++)
            {
                int index = i;
                var level = catalog.levels[i];
                bool unlocked = Store.Unlocked(i);
                string state = unlocked && !level.HasScene ? "В РАЗРАБОТКЕ" : Store.IsCompleted(i) ? "ПРОЙДЕН" : "";
                options[i] = Option(level.title, () => ChooseLevel(index), level.description, state, enabled: unlocked);
                options[i].number = (i + 1).ToString("00");
                options[i].locked = !unlocked;
            }
            panel.Show("ВЫБОР МАРШРУТА", "", "", options, "", layout: MenuLayout.Routes);
        }

        public void ChooseLevel(int index)
        {
            if (index < 0 || index >= catalog.levels.Length) return;
            if (!Store.Unlocked(index))
            {
                Message("МАРШРУТ ЗАКРЫТ", "Сначала завершите предыдущий маршрут.", Screen.Levels);
                return;
            }
            var level = catalog.levels[index];
            if (!level.HasScene)
            {
                Message("Маршрут в разработке", level.title + " уже открыт. Игровая сцена появится в следующем обновлении.", Screen.Levels);
                return;
            }
            Load(level.scenePath);
        }

        private void ReturnFromLevels()
        {
            if (mainMenu) ShowMain();
            else if (FinishOptionsAvailable) ShowFinish();
            else ShowPause();
        }
        private void Settings(Screen parent) { settingsParent = parent; settingsTab = SettingsTab.Audio; ShowSettings(); }
        private void OnSettingsSelection(int index)
        {
            if (screen != Screen.Settings || index >= SettingsTabCount || index == (int)settingsTab) return;
            settingsTab = (SettingsTab)index;
            ShowSettings(index);
        }
        private void ShowSettings(int selected = SettingsTabCount)
        {
            screen = Screen.Settings;
            shownStereoSettings = stereoSettings;
            var options = new List<MenuOption>();
            var titles = new[] { "ЗВУК", "УПРАВЛЕНИЕ", "ГРАФИКА", "VR" };
            var icons = new[] { MenuIcon.Speaker, MenuIcon.Gamepad, MenuIcon.Gear, MenuIcon.Headset };
            for (int i = 0; i < SettingsTabCount; i++)
            {
                int index = i;
                var tab = Option(titles[i], () => { settingsTab = (SettingsTab)index; ShowSettings(index); }, icon: icons[i]);
                tab.section = true; tab.activeSection = (int)settingsTab == i;
                options.Add(tab);
            }
            if (settingsTab == SettingsTab.Audio)
            {
                var data = Store.Data;
                Volume("Общая громкость", data.masterVolume, value => data.masterVolume = value);
                Volume("Двигатель", data.engineVolume, value => data.engineVolume = value);
                Volume("Окружающая среда", data.environmentVolume, value => data.environmentVolume = value);
                Volume("Дорожное покрытие", data.surfaceVolume, value => data.surfaceVolume = value);
                Volume("Фоновая музыка", data.musicVolume, value => data.musicVolume = value);
                Volume("Интерфейс", data.interfaceVolume, value => data.interfaceVolume = value);
                options.Add(Option("Сбросить настройки звука", ConfirmAudioReset));
            }
            else if (settingsTab == SettingsTab.Controls)
            {
                var mode = Option("Источник управления", null, value: ModeName(Store.Data.controlMode));
                mode.adjust = ChangeMode;
                options.Add(mode);
                options.Add(Option("Калибровка оборудования", () => TerraDrive.Input.UsbHardwareSetup.Begin(this), "Руль, газ, тормоз, T.16000M и кнопки"));
                options.Add(Option("Кнопки меню MOZA", () => TerraDrive.Input.UsbHardwareSetup.Begin(this, true), "Назначить реальные кнопки Input System"));
                options.Add(Option("Платформа 4DOF — оператор", () =>
                {
                    var station = TerraDrive.Hardware.UniversityStation.Active;
                    if (station == null) { panel.SetHelp("Операторский режим доступен в Windows-сборке."); return; }
                    var setup = station.GetComponent<TerraDrive.Hardware.HardwareCommissioning>() ?? station.gameObject.AddComponent<TerraDrive.Hardware.HardwareCommissioning>();
                    setup.ShowOffer();
                }, "Профиль, каналы, пределы и контролируемая проверка"));
            }
            else if (settingsTab == SettingsTab.Graphics) AddGraphicsOptions(options);
            else
            {
            options.Add(Option("Включить VR / повторить поиск", () => view.RequestMode(VehicleXRMode.ViewMode.VirtualReality), "Сначала подключитесь через Quest Link / OpenXR"));
            options.Add(Option("Центрировать взгляд", () => view.RecenterSeatedView()));
            options.Add(Option("Меню перед взглядом", () =>
            {
                if (State == FlowState.Paused) PlacePauseAtView();
                else PlaceAtView();
                panel.SetHelp("Положение панели обновлено.");
            }, "Изменяется только положение меню"));
            }
            panel.Show("НАСТРОЙКИ", "", "", options.ToArray(), "", selected, MenuLayout.Settings);
            RefreshSettingsHelp();

            void Volume(string title, float volume, Action<float> apply)
            {
                int index = options.Count;
                var slider = Option(title, null, value: Mathf.RoundToInt(volume * 100f) + "%");
                slider.progress = volume;
                slider.setProgress = value =>
                {
                    apply(Mathf.Clamp01(value));
                    ApplyAudioSettings();
                    ShowSettings(index);
                };
                slider.adjust = change => slider.setProgress(volume + change * .05f);
                options.Add(slider);
            }
        }

        private void AddGraphicsOptions(List<MenuOption> options)
        {
            var data = Store.Data.graphics;
            var quality = new[] { "Низкое", "Среднее", "Высокое", "Ультра" };
            Choice("Общее качество", data.preset, quality, selected =>
            {
                if (selected >= 0) data.SetPreset(selected, stereoSettings);
                else Store.Data.graphics = new GameGraphicsSettings
                {
                    vsync = data.vsync, fps = data.fps,
                    antialiasing = stereoSettings ? data.antialiasing : -1,
                    renderScale = stereoSettings ? data.renderScale : -1
                };
            }, isPreset: true);
            Choice("Качество теней", data.shadows, new[] { "512", "1024", "2048", "4096" }, n => data.shadows = n);
            Choice("Дальность теней", data.shadowDistance, new[] { "20 м", "35 м", "50 м", "80 м" }, n => data.shadowDistance = n);
            Choice("Качество текстур", data.textures, new[] { "25%", "50%", "100%" }, n => data.textures = n);
            Choice("Сглаживание", data.antialiasing, new[] { "Выкл.", "MSAA ×2", "MSAA ×4" }, n => data.antialiasing = n, desktopOnly: true);
            Choice("Дальность объектов", data.objectDistance, new[] { "55%", "80%", "100%", "125%" }, n => data.objectDistance = n);
            Choice("Растительность", data.vegetation, quality, n => data.vegetation = n);
            Choice("Масштаб рендеринга", data.renderScale, new[] { "65%", "80%", "100%", "120%" }, n => data.renderScale = n, desktopOnly: true);
            Choice("Вертикальная синхронизация", data.vsync, new[] { "Выкл.", "Вкл." }, n => data.vsync = n, desktopOnly: true, isDisplay: true);
            Choice("Лимит FPS", data.fps, new[] { "30", "60", "90", "120", "144", "Без лимита" }, n => data.fps = n,
                desktopOnly: true, isDisplay: true, caption: "Действует при выключенной VSync");
            options.Add(Option("Сбросить настройки графики", () =>
            {
                Store.Data.graphics = new GameGraphicsSettings();
                graphics.Apply(Store.Data.graphics);
                Store.Save();
                ShowSettings(panel.Selected);
            }));

            void Choice(string title, int current, string[] values, Action<int> set, bool desktopOnly = false,
                bool isPreset = false, bool isDisplay = false, string caption = "")
            {
                bool enabled = !stereoSettings || !desktopOnly;
                var label = !enabled ? "Профиль VR" : current == -2 ? "Свои настройки" :
                    GameGraphicsSettings.Value(current, values, "По умолчанию");
                var option = Option(title, null, !enabled ? "" : caption, label, enabled);
                int row = options.Count;
                if (enabled)
                    option.adjust = direction =>
                    {
                        int count = values.Length + 1;
                        int next = (Mathf.Max(-1, current) + 1 + direction + count) % count - 1;
                        set(next);
                        if (!isPreset && !isDisplay) data.preset = -2;
                        graphics.Apply(Store.Data.graphics);
                        ShowSettings(row);
                    };
                options.Add(option);
            }
        }

        private void RefreshSettingsHelp()
        {
            if (panel.SettingsEditing)
            {
                string back = HardwareControlLabels.Action(menuInput.Buttons[5], "сохранить и выйти");
                panel.SetHelp("РЕДАКТИРОВАНИЕ  ·  Влево / вправо — изменить  ·  " +
                    (string.IsNullOrEmpty(back) ? "Назад — сохранить" : back));
                return;
            }
            if (settingsTab == SettingsTab.Controls)
            {
                panel.SetHelp(InputStatus());
                return;
            }
            panel.SetHelp("");
        }

        private void CommitSetting()
        {
            Store.Save();
            if (settingsTab == SettingsTab.Controls) ApplyInputSettings();
            RefreshSettingsHelp();
        }
        private void ConfirmAudioReset()
        {
            screen = Screen.ResetAudio;
            panel.Show("СБРОСИТЬ ЗВУК?", "", "Все уровни громкости вернутся к исходным значениям.", new[]
            {
                Option("СБРОСИТЬ", () => { Store.ResetAudio(); ApplyAudioSettings(); ShowSettings(); }, icon: MenuIcon.Check),
                Option("ОТМЕНА", () => ShowSettings(SettingsTabCount + 6), icon: MenuIcon.Cross)
            }, "", 1, MenuLayout.Dialog);
        }
        private static string ModeName(int mode) => mode == 0 ? "Клавиатура" : mode == 1 ? "Авто" : "MOZA";
        private void ChangeMode(int change)
        {
            Store.Data.controlMode = (Store.Data.controlMode + change + 3) % 3;
            Store.Data.controlModeExplicit = true;
            // Apply after leaving edit, so switching away from MOZA cannot swallow the confirming B/A.
            ShowSettings(SettingsTabCount);
        }
        public void ApplySettings()
        {
            ApplyAudioSettings();
            ApplyInputSettings();
            graphics.Apply(Store.Data.graphics);
        }
        private void ApplyInputSettings()
        {
            if (menuInput.source != null)
            {
                var shared=SimulatorControls.Current;
                menuInput.source.calibration=shared.calibration;menuInput.source.backend=shared.backend;
            }
            if (menuInput.source != null)
                menuInput.source.Mode = Store.Data.controlMode == 0 ? DrivingInputMode.Keyboard
                    : Store.Data.controlMode == 1 ? DrivingInputMode.Auto : DrivingInputMode.MOZA;
        }
        private void BeginGraphicsProfile(bool stereo)
        {
            stereoSettings = stereo;
            graphics.Begin(gameObject.scene, stereo ? view.xrCamera : view.desktopCamera, stereo, Store.Data.graphics);
        }
        private void ApplyAudioSettings()
        {
            GameAudioLevels.Apply(Store.Data);
            panel.ApplyFeedbackVolume();
            var audio = vehicleStop != null ? vehicleStop.vehicle.GetComponentInChildren<BuggyEngineAudio>() : null;
            if (audio != null) audio.UserVolume = Store.Data.engineVolume;
        }
        private string InputStatus()
        {
            var source = menuInput.source;
            if (source == null) return "Источник MOZA недоступен.";
            string selected = source.Selected switch
            {
                DrivingInputSource.Keyboard => "клавиатура",
                DrivingInputSource.MOZA when source.backend == MozaBackend.SoftwareSimulator => "эмуляция MOZA",
                DrivingInputSource.MOZA => "MOZA",
                _ => "нет управления"
            };
            if (source.DrivingFault != null)
                selected += " · автомобиль удерживается";
            else if (source.WaitingForRelease && source.Selected != DrivingInputSource.None)
                selected += " · отпустите газ для переключения источника";
            if (source.Mode != DrivingInputMode.Keyboard)
                selected += (source.WheelAvailable ? " · MOZA подключён" : " · MOZA недоступен") +
                    (source.JoystickAvailable ? " · Thrustmaster подключён" : " · Thrustmaster недоступен");
            return "Текущий источник: " + selected;
        }
        private void CloseSettings()
        {
            Store.Save();
            ShowScreen(settingsParent);
        }

        private void ShowBindings()
        {
            screen = Screen.Bindings;
            var options = new MenuOption[7];
            for (int i = 0; i < 6; i++)
            {
                int index = i;
                int number = menuInput.Buttons[i];
                var caption = HardwareControlLabels.Action(menuInput.Buttons[4], "редактировать");
                var option = Option(actions[i], () => Capture(index), caption,
                    number == 0 ? "НЕ НАЗНАЧЕНО" : "#" + number);
                options[i] = option;
            }
            options[6] = Option("Назад", () => { Store.Save(); ShowSettings(); });
            panel.Show("Кнопки руля", "TERRA DRIVE / MOZA", "Номера зависят от модели и прошивки руля.", options,
                "Назначение доступно с источником «Авто» или MOZA.", layout: MenuLayout.Bindings);
        }
        private void Capture(int index)
        {
            if (menuInput.source.Mode == DrivingInputMode.Keyboard)
            {
                panel.SetHelp("Включите Auto или MOZA в настройках, затем вернитесь к назначению кнопок.");
                return;
            }
            bindingCapture = index;
            menuInput.Capturing = true;
            panel.SetHelp(HardwareControlLabels.Join("  ·  ", "Нажмите кнопку руля для действия «" + actions[index] + "».",
                HardwareControlLabels.Action(menuInput.Buttons[2], "очистить"),
                HardwareControlLabels.Action(menuInput.Buttons[5], "отмена")));
        }
        private void BindPressed(int number)
        {
            if (bindingCapture < 0) return;
            if (number == menuInput.Buttons[5]) { Handle(MenuAction.Back); return; }
            SetBinding(bindingCapture, number == menuInput.Buttons[2] ? 0 : number);
        }
        private void SetBinding(int index, int number)
        {
            for (int i = 0; i < 6; i++)
                if (i != index && number != 0 && menuInput.Buttons[i] == number)
                { panel.SetHelp("Эта кнопка уже назначена. Выберите другую или очистите прежнее действие."); return; }
            var values = (int[])menuInput.Buttons.Clone();
            values[index] = number;
            if(!TerraDrive.Hardware.SimulatorControls.Current.SetMenu(values)) { panel.SetHelp("Кнопка занята запуском, паузой или посадкой. Измените общий профиль."); return; }
            Store.Data.menuButtons = values;
            menuInput.Capturing = false;
            bindingCapture = -1;
            menuInput.Configure(values);
            ShowBindings();
            for (int i = 0; i < index; i++) panel.Move(1, false);
        }

        public void Pause(string reason = "Pause requested")
        {
            if (State != FlowState.Driving || vehicleStop == null || !vehicleStop.Begin()) return;
            UniversityStation.Note("Pause: " + reason);
            State = FlowState.Paused;
            pauseRequiresSafeStop = view.TrackingRecoveryRequired || menuInput.source.DrivingFault != null;
            ShowPause();
            PlacePauseAtView();
        }
        private void ShowPause()
        {
            screen = Screen.Pause;
            var source = menuInput.source;
            bool ready = CanResume();
            string help = view.TrackingRecoveryRequired ? "Потерян VR-трекинг. Восстановите подключение шлема." :
                pauseRequiresSafeStop && !vehicleStop.Stopped ? "Для продолжения после потери управления дождитесь остановки." :
                source.DrivingFault != null ? source.DrivingFault + (ready ? " Можно продолжить." : " Отпустите газ и верните джойстик в центр.") : "";
            panel.Show("ПАУЗА", "", "", new[]
            {
                Option("ПРОДОЛЖИТЬ", Resume, enabled: ready, icon: MenuIcon.Play),
                Option("НАСТРОЙКИ", () => Settings(Screen.Pause), icon: MenuIcon.Gear),
                Option("ПЕРЕЗАПУСТИТЬ", () => Load(gameObject.scene.path), icon: MenuIcon.Restart),
                Option("В ГЛАВНОЕ МЕНЮ", () => Load(catalog.mainMenuScene), icon: MenuIcon.Home)
            }, help, layout: MenuLayout.Buttons, centerButtonStack: true);
            lastCanResume = ready;
            lastPauseHadTrackingLoss = view.TrackingRecoveryRequired;
            lastPauseFault = source.DrivingFault;
        }
        private bool lastCanResume;
        private bool lastPauseHadTrackingLoss;
        private bool pauseRequiresSafeStop;
        private string lastPauseFault;
        private Camera pauseCamera;
        private Transform pauseOriginalParent;
        private Vector3 pauseSeatOffset;
        private bool CanResume() => !view.TrackingRecoveryRequired && !view.IsTransitioning &&
            view.LiveTrackingAvailable && (!pauseRequiresSafeStop || vehicleStop.Stopped) &&
            (menuInput.source.DrivingFault == null || (vehicleStop.Stopped && menuInput.source.ReadyAfterFault()));
        public void Resume()
        {
            if (State != FlowState.Paused || !CanResume()) return;
            if (menuInput.source.DrivingFault != null) menuInput.source.AcknowledgeDrivingFault();
            vehicleStop.Resume();
            State = FlowState.Driving;
            UniversityStation.Note("Resume confirmed.");
            panel.Hide();
            DetachPausePanel();
        }

        private Camera PauseViewCamera =>
            view.ActiveMode == VehicleXRMode.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;

        private Transform PauseSeat => view.seatAnchor.seat != null ? view.seatAnchor.seat : view.seatAnchor.transform;

        private void PlacePauseAtView()
        {
            var camera = PauseViewCamera;
            if (pauseCamera == null) pauseOriginalParent = panel.transform.parent;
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
                if (forward.sqrMagnitude < .01f) forward = Vector3.ProjectOnPlane(PauseSeat.forward, Vector3.up);
                if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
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
            // Fit the existing pause header, buttons and settings to narrow monitor viewports.
            float height = 2f * distance * Mathf.Tan(pauseCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            float fit = .94f * Mathf.Min(height / 1040f, height * pauseCamera.aspect / 1600f);
            panel.transform.localScale = Vector3.one * Mathf.Min(panel.theme.worldScale, fit);
        }

        private void LateUpdate()
        {
            if (State != FlowState.Paused || view.IsTransitioning) return;
            if (pauseCamera != PauseViewCamera) PlacePauseAtView();
            else UpdatePausePlacement();
        }

        private void DetachPausePanel()
        {
            if (pauseCamera == null) return;
            panel.transform.SetParent(pauseOriginalParent, true);
            pauseCamera = null;
        }
        public bool CompleteLevel(TerraDrive.Environment.ForestRoute runOut = null, Transform stopTarget = null)
        {
            if (State != FlowState.Driving || CurrentLevel < 0 || vehicleStop == null || !vehicleStop.Begin(runOut, stopTarget))
                return false;
            finishMenuReadyAt = Time.unscaledTimeAsDouble + FinishMenuDelay;
            Store.Complete(CurrentLevel);
            State = FlowState.Finishing;
            stopReported = false;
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
                Option(last ? "ВЫБОР МАРШРУТА" : "СЛЕДУЮЩИЙ МАРШРУТ",
                    () => { if (last) ShowLevels(); else ChooseLevel(next); }, enabled: ready, icon: MenuIcon.Arrow),
                Option("ПОВТОРИТЬ МАРШРУТ", () => Load(gameObject.scene.path), enabled: ready, icon: MenuIcon.Restart),
                Option("В ГЛАВНОЕ МЕНЮ", () => Load(catalog.mainMenuScene), enabled: ready, icon: MenuIcon.Home)
            }, ready ? "" : "Плавное торможение…", layout: MenuLayout.Finish);
            PlaceFinish();
        }
        private void PlaceFinish()
        {
            bool cockpitView = view.ActiveMode != VehicleXRMode.ViewMode.Desktop;
            panel.PlaceFinishAtView(cockpitView ? view.xrCamera : view.desktopCamera, cockpitView);
        }
        private void Update()
        {
            if (TerraDrive.Input.UsbHardwareSetup.IsOpenFor(this)) return;
            if (initialized && State == FlowState.Driving && (menuInput.source.DrivingFault != null || view.TrackingRecoveryRequired))
            {
                var seat = view.GetComponent<DriverSeatAdjustment>();
                if (seat != null && seat.IsAdjusting) seat.Cancel();
                Pause(menuInput.source.DrivingFault ?? "OpenXR tracking lost: " + view.Status);
            }
            if (initialized && State == FlowState.Paused)
            {
                pauseRequiresSafeStop |= view.TrackingRecoveryRequired || menuInput.source.DrivingFault != null;
                if (screen == Screen.Pause && (lastCanResume != CanResume() ||
                    view.TrackingRecoveryRequired != lastPauseHadTrackingLoss || menuInput.source.DrivingFault != lastPauseFault))
                    ShowPause();
            }
            if (initialized && screen == Screen.Settings && shownStereoSettings != stereoSettings && !view.IsTransitioning)
            {
                panel.EndSettingsEdit();
                ShowSettings(panel.Selected);
            }
            if (initialized && screen == Screen.Settings && settingsTab == SettingsTab.Controls && !panel.SettingsEditing &&
                Time.unscaledTime >= statusAfter)
            {
                statusAfter = Time.unscaledTime + .5f;
                panel.SetHelp(InputStatus());
            }
            if (initialized && screen == Screen.Finish && !finishMenuShownReady && FinishOptionsAvailable)
                ShowFinish();
            if (initialized && screen == Screen.Finish && !view.IsTransitioning) PlaceFinish();
            if (!initialized || vehicleStop == null || stopReported || !vehicleStop.Stopped) return;
            stopReported = true;
            if (State == FlowState.Finishing) State = FlowState.Finished;
        }
        public void ReturnFromHardwareSetup()
        {
            settingsTab = SettingsTab.Controls;
            ShowSettings();
        }
        private void FadeIn()
        {
            panel.group.alpha = 0f;
            StartCoroutine(panel.Fade(1f, .28f));
        }

        public void PlaceAtView()
        {
            Camera camera = view.ActiveMode == VehicleXRMode.ViewMode.Desktop ? view.desktopCamera : view.xrCamera;
            Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .1f) forward = camera.transform.forward;
            if (!mainMenu) panel.transform.SetParent(view.seatAnchor.transform, true);
            panel.transform.SetPositionAndRotation(camera.transform.position + forward * panel.theme.cockpitDistance - Vector3.up * .06f,
                Quaternion.LookRotation(forward, Vector3.up));
            panel.MarkManualPlacement();
        }
        private void Message(string title, string text, Screen parent)
        {
            screen = Screen.Message;
            messageParent = parent;
            panel.Show(title, "", text, new[] { Option("НАЗАД", ShowLevels, icon: MenuIcon.Arrow) }, "", layout: MenuLayout.Dialog);
        }
        private void ShowQuit()
        {
            screen = Screen.Quit;
            panel.Show("ВЫЙТИ ИЗ ИГРЫ?", "", "Прогресс и настройки сохраняются автоматически.", new[]
            {
                Option("ДА", () =>
                {
                    Store.Save();
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                }, icon: MenuIcon.Check),
                Option("НЕТ", ShowMain, icon: MenuIcon.Cross)
            }, "", layout: MenuLayout.Dialog);
        }
        private void Back()
        {
            if (screen != Screen.Finish || FinishOptionsAvailable) panel.PlayConfirmation();
            switch (screen)
            {
                case Screen.Main: ShowQuit(); break;
                case Screen.Levels: ReturnFromLevels(); break;
                case Screen.Settings: CloseSettings(); break;
                case Screen.Bindings: Store.Save(); ShowSettings(); break;
                case Screen.Pause: Resume(); break;
                case Screen.Finish: if (FinishOptionsAvailable) ShowLevels(); break;
                case Screen.Message: ShowScreen(messageParent); break;
                case Screen.Quit: ShowMain(); break;
                case Screen.ResetAudio: ShowSettings(SettingsTabCount + 6); break;
            }
        }
        private void ShowScreen(Screen target)
        {
            switch (target)
            {
                case Screen.Main: ShowMain(); break;
                case Screen.Levels: ShowLevels(); break;
                case Screen.Pause: ShowPause(); break;
                case Screen.Finish: ShowFinish(); break;
                default: ShowSettings(); break;
            }
        }
        private void Load(string path)
        {
            if (!mainMenu && State != FlowState.Paused && !FinishOptionsAvailable && !vehicleStop.Stopped) return;
            if (State == FlowState.Paused) DetachPausePanel();
            Store.Save();
            State = FlowState.Loading;
            transfer.Load(path, view, panel);
        }
        private void OnApplicationPause(bool paused) { if (paused && Store != null) Store.Save(); }
        private void OnApplicationQuit() { if (Store != null) Store.Save(); }
        private void OnDestroy()
        {
            graphics.Restore();
            if (view != null)
            {
                view.RenderingModeChanging -= graphics.Restore;
                view.RenderProfileReady -= BeginGraphicsProfile;
            }
            if (menuInput == null) return;
            menuInput.Action -= Handle;
            menuInput.ButtonPressed -= BindPressed;
            panel.BackRequested -= PanelBack;
            panel.SelectedChanged -= OnSettingsSelection;
            panel.SettingsEditEnded -= CommitSetting;
        }
    }
}
