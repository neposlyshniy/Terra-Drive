using System;
using UnityEngine;

namespace TerraDrive.Game
{
    [CreateAssetMenu(menuName = "Terra Drive/Level catalog")]
    public sealed class LevelCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Level
        {
            public string id;
            public string title;
            [TextArea] public string description;
            [Tooltip("Full scene path. Leave empty while the level is in development.")]
            public string scenePath;
            public bool HasScene => !string.IsNullOrWhiteSpace(scenePath)
                && Application.CanStreamedLevelBeLoaded(scenePath);
        }
        public string mainMenuScene = "Assets/Scenes/MainMenu.unity";
        public Level[] levels = Array.Empty<Level>();
        public int FindScene(string path) => Array.FindIndex(levels, l => l.scenePath == path);
    }
}
