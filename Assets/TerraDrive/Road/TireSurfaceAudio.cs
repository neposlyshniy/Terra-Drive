using System.Collections.Generic;
using TerraDrive.Game;
using UnityEngine;

namespace TerraDrive.Environment
{
    [DefaultExecutionOrder(115), DisallowMultipleComponent]
    public sealed class TireSurfaceAudio : MonoBehaviour
    {
        private enum Bed
        {
            DryEarth,
            DampEarth,
            Gravel,
            Mud,
            DeepMud,
            Grass,
            Water
        }

        private const int BedCount = 7;
        private const float PlayThreshold = .0015f;
        private const string LibraryPath = "TerraDrive/TireSurfaceLibrary";
        private struct WheelState
        {
            public WheelCollider wheel;
            public Collider ground;
            public RoadSurfaceSection section;
            public TireSurfaceGround material;
            public Vector3 terrainSample;
            public float terrainRefresh;
            public bool submerged;
            public float wetDepth, drySeconds;
        }

        private struct Splash
        {
            public Vector3 position;
            public float gain, pitch;
        }

        private readonly Dictionary<TerrainCollider, TireSurfaceGround.TerrainMap> terrainMaps = new();
        private readonly float[] targets = new float[BedCount];
        private readonly float[] pitchWeights = new float[BedCount];
        private readonly AudioSource[] splashVoices = new AudioSource[3];
        private readonly float[] splashGains = new float[3];
        private readonly AudioSource[] beds = new AudioSource[BedCount];
        private readonly System.Random variation = new();
        private TireEffects provider;
        private TireAudioLibrary library;
        private WheelState[] contacts;
        private Rigidbody body;
        private float nextEntry, nextExit;
        private int previousEntry = -1, previousExit = -1;
        internal static void Attach(TireEffects response)
        {
            var vehicle = response.vehicle;
            if (vehicle.TryGetComponent<TireSurfaceAudio>(out var existing))
            {
                existing.provider = response;
                return;
            }
            var clips = Resources.Load<TireAudioLibrary>(LibraryPath);
            if (clips == null)
            {
                Debug.LogWarning("Terra Drive tire audio library is missing.", response);
                return;
            }

            vehicle.gameObject.AddComponent<TireSurfaceAudio>().Bind(response, clips);
        }

        private void Bind(TireEffects response, TireAudioLibrary clips)
        {
            provider = response;
            library = clips;
            body = GetComponent<Rigidbody>();
            var wheels = GetComponentsInChildren<WheelCollider>();
            contacts = new WheelState[wheels.Length];
            Vector3 centre = Vector3.zero;
            for (int i = 0; i < wheels.Length; i++)
            {
                contacts[i].wheel = wheels[i];
                centre += transform.InverseTransformPoint(wheels[i].transform.position);
            }
            var center = centre / Mathf.Max(1, wheels.Length);
            var loops = clips.RollingClips();
            for (int i = 0; i < loops.Length; i++)
            {
                var source = NewSource(((Bed)i).ToString(), center, .72f);
                source.clip = loops[i];
                source.loop = true;
                beds[i] = source;
            }

            for (int i = 0; i < splashVoices.Length; i++)
            {
                splashVoices[i] = NewSource("Water contact " + (i + 1), center, .9f);
            }
        }

        private AudioSource NewSource(string label, Vector3 center, float spatialBlend)
        {
            var source = Instantiate(Resources.Load<AudioSource>("Effects/Tires"), transform, false);
            source.name = label;
            source.transform.localPosition = center;
            source.spatialBlend = spatialBlend;
            return source;
        }

