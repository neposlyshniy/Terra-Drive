using System;
using System.Collections;
using TerraDrive.Hardware;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TerraDrive.Game
{
    public sealed partial class GameFlow
    {
        public void Handle(MenuAction action)
        {
            if (!initialized || SceneTransfer.Busy || State == FlowState.Loading || view.IsTransitioning)
            {
                return;
            }
            if (State == FlowState.Driving)
            {
                var seat = view.GetComponent<SeatPosition>();
                if (action == MenuAction.Back && (seat == null || !seat.IsAdjusting))
                {
                    Pause();
                }
                return;
            }
            if (!panel.group.interactable)
            {
                return;
            }

            switch (action)
            {
                case MenuAction.Up:
                    panel.Move(-1);
                    break;
                case MenuAction.Down:
                    panel.Move(1);
                    break;
                case MenuAction.Left:
                case MenuAction.Right:
                    panel.Adjust(action == MenuAction.Left ? -1 : 1);
                    break;
                case MenuAction.Submit:
                    panel.Activate(panel.Selected);
                    if (screen == Screen.Settings)
                    {
                        RefreshSettingsHelp();
                    }

                    break;
                case MenuAction.Back:
                    if (!panel.EndSettingsEdit())
                    {
                        Back();
                    }

                    break;
            }
        }

        private MenuOption Option(string title, Action click, string caption = "", string value = "", bool enabled = true,
            MenuIcon icon = MenuIcon.None)
        {
            return new MenuOption
            {
                title = title,
                caption = caption,
                value = value,
                click = click,
                enabled = enabled,
                icon = icon
            };
        }

        private void PanelBack() => Handle(MenuAction.Back);
        public void ShowMain() => ShowHome(0);
        private void ShowPause() => ShowHome(0);
        private void ShowHome(int selected)
        {
            shownView = view.ActiveMode;
            shownVR = HasVR;
            shownLock = Rig.Locked;
            shownRig = Rig.Enabled;
            shownReady = mainMenu ? !view.TrackingRecoveryRequired : CanResume();
            string device = shownLock || shownVR && !shownRig ? "VR" : "VR + 4DOF";
            string title = shownVR ? "ОТКЛЮЧИТЬ " : "ПОДКЛЮЧИТЬ ";
            var headset = Option(title + device, ToggleVR, icon: MenuIcon.Headset);
            var settings = Option("НАСТРОЙКИ", Settings, icon: MenuIcon.Gear);
            if (mainMenu)
            {
                screen = Screen.Main;
                panel.Show("TERRA DRIVE", "", "", new[]
                {
                    Option("НАЧАТЬ ИГРУ", ShowLevels, enabled: shownReady, icon: MenuIcon.Play),
                    headset,
                    settings,
                    Option("ВЫХОД", ShowQuit, icon: MenuIcon.Power)
                }, HomeStatus(), selected, MenuLayout.Main);
            }
            else
            {
                screen = Screen.Pause;
                panel.Show("ПАУЗА", "", "", new[]
                {
                    Option("ПРОДОЛЖИТЬ", Resume, enabled: shownReady, icon: MenuIcon.Play),
                    headset,
                    settings,
                    Option("ПЕРЕЗАПУСТИТЬ", () => Load(gameObject.scene.path), icon: MenuIcon.Restart),
                    Option("В ГЛАВНОЕ МЕНЮ", () => Load(catalog.mainMenuScene), icon: MenuIcon.Home)
                }, HomeStatus(), selected, MenuLayout.Buttons, centerButtonStack: true);
            }
        }

        private string HomeStatus()
        {
            string hint = view.Status;
            if (view.TrackingRecoveryRequired)
            {
                hint = "Потерян трекинг. Наденьте шлем или отключите VR.";
            }
            else if (!mainMenu && pauseRequiresSafeStop && !vehicleStop.Stopped)
            {
                hint = "Дождитесь остановки машины.";
            }
            else if (!mainMenu && menuInput.source.DrivingFault != null)
            {
                var source = menuInput.source;
                hint = source.DrivingFault;
                if (shownReady)
                {
                    hint = source.WheelAvailable ? "Можно продолжить." : "Можно продолжить с клавиатуры.";
                }
                else if (source.WheelAvailable)
                {
                    hint = "Отпустите газ и верните руль и рычаг в центр.";
                }
            }
            if (hint == "Шлем подключён" && menuInput.UseWheel)
            {
                hint = menuInput.source.WheelAvailable ? "Крестовина · A выбор · B назад" : "Шлем подключён · Нет MOZA";
            }
            if (!Rig.Enabled && !Rig.Locked)
            {
                if (hint != "Монитор")
                {
                    return hint;
                }
                if (!mainMenu)
                {
                    return "";
                }
                if (menuInput.UseWheel)
                {
                    return "Крестовина   •   A  выбрать   •   B  назад";
                }
                return "Стрелки   •   Enter  выбрать   •   Esc  назад или пауза";
            }
            if (Rig.Enabled && hint.Length < 33)
            {
                hint += "   ·   Ctrl+Shift+F12 — стоп";
            }
            if (mainMenu && Rig.Enabled)
            {
                return hint + "\n4DOF включится в начале заезда";
            }
            return hint + "\n" + Rig.Status;
        }

        private void ToggleVR()
        {
            if (!initialized || SceneTransfer.Busy || (screen != Screen.Main && screen != Screen.Pause))
            {
                return;
            }
            if (!view.IsTransitioning && panel.group.interactable && panel.Visible)
            {
                StartCoroutine(SwitchView());
            }
        }

        private IEnumerator SwitchView()
        {
            bool disconnect = HasVR;
            Rig.Enabled = false;
            if (!mainMenu)
            {
                pauseRequiresSafeStop = true;
            }

            panel.group.interactable = false;
            panel.SetHelp(disconnect ? "Отключаем VR…" : "Подключаем VR. Наденьте шлем и проверьте Quest Link.");
            yield return null;
            view.RequestMode(disconnect ? VrView.ViewMode.Desktop : VrView.ViewMode.VirtualReality);
            while (view.IsTransitioning)
            {
                yield return null;
            }
            SelectVrControls();
            if (!disconnect && view.ActiveMode == VrView.ViewMode.VirtualReality &&
                view.LiveTrackingAvailable && !view.TrackingRecoveryRequired && !Rig.Locked)
            {
                Rig.Enabled = true;
            }
            RefreshView(1);
        }

        private void RefreshView(int selected)
        {
            if (mainMenu)
            {
                panel.ConfigureScene(true, view.desktopCamera.transform);
                if (view.ActiveMode != VrView.ViewMode.Desktop)
                {
                    PlaceAtView();
                }
            }
            else
            {
                PlacePauseAtView();
            }
            ShowHome(selected);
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
                string state = Store.IsCompleted(i) ? "ПРОЙДЕН" : "";
                if (unlocked && !level.HasScene)
                {
                    state = "В РАЗРАБОТКЕ";
                }

                options[i] = Option(level.title, () => ChooseLevel(index), level.description, state, enabled: unlocked);
                options[i].number = (i + 1).ToString("00");
                options[i].locked = !unlocked;
            }
            panel.Show("ВЫБОР МАРШРУТА", "", "", options, "", layout: MenuLayout.Routes);
        }

        public void ChooseLevel(int index)
        {
            if (index < 0 || index >= catalog.levels.Length)
            {
                return;
            }
            if (!Store.Unlocked(index))
            {
                Message("МАРШРУТ ЗАКРЫТ", "Сначала завершите предыдущий маршрут.");
                return;
            }
            var level = catalog.levels[index];
            if (!level.HasScene)
            {
                Message("Маршрут в разработке", level.title + " уже открыт. Игровая сцена появится в следующем обновлении.");
                return;
            }
            Load(level.scenePath);
        }

        private void ReturnFromLevels()
        {
            if (mainMenu)
            {
                ShowMain();
            }
            else if (FinishOptionsAvailable)
            {
                ShowFinish();
            }
            else
            {
                ShowPause();
            }
        }

        private void Message(string title, string text)
        {
            messageParent = screen;
            screen = Screen.Message;
            panel.Show(title, "", text, new[] { Option("НАЗАД", () => ShowScreen(messageParent), icon: MenuIcon.Arrow) }, "",
                layout: MenuLayout.Dialog);
        }

        private void ShowQuit()
        {
            screen = Screen.Quit;
            panel.Show("ВЫЙТИ ИЗ ИГРЫ?", "", "Прогресс и настройки сохраняются автоматически.", new[] { Option("ДА", () =>
            {
                Store.Save();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }, icon: MenuIcon.Check), Option("НЕТ", ShowMain, icon: MenuIcon.Cross) }, "", layout: MenuLayout.Dialog);
        }

        private void Back()
        {
            if (screen != Screen.Finish || FinishOptionsAvailable)
            {
                panel.PlayConfirmation();
            }

            switch (screen)
            {
                case Screen.Main:
                    ShowQuit();
                    break;
                case Screen.Levels:
                    ReturnFromLevels();
                    break;
                case Screen.Settings:
                    CloseSettings();
                    break;
                case Screen.Pause:
                    Resume();
                    break;
                case Screen.Finish:
                    if (FinishOptionsAvailable)
                    {
                        ShowLevels();
                    }

                    break;
                case Screen.Message:
                    ShowScreen(messageParent);
                    break;
                case Screen.Quit:
                    ShowMain();
                    break;
                case Screen.ResetAudio:
                    ShowSettings(SettingsTabCount + 6);
                    break;
            }
        }

        private void ShowScreen(Screen target)
        {
            switch (target)
            {
                case Screen.Main:
                    ShowMain();
                    break;
                case Screen.Levels:
                    ShowLevels();
                    break;
                case Screen.Pause:
                    ShowPause();
                    break;
                case Screen.Finish:
                    ShowFinish();
                    break;
                default:
                    ShowSettings();
                    break;
            }
        }

        private void Load(string path)
        {
            if (SceneTransfer.Busy || view.IsTransitioning || !panel.group.interactable)
            {
                return;
            }
            if (!mainMenu && State != FlowState.Paused && !FinishOptionsAvailable)
            {
                return;
            }
            if (!Application.CanStreamedLevelBeLoaded(path))
            {
                Message("МАРШРУТ НЕДОСТУПЕН", "Сцена отсутствует в сборке.");
                return;
            }
            if (State == FlowState.Paused)
            {
                DetachPausePanel();
            }

            panel.group.interactable = false;
            Store.Save();
            State = FlowState.Loading;
            transfer.Load(path, view, panel);
        }
    }
}
