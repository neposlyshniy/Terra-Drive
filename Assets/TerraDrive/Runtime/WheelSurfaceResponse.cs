using MotionCore.Vehicle.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerraDrive.Environment
{
    [DefaultExecutionOrder(80), DisallowMultipleComponent]
    public sealed class WheelSurfaceResponse : MonoBehaviour, IVehicleSurfaceProvider
    {
        public VehicleControllerBase vehicle;
        public RoadSurfaceSystem surfaces;
        public Material dustMaterial;
        public Material dropletMaterial;
        [Range(0f, 2f)] public float effectsIntensity = 1f;

        private struct Contact
        {
            public WheelHit hit;
            public RoadSurfaceSystem.Sample surface;
            public float fixedTime;
            public float dust, mud, water;
        }

        private WheelCollider[] wheels;
        private Contact[] contacts;
        private Rigidbody body;
        private ParticleSystem dust, mud, water;
        public float MudDragNewtons { get; private set; }

        private void Awake()
        {
            if (vehicle == null || surfaces == null) { enabled = false; return; }
            wheels = vehicle.GetComponentsInChildren<WheelCollider>();
            contacts = new Contact[wheels.Length];
            body = vehicle.GetComponent<Rigidbody>();
            dust = CreatePool("Dust pool", dustMaterial, 44, -.07f, ParticleSystemRenderMode.Billboard);
            mud = CreatePool("Mud pool", dropletMaterial, 30, .85f, ParticleSystemRenderMode.Billboard);
            water = CreatePool("Water pool", dropletMaterial, 44, .78f, ParticleSystemRenderMode.Stretch);
        }

        private void OnEnable() { if (vehicle != null) vehicle.SetSurfaceProvider(this); }
        private void Start()
        {
            vehicle.SetSurfaceProvider(this);
            TireSurfaceAudio.Attach(this);
        }

        private void OnDisable()
        {
            if (vehicle != null) vehicle.SetSurfaceProvider(null);
            if (contacts != null) System.Array.Clear(contacts, 0, contacts.Length);
            if (dust != null) dust.Clear();
            if (mud != null) mud.Clear();
            if (water != null) water.Clear();
        }

        public SurfaceProperties GetSurface(WheelCollider wheel, in WheelHit hit)
        {
            if (hit.collider == null || !hit.collider.TryGetComponent<RoadSurfaceSection>(out _))
                return SurfaceProperties.Default;
            var sample = surfaces.At(hit.point, ground: hit.collider);
            int i = System.Array.IndexOf(wheels, wheel);
            if (i >= 0)
            {
                contacts[i].hit = hit;
                contacts[i].surface = sample;
                contacts[i].fixedTime = Time.fixedTime;
            }
            return sample.Grip;
        }

        private void FixedUpdate()
        {
            MudDragNewtons = 0f;
            for (int i = 0; i < contacts.Length; i++)
            {
                ref Contact contact = ref contacts[i];
                if (contact.fixedTime != Time.fixedTime || contact.hit.collider == null)
                {
                    contact.dust = contact.mud = contact.water = 0f;
                    continue;
                }
                var hit = contact.hit;
                Vector3 velocity = Vector3.ProjectOnPlane(body.GetPointVelocity(hit.point), hit.normal);
                float speed = velocity.magnitude;
                float motion = Mathf.InverseLerp(.7f, 8f, speed) * effectsIntensity;
                float slip = Mathf.InverseLerp(.05f, .7f, Mathf.Abs(hit.forwardSlip));
                var sample = contact.surface;
                if (sample.mudDragAtTen > 0f && speed > .05f)
                {
                    // Displacing wet soil takes more force at speed. Fade at crawl speed so
                    // the same buggy can still pull away, and weight each contact by wheel load.
                    float load = Mathf.Clamp(hit.force / (body.mass * Physics.gravity.magnitude), 0f, .42f);
                    float acceleration = sample.mudDragAtTen * Mathf.Min(1.55f, .18f + .0082f * speed * speed);
                    float force = body.mass * load * acceleration * Mathf.SmoothStep(0f, 1f, speed / 1.7f)
                        * (1f - .6f * sample.water);
                    body.AddForceAtPosition(-velocity / speed * force, hit.point, ForceMode.Force);
                    MudDragNewtons += force;
                }
                float dry = (1f - sample.wet) * (1f - sample.mud) * (1f - sample.water);
                Emit(dust, ref contact.dust, motion * dry * (3.5f + 3f * sample.loose + 2f * slip),
                    hit, velocity, .42f, .58f, new Color(.54f, .42f, .28f, .29f));
                Emit(mud, ref contact.mud, motion * sample.mud * (1f - sample.water) * (4f + 9f * slip),
                    hit, velocity, .065f, .39f, new Color(.30f, .22f, .15f, .83f));
                Emit(water, ref contact.water, sample.customWheelSpray ? 0f : motion * sample.water * (13f + 8f * slip),
                    hit, velocity, .077f, .37f, new Color(.57f, .58f, .51f, .56f));
            }
        }

        private static void Emit(ParticleSystem pool, ref float pending, float rate, WheelHit hit,
            Vector3 velocity, float size, float life, Color color)
        {
            if (pool == null || rate < .1f) { pending = 0f; return; }
            pending += rate * Time.fixedDeltaTime;
            if (pending < 1f) return;
            pending -= 1f;
            var particle = new ParticleSystem.EmitParams
            {
                position = hit.point + hit.normal * .08f - velocity.normalized * .14f,
                velocity = velocity * Random.Range(.12f, .26f)
                    + hit.normal * Random.Range(.65f, 1.9f) + hit.sidewaysDir * Random.Range(-.85f, .85f),
                startSize = size * Random.Range(.65f, 1.4f),
                startLifetime = life * Random.Range(.75f, 1.2f),
                startColor = color,
                rotation = Random.Range(0f, 360f)
            };
            pool.Emit(particle, 1);
        }

        private ParticleSystem CreatePool(string label, Material material, int limit, float gravity,
            ParticleSystemRenderMode renderMode)
        {
            if (material == null) return null;
            var instance = new GameObject(label);
            instance.transform.SetParent(transform, false);
            var pool = instance.AddComponent<ParticleSystem>();
            pool.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = pool.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = limit;
            main.gravityModifier = gravity;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var emission = pool.emission;
            emission.enabled = false;
            var fade = pool.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.55f, .4f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var renderer = instance.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.renderMode = renderMode;
            renderer.lengthScale = 1.8f;
            renderer.velocityScale = .12f;
            renderer.maxParticleSize = .09f;
            pool.Play();
            return pool;
        }
    }
}
