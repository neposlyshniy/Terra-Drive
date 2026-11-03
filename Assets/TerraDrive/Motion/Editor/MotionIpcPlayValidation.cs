#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Motion.Windows;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Explicit software-only checks against the scene's real Rigidbody source and a separate reader.</summary>
    public static class MotionIpcPlayValidation
    {
        private static MotionTestTransport transport;
        private static VehicleMotionTelemetry source;
        private static readonly List<object> checks = new();
        private static int stage;
        private static double due, deadline;
        private static float priorScale;
        private static bool priorBackground;
        public static string Result { get; private set; } = "Not run";

        public static void Start()
        {
            if (!EditorApplication.isPlaying || transport != null) throw new InvalidOperationException("Enter Play; finish previous check.");
            MotionPreviewSetup.Preflight();
            transport = Object.FindFirstObjectByType<MotionTestTransport>();
            source = transport != null ? transport.source : null;
            if (source == null || transport.Running) { transport = null; throw new InvalidOperationException("An idle scene TEST transport is required."); }
            priorScale = Time.timeScale; priorBackground = Application.runInBackground;
            Time.timeScale = 1; Application.runInBackground = true;
            checks.Clear(); stage = 0; Result = "Checking scene transport, pauses and explicit restart";
            if (!transport.StartTest() || !MotionTestReceiverProcess.Start(transport.ActiveChannel))
            { Finish("FAIL: could not start TEST processes"); return; }
            Delay(2);
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayState;
        }

        private static void Tick()
        {
            if (transport == null || !EditorApplication.isPlaying) { Finish("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            double now = EditorApplication.timeSinceStartup;
            if (now < due) return;
            try
            {
                var s = transport.Diagnostics;
                if (now > deadline) throw new TimeoutException("Scene IPC stage " + stage);
                switch (stage)
                {
                    case 0:
                        if (s.ReceiverReads < 5) return;
                        Check("real Rigidbody source reaches independent receiver", Fresh(s));
                        EditorApplication.isPaused = true; stage++; Delay(0.4); break;
                    case 1:
                        Check("Editor Pause invalidates payload and receiver", Inactive(s));
                        EditorApplication.isPaused = false; stage++; Delay(0.4); break;
                    case 2:
                        Check("Editor resume recovers", Fresh(s));
                        Time.timeScale = 0; stage++; Delay(0.4); break;
                    case 3:
                        Check("timeScale zero invalidates payload", Inactive(s));
                        Time.timeScale = 0.001f; stage++; Delay(0.7); break;
                    case 4:
                        Check("stalled physics expires using real-time clock", !source.Snapshot.Valid && Inactive(s));
                        Time.timeScale = 1; stage++; Delay(0.5); break;
                    case 5:
                        Check("stale source re-primes after resume", Fresh(s));
                        source.StopPreview(); stage++; Delay(0.4); break;
                    case 6:
                        Check("explicit source stop invalidates transport", Inactive(s));
                        source.RestartPreview(); stage++; Delay(0.5); break;
                    case 7:
                        Check("source restart restores six finite channels", Fresh(s));
                        transport.StopTest(); stage++; Delay(0.5); break;
                    case 8:
                        if (transport.Running || MotionTestReceiverProcess.Running) return;
                        var report = Newtonsoft.Json.Linq.JObject.Parse(MotionTestReceiverProcess.ReadReport());
                        Check("explicit transport stop releases sender and receiver observes stop", !WindowsTestMotionSender.HasActiveOwner
                            && (bool)report["senderStopped"] && (long)report["mismatches"] == 0 && (long)report["invalidValues"] == 0);
                        Check("explicit transport restart", transport.StartTest() && MotionTestReceiverProcess.Start(transport.ActiveChannel));
                        stage++; Delay(1.5); break;
                    case 9:
                        if (s.ReceiverReads < 5) return;
                        Check("receiver recovers on a new session", Fresh(s));
                        Finish("PASS"); break;
                }
            }
            catch (Exception exception) { Finish("FAIL: " + exception.Message); }
        }

        private static bool Fresh(TestTransportSnapshot s) => source.Snapshot.Valid && s.State == TestSenderState.Sending
            && s.Receiver == TestReceiverState.Receiving && s.Sent.IsFinite && s.Received.IsFinite && s.Mismatches == 0 && s.InvalidReads == 0;
        private static bool Inactive(TestTransportSnapshot s) => s.State == TestSenderState.Inactive && s.Receiver == TestReceiverState.Inactive
            && Enumerable.Range(0, 6).All(i => s.Sent[i] == 0 && s.Received[i] == 0);
        private static void Check(string name, bool passed)
        { checks.Add(new { name, passed, state = transport.Diagnostics.State.ToString(), receiver = transport.Diagnostics.Receiver.ToString() }); if (!passed) throw new InvalidOperationException(name); }
        private static void Delay(double seconds) { due = EditorApplication.timeSinceStartup + seconds; deadline = due + 15; }
        private static void OnPlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Finish("Interrupted"); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= OnPlayState;
            Time.timeScale = priorScale; Application.runInBackground = priorBackground; EditorApplication.isPaused = false;
            if (status != "PASS") { transport?.StopTest(); MotionTestReceiverProcess.Stop(); source?.RestartPreview(); }
            Result = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, checks, hardware = MotionTelemetryValidation.HardwareAudit() });
            transport = null; source = null;
        }
    }
}
#endif
