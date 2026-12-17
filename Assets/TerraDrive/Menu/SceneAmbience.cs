using System.Collections.Generic;
using UnityEngine;

namespace TerraDrive.Game
{
    [DisallowMultipleComponent]
    public sealed class SceneAmbience : MonoBehaviour
    {
        private const string LibraryPath = "TerraDrive/SceneAmbienceLibrary";
        private struct Voice
        {
            public AudioSource source;
            public float gain, variation, phase, period;
        }

        private readonly List<Voice> environment = new();
        private GameFlow flow;
        private AudioSource music;
        private float musicGain;
        private float clock;
        internal static void Attach(GameFlow flow)
        {
            if (flow.TryGetComponent<SceneAmbience>(out _))
            {
                return;
            }
            var library = Resources.Load<AmbientClips>(LibraryPath);
            if (library == null)
            {
                return;
            }

            flow.gameObject.AddComponent<SceneAmbience>().Configure(flow, library);
        }

        private void Configure(GameFlow game, AmbientClips library)
        {
            flow = game;
            var parent = transform;
            if (library.menuMusic != null)
            {
                music = CreateVoice("Menu music", parent, library.menuMusic);
                music.priority = 120;
                musicGain = library.musicGain;
                if (flow.mainMenu)
                {
                    music.Play();
                }
            }

            foreach (var profile in library.profiles)
            {
                if (profile.sceneName != gameObject.scene.name)
                {
                    continue;
                }
                var random = new System.Random();
                foreach (var layer in profile.layers)
                {
                    if (layer.clip == null || layer.gain <= 0f)
                    {
                        continue;
                    }
                    var source = CreateVoice(layer.label, parent, layer.clip);
                    if (layer.range > 0f)
                    {
                        source.transform.position = layer.position;
                        source.spatialBlend = 1f;
                        source.minDistance = 3f;
                        source.maxDistance = Mathf.Max(4f, layer.range);
                        source.rolloffMode = AudioRolloffMode.Custom;
                        source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(new Keyframe(0f, 1f),
                            new Keyframe(.16f, .74f), new Keyframe(.40f, .31f), new Keyframe(.72f, .075f), new Keyframe(1f,
                            0f)));
                    }

                    source.timeSamples = (int)(random.NextDouble() * source.clip.samples);
                    source.Play();
                    environment.Add(new Voice { source = source, gain = layer.gain, variation = layer.variation,
                        period = Mathf.Lerp(19f, 39f, (float)random.NextDouble()),
                        phase = (float)random.NextDouble() * 2f * Mathf.PI });
                }

                break;
            }
        }

        private static AudioSource CreateVoice(string label, Transform parent, AudioClip clip)
        {
            var source = Instantiate(Resources.Load<AudioSource>("Effects/Ambience"), parent, false);
            source.name = label;
            source.clip = clip;
            return source;
        }

        private void Update()
        {
            if (flow == null)
            {
                return;
            }

            float delta = Time.unscaledDeltaTime;
            clock += delta;
            bool loading = flow.State == GameFlow.FlowState.Loading;
            bool choosing = flow.panel != null && flow.panel.Visible && flow.panel.Layout == MenuLayout.Routes;
            bool showMusic = !loading && (flow.mainMenu || choosing);
            float blend = 1f - Mathf.Exp(-delta / (loading ? .078f : .46f));
            if (music != null)
            {
                if (showMusic && !music.isPlaying)
                {
                    music.UnPause();
                }
                if (showMusic && !music.isPlaying)
                {
                    music.Play();
                }

                music.volume = Mathf.Lerp(music.volume, showMusic ? musicGain * GameAudioLevels.Music : 0f, blend);
                if (!showMusic && music.isPlaying && music.volume < .001f)
                {
                    music.Pause();
                }
            }

            float ambienceGain = (loading ? 0f : choosing ? .68f : 1f) * GameAudioLevels.Environment;
            foreach (var voice in environment)
            {
                float drift = Mathf.Sin(clock * (2f * Mathf.PI / voice.period) + voice.phase);
                float target = voice.gain * ambienceGain * (1f + voice.variation * drift);
                voice.source.volume = Mathf.Lerp(voice.source.volume, target, blend);
            }
        }

        private void OnDisable()
        {
            if (music != null)
            {
                music.Pause();
            }

            foreach (var voice in environment)
            {
                voice.source.Pause();
            }
        }

        private void OnEnable()
        {
            foreach (var voice in environment)
            {
                voice.source.UnPause();
            }
        }
    }
}
