using UnityEngine;

namespace TerraDrive.Game
{
    internal static class GameAudioLevels
    {
        public static float Environment { get; private set; } = GameSaveData.DefaultCategory;
        public static float Surface { get; private set; } = GameSaveData.DefaultCategory;
        public static float Music { get; private set; } = GameSaveData.DefaultCategory;
        public static float Interface { get; private set; } = GameSaveData.DefaultCategory;

        public static void Apply(GameSaveData settings)
        {
            AudioListener.volume = settings.masterVolume;
            Environment = settings.environmentVolume;
            Surface = settings.surfaceVolume;
            Music = settings.musicVolume;
            Interface = settings.interfaceVolume;
        }
    }
}
