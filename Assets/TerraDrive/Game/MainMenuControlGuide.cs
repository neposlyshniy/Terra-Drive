using MOZA;
using TerraDrive.Hardware;
using UnityEngine;
using UnityEngine.UI;
using static TerraDrive.Game.HardwareControlLabels;

namespace TerraDrive.Game
{
    internal sealed class MainMenuControlGuide
    {
        public RectTransform Root { get; }
        private readonly MenuTheme theme;
        private readonly Text menu, driving;

        public MainMenuControlGuide(Transform parent, MenuTheme theme)
        {
            this.theme = theme;
            Root = Rect("Управление — оборудование", parent, new Vector2(991, -17), new Vector2(850, 792));
            var plate = Root.gameObject.AddComponent<MenuPlate>();
            plate.raycastTarget = false;
            plate.slant = 26;
            plate.Paint(new Color(.085f, .09f, .10f, .96f), new Color(.030f, .033f, .038f, .97f), theme.outline, 2f);

            Label("УПРАВЛЕНИЕ", 365, 82, 62, theme.white, true);
            var accent = Rect("Разделитель", Root, new Vector2(0, 267), new Vector2(718, 3)).gameObject.AddComponent<Image>();
            accent.color = theme.orange;
            accent.raycastTarget = false;

            Label("MOZA R5  ·  МЕНЮ", 243, 49, 33, theme.orangeLight, true);
            menu = Label("", 185, 135, 32, theme.white);
            Label("MOZA R5  ·  БАГГИ", 40, 48, 33, theme.orangeLight, true);
            driving = Label("", -16, 132, 32, theme.white);
            Label("THRUSTMASTER T.16000M", -157, 50, 33, theme.orangeLight, true);
            Label("Продольная ось переключает на один шаг.\nR — назад, N — нейтраль, F — вперёд.\nПосле каждого шага — рычаг в центр.\nСтойте, отпустите газ и держите тормоз.", -212, 167, 31, theme.white);
        }

        public void Refresh(SimulatorControls controls)
        {
            var buttons = controls.menu;
            string navigation = buttons[0] == (int)MozaButton.DpadUp && buttons[1] == (int)MozaButton.DpadDown
                ? "Крестовина вверх / вниз — перемещение"
                : Join("  ·  ", Action(buttons[0], "вверх"), Action(buttons[1], "вниз"));
            menu.text = Join("\n", navigation,
                Join("  ·  ", Action(buttons[4], "выбрать"), Action(buttons[5], "назад")),
                "«Начать игру», затем выберите маршрут.");

            driving.text = Join("\n", "Руль — поворот. Педали — газ и тормоз.",
                Action(controls.ignition, "запустить двигатель"), Action(controls.pause, "пауза"));
        }

        private Text Label(string content, float top, float height, int size, Color color, bool title = false)
        {
            var rect = Rect(content.Length == 0 ? "Назначения" : content.Split('\n')[0], Root,
                new Vector2(2, top - height * .5f), new Vector2(718, height));
            var text = rect.gameObject.AddComponent<Text>();
            text.text = content;
            text.font = title ? theme.displayFont : theme.bodyFont;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAnchor.UpperLeft;
            text.raycastTarget = false;
            text.resizeTextForBestFit = !title;
            text.resizeTextMinSize = 27;
            text.resizeTextMaxSize = size;
            return text;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }
    }
}
