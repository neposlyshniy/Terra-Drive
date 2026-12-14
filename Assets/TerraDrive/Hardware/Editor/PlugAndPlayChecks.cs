using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using TerraDrive.Motion;
using UnityEngine;

namespace TerraDrive.Hardware.Editor
{
    public static class PlugAndPlayChecks
    {
        public static string Run()
        {
            var checks = new List<object>();
            void C(string name, bool pass) { checks.Add(new { name, pass }); if (!pass) throw new InvalidOperationException(name); }
            string dir = Path.GetFullPath("Library/HardwarePlugAndPlayQA/" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string config = Path.Combine(dir, "University-Hardware.json"), receipts = Path.Combine(dir, "receipts.json");
            var store = new StationApprovalStore(config, receipts, "SOFTWARE-QA-ONLY"); store.Load();
            var motion=store.Configuration.motion;motion.controller="QA controller";motion.profile="QA profile";motion.softwareVersion="QA version";motion.receiverProcessName="QAReceiver";
            C("fresh installation has no approvals", !store.Approved(false) && !store.Approved(true));
            C("legacy mapping is identity", StationChannelProcessor.Valid(store.Configuration.motion.channels));
            var known = new MotionChannels(1.25, -2.5, 3.75, 4.125, -5.5, 6.875);
            var mapper = new StationChannelProcessor();
            C("original six channels unchanged by default", mapper.Process(known, store.Configuration.motion.channels, .02, out var output) && Enumerable.Range(0,6).All(i=>known[i]==output[i]));
            var channels = StationChannel.Legacy(); channels[0].source="Heave";channels[0].scale=-2;channels[0].offset=1;
            mapper.Reset(); C("source remap, inversion, gain and offset", mapper.Process(known,channels,.02,out output)&&output.Pitch==-12.75);
            channels[0].absoluteLimit=3;mapper.Reset();C("absolute clamp",mapper.Process(known,channels,.02,out output)&&output.Pitch==-3);
            channels[0].slewPerSecond=2;mapper.Reset();C("slew from zero on first sample",mapper.Process(known,channels,.1,out output)&&Math.Abs(output.Pitch+.2)<1e-6);
            channels[0].slewPerSecond=0;channels[0].smoothingSeconds=.1f;mapper.Reset();C("exponential smoothing",mapper.Process(known,channels,.1,out output)&&output.Pitch<0&&output.Pitch>-3);
            channels[2].source="Velocity X";C("unknown channel label rejected",!mapper.Process(known,channels,.02,out _));
            channels=StationChannel.Legacy();channels[1].scale=float.NaN;C("nonfinite gain rejected",!mapper.Process(known,channels,.02,out _));
            channels=StationChannel.Legacy();channels[1].slewPerSecond=-1;C("negative limit rejected",!mapper.Process(known,channels,.02,out _));
            channels=StationChannel.Legacy();C("nonfinite source rejected",!mapper.Process(new MotionChannels(double.NaN,0,0,0,0,0),channels,.02,out _));
            C("nonpositive time rejected",!mapper.Process(known,channels,0,out _));
            bool denied=false;try{store.Approve(true,new StationTestReceipt(),"QA-RECEIVER-HASH");}catch(InvalidOperationException){denied=true;}
            C("empty evidence cannot grant approval",denied&&!File.Exists(receipts));
            StationTestReceipt Evidence()=>new StationTestReceipt{operatorName="SOFTWARE QA - not physical test",movementObservation="Simulated observation only",stopObservation="Simulated stop only",externalSafetyObservation="QA fixture - no real equipment",successfulTrials=1,stopsObserved=1,writes=20,activeSeconds=1};
            var missing=Evidence();missing.stopsObserved=0;denied=false;try{store.Approve(true,missing,"QA-RECEIVER-HASH");}catch(InvalidOperationException){denied=true;}C("missing stop evidence denied",denied);
            store.Approve(true,Evidence(),"QA-RECEIVER-HASH");C("valid fixture receipt accepted only by fixture store",store.Approved(true,"QA-RECEIVER-HASH"));
            var reload=new StationApprovalStore(config,receipts,"SOFTWARE-QA-ONLY");reload.Load();C("approval survives reload",reload.Approved(true,"QA-RECEIVER-HASH"));
            var other=new StationApprovalStore(config,receipts,"DIFFERENT-SOFTWARE-PC");other.Load();C("another computer denied automatically",!other.Approved(true,"QA-RECEIVER-HASH"));
            var unidentified=new StationApprovalStore(config,receipts,"");unidentified.Load();C("unknown machine denied",!unidentified.Approved(true,"QA-RECEIVER-HASH"));
            reload.Configuration.motion.channels[0].scale=2;C("changed intensity invalidates receipt",!reload.Approved(true,"QA-RECEIVER-HASH"));
            reload.Configuration.motion.channels[0].scale=-1;C("changed polarity invalidates receipt",!reload.Approved(true,"QA-RECEIVER-HASH"));
            denied=false;try{store.Approve(false,Evidence());}catch(InvalidOperationException){denied=true;}
            C("even complete FFB evidence is permanently rejected",denied&&!store.Approved(false));
            var legacyForce=new StationForceFeedback{operatorApproved=true,maximumFraction=.1f};
            C("legacy FFB approval cannot enable force",!legacyForce.IsApproved&&!TerraDrive.Input.Moza.ForceFeedbackPolicy.GameOutputEnabled);
            store.Approve(true,Evidence(),"QA-RECEIVER-HASH");C("motion receipt tied to receiver binary",store.Approved(true,"QA-RECEIVER-HASH")&&!store.Approved(true,"REPLACED-BINARY"));
            motion.channels[1].scale=-1;C("mapping change invalidates platform receipt",!store.Approved(true,"QA-RECEIVER-HASH"));motion.channels[1].scale=1;
            store.SaveConfiguration();string json=File.ReadAllText(config);
            C("configuration has no approval flags or computer name",!json.Contains("operatorApproved")&&!json.Contains("approvedComputer")&&!json.Contains("Confirmed"));
            C("saved configuration contains no FFB controls",!json.Contains("forceFeedback"));
            var oldForceReceipt=Evidence();oldForceReceipt.configurationHash=store.ConfigurationHash(false);oldForceReceipt.machineHash=store.MachineHash;oldForceReceipt.receiverHash="";
            store.Approvals.forceFeedback=oldForceReceipt;C("old complete FFB receipt remains disabled",!store.Approved(false));
            string legacy="{\"schema\":1,\"approvedComputer\":\"ANY\",\"forceFeedback\":{\"maximumFraction\":0.01,\"operatorApproved\":true},\"motion\":{\"operatorApproved\":true}}";
            File.WriteAllText(Path.Combine(dir,"legacy.json"),legacy);
            var migrated=new StationApprovalStore(Path.Combine(dir,"legacy.json"),Path.Combine(dir,"never-approved.json"),"SOFTWARE-QA-ONLY");migrated.Load();
            C("legacy flags cannot activate outputs",!migrated.Approved(false)&&!migrated.Approved(true)&&!migrated.Configuration.forceFeedback.operatorApproved);
            File.WriteAllText(Path.Combine(dir,"bad.json"),"{bad");var bad=new StationApprovalStore(Path.Combine(dir,"bad.json"),receipts,"SOFTWARE-QA-ONLY");bad.Load();C("corrupt configuration fails closed",bad.Error!=null&&!bad.Approved(false)&&!bad.Approved(true,"QA-RECEIVER-HASH"));
            File.WriteAllText(receipts,"{bad");reload=new StationApprovalStore(config,receipts,"SOFTWARE-QA-ONLY");reload.Load();C("corrupt receipt fails closed",reload.Error!=null&&!reload.Approved(false)&&!reload.Approved(true,"QA-RECEIVER-HASH"));
            C("atomic writes retain previous copy",File.Exists(config+".bak"));
            store.Revoke(true);C("revoke removes platform receipt",!store.Approved(true,"QA-RECEIVER-HASH"));
            reload=new StationApprovalStore(config,receipts,"SOFTWARE-QA-ONLY");reload.Load();C("revoke persists on reload",!reload.Approved(true,"QA-RECEIVER-HASH"));
            var freshEvidence=Evidence();store.Approve(true,freshEvidence,"QA-RECEIVER-HASH");freshEvidence.operatorName="";
            C("approved evidence cannot be mutated through caller reference",store.Approved(true,"QA-RECEIVER-HASH"));
            var import=JsonUtility.FromJson<UniversityStationProfile>(File.ReadAllText("Tools/University/University-Hardware.json"));
            C("packaged schema 2 default mapping is valid",import.schema==2&&StationChannelProcessor.Valid(import.motion.channels));
            C("real output remains unavailable in Editor",Application.platform!=RuntimePlatform.WindowsPlayer);
            string report=Newtonsoft.Json.JsonConvert.SerializeObject(new{status="PASS",checks,fixtureDirectory=dir,physicalHardwareTested=false},Newtonsoft.Json.Formatting.Indented);
            Directory.CreateDirectory("Library/HardwarePlugAndPlayQA");File.WriteAllText("Library/HardwarePlugAndPlayQA/results.json",report);return report;
        }
    }
}
