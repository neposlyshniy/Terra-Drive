using System;
using UnityEngine;

namespace TerraDrive.VR
{
    [Serializable]
    public sealed class DriverFingerJoint
    {
        public Transform bone;
        public Quaternion open, closed;
    }

    [Serializable]
    public sealed class DriverArmIK
    {
        public Transform forearm, wristRoll, hand;
        public SkinnedMeshRenderer renderer;
        public Transform cuff, sleeve;
        public DriverFingerJoint[] fingers;
        public Vector3 palmLocal = new(-0.09f, 0, -0.025f);
        public Vector3 fingerAxisLocal = Vector3.left, thumbAxisLocal = Vector3.up;
        public Vector3 shoulderOffset;
        public float upperArmLength = 0.32f;
        [Range(35, 65)]
        public float maximumWristBend = 55;
        public Quaternion forearmRest, rollRest;
        public float ForearmLength { get; private set; }
        public float ContactError { get; private set; }
        public float ReachAssist { get; private set; }
        public Vector3 Elbow { get; private set; }
        public Vector3 Palm => hand.TransformPoint(palmLocal);
        public bool Ready => forearm && wristRoll && hand && renderer;

        private bool haveForearmDirection;
        private Vector3 forearmDirectionLocal;
        private bool haveWristRest;
        private Vector3 wristRestPosition;
        public void Initialize()
        {
            if (!Ready)
            {
                return;
            }
            ForearmLength = Vector3.Distance(forearm.position, hand.position);
            if (!haveWristRest)
            {
                wristRestPosition = hand.localPosition;
                haveWristRest = true;
            }
        }

        public void Solve(Vector3 contact, Vector3 forward, Vector3 thumb, Transform driver, Vector3 hint, float grip)
        {
            SolveExact(contact, ContactRotation(contact, forward, thumb, driver, hint), driver, hint, grip);
        }

        public Quaternion ContactRotation(Vector3 contact, Vector3 forward, Vector3 thumb, Transform driver, Vector3 hint)
        {
            if (!Ready || driver == null)
            {
                return Quaternion.identity;
            }
            if (ForearmLength <= 0)
            {
                Initialize();
            }

            Quaternion before = hand.rotation;
            Vector3 wrist = contact, desiredForward = forward;
            Quaternion targetRotation = hand.rotation;
            for (int iteration = 0; iteration < 8; iteration++)
            {
                AimHand(desiredForward, thumb);
                targetRotation = hand.rotation;
                wrist = contact - hand.TransformVector(palmLocal);
                Elbow = SolveElbow(wrist, driver, hint);
                Vector3 armDirection = (wrist - Elbow).normalized;
                desiredForward = Vector3.RotateTowards(armDirection, forward, Mathf.Clamp(maximumWristBend, 35,
                    65) * Mathf.Deg2Rad, 0).normalized;
            }

            hand.rotation = before;
            return targetRotation;
        }

