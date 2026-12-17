using UnityEngine;

namespace TerraDrive.VR
{
    public enum DriverHandPhase
    {
        Holding,
        Releasing,
        Transferring,
        Grasping
    }

    public enum DriverHandoverPhase
    {
        Turning,
        ReceiverReach,
        SupportReturn,
        NeutralReturn
    }

    public sealed class HandGrip
    {
        public sealed class Hand
        {
            public readonly float Home;
            public float Angle, Anchor, DestinationAnchor, ReturnGoal, Grip = 1, Lift, Strain, Time, From, To, Progress;
            public float PhaseProgress, PhaseDuration, GripStart;
            public DriverHandPhase Phase;
            public int Regrips, AnchorVersion, DepartureVersion, ReturnSide;
            public bool ReturnHome;
            public bool Attached => Phase != DriverHandPhase.Transferring;
            public bool Sliding => false;

            public Hand(float home)
            {
                Home = Angle = home;
            }
        }

        public readonly Hand Left = new(180), Right = new(0);
        public float threshold = 55, anticipation = 45, maximumDeflection = 125;
        public float releaseSeconds = .09f, transferSeconds = .30f, graspSeconds = .11f, animationSpeed = 1;
        public float maximumHandDegreesPerSecond = 540;
        public bool requireContactFeedback;
        public DriverHandoverPhase Stage { get; private set; }
        public Hand Support { get; private set; }
        public Hand Receiver { get; private set; }
        public int CycleDirection { get; private set; }
        public int CompletedHandovers { get; private set; }
        public int CompletedRegrips => Left.Regrips + Right.Regrips;
        public float AngularVelocity { get; private set; }
        public float PlanningSpeed { get; private set; }
        public float EffectiveThreshold { get; private set; }
        public float EffectiveSpacing { get; private set; }
        public bool Recovering { get; private set; }
        public bool HighSpeedFallback => PlanningSpeed > 1800;

        private bool initialized;
        private float previous, wheel, quiet, changeElapsed, pendingTravel;
        private int stableDirection, pendingDirection;
        public void Reset(float angle)
        {
            ResetHand(Left, angle);
            ResetHand(Right, angle);
            wheel = previous = angle;
            initialized = true;
            Stage = DriverHandoverPhase.Turning;
            Support = Receiver = null;
            quiet = changeElapsed = pendingTravel = AngularVelocity = PlanningSpeed = 0;
            stableDirection = pendingDirection = CycleDirection = CompletedHandovers = 0;
            Recovering = false;
        }

        private static void ResetHand(Hand h, float wheel)
        {
            h.Angle = h.Home;
            h.Anchor = h.DestinationAnchor = h.Home - wheel;
            h.Grip = 1;
            h.Lift = h.Time = h.Strain = h.Progress = h.PhaseProgress = 0;
            h.Phase = DriverHandPhase.Holding;
            h.Regrips = h.DepartureVersion = 0;
            h.AnchorVersion = 1;
        }

