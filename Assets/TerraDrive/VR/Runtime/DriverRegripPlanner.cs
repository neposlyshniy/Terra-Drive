using UnityEngine;

namespace TerraDrive.VR
{
    public enum DriverHandPhase { Holding, Releasing, Transferring, Grasping }
    public enum DriverHandoverPhase { Turning, ReceiverReach, SupportReturn, NeutralReturn }

    /// <summary>Two-hand handover. A closed grip has an immutable material anchor. Only an airborne
    /// hand changes anchor; the support cannot release until the receiver closes its fingers.</summary>
    public sealed class DriverRegripPlanner
    {
        public sealed class Hand
        {
            public readonly float Home;
            public float Angle, Anchor, DestinationAnchor, ReturnGoal, Grip = 1, Lift, Strain, Time, From, To, Progress;
            public DriverHandPhase Phase;
            public int Regrips, AnchorVersion, DepartureVersion, ReturnSide;
            public bool ReturnHome;
            public bool Attached => Phase != DriverHandPhase.Transferring;
            public bool Sliding => false;
            public Hand(float home) { Home = Angle = home; }
        }
        public readonly Hand Left = new(180), Right = new(0);
        public float threshold = 55, anticipation = 45, maximumDeflection = 125;
        public float releaseSeconds = .09f, transferSeconds = .30f, graspSeconds = .11f, animationSpeed = 1;
        // Compatibility field only: a held anchor is never speed-limited or slid.
        public float maximumHandDegreesPerSecond = 540;
        public DriverHandoverPhase Stage { get; private set; }
        public Hand Support { get; private set; }
        public Hand Receiver { get; private set; }
        public int CycleDirection { get; private set; }
        public int CompletedHandovers { get; private set; }
        public int CompletedRegrips => Left.Regrips + Right.Regrips;
        private bool initialized;
        private float previous, quiet, wheel;
        private int stableDirection,pendingDirection;
        private float pendingTravel;
        public void Reset(float wheelAngle)
        {
            ResetHand(Left,wheelAngle); ResetHand(Right,wheelAngle); wheel=previous=wheelAngle;
            quiet=0; initialized=true; Stage=DriverHandoverPhase.Turning;Support=Receiver=null;CompletedHandovers=0;CycleDirection=0;
            stableDirection=pendingDirection=0;pendingTravel=0;
        }
        private static void ResetHand(Hand h,float angle)
        {
            h.Angle=h.Home;h.Anchor=h.Home-angle;h.DestinationAnchor=h.Anchor;h.Grip=1;
            h.Lift=h.Time=h.Strain=h.Progress=0;h.Phase=DriverHandPhase.Holding;h.Regrips=h.DepartureVersion=0;h.AnchorVersion=1;
        }
        public bool Step(float wheelAngle,float dt,float requestedDirection=0)
        {
            if(!Finite(wheelAngle)||!Finite(dt)||dt<=0)return false;
            dt=Mathf.Min(dt,.05f);if(!initialized)Reset(wheelAngle);
            float delta=wheelAngle-previous;previous=wheel=wheelAngle;
            int direction=0;
            if(Mathf.Abs(requestedDirection)>8)
            {stableDirection=requestedDirection>0?1:-1;direction=stableDirection;pendingDirection=0;pendingTravel=0;}
            else if(Mathf.Abs(delta)>.005f)
            {
                int actual=delta>0?1:-1;
                if(actual==stableDirection){direction=actual;pendingDirection=0;pendingTravel=0;}
                else
                {
                    if(pendingDirection!=actual){pendingDirection=actual;pendingTravel=0;}
                    pendingTravel+=Mathf.Abs(delta);
                    if(pendingTravel>=8){stableDirection=actual;direction=actual;pendingDirection=0;pendingTravel=0;}
                }
            }
            // This hysteresis changes only role selection. Attached poses still follow EVERY
            // actual Transform movement, including small steering/suspension jitter.
            quiet=Mathf.Abs(delta)<.005f&&Mathf.Abs(requestedDirection)<.5f?quiet+dt:0;
            Tick(Left,dt);Tick(Right,dt);
            if(Stage==DriverHandoverPhase.ReceiverReach&&Receiver.Phase==DriverHandPhase.Holding)
            {
                Stage=DriverHandoverPhase.SupportReturn;Begin(Support,Support.Home-wheel,true);
            }
            else if(Stage==DriverHandoverPhase.SupportReturn&&Support.Phase==DriverHandPhase.Holding)
            {CompletedHandovers++;Stage=DriverHandoverPhase.Turning;Support=Receiver=null;}
            else if(Stage==DriverHandoverPhase.NeutralReturn&&Receiver.Phase==DriverHandPhase.Holding)
            {Stage=DriverHandoverPhase.Turning;Support=Receiver=null;}
            if(Stage==DriverHandoverPhase.Turning&&Left.Phase==DriverHandPhase.Holding&&Right.Phase==DriverHandPhase.Holding)
            {
                if(direction!=0)
                {
                    var supporting=direction>0?Right:Left;
                    float travel=direction*Mathf.DeltaAngle(supporting.Home,supporting.Angle);
                    if(travel>=Mathf.Clamp(threshold,45,85))
                    {
                        CycleDirection=direction;Support=supporting;Receiver=direction>0?Left:Right;
                        Stage=DriverHandoverPhase.ReceiverReach;
                        Begin(Receiver,Support.Anchor-direction*Mathf.Clamp(anticipation,38,65),false);
                    }
                }
                else if(quiet>.45f&&Mathf.Abs(wheel)<2)
                {
                    float l=Mathf.Abs(Mathf.DeltaAngle(Left.Home,Left.Angle)),r=Mathf.Abs(Mathf.DeltaAngle(Right.Home,Right.Angle));
                    if(Mathf.Max(l,r)>2){Receiver=l>=r?Left:Right;Support=Receiver==Left?Right:Left;Stage=DriverHandoverPhase.NeutralReturn;Begin(Receiver,Receiver.Home-wheel,true);}
                }
            }
            return true;
        }
        private void Begin(Hand h,float destination,bool home)
        {
            var other=h==Left?Right:Left;
            h.ReturnGoal=other.Angle+Mathf.DeltaAngle(other.Angle,h.Home);
            h.ReturnSide=h.ReturnGoal>=other.Angle?1:-1;
            h.DestinationAnchor=destination;h.ReturnHome=home;h.Phase=DriverHandPhase.Releasing;h.Time=h.Progress=0;
        }
        private void Tick(Hand h,float dt)
        {
            if(h.Attached)h.Angle=h.Anchor+wheel;
            h.Time+=dt*Mathf.Clamp(animationSpeed,.25f,3);
            switch(h.Phase)
            {
                case DriverHandPhase.Holding:h.Grip=1;h.Lift=0;break;
                case DriverHandPhase.Releasing:
                    h.Grip=1-Smooth(h.Time/Mathf.Clamp(releaseSeconds,.06f,.3f));
                    if(h.Grip<=0){h.Phase=DriverHandPhase.Transferring;h.Time=h.Progress=0;h.From=h.Angle;h.DepartureVersion++;}
                    break;
                case DriverHandPhase.Transferring:
                    h.Progress=Mathf.Clamp01(h.Time/Mathf.Clamp(transferSeconds,.22f,.8f));
                    if(h.ReturnHome&&h.Progress<.65f)
                    {
                        float destination=h.ReturnGoal;
                        var other=h==Left?Right:Left;
                        float separation=destination-other.Angle;
                        float gap=Mathf.Clamp(anticipation,38,65);
                        // Keep the chosen side during a reversal. Flipping it at zero separation
                        // would move the approaching target by twice the hand spacing in one frame.
                        if(h.ReturnSide*separation<gap)destination=other.Angle+h.ReturnSide*gap;
                        h.DestinationAnchor=destination-wheel;
                    }
                    h.To=h.DestinationAnchor+wheel;
                    h.Angle=Mathf.Lerp(h.From,h.From+Mathf.DeltaAngle(h.From,h.To),Smooth(h.Progress));
                    h.Grip=0;h.Lift=Mathf.Sin(Mathf.PI*h.Progress);
                    if(h.Progress>=1){h.Anchor=h.Home+Mathf.DeltaAngle(h.Home,h.DestinationAnchor+wheel)-wheel;h.AnchorVersion++;h.Angle=h.Anchor+wheel;h.Phase=DriverHandPhase.Grasping;h.Time=0;h.Lift=0;}
                    break;
                case DriverHandPhase.Grasping:
                    h.Grip=Smooth(h.Time/Mathf.Clamp(graspSeconds,.07f,.3f));
                    if(h.Grip>=1){h.Phase=DriverHandPhase.Holding;h.Time=0;h.Regrips++;}
                    break;
            }
            h.Strain=Mathf.DeltaAngle(h.Home,h.Angle);
        }
        public void WheelWindow(out float minimum,out float maximum)
        {
            minimum=-100000;maximum=100000;float limit=Mathf.Clamp(maximumDeflection,120,155);
            Include(Left,ref minimum,ref maximum,limit);Include(Right,ref minimum,ref maximum,limit);
            minimum=Mathf.Min(minimum,wheel);maximum=Mathf.Max(maximum,wheel);
        }
        private static void Include(Hand h,ref float minimum,ref float maximum,float limit)
        {if(!h.Attached)return;minimum=Mathf.Max(minimum,h.Home-limit-h.Anchor);maximum=Mathf.Min(maximum,h.Home+limit-h.Anchor);}
        public static float Smooth(float t){t=Mathf.Clamp01(t);return t*t*t*(t*(6*t-15)+10);}
        public static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
    }
}
