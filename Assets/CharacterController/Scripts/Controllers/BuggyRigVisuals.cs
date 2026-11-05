using UnityEngine;

namespace MotionCore.Vehicle.Controllers
{
    /// <summary>Maps the imported skinned rig to physical wheels without replacing its bind pose.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class BuggyRigVisuals : MonoBehaviour
    {
        [System.Serializable]
        public sealed class WheelBinding
        {
            public WheelCollider wheel;
            public Transform visual;
            public Vector3 positionOffset;
            public Quaternion rotationOffset = Quaternion.identity;
            public Transform hub;
            public Vector3 hubRestLocal;
            public Vector3 restWheelLocal;
            public Transform spring;
            public Vector3 springRestScale;
            public float springRestLength;
            public ArmBinding lowerArm = new ArmBinding();
            public ArmBinding upperArm = new ArmBinding();
        }

        [System.Serializable]
        public sealed class ArmBinding
        {
            public Transform pivot;
            public Quaternion restRotation = Quaternion.identity;
            public Vector3 restDirection;
            public Vector3 targetOffset;

            public void Follow(Vector3 wheelPosition, Transform vehicle)
            {
                if (pivot == null || restDirection.sqrMagnitude < 0.00001f) return;
                Vector3 target = wheelPosition + vehicle.TransformVector(targetOffset);
                Vector3 direction = pivot.parent.InverseTransformDirection(target - pivot.position);
                if (direction.sqrMagnitude > 0.00001f)
                    pivot.localRotation = Quaternion.FromToRotation(restDirection, direction) * restRotation;
            }
        }

        public WheelBinding[] wheels = new WheelBinding[0];
        public Transform steeringWheel;
        public Quaternion steeringRestRotation = Quaternion.identity;
        [Header("Steering wheel appearance only (never changes WheelCollider steering)")]
        [Min(0.1f)] public float steeringVisualRatio = 5f;
        [Range(90f, 2160f)] public float steeringVisualLimit = 1080f;
        public float VisualSteeringAngle { get; private set; }
        public float RequestedSteeringAngle { get; private set; }
#if UNITY_EDITOR
        private object previewOwner;
        private float previewAngle;
        public bool SteeringPreviewActive => previewOwner != null;
        public bool TrySteeringPreview(object owner, float angle)
        {
            if (owner == null || float.IsNaN(angle) || float.IsInfinity(angle) || (previewOwner != null && !ReferenceEquals(previewOwner, owner))) return false;
            previewOwner = owner; previewAngle = Mathf.Clamp(angle, -2160f, 2160f); return true;
        }
        public void EndSteeringPreview(object owner) { if (ReferenceEquals(previewOwner, owner)) previewOwner = null; }
#endif
        private BasicCarController controller;

        private void Awake() => controller = GetComponent<BasicCarController>();

        private void LateUpdate()
        {
            foreach (WheelBinding binding in wheels)
            {
                if (binding.wheel == null || binding.visual == null) continue;
                binding.wheel.GetWorldPose(out Vector3 position, out Quaternion rotation);
                binding.visual.SetPositionAndRotation(position + rotation * binding.positionOffset,
                    rotation * binding.rotationOffset);

                // The hub follows suspension travel but never inherits tire spin.
                float travel = transform.InverseTransformPoint(position).y - binding.restWheelLocal.y;
                if (binding.hub != null)
                {
                    Vector3 worldDelta = transform.up * travel;
                    binding.hub.localPosition = binding.hubRestLocal
                        + binding.hub.parent.InverseTransformVector(worldDelta);
                }
                if (binding.spring != null && binding.springRestLength > 0.01f)
                {
                    float length = Mathf.Clamp(binding.springRestLength - travel,
                        binding.springRestLength * 0.45f, binding.springRestLength * 1.5f);
                    Vector3 scale = binding.springRestScale;
                    // This asset's spring geometry runs along local X.
                    scale.x *= length / binding.springRestLength;
                    binding.spring.localScale = scale;
                }
                binding.lowerArm?.Follow(position, transform);
                binding.upperArm?.Follow(position, transform);
            }
            if (steeringWheel != null && controller != null)
                UpdateSteeringVisual(controller.SteeringAngle);
        }

        /// <summary>Updates only the steering-wheel rig, also usable by editor previews.</summary>
        public void UpdateSteeringVisual(float roadWheelAngle)
        {
            if (steeringWheel == null) return;
            // Buggy.fbx's steering shaft runs along the bone's local X. Local Z
            // swings the whole steering_wheel_b mesh (including its long column)
            // out of the cockpit instead of spinning it around the shaft.
            float ratio = float.IsNaN(steeringVisualRatio) || float.IsInfinity(steeringVisualRatio) ? 5f : Mathf.Clamp(steeringVisualRatio, 0.1f, 100f);
            float limit = float.IsNaN(steeringVisualLimit) || float.IsInfinity(steeringVisualLimit) ? 1080f : Mathf.Clamp(steeringVisualLimit, 90f, 2160f);
            RequestedSteeringAngle = Mathf.Clamp(-roadWheelAngle * ratio, -limit, limit);
#if UNITY_EDITOR
            if (previewOwner != null) RequestedSteeringAngle = previewAngle;
#endif
            // Physics already rate-limits the applied road-wheel angle. Map it in the same
            // rendered frame, without a second time integrator or feedback from hand animation.
            VisualSteeringAngle = RequestedSteeringAngle;
            steeringWheel.localRotation = steeringRestRotation * Quaternion.AngleAxis(VisualSteeringAngle, Vector3.right);
        }
    }
}
