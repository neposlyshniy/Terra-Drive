using UnityEngine;

namespace MotionCore.Vehicle.Core
{
    public enum DrivetrainLayout
    {
        RearWheelDrive,
        FrontWheelDrive,
        AllWheelDrive
    }

    [System.Serializable]
    public sealed class VehicleAxle
    {
        public WheelCollider leftWheel;
        public WheelCollider rightWheel;
        public Transform leftVisual;
        public Transform rightVisual;
        public bool steering;
        public bool handbrake;
        public float antiRollForce = 5000f;
        [System.NonSerialized]
        public float cachedLeftForwardStiffness = 1f;
        [System.NonSerialized]
        public float cachedRightForwardStiffness = 1f;
        [System.NonSerialized]
        public float cachedLeftSideStiffness = 1f;
        [System.NonSerialized]
        public float cachedRightSideStiffness = 1f;
    }

    [RequireComponent(typeof(Rigidbody))]
    public abstract partial class VehicleBase : MonoBehaviour
    {
        [SerializeField] private Transform centerOfMass;
        [SerializeField] private float bodyMass = 1300f;
        [SerializeField] private VehicleAxle[] axles = new VehicleAxle[0];
        [SerializeField] private DrivetrainLayout drivetrain = DrivetrainLayout.RearWheelDrive;
        [SerializeField] private float maxMotorTorque = 2000f;
        [SerializeField] private float maxBrakeTorque = 3200f;
        [SerializeField, Range(0f, 1f)]
        private float reverseTorqueScale = 0.45f;
        [SerializeField] private float handbrakeTorque = 4500f;
        [SerializeField] private float maxSpeedKph = 160f;
        [SerializeField] private float maxReverseSpeedKph = 35f;
        [SerializeField, Min(0.1f)]
        private float throttleRiseRate = 1.4f;
        [SerializeField, Min(0.1f)]
        private float throttleReleaseRate = 4f;
        [SerializeField, Min(0f)]
        private float aerodynamicDrag = 0.45f;
        [SerializeField] private float steerAngleAtZeroSpeed = 32f;
        [SerializeField] private float steerAngleAtTopSpeed = 8f;
        [SerializeField] private float steerInputRateDegPerSec = 100f;
        [SerializeField] private float steerReturnRateDegPerSec = 200f;
        [SerializeField, Range(0f, 1f)]
        private float handbrakeGripFactor = 0.6f;
        [SerializeField] private float downforce = 0f;
        private Rigidbody body;
        private float currentSteerAngle;
        private ISurface surfaceProvider;
        private float appliedThrottle;
        public float AppliedThrottle => appliedThrottle;
        public float SteeringAngle => currentSteerAngle;
        public CarInput CurrentInput => InputState;
        protected Rigidbody Body => body;
        protected CarInput InputState { get; private set; }
        protected VehicleAxle[] Axles => axles;
        protected DrivetrainLayout Drivetrain => drivetrain;
        protected float CurrentSteerAngle => currentSteerAngle;
        protected float MaxMotorTorque => maxMotorTorque;
        protected float MaxBrakeTorque => maxBrakeTorque;
        protected float ReverseTorqueScale => reverseTorqueScale;
        public float ForwardSpeed { get; private set; }
        public float SpeedKph => body != null ? body.linearVelocity.magnitude * 3.6f : 0f;
        public float NormalizedSpeed => Mathf.Clamp01(Mathf.Abs(ForwardSpeed) * 3.6f / Mathf.Max(maxSpeedKph, 1f));
        public bool IsGrounded { get; private set; }
        public int GroundedWheelCount { get; private set; }

        public bool TryGetSteeringWheels(out WheelCollider left, out WheelCollider right)
        {
            foreach (var axle in axles)
            {
                if (!axle.steering)
                {
                    continue;
                }
                left = axle.leftWheel;
                right = axle.rightWheel;
                return left != null && right != null;
            }
            left = right = null;
            return false;
        }

        public bool IsDrifting { get; protected set; }

        protected virtual void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.mass = bodyMass;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (centerOfMass != null)
            {
                body.centerOfMass = transform.InverseTransformPoint(centerOfMass.position);
            }

            for (int i = 0; i < axles.Length; i++)
            {
                VehicleAxle axle = axles[i];
                if (axle.leftWheel != null)
                {
                    axle.cachedLeftForwardStiffness = axle.leftWheel.forwardFriction.stiffness;
                    axle.cachedLeftSideStiffness = axle.leftWheel.sidewaysFriction.stiffness;
                }
                if (axle.rightWheel != null)
                {
                    axle.cachedRightForwardStiffness = axle.rightWheel.forwardFriction.stiffness;
                    axle.cachedRightSideStiffness = axle.rightWheel.sidewaysFriction.stiffness;
                }
            }
            surfaceProvider = GetComponentInParent<ISurface>();
            WheelCollider reference = FindFirstWheel();
            if (reference != null)
            {
                reference.ConfigureVehicleSubsteps(5f, 12, 15);
            }
        }

        public void SetInput(CarInput nextInput)
        {
            InputState = nextInput;
        }

        public void SetSurfaceProvider(ISurface provider)
        {
            surfaceProvider = provider;
        }

