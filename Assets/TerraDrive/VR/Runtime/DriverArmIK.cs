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
        public DriverFingerJoint[] fingers;
        public Vector3 palmLocal = new(-0.09f, 0, -0.025f);
        public Vector3 fingerAxisLocal = Vector3.left, thumbAxisLocal = Vector3.up;
        public Vector3 shoulderOffset;
        public float upperArmLength = 0.32f;
        [Range(35,65)] public float maximumWristBend = 55;
        public Quaternion forearmRest, rollRest;
        public float ForearmLength { get; private set; }
        public float ContactError { get; private set; }
        public float ReachAssist { get; private set; }
        public Vector3 Elbow { get; private set; }
        public Vector3 Palm => hand.TransformPoint(palmLocal);
        public bool Ready => forearm && wristRoll && hand && renderer;
        private float forearmTwist;
        public void Initialize() { if (Ready) ForearmLength = Vector3.Distance(forearm.position, hand.position); }
        public void Solve(Vector3 contact, Vector3 forward, Vector3 thumb, Transform driver, Vector3 hint, float grip)
        {
            if (!Ready || driver == null) return;
            if (ForearmLength <= 0) Initialize();
            forearm.localRotation = forearmRest; wristRoll.localRotation = rollRest;
            Vector3 wrist=contact, desiredForward=forward;
            Quaternion targetRotation=hand.rotation;
            // The palm offset affects wrist reach. Iterate the small closed-form chain to keep both
            // palm contact and wrist flexion, instead of forcing a vertical wheel axis onto every wrist.
            for(int iteration=0;iteration<8;iteration++)
            {
                AimHand(desiredForward,thumb); targetRotation=hand.rotation;
                wrist=contact-hand.TransformVector(palmLocal);
                Elbow=SolveElbow(wrist,driver,hint);
                Vector3 armDirection=(wrist-Elbow).normalized;
                desiredForward=Vector3.RotateTowards(armDirection,forward,Mathf.Clamp(maximumWristBend,35,65)*Mathf.Deg2Rad,0).normalized;
            }
            forearm.position = Elbow;
            forearm.rotation = Quaternion.FromToRotation(hand.position - forearm.position, wrist - forearm.position) * forearm.rotation;
            // Distribute roll into the forearm, leaving the wrist to orient the palm, not the whole arm mesh.
            Vector3 axis = (wrist - Elbow).normalized;
            Vector3 currentThumb = Vector3.ProjectOnPlane(hand.TransformVector(thumbAxisLocal), axis);
            Vector3 desiredThumb = Vector3.ProjectOnPlane(thumb, axis);
            float twist = Vector3.SignedAngle(currentThumb, desiredThumb, axis);
            float wantedTwist=Mathf.Clamp(twist*.65f,-85,85);
            float dt=Application.isPlaying?Time.deltaTime:1f/60;
            forearmTwist=Mathf.MoveTowards(forearmTwist,wantedTwist,180*Mathf.Clamp(dt,0,.05f));
            forearm.rotation = Quaternion.AngleAxis(forearmTwist, axis) * forearm.rotation;
            hand.rotation = targetRotation;
            foreach (var joint in fingers)
                if (joint.bone) joint.bone.localRotation = Quaternion.Slerp(joint.open, joint.closed, Mathf.Clamp01(grip));
            ContactError = Vector3.Distance(Palm, contact);
        }
        private Vector3 SolveElbow(Vector3 wrist,Transform driver,Vector3 hint)
        {
            Vector3 shoulder=driver.TransformPoint(shoulderOffset);
            Vector3 d=wrist-shoulder;float distance=Mathf.Max(.001f,d.magnitude);
            ReachAssist=Mathf.Max(0,distance-(upperArmLength+ForearmLength-.025f));
            shoulder+=d.normalized*ReachAssist;d=wrist-shoulder;distance=Mathf.Max(.001f,d.magnitude);
            Vector3 line=d/distance;
            float a=(upperArmLength*upperArmLength-ForearmLength*ForearmLength+distance*distance)/(2*distance);
            float height=Mathf.Sqrt(Mathf.Max(0,upperArmLength*upperArmLength-a*a));
            Vector3 bend=Vector3.ProjectOnPlane(hint-shoulder,line);
            if(bend.sqrMagnitude<.0001f)bend=Vector3.ProjectOnPlane(-driver.up,line);
            return shoulder+line*a+bend.normalized*height;
        }
        private void AimHand(Vector3 forward, Vector3 thumb)
        {
            hand.rotation = Quaternion.FromToRotation(hand.TransformVector(fingerAxisLocal), forward) * hand.rotation;
            Vector3 a = Vector3.ProjectOnPlane(hand.TransformVector(thumbAxisLocal), forward);
            Vector3 b = Vector3.ProjectOnPlane(thumb, forward);
            if(b.sqrMagnitude<0.001f)b=Vector3.ProjectOnPlane(Vector3.up,forward);
            hand.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(a, b, forward), forward) * hand.rotation;
        }
    }
}
