using System;
using TerraDrive.Input.Moza;

namespace TerraDrive.Hardware
{
    [Serializable]
    public sealed class UniversityStationProfile
    {
        public int schema;
        [NonSerialized] public string approvedComputer; // Legacy API only; authority now comes from a local test receipt.
        public StationControls controls;
        public StationForceFeedback forceFeedback;
        public StationMotion motion;

        public bool IsApprovedComputer(string computer) =>
            !string.IsNullOrWhiteSpace(approvedComputer) &&
            string.Equals(approvedComputer.Trim(), computer, StringComparison.OrdinalIgnoreCase);

        public bool ApplyControls(SimulatorControls target, out string error)
        {
            error = null;
            if (controls == null || !controls.useFileCalibration) return true;

            var candidate = UnityEngine.Object.Instantiate(target);
            try
            {
                controls.Apply(candidate);
                if (!candidate.Valid(out error)) return false;
                controls.Apply(target);
                return true;
            }
            finally
            {
                if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(candidate);
                else UnityEngine.Object.DestroyImmediate(candidate);
            }
        }
    }

    [Serializable]
    public sealed class StationControls
    {
        public bool useFileCalibration;
        public int[] menu;
        public int ignition, pause, seatToggle, seatUp, seatDown, seatReset, recenter;
        public MozaCalibration moza = new MozaCalibration();
        public float axisCenter = .15f, axisEngage = .65f;
        public bool invertLongitudinal;

        internal void Apply(SimulatorControls target)
        {
            target.backend = MozaBackend.WindowsSdk;
            target.menu = menu == null ? null : (int[])menu.Clone();
            target.ignition = ignition;
            target.pause = pause;
            target.seatToggle = seatToggle;
            target.seatUp = seatUp;
            target.seatDown = seatDown;
            target.seatReset = seatReset;
            target.recenter = recenter;
            target.calibration = moza;
            target.axisCenter = axisCenter;
            target.axisEngage = axisEngage;
            target.invertLongitudinal = invertLongitudinal;
        }
    }

    [Serializable]
    public sealed class StationForceFeedback
    {
        [NonSerialized] public bool operatorApproved;
        public float maximumFraction = .01f;
        public bool invertPolarity;
        public bool IsApproved => ForceFeedbackPolicy.GameOutputEnabled && operatorApproved && float.IsFinite(maximumFraction) &&
            maximumFraction > 0f && maximumFraction <= .1f;
    }

    [Serializable]
    public sealed class StationMotion
    {
        public string transport, controller, softwareVersion, profile, receiverProcessName;
        [NonSerialized] public bool operatorApproved, channelOrderUnitsAndSignsConfirmed, controllerLimitsConfirmed;
        [NonSerialized] public bool dataLossAndNeutralConfirmed, emergencyStopConfirmed;
        public StationChannel[] channels = StationChannel.Legacy();

        public bool IsApproved => transport == _4DOF.MotionTelemetrySender.MapName &&
            !string.IsNullOrWhiteSpace(controller) && !string.IsNullOrWhiteSpace(softwareVersion) &&
            !string.IsNullOrWhiteSpace(profile) && ValidReceiverName && operatorApproved && channelOrderUnitsAndSignsConfirmed &&
            controllerLimitsConfirmed && dataLossAndNeutralConfirmed && emergencyStopConfirmed;

        private bool ValidReceiverName => !string.IsNullOrWhiteSpace(receiverProcessName) &&
            receiverProcessName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0 &&
            !receiverProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }
}
