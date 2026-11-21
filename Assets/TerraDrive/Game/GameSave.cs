using System;
using UnityEngine;

namespace TerraDrive.Game
{
    [Serializable]
    public sealed class GameSaveData
    {
        public int version = 1;
        public bool[] completed = new bool[GameSave.RouteCount];
        public float masterVolume = .85f;
        public float engineVolume = 1f;
        public int controlMode;
        public int[] menuButtons;
    }

    public sealed class GameSave
    {
        public const int RouteCount = 3;
        public static string ActiveProfile { get; set; } = "Player";
        public GameSaveData Data { get; private set; }
        private readonly string key;

        public GameSave(string profile)
        {
            key = "TerraDrive.Game.v1." + profile;
            try { Data = JsonUtility.FromJson<GameSaveData>(PlayerPrefs.GetString(key, "")); }
            catch (ArgumentException) { Data = null; }
            Data ??= new GameSaveData();
            if (Data.completed == null) Data.completed = new bool[RouteCount];
            Array.Resize(ref Data.completed, RouteCount);
            if (Data.menuButtons != null && Data.menuButtons.Length != 6) Data.menuButtons = null;
            Data.masterVolume = FiniteVolume(Data.masterVolume);
            Data.engineVolume = FiniteVolume(Data.engineVolume);
            Data.controlMode = Mathf.Clamp(Data.controlMode, 0, 2);
        }

        private static float FiniteVolume(float value) => float.IsFinite(value) ? Mathf.Clamp01(value) : .85f;
        public bool IsCompleted(int index) => index >= 0 && index < RouteCount && Data.completed[index];
        public bool GameCompleted => Array.TrueForAll(Data.completed, completed => completed);

        public bool Unlocked(int index)
        {
            if (index < 0 || index >= RouteCount) return false;
            for (int previous = 0; previous < index; previous++)
                if (!IsCompleted(previous)) return false;
            return true;
        }

        public void Complete(int index)
        {
            if (!Unlocked(index) || IsCompleted(index)) return;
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
