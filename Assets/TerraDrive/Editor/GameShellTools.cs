using TerraDrive.Game;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    public static class GameShellTools
    {
        private const string ResetProgressMenu = "Tools/Terra Drive/Game/Reset player progression";

        [MenuItem(ResetProgressMenu)]
        private static void ResetProgress()
        {
            if (!EditorUtility.DisplayDialog("Сброс прохождения Terra Drive",
                "Сбросить прохождения профиля Player? Настройки звука и кнопок сохранятся.", "Сбросить", "Отмена")) return;
            new GameSave("Player").ResetProgress();
            Debug.Log("Terra Drive: player progression reset.");
        }

        [MenuItem(ResetProgressMenu, true)]
        private static bool CanResetProgress() => !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    [CustomEditor(typeof(MenuButtonBindings))]
    internal sealed class MenuButtonBindingsEditor : UnityEditor.Editor
    {
        private static readonly string[] Labels = { "Вверх", "Вниз", "Влево", "Вправо", "Подтверждение", "Назад / пауза" };
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.HelpBox("Начальные назначения для новых профилей. Ноль — свободно. Номера 1–127 проверьте на реальном руле. Личные назначения сохраняются через меню игры.", MessageType.Info);
            var values = serializedObject.FindProperty("buttons");
            values.arraySize = 6;
            for (int i = 0; i < 6; i++)
                values.GetArrayElementAtIndex(i).intValue = Mathf.Clamp(EditorGUILayout.IntField(Labels[i],
                    values.GetArrayElementAtIndex(i).intValue), 0, 127);
            serializedObject.ApplyModifiedProperties();
        }
    }
}