        public bool Step(float angle, float dt, float unusedRequestedDirection = 0)
        {
            if (!Finite(angle) || !Finite(dt) || dt <= 0)
            {
                return false;
            }
            dt = Mathf.Min(dt, .05f);
            if (!initialized)
            {
                Reset(angle);
            }

            float delta = angle - previous;
            previous = wheel = angle;
            changeElapsed += dt;
            int oldDirection = stableDirection;
            if (Mathf.Abs(delta) > .005f)
            {
                float measured = delta / Mathf.Clamp(changeElapsed, .012f, .04f);
                changeElapsed = 0;
                AngularVelocity = Mathf.Sign(measured) != Mathf.Sign(AngularVelocity) ? measured : Mathf.Lerp(AngularVelocity, measured, .75f);
                PlanningSpeed = Mathf.Max(Mathf.Abs(measured), Mathf.Abs(AngularVelocity));
                int direction = delta > 0 ? 1 : -1;
                if (direction == stableDirection)
                {
                    pendingDirection = 0;
                    pendingTravel = 0;
                }
                else
                {
                    if (pendingDirection != direction)
                    {
                        pendingDirection = direction;
                        pendingTravel = 0;
                    }

                    pendingTravel += Mathf.Abs(delta);
                    if (pendingTravel >= 4)
                    {
                        stableDirection = direction;
                        pendingDirection = 0;
                        pendingTravel = 0;
                    }
                }
                quiet = PlanningSpeed < 12 ? quiet + dt : 0;
            }
            else if (changeElapsed > .045f)
            {
                AngularVelocity = Mathf.MoveTowards(AngularVelocity, 0, dt * 24000);
                PlanningSpeed = Mathf.Abs(AngularVelocity);
                quiet += dt;
            }

            Left.Angle = Left.Attached ? Left.Anchor + wheel : Left.Angle;
            Right.Angle = Right.Attached ? Right.Anchor + wheel : Right.Angle;
            Left.Strain = Mathf.DeltaAngle(Left.Home, Left.Angle);
            Right.Strain = Mathf.DeltaAngle(Right.Home, Right.Angle);
            EffectiveSpacing = Mathf.Lerp(Mathf.Clamp(anticipation, 38, 65), 38, Mathf.InverseLerp(200, 1000,
                PlanningSpeed));
            float receiverTime = Duration(DriverHandPhase.Releasing) + Duration(DriverHandPhase.Transferring) +
                Duration(DriverHandPhase.Grasping);
            EffectiveThreshold = Mathf.Clamp(100 - PlanningSpeed * receiverTime, 35, Mathf.Clamp(threshold, 45, 85));
            if (oldDirection != 0 && stableDirection != 0 && oldDirection != stableDirection &&
                    Stage != DriverHandoverPhase.Turning)
            {
                RecoverFromReverse();
            }
            Tick(Left, dt);
            Tick(Right, dt);
            if (Stage == DriverHandoverPhase.ReceiverReach && Receiver.Phase == DriverHandPhase.Holding)
            {
                if (Recovering)
                {
                    FinishCycle();
                }
                else
                {
                    Stage = DriverHandoverPhase.SupportReturn;
                    Begin(Support, Support.Home - wheel, true);
                }
            }
            else if (Stage == DriverHandoverPhase.SupportReturn && Support.Phase == DriverHandPhase.Holding)
            {
                CompletedHandovers++;
                FinishCycle();
            }
            else if (Stage == DriverHandoverPhase.NeutralReturn && Receiver.Phase == DriverHandPhase.Holding)
            {
                FinishCycle();
            }
            if (Stage == DriverHandoverPhase.Turning && Left.Phase == DriverHandPhase.Holding &&
                    Right.Phase == DriverHandPhase.Holding)
            {
                if (quiet > .10f)
                {
                    float l = Mathf.Abs(Mathf.DeltaAngle(Left.Home, Left.Angle)), r = Mathf.Abs(Mathf.DeltaAngle(Right.Home,
                        Right.Angle));
                    if (Mathf.Max(l, r) > 3)
                    {
                        Receiver = l >= r ? Left : Right;
                        Support = Receiver == Left ? Right : Left;
                        Stage = DriverHandoverPhase.NeutralReturn;
                        Begin(Receiver, Receiver.Home - wheel, true);
                    }
                }
                else if (stableDirection != 0 && PlanningSpeed > 12)
                {
                    var supporting = stableDirection > 0 ? Right : Left;
                    if (stableDirection * Mathf.DeltaAngle(supporting.Home, supporting.Angle) >= EffectiveThreshold)
                    {
                        CycleDirection = stableDirection;
                        Support = supporting;
                        Receiver = stableDirection > 0 ? Left : Right;
                        Stage = DriverHandoverPhase.ReceiverReach;
                        Begin(Receiver, Support.Anchor - CycleDirection * EffectiveSpacing, false);
                    }
                }
            }
            return true;
        }

        private float Duration(DriverHandPhase phase)
        {
            float rate = Mathf.Clamp(animationSpeed, .25f, 3), speed = PlanningSpeed;
            return phase switch
            {
                DriverHandPhase.Releasing => Mathf.Max(.012f, Mathf.Clamp(releaseSeconds, .06f, .3f) / (1 +
                    speed / 240) / rate),
                DriverHandPhase.Transferring => Mathf.Max(.05f, Mathf.Clamp(transferSeconds, .22f, .8f) / (1 +
                    speed / 200) / rate),
                _ => Mathf.Max(.014f, Mathf.Clamp(graspSeconds, .07f, .3f) / (1 + speed / 240) / rate)};
        }

        private void FinishCycle()
        {
            Stage = DriverHandoverPhase.Turning;
            Support = Receiver = null;
            Recovering = false;
        }