        protected virtual void FixedUpdate()
        {
            UpdateMotionState();
            ApplySteering();
            ApplyDrive();
            ApplyWheelGrip();
            ApplyAntiRoll();
            ApplyDownforce();
            UpdateDriftState();
        }

        protected virtual void Update()
        {
            UpdateWheelVisuals();
        }

        protected virtual float EvaluateSteerAngle(float steerInput, float normalizedSpeed)
        {
            float t = Mathf.Sqrt(Mathf.Clamp01(normalizedSpeed));
            float maxAngle = Mathf.Lerp(steerAngleAtZeroSpeed, steerAngleAtTopSpeed, t);
            return steerInput * maxAngle;
        }

        protected virtual float DriftSlipThreshold => 0.4f;

        private void UpdateMotionState()
        {
            ForwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward);
            int grounded = 0;
            for (int i = 0; i < axles.Length; i++)
            {
                VehicleAxle axle = axles[i];
                if (axle.leftWheel != null && axle.leftWheel.isGrounded)
                {
                    grounded++;
                }
                if (axle.rightWheel != null && axle.rightWheel.isGrounded)
                {
                    grounded++;
                }
            }
            GroundedWheelCount = grounded;
            IsGrounded = grounded > 0;
        }

        private void ApplySteering()
        {
            float targetAngle = EvaluateSteerAngle(InputState.Steer, NormalizedSpeed);
            bool returningToCenter = Mathf.Sign(targetAngle) != Mathf.Sign(currentSteerAngle) ||
                Mathf.Abs(targetAngle) < Mathf.Abs(currentSteerAngle);
            float rate = returningToCenter ? steerReturnRateDegPerSec : steerInputRateDegPerSec;
            currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, targetAngle, rate * Time.fixedDeltaTime);
            for (int i = 0; i < axles.Length; i++)
            {
                VehicleAxle axle = axles[i];
                if (!axle.steering)
                {
                    continue;
                }
                if (axle.leftWheel != null)
                {
                    axle.leftWheel.steerAngle = currentSteerAngle;
                }
                if (axle.rightWheel != null)
                {
                    axle.rightWheel.steerAngle = currentSteerAngle;
                }
            }
        }

        private void ApplyDrive()
        {
            int drivenWheels = CountDrivenWheels();
            float drivePerWheel = CalculateDriveTorque(drivenWheels, out float serviceBrake);
            bool handbrake = InputState.Handbrake;
            Vector3 velocity = body.linearVelocity;
            body.AddForce(-velocity * (velocity.magnitude * aerodynamicDrag), ForceMode.Force);
            for (int i = 0; i < axles.Length; i++)
            {
                VehicleAxle axle = axles[i];
                float axleDrive = IsAxleDriven(i) ? drivePerWheel : 0f;
                float axleBrake = serviceBrake;
                if (handbrake && axle.handbrake)
                {
                    axleBrake = Mathf.Max(axleBrake, handbrakeTorque);
                    axleDrive = 0f;
                }
                ApplyWheelTorque(axle.leftWheel, axleDrive, axleBrake);
                ApplyWheelTorque(axle.rightWheel, axleDrive, axleBrake);
            }
        }

        protected float UpdateAppliedThrottle(float demand)
        {
            appliedThrottle = Mathf.MoveTowards(appliedThrottle, demand,
                (demand > appliedThrottle ? throttleRiseRate : throttleReleaseRate) * Time.fixedDeltaTime);
            return appliedThrottle;
        }

        protected void ResetAppliedThrottle() => appliedThrottle = 0f;
        protected float DriveSpeedLimiter(int direction)
        {
            float limit = Mathf.Max(1f, direction < 0 ? maxReverseSpeedKph : maxSpeedKph);
            float speed = Mathf.Max(0f, ForwardSpeed * direction * 3.6f);
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(limit * 0.85f, limit, speed));
        }

        protected float AverageDrivenWheelRpm(int drivenWheels)
        {
            if (drivenWheels == 0)
            {
                return 0f;
            }

            float rpm = 0f;
            for (int i = 0; i < axles.Length; i++)
            {
                if (!IsAxleDriven(i))
                {
                    continue;
                }
                if (axles[i].leftWheel)
                {
                    rpm += axles[i].leftWheel.rpm;
                }
                if (axles[i].rightWheel)
                {
                    rpm += axles[i].rightWheel.rpm;
                }
            }
            return rpm / drivenWheels;
        }

        protected abstract float CalculateDriveTorque(int drivenWheels, out float serviceBrake);

        private static void ApplyWheelTorque(WheelCollider wheel, float motorTorque, float brakeTorque)
        {
            if (wheel == null)
            {
                return;
            }

            wheel.motorTorque = motorTorque;
            wheel.brakeTorque = brakeTorque;
        }

        private WheelCollider FindFirstWheel()
        {
            for (int i = 0; i < axles.Length; i++)
            {
                if (axles[i].leftWheel != null)
                {
                    return axles[i].leftWheel;
                }
                if (axles[i].rightWheel != null)
                {
                    return axles[i].rightWheel;
                }
            }
            return null;
        }
    }
}
