using UnityEditor;
using UnityEngine;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Editor-only diagnostics; never draws into Game View or an XR eye.</summary>
    public sealed class MotionTelemetryWindow : EditorWindow
    {
        [SerializeField] private VehicleMotionTelemetry source;
        private double nextRepaint;
        private Vector2 scroll;
        private static readonly string[] Names = { "Pitch", "Roll", "Yaw", "Surge", "Sway", "Heave" };
        private static readonly string[] Units = { "° (нос вниз +)", "° (Unity +Z)", "°/с", "м/с² (вперёд +)", "м/с² (вправо +)", "м/с² (вверх +)" };

        [MenuItem("Tools/Terra Drive/Motion/Telemetry diagnostics")]
        public static void Open() => GetWindow<MotionTelemetryWindow>("Телеметрия багги");
        private void OnEnable() { minSize = new Vector2(720, 700); EditorApplication.update += Refresh; }
        private void OnDisable() => EditorApplication.update -= Refresh;
        private void Refresh()
        { if (EditorApplication.timeSinceStartup < nextRepaint) return; nextRepaint = EditorApplication.timeSinceStartup + 0.1; Repaint(); }

        private void OnGUI()
        {
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            DrawContents();
        }

        private void DrawContents()
        {
            using var labels = new LabelWidthScope(225);
            EditorGUILayout.HelpBox("ТЕСТ: память или отдельный TEST-канал Windows. Аппаратный вывод запрещён. Ограничения — тестовые.", MessageType.Info);
            if (source == null) source = UnityEngine.Object.FindFirstObjectByType<VehicleMotionTelemetry>();
            source = (VehicleMotionTelemetry)EditorGUILayout.ObjectField("Источник", source, typeof(VehicleMotionTelemetry), true);
            if (source == null) { EditorGUILayout.HelpBox("Откройте Forest Valley с объектом телеметрии.", MessageType.Info); return; }
            EditorGUILayout.ObjectField("Rigidbody (только чтение)", source.body, typeof(Rigidbody), true);
            var frame = source.Snapshot;
            EditorGUILayout.LabelField("Режим", source.mode.ToString());
            EditorGUILayout.LabelField("Состояние", source.State.ToString());
            EditorGUILayout.LabelField("Актуальность", frame.Valid ? "Свежий кадр" : "Недействительно — наружу только нули");
            EditorGUILayout.LabelField("Возраст последнего кадра", double.IsInfinity(source.AgeSeconds) ? "—" : source.AgeSeconds.ToString("F3") + " с");
            EditorGUILayout.LabelField("Последовательность", frame.Sequence.ToString());
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            { GUILayout.Label("Канал", GUILayout.Width(70)); GUILayout.Label("Исходный", GUILayout.Width(90)); GUILayout.Label("Обработанный", GUILayout.Width(105)); GUILayout.Label("Единицы"); }
            for (int i = 0; i < 6; i++) using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(Names[i], GUILayout.Width(70));
                GUILayout.Label(frame.Raw[i].ToString("F3"), GUILayout.Width(90));
                GUILayout.Label(frame.Filtered[i].ToString("F3") + ((frame.LimitedChannels & (1 << i)) != 0 ? " *" : ""), GUILayout.Width(105));
                GUILayout.Label(Units[i]);
            }
            if (frame.LimitedChannels != 0) EditorGUILayout.HelpBox("* Применено тестовое программное ограничение.", MessageType.Info);
            if (!string.IsNullOrEmpty(source.Error)) EditorGUILayout.HelpBox(source.Error, MessageType.Warning);
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying)) using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Остановить телеметрию")) source.StopPreview();
                if (GUILayout.Button("Перезапустить тест в памяти")) source.RestartPreview();
            }
            if (!EditorApplication.isPlaying) EditorGUILayout.HelpBox("Play Mode остановлен. Фильтры и тестовые пределы настраиваются в Inspector источника.", MessageType.None);
            DrawTransport(source.GetComponent<MotionTestTransport>());
        }

        private static void DrawTransport(MotionTestTransport transport)
        {
            EditorGUILayout.Space();
            if (transport == null) { EditorGUILayout.LabelField("Транспорт", "Не добавлен — только память"); return; }
            EditorGUILayout.LabelField("Режим передачи", transport.Running ? "TEST shared memory (не оборудование)" : "Выключен — требуется явный запуск");
            EditorGUILayout.LabelField("Тестовый канал", transport.ActiveChannel);
#if UNITY_EDITOR_WIN
            var status = transport.Diagnostics;
            EditorGUILayout.LabelField("Отправитель", status.State.ToString());
            EditorGUILayout.LabelField("Приёмник / отдельный процесс", status.Receiver + " / " + (MotionTestReceiverProcess.Running ? "работает" : "остановлен"));
            EditorGUILayout.LabelField("Частота отправки / чтения", status.SendHz.ToString("F1") + " / " + status.ReceiveHz.ToString("F1") + " Гц (номинал " + transport.nominalHz + ")");
            EditorGUILayout.LabelField("Передано / подтверждено", status.Writes + " / " + status.ReceiverReads);
            EditorGUILayout.LabelField("Несовпадения / NaN, Inf", status.Mismatches + " / " + status.InvalidReads);
            using (new EditorGUILayout.HorizontalScope())
            { GUILayout.Label("Канал", GUILayout.Width(70)); GUILayout.Label("Последняя запись", GUILayout.Width(135)); GUILayout.Label("Последнее чтение", GUILayout.Width(135)); }
            for (int i = 0; i < 6; i++) using (new EditorGUILayout.HorizontalScope())
            { GUILayout.Label(Names[i], GUILayout.Width(70)); GUILayout.Label(status.Sent[i].ToString("F3"), GUILayout.Width(135)); GUILayout.Label(status.Received[i].ToString("F3"), GUILayout.Width(135)); }
            if (!string.IsNullOrEmpty(status.Error)) EditorGUILayout.HelpBox(status.Error, MessageType.Warning);
#endif
            if (!string.IsNullOrEmpty(transport.StartError)) EditorGUILayout.HelpBox(transport.StartError, MessageType.Warning);
            if (!string.IsNullOrEmpty(MotionTestReceiverProcess.Error)) EditorGUILayout.HelpBox(MotionTestReceiverProcess.Error, MessageType.Warning);
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying)) using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Запустить TEST-отправитель")) transport.StartTest();
                if (GUILayout.Button("Остановить отправитель")) transport.StopTest();
                if (GUILayout.Button("Запустить TEST-приёмник")) MotionTestReceiverProcess.Start(transport.ActiveChannel);
                if (GUILayout.Button("Закрыть приёмник")) MotionTestReceiverProcess.Stop();
            }
            if (MotionTestReceiverProcess.ReportPath != null) EditorGUILayout.LabelField("Отчёт приёмника", MotionTestReceiverProcess.ReportPath);
        }

        private readonly struct LabelWidthScope : System.IDisposable
        {
            private readonly float previous;
            public LabelWidthScope(float width) { previous = EditorGUIUtility.labelWidth; EditorGUIUtility.labelWidth = width; }
            public void Dispose() => EditorGUIUtility.labelWidth = previous;
        }
    }
}