        private void RecoverFromReverse()
        {
            Recovering = true;
            var active = Stage == DriverHandoverPhase.SupportReturn ? Support : Receiver;
            if (active.Phase == DriverHandPhase.Releasing)
            {
                active.Phase = DriverHandPhase.Grasping;
                active.GripStart = active.Grip;
                active.PhaseProgress = active.Time = 0;
            }
            else if (active.Phase == DriverHandPhase.Transferring)
            {
                active.ReturnHome = true;
                active.ReturnGoal = active.Home;
                active.PhaseProgress = active.Progress = active.Time = 0;
                active.DepartureVersion++;
                SetHomeDestination(active, 1);
            }
        }

        private void Begin(Hand h, float destination, bool home)
        {
            var other = h == Left ? Right : Left;
            h.ReturnGoal = h.Home;
            h.ReturnSide = Mathf.DeltaAngle(other.Angle, h.Home) >= 0 ? 1 : -1;
            h.DestinationAnchor = destination;
            h.ReturnHome = home;
            h.Phase = DriverHandPhase.Releasing;
            h.GripStart = h.Grip;
            h.Time = h.PhaseProgress = h.Progress = 0;
        }

        private void SetHomeDestination(Hand h, float remaining)
        {
            var other = h == Left ? Right : Left;
            float destination = h.Home;
            if (Mathf.Abs(Mathf.DeltaAngle(other.Angle, destination)) < EffectiveSpacing)
            {
                destination = other.Angle + h.ReturnSide * EffectiveSpacing;
            }

            float lookAhead = Mathf.Clamp(AngularVelocity * Duration(DriverHandPhase.Transferring) * remaining, -80, 80);
            h.DestinationAnchor = destination - wheel - lookAhead;
        }

        private void Tick(Hand h, float dt)
        {
            if (h.Attached)
            {
                h.Angle = h.Anchor + wheel;
            }

            h.Time += dt;
            h.PhaseDuration = Duration(h.Phase);
            if (h.ReturnHome && PlanningSpeed < 30)
            {
                h.PhaseDuration *= .65f;
            }

            switch (h.Phase)
            {
                case DriverHandPhase.Holding:
                    h.Grip = 1;
                    h.Lift = 0;
                    break;
                case DriverHandPhase.Releasing:
                    h.PhaseProgress = Mathf.Clamp01(h.PhaseProgress + dt / h.PhaseDuration);
                    h.Grip = Mathf.Lerp(h.GripStart, 0, Smooth(h.PhaseProgress));
                    if (h.PhaseProgress >= 1)
                    {
                        h.Phase = DriverHandPhase.Transferring;
                        h.Time = h.Progress = h.PhaseProgress = 0;
                        h.From = h.Angle;
                        h.DepartureVersion++;
                    }

                    break;
                case DriverHandPhase.Transferring:
                    h.PhaseProgress = Mathf.Clamp01(h.PhaseProgress + dt / h.PhaseDuration);
                    h.Progress = h.PhaseProgress;
                    if (h.ReturnHome && (h.Progress < .82f || PlanningSpeed < 12))
                    {
                        SetHomeDestination(h, 1 - h.Progress);
                    }

                    h.To = h.DestinationAnchor + wheel;
                    h.Angle = Mathf.LerpAngle(h.From, h.To, Smooth(h.Progress));
                    h.Grip = 0;
                    h.Lift = Mathf.Sin(Mathf.PI * h.Progress);
                    if (h.Progress >= 1 && !requireContactFeedback)
                    {
                        ConfirmArrival(h);
                    }

                    break;
                case DriverHandPhase.Grasping:
                    h.PhaseProgress = Mathf.Clamp01(h.PhaseProgress + dt / h.PhaseDuration);
                    h.Grip = Mathf.Lerp(h.GripStart, 1, Smooth(h.PhaseProgress));
                    if (h.PhaseProgress >= 1)
                    {
                        h.Phase = DriverHandPhase.Holding;
                        h.Time = 0;
                        h.Regrips++;
                    }

                    break;
            }

            h.Strain = Mathf.DeltaAngle(h.Home, h.Angle);
        }

        public void ConfirmArrival(Hand h)
        {
            if (h.Phase != DriverHandPhase.Transferring || h.Progress < 1)
            {
                return;
            }

            h.Anchor = h.Home + Mathf.DeltaAngle(h.Home, h.DestinationAnchor + wheel) - wheel;
            h.AnchorVersion++;
            h.Angle = h.Anchor + wheel;
            h.Phase = DriverHandPhase.Grasping;
            h.GripStart = 0;
            h.Time = h.PhaseProgress = 0;
            h.Lift = 0;
        }

        public void WheelWindow(out float minimum, out float maximum)
        {
            minimum = -100000;
            maximum = 100000;
        }

        public static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (6 * t - 15) + 10);
        }

        public static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
    }
}
