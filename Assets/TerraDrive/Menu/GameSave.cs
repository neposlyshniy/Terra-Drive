using System;
using UnityEngine;

namespace TerraDrive.Game
{
    [Serializable]
    public sealed class GameSaveData
    {
        public const float DefaultMaster = .85f;
        public const float DefaultCategory = 1f;
        public int version = 1;
        public bool[] completed = new bool[GameSave.RouteCount];
        public float masterVolume = DefaultMaster;
        public float engineVolume = DefaultCategory;
        public float environmentVolume = DefaultCategory;
        public float surfaceVolume = DefaultCategory;
        public float musicVolume = DefaultCategory;
        public float interfaceVolume = DefaultCategory;
        public int controlMode = 1;
        public bool controlModeExplicit;
        public GameGraphicsSettings graphics = new();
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
            Data = new GameSaveData();
            try
            {
                string saved = PlayerPrefs.GetString(key, "");
                if (!string.IsNullOrEmpty(saved))
                {
                    JsonUtility.FromJsonOverwrite(saved, Data);
                }
            }
            catch (ArgumentException)
            {
                Data = new GameSaveData();
            }

            Data.completed ??= new bool[RouteCount];
            Array.Resize(ref Data.completed, RouteCount);
            Data.masterVolume = FiniteVolume(Data.masterVolume, GameSaveData.DefaultMaster);
            Data.engineVolume = FiniteVolume(Data.engineVolume);
            Data.environmentVolume = FiniteVolume(Data.environmentVolume);
            Data.surfaceVolume = FiniteVolume(Data.surfaceVolume);
            Data.musicVolume = FiniteVolume(Data.musicVolume);
            Data.interfaceVolume = FiniteVolume(Data.interfaceVolume);
            Data.graphics ??= new GameGraphicsSettings();
            Data.graphics.Validate();
            Data.controlMode = Mathf.Clamp(Data.controlMode, 0, 2);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (profile == "Player" && !Data.controlModeExplicit)
            {
                Data.controlMode = 1;
            }
#endif
        }

        private static float FiniteVolume(float value,
            float fallback = GameSaveData.DefaultCategory) => float.IsFinite(value) ? Mathf.Clamp01(value) : fallback;
        public void ResetAudio()
        {
            Data.masterVolume = GameSaveData.DefaultMaster;
            Data.engineVolume = GameSaveData.DefaultCategory;
            Data.environmentVolume = GameSaveData.DefaultCategory;
            Data.surfaceVolume = GameSaveData.DefaultCategory;
            Data.musicVolume = GameSaveData.DefaultCategory;
            Data.interfaceVolume = GameSaveData.DefaultCategory;
            Save();
        }

        public bool IsCompleted(int index) => index >= 0 && index < RouteCount && Data.completed[index];
        public bool GameCompleted => Array.TrueForAll(Data.completed, completed => completed);

        public bool Unlocked(int index)
        {
            if (index < 0 || index >= RouteCount)
            {
                return false;
            }

            for (int previous = 0; previous < index; previous++)
            {
                if (!IsCompleted(previous))
                {
                    return false;
                }
            }
            return true;
        }

        public void Complete(int index)
        {
            if (!Unlocked(index) || IsCompleted(index))
            {
                return;
            }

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