        private void FixedUpdate()
        {
            System.Array.Clear(targets, 0, BedCount);
            System.Array.Clear(pitchWeights, 0, BedCount);
            if (contacts == null || body == null || provider == null || !provider.isActiveAndEnabled ||
                    provider.surfaces == null)
            {
                return;
            }

            Splash entry = default, exit = default;
            float fullLoad = Mathf.Max(1f, body.mass * Physics.gravity.magnitude);
            for (int i = 0; i < contacts.Length; i++)
            {
                ref var contact = ref contacts[i];
                var wheel = contact.wheel;
                if (!wheel.enabled || !wheel.GetGroundHit(out var hit) || hit.collider == null)
                {
                    if ((contact.drySeconds += Time.fixedDeltaTime) > .18f)
                    {
                        contact.submerged = false;
                    }

                    continue;
                }
                ReadGround(ref contact, in hit);
                var sample = contact.section != null ? provider.surfaces.At(hit.point, false, hit.collider) : default;
                var velocity = Vector3.ProjectOnPlane(body.GetPointVelocity(hit.point), hit.normal);
                float speed = velocity.magnitude;
                float rimSpeed = Mathf.Abs(wheel.rpm) * wheel.radius * (2f * Mathf.PI / 60f);
                float slip = Mathf.Max(Mathf.Abs(hit.forwardSlip), .8f * Mathf.Abs(hit.sidewaysSlip));
                float spin = Fade(.1f, .75f, slip) * Fade(.35f, 4f, Mathf.Max(speed, rimSpeed));
                float rolling = Fade(.16f, 1.15f, speed) * Mathf.Lerp(.19f, 1f, Fade(1f, 17f, speed));
                float load = Mathf.Clamp(hit.force / fullLoad, 0f, .42f);
                float amount = load * Mathf.Min(1.12f, Mathf.Max(rolling + .18f * spin, .54f * spin));
                float pitch = Mathf.Lerp(.73f, 1.25f, Fade(.2f, 19f, Mathf.Max(speed, .52f * rimSpeed))) + .085f * spin;
                wheel.GetWorldPose(out var centre, out _);
                var bottom = centre - wheel.transform.up * wheel.radius;
                bottom.y = Mathf.Max(bottom.y, hit.point.y);
                float depth = provider.surfaces.WaterDepthAt(bottom);
                float wet = .92f * Fade(.004f, .12f, depth);
                float baseDamp = Mathf.Max(sample.wet, contact.section != null ? contact.section.wetness : 0f);
                float mud = contact.material.mud;
                float patch = Mathf.Clamp01(sample.mud);
                var material = contact.material;
                float deep = Fade(.78f, 2.65f, sample.mudDragAtTen) * patch;
                float dry = Mathf.Max(0f, 1f - material.damp - material.stone - mud - material.grass);
                float gravel = dry * .64f * sample.loose;
                float soil = (1f - wet) * (1f - patch) * amount;
                Add(Bed.DryEarth, (dry - gravel) * (1f - baseDamp) * soil, pitch);
                Add(Bed.DampEarth, (material.damp + (dry - gravel) * baseDamp) * soil, pitch * .95f);
                Add(Bed.Gravel, (material.stone + gravel) * soil, pitch * 1.025f);
                Add(Bed.Grass, material.grass * soil, pitch * .99f);
                Add(Bed.Mud, mud * soil + (patch - deep) * (1f - wet) * amount, pitch * .91f);
                Add(Bed.DeepMud, deep * (1f - wet * .75f) * amount, pitch * .82f);
                Add(Bed.Water, wet * load * Mathf.Max(rolling, .65f * spin), pitch * .98f);
                UpdateWaterContact(ref contact, depth, Mathf.Max(speed, rimSpeed * spin * .6f), bottom, ref entry, ref exit);
            }

            float now = Time.fixedTime;
            if (entry.gain > 0f && now >= nextEntry)
            {
                PlaySplash(entry, library.waterEntry, ref previousEntry);
                nextEntry = now + .145f;
            }
            if (exit.gain > 0f && now >= nextExit)
            {
                PlaySplash(exit, library.waterExit, ref previousExit);
                nextExit = now + .16f;
            }
        }

        private void ReadGround(ref WheelState contact, in WheelHit hit)
        {
            bool changedCollider = contact.ground != hit.collider;
            if (changedCollider)
            {
                contact.ground = hit.collider;
                hit.collider.TryGetComponent(out contact.section);
                contact.material = TireSurfaceGround.ForSection(contact.section, hit.collider);
            }
            if (hit.collider is not TerrainCollider terrain)
            {
                return;
            }
            if (!changedCollider && (Time.fixedTime < contact.terrainRefresh ||
                    (hit.point - contact.terrainSample).sqrMagnitude < .16f))
            {
                return;
            }
            if (!terrainMaps.TryGetValue(terrain, out var map))
            {
                map = new TireSurfaceGround.TerrainMap(terrain);
                terrainMaps.Add(terrain, map);
            }

            contact.material = map.At(hit.point);
            contact.terrainSample = hit.point;
            contact.terrainRefresh = Time.fixedTime + .075f;
        }

