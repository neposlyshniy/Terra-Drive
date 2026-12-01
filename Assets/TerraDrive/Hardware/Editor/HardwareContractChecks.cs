#if UNITY_EDITOR_WIN
using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;
using UnityEditor;
using _4DOF;
using TerraDrive.Input.Moza;
using mozaAPI;

namespace TerraDrive.Hardware.Editor
{
    /// <summary>Fake SDK and private GUID-named MMF only. Never opens the X-DOF channel.</summary>
    public static class HardwareContractChecks
    {
        [MenuItem("Tools/Terra Drive/Hardware/Run software contract checks")]
        private static void Menu()=>UnityEngine.Debug.Log(Run());
        public static string Run()
        {
            if(EditorApplication.isPlaying||WindowsMozaDevice.HasOwner||NativeMozaSdkApi.InstallCalls!=0)
                throw new InvalidOperationException("Run offline contracts outside Play, before any real SDK session; restart Editor if needed.");
            var checks=new List<object>();var channels=new List<string>();
            void Check(string name,bool ok){checks.Add(new{name,passed=ok});if(!ok)throw new InvalidOperationException(name);}
            bool Close(double a,double b)=>Math.Abs(a-b)<.0001;
            Check("48 bytes / six doubles / imported name and nominal 20 ms",MotionTelemetrySender.PayloadBytes==48&&MotionTelemetrySender.MapName=="2DOFMemoryDataGrabber"&&MotionTelemetrySender.SendIntervalMs==20);
            bool rejected=false;try{MotionTelemetrySender.CreateDiagnosticSender(MotionTelemetrySender.MapName);}catch(ArgumentException){rejected=true;}
            Check("diagnostic factory rejects actual platform map before I/O",rejected);
            string name="TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N");channels.Add(name);
            using(var sender=MotionTelemetrySender.CreateDiagnosticSender(name))
            {
                sender.Data.Set(1.25f,-2.5f,3.75f,4.125f,-5.5f,6.875f);sender.Start();sender.Start();
                Wait(()=>sender.SharedMemoryOpened||sender.LastError!=null);Check("private map initializes without X-DOF",sender.SharedMemoryOpened&&sender.LastError==null);
                using(var reader=MemoryMappedFile.OpenExisting(name))using(var view=reader.CreateViewAccessor(0,48,MemoryMappedFileAccess.Read))
                {
                    var values=new double[6];view.ReadArray(0,values,0,6);
                    Check("exact channel order and double layout, no TEST header",values.SequenceEqual(new double[]{1.25,-2.5,3.75,4.125,-5.5,6.875}));
                    long before=sender.PacketsWritten;var watch=Stopwatch.StartNew();Thread.Sleep(1000);double hz=(sender.PacketsWritten-before)/watch.Elapsed.TotalSeconds;
                    Check("worker continues publishing on isolated channel",sender.IsSending&&sender.PacketsWritten>before);
                    checks.Add(new{name="observed private writer frequency (not hardware)",observedHz=hz,nominalHz=50});
                    sender.Stop();view.ReadArray(0,values,0,6);Check("stop joins worker and preserves imported final-zero packet",!sender.IsSending&&values.All(v=>v==0));
                    sender.Start();Wait(()=>sender.SharedMemoryOpened||sender.LastError!=null);Check("explicit restart after stop",sender.IsSending&&sender.SharedMemoryOpened);
                    sender.Data.Pitch=float.NaN;Wait(()=>!sender.IsSending);Check("NaN stops publication with a visible error",sender.LastError!=null&&sender.LastError.Contains("Non-finite"));
                    view.ReadArray(0,values,0,6);Check("invalid numeric data never reaches private reader",values.All(v=>!double.IsNaN(v)&&!double.IsInfinity(v)));
                    sender.Stop();
                }
            }
            name="TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N");channels.Add(name);
            // Windows maps are page-rounded; a short mapping is not a reliable fault.
            // A different kernel-object type sharing this private name deterministically rejects MMF creation.
            using(var occupied=new EventWaitHandle(false,EventResetMode.AutoReset,name))using(var failed=MotionTelemetrySender.CreateDiagnosticSender(name))
            {failed.Start();Wait(()=>failed.LastError!=null);Check("map/view initialization error caught on worker, no unhandled exception",failed.LastError!=null&&!failed.IsSending);failed.Stop();}
            var data=new MotionTelemetryData();var buffer=new double[6];data.Heave=float.PositiveInfinity;Check("infinite channel rejected atomically",!data.TryCopyFinite(buffer));data.Reset();Check("reset restores a finite packet",data.TryCopyFinite(buffer)&&buffer.All(v=>v==0));
            var api=new FakeRangeSdk();
            using(var device=new WindowsMozaDevice(api))
            {
                Check("fake SDK starts",device.Start());api.Data.fSteeringWheelAngle=450;Check("900-degree range: +450 degrees maps +1",Close(device.Poll(10).Steering,1)&&device.SteeringRangeDegrees==900);
                api.Data.fSteeringWheelAngle=-450;Check("900-degree range: -450 degrees maps -1",Close(device.Poll(10.1).Steering,-1));
                api.Data.fSteeringWheelAngle=225;Check("900-degree range: +225 degrees maps half input",Close(device.Poll(10.2).Steering,.5));
                api.Data.fSteeringWheelAngle=0;api.Data.steeringWheelAxle=32767;Check("actual physical center preferred over inconsistent raw axis",device.Poll(10.3).Steering==0);
                api.Data.fSteeringWheelAngle=float.NaN;Check("unavailable angle falls back to finite signed axis",device.Poll(10.4).Steering==1&&!device.UsingAngleNormalization);
                api.Data.leftRocker5_8=new HIDRocker{rockerDatas=new[]{ROCKEREDIR.RIGHTUP}};api.Data.rightRocker9_12=new HIDRocker{rockerDatas=new[]{ROCKEREDIR.DOWM}};
                device.Poll(10.5);Check("hat mode reaches SDK logical D-pad bits",device.Buttons.Held(5)&&device.Buttons.Held(6)&&device.Buttons.Held(11)&&!device.Buttons.Held(7));
                api.Data.buttons[1]=new HIDButton{startValue=false,changeNum=2};device.Poll(10.6);Check("complete quick tap retains press event while final held state is false",device.Buttons.Pressed(1)&&!device.Buttons.Held(1));
                api.Data.buttons[1]=new HIDButton{startValue=true,changeNum=1};device.Poll(10.7);Check("release alone is not interpreted as another press",!device.Buttons.Pressed(1));
                api.Code=ERRORCODE.NODEVICES;Check("disconnect invalidates axes/buttons and physical range",!device.Poll(10.8).Connected&&!device.Buttons.Valid&&float.IsNaN(device.SteeringRangeDegrees));
                api.Code=ERRORCODE.NORMAL;api.Data.fSteeringWheelAngle=450;device.Poll(10.9);Check("reconnect queries range again",api.RangeReads==2);
                api.Code=ERRORCODE.NODEVICES;device.Poll(11);api.Code=ERRORCODE.NORMAL;api.ThrowRange=true;Check("optional range read failure retains usable HID fallback",device.Poll(11.1).Connected&&!device.UsingAngleNormalization);
                api.Data.throttle=32767;api.Data.brake=-32768;var sample=device.Poll(11.2);Check("two pedals need no clutch device",sample.Throttle==1&&sample.Brake==0);
            }
            Check("native MOZA SDK never installed",NativeMozaSdkApi.InstallCalls==0);
            var station = UnityEngine.JsonUtility.FromJson<UniversityStationProfile>(
                File.ReadAllText("Tools/University/University-Hardware.json"));
            Check("shipped profile cannot arm either output", station.schema == 1 &&
                !station.IsApprovedComputer(System.Environment.MachineName) && !station.motion.IsApproved && !station.forceFeedback.IsApproved);
            station.approvedComputer = "LAB-QA";
            Check("approved outputs are scoped to the verified computer",
                station.IsApprovedComputer("lab-qa") && !station.IsApprovedComputer("other-pc"));
            var controls = UnityEngine.ScriptableObject.CreateInstance<SimulatorControls>();
            station.controls.useFileCalibration = true;
            Check("stand calibration accepted using runtime validator",
                station.ApplyControls(controls,out _) && controls.calibration.Validate(out _));
            int firstButton = controls.menu[0];
            station.controls.menu[0] = station.controls.menu[1];
            Check("invalid mapping rejected without changing the running controls",
                !station.ApplyControls(controls,out _) && controls.menu[0] == firstButton);
            UnityEngine.Object.DestroyImmediate(controls);
            var approvals = new StationMotion
            {
                transport = MotionTelemetrySender.MapName,
                controller = "QA controller", softwareVersion = "QA version", profile = "QA profile",
                receiverProcessName = "XDOF-QA",
                operatorApproved = true, channelOrderUnitsAndSignsConfirmed = true, controllerLimitsConfirmed = true,
                dataLossAndNeutralConfirmed = true, emergencyStopConfirmed = true
            };
            Check("legacy transport requires a complete stand approval", approvals.IsApproved);
            approvals.receiverProcessName = "";
            Check("missing capture-process identity blocks automatic output", !approvals.IsApproved);
            approvals.receiverProcessName = "XDOF-QA";
            approvals.emergencyStopConfirmed = false;
            Check("missing emergency stop confirmation blocks legacy output", !approvals.IsApproved);
            approvals.emergencyStopConfirmed = true;
            approvals.transport = "undocumented protocol";
            Check("an unsupported platform transport cannot be armed", !approvals.IsApproved);
            Check("FFB rejects invalid or excessive limits and requires approval",
                !new StationForceFeedback { operatorApproved = true, maximumFraction = float.NaN }.IsApproved &&
                !new StationForceFeedback { operatorApproved = true, maximumFraction = .11f }.IsApproved &&
                !new StationForceFeedback { maximumFraction = .01f }.IsApproved &&
                new StationForceFeedback { operatorApproved = true, maximumFraction = .01f }.IsApproved);
            return HardwareReadinessAudit.Save("hardware-contract-checks",new{status="PASS",checks,privateChannels=channels,actualXDOFChannelOpened=false,realHardwareTested=false});
        }
        private static void Wait(Func<bool> done)
        {var watch=Stopwatch.StartNew();while(!done()){if(watch.ElapsedMilliseconds>1500)throw new TimeoutException("Private diagnostic worker");Thread.Sleep(5);}}
        private sealed class FakeRangeSdk:IMozaSdkApi,IMozaSteeringRangeApi
        {
            public ERRORCODE Code=ERRORCODE.NORMAL;public bool ThrowRange;public int RangeReads;
            public HIDData Data=new(){buttons=new HIDButton[128],throttle=-32768,brake=-32768,handbrake=-32768};
            public void Install(){}public void Remove(){}
            public HIDData Read(ref ERRORCODE error){error=Code;return Data;}
            public float ReadRange(ref ERRORCODE error){RangeReads++;if(ThrowRange)throw new InvalidOperationException("Injected metadata failure");error=ERRORCODE.NORMAL;return 900;}
        }
    }
}
#endif
