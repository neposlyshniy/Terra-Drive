using System;
using System.Collections.Generic;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Hardware;
using TerraDrive.Input.Moza;
using TerraDrive.VR;
using UnityEngine;

namespace TerraDrive.Game
{
    public sealed partial class GameFlow
    {
        private enum SettingsTab
        {
            Audio,
            Controls,
            Graphics,
            VR
        }

        private const int SettingsTabCount = 4;
        private SettingsTab settingsTab;
        private readonly GameGraphics graphics = new();
        private bool stereoSettings, shownStereoSettings;
        private string testResult;
        private float testUntil;
        private void Settings()
        {
            settingsTab = SettingsTab.Audio;
            ShowSettings();
        }

        private void OnSettingsSelection(int index)
        {
            if (screen != Screen.Settings || index >= SettingsTabCount || index == (int)settingsTab)
            {
                return;
            }
            settingsTab = (SettingsTab)index;
            ShowSettings(index);
        }

        private void ShowSettings(int selected = SettingsTabCount)
        {
            screen = Screen.Settings;
            shownStereoSettings = stereoSettings;
            var options = new List<MenuOption>();
            var titles = new[]
            {
                "ЗВУК",
                "УПРАВЛЕНИЕ",
                "ГРАФИКА",
                "VR"
            };
            var icons = new[]
            {
                MenuIcon.Speaker,
                MenuIcon.Gamepad,
                MenuIcon.Gear,
                MenuIcon.Headset
            };
            for (int i = 0; i < SettingsTabCount; i++)
            {
                int index = i;
                var tab = Option(titles[i], () => OnSettingsSelection(index), icon: icons[i]);
                tab.section = true;
                tab.activeSection = (int)settingsTab == i;
                options.Add(tab);
            }

            switch (settingsTab)
            {
                case SettingsTab.Audio:
                    AddAudio(options);
                    break;
                case SettingsTab.Controls:
                    AddControls(options);
                    break;
                case SettingsTab.Graphics:
                    AddGraphicsOptions(options);
                    break;
                case SettingsTab.VR:
                    bool inVR = view.ActiveMode != VrView.ViewMode.Desktop;
                    options.Add(Option("Центрировать взгляд", CenterView, "Смотрите прямо перед собой", enabled: inVR));
                    options.Add(Option("Меню перед взглядом", MoveMenu));
                    break;
            }
            panel.Show("НАСТРОЙКИ", "", "", options.ToArray(), "", selected, MenuLayout.Settings);
            RefreshSettingsHelp();
        }

