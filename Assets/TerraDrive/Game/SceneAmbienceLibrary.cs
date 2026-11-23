using System;
using UnityEngine;

namespace TerraDrive.Game
{
    public sealed class SceneAmbienceLibrary : ScriptableObject
    {
        [Serializable]
        public sealed class Layer
        {
            public string label;
            public AudioClip clip;
            [Range(0f, 1f)] public float gain;
            [Range(0f, .5f)] public float variation = .12f;
            [Tooltip("Position in the scene. Used only for a spatial layer.")]
            public Vector3 position;
            [Tooltip("Metres to silence. Leave at zero for a stereo background layer.")]
            [Min(0f)] public float range;
        }

        [Serializable]
        public sealed class Profile
        {
            public string sceneName;
            public Layer[] layers = Array.Empty<Layer>();
        }

        public AudioClip menuMusic;
        [Range(0f, 1f)] public float musicGain = .28f;
        public Profile[] profiles = Array.Empty<Profile>();
    }
}
