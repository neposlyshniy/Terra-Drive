using MotionCore.Vehicle.Core;
using TerraDrive.Game;
using TerraDrive.Motion;
using TerraDrive.VR;
using UnityEngine;
using UnityEngine.InputSystem;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using _4DOF;

#endif
namespace TerraDrive.Hardware
{
    public sealed class Rig : MonoBehaviour
    {
        public Ride source;
        public GameFlow flow;
        private const double Timeout = .25;
        private const string Waiting = "4DOF · остановитесь, выберите N, отпустите газ и выровняйте руль";
        private static Rig owner;
        private static bool requested;
        private static string status;
        private bool paused;
        private bool running;
        private bool resume;
        private double lastSample;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private MotionTelemetrySender sender;
#endif
        public static bool Locked { get; private set; }
        public static string Status => status;

        public static bool Enabled
        {
            get => requested;
            set
            {
                if (Locked)
                {
                    return;
                }
                requested = value;
                if (requested)
                {
                    status = Waiting;
                    return;
                }
                if (owner)
                {
                    owner.Stop();
                }
                status = "4DOF · передача выключена";
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            owner = null;
            Locked = false;
            Enabled = false;
        }

        public static void CheckStop()
        {
            var keys = Keyboard.current;
            if (Locked || keys == null || !keys.f12Key.isPressed)
            {
                return;
            }
            if (keys.ctrlKey.isPressed && keys.shiftKey.isPressed)
            {
                Enabled = false;
                Locked = true;
                status = "4DOF · отключено до перезапуска";
            }
        }

        private bool Ready()
        {
            if (!requested || paused || !Application.isFocused || Time.timeScale <= 0f)
            {
                return false;
            }
            if (!flow || !flow.isActiveAndEnabled || !flow.vehicleStop || !flow.vehicleStop.input ||
                    !flow.vehicleStop.vehicle)
            {
                return false;
            }
            if (!flow.view || flow.view.ActiveMode != VrView.ViewMode.VirtualReality)
            {
                return false;
            }
            if (!source || !source.isActiveAndEnabled || !source.body || source.body.isKinematic)
            {
                return false;
            }
            return flow.menuInput && flow.menuInput.source && flow.menuInput.source.isActiveAndEnabled;
        }

        private bool CheckState()
        {
            if (!Ready() || running && MotionClock.Now - lastSample > Timeout)
            {
                Stop();
                return false;
            }
            if (!flow.DrivingOutputsAllowed)
            {
                bool tracking = flow.view.LiveTrackingAvailable && !flow.view.TrackingRecoveryRequired;
                bool onPause = flow.State == GameFlow.FlowState.Paused;
                bool releasing = resume && flow.State == GameFlow.FlowState.Driving && flow.vehicleStop.input.ControlsLocked;
                bool healthy = tracking && !flow.view.IsTransitioning && flow.menuInput.source.DrivingFault == null;
                if (running && !tracking && flow.State == GameFlow.FlowState.Driving)
                {
                    flow.Pause();
                }
                Stop(healthy && (onPause || releasing));
                return false;
            }
            return true;
        }

        private bool AtRest()
        {
            var car = flow.vehicleStop.vehicle;
            if (!resume && car.Direction != DriveDirection.Neutral)
            {
                return false;
            }
            return flow.menuInput.source.AtRest && car.SpeedKph <= .08f && car.ThrottlePosition <= .02f &&
                source.body.angularVelocity.sqrMagnitude < .08f;
        }

        private void LateUpdate()
        {
            if (running || resume)
            {
                CheckState();
            }
        }

        private void FixedUpdate()
        {
            if (!CheckState())
            {
                return;
            }

            double now = MotionClock.Now;
            if (!running)
            {
                if (owner && owner != this || !AtRest())
                {
                    return;
                }
                owner = this;
                running = true;
                resume = false;
                source.Clear();
            }
            if (!source.Sample(Time.fixedDeltaTime))
            {
                Stop();
                return;
            }
            lastSample = now;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            bool starting = sender == null;
            if (!starting && !sender.IsSending)
            {
                Stop();
                return;
            }
            if (starting)
            {
                sender = new MotionTelemetrySender
                {
                    RequireFreshSamples = true
                };
            }
            sender.Publish(source.Pitch, source.Roll, source.Yaw, source.Surge, source.Sway, source.Heave, now, Timeout);
            if (starting)
            {
                sender.Start();
            }
            if (sender.PacketsWritten > 0)
            {
                status = "4DOF · идёт запись в канал X-DOF";
            }
            else
            {
                status = "4DOF · открытие канала";
            }
#else
            status = "4DOF · проверка без передачи на платформу";
#endif
        }

        private void Stop(bool normalPause = false)
        {
            if (!running && (!resume || normalPause))
            {
                return;
            }
            running = false;
            resume = normalPause;
            if (source)
            {
                source.Clear();
            }
            status = Waiting;
            if (resume)
            {
                status = "4DOF · пауза, отпустите газ и выровняйте руль";
            }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            sender?.Dispose();
            if (sender != null && (sender.LastError != null || sender.WorkerAlive))
            {
                requested = false;
                resume = false;
                status = "4DOF · сбой передачи, включите заново на стоянке";
                if (sender.ChannelConflict)
                {
                    status = "4DOF · другой симулятор занял канал";
                }
                Debug.LogWarning("4DOF: " + sender.LastError);
            }
            sender = null;
#endif
            if (!resume)
            {
                owner = null;
            }
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                Stop();
            }
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused)
            {
                Stop();
            }
        }

        private void OnDisable() => Stop();
        private void OnApplicationQuit() => Stop();
    }
}
