using System;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Diagnostics;

namespace _4DOF
{
    /// <summary>Imported X-DOF format: six doubles, no header/acknowledgement.
    /// Not started by Terra Drive. An open map does not prove a receiver exists.</summary>
    public sealed class MotionTelemetrySender : IDisposable
    {
        public const string MapName = "2DOFMemoryDataGrabber";
        public const int SendIntervalMs = 20;
        public const int PayloadBytes = sizeof(double) * MotionTelemetryData.ChannelCount;
        public MotionTelemetryData Data { get; } = new MotionTelemetryData();
        public bool WorkerAlive { get { lock(_lifecycle) return _thread != null && _thread.IsAlive; } }
        public bool IsSending => _running && _thread != null && _thread.IsAlive;
        public bool SharedMemoryOpened => _opened;
        public string LastError => _error;
        public string Channel => _channel;
        public long PacketsWritten => Interlocked.Read(ref _packets);
        private readonly string _channel;
        private readonly object _lifecycle = new object();
        private Thread _thread;
        private volatile bool _running, _opened;
        private volatile string _error;
        private long _packets;
        private readonly object _sampleGate=new object();
        private double _sampleTime,_sampleTtl;
        public bool RequireFreshSamples {get;set;}
        /// <summary>Timestamp must use Stopwatch seconds, never Unity scaled time.</summary>
        public void Publish(float pitch,float roll,float yaw,float surge,float sway,float heave,double timestamp,double ttl)
        {
            if(double.IsNaN(timestamp)||double.IsInfinity(timestamp)||double.IsNaN(ttl)||double.IsInfinity(ttl)||ttl<=0)throw new ArgumentException("Invalid sample freshness");
            lock(_sampleGate){Data.Set(pitch,roll,yaw,surge,sway,heave);_sampleTime=timestamp;_sampleTtl=ttl;}
        }

        public MotionTelemetrySender() : this(MapName) { }
        private MotionTelemetrySender(string channel) => _channel = channel;

        /// <summary>Same 48-byte writer on an isolated GUID-named channel only.
        /// This factory cannot open the platform channel.</summary>
        public static MotionTelemetrySender CreateDiagnosticSender(string channel)
        {
            const string prefix = "TerraDrive_XDOF_AUDIT_";
            if (channel == null || !channel.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(channel.Substring(prefix.Length), "N", out _))
                throw new ArgumentException("A private TerraDrive_XDOF_AUDIT_<GUID> channel is required.", nameof(channel));
            return new MotionTelemetrySender(channel);
        }

        public void Start()
        {
            lock (_lifecycle)
            {
                if (_thread != null && _thread.IsAlive) return;
                _error = null; _opened = false; _running = true; Interlocked.Exchange(ref _packets, 0);
                _thread = new Thread(Loop) { IsBackground = true, Name = "4DOF telemetry sender" };
                try { _thread.Start(); }
                catch (Exception e) { _running = false; _thread = null; _error = e.GetType().Name + ": " + e.Message; }
            }
        }

        /// <summary>Retains the imported final-zero packet. This is NOT a certified
        /// physical stop or a guarantee of smooth platform movement.</summary>
        public void Stop()
        {
            lock (_lifecycle)
            {
                _running = false;
                if (_thread == null) return;
                if (_thread.Join(SendIntervalMs * 10)) _thread = null;
                else _error = "Sender is still closing; another worker will not be started.";
            }
        }
        public void Dispose() => Stop();

        private void Loop()
        {
            MemoryMappedFile file = null; MemoryMappedViewAccessor accessor = null;
            var buffer = new double[MotionTelemetryData.ChannelCount];
            try
            {
                file = MemoryMappedFile.CreateOrOpen(_channel, PayloadBytes);
                accessor = file.CreateViewAccessor(0, PayloadBytes); _opened = true;
                long period = (long)(Stopwatch.Frequency * (SendIntervalMs / 1000.0));
                long deadline = Stopwatch.GetTimestamp();
                while (_running)
                {
                    lock(_sampleGate)
                    {
                        double age=(double)Stopwatch.GetTimestamp()/Stopwatch.Frequency-_sampleTime;
                        if(RequireFreshSamples&&(_sampleTtl<=0||age<0||age>_sampleTtl))throw new InvalidOperationException("Source sample expired; writer stopped (not a certified physical stop).");
                        if (!Data.TryCopyFinite(buffer)) throw new InvalidOperationException("Non-finite telemetry: publication stopped.");
                    }
                    accessor.WriteArray(0, buffer, 0, buffer.Length);
                    Interlocked.Increment(ref _packets);
                    // Relative Sleep(20) accumulated Windows timer rounding (~33 Hz in audit).
                    // Keep nominal deadlines, skip missed periods, never emit a catch-up burst.
                    deadline += period;
                    long now = Stopwatch.GetTimestamp();
                    if (deadline <= now) deadline = now + period;
                    int wait = (int)Math.Ceiling((deadline - now) * 1000.0 / Stopwatch.Frequency);
                    if (wait > 0) Thread.Sleep(wait);
                }
            }
            catch (Exception e) { _error = e.GetType().Name + ": " + e.Message; }
            finally
            {
                try
                {
                    if (accessor != null) { Array.Clear(buffer, 0, buffer.Length); accessor.WriteArray(0, buffer, 0, buffer.Length); accessor.Flush(); }
                }
                catch (Exception e) { _error = (_error == null ? "" : _error + "; ") + "Final packet: " + e.Message; }
                try { accessor?.Dispose(); file?.Dispose(); }
                catch (Exception e) { _error = (_error == null ? "" : _error + "; ") + "Cleanup: " + e.Message; }
                _opened = false; _running = false;
            }
        }
    }
}
