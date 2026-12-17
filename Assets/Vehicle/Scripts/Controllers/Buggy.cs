using MotionCore.Vehicle.Core;
using UnityEngine;

namespace MotionCore.Vehicle.Controllers
{
    public sealed class Buggy : VehicleBase
    {
        [SerializeField] private BuggyPowertrain powertrain = new BuggyPowertrain();
        [SerializeField, Range(.1f, 3f)]
        private float shiftSpeedKph = 1.5f;
        public EngineState IgnitionState => powertrain.State;
        public DriveDirection Direction { get; private set; }
        public float EngineRpm => powertrain.Rpm;
        public float EngineLoad01 => powertrain.ClutchLoad01;
        public float CvtRatio => powertrain.Ratio;
        public float ThrottlePosition => Pedal(InputState.Throttle);

        private bool waitForThrottleRelease;
        protected override void Awake()
        {
            base.Awake();
            powertrain.Reset();
            Direction = DriveDirection.Neutral;
        }

        public void ToggleIgnition()
        {
            if (IgnitionState == EngineState.Off)
            {
                waitForThrottleRelease = true;
            }
            powertrain.ToggleIgnition();
        }

        public bool TrySelectDirection(DriveDirection direction)
        {
            if (direction == Direction)
            {
                return true;
            }
            if (direction != DriveDirection.Neutral)
            {
                if (direction != DriveDirection.Forward && direction != DriveDirection.Reverse)
                {
                    return false;
                }
                if (SpeedKph > shiftSpeedKph || ThrottlePosition > .05f)
                {
                    return false;
                }
            }
            Direction = direction;
            ResetAppliedThrottle();
            return true;
        }

        protected override float CalculateDriveTorque(int drivenWheels, out float serviceBrake)
        {
            float brake = Pedal(InputState.Brake);
            float pedal = ThrottlePosition;
            serviceBrake = brake * MaxBrakeTorque;
            if (pedal <= .05f)
            {
                waitForThrottleRelease = false;
            }

            float throttle = UpdateAppliedThrottle(IgnitionState == EngineState.Running && !waitForThrottleRelease &&
                brake == 0f ? pedal : 0f);
            int direction = (int)Direction;
            float limit = 0f;
            if (direction != 0 && drivenWheels > 0 && brake == 0f && !waitForThrottleRelease)
            {
                limit = Mathf.Max(0f, MaxMotorTorque) * DriveSpeedLimiter(direction);
                if (direction < 0)
                {
                    limit *= ReverseTorqueScale;
                }
            }

            float wheelRpm = AverageDrivenWheelRpm(drivenWheels) * (direction < 0 ? -1 : 1);
            float torque = powertrain.Step(Time.fixedDeltaTime, throttle, wheelRpm, limit);
            return drivenWheels > 0 ? torque * direction / drivenWheels : 0f;
        }

        private static float Pedal(float value) => float.IsFinite(value) ? Mathf.Clamp01(value) : 0f;
    }
}
