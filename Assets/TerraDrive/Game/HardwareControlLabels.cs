using MOZA;

namespace TerraDrive.Game
{
    internal static class HardwareControlLabels
    {
        public static string Button(int value) => (MozaButton)value switch
        {
            MozaButton.None => "",
            MozaButton.Start => "START",
            MozaButton.Menu => "MENU",
            MozaButton.DpadUp => "крестовина вверх",
            MozaButton.DpadDown => "крестовина вниз",
            MozaButton.DpadLeft => "крестовина влево",
            MozaButton.DpadRight => "крестовина вправо",
            MozaButton.RightDpadUp => "правая крестовина вверх",
            MozaButton.RightDpadDown => "правая крестовина вниз",
            MozaButton.RightDpadLeft => "правая крестовина влево",
            MozaButton.RightDpadRight => "правая крестовина вправо",
            MozaButton.LeftPaddle => "левый лепесток",
            MozaButton.RightPaddle => "правый лепесток",
            _ => System.Enum.IsDefined(typeof(MozaButton), value)
                ? ((MozaButton)value).ToString().ToUpperInvariant() : $"кнопка №{value}"
        };

        public static string Action(int button, string action)
        {
            string label = Button(button);
            return string.IsNullOrEmpty(label) ? "" : label + " — " + action;
        }

        public static string Horizontal(int[] buttons, string action) =>
            buttons[2] == (int)MozaButton.DpadLeft && buttons[3] == (int)MozaButton.DpadRight
                ? "Крестовина влево / вправо — " + action
                : Join("  ·  ", Action(buttons[2], "уменьшить"), Action(buttons[3], "увеличить"));

        public static string Join(string separator, params string[] parts) =>
            string.Join(separator, System.Array.FindAll(parts, text => !string.IsNullOrEmpty(text)));
    }
}
