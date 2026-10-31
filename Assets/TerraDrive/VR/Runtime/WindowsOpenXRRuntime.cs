#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace TerraDrive.VR
{
    /// <summary>Read-only runtime discovery without a dependency on Microsoft.Win32.Registry.dll.</summary>
    internal static class WindowsOpenXRRuntime
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW", ExactSpelling = true)]
        private static extern int RegGetValue(IntPtr key, string subkey, string value,
            uint flags, out uint type, StringBuilder data, ref uint bytes);

        internal static bool IsConfigured()
        {
            var buffer = new StringBuilder(2048);
            uint bytes = (uint)buffer.Capacity * 2;
            // HKEY_LOCAL_MACHINE; RRF_RT_REG_SZ | RRF_SUBKEY_WOW6464KEY. Read only.
            int result = RegGetValue(new IntPtr(unchecked((int)0x80000002)),
                @"SOFTWARE\Khronos\OpenXR\1", "ActiveRuntime", 0x00010002, out _, buffer, ref bytes);
            return result == 0 && System.IO.File.Exists(buffer.ToString());
        }
    }
}
#endif