        private void AddAudio(List<MenuOption> options)
        {
            var data = Store.Data;
            Volume("Общая громкость", data.masterVolume, value => data.masterVolume = value);
            Volume("Двигатель", data.engineVolume, value => data.engineVolume = value);
            Volume("Окружающая среда", data.environmentVolume, value => data.environmentVolume = value);
            Volume("Дорожное покрытие", data.surfaceVolume, value => data.surfaceVolume = value);
            Volume("Фоновая музыка", data.musicVolume, value => data.musicVolume = value);
            Volume("Интерфейс", data.interfaceVolume, value => data.interfaceVolume = value);
            options.Add(Option("Сбросить настройки звука", ConfirmAudioReset));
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

        private void AddControls(List<MenuOption> options)
        {
            string modeName = Store.Data.controlMode switch
            {
                0 => "Клавиатура",
                2 => "MOZA",
                _ => "Авто"
            };
            var mode = Option("Источник управления", null, value: modeName);
            mode.adjust = ChangeMode;
            options.Add(mode);
            int row = options.Count;
            var vest = Option("Сила отклика жилета", null, value: VestFeedback.Level + "%");
            vest.progress = VestFeedback.Level / 100f;
            vest.adjust = step =>
            {
                testUntil = 0f;
                VestFeedback.ChangeLevel(step);
                ShowSettings(row);
            };
            vest.setProgress = value =>
            {
                int step = Mathf.RoundToInt(value * 3f) - Mathf.RoundToInt(vest.progress * 3f);
                if (step != 0)
                {
                    vest.adjust(step);
                }
            };
            options.Add(vest);
            options.Add(Option("Проверить жилет", TestVest, "Короткий импульс с выбранной силой"));
        }

        private void TestVest()
        {
            if (VestFeedback.Level == 0)
            {
                testResult = "Для проверки увеличьте силу отклика.";
            }
            else if (VestFeedback.Test())
            {
                testResult = "Тест отправлен. Проверьте отклик жилета.";
            }
            else
            {
                testResult = VestFeedback.Status;
            }
            testUntil = Time.unscaledTime + 2f;
            RefreshSettingsHelp();
        }

        private void CenterView()
        {
            view.RecenterSeatedView();
            MoveMenu();
        }

        private void MoveMenu()
        {
            if (mainMenu)
            {
                PlaceAtView();
            }
            else
            {
                PlacePauseAtView();
            }
        }

        private void AddGraphicsOptions(List<MenuOption> options)
        {
            var data = Store.Data.graphics;
            var quality = new[]
            {
                "Низкое",
                "Среднее",
                "Высокое",
                "Ультра"
            };
            Choice("Общее качество", data.preset, quality, selected =>
            {
                if (selected >= 0)
                {
                    data.SetPreset(selected, stereoSettings);
                    return;
                }

                Store.Data.graphics = new GameGraphicsSettings
                {
                    vsync = data.vsync,
                    fps = data.fps,
                    antialiasing = stereoSettings ? data.antialiasing : -1,
                    renderScale = stereoSettings ? data.renderScale : -1
                };
            }, isPreset: true);
            Choice("Качество теней", data.shadows, new[] { "512", "1024", "2048", "4096" }, n => data.shadows = n);
            Choice("Дальность теней", data.shadowDistance, new[] { "20 м", "35 м", "50 м", "80 м" },
                n => data.shadowDistance = n);
            Choice("Качество текстур", data.textures, new[] { "25%", "50%", "100%" }, n => data.textures = n);
            Choice("Сглаживание", data.antialiasing, new[] { "Выкл.", "MSAA ×2", "MSAA ×4" }, n => data.antialiasing = n,
                desktopOnly: true);
            Choice("Дальность объектов", data.objectDistance, new[] { "55%", "80%", "100%", "125%" },
                n => data.objectDistance = n);
            Choice("Растительность", data.vegetation, quality, n => data.vegetation = n);
            Choice("Масштаб рендеринга", data.renderScale, new[] { "65%", "80%", "100%", "120%" }, n => data.renderScale = n,
                desktopOnly: true);
            Choice("Вертикальная синхронизация", data.vsync, new[] { "Выкл.", "Вкл." }, n => data.vsync = n,
                desktopOnly: true, isDisplay: true);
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
                var label = GameGraphicsSettings.Value(current, values, "По умолчанию");
                if (!enabled)
                {
                    label = "Профиль VR";
                }
                else if (current == -2)
                {
                    label = "Свои настройки";
                }
                var option = Option(title, null, !enabled ? "" : caption, label, enabled);
                int row = options.Count;
                if (enabled)
                {
                    option.adjust = direction =>
                    {
                        int count = values.Length + 1;
                        int next = (Mathf.Max(-1, current) + 1 + direction + count) % count - 1;
                        set(next);
                        if (!isPreset && !isDisplay)
                        {
                            data.preset = -2;
                        }
                        graphics.Apply(Store.Data.graphics);
                        ShowSettings(row);
                    };
                }
                options.Add(option);
            }
        }

