using System;
using System.Collections;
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
        private int bindingCapture = -1, settingsTab;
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
            panel.ConfigureScene(mainMenu, view.desktopCamera.transform);
            panel.ConfigureFeedback(transform);
            menuInput.source.ProtectDriving = !mainMenu;
            ConfigureMenuButtons();
            ApplySettings();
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
            // The existing XR owner completes its own initialization first.
            yield return null;
            yield return null;
            while (view.IsTransitioning) yield return null;
            if (SceneTransfer.PreferredView.HasValue && view.ActiveMode != SceneTransfer.PreferredView.Value)
            {
                if (!mainMenu && SceneTransfer.PreferredView == VehicleXRMode.ViewMode.VirtualReality)
                    view.RequireTrackingRecovery();
                view.RequestMode(SceneTransfer.PreferredView.Value);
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
            if (!initialized || SceneTransfer.Busy || State == FlowState.Loading) return;
            if (State == FlowState.Driving)
            {
                var seat = view.GetComponent<DriverSeatAdjustment>();
                if (seat != null && seat.IsAdjusting) return;
                if (action == MenuAction.Back) Pause();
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
                case MenuAction.Submit: panel.Activate(panel.Selected); break;
                case MenuAction.Back: Back(); break;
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
        private void Settings(Screen parent) { settingsParent = parent; settingsTab = 0; ShowSettings(); }
        private void ShowSettings(int selected = 3)
        {
            screen = Screen.Settings;
            var options = new System.Collections.Generic.List<MenuOption>();
            var titles = new[] { "ЗВУК", "УПРАВЛЕНИЕ", "VR" };
            var icons = new[] { MenuIcon.Speaker, MenuIcon.Gamepad, MenuIcon.Headset };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var tab = Option(titles[i], () => { settingsTab = index; ShowSettings(); }, icon: icons[i]);
                tab.section = true; tab.activeSection = settingsTab == i;
                tab.adjust = n => { settingsTab = (index + n + 3) % 3; ShowSettings(); };
                options.Add(tab);
            }
            if (settingsTab == 0)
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
            else if (settingsTab == 1)
            {
                var mode = Option("Источник управления", () => ChangeMode(1),
                    HardwareControlLabels.Action(menuInput.Buttons[4], "сменить источник"), ModeName(Store.Data.controlMode));
                mode.adjust = ChangeMode;
                options.Add(mode);
                options.Add(Option("Кнопки меню MOZA", ShowBindings, "Назначить кнопки своего руля"));
            }
            else options.Add(Option("Меню перед взглядом", () => { PlaceAtView(); panel.SetHelp("Положение панели обновлено."); }, "Изменяется только положение меню"));
            string help = settingsTab == 1 ? InputStatus() : settingsTab == 0
                ? HardwareControlLabels.Horizontal(menuInput.Buttons, "изменить громкость") : "";
            panel.Show("НАСТРОЙКИ", "", "", options.ToArray(), help, selected, MenuLayout.Settings);

            void Volume(string title, float volume, Action<float> apply)
            {
                int index = options.Count;
                var slider = Option(title, null, value: Mathf.RoundToInt(volume * 100f) + "%");
                slider.progress = volume;
                slider.adjust = change =>
                {
                    apply(Mathf.Clamp01(volume + change * .05f));
                    ApplyAudioSettings();
                    Store.Save();
                    ShowSettings(index);
                };
                options.Add(slider);
            }
        }
        private void ConfirmAudioReset()
        {
            screen = Screen.ResetAudio;
            panel.Show("СБРОСИТЬ ЗВУК?", "", "Все уровни громкости вернутся к исходным значениям.", new[]
            {
                Option("СБРОСИТЬ", () => { Store.ResetAudio(); ApplyAudioSettings(); ShowSettings(); }, icon: MenuIcon.Check),
                Option("ОТМЕНА", () => ShowSettings(9), icon: MenuIcon.Cross)
            }, "", 1, MenuLayout.Dialog);
        }
        private static string ModeName(int mode) => mode == 0 ? "Клавиатура" : mode == 1 ? "Авто" : "MOZA";
        private void RefreshSettings(int row) => ShowSettings(3 + row);
        private void ChangeMode(int change)
        {
            Store.Data.controlMode = (Store.Data.controlMode + change + 3) % 3;
            ApplySettings();
            RefreshSettings(0);
        }
        public void ApplySettings()
        {
            ApplyAudioSettings();
            if (menuInput.source != null)
            {
                var shared=SimulatorControls.Current;
                menuInput.source.calibration=shared.calibration;menuInput.source.backend=shared.backend;
            }
            if (menuInput.source != null)
                menuInput.source.Mode = Store.Data.controlMode == 0 ? DrivingInputMode.Keyboard
                    : Store.Data.controlMode == 1 ? DrivingInputMode.Auto : DrivingInputMode.MOZA;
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
                selected += " · отпустите педали и центрируйте руль";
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
                var caption = HardwareControlLabels.Join("  ·  ", HardwareControlLabels.Action(menuInput.Buttons[4], "назначить"),
                    HardwareControlLabels.Action(menuInput.Buttons[2], "очистить"));
                var option = Option(actions[i], () => Capture(index), caption,
                    number == 0 ? "НЕ НАЗНАЧЕНО" : "#" + number);
                option.adjust = n => { if (n < 0) SetBinding(index, 0); };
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
                HardwareControlLabels.Action(menuInput.Buttons[5], "отмена")));
        }
        private void BindPressed(int number) { if (bindingCapture >= 0) SetBinding(bindingCapture, number); }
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

        public void Pause()
        {
            if (State != FlowState.Driving || vehicleStop == null || !vehicleStop.Begin()) return;
            State = FlowState.Pausing;
            stopReported = false;
            PlaceAtView();
            ShowPause();
            FadeIn();
        }
        private void ShowPause()
        {
            screen = Screen.Pause;
            bool stopped = vehicleStop.Stopped;
            var source = menuInput.source;
            bool ready = stopped && CanResume();
            string help = view.TrackingRecoveryRequired ? "Потерян VR-трекинг. Восстановите подключение шлема." :
                source.DrivingFault != null ? source.DrivingFault + (ready ? " Можно продолжить." : " Отпустите педали и верните оси в центр.") :
                stopped ? "" : "Плавное торможение…";
            panel.Show("ПАУЗА", "", "", new[]
            {
                Option("ПРОДОЛЖИТЬ", Resume, enabled: ready, icon: MenuIcon.Play),
                Option("НАСТРОЙКИ", () => Settings(Screen.Pause), icon: MenuIcon.Gear),
                Option("ПЕРЕЗАПУСТИТЬ", () => Load(gameObject.scene.path), enabled: stopped, icon: MenuIcon.Restart),
                Option("В ГЛАВНОЕ МЕНЮ", () => Load(catalog.mainMenuScene), enabled: stopped, icon: MenuIcon.Home)
            }, help, layout: MenuLayout.Buttons);
            lastCanResume = ready;
            lastPauseHadTrackingLoss = view.TrackingRecoveryRequired;
            lastPauseFault = source.DrivingFault;
            lastPauseView = view.ActiveMode;
        }
        private bool lastCanResume;
        private bool lastPauseHadTrackingLoss;
        private string lastPauseFault;
        private VehicleXRMode.ViewMode lastPauseView;
        private bool CanResume() => !view.TrackingRecoveryRequired && !view.IsTransitioning &&
            view.LiveTrackingAvailable && (menuInput.source.DrivingFault == null || menuInput.source.ReadyAfterFault());
        public void Resume()
        {
            if (State != FlowState.Paused || !vehicleStop.Stopped || !CanResume()) return;
            if (menuInput.source.DrivingFault != null) menuInput.source.AcknowledgeDrivingFault();
            vehicleStop.Resume();
            State = FlowState.Driving;
            panel.Hide();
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
            panel.PlaceFinishAtView(view.ActiveMode == VehicleXRMode.ViewMode.Desktop ? view.desktopCamera : view.xrCamera);
        }
        private void Update()
        {
            if (initialized && State == FlowState.Driving && (menuInput.source.DrivingFault != null || view.TrackingRecoveryRequired))
            {
                var seat = view.GetComponent<DriverSeatAdjustment>();
                if (seat != null && seat.IsAdjusting) seat.Cancel();
                Pause();
            }
            if (initialized && State == FlowState.Paused && screen == Screen.Pause &&
                (lastCanResume != CanResume() || view.TrackingRecoveryRequired != lastPauseHadTrackingLoss ||
                menuInput.source.DrivingFault != lastPauseFault || view.ActiveMode != lastPauseView))
            {
                if (view.ActiveMode != lastPauseView) PlaceAtView();
                ShowPause();
            }
            if (initialized && screen == Screen.Settings && settingsTab == 1 && Time.unscaledTime >= statusAfter)
            {
                statusAfter = Time.unscaledTime + .5f;
                panel.SetHelp(InputStatus());
            }
            if (initialized && screen == Screen.Finish && !finishMenuShownReady && FinishOptionsAvailable)
                ShowFinish();
            if (!initialized || vehicleStop == null || stopReported || !vehicleStop.Stopped) return;
            stopReported = true;
            if (State == FlowState.Pausing) State = FlowState.Paused;
            if (State == FlowState.Finishing) State = FlowState.Finished;
            if (screen == Screen.Pause) ShowPause();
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
                case Screen.ResetAudio: ShowSettings(9); break;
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
            if (!mainMenu && !FinishOptionsAvailable && !vehicleStop.Stopped) return;
            Store.Save();
            State = FlowState.Loading;
            transfer.Load(path, view, panel);
        }
        private void OnApplicationPause(bool paused) { if (paused && Store != null) Store.Save(); }
        private void OnApplicationQuit() { if (Store != null) Store.Save(); }
        private void OnDestroy()
        {
            if (menuInput == null) return;
            menuInput.Action -= Handle;
            menuInput.ButtonPressed -= BindPressed;
            panel.BackRequested -= PanelBack;
        }
    }
}
