using System;

namespace _4DOF
{
    public sealed class MotionTelemetryData
    {
        public const int ChannelCount = 6;
        private readonly double[] values = new double[ChannelCount];
        public void Set(float pitch, float roll, float yaw, float surge, float sway, float heave)
        {
            lock (values)
            {
                values[0] = pitch;
                values[1] = roll;
                values[2] = yaw;
                values[3] = surge;
                values[4] = sway;
                values[5] = heave;
            }
        }

        public bool TryCopyFinite(double[] target)
        {
            lock (values)
            {
                for (int i = 0; i < ChannelCount; i++)
                {
                    if (!double.IsFinite(values[i]))
                    {
                        return false;
                    }
                }
                Array.Copy(values, target, ChannelCount);
                return true;
            }
        }
    }
}
