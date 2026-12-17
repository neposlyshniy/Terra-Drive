using System;
using UnityEngine;

namespace TerraDrive.Game
{
    public sealed class AmbientClips : ScriptableObject
    {
        [Serializable]
        public sealed class Layer
        {
            public string label;
            public AudioClip clip;
            [Range(0f, 1f)]
            public float gain;
            [Range(0f, .5f)]
            public float variation = .12f;
            public Vector3 position;
            [Min(0f)]
            public float range;
        }

        [Serializable]
        public sealed class Profile
        {
            public string sceneName;
            public Layer[] layers = Array.Empty<Layer>();
        }

        public AudioClip menuMusic;
        [Range(0f, 1f)]
        public float musicGain = .28f;
        public Profile[] profiles = Array.Empty<Profile>();
    }
}
