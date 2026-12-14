using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Hardware.Editor
{
    // Offline regression: never installs the SDK or opens the production memory map.
    public static class UniversityStationChecks
    {
        public static string Run()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play first.");
            var checks = new List<object>();
            void C(string name, bool pass) => checks.Add(new { name, pass });
            var root = new GameObject("Offline station regression") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var station = root.AddComponent<UniversityStation>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var receiver = typeof(UniversityStation).GetField("receiver", flags);
                var next = typeof(UniversityStation).GetField("nextReceiverCheck", flags);
                var query = typeof(UniversityStation).GetMethod("ReceiverAvailable", flags);
                bool Available() => (bool)query.Invoke(station, new object[] { "TerraDrive_NoPhysicalReceiver_QA" });
                receiver.SetValue(station, Process.GetCurrentProcess());
                next.SetValue(station, 0d);
                C("live pinned process available", Available());
                C("live cached process available", Available());
                ((Process)receiver.GetValue(station)).Dispose();
                receiver.SetValue(station, null);
                string exe = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "WindowsPowerShell/v1.0/powershell.exe");
                var child = Process.Start(new ProcessStartInfo(exe, "-NoProfile -NonInteractive -Command exit 0")
                    { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                try
                {
                    if (!child.WaitForExit(5000)) throw new TimeoutException("Offline child did not exit.");
                    receiver.SetValue(station, child);
                    next.SetValue(station, 0d);
                    C("exited pinned receiver unavailable on probe", !Available());
                    C("exited pinned receiver stays unavailable between probes", !Available());
                    C("original receiver stays pinned until session reset", ReferenceEquals(receiver.GetValue(station), child));
                    typeof(UniversityStation).GetMethod("ForgetReceiver", flags).Invoke(station, null);
                    C("session reset forgets receiver", receiver.GetValue(station) == null && (double)next.GetValue(station) == 0d);
                    C("missing receiver unavailable after reset", !Available());
                    C("missing receiver stays unavailable between probes", !Available());
                }
                finally { child.Dispose(); }
                var profile = new UniversityStationProfile();
                C("empty computer approval denied", !profile.IsApprovedComputer(System.Environment.MachineName));
                profile.approvedComputer = " QA-STATION ";
                C("computer approval exact and case insensitive", profile.IsApprovedComputer("qa-station") && !profile.IsApprovedComputer("other"));
                var force = new StationForceFeedback();
                C("FFB defaults off", !force.IsApproved);
                force.operatorApproved = true;
                force.maximumFraction = float.NaN;
                C("FFB NaN denied", !force.IsApproved);
                force.maximumFraction = .11f;
                C("FFB excessive fraction denied", !force.IsApproved);
                var motion = new StationMotion { operatorApproved = true, transport = _4DOF.MotionTelemetrySender.MapName };
                C("incomplete platform approval denied", !motion.IsApproved);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            bool passed = checks.TrueForAll(c => (bool)c.GetType().GetProperty("pass").GetValue(c));
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(new { status = passed ? "PASS" : "FAIL", checks, physicalOutputsActivated = false }, Newtonsoft.Json.Formatting.Indented);
            Directory.CreateDirectory(SimulatorPreparationChecks.Dir);
            File.WriteAllText(SimulatorPreparationChecks.Dir + "/station-regression.json", json);
            return json;
        }
    }
}
