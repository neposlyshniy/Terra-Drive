using MotionCore.Vehicle.Core;

namespace MotionCore.Vehicle.Input
{
    /// <summary>Optional selector; VehicleInput remains the single gameplay command writer.</summary>
    public interface IVehicleInputSource
    {
        CarInput ReadVehicleInput(CarInput keyboard);
    }

    public interface IVehicleInputRouting
    {
        bool AllowsKeyboardDriving { get; }
        bool AllowsHardwareDriving { get; }
    }
}
