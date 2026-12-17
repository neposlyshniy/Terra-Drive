using UnityEngine;

namespace TerraDrive.Environment
{
    public sealed class TireAudioLibrary : ScriptableObject
    {
        public AudioClip dryEarth;
        public AudioClip dampEarth;
        public AudioClip gravel;
        public AudioClip mud;
        public AudioClip deepMud;
        public AudioClip grass;
        public AudioClip water;
        public AudioClip[] waterEntry;
        public AudioClip[] waterExit;
        [Range(0f, 1f)]
        public float rollingGain = .48f;
        [Range(0f, 1f)]
        public float splashGain = .49f;
        internal AudioClip[] RollingClips() => new[]
        {
            dryEarth,
            dampEarth,
            gravel,
            mud,
            deepMud,
            grass,
            water
        };
    }
}
