using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public sealed class MenuOption
    {
        public string title, caption, value;
        public bool enabled = true;
        public float progress = -1f;
        public Action click;
        public Action<int> adjust;
    }

    public sealed class MenuPanel : MonoBehaviour
    {
        [Serializable]
        public sealed class Row
        {
            public RectTransform transform;
            public Button button;
            public Image background, marker, progress, lockIcon;
            public Text title, caption, value;
        }
        public Canvas canvas;
        public CanvasGroup group;
        public Material cockpitMaterial;
        public Text heading, eyebrow, introduction, footer;
        public Row[] rows;
        public bool Visible { get; private set; }
        public int Selected { get; private set; }
        public MenuOption[] Options { get; private set; } = Array.Empty<MenuOption>();
        public event Action<int> SelectedChanged;
        private Vector2 previousPointer;
        private readonly Color normal = new Color(.095f, .135f, .119f, .96f);
        private readonly Color focus = new Color(.22f, .31f, .23f, 1f);

        public void UseCockpitMaterial()
        {
            if (cockpitMaterial == null) return;
            foreach (var graphic in GetComponentsInChildren<Graphic>(true)) graphic.material = cockpitMaterial;
        }

        private void Awake()
        {
            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                rows[i].button.onClick.AddListener(() => Activate(index));
            }
        }
        public void Show(string title, string subtitle, string info, MenuOption[] options, string help, int selected = 0)
        {
            Visible = true;
            gameObject.SetActive(true);
            group.alpha = 1f;
            group.interactable = true;
            heading.text = title;
            eyebrow.text = subtitle;
            introduction.text = info;
            footer.text = help;
            Options = options;
            Selected = Mathf.Clamp(selected, 0, Mathf.Max(0, options.Length - 1));
            bool large = options.Length <= 4;
            float spacing = large ? 116f : 70f;
            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                row.transform.gameObject.SetActive(i < options.Length);
                if (i >= options.Length) continue;
                var option = options[i];
                row.transform.anchoredPosition = new Vector2(0f, -i * spacing);
                row.transform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, spacing - 12f);
                row.title.text = option.title;
                row.title.fontSize = options.Length <= 4 ? 34 : 27;
                row.caption.text = option.progress >= 0f ? "" : option.caption ?? "";
                row.caption.fontSize = options.Length <= 4 ? 22 : 16;
                row.value.text = option.value ?? "";
                row.title.rectTransform.anchoredPosition = new Vector2(-91f, large ? -25f : -21f);
                row.caption.rectTransform.anchoredPosition = new Vector2(-91f, large ? -63f : -47f);
                row.caption.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, large ? 33f : 22f);
                row.marker.rectTransform.anchoredPosition = new Vector2(-485f, -(spacing - 12f) * .5f);
                row.value.rectTransform.anchoredPosition = new Vector2(380f, -(spacing - 12f) * .5f);
                row.lockIcon.gameObject.SetActive(!option.enabled);
                row.button.interactable = option.enabled;
                row.title.color = option.enabled ? new Color(.96f, .96f, .89f) : new Color(.48f, .53f, .49f);
                row.progress.gameObject.SetActive(option.progress >= 0f);
                row.progress.fillAmount = Mathf.Clamp01(option.progress);
            }
            if (options.Length > 0 && !options[Selected].enabled) Move(1);
        }

        public void Hide()
        {
            Visible = false;
            group.alpha = 0f;
            group.interactable = false;
        }

        public void Move(int direction)
        {
            if (!Visible || Options.Length == 0) return;
            for (int i = 0; i < Options.Length; i++)
            {
                Selected = (Selected + direction + Options.Length) % Options.Length;
                if (Options[Selected].enabled) break;
            }
            SelectedChanged?.Invoke(Selected);
        }
        public void Activate(int index)
        {
            if (!Visible || index < 0 || index >= Options.Length || !Options[index].enabled) return;
            Selected = index;
            Options[index].click?.Invoke();
        }
        public void Adjust(int direction)
        {
            if (Visible && Options.Length > 0) Options[Selected].adjust?.Invoke(direction);
        }
        public void SetHelp(string value) => footer.text = value;

        public IEnumerator Fade(float target, float seconds)
        {
            float from = group.alpha;
            for (float time = 0f; time < seconds; time += Time.unscaledDeltaTime)
            {
                group.alpha = Mathf.Lerp(from, target, Mathf.SmoothStep(0f, 1f, time / seconds));
                yield return null;
            }
            group.alpha = target;
        }

        private void Update()
        {
            if (!Visible) return;
            float blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 15f);
            for (int i = 0; i < Options.Length; i++)
            {
                bool selected = i == Selected && Options[i].enabled;
                rows[i].background.color = Color.Lerp(rows[i].background.color, selected ? focus : normal, blend);
                rows[i].marker.color = new Color(.70f, .82f, .39f, selected ? 1f : 0f);
            }
            var mouse = Mouse.current;
            Camera view = Camera.main;
            if (mouse == null || view == null || UnityEngine.XR.XRSettings.isDeviceActive) return;
            Vector2 pointer = mouse.position.ReadValue();
            bool moved = (pointer - previousPointer).sqrMagnitude > .1f;
            previousPointer = pointer;
            for (int i = 0; i < Options.Length; i++)
            {
                if (!Options[i].enabled || !RectTransformUtility.RectangleContainsScreenPoint(rows[i].transform, pointer, view)) continue;
                if (moved) Selected = i;
                if (mouse.leftButton.wasPressedThisFrame) rows[i].button.onClick.Invoke();
                break;
            }
        }
    }
}