        private void RefreshSettingsHelp()
        {
            if (panel.SettingsEditing)
            {
                string back = menuInput.UseWheel ? "B — сохранить" : "Esc — сохранить";
                panel.SetHelp("Влево / вправо — изменить  ·  " + back);
                return;
            }
            if (settingsTab == SettingsTab.Controls)
            {
                string vest = Time.unscaledTime < testUntil ? testResult : VestFeedback.Status;
                panel.SetHelp(InputStatus() + "\n" + vest);
                return;
            }
            if (settingsTab == SettingsTab.VR)
            {
                string hint = menuInput.UseWheel ? "VR + 4DOF в главном меню и на паузе." :
                    "F8 · VR + 4DOF в главном меню и на паузе.";
                if (view.ActiveMode == VrView.ViewMode.VirtualReality)
                {
                    hint = view.PerformanceSummary;
                }
                panel.SetHelp(view.Status + "\n" + hint);
                return;
            }
            panel.SetHelp("");
        }

        private string InputStatus()
        {
            var source = menuInput.source;
            if (source.Mode == DrivingInputMode.Keyboard)
            {
                return "Клавиатура · WASD — движение · F / N / B — передачи";
            }
            if (!source.WheelAvailable)
            {
                if (menuInput.UseWheel)
                {
                    return "Нет сигнала MOZA. Проверьте подключение руля.";
                }
                return source.Mode == DrivingInputMode.Auto ? "Руль не найден · Активна клавиатура" : "Подключите руль или выберите «Авто».";
            }
            if (source.WaitingForRelease)
            {
                return "Отпустите газ и верните руль и рычаг в центр.";
            }
            if (!source.JoystickAvailable)
            {
                return "MOZA · Лепестки переключают передачи на месте с тормозом";
            }
            return "MOZA и джойстик подключены";
        }

        private void CommitSetting()
        {
            Store.Save();
            if (settingsTab == SettingsTab.Controls)
            {
                ApplyInputSettings();
            }
            RefreshSettingsHelp();
        }

        private void ConfirmAudioReset()
        {
            screen = Screen.ResetAudio;
            panel.Show("СБРОСИТЬ ЗВУК?", "", "Все уровни громкости вернутся к исходным значениям.", new[]
            {
                Option("СБРОСИТЬ", ResetAudio, icon: MenuIcon.Check),
                Option("ОТМЕНА", () => ShowSettings(SettingsTabCount + 6), icon: MenuIcon.Cross)
            }, "", 1, MenuLayout.Dialog);
        }

        private void ResetAudio()
        {
            Store.ResetAudio();
            ApplyAudioSettings();
            ShowSettings();
        }

        private void ChangeMode(int change)
        {
            Store.Data.controlMode = (Store.Data.controlMode + change + 3) % 3;
            Store.Data.controlModeExplicit = true;
            ShowSettings(SettingsTabCount);
        }

        public void ApplySettings()
        {
            ApplyAudioSettings();
            ApplyInputSettings();
            graphics.Apply(Store.Data.graphics);
        }

        private void SelectVrControls()
        {
            if (view.ActiveMode == VrView.ViewMode.VirtualReality && Store.Data.controlMode == 0)
            {
                Store.Data.controlMode = 1;
                ApplyInputSettings();
            }
        }

        private void ApplyInputSettings()
        {
            menuInput.source.Mode = Store.Data.controlMode switch
            {
                0 => DrivingInputMode.Keyboard,
                2 => DrivingInputMode.MOZA,
                _ => DrivingInputMode.Auto
            };
        }

        private void BeginGraphicsProfile(bool stereo)
        {
            stereoSettings = stereo;
            graphics.Begin(gameObject.scene, stereo ? view.xrCamera : view.desktopCamera, stereo, Store.Data.graphics,
                mainMenu);
        }

        private void ApplyAudioSettings()
        {
            GameAudioLevels.Apply(Store.Data);
            panel.ApplyFeedbackVolume();
            var audio = vehicleStop != null ? vehicleStop.vehicle.GetComponentInChildren<BuggyEngineAudio>() : null;
            if (audio != null)
            {
                audio.UserVolume = Store.Data.engineVolume;
            }
        }

        private void CloseSettings()
        {
            Store.Save();
            ShowHome(2);
        }
    }
}
