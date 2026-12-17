using MOZA;
using MotionCore.Vehicle.Core;
using TerraDrive.Motion;

namespace TerraDrive.Input.Moza
{
    public enum DrivingInputMode
    {
        Keyboard,
        MOZA,
        Auto
    }

    public enum DrivingInputSource
    {
        None,
        Keyboard,
        MOZA
    }

    internal struct WheelFrame
    {
        public CarInput Input;
        public double Received;
        public bool Fresh => Received > 0 && MotionClock.Now - Received <= .25;
    }

    internal struct MozaButtonFrame
    {
        public ulong Down;
        public ulong Presses;
        public double Received;
        public bool Fresh => Received > 0 && MotionClock.Now - Received <= .25;

        public bool Held(MozaButton key)
        {
            return (Down & (1UL << (int)key)) != 0;
        }

        public bool Pressed(MozaButton key)
        {
            return (Presses & (1UL << (int)key)) != 0;
        }
    }
}