        public void SolveExact(Vector3 contact, Quaternion targetRotation, Transform driver, Vector3 hint, float grip,
            float handoverLayer = 0, float observedWheelStep = 0)
        {
            if (!Ready || !driver)
            {
                return;
            }
            if (ForearmLength <= 0)
            {
                Initialize();
            }

            hand.localPosition = wristRestPosition;
            wristRoll.localRotation = rollRest;
            hand.rotation = targetRotation;
            Vector3 wrist = contact - hand.TransformVector(palmLocal);
            if (Mathf.Abs(handoverLayer) > .001f)
            {
                float side = shoulderOffset.x < 0 ? -1 : 1;
                Vector3 separated = handoverLayer > 0 ? wrist + driver.right * (side * .1f) - driver.forward * .7f : wrist +
                    driver.right * (side * .1f) - driver.forward * .3f - driver.up * .3f;
                hint = Vector3.Lerp(hint, separated, Mathf.Clamp01(Mathf.Abs(handoverLayer)));
            }
            Elbow = SolveElbow(wrist, driver, hint, hand.TransformVector(fingerAxisLocal).normalized, true,
                observedWheelStep);
            forearm.position = Elbow;
            forearm.rotation = Quaternion.FromToRotation(hand.position - forearm.position,
                wrist - forearm.position) * forearm.rotation;
            Vector3 axis = (wrist - Elbow).normalized;
            hand.rotation = targetRotation;
            Vector3 currentPole = Vector3.ProjectOnPlane(forearm.TransformVector(Vector3.up), axis);
            Vector3 desiredThumb = Vector3.ProjectOnPlane(hand.TransformVector(thumbAxisLocal), axis);
            float twist = Vector3.SignedAngle(currentPole, desiredThumb, axis);
            float dt = Application.isPlaying ? Time.deltaTime : 1f / 60;
            float rollBudget = 300 * Mathf.Clamp(dt, 0, .05f) + Mathf.Clamp(observedWheelStep, 0, 90);
            forearm.rotation = Quaternion.AngleAxis(Mathf.Clamp(twist, -rollBudget, rollBudget), axis) * forearm.rotation;
            hand.rotation = targetRotation;
            if (Vector3.Distance(hand.position, wrist) < .002f)
            {
                hand.position = wrist;
            }

            foreach (var joint in fingers)
            {
                if (joint.bone)
                {
                    joint.bone.localRotation = Quaternion.Slerp(joint.open, joint.closed, Mathf.Clamp01(grip));
                }
            }
            ContactError = Vector3.Distance(Palm, contact);
            if (cuff && sleeve && upperArmLength > 0f)
            {
                var arm = driver.TransformPoint(shoulderOffset) - Elbow;
                cuff.SetPositionAndRotation(Elbow, Quaternion.LookRotation(axis, driver.up));
                sleeve.SetPositionAndRotation(Elbow, Quaternion.LookRotation(arm, driver.up));
                sleeve.localScale = new Vector3(1f, 1f, arm.magnitude / upperArmLength);
            }
        }

        public void SetVisible(bool visible)
        {
            if (renderer)
            {
                renderer.enabled = visible;
            }
            if (cuff && sleeve && cuff.gameObject.activeSelf != visible)
            {
                cuff.gameObject.SetActive(visible);
                sleeve.gameObject.SetActive(visible);
            }
        }

        private Vector3 SolveElbow(Vector3 wrist, Transform driver, Vector3 hint, Vector3 fingerDirection = default,
            bool continuous = false, float observedWheelStep = 0)
        {
            Vector3 direction = wrist - hint;
            if (direction.sqrMagnitude < .0001f)
            {
                direction = driver.forward;
            }

            Vector3 seated = driver.InverseTransformDirection(direction.normalized);
            seated.z = Mathf.Max(.45f, seated.z);
            seated.y = Mathf.Clamp(seated.y, -.55f, .55f);
            direction = driver.TransformDirection(seated.normalized);
            if (fingerDirection.sqrMagnitude > .5f)
            {
                direction = Vector3.RotateTowards(fingerDirection, direction, Mathf.Clamp(maximumWristBend, 35,
                    65) * Mathf.Deg2Rad, 0).normalized;
            }
            if (continuous)
            {
                Vector3 old = haveForearmDirection ? driver.TransformDirection(forearmDirectionLocal) : direction;
                float dt = Application.isPlaying ? Time.deltaTime : 1f / 60;
                float budget = 720 * Mathf.Clamp(dt, 0, .05f) + Mathf.Clamp(observedWheelStep, 0, 90) * .8f;
                direction = Vector3.RotateTowards(old, direction, budget * Mathf.Deg2Rad, 0).normalized;
                forearmDirectionLocal = driver.InverseTransformDirection(direction);
                haveForearmDirection = true;
            }

            Vector3 elbow = wrist - direction * ForearmLength;
            ReachAssist = Mathf.Max(0, Vector3.Distance(driver.TransformPoint(shoulderOffset), elbow) - upperArmLength);
            return elbow;
        }

        private void AimHand(Vector3 forward, Vector3 thumb)
        {
            hand.rotation = Quaternion.FromToRotation(hand.TransformVector(fingerAxisLocal), forward) * hand.rotation;
            Vector3 a = Vector3.ProjectOnPlane(hand.TransformVector(thumbAxisLocal), forward);
            Vector3 b = Vector3.ProjectOnPlane(thumb, forward);
            if (b.sqrMagnitude < 0.001f)
            {
                b = Vector3.ProjectOnPlane(Vector3.up, forward);
            }

            hand.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(a, b, forward), forward) * hand.rotation;
        }
    }
}
