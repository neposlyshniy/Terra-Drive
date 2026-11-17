using UnityEngine;

namespace TerraDrive.Motion
{
    /// <summary>Phase-one policy: prevent the imported MOZA auto-bootstrap without editing the plugin.</summary>
    public static class MemoryOnlyHardwarePolicy
    {
        public static bool Applied { get; private set; }
        public const string Description = "Read-only telemetry source. Vendor MOZA auto-start suppressed. Separate X-DOF adapter is disabled by default.";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Apply()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            // This is a managed boolean assignment only. No mozaAPI/native SDK method is called.
            MOZA.MozaWheelManager.AutoCreate = false;
#endif
            Applied = true;
        }
    }
}
