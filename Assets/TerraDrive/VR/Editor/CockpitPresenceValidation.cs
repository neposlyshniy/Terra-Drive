using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    public static class CockpitPresenceValidation
    {
        private const string TestKey = "TerraDrive.SeatQA.Persistent.v1";
        public static string Result { get; private set; } = "Not run";
        private static DriverSeatAdjustment seat;
        private static MozaDrivingInput moza;
        private static MozaSeatButtons buttons;
        private static DriverSteeringGripTargets grips;
        private static Keyboard keyboard, oldKeyboard;
        private static InputSettings.BackgroundBehavior oldInput;
        private static bool oldBackground;
        private static string oldProfile;
        private static Vector3 parkedAt, originPosition;
        private static Quaternion originRotation;
        private static int stage;
        private static double due, deadline;
        private static readonly List<object> checks = new();
        public static string MathChecks()
        {
            var evidence = new List<object>();
            void Check(string name, bool passed) { evidence.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
            var limits = new DriverSeatLimits(); Check("default seat limits valid", limits.Valid);
            Check("positive clamp", limits.Clamp(Vector3.one * 50) == limits.maximum);
            Check("negative clamp", limits.Clamp(Vector3.one * -50) == limits.minimum);
            Check("nonfinite offset rejected", !DriverSeatOffsetStore.Save(TestKey + ".invalid", limits, new Vector3(float.NaN, 0, 0), out _));
            limits.maximum.x = float.PositiveInfinity; Check("nonfinite limits rejected", !limits.Valid);
            limits = new DriverSeatLimits(); limits.minimum.z = -2; Check("excessive configured range rejected", !limits.Valid);
            limits = new DriverSeatLimits(); Check("missing profile loads original seat", DriverSeatOffsetStore.TryLoad(TestKey + ".absent", limits, out var zero, out _) && zero == Vector3.zero);
            PlayerPrefs.SetString(TestKey + ".corrupt", "broken JSON");
            Check("corrupt profile rejected without moving camera", !DriverSeatOffsetStore.TryLoad(TestKey + ".corrupt", limits, out zero, out _) && zero == Vector3.zero);
            PlayerPrefs.DeleteKey(TestKey + ".corrupt");
            var bits = new MozaButtonFrame(1UL << 5, 1UL << 6, 1, 10, true);
            Check("MOZA button numbering across two masks", bits.Held(5) && bits.Held(70) && !bits.Held(0) && !bits.Held(128));
            Check("stale button frame rejected", bits.Fresh(10.1, 0.25) && !bits.Fresh(11, 0.25));
#if UNITY_EDITOR_WIN
            var fake = new ButtonSdk();
            using (var sdk = new WindowsMozaDevice(fake))
            {
                Check("button fake SDK session starts without native API", sdk.Start()); sdk.Poll(100);
                Check("vendor HID button levels decode into both masks", sdk.Buttons.Valid && sdk.Buttons.Held(5) && sdk.Buttons.Held(70) && !sdk.Buttons.Held(6));
                fake.Code = mozaAPI.ERRORCODE.COLLECTIONCYCLEDATALOSS; sdk.Poll(100);
                Check("cycle data loss suppresses button commands", !sdk.Buttons.Valid);
                fake.Code = mozaAPI.ERRORCODE.NODEVICES; sdk.Poll(100);
                Check("device loss clears button snapshot", !sdk.Buttons.Valid && !sdk.Buttons.Held(5));
            }
#endif
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { status = "PASS", checks = evidence });
        }
#if UNITY_EDITOR_WIN
        private sealed class ButtonSdk : IMozaSdkApi
        {
            public mozaAPI.ERRORCODE Code = mozaAPI.ERRORCODE.NORMAL;
            public void Install() { }
            public void Remove() { }
            public mozaAPI.HIDData Read(ref mozaAPI.ERRORCODE error)
            {
                error = Code;
                return new mozaAPI.HIDData { buttons = Enumerable.Range(0, 128).Select(i => new mozaAPI.HIDButton { startValue = i == 5 || i == 70, changeNum = -1 }).ToArray() };
            }
        }
#endif
        public static void Start()
        {
            if (!EditorApplication.isPlaying || seat != null) throw new InvalidOperationException("Enter Play and finish previous check.");
            seat = Object.FindFirstObjectByType<DriverSeatAdjustment>(); moza = Object.FindFirstObjectByType<MozaDrivingInput>();
            buttons = Object.FindFirstObjectByType<MozaSeatButtons>(); grips = Object.FindFirstObjectByType<DriverSteeringGripTargets>();
            if (seat == null || moza == null || buttons == null || grips == null) throw new InvalidOperationException("Presence objects missing.");
            oldProfile = seat.profileKey; seat.profileKey = TestKey; PlayerPrefs.DeleteKey(TestKey); seat.ReloadSaved();
            oldKeyboard = Keyboard.current; keyboard = InputSystem.AddDevice<Keyboard>("Seat QA keyboard — temporary");
            oldInput = InputSystem.settings.backgroundBehavior; InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            oldBackground = Application.runInBackground; Application.runInBackground = true;
            moza.Mode = DrivingInputMode.Keyboard; seat.xrMode.RequestMode(VehicleXRMode.ViewMode.HeadPreview);
            stage = 0; checks.Clear(); Result = "Checking seat controls, input lock, tracking transform, persistence and MOZA button simulation";
            Delay(1.6); EditorApplication.update += Tick; EditorApplication.playModeStateChanged += OnState;
        }
        private static void Tick()
        {
            if (seat == null || !EditorApplication.isPlaying) { Finish("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate(); if (EditorApplication.timeSinceStartup < due) return;
            try
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Seat check stage " + stage);
                switch (stage)
                {
                    case 0:
                        if (!seat.CanOpen) return;
                        Check("scene defaults: zero offset, menu hidden, no hand model pretended", seat.Offset == Vector3.zero && !seat.menu.gameObject.activeSelf && !grips.HasHandsRig);
                        Keys(Key.F6); stage++; Delay(0.12); break;
                    case 1:
                        Check("F6 opens only after safe stop", seat.IsAdjusting && seat.vehicleInput.HasControlLock(seat) && seat.menu.gameObject.activeSelf);
                        parkedAt = seat.body.position;
                        seat.xrMode.SetPreviewPose(new Vector3(0.02f, 0.01f, -0.01f), Quaternion.Euler(3, 20, 5));
                        originPosition = seat.xrMode.origin.transform.localPosition; originRotation = seat.xrMode.origin.transform.localRotation;
                        Keys(Key.UpArrow, Key.RightArrow, Key.PageUp, Key.W); stage++; Delay(0.12); break;
                    case 2:
                        Check("arrow/PageUp tap moves exactly 1 cm", Vector3.Distance(seat.Offset, new Vector3(0.01f, 0.01f, 0.01f)) < 0.0001f);
                        Check("arrows and W cannot drive during adjustment", seat.vehicle.CurrentInput.Throttle == 0 && seat.vehicle.CurrentInput.Steer == 0 && seat.vehicle.CurrentInput.Handbrake);
                        var expectedPosition = seat.xrMode.seatAnchor.transform.TransformPoint(seat.Offset + new Vector3(0.02f, 0.01f, -0.01f));
                        Check("seat translation applied once; head pose retained", Vector3.Distance(seat.xrMode.xrCamera.transform.position, expectedPosition) < 0.001f);
                        Check("calibration origin and head local rotation untouched", seat.xrMode.origin.transform.localPosition == originPosition
                            && Quaternion.Angle(seat.xrMode.origin.transform.localRotation, originRotation) < 0.01f
                            && Quaternion.Angle(seat.xrMode.xrCamera.transform.localRotation, Quaternion.Euler(3, 20, 5)) < 0.01f);
                        Keys(); stage++; Delay(0.1); break;
                    case 3:
                        Keys(Key.UpArrow); stage++; Delay(0.7); break;
                    case 4:
                        Check("holding key adds smooth movement", seat.Offset.z > 0.035f && seat.Offset.z < 0.12f);
                        Check("stock handbrake holds position without Rigidbody changes", Vector3.Distance(seat.body.position, parkedAt) < 0.01f);
                        Keys(); seat.Move(Vector3.one * 10); stage++; Delay(0.1); break;
                    case 5:
                        Check("maximum seat offsets clamped", seat.Offset == seat.limits.maximum);
                        seat.Move(Vector3.one * -20); Check("minimum seat offsets clamped", seat.Offset == seat.limits.minimum);
                        Check("NaN movement rejected", !seat.Move(new Vector3(float.NaN, 0, 0)));
                        Keys(Key.R); stage++; Delay(0.12); break;
                    case 6:
                        Check("R restores original seat", seat.Offset == Vector3.zero);
                        Keys(); seat.Move(new Vector3(0.03f, -0.02f, 0.04f)); Keys(Key.Enter); stage++; Delay(0.15); break;
                    case 7:
                        Check("Enter saves and closes", !seat.IsAdjusting && !seat.menu.gameObject.activeSelf);
                        Check("saved value read from PlayerPrefs", DriverSeatOffsetStore.TryLoad(TestKey, seat.limits, out var loaded, out _) && loaded == new Vector3(0.03f, -0.02f, 0.04f));
                        seat.ReloadSaved(); Check("component reload applies saved translation", seat.adjustmentSpace.localPosition == loaded);
                        Keys(); stage++; Delay(0.3); break;
                    case 8:
                        Check("reopen saved seat", seat.TryOpen()); seat.Move(Vector3.right * 0.03f); Keys(Key.F6); stage++; Delay(0.15); break;
                    case 9:
                        Check("F6 cancel restores entry offset", !seat.IsAdjusting && Vector3.Distance(seat.Offset, new Vector3(0.03f, -0.02f, 0.04f)) < 0.0001f);
                        Keys(); moza.backend = MozaBackend.SoftwareSimulator; moza.Mode = DrivingInputMode.MOZA; moza.simulatedConnected = true;
                        moza.simulatedThrottle = moza.simulatedBrake = moza.simulatedSteering = moza.simulatedHandbrake = 0;
                        buttons.bindings.toggle = 10; buttons.bindings.right = 70; buttons.bindings.confirm = 71; buttons.bindings.reset = 72; buttons.Revalidate();
                        moza.simulatedButtonsLow = 1UL << 10; stage++; Delay(0.4); break;
                    case 10:
                        Check("held button on reconnect does not open menu", !seat.IsAdjusting);
                        moza.simulatedButtonsLow = 0; stage++; Delay(0.15); break;
                    case 11:
                        moza.simulatedButtonsLow = 1UL << 10; stage++; Delay(0.15); break;
                    case 12:
                        Check("explicitly assigned simulated MOZA toggle opens", seat.IsAdjusting);
                        moza.simulatedButtonsLow = 0; moza.simulatedButtonsHigh = 1UL << (72 - 64); stage++; Delay(0.15); break;
                    case 13:
                        Check("simulated MOZA reset works", seat.Offset == Vector3.zero);
                        moza.simulatedButtonsHigh = 1UL << (70 - 64); stage++; Delay(0.15); break;
                    case 14:
                        Check("assigned button 70 moves 1 cm", Mathf.Abs(seat.Offset.x - 0.01f) < 0.0001f);
                        moza.simulatedThrottle = 0.8f; moza.simulatedSteering = 0.8f; moza.simulatedButtonsHigh = 0; stage++; Delay(0.3); break;
                    case 15:
                        Check("MOZA pedals/steer blocked by seat lock", seat.vehicle.CurrentInput.Throttle == 0 && seat.vehicle.CurrentInput.Steer == 0 && seat.vehicle.CurrentInput.Handbrake);
                        moza.simulatedThrottle = moza.simulatedSteering = 0; moza.simulatedButtonsHigh = 1UL << (71 - 64); stage++; Delay(0.2); break;
                    case 16:
                        Check("assigned MOZA confirm saves and closes", !seat.IsAdjusting);
                        moza.simulatedButtonsHigh = moza.simulatedButtonsLow = 0; moza.Mode = DrivingInputMode.Keyboard; moza.backend = MozaBackend.WindowsSdk;
                        buttons.bindings = new SeatButtonBindings(); buttons.Revalidate(); Keys(); stage++; Delay(0.4); break;
                    case 17:
                        seat.xrMode.RequestMode(VehicleXRMode.ViewMode.Desktop); Keys(Key.W, Key.D); stage++; Delay(0.7); break;
                    case 18:
                        Check("normal keyboard driving restored", seat.vehicle.CurrentInput.Throttle == 1 && seat.vehicle.CurrentInput.Steer == 1 && seat.vehicle.SpeedKph > 1);
                        Check("moving vehicle cannot open adjustment", !seat.TryOpen());
                        Check("wheel grips follow existing steering bone", Vector3.Distance(grips.leftGrip.position, grips.steeringBone.TransformPoint(grips.leftGrip.localPosition)) < 0.00001f
                            && Mathf.Abs(seat.vehicle.SteeringAngle) > 1 && Vector3.Distance(grips.leftGrip.position, grips.rightGrip.position) > 0.37f);
                        Check("Motion telemetry still fresh", Object.FindFirstObjectByType<VehicleMotionTelemetry>().Snapshot.Valid);
#if UNITY_EDITOR_WIN
                        Check("no real MOZA SDK install", NativeMozaSdkApi.InstallCalls == 0);
#endif
                        Keys(Key.Space); Finish("PASS"); break;
                }
            }
            catch (Exception exception) { Finish("FAIL: " + exception.Message); }
        }
        private static void Check(string name, bool passed) { checks.Add(new { name, passed }); if (!passed) throw new InvalidOperationException(name); }
        private static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        private static void Delay(double seconds) { due = EditorApplication.timeSinceStartup + seconds; deadline = due + 12; }
        private static void OnState(PlayModeStateChange s) { if (s == PlayModeStateChange.ExitingPlayMode && seat != null) Finish("Interrupted"); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= OnState;
            if (seat != null) { seat.Cancel(); seat.profileKey = oldProfile; seat.ReloadSaved(); seat.xrMode.RequestMode(VehicleXRMode.ViewMode.Desktop); }
            if (moza != null) { moza.Mode = DrivingInputMode.Keyboard; moza.backend = MozaBackend.WindowsSdk; moza.simulatedConnected = false; moza.simulatedButtonsLow = moza.simulatedButtonsHigh = 0; }
            if (buttons != null) { buttons.bindings = new SeatButtonBindings(); buttons.Revalidate(); }
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            if (oldKeyboard != null && oldKeyboard.added) oldKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior = oldInput; Application.runInBackground = oldBackground;
            Result = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, checks, profileUsed = TestKey, hardware = TerraDrive.Motion.Editor.MotionTelemetryValidation.HardwareAudit() });
            seat = null; keyboard = null;
        }
        public static void PreparePersistenceReplay()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
            var s = Object.FindFirstObjectByType<DriverSeatAdjustment>();
            SessionState.SetString("TerraDrive.SeatQA.OriginalProfile", s.profileKey); s.profileKey = TestKey;
            // Not saved. Second Play starts from an actual disk-backed preference written by the first session.
        }
        public static string CheckPersistenceReplay()
        {
            var s = Object.FindFirstObjectByType<DriverSeatAdjustment>();
            bool passed = EditorApplication.isPlaying && s.profileKey == TestKey && Vector3.Distance(s.Offset, new Vector3(0.01f, 0, 0)) < 0.0001f;
            return Newtonsoft.Json.JsonConvert.SerializeObject(new { passed, profile = s.profileKey, loadedOffset = CockpitAssetAudit.V(s.Offset) });
        }
        public static void RestoreAfterReplay()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play first.");
            var s = Object.FindFirstObjectByType<DriverSeatAdjustment>();
            s.profileKey = SessionState.GetString("TerraDrive.SeatQA.OriginalProfile", "TerraDrive.DriverSeat.Buggy.v1");
            PlayerPrefs.DeleteKey(TestKey); PlayerPrefs.Save();
            EditorUtility.SetDirty(s); EditorSceneManager.MarkSceneDirty(s.gameObject.scene); EditorSceneManager.SaveScene(s.gameObject.scene);
        }
    }
}
