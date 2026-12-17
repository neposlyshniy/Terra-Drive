using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public enum MenuLayout
    {
        Main,
        Routes,
        Buttons,
        Settings,
        Finish,
        Dialog,
        Loading
    }

    public sealed class MenuOption
    {
        public string title, caption, value, number;
        public bool enabled = true, locked, section, activeSection;
        public MenuIcon icon;
        public float progress = -1f;
        public Action click;
        public Action<int> adjust;
        public Action<float> setProgress;
    }

    public sealed partial class MenuPanel : MonoBehaviour
    {
        [Serializable]
        public sealed class Row
        {
            public RectTransform transform;
            public Button button;
            public MenuPlate background;
            public Image progress, track, knob, separator, preview;
            public MenuSymbol icon, lockIcon;
            public Text title, caption, value, number;
        }

        public MenuTheme theme;
        public Canvas canvas;
        public CanvasGroup group;
        public Material cockpitMaterial;
        public Text heading, eyebrow, introduction, footer;
        public Image logo, rule, loadingTrack, loadingValue;
        public MenuPlate settingsSurface, dialogSurface;
        public MenuSymbol emblem;
        public RectTransform buttonsRoot;
        public Button backButton;
        public Text backLabel, submitLabel;
        public Row[] rows;
        [Range(.75f, 1.4f)]
        public float finishDistance = .95f;
        [Range(.0005f, .0012f)]
        public float finishScale = .0008f;
        [Range(.75f, 1.4f)]
        public float loadingDistance = .95f;
        public bool Visible { get; private set; }
        public int Selected { get; private set; }
        public bool SettingsEditing { get; private set; }
        public MenuLayout Layout { get; private set; }
        public MenuOption[] Options { get; private set; } = Array.Empty<MenuOption>();

        public event Action<int> SelectedChanged;
        public event Action BackRequested;
        public event Action SettingsEditEnded;
        private Vector2 previousPointer;
        private bool mainScene, manuallyPlaced;
        private Transform menuView;
        private bool ready;
        private MenuPlate finishSurface;
        private Text finishChooseHint;
        private Button finishBackHint;
        private bool finishPoseActive;
        private Vector3 beforeFinishPosition, beforeFinishScale;
        private Quaternion beforeFinishRotation;
        private MenuFeedback feedback;
        internal MenuInput input;
        private RectTransform guide;
        private Vector3 menuCenter;
        private RectTransform statusBar;
        private Text device;
        private bool Wheel => input != null && input.UseWheel;
        private string BackKey => Wheel ? "B" : "Esc";
        private string SubmitKey => Wheel ? "A" : "Enter";

        private int selectionBeforeInput = -1;
        private const int SettingsPageSize = 7;
        private int settingsFirstRow, draggedSetting = -1;
        private MenuPlate settingsScrollTrack, settingsScrollThumb;
        private Transform beforeFinishParent;
        private Camera finishCamera;
        private bool finishTracked;
        internal void ConfigureFeedback(Transform owner) => feedback = new MenuFeedback(owner);
        internal void ApplyFeedbackVolume() => feedback?.ApplyVolume();
        internal void PlayConfirmation()
        {
            selectionBeforeInput = -1;
            feedback?.Confirm();
        }

        public void ConfigureScene(bool isMain, Transform fixedView)
        {
            manuallyPlaced = false;
            mainScene = isMain;
            menuView = fixedView;
            UseCockpitMaterial();
        }

        public void MarkManualPlacement()
        {
            manuallyPlaced = true;
            menuCenter = transform.position;
        }

        public void UseCockpitMaterial()
        {
            if (cockpitMaterial == null)
            {
                return;
            }

            foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            {
                graphic.material = cockpitMaterial;
            }
        }

        private void Awake()
        {
            var parts = Instantiate(Resources.Load<RectTransform>("Menu Parts"), transform, false);
            parts.SetAsFirstSibling();
            guide = (RectTransform)parts.Find("Controls");
            statusBar = (RectTransform)parts.Find("Status");
            device = guide.Find("Device").GetComponent<Text>();
            finishSurface = parts.Find("Finish").GetComponent<MenuPlate>();
            finishChooseHint = parts.Find("Finish/Select").GetComponent<Text>();
            finishBackHint = parts.Find("Finish/Back").GetComponent<Button>();
            finishBackHint.onClick.AddListener(() => BackRequested?.Invoke());
            settingsScrollTrack = parts.Find("Track").GetComponent<MenuPlate>();
            settingsScrollThumb = parts.Find("Thumb").GetComponent<MenuPlate>();
            BindButtons();
        }

        public void RefreshControls()
        {
            backLabel.text = BackKey.ToUpperInvariant() + "   НАЗАД";
            submitLabel.text = SubmitKey.ToUpperInvariant() + "   ВЫБРАТЬ";
            if (Layout == MenuLayout.Main)
            {
                bool hasWheel = Wheel;
                bool hasStick = hasWheel && input.UseStick;
                device.text = hasWheel ? "MOZA" : "КЛАВИАТУРА";
                guide.Find("Keyboard").gameObject.SetActive(!hasWheel);
                guide.Find("Wheel").gameObject.SetActive(hasWheel);
                guide.Find("Gears").gameObject.SetActive(!hasWheel);
                var stick = guide.Find("Stick");
                stick.gameObject.SetActive(hasWheel);
                stick.Find("Shift").GetComponent<Text>().text = hasStick
                    ? "Джойстик T.16000M вперёд или назад.\nВерните в центр после каждого шага."
                    : "Правый лепесток повышает передачу,\nлевый понижает. Порядок R – N – F.";
            }
            if (Layout == MenuLayout.Finish && Options.Length > 0 && Options[0].enabled)
            {
                finishChooseHint.text = submitLabel.text;
                finishBackHint.GetComponent<Text>().text = backLabel.text;
            }
            UpdateSettingsHints();
        }

        public void PlaceFinishAtView(Camera view, bool trackedView)
        {
            if (Layout != MenuLayout.Finish || view == null)
            {
                return;
            }
            if (!finishPoseActive)
            {
                beforeFinishParent = transform.parent;
                beforeFinishPosition = transform.localPosition;
                beforeFinishRotation = transform.localRotation;
                beforeFinishScale = Vector3.one * theme.worldScale;
                finishPoseActive = true;
            }
            if (view == finishCamera && trackedView == finishTracked)
            {
                return;
            }
            finishCamera = view;
            finishTracked = trackedView;
            transform.SetParent(trackedView ? beforeFinishParent : view.transform, true);
            float distance = Mathf.Max(finishDistance, view.nearClipPlane + .05f);
            transform.SetPositionAndRotation(view.transform.position + view.transform.forward * distance,
                view.transform.rotation);
            FitFinish();
        }

        private void FitFinish()
        {
            if (finishCamera == null || finishSurface == null)
            {
                return;
            }

            float distance = Mathf.Max(finishDistance, finishCamera.nearClipPlane + .05f);
            float height = 2f * distance * Mathf.Tan(finishCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            var size = finishSurface.rectTransform.sizeDelta;
            float fit = Mathf.Min(height / size.y, height * finishCamera.aspect / size.x) * .86f;
            transform.localScale = Vector3.one * Mathf.Min(finishScale, fit);
        }

        public void PlaceLoadingAtView(Camera view)
        {
            if (Layout != MenuLayout.Loading || mainScene || view == null)
            {
                return;
            }

            float ratio = loadingDistance / Mathf.Max(.01f, theme.wideDistance);
            transform.SetPositionAndRotation(view.transform.position + view.transform.forward * loadingDistance +
                view.transform.up * (.04f * ratio), view.transform.rotation);
            transform.localScale = Vector3.one * (theme.wideScale * ratio);
        }

        private void RestoreFinishPose()
        {
            if (!finishPoseActive)
            {
                return;
            }
            transform.SetParent(beforeFinishParent, false);
            transform.localPosition = beforeFinishPosition;
            transform.localRotation = beforeFinishRotation;
            transform.localScale = beforeFinishScale;
            finishPoseActive = false;
            finishCamera = null;
        }

        private static void Set(RectTransform r, Vector2 p, Vector2 size)
        {
            r.anchorMin = r.anchorMax = r.pivot = Vector2.one * .5f;
            r.anchoredPosition = p;
            r.sizeDelta = size;
        }

        private void Paint(Row row, MenuOption option, bool selected, bool immediate)
        {
            bool active = selected && option.enabled, tab = option.section && option.activeSection;
            bool outline = Layout == MenuLayout.Routes || Layout == MenuLayout.Settings && !option.section ||
                option.section && !option.activeSection;
            Color upper = (active || tab) && !outline ? theme.orangeLight : theme.graphiteLight;
            Color bottom = (active || tab) && !outline ? theme.orange : theme.graphite;
            Color edge = active || tab ? theme.orange : theme.outline;
            if (Layout == MenuLayout.Settings && !option.section)
            {
                upper = active ? new Color(.12f, .12f, .12f, .35f) : Color.clear;
                bottom = active ? new Color(.03f, .03f, .03f, .35f) : Color.clear;
                edge = active ? theme.orange : Color.clear;
                if (active && SettingsEditing)
                {
                    upper = new Color(.44f, .19f, .04f, .95f);
                    bottom = new Color(.18f, .09f, .04f, .95f);
                    edge = theme.orangeLight;
                }
            }
            if (!option.enabled)
            {
                upper = theme.graphite;
                bottom = theme.graphite;
                edge = theme.outline * .6f;
            }

            float t = immediate ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime * 17f);
            row.background.Paint(Color.Lerp(row.background.color, upper, t), Color.Lerp(row.background.lower, bottom, t),
                Color.Lerp(row.background.border, edge, t), active ? 3f : 1.5f);
            row.icon.color = option.enabled ? theme.white : theme.muted;
            row.lockIcon.color = theme.muted;
            if (Layout == MenuLayout.Settings)
            {
                row.value.color = active && SettingsEditing ? theme.orangeLight : option.enabled ? theme.white : theme.muted;
            }

            row.caption.color = theme.muted;
            if (Layout == MenuLayout.Routes)
            {
                row.number.color = active ? theme.orangeLight : theme.muted;
                if (row.preview != null)
                {
                    row.preview.color = option.locked ? new Color(.76f, .8f, .86f, .73f) : Color.white;
                    row.lockIcon.color = theme.white;
                }
            }
        }

        public void Hide()
        {
            Visible = false;
            group.alpha = 0;
            group.interactable = false;
            selectionBeforeInput = -1;
            SettingsEditing = false;
            draggedSetting = -1;
        }

        private int SettingsTabs
        {
            get
            {
                int firstSetting = Array.FindIndex(Options, o => !o.section);
                return firstSetting < 0 ? Options.Length : firstSetting;
            }
        }

        public void SetHelp(string value)
        {
            footer.text = value;
            bool show = !string.IsNullOrWhiteSpace(value);
            footer.gameObject.SetActive(show);
            statusBar.gameObject.SetActive(show && (Layout == MenuLayout.Main || Layout == MenuLayout.Buttons ||
                Layout == MenuLayout.Settings));
        }

        public void SetLoadingProgress(float value)
        {
            loadingValue.fillAmount = Mathf.Clamp01(value);
            SetHelp(Mathf.RoundToInt(value * 100f) + "%");
        }

        public IEnumerator Fade(float target, float seconds)
        {
            float from = group.alpha;
            for (float t = 0; t < seconds; t += Time.unscaledDeltaTime)
            {
                group.alpha = Mathf.Lerp(from, target, Mathf.SmoothStep(0, 1, t / seconds));
                yield return null;
            }

            group.alpha = target;
        }

        private void QueueNavigation(int previous)
        {
            if (previous != Selected && selectionBeforeInput < 0)
            {
                selectionBeforeInput = previous;
            }
        }

        private void LateUpdate()
        {
            if (Visible && selectionBeforeInput >= 0 && selectionBeforeInput != Selected)
            {
                feedback?.Navigate();
            }
            selectionBeforeInput = -1;
        }
    }
}
