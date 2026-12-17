using UnityEngine;

namespace MotionCore.Vehicle.Core
{
    public abstract partial class VehicleBase
    {
        private void ApplyWheelGrip()
        {
            bool handbrake = InputState.Handbrake;
            for (int i = 0; i < axles.Length; i++)
            {
                VehicleAxle axle = axles[i];
                float handbrakeFactor = handbrake && axle.handbrake ? handbrakeGripFactor : 1f;
                ApplyGripToWheel(axle.leftWheel, axle.cachedLeftForwardStiffness, axle.cachedLeftSideStiffness,
                    handbrakeFactor);
                ApplyGripToWheel(axle.rightWheel, axle.cachedRightForwardStiffness, axle.cachedRightSideStiffness,
                    handbrakeFactor);
            }
        }

        private void ApplyGripToWheel(WheelCollider wheel, float baseForward, float baseSideways, float handbrakeFactor)
        {
            if (wheel == null)
            {
                return;
            }

            float surfaceForward = 1f;
            float surfaceSideways = 1f;
            if (surfaceProvider != null && wheel.GetGroundHit(out WheelHit hit))
            {
                SurfaceProperties surface = surfaceProvider.GetSurface(wheel, hit);
                surfaceForward = surface.forwardGripMultiplier;
                surfaceSideways = surface.sidewaysGripMultiplier;
                if (surface.rollingResistance > 0f)
                {
                    Vector3 forward = hit.forwardDir;
                    float speed = Vector3.Dot(body.GetPointVelocity(hit.point), forward);
                    float force = Mathf.Min(Mathf.Max(0f, hit.force) * surface.rollingResistance, 250f);
                    body.AddForceAtPosition(-forward * force * Mathf.Clamp(speed / 1.2f, -1f, 1f), hit.point);
                }
            }
            SetStiffness(wheel, baseForward * surfaceForward, baseSideways * surfaceSideways * handbrakeFactor);
        }

        private static void SetStiffness(WheelCollider wheel, float forwardStiffness, float sidewaysStiffness)
        {
            WheelFrictionCurve forward = wheel.forwardFriction;
            if (!Mathf.Approximately(forward.stiffness, forwardStiffness))
            {
                forward.stiffness = forwardStiffness;
                wheel.forwardFriction = forward;
            }

            WheelFrictionCurve sideways = wheel.sidewaysFriction;
            if (!Mathf.Approximately(sideways.stiffness, sidewaysStiffness))
            {
                sideways.stiffness = sidewaysStiffness;
                wheel.sidewaysFriction = sideways;
            }
        }

        private bool IsAxleDriven(int index)
        {
            switch (drivetrain)
            {
                case DrivetrainLayout.AllWheelDrive:
                    return true;
                case DrivetrainLayout.FrontWheelDrive:
                    return index == 0;
                default:
                    return index == axles.Length - 1;
            }
        }

        private int CountDrivenWheels()
        {
            int count = 0;
            for (int i = 0; i < axles.Length; i++)
            {
                if (!IsAxleDriven(i))
                {
                    continue;
                }
                if (axles[i].leftWheel != null)
                {
                    count++;
                }
                if (axles[i].rightWheel != null)
                {
                    count++;
                }
            }
            return count;
        }

        private void ApplyAntiRoll()
        {
            for (int i = 0; i < axles.Length; i++)
            {
                ApplyAxleAntiRoll(axles[i]);
            }
        }

        private void ApplyAxleAntiRoll(VehicleAxle axle)
        {
            if (axle.leftWheel == null || axle.rightWheel == null || axle.antiRollForce <= 0f ||
                    axle.leftWheel.suspensionDistance <= 0f || axle.rightWheel.suspensionDistance <= 0f)
            {
                return;
            }

            if (!axle.leftWheel.GetGroundHit(out var left) || !axle.rightWheel.GetGroundHit(out var right))
            {
                return;
            }

            float difference = Travel(axle.leftWheel, left) - Travel(axle.rightWheel, right);
            Vector3 force = transform.up * (difference * axle.antiRollForce);
            body.AddForceAtPosition(-force, axle.leftWheel.transform.position);
            body.AddForceAtPosition(force, axle.rightWheel.transform.position);
        }

        private static float Travel(WheelCollider wheel, WheelHit hit)
        {
            float height = wheel.transform.InverseTransformPoint(hit.point).y;
            float distance = wheel.center.y - height - wheel.radius;
            return Mathf.Clamp01(distance / wheel.suspensionDistance);
        }

        private void ApplyDownforce()
        {
            if (downforce <= 0f || !IsGrounded)
            {
                return;
            }
            body.AddForce(-transform.up * (downforce * NormalizedSpeed), ForceMode.Acceleration);
        }

        private void UpdateDriftState()
        {
            float maxSideSlip = 0f;
            for (int i = 0; i < axles.Length; i++)
            {
                maxSideSlip = Mathf.Max(maxSideSlip, GetAxleSideSlip(axles[i]));
            }
            IsDrifting = IsGrounded && (InputState.Handbrake || maxSideSlip > DriftSlipThreshold);
        }

        private static float GetAxleSideSlip(VehicleAxle axle)
        {
            float slip = 0f;
            if (axle.leftWheel != null && axle.leftWheel.GetGroundHit(out WheelHit left))
            {
                slip = Mathf.Max(slip, Mathf.Abs(left.sidewaysSlip));
            }
            if (axle.rightWheel != null && axle.rightWheel.GetGroundHit(out WheelHit right))
            {
                slip = Mathf.Max(slip, Mathf.Abs(right.sidewaysSlip));
            }
            return slip;
        }

        private void UpdateWheelVisuals()
        {
            for (int i = 0; i < axles.Length; i++)
            {
                UpdateVisual(axles[i].leftWheel, axles[i].leftVisual);
                UpdateVisual(axles[i].rightWheel, axles[i].rightVisual);
            }
        }

        private static void UpdateVisual(WheelCollider wheel, Transform visual)
        {
            if (wheel == null || visual == null)
            {
                return;
            }
            wheel.GetWorldPose(out Vector3 position, out Quaternion rotation);
            visual.SetPositionAndRotation(position, rotation);
        }
    }
}
