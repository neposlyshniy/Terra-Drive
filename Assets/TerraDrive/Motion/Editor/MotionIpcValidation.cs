#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Linq;
using TerraDrive.Motion.Windows;
using UnityEditor;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Software-only IPC checks. Every OS object is validated against the TEST namespace.</summary>
    [InitializeOnLoad]
    public static class MotionIpcValidation
    {
        private static WindowsTestMotionSender writer;
        private static MemoryMappedFile occupied;
        private static readonly List<object> checks = new();
        private static readonly MotionChannels Known = new(1.25, -2.5, 3.75, 4.125, -5.5, 6.875);
        private static string channel;
        private static int stage;
        private static double due, deadline;
        private static bool feed;
        private static long writesAtInactive, openBefore;
        public static string Result { get; private set; } = "Not run";
        public static string ReceiverReport { get; private set; }

        static MotionIpcValidation() => AssemblyReloadEvents.beforeAssemblyReload += Cancel;

        public static string CheckFormat()
        {
            var list = new List<object>();
            void Check(string name, bool passed) { list.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
            long attempts = WindowsTestMotionSender.OpenAttempts;
            foreach (string forbidden in new[] { "2DOFMemoryDataGrabber", "Global\\2DOFMemoryDataGrabber", "", "OtherChannel", "TerraDrive_4DOF_TEST/unsafe", "TerraDrive_4DOF_TEST_extra\\nested" })
            {
                var denied = new WindowsTestMotionSender();
                Check("deny before open: " + forbidden, !denied.Start(forbidden, 50, 0.25, out _) && WindowsTestMotionSender.OpenAttempts == attempts);
            }
            Check("valid default channel", TestSharedMemoryProtocol.Validate(TestSharedMemoryProtocol.DefaultChannel, 50, 0.25, out _));
            Check("invalid frequency", !TestSharedMemoryProtocol.Validate(TestSharedMemoryProtocol.DefaultChannel, 0, 0.25, out _));
            Check("NaN timeout", !TestSharedMemoryProtocol.Validate(TestSharedMemoryProtocol.DefaultChannel, 50, double.NaN, out _));
            var packed = new double[6]; TestSharedMemoryProtocol.Copy(Known, packed);
            Check("48-byte binary64 payload and channel order", packed.Length * sizeof(double) == 48 && Enumerable.Range(0, 6).All(i => packed[i] == Known[i]));
            Check("source units/sign contract", MotionTelemetryValidation.RunMathChecks().Contains("\"status\":\"PASS\""));
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { status = "PASS", checks = list, payloadBytes = 48, nominalHz = 50 });
        }

        public static void Start()
        {
            if (writer != null) throw new InvalidOperationException("Previous IPC check still running.");
            MotionPreviewSetup.Preflight(); CheckFormat();
            channel = "TerraDrive_4DOF_TEST_QA_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            checks.Clear(); stage = 0; feed = true; ReceiverReport = null; Result = "Checking independent-process IPC";
            writer = new WindowsTestMotionSender();
            if (!writer.Start(channel, 50, 0.15, out var error)) throw new InvalidOperationException(error);
            if (!MotionTestReceiverProcess.Start(channel, "1.25,-2.5,3.75,4.125,-5.5,6.875"))
            { writer.RequestStop(); throw new InvalidOperationException(MotionTestReceiverProcess.Error); }
            due = UnityEditor.EditorApplication.timeSinceStartup + 4; deadline = due + 20;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (writer == null) return;
            if (feed) writer.Submit(new MotionFrame(Known, Known, 101, MotionClock.Now, 0), true, 0.15);
            double now = EditorApplication.timeSinceStartup;
            if (now < due) return;
            try
            {
                var status = writer.Snapshot;
                if (now > deadline) throw new TimeoutException("IPC check stage " + stage);
                switch (stage)
                {
                    case 0:
                        if (status.ReceiverReads < 5) return;
                        Assert("six known doubles received bit-exact in a separate process", status.Mismatches == 0 && status.InvalidReads == 0
                            && Enumerable.Range(0, 6).All(i => BitConverter.DoubleToInt64Bits(status.Received[i]) == BitConverter.DoubleToInt64Bits(Known[i])));
                        var duplicate = new WindowsTestMotionSender(); openBefore = WindowsTestMotionSender.OpenAttempts;
                        Assert("duplicate in-process sender blocked before opening maps", !duplicate.Start(channel + "_duplicate", 50, 0.15, out _) && WindowsTestMotionSender.OpenAttempts == openBefore);
                        long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
                        var frame = new MotionFrame(Known, Known, 102, MotionClock.Now, 0);
                        for (int i = 0; i < 10000; i++) writer.Submit(frame, true, 0.15);
                        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;
                        Assert("mailbox publication has no per-call managed allocation", allocated == 0);
                        feed = false;
                        var invalid = new MotionChannels(double.NaN, 0, 0, 0, 0, 0);
                        writer.Submit(new MotionFrame(invalid, invalid, 103, MotionClock.Now, 0), true, 0.15);
                        stage++; due = now + 0.3; break;
                    case 1:
                        Assert("NaN rejected before payload; receiver sees inactive zeros", status.State == TestSenderState.Inactive && status.InvalidReads == 0
                            && Enumerable.Range(0, 6).All(i => status.Sent[i] == 0 && status.Received[i] == 0));
                        writer.Submit(new MotionFrame(Known, Known, 104, MotionClock.Now, 0), true, 0.15);
                        stage++; due = now + 0.4; break;
                    case 2:
                        Assert("worker detects expiry without Unity updates", status.State == TestSenderState.Inactive && status.Sent.Surge == 0);
                        writesAtInactive = status.Writes;
                        stage++; due = now + 0.3; break;
                    case 3:
                        Assert("expired nonzero tuple is not retransmitted", status.Writes == writesAtInactive && status.Received.Surge == 0);
                        feed = true; stage++; due = now + 0.4; break;
                    case 4:
                        Assert("valid input recovers after invalid/stale data", status.State == TestSenderState.Sending && status.Receiver == TestReceiverState.Receiving && status.Received.Surge == Known.Surge);
                        feed = false; writer.RequestStop(); stage++; due = now + 0.5; break;
                    case 5:
                        if (!writer.Completed || MotionTestReceiverProcess.Running) return;
                        ReceiverReport = MotionTestReceiverProcess.ReadReport();
                        var report = Newtonsoft.Json.Linq.JObject.Parse(ReceiverReport);
                        Assert("receiver validated known tuple, type, size and stop marker", (bool)report["knownVectorSeen"] && (bool)report["formatChecked"]
                            && (bool)report["senderStopped"] && (long)report["mismatches"] == 0 && (long)report["invalidValues"] == 0);
                        Assert("writer lease released after stop", !WindowsTestMotionSender.HasActiveOwner);
                        occupied = MemoryMappedFile.CreateNew(channel + "_occupied", 48);
                        writer = new WindowsTestMotionSender();
                        Assert("fault setup uses test-only name", writer.Start(channel + "_occupied", 50, 0.15, out _));
                        stage++; due = now + 0.3; break;
                    case 6:
                        if (!writer.Completed) return;
                        Assert("mapping collision is caught and reported", status.State == TestSenderState.Faulted && !string.IsNullOrEmpty(status.Error) && !WindowsTestMotionSender.HasActiveOwner);
                        occupied.Dispose(); occupied = null;
                        writer = new WindowsTestMotionSender();
                        Assert("explicit restart after I/O fault", writer.Start(channel + "_occupied", 50, 0.15, out _));
                        feed = true; stage++; due = now + 0.3; break;
                    case 7:
                        Assert("fresh test map works after recovery", status.State == TestSenderState.Sending);
                        feed = false; writer.RequestStop(); stage++; due = now + 0.3; break;
                    case 8:
                        if (!writer.Completed) return;
                        Finish("PASS"); break;
                }
            }
            catch (Exception exception) { Finish("FAIL: " + exception.Message); }
        }

        private static void Assert(string name, bool passed)
        { checks.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick; writer?.RequestStop(); occupied?.Dispose(); occupied = null;
            if (status != "PASS") MotionTestReceiverProcess.Stop();
            Result = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, channel, checks, receiverReport = ReceiverReport,
                lastOpenedTestChannel = WindowsTestMotionSender.LastOpenedTestChannel, hardware = MotionTelemetryValidation.HardwareAudit() });
            writer = null;
        }
        private static void Cancel() { writer?.RequestStop(); occupied?.Dispose(); MotionTestReceiverProcess.Stop(); EditorApplication.update -= Tick; }
    }
}
#endif
