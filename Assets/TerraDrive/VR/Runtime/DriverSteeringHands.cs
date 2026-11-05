using MotionCore.Vehicle.Controllers;
using UnityEngine;

namespace TerraDrive.VR
{
    [DisallowMultipleComponent]
    public sealed class DriverSteeringHands : MonoBehaviour, IDriverHandsPoseReceiver
    {
        public BuggyRigVisuals steering;
        public DriverArmIK left = new(), right = new();
        public bool showHands = true;
        [Range(40, 85)] public float regripThreshold = 65;
        [Range(15, 55)] public float regripAnticipation = 38;
        [Range(0.25f, 3)] public float animationSpeed = 1;
        [Range(0.22f, 0.8f)] public float transferSeconds = 0.34f;
        [Range(0.06f, 0.16f)] public float transferClearance = 0.105f;
        [Range(180, 900)] public float maximumHandDegreesPerSecond = 540;
        public DriverRegripPlanner Planner { get; } = new();
        public float WheelAngle { get; private set; }
        public Vector3 LeftContact { get; private set; }
        public Vector3 RightContact { get; private set; }
        public string Error { get; private set; }
        public bool Ready => steering && left.Ready && right.Ready;
        public float LastPalmStep { get; private set; }
        private bool initialized, hadPalm;
        private Vector3 lastLeftLocal, lastRightLocal;
        private void OnValidate()
        {
            regripThreshold=Mathf.Clamp(Safe(regripThreshold,65),40,85);
            regripAnticipation=Mathf.Clamp(Safe(regripAnticipation,38),15,55);
            animationSpeed=Mathf.Clamp(Safe(animationSpeed,1),.25f,3);
            transferSeconds=Mathf.Clamp(Safe(transferSeconds,.34f),.22f,.8f);
            transferClearance=Mathf.Clamp(Safe(transferClearance,.105f),.06f,.16f);
            maximumHandDegreesPerSecond=Mathf.Clamp(Safe(maximumHandDegreesPerSecond,540),180,900);
        }
        private void OnEnable() { initialized = hadPalm = false; }
        public void ApplyGripPose(DriverGripPose pose)
        {
            if (!Ready || pose.DriverSpace == null) { Error = "Hand rig references missing"; return; }
            SetVisible(showHands);
            WheelAngle = steering.VisualSteeringAngle;
            if (!DriverRegripPlanner.Finite(WheelAngle)) { Error = "Invalid visual steering angle"; return; }
            if (!initialized) { left.Initialize(); right.Initialize(); Planner.Reset(WheelAngle); initialized = true; }
            Planner.threshold = Safe(regripThreshold,65); Planner.anticipation = Safe(regripAnticipation,38);
            Planner.animationSpeed = Safe(animationSpeed,1); Planner.transferSeconds = Safe(transferSeconds,0.34f);
            Planner.maximumHandDegreesPerSecond = Safe(maximumHandDegreesPerSecond,540);
            float dt = Application.isPlaying ? Time.deltaTime : 1f / 60;
            if (dt > 0) Planner.Step(WheelAngle, dt);
            Vector3 center = (pose.Left.position + pose.Right.position) * 0.5f;
            Vector3 axis = steering.steeringWheel.TransformDirection(Vector3.right).normalized;
            Quaternion undo = Quaternion.AngleAxis(-WheelAngle, axis);
            Vector3 zeroRight = undo * (pose.Right.position - center);
            float radius = zeroRight.magnitude; zeroRight.Normalize();
            Vector3 zeroUp = Vector3.Cross(axis, zeroRight).normalized;
            LeftContact = Solve(left, Planner.Left, pose.LeftElbowHint, pose.DriverSpace, center, axis, zeroRight, zeroUp, radius);
            RightContact = Solve(right, Planner.Right, pose.RightElbowHint, pose.DriverSpace, center, axis, zeroRight, zeroUp, radius);
            Vector3 l = steering.transform.InverseTransformPoint(left.Palm), r = steering.transform.InverseTransformPoint(right.Palm);
            LastPalmStep = hadPalm ? Mathf.Max(Vector3.Distance(l,lastLeftLocal),Vector3.Distance(r,lastRightLocal)) : 0;
            lastLeftLocal=l;lastRightLocal=r;hadPalm=true;
            Error = left.ContactError > 0.015f || right.ContactError > 0.015f ? "IK palm contact error exceeds 15 mm" : null;
        }
        private Vector3 Solve(DriverArmIK arm, DriverRegripPlanner.Hand h, Transform hint, Transform driver,
            Vector3 center, Vector3 axis, Vector3 zeroRight, Vector3 zeroUp, float radius)
        {
            Vector3 radial = Quaternion.AngleAxis(h.Angle, axis) * zeroRight;
            float lift = Mathf.Clamp(Safe(transferClearance,0.105f),0.06f,0.16f) * h.Lift;
            Vector3 contact = center + radial * (radius + 0.025f*h.Lift) - axis * lift;
            Vector3 thumb = Quaternion.AngleAxis(Mathf.Clamp(h.Strain,-75,75)*0.85f,axis)*zeroUp;
            arm.Solve(contact, axis, thumb, driver, hint ? hint.position : driver.position-driver.up, h.Grip);
            return contact;
        }
        private static float Safe(float x,float fallback) => DriverRegripPlanner.Finite(x)?x:fallback;
        private void SetVisible(bool value) { if(left.renderer)left.renderer.enabled=value;if(right.renderer)right.renderer.enabled=value; }
        private void OnDisable() => SetVisible(false);
        public void ResetChoreography() { Planner.Reset(steering ? steering.VisualSteeringAngle : 0); initialized=false;hadPalm=false; }
    }
}
