using UnityEditor;
using UnityEngine;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Editor-only diagnostics; never draws into Game View or an XR eye.</summary>
    public sealed class MotionTelemetryWindow : EditorWindow
    {
        [SerializeField] private VehicleMotionTelemetry source;
        private double nextRepaint;
        private static readonly string[] Names = { "Pitch", "Roll", "Yaw", "Surge", "Sway", "Heave" };
        private static readonly string[] Units = { "° (нос вниз +)", "° (Unity +Z)", "°/с", "м/с² (вперёд +)", "м/с² (вправо +)", "м/с² (вверх +)" };

        [MenuItem("Tools/Terra Drive/Motion/Telemetry diagnostics")]
        public static void Open() => GetWindow<MotionTelemetryWindow>("Телеметрия багги");
        private void OnEnable() { minSize = new Vector2(660, 400); EditorApplication.update += Refresh; }
        private void OnDisable() => EditorApplication.update -= Refresh;
        private void Refresh()
        { if (EditorApplication.timeSinceStartup < nextRepaint) return; nextRepaint = EditorApplication.timeSinceStartup + 0.1; Repaint(); }

        private void OnGUI()
        {
            using var labels = new LabelWidthScope(225);
            EditorGUILayout.HelpBox("ТОЛЬКО ПАМЯТЬ. Аппаратного вывода нет. Ограничения — тестовые, не пределы платформы.", MessageType.Info);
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
        }

        private readonly struct LabelWidthScope : System.IDisposable
        {
            private readonly float previous;
            public LabelWidthScope(float width) { previous = EditorGUIUtility.labelWidth; EditorGUIUtility.labelWidth = width; }
            public void Dispose() => EditorGUIUtility.labelWidth = previous;
        }
    }
}
