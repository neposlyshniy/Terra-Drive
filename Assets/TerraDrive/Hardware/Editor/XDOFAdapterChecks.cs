using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using TerraDrive.Motion;
using _4DOF;
using Object=UnityEngine.Object;
namespace TerraDrive.Hardware.Editor
{
    public static class XDOFAdapterChecks
    {
        static XDOFTelemetryAdapter adapter;static Process receiver;static string report,pending;static double end;
        static bool waitingStop;static object stopObservations;
        static readonly List<double[]> published=new();static long lastSequence;
        static StationChannel[] mapping;
        public static string Result {get;private set;}="Not run";
        public static void Start(bool configuredMapping = false)
        {
            if(!EditorApplication.isPlaying||adapter!=null)throw new InvalidOperationException("Offline Play required");
            adapter=Object.FindFirstObjectByType<XDOFTelemetryAdapter>();
            if(adapter==null||adapter.Running||adapter.hardwareOutputEnabled)throw new InvalidOperationException("Expected disabled scene adapter");
            if(adapter.StartHardware())throw new InvalidOperationException("Hardware gate failed");
            string channel="TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N");
            mapping = configuredMapping ? StationChannel.Legacy() : null;
            if (mapping != null) { mapping[0].source="Heave";mapping[0].scale=-.5f;mapping[0].offset=1; }
            // Start on a normal Editor callback, not during the MCP compilation stall.
            report=Path.GetFullPath(SimulatorPreparationChecks.Dir+"/"+adapter.gameObject.scene.name+"-independent-receiver.json");
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            string script=File.ReadAllText("Tools/XDOFPrivateReceiver.ps1");
            string invoke="& {\n"+script+"\n} -Channel '"+channel+"' -ReportPath '"+report.Replace("'","''")+"'";
            string exe=Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.System),"WindowsPowerShell/v1.0/powershell.exe");
            receiver=Process.Start(new ProcessStartInfo(exe,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(invoke)))
                {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
            published.Clear();lastSequence=0;Result="Running";end=EditorApplication.timeSinceStartup+12;waitingStop=false;pending=channel;
            // Wait for a normal fresh physics frame after MCP compilation, not an editor delayCall.
            EditorApplication.update+=Tick;
            AssemblyReloadEvents.beforeAssemblyReload+=Abort;
            EditorApplication.playModeStateChanged+=OnState;
        }
        static void Tick()
        {
            if(adapter==null)return;
            if(waitingStop)
            {
                if(!adapter.Running){adapter.source.enabled=true;Finish("PASS",stopObservations);}
                else if(EditorApplication.timeSinceStartup>end)Finish("FAIL source disable did not stop");
                return;
            }
            var f=adapter.source.Snapshot;
            if(pending!=null)
            {
                if(f.IsFreshAt(MotionClock.Now,adapter.source.staleAfterSeconds))
                {if(!adapter.StartDiagnostic(pending,mapping)){Finish("FAIL diagnostic start: "+adapter.Status);return;}pending=null;}
                else if(EditorApplication.timeSinceStartup>end)Finish("FAIL no fresh source after compilation");
                return;
            }
            if(f.Valid&&f.Sequence!=lastSequence){lastSequence=f.Sequence;var row=Enumerable.Range(0,6).Select(i=>(double)(float)f.Raw[i]).ToArray();if(mapping!=null)row[0]=(float)(f.Raw.Heave*-.5+1);published.Add(row);}
            if(receiver!=null&&receiver.HasExited)
            {
                try
                {
                    var parsed=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(report));
                    var received=parsed["rows"]?.ToObject<double[][]>()??Array.Empty<double[]>();
                    int matches=received.Count(row=>published.Any(p=>p.Zip(row,(a,b)=>Math.Abs(a-b)<1e-6).All(v=>v)));
                    bool finite=received.All(v=>v.Length==6&&v.All(x=>!double.IsNaN(x)&&!double.IsInfinity(x)));
                    long packets=adapter.Packets;
                    if(receiver.ExitCode!=0||!finite||matches<5||packets<20)throw new InvalidOperationException("Independent receiver did not match live source: "+matches+" / "+packets);
                    // Source disable closes the actual adapter, without touching the buggy body.
                    adapter.source.enabled=false;waitingStop=true;end=EditorApplication.timeSinceStartup+2;
                    stopObservations=new{matches,received=received.Length,packets,finite,mappingApplied=mapping!=null,hardwareMapOpened=false};
                }
                catch(Exception e){Finish("FAIL "+e);}
                return;
            }
            if(EditorApplication.timeSinceStartup>end)Finish("FAIL receiver timeout");
        }
        static void OnState(PlayModeStateChange s){if(s==PlayModeStateChange.ExitingPlayMode)Abort();}
        static void Abort()=>Finish("Interrupted");
        static void Finish(string status,object observations=null)
        {
            EditorApplication.update-=Tick;AssemblyReloadEvents.beforeAssemblyReload-=Abort;EditorApplication.playModeStateChanged-=OnState;
            string scene=adapter!=null?adapter.gameObject.scene.name:"unknown";
            adapter?.StopOutput();adapter=null;
            if(receiver!=null&&receiver.HasExited){receiver.Dispose();receiver=null;}
            Result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status,observations,independentReceiverReport=report,realHardwareTested=false},Newtonsoft.Json.Formatting.Indented);
            File.WriteAllText(SimulatorPreparationChecks.Dir+"/"+scene+"-adapter.json",Result);
        }
        public static string Contracts()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Stop Play first");
            var s=ScriptableObject.CreateInstance<SimulatorControls>();var g=new TerraDrive.Input.SequentialDirectionGesture();var checks=new List<object>();
            void C(string name,bool pass){checks.Add(new{name,pass});if(!pass)throw new InvalidOperationException(name);}
            C("held on connect blocked",g.Sample(1,.15f,.65f)==0);g.Sample(0,.15f,.65f);
            C("dead zone and hysteresis",g.Sample(.5f,.15f,.65f)==0&&g.Armed);
            C("engage consumes",g.Sample(.7f,.15f,.65f)==1&&!g.Armed);
            C("opposite without centre blocked",g.Sample(-1,.15f,.65f)==0);
            g.Sample(0,.15f,.65f);C("reverse after centre",g.Sample(-1,.15f,.65f)==-1);
            C("reject moving",!TerraDrive.Input.T16000MDirectionSelector.Permitted(.11f,0,1,s));
            C("reject gas",!TerraDrive.Input.T16000MDirectionSelector.Permitted(0,.03f,1,s));
            C("reject no brake",!TerraDrive.Input.T16000MDirectionSelector.Permitted(0,0,0,s));
            C("reject NaN",!TerraDrive.Input.T16000MDirectionSelector.Permitted(float.NaN,0,1,s));
            C("rest with brake accepted",TerraDrive.Input.T16000MDirectionSelector.Permitted(0,0,.5f,s));
            C("SDK preset valid",s.Valid(out _));s.seatToggle=s.ignition;C("duplicate cockpit button rejected",!s.Valid(out _));Object.DestroyImmediate(s);
            using(var sender=MotionTelemetrySender.CreateDiagnosticSender("TerraDrive_XDOF_AUDIT_"+Guid.NewGuid().ToString("N")))
            {
                sender.RequireFreshSamples=true;sender.Publish(1,2,3,4,5,6,MotionClock.Now,.12);sender.Start();
                Thread.Sleep(250);C("worker freshness gate stops without Unity callback",!sender.IsSending&&sender.LastError!=null&&sender.LastError.Contains("expired"));
            }
            bool refused=false;try{MotionTelemetrySender.CreateDiagnosticSender(MotionTelemetrySender.MapName);}catch(ArgumentException){refused=true;}
            C("diagnostic path refuses real channel before I/O",refused);
            string result=Newtonsoft.Json.JsonConvert.SerializeObject(new{status="PASS",checks},Newtonsoft.Json.Formatting.Indented);
            Directory.CreateDirectory(SimulatorPreparationChecks.Dir);File.WriteAllText(SimulatorPreparationChecks.Dir+"/contracts.json",result);return result;
        }
    }
}
