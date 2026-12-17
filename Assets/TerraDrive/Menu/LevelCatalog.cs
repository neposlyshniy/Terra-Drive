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
            public string description;
            public string scenePath;
            public bool HasScene => !string.IsNullOrWhiteSpace(scenePath) && Application.CanStreamedLevelBeLoaded(scenePath);
        }

        public string mainMenuScene = "Assets/Scenes/MainMenu.unity";
        public Level[] levels = Array.Empty<Level>();
        public int FindScene(string path) => Array.FindIndex(levels, l => l.scenePath == path);
    }
}