        private void UpdateWaterContact(ref WheelState contact, float depth, float speed, Vector3 point, ref Splash entry,
            ref Splash exit)
        {
            const float enter = .009f, leave = .004f;
            if (depth >= enter)
            {
                contact.wetDepth = contact.submerged ? Mathf.Max(contact.wetDepth, depth) : depth;
                if (!contact.submerged)
                {
                    StrongerSplash(ref entry, point, depth, speed, 1f);
                }

                contact.submerged = true;
                contact.drySeconds = 0f;
            }
            else if (depth <= leave && contact.submerged)
            {
                contact.drySeconds += Time.fixedDeltaTime;
                if (contact.drySeconds < .06f)
                {
                    return;
                }
                StrongerSplash(ref exit, point, contact.wetDepth, speed, .48f);
                contact.submerged = false;
                contact.wetDepth = 0f;
            }
            else
            {
                contact.drySeconds = 0f;
            }
        }

        private void StrongerSplash(ref Splash splashes, Vector3 point, float depth, float speed, float scale)
        {
            float motion = Fade(.52f, 11f, speed);
            float water = Mathf.Lerp(.22f, 1f, Fade(.009f, .19f, depth));
            float gain = scale * motion * water;
            if (gain <= Mathf.Max(.006f, splashes.gain))
            {
                return;
            }
            splashes = new Splash
            {
                position = point + Vector3.up * depth,
                gain = gain,
                pitch = Mathf.Lerp(.78f, 1.15f, motion) - .10f * water
            };
        }

        private void PlaySplash(Splash splash, AudioClip[] clips, ref int previous)
        {
            if (clips == null || clips.Length == 0)
            {
                return;
            }

            int variant = variation.Next(clips.Length);
            if (variant == previous && clips.Length > 1)
            {
                variant = (variant + 1) % clips.Length;
            }

            for (int i = 0; i < splashVoices.Length; i++)
            {
                var source = splashVoices[i];
                if (source.isPlaying)
                {
                    continue;
                }
                var clip = clips[variant];
                if (clip == null)
                {
                    return;
                }

                source.clip = clip;
                source.transform.position = splash.position;
                splashGains[i] = library.splashGain * splash.gain;
                source.volume = splashGains[i] * GameAudioLevels.Surface;
                source.pitch = splash.pitch * (.93f + .14f * (float)variation.NextDouble());
                source.Play();
                previous = variant;
                return;
            }
        }

        private void Add(Bed bed, float weight, float pitch)
        {
            targets[(int)bed] += weight;
            pitchWeights[(int)bed] += weight * pitch;
        }

        private void Update()
        {
            if (library == null)
            {
                return;
            }

            float attack = 1f - Mathf.Exp(-Time.unscaledDeltaTime / .095f);
            float release = 1f - Mathf.Exp(-Time.unscaledDeltaTime / .16f);
            bool paused = Time.timeScale <= 0f;
            float category = GameAudioLevels.Surface;
            for (int i = 0; i < splashVoices.Length; i++)
            {
                if (splashVoices[i].isPlaying)
                {
                    splashVoices[i].volume = splashGains[i] * category;
                }
            }

            for (int i = 0; i < beds.Length; i++)
            {
                var audio = beds[i];
                if (audio.clip == null)
                {
                    continue;
                }

                float level = paused ? 0f : targets[i];
                float target = Mathf.Clamp01(level) * library.rollingGain * category;
                if (target > PlayThreshold && !audio.isPlaying)
                {
                    audio.timeSamples = variation.Next(Mathf.Max(1, audio.clip.samples));
                    audio.Play();
                }

                audio.volume = Mathf.Lerp(audio.volume, target, audio.volume < target ? attack : release);
                if (level > .0001f)
                {
                    audio.pitch = Mathf.Lerp(audio.pitch, pitchWeights[i] / level, attack);
                }
                if (target < PlayThreshold && audio.volume < PlayThreshold * .5f && audio.isPlaying)
                {
                    audio.Stop();
                }
            }
        }

        private void OnDisable()
        {
            System.Array.Clear(targets, 0, BedCount);
            if (contacts != null)
            {
                for (int i = 0; i < contacts.Length; i++)
                {
                    contacts[i].submerged = false;
                    contacts[i].wetDepth = contacts[i].drySeconds = 0f;
                }
            }
            Stop(beds);
            Stop(splashVoices);
        }

        private static void Stop(AudioSource[] sources)
        {
            foreach (var source in sources)
            {
                if (source == null)
                {
                    continue;
                }

                source.volume = 0f;
                source.Stop();
            }
        }

        private static float Fade(float minimum, float maximum, float value) => Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(minimum, maximum, value));
    }
}
