using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using TerraDrive.Game;
using UnityEngine;

namespace TerraDrive.Hardware
{
    [DefaultExecutionOrder(30), DisallowMultipleComponent]
    internal sealed class VestFeedback : MonoBehaviour
    {
        private static VestFeedback current;
        private static readonly int[] levels =
        {
            0,
            30,
            60,
            100
        };
        private static int level;
        private float testUntil;
        public static int Level => levels[level];

        public static string Status
        {
            get
            {
                if (Rig.Locked)
                {
                    return "Аварийная остановка";
                }
                if (Level == 0)
                {
                    return "Жилет выключен";
                }
                if (!current || current.player == null)
                {
                    return "Жилет доступен в сборке Windows";
                }

                switch (current.player.Status)
                {
                    case VestPlayer.State.Ready:
                        return "Жилет подключён";
                    case VestPlayer.State.NoVest:
                        return "Подключите жилет в bHaptics Player";
                    case VestPlayer.State.Waiting:
                        return "Ожидание ответа bHaptics";
                    case VestPlayer.State.Unsupported:
                        return "Проверьте версию bHaptics Player";
                    default:
                        return "Запустите bHaptics Player";
                }
            }
        }

        public static void ChangeLevel(int step)
        {
            level = Mathf.Clamp(level + step, 0, levels.Length - 1);
            PlayerPrefs.SetInt("Terra.Vest", Level);
            PlayerPrefs.Save();
            if (Level == 0 && current)
            {
                current.Silence();
            }
        }

        public static bool Test()
        {
            if (!current || !current.Connected || current.Ready || Time.unscaledTime < current.testUntil)
            {
                return false;
            }
            var pulse = VestPatterns.All[(int)VestCue.Ignition].Beats[0];
            current.player.Send(VestPatterns.Frame(pulse, Level / 100f, default));
            current.testUntil = Time.unscaledTime + .5f;
            return true;
        }

        private GameFlow flow;
        private Buggy car;
        private Rigidbody body;
        private VestPlayer player;
        private bool focused, paused, tracking, accelerating, braking;
        private EngineState engine;
        private DriveDirection gear;
        private float airborne, fallSpeed, warmup;
        private Vector3 previousPosition, previousVelocity, filtered;
        private bool moving;
        private readonly float[] next = new float[VestPatterns.All.Length];
        private VestCue cue;
        private int beat;
        private Vector3 direction;
        private float began, until, scale;
        private bool Connected => isActiveAndEnabled && focused && !paused && Level > 0 && !Rig.Locked &&
            player?.Status == VestPlayer.State.Ready;
        private bool Ready => Connected && body && car && flow && flow.DrivingOutputsAllowed && !body.isKinematic;

        internal static void Attach(GameFlow game)
        {
            var owner = game.gameObject;
            if (game.vehicleStop && game.vehicleStop.vehicle)
            {
                owner = game.vehicleStop.vehicle.gameObject;
            }
            if (!owner.TryGetComponent<VestFeedback>(out var vest))
            {
                vest = owner.AddComponent<VestFeedback>();
            }

            vest.flow = game;
        }

        private void Awake()
        {
            level = System.Array.IndexOf(levels, PlayerPrefs.GetInt("Terra.Vest", 60));
            if (level < 0)
            {
                level = 2;
            }
            car = GetComponent<Buggy>();
            body = GetComponent<Rigidbody>();
        }

        private void OnEnable()
        {
            current = this;
            focused = Application.isFocused;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            player = new VestPlayer();
#endif
        }

        private void OnDisable()
        {
            Silence();
            if (current == this)
            {
                current = null;
            }

            player?.Dispose();
            player = null;
        }

        private void OnApplicationFocus(bool value)
        {
            focused = value;
            if (!value)
            {
                Silence();
            }
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused)
            {
                Silence();
            }
        }

        private void Silence()
        {
            if (until > 0f)
            {
                player?.Send(VestPatterns.Stop);
            }
            until = airborne = fallSpeed = 0f;
            tracking = false;
            moving = false;
            filtered = default;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!Ready || !moving || warmup > 0f || collision.impulse.magnitude < .08f * body.mass)
            {
                return;
            }

