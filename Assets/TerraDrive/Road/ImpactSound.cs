using System;
using System.Collections.Generic;
using MotionCore.Vehicle.Controllers;
using TerraDrive.Game;
using UnityEngine;
using Random = UnityEngine.Random;

namespace TerraDrive.Environment
{
    [DisallowMultipleComponent, RequireComponent(typeof(Rigidbody))]
    public sealed class ImpactSound : MonoBehaviour
    {
        private enum Surface
        {
            Unknown,
            Wood,
            Rock,
            Earth,
            Body
        }

        private const float MinimumClosingSpeed = .65f;
        private const float GlobalCooldown = .14f;
        private const float ObstacleCooldown = .65f;
        private readonly Dictionary<int, float> recentImpacts = new();
        private readonly int[] lastVariant =
        {
            -1,
            -1,
            -1,
            -1,
            -1
        };
        private readonly AudioSource[] emitters = new AudioSource[3];
        private readonly float[] gain = new float[3];
        private ImpactClips library;
        private Rigidbody body;
        private float nextImpact;
        internal static void Attach(Buggy vehicle)
        {
            if (vehicle == null || vehicle.TryGetComponent<ImpactSound>(out _))
            {
                return;
            }
            var clips = Resources.Load<ImpactClips>("TerraDrive/CollisionAudioLibrary");
            if (clips != null)
            {
                vehicle.gameObject.AddComponent<ImpactSound>().library = clips;
            }
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            for (int i = 0; i < emitters.Length; i++)
            {
                var source = Instantiate(Resources.Load<AudioSource>("Effects/Impact"), transform, false);
                source.name = "Impact " + (i + 1);
                emitters[i] = source;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            float now = Time.time;
            if (library == null || now < nextImpact)
            {
                return;
            }
            var relativeVelocity = collision.relativeVelocity;
            float impulseSpeed = collision.impulse.magnitude / body.mass;
            if (relativeVelocity.sqrMagnitude < MinimumClosingSpeed * MinimumClosingSpeed || impulseSpeed < .08f)
            {
                return;
            }

            ContactPoint best = default;
            float closingSpeed = MinimumClosingSpeed;
            for (int i = 0; i < collision.contactCount; i++)
            {
                var contact = collision.GetContact(i);
                if (contact.thisCollider == null || contact.thisCollider is WheelCollider || contact.otherCollider == null)
                {
                    continue;
                }

                float speed = Mathf.Abs(Vector3.Dot(relativeVelocity, contact.normal));
                if (speed <= closingSpeed)
                {
                    continue;
                }
                best = contact;
                closingSpeed = speed;
            }
            if (best.otherCollider == null)
            {
                return;
            }

            Surface surface = IdentifySurface(best.otherCollider, out int obstacle);
            float upward = Vector3.Dot(best.normal, Vector3.up);
            if (upward > .62f)
            {
                if (closingSpeed < 3.2f || impulseSpeed < 1.15f)
                {
                    return;
                }
                if (surface == Surface.Unknown)
                {
                    surface = Surface.Earth;
                }
            }
            if (surface == Surface.Unknown)
            {
                surface = Surface.Body;
            }
            if (recentImpacts.TryGetValue(obstacle, out float last) && now - last < ObstacleCooldown)
            {
                return;
            }

            int voice = Array.FindIndex(emitters, source => !source.isPlaying);
            if (voice < 0)
            {
                return;
            }
            var variants = surface switch
            {
                Surface.Wood => library.wood,
                Surface.Rock => library.rock,
                Surface.Earth => library.earth,
                _ => library.body
            };
            if (variants == null || variants.Length == 0)
            {
                return;
            }

            int previous = lastVariant[(int)surface];
            int variant = Random.Range(0, variants.Length - (previous >= 0 && variants.Length > 1 ? 1 : 0));
            if (variants.Length > 1 && variant >= previous && previous >= 0)
            {
                variant++;
            }
            var clip = variants[variant];
            if (clip == null)
            {
                return;
            }

            float energy = Mathf.InverseLerp(.6f, 9.5f, closingSpeed * .7f + impulseSpeed * .45f);
            float directness = Mathf.Clamp01(closingSpeed / relativeVelocity.magnitude);
            gain[voice] = Mathf.Lerp(.065f, .52f, energy) * Mathf.Lerp(.63f, 1f, directness) * Random.Range(.94f, 1.06f);
            var emitter = emitters[voice];
            emitter.transform.position = best.point;
            emitter.clip = clip;
            emitter.pitch = Mathf.Lerp(1.05f, .89f, energy) * Random.Range(.94f, 1.06f);
            emitter.volume = gain[voice] * GameAudioLevels.Surface;
            emitter.Play();
            lastVariant[(int)surface] = variant;
            recentImpacts[obstacle] = now;
            nextImpact = now + GlobalCooldown;
        }

        private void Update()
        {
            for (int i = 0; i < emitters.Length; i++)
            {
                if (emitters[i].isPlaying)
                {
                    emitters[i].volume = gain[i] * GameAudioLevels.Surface;
                }
            }
        }

        private static Surface IdentifySurface(Collider obstacle, out int id)
        {
            id = obstacle.attachedRigidbody != null ? obstacle.attachedRigidbody.GetInstanceID() : obstacle.GetInstanceID();
            if (obstacle is TerrainCollider)
            {
                return Surface.Earth;
            }

            Surface material = Classify(obstacle.sharedMaterial != null ? obstacle.sharedMaterial.name : null);
            if (material != Surface.Unknown)
            {
                return material;
            }

            for (Transform node = obstacle.transform; node != null; node = node.parent)
            {
                Surface named = Classify(node.name);
                if (named != Surface.Unknown)
                {
                    if (obstacle.attachedRigidbody == null)
                    {
                        id = node.GetInstanceID();
                    }
                    return named;
                }
                if (node.TryGetComponent<Renderer>(out var renderer) && renderer.sharedMaterial != null)
                {
                    material = Classify(renderer.sharedMaterial.name);
                    if (material != Surface.Unknown)
                    {
                        return material;
                    }
                }
            }
            return Surface.Unknown;
        }

        private static Surface Classify(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return Surface.Unknown;
            }

            string name = value.ToLowerInvariant();
            if (name.StartsWith("road ") || name.Contains("terrain") || name.Contains("roadbed"))
            {
                return Surface.Earth;
            }
            if (name.Contains("boulder") || name.Contains("rock") || name.Contains("stone"))
            {
                return Surface.Rock;
            }
            if (name.Contains("trunk") || name.Contains("wood") || name.Contains("bark") || name.Contains("tree") ||
                    name.Contains("pine") || name.Contains("birch") || name.Contains("spruce") || name.Contains("cedar") ||
                    name.Contains("cypress") || name.StartsWith("log ") || name.Contains("branch"))
            {
                return Surface.Wood;
            }
            if (name.Contains("metal") || name.Contains("steel") || name.Contains("vehicle") || name.Contains("guardrail"))
            {
                return Surface.Body;
            }
            if (name.Contains("earth") || name.Contains("soil") || name.Contains("mud") || name.Contains("dirt"))
            {
                return Surface.Earth;
            }
            return Surface.Unknown;
        }
    }
}
