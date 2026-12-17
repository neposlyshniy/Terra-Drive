using System;
using System.Collections.Generic;
using MotionCore.Vehicle.Core;
using UnityEngine;

namespace MotionCore.Vehicle.Controllers
{
    [DisallowMultipleComponent]
    public sealed class BuggyEngineAudio : MonoBehaviour
    {
        public float UserVolume { get; set; } = 1f;

        [Serializable]
        private sealed class RpmBand
        {
            [Min(1f)]
            public float referenceRpm;
            public AudioClip underThrottle;
            public AudioClip offThrottle;
            [Range(0f, 1f)]
            public float gain = 1f;
            [NonSerialized]
            public AudioSource drive;
            [NonSerialized]
            public AudioSource coast;
            [NonSerialized]
            public float driveGain;
            [NonSerialized]
            public float coastGain;
        }

        [SerializeField] private Buggy vehicle;
        [SerializeField] private RpmBand[] bands = Array.Empty<RpmBand>();
        [SerializeField, Range(0f, 1f)]
        private float masterGain = .72f;
        [SerializeField, Range(0f, 1f)]
        private float unloadedGain = .72f;
        [SerializeField, Range(0f, 1f)]
        private float clutchLoadInfluence = .8f;
        [SerializeField] private AnimationCurve pitchByRpmRatio = AnimationCurve.Linear(.72f, .72f, 1.40f, 1.40f);
        [SerializeField] private AnimationCurve volumeByRpm = new AnimationCurve(new Keyframe(0f, .50f), new Keyframe(1450f,
            .72f), new Keyframe(3200f, .84f), new Keyframe(5200f, .96f), new Keyframe(6000f, 1f));
        [SerializeField, Min(.01f)]
        private float rpmResponseSeconds = .055f;
        [SerializeField, Min(.01f)]
        private float crossfadeSeconds = .075f;
        [SerializeField] private AudioClip startupClip;
        [SerializeField, Range(0f, 1f)]
        private float startupGain = .9f;
        [SerializeField, Range(0f, .95f)]
        private float startupBlendFrom = .62f;
        [SerializeField] private AudioClip shutdownClip;
        [SerializeField, Range(0f, 1f)]
        private float shutdownGain = .75f;
        [SerializeField, Range(0f, 1f)]
        private float spatialBlend = 1f;
        [SerializeField, Min(.01f)]
        private float minDistance = 1.1f;
        [SerializeField, Min(.01f)]
        private float maxDistance = 36f;
        [SerializeField] private AudioRolloffMode rolloff = AudioRolloffMode.Logarithmic;
        private const float VoiceThreshold = .001f;
        private RpmBand[] activeBands;
        private AudioSource ignition;
        private EngineState previousState;
        private float smoothedRpm, smoothedDemand, stoppingRpm, stoppingElapsed, ignitionGain;
        private void Awake()
        {
            if (vehicle == null)
            {
                vehicle = GetComponentInParent<Buggy>();
            }
            var configuredBands = new List<RpmBand>(bands.Length);
            foreach (RpmBand band in bands)
            {
                if (band == null || (band.underThrottle == null && band.offThrottle == null))
                {
                    continue;
                }
                if (band.underThrottle != null)
                {
                    band.drive = CreateSource(band.underThrottle, true);
                }
                if (band.offThrottle != null)
                {
                    band.coast = CreateSource(band.offThrottle, true);
                }
                configuredBands.Add(band);
            }
            configuredBands.Sort((a, b) => a.referenceRpm.CompareTo(b.referenceRpm));
            activeBands = configuredBands.ToArray();
            if (startupClip != null || shutdownClip != null)
            {
                ignition = CreateSource(null, false);
            }
        }

        private AudioSource CreateSource(AudioClip clip, bool loop)
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = clip;
            source.loop = loop;
            source.volume = 0f;
            source.spatialBlend = spatialBlend;
            source.minDistance = minDistance;
            source.maxDistance = Mathf.Max(minDistance, maxDistance);
            source.rolloffMode = rolloff;
            source.dopplerLevel = 0f;
            return source;
        }

        private void Update()
        {
            if (vehicle == null || !vehicle.isActiveAndEnabled)
            {
                if (previousState != EngineState.Off)
                {
                    Silence();
                }
                previousState = EngineState.Off;
                return;
            }

            EngineState state = vehicle.IgnitionState;
            if (state != previousState)
            {
                EnterState(state);
                previousState = state;
            }

            float dt = Time.deltaTime;
            if (state == EngineState.Running)
            {
                UpdateRunning(dt);
            }
            else if (state == EngineState.Stopping)
            {
                UpdateStopping(dt);
            }
            else if (state == EngineState.Starting && ignition != null)
            {
                ignition.volume = ignitionGain * UserVolume;
            }
        }

        private void EnterState(EngineState state)
        {
            switch (state)
            {
                case EngineState.Off:
                    Silence();
                    break;
                case EngineState.Starting:
                    Silence();
                    PlayIgnition(startupClip, startupGain);
                    break;
                case EngineState.Running:
                    smoothedRpm = vehicle.EngineRpm;
                    smoothedDemand = 0f;
                    break;
                case EngineState.Stopping:
                    stoppingRpm = vehicle.EngineRpm;
                    stoppingElapsed = 0f;
                    if (previousState == EngineState.Running && shutdownClip != null)
                    {
                        PlayIgnition(shutdownClip, shutdownGain);
                    }

                    break;
            }
        }

