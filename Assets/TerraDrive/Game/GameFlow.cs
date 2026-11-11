using System;
using System.Collections;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerraDrive.Game
{
    public sealed class GameFlow : MonoBehaviour
    {
        public enum FlowState { MainMenu, Driving, Pausing, Paused, Finishing, Finished, Loading }
        private enum Screen { Main, Levels, Settings, Bindings, Pause, Finish, Message, Quit }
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
        private Screen screen, settingsParent, messageParent;
        private int bindingCapture = -1;
        private bool initialized, stopReported;
        private float statusAfter;
        private readonly string[] actions = { "Вверх", "Вниз", "Влево", "Вправо", "Подтверждение", "Назад / пауза" };
        private const string Help = "↑ ↓ — выбор     Enter — подтвердить     Esc — назад";

        private IEnumerator Start()
        {
            SceneTransfer.SceneReady();
            Store = new GameSave(GameSave.ActiveProfile);
            CurrentLevel = catalog.FindScene(gameObject.scene.path);
            menuInput.Action += Handle;
            menuInput.ButtonPressed += BindPressed;
            menuInput.Configure(Store.Data.menuButtons);
            ApplySettings();
            State = mainMenu ? FlowState.MainMenu : FlowState.Driving;
            if (mainMenu) ShowMain();
            else { panel.UseCockpitMaterial(); panel.Hide(); }
            initialized = true;
            if (mainMenu) FadeIn();
            // The existing XR owner completes its own initialization first.
            yield return null;
            yield return null;
            while (view.IsTransitioning) yield return null;
            if (SceneTransfer.PreferredView.HasValue && view.ActiveMode != SceneTransfer.PreferredView.Value)
                view.RequestMode(SceneTransfer.PreferredView.Value);
        }

        public void ReloadProfile(string profile)
        {
            GameSave.ActiveProfile = profile;
            Store = new GameSave(profile);
            menuInput.Configure(Store.Data.menuButtons);
            ApplySettings();
            if (mainMenu) ShowMain();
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

        private MenuOption Option(string title, Action click, string caption = "", string value = "", bool enabled = true) =>
            new MenuOption { title = title, caption = caption, value = value, click = click, enabled = enabled };

        public void ShowMain()
        {
            screen = Screen.Main;
            panel.Show("TERRA DRIVE", "OFF-ROAD • VR EXPERIENCE", "Выберите маршрут. Почувствуйте дорогу.", new[]
            {
                Option("Начать игру", ShowLevels, "Лесные маршруты и новые испытания", "01"),
                Option("Настройки", () => Settings(Screen.Main), "Звук, управление и размещение меню", "02"),
                Option("Выход", ShowQuit, "Завершить сеанс", "03")
            }, Help);
        }

        public void ShowLevels()
        {
            screen = Screen.Levels;
            var options = new MenuOption[catalog.levels.Length + 1];
            for (int i = 0; i < catalog.levels.Length; i++)
            {
                int index = i;
                var level = catalog.levels[i];
                bool unlocked = Store.Unlocked(i);
                string state = !unlocked ? "ЗАКРЫТ" : level.HasScene ? Store.Data.completed[i] ? "ПРОЙДЕН" : "ДОСТУПЕН" : "В РАЗРАБОТКЕ";
                options[i] = Option($"{i + 1:00}   {level.title}", () => ChooseLevel(index),
                    unlocked ? level.description : "Откроется после предыдущего маршрута", state, unlocked);
            }
            options[options.Length - 1] = Option("Назад", ReturnFromLevels);
            panel.Show("Маршруты", "TERRA DRIVE / ВЫБОР УРОВНЯ", "Каждый маршрут открывает следующий.", options, Help);
        }

        public void ChooseLevel(int index)
        {
            if (index < 0 || index >= catalog.levels.Length || !Store.Unlocked(index)) return;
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
            else if (State == FlowState.Finished) ShowFinish();
            else ShowPause();
        }
        private void Settings(Screen parent) { settingsParent = parent; ShowSettings(); }
        private void ShowSettings()
        {
            screen = Screen.Settings;
            var master = Option("Общая громкость", null, "← → — изменить", Mathf.RoundToInt(Store.Data.masterVolume * 100) + "%");
            master.progress = Store.Data.masterVolume;
            master.adjust = n => { Store.Data.masterVolume = Mathf.Clamp01(Store.Data.masterVolume + n * .05f); ApplySettings(); RefreshSettings(0); };
            var engine = Option("Громкость двигателя", null, "← → — изменить", Mathf.RoundToInt(Store.Data.engineVolume * 100) + "%");
            engine.progress = Store.Data.engineVolume;
            engine.adjust = n => { Store.Data.engineVolume = Mathf.Clamp01(Store.Data.engineVolume + n * .05f); ApplySettings(); RefreshSettings(1); };
            var mode = Option("Источник управления", () => ChangeMode(1), "← → — Keyboard / Auto / MOZA", ModeName(Store.Data.controlMode));
            mode.adjust = ChangeMode;
            panel.Show("Настройки", "TERRA DRIVE / ПАРАМЕТРЫ", "Настройки сохраняются для следующих запусков.", new[]
            {
                master, engine, mode,
                Option("Кнопки меню MOZA", ShowBindings, "Назначьте кнопки своего руля"),
                Option("Разместить меню перед взглядом", () => { PlaceAtView(); panel.SetHelp("Панель размещена. Отслеживание головы продолжает работать."); },
                    "Для удобного положения панели в VR"),
                Option("Назад", CloseSettings, "Сохранить и вернуться")
            }, InputStatus());
        }
        private static string ModeName(int mode) => mode == 0 ? "Keyboard" : mode == 1 ? "Auto" : "MOZA";
        private void RefreshSettings(int row) { ShowSettings(); panel.Move(0); for (int i = 0; i < row; i++) panel.Move(1); }
        private void ChangeMode(int change)
        {
            Store.Data.controlMode = (Store.Data.controlMode + change + 3) % 3;
            ApplySettings();
            RefreshSettings(2);
        }
        public void ApplySettings()
        {
            AudioListener.volume = Store.Data.masterVolume;
            var audio = vehicleStop != null ? vehicleStop.vehicle.GetComponentInChildren<BuggyEngineAudio>() : null;
            if (audio != null) audio.UserVolume = Store.Data.engineVolume;
            if (menuInput.source != null)
                menuInput.source.Mode = Store.Data.controlMode == 0 ? DrivingInputMode.Keyboard
                    : Store.Data.controlMode == 1 ? DrivingInputMode.Auto : DrivingInputMode.MOZA;
        }
        private string InputStatus()
        {
            var source = menuInput.source;
            return source == null ? Help : "Источник: " + source.Selected + "  •  " + source.SdkStatus + "\n← → — изменить     Esc — сохранить и вернуться";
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
                var option = Option(actions[i], () => Capture(index), "Enter — назначить, ← — очистить",
                    number == 0 ? "НЕ НАЗНАЧЕНО" : "#" + number);
                option.adjust = n => { if (n < 0) SetBinding(index, 0); };
                options[i] = option;
            }
            options[6] = Option("Назад", () => { Store.Save(); ShowSettings(); });
            panel.Show("Кнопки руля", "TERRA DRIVE / MOZA", "Номера зависят от модели и прошивки руля.", options,
                "Используется существующий поток кнопок MOZA.\nДля назначения выберите Auto или MOZA в настройках.");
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
            panel.SetHelp("Нажмите кнопку руля для действия «" + actions[index] + "». Esc — отмена.");
        }
        private void BindPressed(int number) { if (bindingCapture >= 0) SetBinding(bindingCapture, number); }
        private void SetBinding(int index, int number)
        {
            for (int i = 0; i < 6; i++)
                if (i != index && number != 0 && menuInput.Buttons[i] == number)
                { panel.SetHelp("Эта кнопка уже назначена. Выберите другую или очистите прежнее действие."); return; }
            var values = (int[])menuInput.Buttons.Clone();
            values[index] = number;
            Store.Data.menuButtons = values;
            menuInput.Capturing = false;
            bindingCapture = -1;
            menuInput.Configure(values);
            ShowBindings();
            for (int i = 0; i < index; i++) panel.Move(1);
        }

        public void Pause()
        {
            if (vehicleStop == null || !vehicleStop.Begin()) return;
            State = FlowState.Pausing;
            stopReported = false;
            PlaceAtView();
            ShowPause();
            FadeIn();
        }
        private void ShowPause()
        {
            screen = Screen.Pause;
            bool ready = vehicleStop.Stopped;
            panel.Show("Пауза", "TERRA DRIVE / ЛЕСНАЯ ДОЛИНА", ready ? "Маршрут ждёт вас." : "Плавное торможение…", new[]
            {
                Option("Продолжить", Resume, "", "", ready),
                Option("Настройки", () => Settings(Screen.Pause)),
                Option("Перезапустить уровень", () => Load(gameObject.scene.path), "", "", ready),
                Option("Главное меню", () => Load(catalog.mainMenuScene), "", "", ready)
            }, ready ? Help : "Дождитесь остановки багги. Движения головы доступны.");
        }
        public void Resume()
        {
            if (State != FlowState.Paused || !vehicleStop.Stopped) return;
            vehicleStop.Resume();
            State = FlowState.Driving;
            panel.Hide();
        }
        public bool CompleteLevel()
        {
            if (State != FlowState.Driving || !vehicleStop.Begin()) return false;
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
            bool ready = vehicleStop.Stopped;
            bool last = next >= catalog.levels.Length;
            panel.Show("Маршрут завершён!", "TERRA DRIVE / ФИНИШ",
                catalog.levels[CurrentLevel].title + (ready ? "\nПрогресс сохранён." : "\nПлавное торможение…"), new[]
            {
                Option(last ? "Выбор уровня" : catalog.levels[next].HasScene ? "Следующий уровень" : "Следующий уровень в разработке",
                    () => { if (last) ShowLevels(); else ChooseLevel(next); }, "", "", ready),
                Option("Повторить уровень", () => Load(gameObject.scene.path), "", "", ready),
                Option("Главное меню", () => Load(catalog.mainMenuScene), "", "", ready)
            }, ready ? Help : "Дождитесь остановки багги. Прогресс уже записан.");
        }
        private void Update()
        {
            if (initialized && screen == Screen.Settings && Time.unscaledTime >= statusAfter)
            {
                statusAfter = Time.unscaledTime + .5f;
                panel.SetHelp(InputStatus());
            }
            if (!initialized || vehicleStop == null || stopReported || !vehicleStop.Stopped) return;
            stopReported = true;
            if (State == FlowState.Pausing) State = FlowState.Paused;
            if (State == FlowState.Finishing) State = FlowState.Finished;
            if (screen == Screen.Pause) ShowPause();
            if (screen == Screen.Finish) ShowFinish();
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
            panel.transform.SetPositionAndRotation(camera.transform.position + forward * 1.9f - Vector3.up * .12f,
                Quaternion.LookRotation(forward, Vector3.up));
        }
        private void Message(string title, string text, Screen parent)
        {
            screen = Screen.Message;
            messageParent = parent;
            panel.Show(title, "TERRA DRIVE", text, new[] { Option("К выбору маршрута", ShowLevels) }, Help);
        }
        private void ShowQuit()
        {
            screen = Screen.Quit;
            panel.Show("Завершить сеанс?", "TERRA DRIVE", "Настройки и прогресс будут сохранены.", new[]
            {
                Option("Остаться", ShowMain),
                Option("Выйти из игры", () =>
                {
                    Store.Save();
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                })
            }, Help);
        }
        private void Back()
        {
            switch (screen)
            {
                case Screen.Main: ShowQuit(); break;
                case Screen.Levels: ReturnFromLevels(); break;
                case Screen.Settings: CloseSettings(); break;
                case Screen.Bindings: Store.Save(); ShowSettings(); break;
                case Screen.Pause: Resume(); break;
                case Screen.Finish: break;
                case Screen.Message: ShowScreen(messageParent); break;
                case Screen.Quit: ShowMain(); break;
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
            if (!mainMenu && !vehicleStop.Stopped) return;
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
        }
    }
}
