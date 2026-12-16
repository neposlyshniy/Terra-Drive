#if UNITY_EDITOR
using System;
using UnityEngine;

namespace TerraDrive.Hardware
{
    // Test-only player-loop callback: Input System has separate Editor/Player buffers.
    // Compile completely out of Windows Player. No physical output is opened here.
    [DefaultExecutionOrder(10000)]
    public sealed class HardwarePlayProbe : MonoBehaviour
    {
        public static Action Pending;
        void Update() { var action = Pending; Pending = null; action?.Invoke(); }
        void OnDisable() => Pending = null;
    }
}
#endif
