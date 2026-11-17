using System;
using System.Collections.Generic;
using System.Reflection;
using MotionCore.Vehicle.Controllers;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Management;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Temporary synthetic input tests, explicitly not a headset/stereo test.</summary>
    public static class VehicleXRValidation
    {
        public static string Result { get; private set; } = "Not run";
        private static VehicleXRMode mode;
        private static BasicCarController car;
        private static Keyboard keyboard, previousKeyboard;
        private static XRHMD head;
        private static readonly List<object> results = new();
        private static double next;
        private static int stage;
        private static bool previousBackground;
        private static InputSettings.BackgroundBehavior previousInputBehavior;
        private static Vector3 beforeDrive;
        private static float acceleratedSpeed;
        private static readonly Vector3 RawHead = new(0.12f, 1.23f, -0.08f);
        private static readonly Quaternion RawRotation = Quaternion.Euler(8f, 31f, 4f);

        [MenuItem("Tools/Terra Drive/VR/Test Desktop and Head Pose (Play Mode)")]
        public static void Start()
        {
            if (!EditorApplication.isPlaying || mode != null) throw new InvalidOperationException("Enter Play Mode; finish previous QA first.");
            mode = Object.FindFirstObjectByType<VehicleXRMode>();
            car = Object.FindFirstObjectByType<BasicCarController>();
            if (mode == null || car == null) throw new InvalidOperationException("Forest Valley XR rig or buggy missing.");
            // Explicit test setup for the current engine/FNR architecture, not an auto-start game feature.
            if (car.IgnitionState == MotionCore.Vehicle.Core.EngineState.Off) car.ToggleIgnition();
            if (!car.TrySelectDirection(MotionCore.Vehicle.Core.DriveDirection.Forward))
                throw new InvalidOperationException("Stop and release controls before running the XR driving check.");
            previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            previousInputBehavior = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            previousKeyboard = Keyboard.current;
            keyboard = InputSystem.AddDevice<Keyboard>("TerraDrive QA keyboard - temporary");
            results.Clear();
            stage = 0;
            next = EditorApplication.timeSinceStartup + 2;
            Result = "Testing desktop, fallback, preview, tracked poses, keyboard driving";
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnState;
        }

        private static void Tick()
        {
            if (mode == null || !EditorApplication.isPlaying) { Finish("Interrupted"); return; }
            EditorApplication.QueuePlayerLoopUpdate();
            if (EditorApplication.timeSinceStartup < next) return;
            try
            {
                switch (stage++)
                {
                    case 0:
                        Check("desktop startup", mode.ActiveMode == VehicleXRMode.ViewMode.Desktop && XRGeneralSettings.Instance.Manager.activeLoader == null && car.GroundedWheelCount == 4, Snapshot());
                        mode.RequestMode(VehicleXRMode.ViewMode.VirtualReality);
                        Delay(12); break;
                    case 1:
                        Check("no headset fallback", !mode.IsTransitioning && mode.ActiveMode == VehicleXRMode.ViewMode.Desktop && XRGeneralSettings.Instance.Manager.activeLoader == null, mode.Status);
                        mode.RequestMode(VehicleXRMode.ViewMode.HeadPreview);
                        Delay(0.3); break;
                    case 2:
                        mode.SetPreviewPose(new Vector3(0.1f, 0.08f, -0.03f), Quaternion.Euler(12, 37, 3));
                        Delay(0.2); break;
                    case 3:
                        // The tracking parent includes the existing saved seat-adjustment space.
                        // Testing against the bare seat anchor would incorrectly reject its offset.
                        var trackingParent = mode.origin.transform.parent;
                        var expected = trackingParent.TransformPoint(new Vector3(0.1f, 0.08f, -0.03f));
                        float positionError = Vector3.Distance(expected, mode.xrCamera.transform.position);
                        float rotationError = Quaternion.Angle(trackingParent.rotation * Quaternion.Euler(12, 37, 3), mode.xrCamera.transform.rotation);
                        Check("head preview follows seat exactly once", positionError < 0.001f && rotationError < 0.05f && Camera.main == mode.xrCamera, new { positionError, rotationError, view = Snapshot() });
                        mode.RecenterSeatedView();
                        head = InputSystem.AddDevice<XRHMD>("TerraDrive QA head - temporary, NOT a display");
                        mode.headTracking.enabled = true;
                        QueueHead(RawHead, RawRotation);
                        Delay(0.3); break;
                    case 4:
                        float rawPositionError = Vector3.Distance(mode.xrCamera.transform.localPosition, RawHead);
                        float rawRotationError = Quaternion.Angle(mode.xrCamera.transform.localRotation, RawRotation);
                        Check("real TPD bindings consume synthetic XRHMD pose", rawPositionError < 0.001f && rawRotationError < 0.05f, new { rawPositionError, rawRotationError });
                        typeof(VehicleXRMode).GetMethod("CalibrateOrigin", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mode, null);
                        Delay(0.2); break;
                    case 5:
                        float centeredError = Vector3.Distance(mode.xrCamera.transform.position, mode.origin.transform.parent.position);
                        float headYaw = Mathf.Atan2((RawRotation * Vector3.forward).x, (RawRotation * Vector3.forward).z) * Mathf.Rad2Deg;
                        var expectedRelative = Quaternion.Euler(0, -headYaw, 0) * RawRotation;
                        float centeredRotationError = Quaternion.Angle(mode.origin.transform.parent.rotation * expectedRelative, mode.xrCamera.transform.rotation);
                        Check("seated calibration cancels initial position/yaw only", centeredError < 0.001f && centeredRotationError < 0.05f, new { centeredError, centeredRotationError });
                        QueueHead(RawHead + new Vector3(0.08f, 0.04f, 0.02f), Quaternion.Euler(9, 52, 6));
                        Delay(0.3); break;
                    case 6:
                        var rawDelta = new Vector3(0.08f, 0.04f, 0.02f);
                        float deltaError = Vector3.Distance(mode.xrCamera.transform.position - mode.origin.transform.parent.position, mode.origin.transform.TransformVector(rawDelta));
                        Check("head translation retained after calibration", deltaError < 0.001f, new { deltaError });
                        mode.headTracking.enabled = false;
                        InputSystem.RemoveDevice(head); head = null;
                        mode.RequestMode(VehicleXRMode.ViewMode.Desktop);
                        Delay(0.3); break;
                    case 7:
                        Check("desktop restored after preview/tracking test", mode.ActiveMode == VehicleXRMode.ViewMode.Desktop && Camera.main == mode.desktopCamera && mode.desktopCameraFollow.enabled, Snapshot());
                        beforeDrive = car.transform.position;
                        Keys(Key.W); Delay(1.5); break;
                    case 8:
                        acceleratedSpeed = car.SpeedKph;
                        Check("W through existing VehicleInput accelerates", car.CurrentInput.Throttle > 0.9f && acceleratedSpeed > 2f && Vector3.Distance(beforeDrive, car.transform.position) > 0.3f, new { speed = car.SpeedKph, travelled = Vector3.Distance(beforeDrive, car.transform.position), car.AppliedThrottle });
                        Keys(Key.W, Key.D); Delay(0.25); break;
                    case 9:
                        Check("D through existing VehicleInput steers right", car.CurrentInput.Steer > 0.9f && car.SteeringAngle > 1f, new { car.CurrentInput.Steer, car.SteeringAngle });
                        Keys(Key.S); Delay(0.8); break;
                    case 10:
                        Check("S through existing VehicleInput brakes", car.CurrentInput.Brake > 0.9f && car.SpeedKph < acceleratedSpeed, new { speed = car.SpeedKph, before = acceleratedSpeed, car.CurrentInput.Brake });
                        Keys(Key.A, Key.Space); Delay(0.25); break;
                    case 11:
                        Check("A steers while Space cannot command handbrake", car.CurrentInput.Steer < -0.9f && !car.CurrentInput.Handbrake, new { car.CurrentInput.Steer, car.CurrentInput.Handbrake });
                        Keys(Key.Space); Delay(0.2); break;
                    case 12:
                        Check("single active camera/listener after input checks", CountCameras() == 1 && CountListeners() == 1, Snapshot());
                        Finish("PASS"); break;
                }
            }
            catch (Exception exception) { Finish("FAIL: " + exception.GetBaseException().Message); }
        }

        private static void QueueHead(Vector3 position, Quaternion rotation)
        {
            InputSystem.QueueDeltaStateEvent(head.trackingState, 3);
            InputSystem.QueueDeltaStateEvent(head.isTracked, (byte)1);
            InputSystem.QueueDeltaStateEvent(head.centerEyePosition, position);
            InputSystem.QueueDeltaStateEvent(head.centerEyeRotation, rotation);
        }

        private static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        private static void Delay(double seconds) => next = EditorApplication.timeSinceStartup + seconds;
        private static int CountCameras() { int count = 0; foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) if (c.enabled) count++; return count; }
        private static int CountListeners() { int count = 0; foreach (var l in Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) if (l.enabled) count++; return count; }
        private static object Snapshot() => new { mode = mode.ActiveMode.ToString(), cameras = CountCameras(), listeners = CountListeners(), grounded = car.GroundedWheelCount, distanceToUnadjustedSeat = Vector3.Distance(Camera.main.transform.position, mode.seatAnchor.seat.position) };
        private static void Check(string name, bool passed, object evidence)
        {
            results.Add(new { name, passed, evidence });
            if (!passed) throw new InvalidOperationException(name);
        }
        private static void OnState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode && mode != null) Finish("Interrupted"); }
        private static void Finish(string status)
        {
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnState;
            if (mode != null) { mode.headTracking.enabled = false; mode.RequestMode(VehicleXRMode.ViewMode.Desktop); }
            if (head != null) InputSystem.RemoveDevice(head);
            if (keyboard != null) { InputSystem.RemoveDevice(keyboard); keyboard = null; }
            if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            InputSystem.settings.backgroundBehavior = previousInputBehavior;
            Application.runInBackground = previousBackground;
            Result = Newtonsoft.Json.JsonConvert.SerializeObject(new { status, checks = results.ToArray(), limitation = "Synthetic input and mono desktop rendering only; no headset, stereo display or OpenXR runtime session tested." });
            mode = null; head = null;
        }
    }
}
