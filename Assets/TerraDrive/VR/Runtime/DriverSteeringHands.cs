using MotionCore.Vehicle.Controllers;
using UnityEngine;

namespace TerraDrive.VR
{
    public sealed class DriverHandContact
    {
        public Vector3 WheelLocalPoint { get; internal set; }
        public Quaternion WheelLocalRotation { get; internal set; }
        public float PositionError { get; internal set; }
        public float RotationError { get; internal set; }
        internal int anchorVersion=-1,departureVersion;
        internal Vector3 departure;
        internal Quaternion departureRotation;
        internal Vector3 freePosition;
        internal Quaternion freeRotation;
        public float AirborneTargetError {get;internal set;}
    }

    [DisallowMultipleComponent]
    public sealed class DriverSteeringHands : MonoBehaviour, IDriverHandsPoseReceiver
    {
        public BuggyRigVisuals steering;
        public DriverArmIK left=new(),right=new();
        public bool showHands=true;
        [Range(45,85)] public float regripThreshold=55;
        [Tooltip("Angular separation between the receiving hand and the hand still driving the rim.")]
        [Range(38,65)] public float regripAnticipation=45;
        [Range(.25f,3)] public float animationSpeed=1;
        [Range(.22f,.8f)] public float transferSeconds=.30f;
        [Range(.06f,.16f)] public float transferClearance=.08f;
        [Range(0,1)] public float forearmCrossingSeparation=.6f;
        [HideInInspector] public float maximumHandDegreesPerSecond=540;
        public DriverRegripPlanner Planner {get;}=new();
        public DriverHandContact LeftGrip {get;}=new();
        public DriverHandContact RightGrip {get;}=new();
        public float WheelAngle {get;private set;}
        public Vector3 LeftContact {get;private set;}
        public Vector3 RightContact {get;private set;}
        public string Error {get;private set;}
        public bool Ready=>steering&&left.Ready&&right.Ready;
        public float LastPalmStep {get;private set;}
        public float ForearmCrossingBlend {get;private set;}
        public float LastWheelStep {get;private set;}
        private float lastSolvedWheel;
        private bool initialized,hadPalm;
        private Vector3 lastLeftLocal,lastRightLocal;
        private void OnValidate()
        {
            regripThreshold=Mathf.Clamp(Safe(regripThreshold,65),45,85);
            regripAnticipation=Mathf.Clamp(Safe(regripAnticipation,45),38,65);
            animationSpeed=Mathf.Clamp(Safe(animationSpeed,1),.25f,3);
            transferSeconds=Mathf.Clamp(Safe(transferSeconds,.30f),.22f,.8f);
            transferClearance=Mathf.Clamp(Safe(transferClearance,.08f),.06f,.16f);
            forearmCrossingSeparation=Mathf.Clamp01(Safe(forearmCrossingSeparation,.6f));
        }
        private void OnEnable(){initialized=hadPalm=false;LeftGrip.anchorVersion=RightGrip.anchorVersion=-1;}
        public void ApplyGripPose(DriverGripPose pose)
        {
            if(!Ready||!pose.DriverSpace){Error="Hand rig references missing";return;}
            // Read-only downstream consumer: hand choreography never gates or writes the wheel.
            SetVisible(showHands);WheelAngle=steering.VisualSteeringAngle;
            if(!DriverRegripPlanner.Finite(WheelAngle)){Error="Invalid actual wheel angle";return;}
            if(!initialized)
            {
                left.Initialize();right.Initialize();Planner.Reset(WheelAngle);initialized=true;
                LeftGrip.anchorVersion=RightGrip.anchorVersion=-1;LeftGrip.departureVersion=RightGrip.departureVersion=0;
            }
            Planner.threshold=Safe(regripThreshold,65);Planner.anticipation=Safe(regripAnticipation,45);
            Planner.animationSpeed=Safe(animationSpeed,1);Planner.transferSeconds=Safe(transferSeconds,.30f);
            // Only observe actual wheel motion. No requested input, no feedback to steering.
            float dt=Application.isPlaying?Mathf.Min(Time.deltaTime,.05f):1f/60;
            LastWheelStep=hadPalm?Mathf.Abs(WheelAngle-lastSolvedWheel):0;lastSolvedWheel=WheelAngle;
            Planner.requireContactFeedback=true;
            if(dt>0)Planner.Step(WheelAngle,dt);
            float crossed=Vector3.Dot(left.Palm-right.Palm,pose.DriverSpace.right);
            float separation=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.12f,.07f,crossed))*Mathf.Clamp01(Safe(forearmCrossingSeparation,.6f));
            ForearmCrossingBlend=Mathf.MoveTowards(ForearmCrossingBlend,separation,dt*(8+Mathf.Min(4,Planner.PlanningSpeed*.003f)));
            Transform wheel=steering.steeringWheel;
            Vector3 center=wheel.InverseTransformPoint((pose.Left.position+pose.Right.position)*.5f);
            Vector3 radial=wheel.InverseTransformPoint(pose.Right.position)-center;
            Vector3 axis=wheel.TransformDirection(Vector3.right).normalized;
            // rightGrip is a fixed material marker at zero angle; its wheel-local vector already is the rest radial.
            Vector3 zeroRight=Quaternion.AngleAxis(-WheelAngle,axis)*wheel.TransformVector(radial).normalized;
            Vector3 up=Vector3.Cross(axis,zeroRight).normalized;
            LeftContact=Solve(left,Planner.Left,LeftGrip,pose.LeftElbowHint,pose.DriverSpace,center,radial,axis,up);
            RightContact=Solve(right,Planner.Right,RightGrip,pose.RightElbowHint,pose.DriverSpace,center,radial,axis,up);
            Vector3 l=steering.transform.InverseTransformPoint(left.Palm),r=steering.transform.InverseTransformPoint(right.Palm);
            LastPalmStep=hadPalm?Mathf.Max(Vector3.Distance(l,lastLeftLocal),Vector3.Distance(r,lastRightLocal)):0;
            lastLeftLocal=l;lastRightLocal=r;hadPalm=true;
            Error=left.ContactError>.015f||right.ContactError>.015f?"Palm IK error exceeds 15 mm":null;
        }
        private Vector3 Solve(DriverArmIK arm,DriverRegripPlanner.Hand hand,DriverHandContact grip,Transform hint,Transform driver,
            Vector3 center,Vector3 radial,Vector3 axis,Vector3 up)
        {
            Transform wheel=steering.steeringWheel,body=steering.transform;
            Vector3 elbowHint=hint?hint.position:driver.position-driver.up;
            if(hand.DepartureVersion!=grip.departureVersion)
            {
                // Also handles a mid-air reversal: begin at the real palm, never its old rim point.
                Vector3 start=arm.Palm;
                grip.departure=body.InverseTransformPoint(start);
                grip.departureRotation=Quaternion.Inverse(body.rotation)*arm.hand.rotation;
                grip.freePosition=grip.departure;grip.freeRotation=grip.departureRotation;
                grip.departureVersion=hand.DepartureVersion;
            }
            float anchor=hand.Attached?hand.Anchor:hand.DestinationAnchor;
            Vector3 local=center+Quaternion.AngleAxis(anchor,Vector3.right)*radial;
            Vector3 target=wheel.TransformPoint(local);
            Vector3 outward = Vector3.ProjectOnPlane(target - wheel.TransformPoint(center), axis).normalized;
            Vector3 thumb = Vector3.Cross(axis, outward);
            if (hand == Planner.Left) thumb = -thumb;
            // Keep the thumb along the rim. Near the crown and base, let the wrist reach
            // over the rim instead of carrying the side grip around as a rigid pose.
            float vertical = Vector3.Dot(outward, up);
            Vector3 fingerDirection = (axis + outward * (.55f * vertical * vertical)).normalized;
            Quaternion approach = arm.ContactRotation(target, fingerDirection, thumb, driver, elbowHint);
            Vector3 contact;Quaternion rotation;
            if(hand.Attached)
            {
                if(grip.anchorVersion!=hand.AnchorVersion)
                {
                    grip.WheelLocalPoint=local;
                    grip.anchorVersion=hand.AnchorVersion;
                }
                contact=wheel.TransformPoint(grip.WheelLocalPoint);
                rotation=approach;
            }
            else
            {
                Vector3 start=body.TransformPoint(grip.departure);
                float clearance=Mathf.Clamp(Safe(transferClearance,.08f),.06f,.16f);
                float outFromRim=clearance+ForearmCrossingBlend*.04f;
                Vector3 c1=start-axis*outFromRim+up*.07f,c2=target-axis*outFromRim+up*.035f;
                float t=DriverRegripPlanner.Smooth(hand.Progress),u=1-t;
                Vector3 desired=u*u*u*start+3*u*u*t*c1+3*u*t*t*c2+t*t*t*target;
                Quaternion desiredRotation=Quaternion.Slerp(body.rotation*grip.departureRotation,approach,t);
                float dt=Application.isPlaying?Mathf.Min(Time.deltaTime,.05f):1f/60;
                float speed=Mathf.Clamp(4+Planner.PlanningSpeed*Mathf.Deg2Rad*.19f,4,10);
                contact=Vector3.MoveTowards(body.TransformPoint(grip.freePosition),desired,Mathf.Min(.06f,speed*dt));
                rotation=Quaternion.RotateTowards(body.rotation*grip.freeRotation,desiredRotation,Mathf.Min(30,900*dt+LastWheelStep));
                grip.freePosition=body.InverseTransformPoint(contact);
                grip.freeRotation=Quaternion.Inverse(body.rotation)*rotation;
                grip.AirborneTargetError=Vector3.Distance(contact,target);
                // A timer alone cannot close fingers on a missed moving target. Complete only
                // on actual arrival, then capture THIS material pose for the following frames.
                if(hand.Progress>=1&&grip.AirborneTargetError<.001f&&Quaternion.Angle(rotation,approach)<.75f)
                {
                    contact=target;rotation=approach;Planner.ConfirmArrival(hand);
                    grip.WheelLocalPoint=local;
                    grip.anchorVersion=hand.AnchorVersion;
                }
            }
            var receiving=Planner.Receiver??(Planner.CycleDirection>0?Planner.Left:Planner.Right);
            arm.SolveExact(contact,rotation,driver,elbowHint,hand.Grip,hand==receiving?ForearmCrossingBlend:-ForearmCrossingBlend,LastWheelStep);
            if(hand.Attached)grip.WheelLocalRotation=Quaternion.Inverse(wheel.rotation)*rotation;
            grip.PositionError=hand.Attached?Vector3.Distance(wheel.TransformPoint(grip.WheelLocalPoint),arm.Palm):0;
            grip.RotationError=hand.Attached?Quaternion.Angle(grip.WheelLocalRotation,Quaternion.Inverse(wheel.rotation)*arm.hand.rotation):0;
            return contact;
        }
        private static float Safe(float x,float fallback)=>DriverRegripPlanner.Finite(x)?x:fallback;
        private void SetVisible(bool value){if(left.renderer)left.renderer.enabled=value;if(right.renderer)right.renderer.enabled=value;}
        private void OnDisable(){SetVisible(false);}
        public void ResetChoreography(){initialized=hadPalm=false;}
    }
}
