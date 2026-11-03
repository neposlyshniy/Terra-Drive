#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace TerraDrive.Motion.Windows
{
    /// <summary>
    /// Single writer, RAM-backed TEST maps only. Unity publishes value snapshots to a small mailbox;
    /// all OS handles, mutex operations and mapped-memory accesses belong to the worker thread.
    /// </summary>
    public sealed class WindowsTestMotionSender
    {
        private static readonly object Ownership = new();
        private static WindowsTestMotionSender owner;
        public static bool HasActiveOwner { get { lock (Ownership) return owner != null; } }
        public static long OpenAttempts { get; private set; }
        public static string LastOpenedTestChannel { get; private set; }
        private readonly object mailbox = new();
        private ManualResetEvent stop;
        private Thread thread;
        private MotionFrame latest;
        private bool inputAllowed;
        private double inputMaximumAge;
        private volatile bool completed;
        private TestTransportSnapshot snapshot;
        private string name;
        private int rate;
        private double maximumAge;

        public bool Completed => completed;
        public TestTransportSnapshot Snapshot { get { lock (mailbox) return snapshot; } }
        public string Channel => name;

        public bool Start(string channel, int hz, double age, out string error)
        {
            if (thread != null) { error = "Use a new sender instance for each explicit restart."; return false; }
            if (!TestSharedMemoryProtocol.Validate(channel, hz, age, out error)) return false;
            lock (Ownership)
            {
                if (owner != null) { error = "Another in-process test sender is running or still closing."; return false; }
                owner = this;
            }
            name = channel; rate = hz; maximumAge = age; inputMaximumAge = age;
            SetSnapshot(TestSenderState.Starting, default, default, default, 0, 0, 0, 0, 0, 0, 0, double.PositiveInfinity, null);
            try { stop = new ManualResetEvent(false); thread = new Thread(Run) { IsBackground = true, Name = "Terra Drive TEST shared-memory writer" }; thread.Start(); }
            catch (Exception exception)
            {
                lock (Ownership) { if (owner == this) owner = null; }
                completed = true; stop?.Dispose(); error = exception.Message; return false;
            }
            return true;
        }

        public void Submit(MotionFrame frame, bool allowed, double sourceMaximumAge)
        {
            lock (mailbox)
            {
                latest = frame; inputAllowed = allowed;
                inputMaximumAge = MotionChannels.Finite(sourceMaximumAge) && sourceMaximumAge > 0
                    ? Math.Min(maximumAge, sourceMaximumAge) : 0;
            }
        }

        public void Suspend() { lock (mailbox) { inputAllowed = false; latest = default; } }

        /// <summary>No Join, OS wait, map operation or process launch on the Unity thread.</summary>
        public void RequestStop()
        {
            Suspend();
            try { stop?.Set(); } catch (ObjectDisposedException) { }
        }

        private void Run()
        {
            MemoryMappedFile dataMap = null, diagnosticMap = null;
            MemoryMappedViewAccessor data = null, diagnostic = null;
            Mutex sync = null, writer = null;
            bool writerOwned = false, previousActive = false;
            long sequence = 0, activeWrites = 0, readBaseline = 0;
            var packet = new double[6];
            MotionChannels sent = default, received = default;
            double sendHz = 0, receiveHz = 0;
            long rateWrites = 0;
            long previousReceiverTicks = 0;
            double receiverObservedAt = double.NegativeInfinity;
            double rateAt = MotionClock.Now;
            TestSenderState state = TestSenderState.WaitingForData;
            string failure = null;
            try
            {
                // Validate again at the only location which can open a map.
                if (!TestSharedMemoryProtocol.Validate(name, rate, maximumAge, out var invalid)) throw new ArgumentException(invalid);
                writer = new Mutex(false, name + TestSharedMemoryProtocol.WriterSuffix);
                try { writerOwned = writer.WaitOne(0); } catch (AbandonedMutexException) { writerOwned = true; }
                if (!writerOwned) throw new InvalidOperationException("Another process owns this TEST writer channel.");
                sync = new Mutex(false, name + TestSharedMemoryProtocol.SyncSuffix);
                lock (Ownership) { OpenAttempts++; LastOpenedTestChannel = name; }
                // CreateNew refuses to overwrite an unknown/still-held map, even in the test namespace.
                dataMap = MemoryMappedFile.CreateNew(name, TestSharedMemoryProtocol.PayloadBytes);
                diagnosticMap = MemoryMappedFile.CreateNew(name + TestSharedMemoryProtocol.DiagnosticSuffix, TestSharedMemoryProtocol.DiagnosticBytes);
                data = dataMap.CreateViewAccessor(0, 48, MemoryMappedFileAccess.ReadWrite);
                diagnostic = diagnosticMap.CreateViewAccessor(0, 256, MemoryMappedFileAccess.ReadWrite);
                diagnostic.Write(4, TestSharedMemoryProtocol.Version);
                diagnostic.Write(8, 48); diagnostic.Write(12, 6);
                diagnostic.Write(16, BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0));
                diagnostic.Write(40, Stopwatch.Frequency);
                diagnostic.Write(240, 64); diagnostic.Write(244, 1);
                diagnostic.Write(0, TestSharedMemoryProtocol.Magic); // ready marker written last
                long period = Stopwatch.Frequency / rate, nextTick = Stopwatch.GetTimestamp();
                while (!stop.WaitOne(0))
                {
                    long nowTicks = Stopwatch.GetTimestamp();
                    if (nowTicks < nextTick)
                    {
                        int wait = (int)Math.Max(1, Math.Ceiling((nextTick - nowTicks) * 1000d / Stopwatch.Frequency));
                        if (stop.WaitOne(wait)) break;
                        continue;
                    }
                    nextTick += period;
                    if (nextTick < nowTicks - period) nextTick = nowTicks + period; // no burst of catch-up packets
                    MotionFrame frame; bool allowed; double age;
                    lock (mailbox) { frame = latest; allowed = inputAllowed; age = inputMaximumAge; }
                    bool active = allowed && frame.IsFreshAt(MotionClock.Now, age);
                    state = active ? TestSenderState.Sending : TestSenderState.Inactive;
                    bool held = TryLock(sync);
                    if (held)
                    {
                        try
                        {
                            // A pause may have arrived while this worker was waiting to enter the transaction.
                            lock (mailbox) { if (!inputAllowed) active = false; }
                            state = active ? TestSenderState.Sending : TestSenderState.Inactive;
                            if (active || previousActive || sequence == 0)
                            {
                                sent = active ? frame.Filtered : default;
                                TestSharedMemoryProtocol.Copy(sent, packet);
                                data.WriteArray(0, packet, 0, 6);
                                diagnostic.WriteArray(80, packet, 0, 6); // intended tuple: receiver compares independently
                                diagnostic.Write(24, ++sequence);
                                if (active) activeWrites++;
                            }
                            previousActive = active;
                            diagnostic.Write(32, Stopwatch.GetTimestamp());
                            diagnostic.Write(48, active ? 1 : 0); diagnostic.Write(52, (int)state);
                            diagnostic.Write(56, active ? frame.Sequence : 0);
                            // Cross-process Stopwatch epochs differ (Unity Mono vs Windows .NET).
                            // Export an age, never an absolute timestamp from this process clock.
                            diagnostic.Write(64, active ? Math.Max(0, MotionClock.Now - frame.Timestamp) : 0); diagnostic.Write(72, age);
                            long ack = diagnostic.ReadInt64(128), receiverTicks = diagnostic.ReadInt64(136);
                            long reads = diagnostic.ReadInt64(144), mismatch = diagnostic.ReadInt64(152), invalidReads = diagnostic.ReadInt64(160);
                            if (receiverTicks != 0 && receiverTicks != previousReceiverTicks)
                            { previousReceiverTicks = receiverTicks; receiverObservedAt = MotionClock.Now; }
                            double rxAge = MotionClock.Now - receiverObservedAt;
                            var rx = receiverTicks == 0 ? TestReceiverState.NotConnected
                                : rxAge > 1 ? TestReceiverState.Stale : (TestReceiverState)diagnostic.ReadInt32(168);
                            received = new MotionChannels(diagnostic.ReadDouble(176), diagnostic.ReadDouble(184), diagnostic.ReadDouble(192),
                                diagnostic.ReadDouble(200), diagnostic.ReadDouble(208), diagnostic.ReadDouble(216));
                            double now = MotionClock.Now, elapsed = now - rateAt;
                            if (elapsed >= 1)
                            { sendHz = rateWrites / elapsed; receiveHz = (reads - readBaseline) / elapsed; rateWrites = 0; readBaseline = reads; rateAt = now; }
                            if (active) rateWrites++;
                            SetSnapshot(state, rx, sent, received, activeWrites, ack, reads, mismatch, invalidReads, sendHz, receiveHz, rxAge,
                                active ? null : allowed ? "Telemetry invalid or expired; payload inactive." : "Source suspended / not ready; payload inactive.");
                        }
                        finally { sync.ReleaseMutex(); }
                    }
                }
            }
            catch (Exception exception) { failure = exception.GetType().Name + ": " + exception.Message; }
            finally
            {
                // Single diagnostic invalidation, never a promise of an equipment stop.
                bool finalLock = false;
                try
                {
                    if (data != null && diagnostic != null && sync != null && (finalLock = TryLock(sync)))
                    {
                        Array.Clear(packet, 0, packet.Length); data.WriteArray(0, packet, 0, 6); diagnostic.WriteArray(80, packet, 0, 6);
                        diagnostic.Write(24, ++sequence); diagnostic.Write(32, Stopwatch.GetTimestamp());
                        diagnostic.Write(48, 0); diagnostic.Write(52, (int)(failure == null ? TestSenderState.Stopped : TestSenderState.Faulted));
                        diagnostic.Write(56, 0L); diagnostic.Write(64, 0d);
                    }
                }
                catch (Exception exception) { failure ??= exception.GetType().Name + ": " + exception.Message; }
                finally { if (finalLock) { try { sync.ReleaseMutex(); } catch (Exception exception) { failure ??= exception.Message; } } }
                DisposeQuietly(data); DisposeQuietly(diagnostic); DisposeQuietly(dataMap); DisposeQuietly(diagnosticMap); DisposeQuietly(sync);
                if (writerOwned) { try { writer.ReleaseMutex(); } catch (Exception exception) { failure ??= exception.Message; } }
                DisposeQuietly(writer);
                var last = Snapshot;
                SetSnapshot(failure == null ? TestSenderState.Stopped : TestSenderState.Faulted, last.Receiver, default, last.Received,
                    last.Writes, last.AcknowledgedSequence, last.ReceiverReads, last.Mismatches, last.InvalidReads, 0, 0, last.ReceiverAge, failure);
                lock (Ownership) { if (owner == this) owner = null; }
                completed = true; stop.Dispose();
            }
        }

        private static bool TryLock(Mutex mutex)
        { try { return mutex.WaitOne(0); } catch (AbandonedMutexException) { return true; } }
        private static void DisposeQuietly(IDisposable resource) { try { resource?.Dispose(); } catch (Exception) { } }

        private void SetSnapshot(TestSenderState state, TestReceiverState receiver, MotionChannels sent, MotionChannels received,
            long writes, long ack, long reads, long mismatch, long invalid, double hz, double rxHz, double age, string error)
        { lock (mailbox) snapshot = new TestTransportSnapshot(state, receiver, sent, received, writes, ack, reads, mismatch, invalid, hz, rxHz, age, error); }
    }
}
#endif
