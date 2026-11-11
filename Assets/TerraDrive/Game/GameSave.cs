using System;
using UnityEngine;

namespace TerraDrive.Game
{
    [Serializable]
    public sealed class GameSaveData
    {
        public int version = 1;
        public bool[] completed = new bool[3];
        public float masterVolume = .85f;
        public float engineVolume = 1f;
        public int controlMode;
        public int[] menuButtons;
    }

    public sealed class GameSave
    {
        public static string ActiveProfile { get; set; } = "Player";
        public GameSaveData Data { get; private set; }
        private readonly string key;

        public GameSave(string profile)
        {
            key = "TerraDrive.Game.v1." + profile;
            try { Data = JsonUtility.FromJson<GameSaveData>(PlayerPrefs.GetString(key, "")); }
            catch (ArgumentException) { Data = null; }
            Data ??= new GameSaveData();
            if (Data.completed == null) Data.completed = new bool[3];
            Array.Resize(ref Data.completed, 3);
            if (Data.menuButtons != null && Data.menuButtons.Length != 6) Data.menuButtons = null;
            Data.masterVolume = FiniteVolume(Data.masterVolume);
            Data.engineVolume = FiniteVolume(Data.engineVolume);
            Data.controlMode = Mathf.Clamp(Data.controlMode, 0, 2);
        }

        private static float FiniteVolume(float value) => float.IsFinite(value) ? Mathf.Clamp01(value) : .85f;
        public bool Unlocked(int index) => index == 0 || index > 0 && index <= Data.completed.Length && Data.completed[index - 1];
        public void Complete(int index)
        {
            if (index < 0 || index >= Data.completed.Length) return;
            Data.completed[index] = true;
            Save();
        }
        public void Save()
        {
            PlayerPrefs.SetString(key, JsonUtility.ToJson(Data));
            PlayerPrefs.Save();
        }
        public void ResetProgress()
        {
            Array.Clear(Data.completed, 0, Data.completed.Length);
            Save();
        }
    }
}
