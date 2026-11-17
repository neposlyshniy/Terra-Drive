using UnityEditor;
using UnityEngine;

namespace TerraDrive.Input.Moza.Editor
{
    public sealed class MozaDiagnosticsWindow : EditorWindow
    {
        private MozaDrivingInput source;
        private Vector2 scroll;
        private double nextRepaint;
        [MenuItem("Tools/Terra Drive/MOZA/Diagnostics")]
        public static void Open() => GetWindow<MozaDiagnosticsWindow>("MOZA — Terra Drive");
        private void OnEnable() { minSize = new Vector2(650, 500); EditorApplication.update += Refresh; }
        private void OnDisable() => EditorApplication.update -= Refresh;
        private void Refresh() { if (EditorApplication.timeSinceStartup < nextRepaint) return; nextRepaint = EditorApplication.timeSinceStartup + 0.1; Repaint(); }
        private void OnGUI()
        {
            using var view = new EditorGUILayout.ScrollViewScope(scroll); scroll = view.scrollPosition;
            EditorGUILayout.HelpBox("Keyboard не запускает SDK. MOZA/Auto + WindowsSdk запускают настоящий SDK только в Play. Для домашней проверки выбирайте SoftwareSimulator. Force Feedback не реализован.", MessageType.Info);
            if (source == null) source = Object.FindFirstObjectByType<MozaDrivingInput>();
            source = (MozaDrivingInput)EditorGUILayout.ObjectField("Выбор ввода", source, typeof(MozaDrivingInput), true);
            if (source == null) { EditorGUILayout.LabelField("Откройте Forest Valley."); return; }
            var mode = (DrivingInputMode)EditorGUILayout.EnumPopup("Режим управления", source.Mode);
            if (mode != source.Mode) { Undo.RecordObject(source, "Change input mode"); source.Mode = mode; EditorUtility.SetDirty(source); }
            var shared=TerraDrive.Hardware.SimulatorControls.Current;
            var backend = (MozaBackend)EditorGUILayout.EnumPopup("Источник MOZA (общий)", shared.backend);
            if (backend != shared.backend) { shared.backend=backend;shared.Save(out _); }
            source.backend=shared.backend;
            EditorGUILayout.LabelField("SDK", source.SdkStatus);
            EditorGUILayout.LabelField("Угол / диапазон", source.SteeringStatus);
            EditorGUILayout.LabelField("Подключение", source.DeviceState.ToString());
            EditorGUILayout.LabelField("Текущий ввод", source.Selected.ToString());
            if (source.TryGetButtons(out var buttonFrame))
            {
                var names = new System.Text.StringBuilder();
                for (int i = 1; i < 128; i++) if (buttonFrame.Held(i)) { if (names.Length > 0) names.Append(", "); names.Append(i); }
                EditorGUILayout.LabelField("Нажатые кнопки SDK (1–127)", names.Length == 0 ? "—" : names.ToString());
            }
            else EditorGUILayout.LabelField("Кнопки SDK", "Нет свежего снимка; Keyboard не опрашивает SDK");
            var seatButtons = Object.FindFirstObjectByType<TerraDrive.VR.MozaSeatButtons>();
            if (seatButtons != null && !string.IsNullOrEmpty(seatButtons.Error)) EditorGUILayout.HelpBox(seatButtons.Error, MessageType.Warning);
            EditorGUILayout.LabelField("Владелец ввода", !EditorApplication.isPlaying ? "Play остановлен" : source.OwnsInput ? "Единственный выбор источника" : "Не привязан / конфликт");
            if (source.Mode != DrivingInputMode.Keyboard && source.DeviceState == MozaDeviceState.NoDevice)
                EditorGUILayout.HelpBox(source.backend == MozaBackend.SoftwareSimulator ? "Имитируемое устройство отключено. Это программный тест, SDK не используется." : "Руль MOZA не обнаружен. Проверьте подключение устройства и MOZA Pit House.", MessageType.Warning);
            if (source.DeviceState == MozaDeviceState.PitHouseNotReady)
                EditorGUILayout.HelpBox("MOZA Pit House не готов. Запустите его и проверьте, что он видит устройство.", MessageType.Warning);
            if (source.Mode == DrivingInputMode.Auto && source.Selected == DrivingInputSource.Keyboard)
                EditorGUILayout.HelpBox("Сейчас используется клавиатура. При передаче управления отпустите удерживаемые кнопки.", MessageType.Info);
            if (source.WaitingForRelease) EditorGUILayout.HelpBox("Для передачи управления отпустите газ и тормоз, верните руль к центру.", MessageType.Warning);
            var command = source.Command; var raw = source.Raw;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Канал", "Команда / исходное значение");
            EditorGUILayout.LabelField("Поворот", command.Steer.ToString("F3") + " / " + raw.Steering.ToString("F3"));
            EditorGUILayout.LabelField("Газ", command.Throttle.ToString("F3") + " / " + raw.Throttle.ToString("F3"));
            EditorGUILayout.LabelField("Тормоз", command.Brake.ToString("F3") + " / " + raw.Brake.ToString("F3"));
            if (!string.IsNullOrEmpty(source.Error)) EditorGUILayout.HelpBox(source.Error, MessageType.Warning);
            if (source.backend == MozaBackend.SoftwareSimulator)
            {
                EditorGUILayout.HelpBox("ПРОГРАММНАЯ ИМИТАЦИЯ. Не проверка настоящего оборудования.", MessageType.Info);
                source.simulatedConnected = EditorGUILayout.Toggle("Имитировать подключение", source.simulatedConnected);
                source.freezeSimulator = EditorGUILayout.Toggle("Заморозить данные", source.freezeSimulator);
                source.simulatedSteering = EditorGUILayout.Slider("Тестовый руль", source.simulatedSteering, -1, 1);
                source.simulatedThrottle = EditorGUILayout.Slider("Тестовый газ", source.simulatedThrottle, 0, 1);
                source.simulatedBrake = EditorGUILayout.Slider("Тестовый тормоз", source.simulatedBrake, 0, 1);
            }
            if(GUILayout.Button("Открыть общие настройки всех уровней")) TerraDrive.Hardware.Editor.SimulatorControlsWindow.Open();
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
                if (GUILayout.Button("Повторить подключение / сбросить передачу управления")) source.RetryDevice();
            if (!EditorApplication.isPlaying) EditorGUILayout.HelpBox("Play остановлен. Калибровка, backend и кнопки общие: Hardware → Shared simulator controls. Режим здесь временный; постоянный Keyboard/Auto/MOZA сохраняется игровыми настройками.", MessageType.None);
        }
    }
}
