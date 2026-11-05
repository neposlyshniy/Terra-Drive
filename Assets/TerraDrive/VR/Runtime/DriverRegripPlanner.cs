using UnityEngine;

namespace TerraDrive.VR
{
    public enum DriverHandPhase { Holding, Releasing, Transferring, Grasping }

    /// <summary>Rim-space choreography. One hand may transfer; the other always remains on the rim.
    /// At steering speeds beyond human capability, the supporting grip slides rather than twisting a wrist.</summary>
    public sealed class DriverRegripPlanner
    {
        public sealed class Hand
        {
            public readonly float Home;
            public float Angle, Grip = 1, Lift, Strain, Time, From, To;
            public DriverHandPhase Phase;
            public int Regrips;
            public bool Sliding;
            public Hand(float home) { Home = Angle = home; }
        }
        public readonly Hand Left = new(180), Right = new(0);
        public float threshold = 65, anticipation = 38, maximumDeflection = 108;
        public float releaseSeconds = 0.12f, transferSeconds = 0.34f, graspSeconds = 0.14f;
        public float animationSpeed = 1, maximumHandDegreesPerSecond = 540;
        public int CompletedRegrips => Left.Regrips + Right.Regrips;
        private bool initialized;
        private float previous, quiet;
        private int direction = 1, alternating;
        public void Reset(float wheelAngle)
        {
            ResetHand(Left); ResetHand(Right); previous = wheelAngle; quiet = 0; initialized = true; alternating = 0;
        }
        private static void ResetHand(Hand h) { h.Angle = h.Home; h.Grip = 1; h.Lift = h.Time = h.Strain = 0; h.Phase = DriverHandPhase.Holding; h.Regrips = 0; h.Sliding = false; }
        public bool Step(float wheelAngle, float dt)
        {
            if (!Finite(wheelAngle) || !Finite(dt) || dt <= 0) return false;
            dt = Mathf.Min(dt, 0.05f);
            if (!initialized) Reset(wheelAngle);
            float delta = wheelAngle - previous; previous = wheelAngle;
            if (Mathf.Abs(delta) > dt * 8) { direction = delta > 0 ? 1 : -1; quiet = 0; } else quiet += dt;
            Tick(Left, delta, dt); Tick(Right, delta, dt);
            if (Left.Phase == DriverHandPhase.Holding && Right.Phase == DriverHandPhase.Holding)
            {
                bool home = quiet > 0.5f;
                float le = Mathf.Abs(Mathf.DeltaAngle(Left.Home, Left.Angle));
                float re = Mathf.Abs(Mathf.DeltaAngle(Right.Home, Right.Angle));
                float trigger = home ? 2 : Mathf.Clamp(threshold, 40, 85);
                if (le > trigger || re > trigger)
                {
                    var hand = Mathf.Abs(le - re) < 2 ? (alternating++ % 2 == 0 ? Left : Right) : (le > re ? Left : Right);
                    hand.Phase = DriverHandPhase.Releasing; hand.Time = 0;
                    hand.To = hand.Home + (home ? 0 : -direction * Mathf.Clamp(anticipation, 15, 55));
                }
            }
            return true;
        }
        private void Tick(Hand h, float delta, float dt)
        {
            float max = Mathf.Clamp(maximumDeflection, Mathf.Clamp(threshold, 40, 85) + 10, 115);
            float speed = Mathf.Clamp(animationSpeed, 0.25f, 3);
            h.Sliding = false;
            if (h.Phase != DriverHandPhase.Transferring)
            {
                float wanted = h.Angle + delta;
                float bounded = h.Home + Mathf.Clamp(Mathf.DeltaAngle(h.Home, wanted), -max, max);
                // Work with a bounded continuous angle even after several wheel revolutions.
                float next = Mathf.MoveTowards(h.Angle, bounded, Mathf.Clamp(maximumHandDegreesPerSecond, 180, 900) * dt);
                h.Sliding = Mathf.Abs(Mathf.DeltaAngle(next, wanted)) > 0.05f;
                h.Angle = next;
            }
            h.Time += dt * speed;
            switch (h.Phase)
            {
                case DriverHandPhase.Holding: h.Grip = 1; h.Lift = 0; break;
                case DriverHandPhase.Releasing:
                    h.Grip = 1 - Smooth(h.Time / Mathf.Clamp(releaseSeconds, 0.08f, 0.4f)); h.Lift = 0;
                    if (h.Grip <= 0) { h.Phase = DriverHandPhase.Transferring; h.Time = 0; h.From = h.Angle; }
                    break;
                case DriverHandPhase.Transferring:
                    float t = Mathf.Clamp01(h.Time / Mathf.Clamp(transferSeconds, 0.22f, 0.8f));
                    h.Angle = Mathf.Lerp(h.From, h.To, Smooth(t)); h.Grip = 0; h.Lift = Mathf.Sin(Mathf.PI * t);
                    if (t >= 1) { h.Phase = DriverHandPhase.Grasping; h.Time = 0; h.Lift = 0; }
                    break;
                case DriverHandPhase.Grasping:
                    h.Grip = Smooth(h.Time / Mathf.Clamp(graspSeconds, 0.08f, 0.4f));
                    if (h.Grip >= 1) { h.Phase = DriverHandPhase.Holding; h.Time = 0; h.Regrips++; }
                    break;
            }
            h.Strain = Mathf.DeltaAngle(h.Home, h.Angle);
        }
        public static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * t * (t * (6 * t - 15) + 10); }
        public static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
    }
}
