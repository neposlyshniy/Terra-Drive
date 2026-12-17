using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace _4DOF
{
    public sealed class MotionTelemetrySender : IDisposable
    {
        public const string MapName = "2DOFMemoryDataGrabber";
        public const int SendIntervalMs = 20;
        public const int PayloadBytes = sizeof(double) * MotionTelemetryData.ChannelCount;
        public MotionTelemetryData Data { get; } = new MotionTelemetryData();
        public bool RequireFreshSamples { get; set; } = true;
        public bool WorkerAlive => worker != null && worker.IsAlive;
        public bool IsSending => running && WorkerAlive;
        public bool ChannelConflict => conflict;
        public string LastError => error;
        public long PacketsWritten => Interlocked.Read(ref packets);

        private readonly string channel;
        private readonly object sample = new object ();
        private Thread worker;
        private volatile bool running;
        private volatile bool conflict;
        private volatile string error;
        private long packets;
        private double sampledAt;
        private double lifetime;
        public MotionTelemetrySender() : this(MapName)
        {
        }

        private MotionTelemetrySender(string name)
        {
            channel = name;
        }

        public static MotionTelemetrySender CreateDiagnosticSender(string name)
        {
            const string prefix = "TerraDrive_XDOF_AUDIT_";
            if (name == null || !name.StartsWith(prefix, StringComparison.Ordinal) ||
                    !Guid.TryParseExact(name.Substring(prefix.Length), "N", out _))
            {
                throw new ArgumentException("Expected a private audit channel.", nameof(name));
            }
            return new MotionTelemetrySender(name);
        }

        public void Publish(float pitch, float roll, float yaw, float surge, float sway, float heave, double timestamp,
            double ttl)
        {
            if (!double.IsFinite(timestamp) || !double.IsFinite(ttl) || ttl <= 0)
            {
                throw new ArgumentException("Invalid sample time.");
            }

            lock (sample)
            {
                Data.Set(pitch, roll, yaw, surge, sway, heave);
                sampledAt = timestamp;
                lifetime = ttl;
            }
        }

        public void Start()
        {
#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
            if (channel == MapName)
            {
                error = "Real motion requires a Windows player.";
                return;
            }

#endif
            if (WorkerAlive)
            {
                return;
            }
            error = null;
            conflict = false;
            running = true;
            Interlocked.Exchange(ref packets, 0);
            try
            {
                worker = new Thread(Send)
                {
                    IsBackground = true,
                    Name = "4DOF"
                };
                worker.Start();
            }
            catch (Exception e)
            {
                error = e.Message;
                running = false;
            }
        }

        public void Stop()
        {
            running = false;
            if (WorkerAlive && !worker.Join(200))
            {
                error = "Writer is still closing.";
            }
        }

        public void Dispose() => Stop();
        private MemoryMappedFile Open()
        {
            try
            {
                return MemoryMappedFile.OpenExisting(channel, MemoryMappedFileRights.ReadWrite);
            }
            catch (FileNotFoundException)
            {
                return MemoryMappedFile.CreateOrOpen(channel, PayloadBytes);
            }
        }

        private bool Unchanged(MemoryMappedViewAccessor view, double[] expected, double[] actual)
        {
            view.ReadArray(0, actual, 0, actual.Length);
            for (int i = 0; i < actual.Length; i++)
            {
                if (!actual[i].Equals(expected[i]))
                {
                    conflict = true;
                    error = "Another writer changed the channel.";
                    return false;
                }
            }
            return true;
        }

        private bool ReadSample(double[] values)
        {
            lock (sample)
            {
                double age = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency - sampledAt;
                if ((RequireFreshSamples || channel == MapName) && (age < 0 || age > lifetime))
                {
                    error = "Sample expired.";
                    return false;
                }
                if (!Data.TryCopyFinite(values))
                {
                    error = "Invalid motion sample.";
                    return false;
                }
                return true;
            }
        }

        private void Send()
        {
            try
            {
                string key = channel + "_Writer";
                if (channel == MapName)
                {
                    key = "TerraDrive_XDOF_ProductionWriter";
                }

                using var lease = new Mutex(false, key, out bool created);
                if (!created)
                {
                    conflict = true;
                    error = "Another writer owns the channel.";
                    return;
                }

                using var file = Open();
                using var view = file.CreateViewAccessor(0, PayloadBytes);
                WritePackets(view);
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            finally
            {
                running = false;
            }
        }

        private void WritePackets(MemoryMappedViewAccessor view)
        {
            var values = new double[MotionTelemetryData.ChannelCount];
            var previous = new double[values.Length];
            view.ReadArray(0, values, 0, values.Length);
            try
            {
                Thread.Sleep(SendIntervalMs);
                while (running && Unchanged(view, values, previous) && ReadSample(values))
                {
                    view.WriteArray(0, values, 0, values.Length);
                    Interlocked.Increment(ref packets);
                    Thread.Sleep(SendIntervalMs);
                }
            }
            finally
            {
                if (PacketsWritten > 0 && !conflict && Unchanged(view, values, previous))
                {
                    Array.Clear(values, 0, values.Length);
                    view.WriteArray(0, values, 0, values.Length);
                    view.Flush();
                }
            }
        }
    }
}
