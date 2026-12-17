using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public sealed partial class MenuPanel
    {
        public void Show(string title, string subtitle, string info, MenuOption[] options, string help, int selected = 0,
            MenuLayout layout = MenuLayout.Buttons, bool centerButtonStack = false)
        {
            selectionBeforeInput = -1;
            EnsureRows(options.Length);
            bool sameSettings = layout == MenuLayout.Settings && Layout == layout && Array.FindIndex(Options,
                o => o.activeSection) == Array.FindIndex(options, o => o.activeSection);
            if (!sameSettings)
            {
                SettingsEditing = false;
                settingsFirstRow = 0;
                draggedSetting = -1;
            }
            if (layout != MenuLayout.Finish)
            {
                RestoreFinishPose();
            }
            if (finishSurface != null)
            {
                finishSurface.gameObject.SetActive(layout == MenuLayout.Finish);
            }
            if (finishChooseHint != null)
            {
                finishChooseHint.gameObject.SetActive(false);
            }
            if (finishBackHint != null)
            {
                finishBackHint.gameObject.SetActive(false);
            }
            Visible = true;
            gameObject.SetActive(true);
            group.alpha = 1;
            group.interactable = true;
            Options = options;
            Layout = layout;
            Selected = Mathf.Clamp(selected, 0, Mathf.Max(0, options.Length - 1));
            heading.text = title.ToUpperInvariant();
            introduction.text = info;
            footer.text = help;
            eyebrow.gameObject.SetActive(false);
            bool main = layout == MenuLayout.Main, routes = layout == MenuLayout.Routes,
                settings = layout == MenuLayout.Settings;
            bool finish = layout == MenuLayout.Finish, dialog = layout == MenuLayout.Dialog,
                loading = layout == MenuLayout.Loading;
            bool compactSettings = settings && options.Length - SettingsTabs > 3;
            guide.gameObject.SetActive(main);
            logo.gameObject.SetActive(true);
            logo.sprite = main || routes ? theme.stackedLogo : theme.horizontalLogo;
            Set(logo.rectTransform, main ? new Vector2(0, 320) : new Vector2(-545, 422), main ? new Vector2(975,
                429) : new Vector2(460, 160));
            heading.gameObject.SetActive(!main);
            Set(heading.rectTransform, new Vector2(195, 420), new Vector2(1120, 110));
            heading.fontSize = theme.headingSize;
            heading.alignment = TextAnchor.MiddleRight;
            Set(rule.rectTransform, new Vector2(0, 350), new Vector2(1510, 3));
            rule.gameObject.SetActive(!main && !finish);
            if (routes)
            {
                Set(logo.rectTransform, new Vector2(-570, 420), new Vector2(400, 240));
                Set(rule.rectTransform, new Vector2(210, 350), new Vector2(1060, 3));
            }
            introduction.gameObject.SetActive(!main && !routes && !settings && !dialog);
            Set(introduction.rectTransform, new Vector2(0, 292), new Vector2(1460, 58));
            introduction.alignment = TextAnchor.MiddleCenter;
            introduction.fontSize = 30;
            settingsSurface.gameObject.SetActive(settings);
            dialogSurface.gameObject.SetActive(dialog);
            loadingTrack.gameObject.SetActive(loading);
            loadingValue.gameObject.SetActive(loading);
            if (loading)
            {
                loadingValue.fillAmount = 0f;
            }
            emblem.gameObject.SetActive(finish);
            if (finish)
            {
                finishSurface.gameObject.SetActive(true);
                logo.gameObject.SetActive(false);
                Set(emblem.rectTransform, new Vector2(0, 332), new Vector2(86, 86));
                emblem.icon = MenuIcon.Flags;
                emblem.color = theme.orange;
                Set(heading.rectTransform, new Vector2(0, 243), new Vector2(1110, 90));
                heading.fontSize = 70;
                heading.alignment = TextAnchor.MiddleCenter;
                Set(introduction.rectTransform, new Vector2(0, 158), new Vector2(1060, 76));
                introduction.fontSize = 50;
                rule.gameObject.SetActive(true);
                Set(rule.rectTransform, new Vector2(0, 105), new Vector2(1000, 2));
            }
            if (dialog)
            {
                Set(heading.rectTransform, new Vector2(0, 195), new Vector2(1300, 130));
                heading.alignment = TextAnchor.MiddleCenter;
                heading.fontSize = 76;
                introduction.gameObject.SetActive(true);
                Set(introduction.rectTransform, new Vector2(0, 75), new Vector2(1200, 110));
                introduction.fontSize = 31;
                rule.gameObject.SetActive(false);
            }
            if (loading)
            {
                Set(heading.rectTransform, new Vector2(0, 80), new Vector2(1400, 180));
                heading.alignment = TextAnchor.MiddleCenter;
                heading.fontSize = 85;
                Set(introduction.rectTransform, new Vector2(0, -60), new Vector2(1400, 80));
            }
            backButton.gameObject.SetActive(!main && !loading);
            submitLabel.gameObject.SetActive(!main && !loading);
            SetHelp(help);
            float statusY = main ? -438 : -404;
            float statusWidth = main ? 1060 : 988;
            Set(statusBar, new Vector2(0, statusY), new Vector2(statusWidth, 100));
            Set(footer.rectTransform, new Vector2(0, statusY), new Vector2(statusWidth - 44, 94));
            footer.fontSize = main ? 32 : 30;
            footer.resizeTextForBestFit = true;
            footer.resizeTextMinSize = 21;
            footer.resizeTextMaxSize = footer.fontSize;
            footer.alignment = TextAnchor.MiddleCenter;
            footer.color = theme.white;
            RefreshControls();
            if (finish)
            {
                bool canChoose = options.Length > 0 && options[0].enabled;
                backButton.gameObject.SetActive(false);
                submitLabel.gameObject.SetActive(false);
                footer.gameObject.SetActive(false);
                if (!canChoose)
                {
                    finishChooseHint.text = help;
                }
                finishChooseHint.gameObject.SetActive(true);
                finishBackHint.gameObject.SetActive(canChoose);
                Set(finishChooseHint.rectTransform, canChoose ? new Vector2(-245, -338) : new Vector2(0, -338),
                    canChoose ? new Vector2(470, 48) : new Vector2(1030, 48));
            }

            int item = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                row.transform.gameObject.SetActive(i < options.Length);
                if (i >= options.Length)
                {
                    continue;
                }
                var option = options[i];
                row.title.text = option.title.ToUpperInvariant();
                row.caption.text = option.caption ?? "";
                row.value.text = option.value ?? "";
                row.number.text = option.number ?? "";
                row.button.interactable = option.enabled;
                row.icon.icon = option.icon;
                row.icon.SetVerticesDirty();
                row.icon.gameObject.SetActive(option.icon != MenuIcon.None);
                row.lockIcon.gameObject.SetActive(option.locked);
                row.number.gameObject.SetActive(routes);
                row.separator.gameObject.SetActive(routes);
                if (row.preview != null)
                {
                    row.preview.gameObject.SetActive(routes);
                }
                row.caption.gameObject.SetActive(routes || settings && !option.section && option.progress < 0);
                row.value.gameObject.SetActive(!string.IsNullOrEmpty(option.value));
                row.progress.gameObject.SetActive(option.progress >= 0);
                row.track.gameObject.SetActive(option.progress >= 0);
                row.knob.gameObject.SetActive(option.progress >= 0);
                row.progress.fillAmount = Mathf.Clamp01(option.progress);
                row.background.gameObject.SetActive(true);
                row.title.color = option.enabled && !option.locked ? theme.white : theme.muted;
                row.caption.color = theme.muted;
                row.value.color = theme.white;
                row.title.fontSize = main ? theme.mainButtonSize : finish ? 51 : theme.buttonSize;
                row.title.alignment = TextAnchor.MiddleLeft;
                row.background.slant = 25;
                row.background.raycastTarget = false;
                row.title.rectTransform.localScale = new Vector3(.88f, 1, 1);
                row.title.resizeTextForBestFit = false;
                row.value.resizeTextForBestFit = false;
                Set(row.caption.rectTransform, new Vector2(0, -27), new Vector2(1100, 48));
                row.caption.fontSize = 27;
                Set(row.icon.rectTransform, new Vector2(-425, 0), new Vector2(66, 66));
                Set(row.title.rectTransform, new Vector2(65, 0), new Vector2(900, 88));
                Set(row.value.rectTransform, new Vector2(535, 0), new Vector2(300, 60));
                row.value.fontSize = 29;
                row.value.alignment = TextAnchor.MiddleRight;
                if (main || finish || layout == MenuLayout.Buttons)
                {
                    float y = main ? 21 : 238;
                    float spacing = main ? 112 : 100;
                    float x = layout == MenuLayout.Buttons && !centerButtonStack ? -180 : 0;
                    Set(row.transform, new Vector2(x, y - i * spacing), new Vector2(1060, spacing - 13));
                    row.title.fontSize = main ? 54 : 48;
                    Set(row.icon.rectTransform, new Vector2(-425, 0), new Vector2(54, 54));
                    if (finish)
                    {
                        Set(row.transform, new Vector2(0, 36 - i * 125), new Vector2(1000, 106));
                        row.title.fontSize = 48;
                        Set(row.icon.rectTransform, new Vector2(-400, 0), new Vector2(57, 57));
                        Set(row.title.rectTransform, new Vector2(65, 0), new Vector2(850, 82));
                    }
                }
                else if (routes)
                {
                    Set(row.transform, new Vector2(0, 190 - i * 226), new Vector2(1510, 196));
                    Set(row.number.rectTransform, new Vector2(-624, 0), new Vector2(210, 154));
                    row.number.fontSize = 122;
                    row.number.color = theme.muted;
                    Set(row.title.rectTransform, new Vector2(-119, 43), new Vector2(876, 85));
                    row.title.fontSize = theme.routeTitleSize;
                    Set(row.caption.rectTransform, new Vector2(-120, -48), new Vector2(770, 66));
                    row.caption.fontSize = theme.routeDescriptionSize;
                    Set(row.separator.rectTransform, new Vector2(-169, -1), new Vector2(667, 2));
                    Set(row.lockIcon.rectTransform, new Vector2(654, 0), new Vector2(68, 78));
                    Set(row.value.rectTransform, new Vector2(569, -60), new Vector2(252, 43));
                    row.value.fontSize = 26;
                }
                else if (settings)
                {
                    if (option.section)
                    {
                        Set(row.transform, new Vector2(-570, 211 - i * 118), new Vector2(365, 100));
                        Set(row.icon.rectTransform, new Vector2(-120, 0), new Vector2(50, 50));
                        Set(row.title.rectTransform, new Vector2(55, 0), new Vector2(265, 70));
                        row.title.fontSize = 34;
                    }
                    else
                    {
                        Set(row.transform, new Vector2(260, compactSettings ? 250 - item * 84 : 180 - item * 145),
                            new Vector2(920, compactSettings ? 76 : 123));
                        item++;
                        bool textValue = option.progress < 0 && !string.IsNullOrEmpty(option.value);
                        float titleY = compactSettings ? 5 : 15;
                        if (option.progress >= 0)
                        {
                            titleY = compactSettings ? 16 : 30;
                        }
                        var position = new Vector2(textValue ? -152 : -30, titleY);
                        var size = new Vector2(textValue ? 626 : 870, compactSettings ? 41 : 68);
                        Set(row.title.rectTransform, position, size);
                        row.title.fontSize = compactSettings ? 34 : 37;
                        row.title.resizeTextForBestFit = true;
                        row.title.resizeTextMinSize = 24;
                        row.title.resizeTextMaxSize = row.title.fontSize;
                        Set(row.caption.rectTransform, new Vector2(-10, -29), new Vector2(870, compactSettings ? 25 : 54));
                        row.caption.fontSize = compactSettings ? 20 : 23;
                        float sliderY = compactSettings ? -20 : -31;
                        Set(row.value.rectTransform, new Vector2(textValue ? 285 : 365, option.progress >= 0 ? sliderY : 10),
                            new Vector2(textValue ? 310 : 150, 48));
                        row.value.fontSize = 31;
                        row.value.resizeTextForBestFit = true;
                        row.value.resizeTextMinSize = 20;
                        row.value.resizeTextMaxSize = 31;
                        Set(row.track.rectTransform, new Vector2(-75, sliderY), new Vector2(690, 10));
                        Set(row.progress.rectTransform, new Vector2(-75, sliderY), new Vector2(690, 10));
                        Set(row.knob.rectTransform, new Vector2(-420 + 690 * Mathf.Clamp01(option.progress), sliderY),
                            new Vector2(23, 23));
                    }
                }
                else if (dialog)
                {
                    Set(row.transform, new Vector2(0, -75 - i * 132), new Vector2(720, 106));
                    Set(row.icon.rectTransform, new Vector2(-265, 0), new Vector2(55, 55));
                    Set(row.title.rectTransform, new Vector2(85, 0), new Vector2(600, 75));
                }
                Paint(row, option, i == Selected, true);
            }
            if (options.Length > 0 && !options[Selected].enabled)
            {
                Move(1, false);
            }
            UpdateSettingsWindow(true);
            UpdateSettingsHints();
            if (mainScene && menuView != null && !manuallyPlaced)
            {
                float distance = main ? theme.mainDistance : routes ? theme.routeDistance : theme.wideDistance;
                Vector3 forward = Vector3.ProjectOnPlane(menuView.forward, Vector3.up).normalized;
                transform.SetPositionAndRotation(menuView.position + forward * distance +
                    (main ? menuView.right * theme.mainOffset.x : Vector3.zero) +
                    Vector3.up * (main ? theme.mainOffset.y : .04f), Quaternion.LookRotation(forward));
                transform.localScale = Vector3.one * (main ? theme.mainScale : routes ? theme.routeScale : theme.wideScale);
            }
            else if (mainScene && manuallyPlaced)
            {
                transform.position = menuCenter;
                float scale = theme.worldScale;
                if (main)
                {
                    scale *= .93f;
                    float rightEdge = guide.anchoredPosition.x + guide.rect.xMax;
                    float center = (rightEdge - statusWidth * .5f) * .5f;
                    transform.position -= transform.right * (center * scale);
                }
                transform.localScale = Vector3.one * scale;
            }
            else if (finish && finishPoseActive)
            {
                FitFinish();
            }
            else
            {
                transform.localScale = Vector3.one * (finish ? finishScale : theme.worldScale);
            }
        }
    }
}
