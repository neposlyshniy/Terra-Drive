using MotionCore.Vehicle.Core;

namespace MotionCore.Vehicle.Input
{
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
