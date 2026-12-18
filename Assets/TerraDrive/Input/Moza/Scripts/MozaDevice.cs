using System;
using System.Threading;
using MOZA;
using TerraDrive.Motion;
using UnityEngine;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using mozaAPI;
using WheelApi = mozaAPI.mozaAPI;

#endif
namespace TerraDrive.Input.Moza
{
    internal sealed class MozaDevice
    {
        public static readonly MozaDevice Shared = new();
        private readonly object sync = new();
        private WheelFrame axes;
        private MozaButtonFrame buttons;
        private double lastRead;
        private volatile bool running;

        public void Check()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Start the SDK before Unity receives its first HID event, even at rest.
            if (failed || running || thread != null && thread.IsAlive)
            {
                return;
            }

            running = true;
            Application.quitting += Stop;
            thread = new Thread(Poll)
            {
                IsBackground = true,
                Name = "MOZA"
            };
            thread.Start();
#endif
        }

        private void Stop()
        {
            Application.quitting -= Stop;
            running = false;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            thread?.Join(500);
#endif
        }

        public WheelFrame ReadAxes()
        {
            lock (sync)
            {
                return axes;
            }
        }

        public MozaButtonFrame TakeButtons()
        {
            lock (sync)
            {
                var current = buttons;
                buttons.Presses = 0;
                double now = MotionClock.Now;
                if (now - lastRead > .25)
                {
                    current.Presses = 0;
                }
                lastRead = now;
                return current;
            }
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private static readonly object session = new();
        private static volatile bool failed;
        private Thread thread;
        private const float HalfRange = 450f;
        private float lastSteer;
        private bool haveSteer;
        private void Poll()
        {
            lock (session)
            {
                if (!running || failed)
                {
                    return;
                }

                bool installed = false;
                try
                {
                    WheelApi.installMozaSDK();
                    installed = true;
                    while (running)
                    {
                        ReadWheel();
                        Thread.Sleep(10);
                    }
                }
                catch (Exception error)
                {
                    failed = true;
                    Debug.LogWarning("MOZA " + error.Message);
                }
                finally
                {
                    Clear();
                    if (installed)
                    {
                        Close();
                    }
                }
            }
        }

        private void Close()
        {
            try
            {
                WheelApi.removeMozaSDK();
            }
            catch (Exception error)
            {
                failed = true;
                Debug.LogWarning("MOZA " + error.Message);
            }
        }

        private void Clear()
        {
            lastSteer = 0;
            haveSteer = false;
            lock (sync)
            {
                axes = default;
                buttons = default;
            }
        }

        private void ReadWheel()
        {
            var error = ERRORCODE.NORMAL;
            var data = WheelApi.getHIDData(ref error);
            double now = MotionClock.Now;
            if (error != ERRORCODE.NORMAL && error != ERRORCODE.COLLECTIONCYCLEDATALOSS)
            {
                Clear();
                return;
            }
            lastSteer = SteeringAxis(data.fSteeringWheelAngle, data.steeringWheelAxle, lastSteer, haveSteer);
            haveSteer = true;
            var sample = new WheelFrame
            {
                Received = now
            };
            sample.Input.Steer = lastSteer;
            sample.Input.Throttle = Pedal(data.throttle);
            sample.Input.Brake = Pedal(data.brake);
            lock (sync)
            {
                axes = sample;
                ReadButtons(data, now, error == ERRORCODE.NORMAL);
            }
        }

        // A 900 degree wheel has 450 degrees of travel either side of centre.
        // Keep multi-turn angles intact. A signed HID endpoint can wrap to the opposite lock.
        private static float SteeringAxis(float degrees, short raw, float previous, bool initialized)
        {
            float axis = float.IsFinite(degrees)
                ? Mathf.Clamp(degrees / HalfRange, -1f, 1f)
                : raw / (raw < 0 ? 32768f : 32767f);
            if (!initialized) return axis;
            // Do not accept a reversal across the wheel in one 10 ms poll.
            // A real return passes through centre. Never promote a bad sample to full lock.
            if (previous * axis < 0f && Mathf.Abs(axis) > .25f && Mathf.Abs(axis - previous) > .5f) return previous;
            return axis;
        }

        private static float Pedal(short raw)
        {
            return Mathf.InverseLerp(.02f, 1, (raw + 32768f) / 65535f);
        }

        private void ReadButtons(HIDData data, double now, bool complete)
        {
            if (data.buttons == null)
            {
                buttons = default;
                return;
            }

            ulong held = 0;
            ulong presses = 0;
            int last = Math.Min((int)MozaButton.Menu, data.buttons.Length - 1);
            for (int i = 1; i <= last; i++)
            {
                var button = data.buttons[i];
                int number = i;
                if (i >= (int)MozaButton.RightDpadUp && i <= (int)MozaButton.RightDpadLeft)
                {
                    number -= 4;
                }
                if (button.LastPressState())
                {
                    held |= 1UL << number;
                }

                int release = button.startValue ? 1 : 0;
                if (complete && button.changeNum > release)
                {
                    presses |= 1UL << number;
                }
            }
            if (data.leftRocker5_8.rockerDatas?.Length > 0)
            {
                held |= Direction(data.leftRocker5_8.LastDir());
            }
            if (data.rightRocker9_12.rockerDatas?.Length > 0)
            {
                held |= Direction(data.rightRocker9_12.LastDir());
            }
            if (buttons.Fresh)
            {
                buttons.Presses |= presses | (held & ~buttons.Down);
            }
            else
            {
                buttons.Presses = 0;
            }

            buttons.Down = held;
            buttons.Received = now;
        }

        private static ulong Direction(ROCKEREDIR value)
        {
            const ulong up = 1UL << (int)MozaButton.DpadUp;
            const ulong down = 1UL << (int)MozaButton.DpadDown;
            const ulong left = 1UL << (int)MozaButton.DpadLeft;
            const ulong right = 1UL << (int)MozaButton.DpadRight;
            return value switch
            {
                ROCKEREDIR.UP => up,
                ROCKEREDIR.RIGHT => right,
                ROCKEREDIR.DOWM => down,
                ROCKEREDIR.LEFT => left,
                ROCKEREDIR.LEFTUP => left | up,
                ROCKEREDIR.LEFTDOWM => left | down,
                ROCKEREDIR.RIGHTUP => right | up,
                ROCKEREDIR.RIGHTDOWM => right | down,
                _ => 0
            };
        }
#endif
    }
}