            float strongest = .65f;
            Vector3 hit = default;
            for (int i = 0; i < collision.contactCount; i++)
            {
                var contact = collision.GetContact(i);
                if (contact.thisCollider is WheelCollider || Mathf.Abs(contact.normal.y) > .68f)
                {
                    continue;
                }

                float speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal));
                if (speed <= strongest)
                {
                    continue;
                }
                strongest = speed;
                hit = transform.InverseTransformDirection(-contact.normal);
                hit.y = 0;
                hit.Normalize();
            }
            if (hit != default)
            {
                Trigger(VestCue.Collision, Mathf.Clamp(strongest / 8f, .35f, 1f), .3f, hit);
            }
        }

        private void FixedUpdate()
        {
            if (!Ready)
            {
                Silence();
                return;
            }

            float dt = Time.fixedDeltaTime;
            Vector3 velocity = body.linearVelocity;
            if (!moving || (body.position - previousPosition).sqrMagnitude > 9f)
            {
                Silence();
                moving = true;
                previousVelocity = velocity;
                warmup = .3f;
            }

            Vector3 acceleration = transform.InverseTransformDirection(velocity - previousVelocity) / dt;
            filtered = Vector3.Lerp(filtered, acceleration, dt / (.12f + dt));
            previousPosition = body.position;
            previousVelocity = velocity;
            warmup -= dt;
            if (warmup > 0f)
            {
                return;
            }
            Sample(car.GroundedWheelCount, car.ForwardSpeed, velocity.y, car.AppliedThrottle, car.CurrentInput.Brake,
                car.IgnitionState, car.Direction, dt, filtered, acceleration.y, car.IsDrifting);
        }

        internal void Sample(int wheels, float speed, float vertical, float throttle, float brake, EngineState ignition,
            DriveDirection direction, float dt, Vector3 acceleration, float bump, bool drift)
        {
            bool ground = wheels >= 2;
            float travel = Mathf.Abs(speed);
            float longitudinal = acceleration.z * Mathf.Sign(speed);
            bool pulling = ground && travel > .4f && throttle > .25f && ignition == EngineState.Running &&
                direction != DriveDirection.Neutral;
            bool drive = pulling && longitudinal > .7f;
            bool slow = ground && travel > .8f && brake > .2f && longitudinal < -.65f;
            if (tracking)
            {
                if (engine != EngineState.Running && ignition == EngineState.Running)
                {
                    Trigger(VestCue.Ignition);
                }
                if (engine != EngineState.Off && ignition == EngineState.Off)
                {
                    Trigger(VestCue.Shutdown);
                }
                if (gear != direction)
                {
                    Trigger(VestCue.Shift, 1f, .35f);
                }
                if (drive && !accelerating)
                {
                    Trigger(VestCue.Accelerate, Mathf.Max(.5f, throttle), .58f);
                }
                if (slow && !braking)
                {
                    Trigger(VestCue.Brake, Mathf.Max(.5f, brake), .45f);
                }
                if (wheels == 0)
                {
                    float before = airborne;
                    airborne += dt;
                    if (before < .18f && airborne >= .18f && travel > 1f)
                    {
                        Trigger(VestCue.Takeoff, 1f, .65f);
                    }
                    fallSpeed = Mathf.Max(fallSpeed, -vertical);
                }
                else
                {
                    if (airborne >= .18f && fallSpeed > 1.4f)
                    {
                        Trigger(VestCue.Landing, Mathf.Clamp(fallSpeed / 6f, .3f, 1f), .48f);
                    }
                    else if (ground && airborne == 0f && travel > 1f && Mathf.Abs(bump) > 4f)
                    {
                        Trigger(VestCue.Rough, Mathf.Clamp(Mathf.Abs(bump) / 12f, .5f, 1f), .48f);
                    }
                    airborne = fallSpeed = 0f;
                    if (ground && travel > 2f && drift)
                    {
                        Trigger(VestCue.Drift, 1f, .48f);
                    }
                    if (ground && travel > 2f && Mathf.Abs(acceleration.x) > 1.8f)
                    {
                        Trigger(VestCue.Turn, Mathf.Clamp(Mathf.Abs(acceleration.x) / 5f, .5f, 1f), .45f,
                            acceleration.x > 0f ? Vector3.left : Vector3.right);
                    }
                    if (pulling && travel > 1f)
                    {
                        Trigger(VestCue.EngineLoad, Mathf.Max(.6f, throttle), Mathf.Lerp(1.2f, .65f, throttle));
                    }
                }
            }
            tracking = true;
            engine = ignition;
            gear = direction;
            accelerating = drive;
            braking = slow;
        }

        private void Trigger(VestCue value, float gain = 1f, float cooldown = .2f, Vector3 hit = default)
        {
            float now = Time.unscaledTime;
            if (now < next[(int)value] || (now < until &&
                    VestPatterns.All[(int)value].Priority <= VestPatterns.All[(int)cue].Priority))
            {
                return;
            }

            next[(int)value] = now + cooldown;
            cue = value;
            scale = gain;
            direction = hit;
            beat = 0;
            began = Time.unscaledTime;
            var beats = VestPatterns.All[(int)cue].Beats;
            var last = beats[beats.Length - 1];
            until = began + .001f * (last.Delay + last.Duration);
        }

        private void Update()
        {
            if (!Ready)
            {
                Silence();
                return;
            }
            if (until <= 0f)
            {
                return;
            }
            if (Time.unscaledTime >= until)
            {
                until = 0f;
                return;
            }
            var beats = VestPatterns.All[(int)cue].Beats;
            float elapsed = (Time.unscaledTime - began) * 1000f;
            while (beat < beats.Length && elapsed >= beats[beat].Delay)
            {
                var pulse = beats[beat++];
                if (elapsed < pulse.Delay + pulse.Duration)
                {
                    player.Send(VestPatterns.Frame(pulse, scale * Level / 100f, direction));
                }
            }
        }
    }
}
