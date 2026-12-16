using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace TerraDrive.Hardware
{
    [Serializable] public sealed class StationTestReceipt
    {
        public string configurationHash, machineHash, receiverHash, operatorName, testedUtc;
        public string movementObservation, stopObservation, externalSafetyObservation;
        public int successfulTrials, stopsObserved;
        public long writes;
        public double activeSeconds;
        public bool Valid(string configuration, string machine, string receiver) =>
            configurationHash == configuration && machineHash == machine && !string.IsNullOrEmpty(machine) &&
            receiverHash == receiver && successfulTrials > 0 && stopsObserved > 0 && writes > 1 && activeSeconds >= .5 &&
            !string.IsNullOrWhiteSpace(operatorName) && !string.IsNullOrWhiteSpace(movementObservation) &&
            !string.IsNullOrWhiteSpace(stopObservation) && !string.IsNullOrWhiteSpace(externalSafetyObservation);
    }
    [Serializable] public sealed class StationApprovalFile
    {
        public int schema = 2;
        public StationTestReceipt forceFeedback, motion;
    }
    public sealed class StationApprovalStore
    {
        [Serializable] sealed class ConfigurationFile
        {
            public int schema = 2;
            [NonSerialized] public StationForceFeedback forceFeedback;
            public StationMotion motion;
            public StationControls controls;
        }
        public string ConfigurationPath { get; }
        public string ReceiptPath { get; }
        public string MachineHash { get; }
        public UniversityStationProfile Configuration { get; private set; }
        public StationApprovalFile Approvals { get; private set; } = new StationApprovalFile();
        public string Error { get; private set; }
        public StationApprovalStore(string configurationPath, string receiptPath, string machineIdentity)
        {
            ConfigurationPath = configurationPath; ReceiptPath = receiptPath;
            MachineHash = string.IsNullOrWhiteSpace(machineIdentity) || machineIdentity == SystemInfo.unsupportedIdentifier
                ? null : Hash(machineIdentity);
        }
        public void Load()
        {
            Configuration = new UniversityStationProfile { schema = 2, forceFeedback = new StationForceFeedback(), motion = new StationMotion { transport = _4DOF.MotionTelemetrySender.MapName } };
            try
            {
                if (File.Exists(ConfigurationPath))
                {
                    var read = JsonUtility.FromJson<UniversityStationProfile>(File.ReadAllText(ConfigurationPath));
                    if (read == null || read.schema < 1 || read.schema > 2) throw new FormatException("Unknown hardware configuration schema");
                    read.forceFeedback ??= new StationForceFeedback(); read.motion ??= new StationMotion();
                    read.motion.channels ??= StationChannel.Legacy(); read.schema = 2;
                    Configuration = read;
                }
                if (!StationChannelProcessor.Valid(Configuration.motion.channels)) throw new FormatException("Invalid six-channel mapping");
                if (File.Exists(ReceiptPath))
                {
                    Approvals = JsonUtility.FromJson<StationApprovalFile>(File.ReadAllText(ReceiptPath));
                    if (Approvals == null || Approvals.schema != 2) throw new FormatException("Invalid approval receipt");
                }
                Error = null;
            }
            catch (Exception e) { Error = e.Message; Approvals = new StationApprovalFile(); }
        }
        // A changed signal convention requires a real operator recheck; old receipts
        // cannot silently authorize this newly conditioned stream.
        public string ConfigurationHash(bool motion) => Hash(motion ? "DUSTBOUND.Motion.v1:" + JsonUtility.ToJson(Configuration.motion) : JsonUtility.ToJson(Configuration.forceFeedback));
        public bool Approved(bool motion, string receiverHash = "") => motion && Error == null &&
            (motion ? Approvals.motion : Approvals.forceFeedback)?.Valid(ConfigurationHash(motion), MachineHash, receiverHash) == true;
        public static string Hash(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? ""))).Replace("-", "");
        }
        public static string HashFile(string path)
        {
            using var sha = SHA256.Create(); using var file = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        }
        public static void AtomicWrite(string path, string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { var bytes = Encoding.UTF8.GetBytes(json); stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
        public void SaveConfiguration()
        {
            if (!StationChannelProcessor.Valid(Configuration.motion.channels))
                throw new InvalidOperationException("Invalid channel mapping");
            var file = new ConfigurationFile { forceFeedback = Configuration.forceFeedback, motion = Configuration.motion,
                controls = Configuration.controls?.useFileCalibration == true ? Configuration.controls : null };
            AtomicWrite(ConfigurationPath, JsonUtility.ToJson(file, true));
            Error = null;
        }
        public void Approve(bool motion, StationTestReceipt evidence, string receiverHash = "")
        {
            if (!motion) throw new InvalidOperationException(TerraDrive.Input.Moza.ForceFeedbackPolicy.Reason);
            if (motion ? !StationChannelProcessor.Valid(Configuration.motion.channels) || Configuration.motion.transport != _4DOF.MotionTelemetrySender.MapName ||
                string.IsNullOrWhiteSpace(Configuration.motion.controller) || string.IsNullOrWhiteSpace(Configuration.motion.profile) ||
                string.IsNullOrWhiteSpace(Configuration.motion.softwareVersion) || string.IsNullOrWhiteSpace(Configuration.motion.receiverProcessName) || string.IsNullOrWhiteSpace(receiverHash)
                : !float.IsFinite(Configuration.forceFeedback.maximumFraction) || Configuration.forceFeedback.maximumFraction <= 0 || Configuration.forceFeedback.maximumFraction > .1f)
                throw new InvalidOperationException("Invalid or incomplete output parameters");
            evidence.configurationHash = ConfigurationHash(motion); evidence.machineHash = MachineHash;
            evidence.receiverHash = receiverHash; evidence.testedUtc = DateTime.UtcNow.ToString("O");
            if (!evidence.Valid(evidence.configurationHash, MachineHash, receiverHash)) throw new InvalidOperationException("Completed live trial and operator observations required");
            SaveConfiguration();
            var next = JsonUtility.FromJson<StationApprovalFile>(JsonUtility.ToJson(Approvals));
            var sealedEvidence = JsonUtility.FromJson<StationTestReceipt>(JsonUtility.ToJson(evidence));
            if (motion) next.motion = sealedEvidence; else next.forceFeedback = sealedEvidence;
            AtomicWrite(ReceiptPath, JsonUtility.ToJson(next, true));
            Approvals = next; Error = null;
        }
        public void Revoke(bool motion)
        {
            var next = JsonUtility.FromJson<StationApprovalFile>(JsonUtility.ToJson(Approvals));
            if (motion) next.motion = null; else next.forceFeedback = null;
            Approvals = next;
            AtomicWrite(ReceiptPath, JsonUtility.ToJson(next, true));
        }
    }
}
