namespace TerraDrive.Input.Moza
{
    /// <summary>Final product policy: MOZA is input-only. JSON, receipts and setup cannot enable forces.</summary>
    public static class ForceFeedbackPolicy
    {
        public static bool GameOutputEnabled => false;
        public const string Reason = "Force Feedback permanently disabled in Terra Drive; MOZA input remains available.";
    }
}
