using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;

namespace TerraDrive.Motion.Editor
{
    /// <summary>Explicitly starts only the project's independent TEST receiver, never X-DOF.</summary>
    [InitializeOnLoad]
    public static class MotionTestReceiverProcess
    {
        private static Process child;
        public static string ReportPath { get; private set; }
        public static string StopPath { get; private set; }
        public static string Error { get; private set; }
        public static bool Running => child != null && !child.HasExited;
        public static int ProcessId => child?.Id ?? 0;
        static MotionTestReceiverProcess()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.update += ReapExitedProcess;
        }

        private static void ReapExitedProcess()
        {
            if (child == null || !child.HasExited) return;
            try
            {
                if (child.ExitCode != 0) Error = "TEST receiver exited with code " + child.ExitCode;
                string report = ReadReport();
                if (report != null)
                {
                    var result = Newtonsoft.Json.Linq.JObject.Parse(report);
                    if ((string)result["status"] == "Error") Error = "TEST receiver: " + (string)result["error"];
                }
            }
            catch (Exception exception) { Error = "TEST receiver report: " + exception.Message; }
            finally { child.Dispose(); child = null; }
        }

        public static bool Start(string channel, string knownVector = "")
        {
#if UNITY_EDITOR_WIN
            if (!TerraDrive.Motion.Windows.TestSharedMemoryProtocol.ValidateName(channel, out var invalid)) { Error = invalid; return false; }
            if (Running) { Error = "A test receiver is already running."; return false; }
            child?.Dispose(); child = null;
            try
            {
                string directory = Path.GetFullPath("Library/MotionIPC"); Directory.CreateDirectory(directory);
                string id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                ReportPath = Path.Combine(directory, id + ".json"); StopPath = Path.Combine(directory, id + ".stop");
                string script = File.ReadAllText(Path.GetFullPath("Tools/MotionTestReceiver.ps1"));
                using var current = Process.GetCurrentProcess();
                string invocation = "& {\n" + script + "\n} -Channel '" + Quote(channel) + "' -ReportPath '" + Quote(ReportPath)
                    + "' -StopFile '" + Quote(StopPath) + "' -ParentProcessId " + current.Id + " -KnownVector '" + Quote(knownVector) + "'";
                string executable = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System), "WindowsPowerShell/v1.0/powershell.exe");
                child = Process.Start(new ProcessStartInfo(executable, "-NoProfile -NonInteractive -EncodedCommand "
                    + Convert.ToBase64String(Encoding.Unicode.GetBytes(invocation)))
                { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetFullPath(".") });
                Error = null; return child != null;
            }
            catch (Exception exception) { Error = exception.GetType().Name + ": " + exception.Message; return false; }
#else
            Error = "Receiver process requires Windows."; return false;
#endif
        }

        private static string Quote(string value) => value.Replace("'", "''");
        public static void Stop()
        {
            // Cooperative cancellation of our own receiver; no physical command or process termination.
            try { if (Running && !string.IsNullOrEmpty(StopPath)) File.WriteAllText(StopPath, "stop test receiver"); }
            catch (Exception exception) { Error = "TEST receiver cancellation: " + exception.Message; }
        }
        public static string ReadReport() => ReportPath != null && File.Exists(ReportPath) ? File.ReadAllText(ReportPath) : null;
    }
}
