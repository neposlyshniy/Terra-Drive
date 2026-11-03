#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using System;

namespace TerraDrive.Motion.Windows
{
    /// <summary>Test-only namespace. There is deliberately no opt-out or hardware-name override.</summary>
    public static class TestSharedMemoryProtocol
    {
        public const string DefaultChannel = "TerraDrive_4DOF_TEST";
        public const int PayloadBytes = 48, ChannelCount = 6, DiagnosticBytes = 256;
        public const int Magic = 0x54444D32, Version = 1;
        public const string DiagnosticSuffix = "__DIAG", SyncSuffix = "__SYNC", WriterSuffix = "__WRITER";

        public static bool ValidateName(string name, out string error)
        {
            if (name == null || !name.StartsWith(DefaultChannel, StringComparison.Ordinal) || name.Length > 96
                || (name.Length != DefaultChannel.Length && name[DefaultChannel.Length] != '_'))
            { error = "Only TerraDrive_4DOF_TEST or TerraDrive_4DOF_TEST_<ASCII suffix> is allowed."; return false; }
            for (int i = DefaultChannel.Length; i < name.Length; i++)
            {
                char c = name[i];
                if (!(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '_' && c != '-')
                { error = "Test channel suffix must contain only ASCII letters, digits, underscore or hyphen."; return false; }
            }
            error = null; return true;
        }

        public static bool Validate(string name, int rate, double maximumAge, out string error)
        {
            if (!ValidateName(name, out error)) return false;
            if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian)
            { error = "This test transport requires Windows x64 / little-endian."; return false; }
            if (rate < 5 || rate > 100 || !MotionChannels.Finite(maximumAge) || maximumAge < 0.05 || maximumAge > 5)
            { error = "Test settings: rate must be 5..100 Hz and maximum age 0.05..5 seconds."; return false; }
            return true;
        }

        public static void Copy(MotionChannels c, double[] buffer)
        {
            if (buffer == null || buffer.Length != ChannelCount) throw new ArgumentException("Exactly six doubles required.");
            buffer[0] = c.Pitch; buffer[1] = c.Roll; buffer[2] = c.Yaw;
            buffer[3] = c.Surge; buffer[4] = c.Sway; buffer[5] = c.Heave;
        }
    }

    public enum TestSenderState { Stopped, Starting, WaitingForData, Sending, Inactive, Faulted, Stopping }
    public enum TestReceiverState { NotConnected, Receiving, Inactive, Stale, Mismatch, Faulted }

    public readonly struct TestTransportSnapshot
    {
        public readonly TestSenderState State;
        public readonly TestReceiverState Receiver;
        public readonly MotionChannels Sent, Received;
        public readonly long Writes, AcknowledgedSequence, ReceiverReads, Mismatches, InvalidReads;
        public readonly double SendHz, ReceiveHz, ReceiverAge;
        public readonly string Error;
        public TestTransportSnapshot(TestSenderState state, TestReceiverState receiver, MotionChannels sent, MotionChannels received,
            long writes, long ack, long reads, long mismatch, long invalid, double sendHz, double receiveHz, double receiverAge, string error)
        { State = state; Receiver = receiver; Sent = sent; Received = received; Writes = writes; AcknowledgedSequence = ack;
            ReceiverReads = reads; Mismatches = mismatch; InvalidReads = invalid; SendHz = sendHz; ReceiveHz = receiveHz; ReceiverAge = receiverAge; Error = error; }
    }
}
#endif
