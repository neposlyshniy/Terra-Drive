#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace TerraDrive.VR
{
    internal static class OpenXRCheck
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW", ExactSpelling = true)]
        private static extern int RegGetValue(IntPtr key, string subkey, string value, uint flags, out uint type,
            StringBuilder data, ref uint bytes);
        internal static bool IsConfigured()
        {
            var buffer = new StringBuilder(2048);
            uint bytes = (uint)buffer.Capacity * 2;
            int result = RegGetValue(new IntPtr(unchecked((int)0x80000002)), @"SOFTWARE\Khronos\OpenXR\1", "ActiveRuntime",
                0x00010002, out _, buffer, ref bytes);
            return result == 0 && System.IO.File.Exists(buffer.ToString());
        }
    }
}
#endif
