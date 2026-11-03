using UnityEngine;

namespace TerraDrive.VR
{
    public readonly struct DriverGripPose
    {
        public readonly Pose Left, Right;
        public readonly Transform DriverSpace, LeftElbowHint, RightElbowHint;
        public DriverGripPose(Transform left, Transform right, Transform driver, Transform leftElbow, Transform rightElbow)
        { Left = new Pose(left.position, left.rotation); Right = new Pose(right.position, right.rotation); DriverSpace = driver; LeftElbowHint = leftElbow; RightElbowHint = rightElbow; }
    }
    public interface IDriverHandsPoseReceiver { void ApplyGripPose(DriverGripPose pose); }

    /// <summary>Future hand-rig contract. Targets inherit the EXISTING steering bone; no mesh/animation/controller substitute.</summary>
    [DefaultExecutionOrder(400)]
    public sealed class DriverSteeringGripTargets : MonoBehaviour
    {
        public Transform steeringBone, leftGrip, rightGrip, driverSpace, leftElbowHint, rightElbowHint;
        [Tooltip("Optional future rig implementing IDriverHandsPoseReceiver. No fake hands are rendered when empty.")]
        public MonoBehaviour handsRig;
        public bool HasHandsRig => handsRig != null && handsRig.isActiveAndEnabled && handsRig is IDriverHandsPoseReceiver;
        public string Status => HasHandsRig ? "Hand pose receiver connected; actual mesh/IK requires validation" : "Prepared grip targets — driver hand model not installed";
        private void LateUpdate()
        {
            if (HasHandsRig && leftGrip != null && rightGrip != null)
                ((IDriverHandsPoseReceiver)handsRig).ApplyGripPose(new DriverGripPose(leftGrip, rightGrip, driverSpace, leftElbowHint, rightElbowHint));
        }
        private void OnDrawGizmosSelected()
        {
            if (leftGrip != null) { Gizmos.color = Color.cyan; Gizmos.DrawWireSphere(leftGrip.position, 0.025f); }
            if (rightGrip != null) { Gizmos.color = Color.yellow; Gizmos.DrawWireSphere(rightGrip.position, 0.025f); }
        }
    }
}
