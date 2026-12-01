using System;
using System.Collections.Generic;
using MotionCore.Vehicle.Core;
using TerraDrive.Motion;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace TerraDrive.Input.Moza.Editor
{
    public static class MozaInputValidation
    {
        public static string CheckMathAndSdkFacade()
        {
            var checks = new List<object>();
            void Check(string name, bool passed) { checks.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
            bool Close(float a, float b) => Mathf.Abs(a - b) < 0.0001f;
            MozaSample Sample(float steer = 0, float gas = 0, float brake = 0, double stamp = 100) => new(steer, gas, brake, 0, false, true, 1, stamp);
            var c = new MozaCalibration(); Check("default calibration valid", c.Validate(out _));
            Check("center and pedal rest", DrivingInputSelector.Released(c.Map(Sample())));
            Check("full positive travel", Close(c.Map(Sample(1, 1, 1)).Steer, 1) && Close(c.Map(Sample(1, 1, 1)).Throttle, 1));
            Check("left travel and saturation", Close(c.Map(Sample(-2, 2)).Steer, -1) && Close(c.Map(Sample(-2, 2)).Throttle, 1));
            Check("dead zones", c.Map(Sample(0.01f, 0.01f, 0.01f)).Steer == 0 && c.Map(Sample(0.01f, 0.01f)).Throttle == 0);
            c.steeringLeft = -0.8f; c.steeringCenter = 0.1f; c.steeringRight = 0.9f;
            Check("asymmetric steering calibration", c.Map(Sample(-0.8f)).Steer == -1 && c.Map(Sample(0.1f)).Steer == 0 && c.Map(Sample(0.9f)).Steer == 1);
            c.invertSteering = true; Check("steering inversion", c.Map(Sample(-0.8f)).Steer == 1);
            c = new MozaCalibration(); c.steeringSensitivity = 2; Check("sensitivity and clamp", c.Map(Sample(0.8f)).Steer == 1);
            c.throttle.minimum = 0.2f; c.throttle.maximum = 0.8f; c.throttle.invert = true;
            Check("pedal inversion and travel", Close(c.Map(Sample(0, 0.2f)).Throttle, 1) && c.Map(Sample(0, 0.8f)).Throttle == 0);
            c = new MozaCalibration(); var hb = new MozaSample(0, 0, 0, 1, true, true, 1, 100);
            Check("optional handbrake disabled by default", !c.Map(hb).Handbrake);
            c.useHandbrake = true; Check("legacy handbrake setting cannot restore driver handbrake", !c.Map(hb).Handbrake);
            foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                c.steeringSensitivity = value; Check("reject nonfinite setting " + value, !c.Validate(out _));
                Check("reject nonfinite sample " + value, !Sample(value).Fresh(100, 0.25));
            }
            c = new MozaCalibration(); c.steeringCenter = c.steeringLeft; Check("reject zero steering span", !c.Validate(out _));
            c = new MozaCalibration(); c.brake.maximum = c.brake.minimum; Check("reject zero pedal span", !c.Validate(out _));
            c = new MozaCalibration(); c.throttle.deadZone = 1; Check("reject invalid deadzone", !c.Validate(out _));
            c = new MozaCalibration(); c.staleAfterSeconds = 0; Check("reject invalid timeout", !c.Validate(out _));
            c = new MozaCalibration();
            Check("freshness and future/stale timestamps", Sample().Fresh(100.1, 0.25) && !Sample().Fresh(101, 0.25) && !Sample().Fresh(99, 0.25));
            var selector = new DrivingInputSelector(); var keyboard = new CarInput { Throttle = 1, Steer = -1 };
            Check("Keyboard ignores wheel and needs no calibration", selector.Select(DrivingInputMode.Keyboard, keyboard, Sample(1, 1), 100, null).Throttle == 1);
            selector = new DrivingInputSelector();
            Check("Auto without device immediately uses keyboard", selector.Select(DrivingInputMode.Auto, keyboard, default, 100, c).Steer == -1 && selector.Selected == DrivingInputSource.Keyboard);
            selector.Select(DrivingInputMode.Auto, keyboard, Sample(1, 1), 100, c);
            Check("new wheel cannot inherit held pedals", selector.WaitingForRelease && selector.Select(DrivingInputMode.Auto, keyboard, Sample(1, 1), 100, c).Throttle == 0);
            selector.Select(DrivingInputMode.Auto, default, Sample(), 100, c);
            var mapped = selector.Select(DrivingInputMode.Auto, keyboard, Sample(0.5f, 0.8f), 100, c);
            Check("MOZA exclusive, keyboard not merged", mapped.Steer > 0 && mapped.Throttle < 1 && mapped.Throttle > 0.7f);
            Check("disconnect clears wheel immediately", selector.Select(DrivingInputMode.Auto, keyboard, default, 100, c).Throttle == 0 && selector.Selected == DrivingInputSource.Keyboard && selector.WaitingForRelease);
            Check("held keyboard W blocked after disconnect", selector.Select(DrivingInputMode.Auto, keyboard, default, 100, c).Throttle == 0);
            selector.Select(DrivingInputMode.Auto, default, default, 100, c);
            Check("keyboard resumes after release", selector.Select(DrivingInputMode.Auto, keyboard, default, 100, c).Throttle == 1);
            selector = new DrivingInputSelector(); Check("explicit MOZA without device has no fallback commands", selector.Select(DrivingInputMode.MOZA, keyboard, default, 100, c).Throttle == 0 && selector.Selected == DrivingInputSource.None);
            selector.Select(DrivingInputMode.MOZA, default, Sample(), 100, c); selector.Select(DrivingInputMode.MOZA, default, Sample(), 100, c);
            Check("frozen MOZA expires and resets commands", selector.Select(DrivingInputMode.MOZA, default, Sample(1, 1), 101, c).Throttle == 0 && selector.Selected == DrivingInputSource.None);
#if UNITY_EDITOR_WIN
            var api = new FakeSdk(); var device = new WindowsMozaDevice(api);
            try
            {
                Check("fake SDK install once", device.Start() && device.Start() && api.Installs == 1);
                Check("fake no-device response", !device.Poll(100).Connected && device.State == MozaDeviceState.NoDevice);
                api.Code = mozaAPI.ERRORCODE.PITHOUSENOTREADY; Check("Pit House missing state", !device.Poll(100).Connected && device.State == MozaDeviceState.PitHouseNotReady);
                api.Code = mozaAPI.ERRORCODE.NORMAL;
                var raw = device.Poll(100); Check("SDK signed-axis mapping", raw.Connected && raw.Steering == -1 && raw.Throttle == 1 && raw.Brake == 0 && raw.HandbrakeButton);
                var other = new WindowsMozaDevice(new FakeSdk()); Check("second SDK owner rejected", !other.Start()); other.Dispose();
                api.Code = mozaAPI.ERRORCODE.COLLECTIONCYCLEDATALOSS; Check("cycle-loss axis contract from vendor", device.Poll(100).Connected);
                Check("SDK signed counts exposed for hardware diagnostics",device.RawSteeringCount==-32768&&device.RawThrottleCount==32767&&device.RawBrakeCount==-32768);
                api.Code = mozaAPI.ERRORCODE.NODEVICES; Check("SDK disconnect does not return cached gas", !device.Poll(100).Connected);
                api.ThrowRead = true; Check("SDK read exception closes session", !device.Poll(100).Connected && device.State == MozaDeviceState.Faulted && api.Removes == 1 && !WindowsMozaDevice.HasOwner);
                device.Dispose(); Check("cleanup idempotent", api.Removes == 1);
            }
            finally { device.Dispose(); }
            var failedApi = new FakeSdk { ThrowInstall = true }; using var failed = new WindowsMozaDevice(failedApi);
            Check("missing DLL install failure caught", !failed.Start() && failed.State == MozaDeviceState.Faulted && !WindowsMozaDevice.HasOwner);
            var cleanupApi = new FakeSdk { ThrowRemove = true }; var cleanup = new WindowsMozaDevice(cleanupApi);
            cleanup.Start(); cleanup.Dispose(); Check("remove exception still releases ownership", !WindowsMozaDevice.HasOwner && !string.IsNullOrEmpty(cleanup.Error));
            Check("real SDK was never installed", NativeMozaSdkApi.InstallCalls == 0);
#endif
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { status = "PASS", checks, limitation = "Pure selector tests + fake SDK facade. No real SDK calls/device test.", hardware = TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit() });
        }

#if UNITY_EDITOR_WIN
        private sealed class FakeSdk : IMozaSdkApi
        {
            public mozaAPI.ERRORCODE Code = mozaAPI.ERRORCODE.NODEVICES;
            public int Installs, Removes;
            public bool ThrowInstall, ThrowRead, ThrowRemove;
            public void Install() { Installs++; if (ThrowInstall) throw new DllNotFoundException("TEST injected missing DLL"); }
            public mozaAPI.HIDData Read(ref mozaAPI.ERRORCODE error)
            {
                if (ThrowRead) throw new InvalidOperationException("TEST injected read failure");
                error = Code;
                return new mozaAPI.HIDData { steeringWheelAxle = short.MinValue, throttle = short.MaxValue, brake = short.MinValue, handbrake = short.MinValue, buttonHandbrake = true };
            }
            public void Remove() { Removes++; if (ThrowRemove) throw new InvalidOperationException("TEST injected cleanup failure"); }
        }
#endif

        private static MozaDrivingInput router;
        private static Keyboard keyboard, priorKeyboard;
        private static InputSettings.BackgroundBehavior priorInput;
        private static bool priorBackground;
        private static readonly List<object> playChecks = new();
        private static int stage;
        private static double due;
        public static string PlayResult { get; private set; } = "Not run";
        public static void StartPlayChecks()
        {
            if (!EditorApplication.isPlaying || router != null) throw new InvalidOperationException("Enter Play, finish previous check.");
            router = Object.FindFirstObjectByType<MozaDrivingInput>();
            if (router == null || router.Mode != DrivingInputMode.Keyboard) throw new InvalidOperationException("Start with scene Keyboard default.");
            priorBackground = Application.runInBackground; Application.runInBackground = true;
            priorInput = InputSystem.settings.backgroundBehavior; InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            priorKeyboard = Keyboard.current; keyboard = InputSystem.AddDevice<Keyboard>("MOZA QA keyboard — software only");
            stage = 0; playChecks.Clear(); PlayResult = "Testing real input pipeline with isolated simulated wheel"; Delay(0.4);
            EditorApplication.update += Tick; EditorApplication.playModeStateChanged += OnPlayState;
        }
        private static void Tick()
        {
            if (router == null || !EditorApplication.isPlaying) { Finish("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate(); if (EditorApplication.timeSinceStartup < due) return;
            try
            {
                var car = router.vehicleInput.GetComponent<MotionCore.Vehicle.Controllers.BasicCarController>();
                var flow = Object.FindFirstObjectByType<TerraDrive.Game.GameFlow>();
                switch (stage++)
                {
                    case 0:
                        Check("scene starts Keyboard, no SDK session", router.Selected == DrivingInputSource.Keyboard && router.DeviceState == MozaDeviceState.Stopped);
                        Keys(Key.W); Delay(0.5); break;
                    case 1:
                        Check("Keyboard W reaches existing SetInput", car.CurrentInput.Throttle == 1);
                        Keys(); router.backend = MozaBackend.SoftwareSimulator; router.Mode = DrivingInputMode.Auto; Delay(0.4); break;
                    case 2:
                        Check("Auto no simulated device uses keyboard", router.Selected == DrivingInputSource.Keyboard && router.DeviceState == MozaDeviceState.NoDevice);
                        Keys(Key.W); Delay(0.3); break;
                    case 3:
                        Check("Auto fallback W works", car.CurrentInput.Throttle == 1);
                        router.simulatedConnected = true; router.simulatedThrottle = 0.8f; Delay(0.3); break;
                    case 4:
                        Check("connecting held wheel cannot accelerate", router.Selected == DrivingInputSource.MOZA && router.WaitingForRelease && car.CurrentInput.Throttle == 0);
                        router.simulatedThrottle = 0; Keys(); Delay(0.3); break;
                    case 5:
                        Check("released wheel arms input", !router.WaitingForRelease);
                        router.simulatedSteering = 0.4f; router.simulatedThrottle = 0.6f; router.simulatedBrake = 0.2f;
                        router.calibration.useHandbrake = true; router.simulatedHandbrake = 0.9f; Keys(Key.A, Key.W); Delay(0.3); break;
                    case 6:
                        Check("wheel and pedals reach production input without a physical handbrake",
                            car.CurrentInput.Steer > 0.3f && car.CurrentInput.Throttle > 0.5f && car.CurrentInput.Throttle < 0.7f &&
                            car.CurrentInput.Brake > 0.1f && !car.CurrentInput.Handbrake);
                        router.simulatedConnected = false; Delay(0.3); break;
                    case 7:
                        Check("disconnect clears gas, starts automatic braking and gates held keyboard",
                            router.Selected == DrivingInputSource.Keyboard && router.WaitingForRelease && car.CurrentInput.Throttle == 0 &&
                            flow.State != TerraDrive.Game.GameFlow.FlowState.Driving);
                        Keys(); Delay(0.9); break;
                    case 8:
                        Check("releasing controls does not resume automatically", flow.State == TerraDrive.Game.GameFlow.FlowState.Paused);
                        flow.Resume(); Delay(0.3); break;
                    case 9:
                        Keys(Key.W); Delay(0.3); break;
                    case 10:
                        Check("keyboard returns after explicit resume and release", car.CurrentInput.Throttle == 1);
                        router.Mode = DrivingInputMode.MOZA; Delay(0.3); break;
                    case 11:
                        Check("explicit MOZA without device cannot use keyboard gas", router.Selected == DrivingInputSource.None && car.CurrentInput.Throttle == 0);
                        Keys(); router.simulatedConnected = true; router.simulatedThrottle = router.simulatedBrake = router.simulatedSteering = router.simulatedHandbrake = 0; Delay(0.8); break;
                    case 12:
                        flow.Resume(); Delay(0.3); break;
                    case 13:
                        router.simulatedThrottle = 0.7f; router.simulatedSteering = -0.4f; Delay(0.3); break;
                    case 14:
                        Check("simulated connected wheel drives commands", car.CurrentInput.Throttle > 0.6f && car.CurrentInput.Steer < -0.3f);
                        router.freezeSimulator = true; Delay(0.6); break;
                    case 15:
                        Check("frozen sample expires before physics input", car.CurrentInput.Throttle == 0 && router.Selected == DrivingInputSource.None &&
                            flow.State != TerraDrive.Game.GameFlow.FlowState.Driving);
                        router.freezeSimulator = false; router.simulatedThrottle = router.simulatedSteering = 0; Delay(0.3); break;
                    case 16:
                        var go = new GameObject("TEMP duplicate MOZA selector — no SDK"); go.SetActive(false);
                        var duplicate = go.AddComponent<MozaDrivingInput>(); duplicate.vehicleInput = router.vehicleInput; duplicate.backend = MozaBackend.SoftwareSimulator; go.SetActive(true);
                        Check("duplicate selector rejected", !duplicate.OwnsInput && router.OwnsInput && !string.IsNullOrEmpty(duplicate.Error)); Object.DestroyImmediate(go);
                        router.Mode = DrivingInputMode.Keyboard; router.backend = MozaBackend.WindowsSdk; Delay(0.3); break;
                    case 17:
                        Check("Keyboard closes simulated session", router.DeviceState == MozaDeviceState.Stopped && router.Selected == DrivingInputSource.Keyboard);
#if UNITY_EDITOR_WIN
                        Check("native install count remains zero", NativeMozaSdkApi.InstallCalls == 0 && !WindowsMozaDevice.HasOwner);
#endif
                        Check("4DOF source still fresh", Object.FindFirstObjectByType<VehicleMotionTelemetry>().Snapshot.Valid);
                        Finish("PASS"); break;
                }
            }
            catch (Exception exception) { Finish("FAIL: " + exception.Message); }
        }
        private static void Check(string name, bool passed) { playChecks.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
        private static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        private static void Delay(double seconds) => due = EditorApplication.timeSinceStartup + seconds;
        private static void OnPlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode && router != null) Finish("Interrupted"); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= OnPlayState;
            if (router != null) { router.Mode = DrivingInputMode.Keyboard; router.backend = MozaBackend.WindowsSdk; router.calibration.useHandbrake = false; router.simulatedConnected = router.freezeSimulator = false; }
            if (keyboard != null) InputSystem.RemoveDevice(keyboard); if (priorKeyboard != null && priorKeyboard.added) priorKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior = priorInput; Application.runInBackground = priorBackground;
            PlayResult = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, checks = playChecks, hardware = TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit(), limitation = "Simulated wheel data; no real MOZA SDK/device tested." });
            router = null; keyboard = null;
        }
    }
}
