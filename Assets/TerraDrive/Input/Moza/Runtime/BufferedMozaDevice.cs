#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System;
using System.Threading;
using TerraDrive.Motion;

namespace TerraDrive.Input.Moza
{
    /// <summary>
    /// Read-only SDK acquisition, independent of Unity rendering/physics frequency.
    /// All native calls, including install/remove, stay on the same thread.
    /// Consumers only copy completed samples; reading the cache never renews its timestamp.
    /// </summary>
    public sealed class BufferedMozaDevice : IMozaInputDevice, IMozaButtonDevice
    {
        private readonly IMozaSdkApi api;
        private static readonly object acquisitionGate = new();
        private readonly object sync = new();
        private readonly ManualResetEvent stop = new(false);
        private Thread thread;
        private bool started, stopped;
        private MozaSample sample;
        private MozaButtonFrame buttons;
        private ulong pressedLow, pressedHigh;
        private MozaDeviceState state;
        private string error, counts = "unavailable", steering = "SDK acquisition starting";
        private double readMilliseconds;
        private long polls;
        public BufferedMozaDevice(IMozaSdkApi api) => this.api = api ?? throw new ArgumentNullException(nameof(api));
        public bool IsStarted { get { lock (sync) return started && !stopped; } }
        public MozaDeviceState State { get { lock (sync) return state; } }
        public string Error { get { lock (sync) return error; } }
        public string AxisCounts { get { lock (sync) return counts; } }
        public string SteeringStatus { get { lock (sync) return steering; } }
        public string Diagnostics { get { lock (sync) return $"background 100 Hz target, reads {polls}, last call {readMilliseconds:F1} ms"; } }
        public MozaButtonFrame Buttons { get { lock (sync) return buttons; } }

        public bool Start()
        {
            lock (sync)
            {
                if (stopped) return false;
                if (started) return true;
                started = true;
                state = MozaDeviceState.Ready;
                thread = new Thread(Run) { IsBackground = true, Name = "Terra Drive MOZA input" };
                thread.Start();
                return true;
            }
        }

        public MozaSample Poll(double now) { lock (sync) return stopped ? default : sample; }

        // Called once by the Unity Update owner. Short button presses between rendered
        // frames are latched; all menu/seat consumers then see that same published frame.
        public MozaButtonFrame CaptureButtons()
        {
            lock (sync)
            {
                var b = buttons;
                var result = new MozaButtonFrame(b.Low, b.High, b.Sequence, b.Timestamp, b.Valid, pressedLow, pressedHigh);
                pressedLow = pressedHigh = 0;
                return result;
            }
        }

        private void Run()
        {
            var device = new WindowsMozaDevice(api);
            bool ownsAcquisition = false;
            try
            {
                // A previous scene may still be completing a native read/remove call.
                // Serialize entire SDK lifetimes off the render thread, rather than
                // treating a normal slow cleanup as a permanent hardware failure.
                while (!stop.WaitOne(0))
                    if (Monitor.TryEnter(acquisitionGate, 20)) { ownsAcquisition = true; break; }
                if (!ownsAcquisition) return;
                if (!device.Start()) return;
                while (!stop.WaitOne(0))
                {
                    double before = MotionClock.Now;
                    var next = device.Poll(before);
                    double duration = (MotionClock.Now - before) * 1000;
                    lock (sync)
                    {
                        if (stopped) break;
                        sample = next;
                        state = device.State;
                        error = device.Error;
                        counts = device.AxisCounts;
                        steering = device.SteeringStatus;
                        readMilliseconds = duration;
                        polls++;
                        if (!next.Connected)
                        {
                            buttons = default;
                            pressedLow = pressedHigh = 0;
                        }
                        else if (device.Buttons.Sequence > buttons.Sequence)
                        {
                            buttons = device.Buttons;
                            pressedLow |= buttons.PressedLow;
                            pressedHigh |= buttons.PressedHigh;
                        }
                    }
                    if (!device.IsStarted) break;
                    // Bound polling cost; no spin loop or Unity API on the acquisition thread.
                    stop.WaitOne(Math.Max(1, 10 - (int)Math.Min(9, duration)));
                }
            }
            catch (Exception exception)
            {
                lock (sync) error = "MOZA acquisition: " + exception.Message;
            }
            finally
            {
                device.Dispose();
                lock (sync)
                {
                    if (device.Error != null) error = device.Error;
                    state = device.State == MozaDeviceState.Stopped ? MozaDeviceState.Stopped : device.State;
                    sample = default; buttons = default;
                    pressedLow = pressedHigh = 0;
                    started = false;
                }
                if (ownsAcquisition) Monitor.Exit(acquisitionGate);
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (stopped) return;
                stopped = true;
                sample = default; buttons = default;
                pressedLow = pressedHigh = 0;
            }
            stop.Set();
            // Never abort a native read or remove the SDK from another thread.
            // A hung SDK cannot authorize driving from a cached sample or start a second owner.
            if (thread != null && !thread.Join(200))
            {
                lock (sync) error = "Previous SDK call/cleanup is still completing. Commands cleared; a new session waits for exclusive ownership.";
            }
        }
    }
}
#endif
