using System;
using UnityEngine;
using UnityEngine.XR;

namespace TerraDrive.VR
{
    internal sealed class VRFrameStats
    {
        private readonly FrameTiming[] timing = new FrameTiming[1];
        private double start, mainMs, gpuMs;
        private int frames, cpuSamples, gpuSamples;
        internal string Summary { get; private set; }

        internal void Reset()
        {
            start = 0;
            Summary = null;
            ClearWindow();
        }

        private void ClearWindow()
        {
            frames = cpuSamples = gpuSamples = 0;
            mainMs = gpuMs = 0;
        }

        private static string Average(double total, int count) => count > 0 ? (total / count).ToString("F1",
            System.Globalization.CultureInfo.InvariantCulture) : "n/a";
        internal void Tick(XRDisplaySubsystem display)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (start == 0)
            {
                start = now;
                return;
            }

            frames++;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
            {
                var t = timing[0];
                if (t.cpuMainThreadFrameTime > 0)
                {
                    mainMs += t.cpuMainThreadFrameTime;
                    cpuSamples++;
                }
                if (t.gpuFrameTime > 0)
                {
                    gpuMs += t.gpuFrameTime;
                    gpuSamples++;
                }
            }

            double elapsed = now - start;
            if (elapsed < 3)
            {
                return;
            }

            string hz = display != null && display.TryGetDisplayRefreshRate(out float rate) &&
                rate > 0 ? rate.ToString("F0") : "n/a";
            string gpu = Average(gpuMs, gpuSamples);
            string cpu = Average(mainMs, cpuSamples);
            double fps = frames / elapsed;
            Summary = $"{fps:F0} FPS  ·  {hz} Гц  ·  CPU {cpu} мс  ·  GPU {gpu} мс";
            start = now;
            ClearWindow();
        }
    }
}
