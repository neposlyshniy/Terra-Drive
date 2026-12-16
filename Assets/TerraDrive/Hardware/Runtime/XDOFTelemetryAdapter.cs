using System;
using System.Threading;
using _4DOF;
using TerraDrive.Game;
using TerraDrive.Motion;
using UnityEngine;
namespace TerraDrive.Hardware
{
    /// <summary>Publishes the six DUSTBOUND-conditioned channels through the existing guarded transport.</summary>
    [DisallowMultipleComponent,DefaultExecutionOrder(600)]
    public sealed class XDOFTelemetryAdapter:MonoBehaviour
    {
        public VehicleMotionTelemetry source;
        [Header("OFF by default. Enabling alone never starts hardware output.")]
        public bool hardwareOutputEnabled;
        public bool formatAndUnitsConfirmed,profileAndSignsConfirmed,dataLossResponseConfirmed;
        [Tooltip("Record actual university X-DOF version/profile, not an assumed model.")]
        public string confirmedXDofVersion,confirmedProfile;
        public string Status {get;private set;}="Output disabled";
        public bool Running=>sender!=null&&sender.IsSending;
        public string Channel=>sender?.Channel;
        public long Packets=>sender?.PacketsWritten??0;
        public string Error=>sender?.LastError;
        public long SourceSequence {get;private set;}
        public MotionChannels LastOutput {get;private set;}
        public bool SessionClosed => sender == null && owner != this && hardwareLease == null;
        MotionTelemetrySender sender;
        Mutex hardwareLease;
        bool hardware;
        bool operatorTrial;
        bool diagnosticMapping;
        [NonSerialized] public StationChannel[] outputChannels;
        readonly StationChannelProcessor channelProcessor = new StationChannelProcessor();
        double lastMappedAt;
        GameFlow flow;
        static XDOFTelemetryAdapter owner;
        static MotionTelemetrySender closingWriter;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOwner()=>owner=null;
        void Awake()
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                flow = root.GetComponentInChildren<GameFlow>();
                if (flow != null) break;
            }
        }
        public bool StartDiagnostic(string privateChannel, StationChannel[] mapping = null)
        {
            // Factory validates a private GUID before any memory or thread is opened.
            var candidate=MotionTelemetrySender.CreateDiagnosticSender(privateChannel);
            if (mapping != null && !StationChannelProcessor.Valid(mapping)) { candidate.Dispose(); Status="Invalid diagnostic mapping";return false; }
            diagnosticMapping = mapping != null;
            if (mapping != null) outputChannels = mapping;
            return StartWriter(candidate,false);
        }
        public bool StartHardware()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer)
            { Status = "Hardware output is only available in Windows Player."; return false; }
            if(!hardwareOutputEnabled||!formatAndUnitsConfirmed||!profileAndSignsConfirmed||!dataLossResponseConfirmed||
                string.IsNullOrWhiteSpace(confirmedXDofVersion)||string.IsNullOrWhiteSpace(confirmedProfile))
            {Status="Hardware blocked: enable and confirm X-DOF format, profile and data-loss policy first";return false;}
            if (flow == null || !flow.DrivingOutputsAllowed || !flow.menuInput.source.PhysicalControlsReady)
            {Status="Hardware blocked: active route and live physical controls required";return false;}
            return StartHardwareWriter();
        }
        internal bool StartOperatorTrial()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer || !UniversityStation.SetupMode ||
                HardwareCommissioning.Active?.MotionTrialAuthorized != true)
            { Status = "No current explicit operator hold authorization"; return false; }
            operatorTrial = true;
            if (StartHardwareWriter()) return true;
            operatorTrial = false; return false;
        }
        bool StartHardwareWriter()
        {
            if(sender!=null||owner!=null||closingWriter?.WorkerAlive==true){Status="Another writer/session is active";return false;}
            if (outputChannels != null && !StationChannelProcessor.Valid(outputChannels)) { Status="Invalid output channel mapping";return false; }
            try
            {
                hardwareLease=new Mutex(true,"TerraDrive_XDOF_ProductionWriter",out bool created);
                if(!created){hardwareLease.Dispose();hardwareLease=null;Status="Another application owns the hardware writer";return false;}
                return StartWriter(new MotionTelemetrySender(),true);
            }
            catch(Exception e){StopOutput();Status=e.Message;return false;}
        }
        bool StartWriter(MotionTelemetrySender candidate,bool real)
        {
            if(!Application.isPlaying||!isActiveAndEnabled||sender!=null||owner!=null||closingWriter?.WorkerAlive==true)
            {candidate.Dispose();Status="Start rejected: inactive or duplicate writer";if(real)ReleaseLease();return false;}
            if(!TryFrame(out var frame))
            {candidate.Dispose();Status="Start rejected: no fresh vehicle sample";if(real)ReleaseLease();return false;}
            owner=this;hardware=real;sender=candidate;sender.RequireFreshSamples=true;
            channelProcessor.Reset(); lastMappedAt=frame.Timestamp-.02;
            Publish(frame);sender.Start();Status=real?"HARDWARE writer requested — no receiver acknowledgement":"Private 48-byte diagnostic writer";
            return true;
        }
        bool TryFrame(out MotionFrame frame)
        {
            frame=source!=null?source.Snapshot:default;
            return Application.isFocused&&Time.timeScale>0&&flow!=null&&flow.DrivingOutputsAllowed&&
                (!hardware || flow.menuInput.source.PhysicalControlsReady) && source!=null&&source.isActiveAndEnabled&&
                VehicleMotionTelemetry.ActiveSource==source&&frame.IsFreshAt(MotionClock.Now,source.staleAfterSeconds);
        }
        void Publish(MotionFrame frame)
        {
            var v=frame.Filtered;
            if ((hardware || diagnosticMapping) && outputChannels != null && !channelProcessor.Process(v, outputChannels, frame.Timestamp-lastMappedAt, out v))
                throw new InvalidOperationException("Invalid transformed X-DOF sample");
            lastMappedAt=frame.Timestamp;
            LastOutput=v;
            sender.Publish((float)v[0],(float)v[1],(float)v[2],(float)v[3],(float)v[4],(float)v[5],frame.Timestamp,source.staleAfterSeconds);
            SourceSequence=frame.Sequence;
        }
        void LateUpdate()
        {
            source?.SetGameSuspended(flow == null || !flow.DrivingOutputsAllowed || !Application.isFocused || TerraDrive.Hardware.SimulatorControls.Capturing);
            if(sender==null)return;
            if(hardware&&(operatorTrial ? HardwareCommissioning.Active?.MotionTrialAuthorized != true :
                !hardwareOutputEnabled||!formatAndUnitsConfirmed||!profileAndSignsConfirmed||!dataLossResponseConfirmed))
            {StopOutput();Status="Hardware authorization removed";return;}
            if(!TryFrame(out var frame)){StopOutput();Status="Stopped: missing, paused, stale or unfocused source";return;}
            if(!sender.IsSending)
            {
                string error = sender.LastError;
                StopOutput();
                Status = "Writer stopped: " + error;
                return;
            }
            if(frame.Sequence!=SourceSequence)
                try { Publish(frame); } catch (Exception e) { StopOutput(); Status=e.Message; }
        }
        public void StopOutput()
        {
            hardwareOutputEnabled=false;
            operatorTrial=false;
            sender?.Dispose();
            if(sender?.WorkerAlive==true){closingWriter=sender;Status="Writer is still closing; new sessions are blocked";return;}
            closingWriter=null;sender=null;hardware=false;SourceSequence=0;
            if(owner==this)owner=null;ReleaseLease();Status="Output disabled";
        }
        void ReleaseLease(){if(hardwareLease==null)return;try{hardwareLease.ReleaseMutex();}catch(ApplicationException){}hardwareLease.Dispose();hardwareLease=null;}
        void OnApplicationPause(bool paused){if(paused)StopOutput();}
        void OnApplicationFocus(bool focused){if(!focused)StopOutput();}
        void OnDisable()=>StopOutput();
        void OnDestroy()=>StopOutput();
        void OnApplicationQuit()=>StopOutput();
    }
}
