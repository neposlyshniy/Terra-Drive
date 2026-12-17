using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public sealed partial class MenuPanel
    {
        private void BindButtons()
        {
            if (ready)
            {
                return;
            }

            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                rows[i].button.onClick.AddListener(() => ActivateWithPointer(index));
            }
            backButton.onClick.AddListener(() => BackRequested?.Invoke());
            ready = true;
        }

        private void EnsureRows(int count)
        {
            int existing = rows.Length;
            if (existing >= count)
            {
                return;
            }
            var template = rows[existing - 1];
            Array.Resize(ref rows, count);
            for (int i = existing; i < count; i++)
            {
                var root = Instantiate(template.transform, buttonsRoot, false);
                root.name = "Menu item " + (i + 1);
                var row = new Row
                {
                    transform = root,
                    button = root.GetComponent<Button>(),
                    background = root.GetComponent<MenuPlate>(),
                    track = Child(template.track),
                    progress = Child(template.progress),
                    knob = Child(template.knob),
                    separator = Child(template.separator),
                    icon = Child(template.icon),
                    lockIcon = Child(template.lockIcon),
                    title = Child(template.title),
                    caption = Child(template.caption),
                    value = Child(template.value),
                    number = Child(template.number)
                };
                rows[i] = row;
                int index = i;
                row.button.onClick.AddListener(() => ActivateWithPointer(index));
                T Child<T>(T element)
                    where T : Component => root.GetChild(element.transform.GetSiblingIndex()).GetComponent<T>();
            }
        }

        public void Move(int direction, bool playSound = true)
        {
            if (!Visible || Options.Length == 0)
            {
                return;
            }
            if (Layout == MenuLayout.Settings && SettingsEditing)
            {
                return;
            }

            bool settings = Layout == MenuLayout.Settings;
            int tabs = settings ? SettingsTabs : 0;
            int first = settings && Selected >= tabs ? tabs : 0;
            int count = (settings && Selected < tabs ? tabs : Options.Length) - first;
            int candidate = Selected;
            for (int i = 0; i < count; i++)
            {
                candidate = first + (candidate - first + direction + count) % count;
                if (Options[candidate].enabled)
                {
                    Select(candidate, playSound);
                    return;
                }
            }
        }

        private void Select(int index, bool playSound, bool notify = true)
        {
            int previous = Selected;
            Selected = index;
            UpdateSettingsWindow(true);
            if (notify && previous != index)
            {
                SelectedChanged?.Invoke(index);
            }
            if (playSound)
            {
                QueueNavigation(previous);
            }
            UpdateSettingsHints();
        }

        public void Activate(int index)
        {
            if (!Visible || index < 0 || index >= Options.Length || !Options[index].enabled)
            {
                return;
            }
            if (Layout == MenuLayout.Settings)
            {
                if (EndSettingsEdit())
                {
                    return;
                }
                if (Options[index].section)
                {
                    FocusSetting();
                    return;
                }
                if (Options[index].adjust != null)
                {
                    Select(index, false);
                    SettingsEditing = true;
                    Paint(rows[index], Options[index], true, true);
                    UpdateSettingsHints();
                    PlayConfirmation();
                    return;
                }
            }
            Selected = index;
            PlayConfirmation();
            Options[index].click?.Invoke();
        }

        public bool EndSettingsEdit()
        {
            if (!SettingsEditing)
            {
                return false;
            }
            SettingsEditing = false;
            Paint(rows[Selected], Options[Selected], true, true);
            UpdateSettingsHints();
            PlayConfirmation();
            SettingsEditEnded?.Invoke();
            return true;
        }

        private void ActivateWithPointer(int index)
        {
            if (Layout != MenuLayout.Settings)
            {
                Activate(index);
                return;
            }
            if (!Visible || index < 0 || index >= Options.Length || !Options[index].enabled)
            {
                return;
            }
            EndSettingsEdit();
            Select(index, false, false);
            var option = Options[index];
            PlayConfirmation();
            if (option.adjust != null && option.setProgress == null)
            {
                option.adjust(1);
                SettingsEditEnded?.Invoke();
            }
            else
            {
                option.click?.Invoke();
            }
        }

        public void Adjust(int direction)
        {
            if (!Visible || Options.Length == 0)
            {
                return;
            }
            if (Layout != MenuLayout.Settings || SettingsEditing)
            {
                Options[Selected].adjust?.Invoke(direction);
                return;
            }
            if (direction > 0 && Selected < SettingsTabs)
            {
                FocusSetting();
            }
            if (direction < 0 && Selected >= SettingsTabs)
            {
                int tab = Array.FindIndex(Options, o => o.activeSection);
                if (tab >= 0)
                {
                    Select(tab, true);
                }
            }
        }

        private void FocusSetting()
        {
            if (Selected < SettingsTabs && !Options[Selected].activeSection)
            {
                SelectedChanged?.Invoke(Selected);
            }

            for (int i = SettingsTabs; i < Options.Length; i++)
            {
                if (Options[i].enabled)
                {
                    Select(i, true);
                    return;
                }
            }
        }

        private void UpdateSettingsHints()
        {
            if (Layout != MenuLayout.Settings || Options.Length == 0)
            {
                return;
            }

            string action = "ВЫБРАТЬ";
            if (Options[Selected].adjust != null)
            {
                action = "ИЗМЕНИТЬ";
            }
            if (SettingsEditing)
            {
                action = "ПРИНЯТЬ";
            }

            backLabel.text = BackKey.ToUpperInvariant() + (SettingsEditing ? "   СОХРАНИТЬ" : "   НАЗАД");
            submitLabel.text = SubmitKey.ToUpperInvariant() + "   " + action;
        }

        private void UpdateSettingsWindow(bool ensureSelected)
        {
            bool settings = Layout == MenuLayout.Settings;
            int tabs = settings ? SettingsTabs : 0;
            int count = Options.Length - tabs;
            bool scroll = settings && count > SettingsPageSize;
            if (settingsScrollTrack != null)
            {
                settingsScrollTrack.gameObject.SetActive(scroll);
                settingsScrollThumb.gameObject.SetActive(scroll);
            }
            if (!settings || count <= 3)
            {
                return;
            }
            if (ensureSelected && Selected >= tabs)
            {
                int item = Selected - tabs;
                if (item < settingsFirstRow)
                {
                    settingsFirstRow = item;
                }
                if (item >= settingsFirstRow + SettingsPageSize)
                {
                    settingsFirstRow = item - SettingsPageSize + 1;
                }
            }
            settingsFirstRow = Mathf.Clamp(settingsFirstRow, 0, Mathf.Max(0, count - SettingsPageSize));
            for (int i = tabs; i < Options.Length; i++)
            {
                int item = i - tabs - settingsFirstRow;
                var row = rows[i].transform;
                row.gameObject.SetActive(item >= 0 && item < SettingsPageSize);
                row.anchoredPosition = new Vector2(260, 250 - item * 84);
            }
            if (!scroll)
            {
                return;
            }

            const float length = 580f;
            float grip = length * SettingsPageSize / count;
            Set(settingsScrollTrack.rectTransform, new Vector2(733, -2), new Vector2(5, length));
            Set(settingsScrollThumb.rectTransform, new Vector2(733, -2 +
                length * .5f - grip * .5f - settingsFirstRow * (length - grip) / (count - SettingsPageSize)), new Vector2(7,
                grip));
        }

        private void Update()
        {
            if (!Visible)
            {
                return;
            }
            if (Layout == MenuLayout.Finish && !finishTracked)
            {
                FitFinish();
            }

            for (int i = 0; i < Options.Length; i++)
            {
                Paint(rows[i], Options[i], i == Selected, false);
            }
            if (!group.interactable)
            {
                return;
            }
            var mouse = Mouse.current;
            var view = Camera.main;
            if (mouse == null || view == null || UnityEngine.XR.XRSettings.isDeviceActive)
            {
                return;
            }

            Vector2 p = mouse.position.ReadValue();
            bool moved = (p - previousPointer).sqrMagnitude > .1f;
            previousPointer = p;
            if (Layout == MenuLayout.Settings && HandleSettingsPointer(mouse, view, p))
            {
                return;
            }

            for (int i = 0; i < Options.Length; i++)
            {
                if (!Options[i].enabled || !rows[i].transform.gameObject.activeSelf ||
                        !RectTransformUtility.RectangleContainsScreenPoint(rows[i].transform, p, view))
                {
                    continue;
                }
                if (moved && !SettingsEditing)
                {
                    Select(i, true, false);
                }
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    if (Layout == MenuLayout.Settings && Options[i].setProgress != null)
                    {
                        EndSettingsEdit();
                        Select(i, false, false);
                        draggedSetting = i;
                        PlayConfirmation();
                        SetProgressFromPointer(view, p);
                    }
                    else
                    {
                        rows[i].button.onClick.Invoke();
                    }
                }
                return;
            }
            var back = Layout == MenuLayout.Finish ? finishBackHint : backButton;
            if (back != null && back.gameObject.activeSelf && mouse.leftButton.wasPressedThisFrame &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)back.transform, p, view))
            {
                back.onClick.Invoke();
            }
        }

        private bool HandleSettingsPointer(Mouse mouse, Camera view, Vector2 position)
        {
            if (draggedSetting >= 0)
            {
                if (mouse.leftButton.isPressed)
                {
                    SetProgressFromPointer(view, position);
                }
                else
                {
                    draggedSetting = -1;
                    SettingsEditEnded?.Invoke();
                }
                return true;
            }

            float wheel = mouse.scroll.ReadValue().y;
            if (SettingsEditing || Mathf.Abs(wheel) < .1f || Options.Length - SettingsTabs <= SettingsPageSize ||
                    !RectTransformUtility.RectangleContainsScreenPoint(settingsSurface.rectTransform, position, view))
            {
                return false;
            }

            settingsFirstRow += wheel > 0 ? -1 : 1;
            UpdateSettingsWindow(false);
            return true;
        }

        private void SetProgressFromPointer(Camera view, Vector2 position)
        {
            var option = Options[draggedSetting];
            var track = rows[draggedSetting].track.rectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track, position, view, out var point))
            {
                return;
            }

            float value = Mathf.Round(20f * Mathf.InverseLerp(track.rect.xMin, track.rect.xMax, point.x)) * .05f;
            if (!Mathf.Approximately(value, option.progress))
            {
                option.setProgress?.Invoke(value);
            }
        }
    }
}
