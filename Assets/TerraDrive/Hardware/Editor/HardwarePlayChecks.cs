namespace TerraDrive.Hardware.Editor
{
    /// <summary>Compatibility entry points. The former button/Space fixture is superseded by axis tests.</summary>
    public static class HardwarePlayChecks
    {
        public static string Status=>SimulatorPreparationChecks.Result;
        public static string PrepareScene(int index)=>SimulatorPreparationChecks.Prepare(index);
        public static void Start()=>SimulatorPreparationChecks.Start();
    }
}