        private void PlayIgnition(AudioClip clip, float gain)
        {
            if (ignition == null || clip == null)
            {
                return;
            }
            ignition.Stop();
            ignition.clip = clip;
            ignitionGain = gain * masterGain;
            ignition.volume = ignitionGain * UserVolume;
            ignition.Play();
        }

        private void UpdateRunning(float dt)
        {
            float blend = Response(crossfadeSeconds, dt);
            smoothedRpm = Mathf.Lerp(smoothedRpm, vehicle.EngineRpm, Response(rpmResponseSeconds, dt));
            float demand = Mathf.Max(vehicle.AppliedThrottle, vehicle.EngineLoad01 * clutchLoadInfluence);
            smoothedDemand = Mathf.Lerp(smoothedDemand, Mathf.Clamp01(demand), blend);
            float startupProgress = 1f;
            if (ignition != null && ignition.isPlaying && ignition.clip == startupClip)
            {
                float clipProgress = (float)ignition.timeSamples / startupClip.samples;
                startupProgress = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(startupBlendFrom, 1f, clipProgress));
                ignitionGain = startupGain * masterGain * Mathf.Sqrt(1f - startupProgress);
                ignition.volume = ignitionGain * UserVolume;
            }

            float gain = masterGain * Mathf.Clamp01(volumeByRpm.Evaluate(smoothedRpm)) * Mathf.Lerp(unloadedGain, 1f,
                smoothedDemand) * Mathf.Sqrt(startupProgress);
            int upper = 0;
            while (upper < activeBands.Length && smoothedRpm > activeBands[upper].referenceRpm)
            {
                upper++;
            }

            int low = Mathf.Max(0, upper - 1);
            int high = Mathf.Min(upper, activeBands.Length - 1);
            float rpmMix = low < high ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(activeBands[low].referenceRpm,
                activeBands[high].referenceRpm, smoothedRpm)) : 0f;
            for (int i = 0; i < activeBands.Length; i++)
            {
                RpmBand band = activeBands[i];
                float rpmWeight = i == low ? 1f - rpmMix : i == high ? rpmMix : 0f;
                float volume = gain * band.gain * Mathf.Sqrt(rpmWeight);
                float pitch = EvaluatePitch(band);
                float driveWeight = band.coast != null ? Mathf.Sqrt(smoothedDemand) : 1f;
                float coastWeight = band.drive != null ? Mathf.Sqrt(1f - smoothedDemand) : 1f;
                UpdateLoop(band.drive, ref band.driveGain, volume * driveWeight, pitch, blend);
                UpdateLoop(band.coast, ref band.coastGain, volume * coastWeight, pitch, blend);
            }
        }

        private void UpdateStopping(float dt)
        {
            stoppingElapsed += dt;
            float remaining = stoppingRpm > 1f ? Mathf.Clamp01(vehicle.EngineRpm / stoppingRpm) : 1f - Mathf.Clamp01(stoppingElapsed / .2f);
            float envelope = Mathf.SmoothStep(0f, 1f, remaining);
            smoothedRpm = Mathf.Lerp(smoothedRpm, vehicle.EngineRpm, Response(rpmResponseSeconds, dt));
            foreach (RpmBand band in activeBands)
            {
                float pitch = EvaluatePitch(band);
                FadeLoop(band.drive, band.driveGain * envelope * UserVolume, pitch);
                FadeLoop(band.coast, band.coastGain * envelope * UserVolume, pitch);
            }
            if (ignition != null)
            {
                ignition.volume = ignitionGain * envelope * UserVolume;
            }
        }

        private float EvaluatePitch(RpmBand band) => Mathf.Clamp(pitchByRpmRatio.Evaluate(smoothedRpm / Mathf.Max(1f,
            band.referenceRpm)), .6f, 1.55f);
        private static float Response(float seconds, float dt) => 1f - Mathf.Exp(-dt / Mathf.Max(.01f, seconds));
        private void UpdateLoop(AudioSource source, ref float gain, float target, float pitch, float blend)
        {
            if (source == null)
            {
                return;
            }

            source.pitch = pitch;
            gain = Mathf.Lerp(gain, target, blend);
            source.volume = gain * UserVolume;
            if (target > VoiceThreshold && !source.isPlaying)
            {
                source.Play();
            }
            else if (target <= VoiceThreshold && gain <= VoiceThreshold && source.isPlaying)
            {
                gain = 0f;
                Silence(source);
            }
        }

        private static void FadeLoop(AudioSource source, float volume, float pitch)
        {
            if (source == null)
            {
                return;
            }

            source.volume = volume;
            source.pitch = pitch;
        }

        private void Silence()
        {
            if (activeBands != null)
            {
                foreach (RpmBand band in activeBands)
                {
                    band.driveGain = band.coastGain = 0f;
                    Silence(band.drive);
                    Silence(band.coast);
                }
            }
            ignitionGain = 0f;
            Silence(ignition);
        }

        private static void Silence(AudioSource source)
        {
            if (source == null)
            {
                return;
            }

            source.volume = 0f;
            source.Stop();
        }

        private void OnDisable()
        {
            Silence();
            previousState = EngineState.Off;
        }
    }
}
