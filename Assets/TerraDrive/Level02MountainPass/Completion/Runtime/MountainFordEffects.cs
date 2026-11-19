using TerraDrive.Environment;
using UnityEngine;

namespace TerraDrive.Level02.Completion
{
    [DisallowMultipleComponent]
    public sealed class MountainFordEffects : MonoBehaviour
    {
        public Rigidbody vehicle;
        public RoadPuddle creek;
        [Tooltip("Optional footprints sharing the same water renderer and spray pool.")]
        public RoadPuddle[] connectedPuddles;
        public MeshRenderer water;
        public Material dropletMaterial;
        public Vector3 downstream = Vector3.right;
        public Color sprayTint = new(.81f, .87f, .81f);
        [Range(.06f, .35f)] public float fullSprayDepth = .24f;
        [Range(.25f, 3f)] public float sprayIntensity = 1f;
        public int LiveDroplets => spray != null ? spray.particleCount : 0;
        public float WetWheelDepth { get; private set; }
        public int EmittedDroplets { get; private set; }
        public int EmittedWakes { get; private set; }

        private const int WakeCount = 12;
        private static readonly int WakePositionsId = Shader.PropertyToID("_FordWakes");
        private static readonly int WakeStrengthsId = Shader.PropertyToID("_FordWakeStrength");
        private readonly Vector4[] wakes = new Vector4[WakeCount];
        private readonly float[] strengths = new float[WakeCount];
        private readonly Vector4[] shaderWakes = new Vector4[WakeCount];
        private readonly float[] shaderStrengths = new float[WakeCount];
        private WheelCollider[] wheels;
        private float[] emissionBudget, waveTime;
        private int nextWake;
        private MaterialPropertyBlock properties;
        private ParticleSystem spray;
        private float clock;

        private void Awake()
        {
            if (vehicle == null || (creek == null && (connectedPuddles == null || connectedPuddles.Length == 0)) ||
                water == null) { enabled = false; return; }
            wheels = vehicle.GetComponentsInChildren<WheelCollider>();
            emissionBudget = new float[wheels.Length];
            waveTime = new float[wheels.Length];
            properties = new MaterialPropertyBlock();
            if (dropletMaterial != null) CreateSpray();
        }

        private void FixedUpdate()
        {
            if (wheels == null) return;
            float step = Time.fixedDeltaTime;
            clock += step;
            WetWheelDepth = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                waveTime[i] = Mathf.Max(0, waveTime[i] - step);
                if (!wheel.GetGroundHit(out var hit))
                {
                    emissionBudget[i] = 0;
                    continue;
                }

                wheel.GetWorldPose(out var centre, out _);
                var bottom = centre - wheel.transform.up * wheel.radius;
                bottom.y = Mathf.Max(bottom.y, hit.point.y);
                float depth = SampleWater(bottom, out float waterLevel);
                WetWheelDepth = Mathf.Max(WetWheelDepth, depth);
                var velocity = Vector3.ProjectOnPlane(vehicle.GetPointVelocity(bottom), Vector3.up);
                float speed = velocity.magnitude;
                if (depth < .015f || speed < .55f)
                {
                    emissionBudget[i] = 0;
                    continue;
                }

                float motion = Mathf.InverseLerp(.55f, 9.5f, speed);
                float submerged = Mathf.InverseLerp(.015f, fullSprayDepth, depth);
                var surface = new Vector3(bottom.x, waterLevel, bottom.z);
                if (waveTime[i] <= 0f)
                {
                    waveTime[i] = Mathf.Lerp(.34f, .12f, motion);
                    wakes[nextWake] = new Vector4(surface.x, surface.z, clock, depth);
                    strengths[nextWake] = submerged * Mathf.Lerp(.14f, 1f, motion);
                    nextWake = (nextWake + 1) % WakeCount;
                    EmittedWakes++;
                }

                if (spray == null) continue;
                emissionBudget[i] += (5f + motion * 57f) * submerged * step * sprayIntensity;
                while (emissionBudget[i] >= 1f)
                {
                    emissionBudget[i] -= 1f;
                    Emit(i, surface, velocity, motion, submerged);
                }
            }
        }

        private float SampleWater(Vector3 point, out float level)
        {
            level = creek != null ? creek.transform.position.y : 0f;
            float depth = creek != null ? creek.DepthAt(point) : 0f;
            if (connectedPuddles == null) return depth;
            foreach (var puddle in connectedPuddles)
            {
                if (puddle == null || !puddle.isActiveAndEnabled) continue;
                float sample = puddle.DepthAt(point);
                if (sample <= depth) continue;
                depth = sample;
                level = puddle.transform.position.y;
            }
            return depth;
        }

        private void LateUpdate()
        {
            if (properties == null) return;
            for (int i = 0; i < WakeCount; i++)
            {
                float age = clock - wakes[i].z;
                var p = wakes[i];
                var drift = downstream * (age * .42f);
                shaderWakes[i] = new Vector4(p.x + drift.x, p.y + drift.z, .12f + age * 1.55f, age);
                shaderStrengths[i] = strengths[i] * Mathf.Clamp01(1f - age / 1.3f);
            }
            water.GetPropertyBlock(properties);
            properties.SetVectorArray(WakePositionsId, shaderWakes);
            properties.SetFloatArray(WakeStrengthsId, shaderStrengths);
            water.SetPropertyBlock(properties);
        }

        private void OnDisable()
        {
            if (spray != null) spray.Clear();
            if (properties == null || water == null) return;
            System.Array.Clear(shaderStrengths, 0, shaderStrengths.Length);
            water.GetPropertyBlock(properties);
            properties.SetFloatArray(WakeStrengthsId, shaderStrengths);
            water.SetPropertyBlock(properties);
        }

        private void Emit(int wheel, Vector3 surface, Vector3 velocity, float speed, float depth)
        {
            var direction = velocity.normalized;
            var lateral = Vector3.Cross(Vector3.up, direction) * (wheel % 2 == 0 ? -1f : 1f);
            var particle = new ParticleSystem.EmitParams
            {
                position = surface + lateral * Random.Range(.04f, .18f) + Vector3.up * .035f,
                velocity = velocity * Random.Range(.23f, .48f) + lateral * Random.Range(.45f, 1.85f)
                    * (.45f + speed) + Vector3.up * Random.Range(.9f, 2.65f) * (.62f + speed * .92f),
                startSize = Random.Range(.048f, .105f) * Mathf.Lerp(.78f, 1.3f, speed),
                startLifetime = Random.Range(.23f, .58f),
                startColor = new Color(sprayTint.r, sprayTint.g, sprayTint.b, Mathf.Lerp(.50f, .88f, depth))
            };
            spray.Emit(particle, 1);
            EmittedDroplets++;
        }

        private void CreateSpray()
        {
            var child = new GameObject("Ford spray · pooled wheel droplets");
            child.transform.SetParent(transform, false);
            spray = child.AddComponent<ParticleSystem>();
            spray.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = spray.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 136;
            main.gravityModifier = 1.1f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var emission = spray.emission;
            emission.enabled = false;
            var fade = spray.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.6f, .42f), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            var render = child.GetComponent<ParticleSystemRenderer>();
            render.sharedMaterial = dropletMaterial;
            render.renderMode = ParticleSystemRenderMode.Stretch;
            render.lengthScale = 1.13f;
            render.velocityScale = .040f;
            render.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            render.receiveShadows = false;
            spray.Play();
        }
    }
}
