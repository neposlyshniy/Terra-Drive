#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Threading;
using mozaAPI;
using TerraDrive.Game;
using TerraDrive.Input.Moza;
using TerraDrive.Input.Moza.Editor;
using TerraDrive.Motion;
using TerraDrive.VR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using Object = UnityEngine.Object;

namespace TerraDrive.Hardware.Editor
{
    // Fake SDK only. These checks must never install the vendor SDK or open a hardware output.
    public static class UrgentVRHotfixChecks
    {
        const string Dir = "Library/UrgentVRFix";
        static readonly List<object> checks = new();
        static void Check(string name, bool pass)
        {
            checks.Add(new { name, pass });
            if (!pass)
            {
                if (source != null) Save("failure-state.json", new { source.Mode, source.backend, source.Selected, source.WheelAvailable, source.OwnsInput, source.Error, source.DeviceState, source.CommandGate, source.Raw.Timestamp, now = MotionClock.Now, source.vehicleInput.isActiveAndEnabled, timeScale = Time.timeScale, reads = sdk?.Reads, started = buffered?.IsStarted });
                throw new InvalidOperationException(name);
            }
        }
        static void Wait(Func<bool> ready, int timeout = 2500)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeout);
            while (!ready()) { if (DateTime.UtcNow >= until) throw new TimeoutException("Fake acquisition test timed out"); Thread.Sleep(5); }
        }
        static void Save(string file, object data)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Dir + "/" + file, Newtonsoft.Json.JsonConvert.SerializeObject(data, Newtonsoft.Json.Formatting.Indented));
        }
        public static void RunOffline()
        {
            try
            {
                checks.Clear();
                Check("FFB remains permanently disabled", !ForceFeedbackPolicy.GameOutputEnabled);
                Save("existing-moza.json", Newtonsoft.Json.JsonConvert.DeserializeObject(MozaInputValidation.CheckMathAndSdkFacade()));
                // HardwareContractChecks still asserts the retired schema-1 profile; use
                // the current schema-2/receipt tests rather than weakening that protection.
                Save("existing-hardware.json", Newtonsoft.Json.JsonConvert.DeserializeObject(PlugAndPlayChecks.Run()));
                var fake = new FakeSdk();
                using (var buffer = new BufferedMozaDevice(fake))
                {
                    Check("buffer starts once", buffer.Start() && buffer.Start());
                    Wait(() => buffer.Poll(0).Connected);
                    int before = fake.Reads;
                    Thread.Sleep(600); // Deliberately stall the caller, not the SDK thread.
                    var frame = buffer.Poll(MotionClock.Now);
                    Check("SDK polls continue during a 600ms render-thread stall", fake.Reads > before + 15);
                    Check("post-stall receipt is fresh without extending timeout", frame.Fresh(MotionClock.Now, .25));
                    buffer.CaptureButtons();
                    fake.Pulse = 1;
                    Wait(() => fake.Pulse == 0);
                    Thread.Sleep(100);
                    Check("short press between render frames is latched", buffer.CaptureButtons().Pressed(1));
                    Check("latched press is consumed only once", !buffer.CaptureButtons().Pressed(1));
                    var cached = frame;
                    fake.Mode = 2;
                    Wait(() => buffer.Error != null && buffer.Error.Contains("cycle data loss"));
                    Check("cycle overrun preserves fresh valid axes", buffer.Poll(MotionClock.Now).Fresh(MotionClock.Now, .25));
                    fake.Mode = 3;
                    Wait(() => fake.InBlockedRead);
                    Thread.Sleep(350);
                    Check("cached native read cannot refresh its own timestamp", !buffer.Poll(MotionClock.Now).Fresh(MotionClock.Now, .25));
                    Check("original copied sample also expires", !cached.Fresh(MotionClock.Now, .25));
                    fake.Mode = 0; fake.Unblock.Set();
                    Wait(() => buffer.Poll(MotionClock.Now).Fresh(MotionClock.Now, .25));
                    fake.Mode = 1;
                    Wait(() => buffer.State == MozaDeviceState.NoDevice);
                    Check("real disconnect code invalidates commands immediately", !buffer.Poll(MotionClock.Now).Connected);
                    fake.Mode = 0;
                    Wait(() => buffer.Poll(MotionClock.Now).Connected);
                    Check("reconnection publishes a new valid receipt", buffer.Poll(MotionClock.Now).Sequence > frame.Sequence);
                }
                Check("SDK install/read/remove all use one thread", fake.Installs == 1 && fake.Removes == 1 && !fake.CrossThread);
                var slowCleanup = new FakeSdk { RemoveDelay = 450 };
                var first = new BufferedMozaDevice(slowCleanup); first.Start(); Wait(() => first.Poll(0).Connected);
                first.Dispose();
                var nextApi = new FakeSdk();
                using (var nextSession = new BufferedMozaDevice(nextApi))
                {
                    nextSession.Start(); Wait(() => nextSession.Poll(0).Connected);
                    Check("scene handover waits for slow SDK cleanup without a second owner", slowCleanup.Removes == 1 && nextApi.Installs == 1 && nextSession.Error == null);
                }
                var delayed = new FakeSdk { Delay = 320 };
                using (var facade = new WindowsMozaDevice(delayed))
                {
                    facade.Start();
                    var sample = facade.Poll(MotionClock.Now);
                    Check("receipt timestamp follows a slow SDK call", sample.Fresh(MotionClock.Now, .25));
                }
                var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/TerraDrive/VR/Settings/PCVR_URP.asset");
                Check("PCVR 75 percent scale and 2x MSAA", pipeline != null && Mathf.Approximately(pipeline.renderScale, .75f) && pipeline.msaaSampleCount == 2);
                Check("all four scenes remain enabled", EditorBuildSettings.scenes.Count(s => s.enabled) == 4);
                string channel = "TerraDrive_XDOF_AUDIT_" + Guid.NewGuid().ToString("N");
                using (var sender = _4DOF.MotionTelemetrySender.CreateDiagnosticSender(channel))
                {
                    sender.RequireFreshSamples = true;
                    sender.Publish(1, 2, 3, 4, 5, 6, MotionClock.Now, .25);
                    sender.Start(); Wait(() => sender.SharedMemoryOpened);
                    using var memory = MemoryMappedFile.OpenExisting(channel);
                    using var reader = memory.CreateViewAccessor(0, 48, MemoryMappedFileAccess.Read);
                    var values = new double[6]; reader.ReadArray(0, values, 0, 6);
                    Check("private 4DOF receiver sees original six doubles", values.SequenceEqual(new double[] { 1, 2, 3, 4, 5, 6 }));
                    Wait(() => !sender.IsSending);
                    reader.ReadArray(0, values, 0, 6);
                    Check("4DOF watchdog still stops stale telemetry and sends neutral", values.All(x => x == 0));
                    sender.Stop();
                }
                Check("native SDK never installed by offline checks", NativeMozaSdkApi.InstallCalls == 0);
                CheckXrLifetime();
                Save("offline.json", new { status = "PASS", checks, physicalHardwareTested = false });
                Debug.Log("URGENT VR HOTFIX OFFLINE PASS");
            }
            catch (Exception e) { Save("offline.json", new { status = "FAIL", checks, error = e.ToString() }); throw; }
        }

        internal sealed class FakeSdk : IMozaSdkApi
        {
            public volatile int Mode, Reads, Installs, Removes, Delay, Pulse, RemoveDelay;
            public volatile bool InBlockedRead, CrossThread;
            public volatile float Gas;
            public readonly ManualResetEvent Unblock = new(false);
            int owner;
            void ThreadCheck()
            {
                int id = Thread.CurrentThread.ManagedThreadId;
                if (owner == 0) owner = id;
                if (owner != id) CrossThread = true;
            }
            public void Install() { ThreadCheck(); Interlocked.Increment(ref Installs); }
            public HIDData Read(ref ERRORCODE error)
            {
                ThreadCheck(); Interlocked.Increment(ref Reads);
                if (Delay > 0) Thread.Sleep(Delay);
                if (Mode == 3) { InBlockedRead = true; Unblock.WaitOne(5000); InBlockedRead = false; }
                error = Mode == 1 ? ERRORCODE.NODEVICES : Mode == 2 ? ERRORCODE.COLLECTIONCYCLEDATALOSS : ERRORCODE.NORMAL;
                var data = new HIDData { steeringWheelAxle = 0, throttle = (short)(-32768 + Math.Min(1, Math.Max(0, Gas)) * 65535), brake = short.MinValue, handbrake = short.MinValue, buttons = new HIDButton[128] };
                int button = Interlocked.Exchange(ref Pulse, 0);
                if (button > 0) data.buttons[button] = new HIDButton { startValue = false, changeNum = 2 };
                return data;
            }
            public void Remove() { ThreadCheck(); if (RemoveDelay > 0) Thread.Sleep(RemoveDelay); Interlocked.Increment(ref Removes); }
        }

        sealed class TestLoader : XRLoader
        {
            public int Initializes, Starts, Stops, Deinitializes;
            public override T GetLoadedSubsystem<T>() => default;
            public override bool Initialize() { Initializes++; return true; }
            public override bool Start() { Starts++; return true; }
            public override bool Stop() { Stops++; return true; }
            public override bool Deinitialize() { Deinitializes++; return true; }
        }
        static void CheckXrLifetime()
        {
            var manager = ScriptableObject.CreateInstance<XRManagerSettings>();
            var loader = ScriptableObject.CreateInstance<TestLoader>();
            var root = new GameObject("Offline XR lifetime check") { hideFlags = HideFlags.HideAndDontSave };
            var view = root.AddComponent<VehicleXRMode>();
            var type = typeof(VehicleXRMode);
            const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
            var owner = type.GetField("retainedManager", statics); var retained = type.GetField("retainedSession", statics);
            var oldOwner = owner.GetValue(null); var oldRetained = retained.GetValue(null);
            bool oldBusy = SceneTransfer.Busy; var oldView = SceneTransfer.PreferredView;
            try
            {
                manager.TryAddLoader(loader); manager.InitializeLoaderSync(); manager.StartSubsystems();
                Check("fake XR loader initialized without a headset", manager.activeLoader == loader && loader.Initializes == 1);
                type.GetField("manager", Fields).SetValue(view, manager);
                type.GetField("ownsLoader", Fields).SetValue(view, true);
                owner.SetValue(null, manager); retained.SetValue(null, true);
                typeof(SceneTransfer).GetProperty(nameof(SceneTransfer.Busy)).SetValue(null, true);
                typeof(SceneTransfer).GetProperty(nameof(SceneTransfer.PreferredView)).SetValue(null, VehicleXRMode.ViewMode.VirtualReality);
                type.GetMethod("Shutdown", Fields).Invoke(view, null);
                Check("scene unload retains the owned XR loader", manager.activeLoader == loader && loader.Deinitializes == 0 && loader.Stops == 0);
                type.GetField("ownsLoader", Fields).SetValue(view, true); // next rig adopts the retained owner
                type.GetField("quitting", Fields).SetValue(view, true);
                type.GetMethod("Shutdown", Fields).Invoke(view, null);
                Check("application exit still stops retained XR exactly once", manager.activeLoader == null && loader.Stops == 1 && loader.Deinitializes == 1);
            }
            finally
            {
                owner.SetValue(null, oldOwner); retained.SetValue(null, oldRetained);
                typeof(SceneTransfer).GetProperty(nameof(SceneTransfer.Busy)).SetValue(null, oldBusy);
                typeof(SceneTransfer).GetProperty(nameof(SceneTransfer.PreferredView)).SetValue(null, oldView);
                Object.DestroyImmediate(root); Object.DestroyImmediate(manager); Object.DestroyImmediate(loader);
            }
        }

        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly string[] Scenes = { "MainMenu", "Level01_ForestValley", "Level02_MountainPass", "Level03_AfterRain" };
        static int sceneIndex, phase;
        static double due;
        static GameFlow flow;
        static MozaDrivingInput source;
        static FakeSdk sdk;
        static BufferedMozaDevice buffered;
        static readonly List<object> playResults = new();
        static bool previousPlayOptionsEnabled;
        static EnterPlayModeOptions previousPlayOptions;
        public static void RunPlay()
        {
            previousPlayOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            previousPlayOptions = EditorSettings.enterPlayModeOptions;
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            checks.Clear(); playResults.Clear(); sceneIndex = 0;
            EditorApplication.playModeStateChanged += StateChanged;
            OpenNext();
        }
        static void OpenNext()
        {
            if (sceneIndex == Scenes.Length)
            {
                Save("play.json", new { status = "PASS", checks, scenes = playResults, physicalHardwareTested = false, nativeSdkInstalls = NativeMozaSdkApi.InstallCalls });
                RestorePlayOptions();
                EditorApplication.Exit(0); return;
            }
            EditorSceneManager.OpenScene("Assets/Scenes/" + Scenes[sceneIndex] + ".unity");
            // Temporary profile only; never save the scene or touch the player's profile.
            SessionState.SetBool("TerraDrive.UrgentVRQA", true);
            EditorApplication.isPlaying = true;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void SetTestProfile()
        {
            if (!SessionState.GetBool("TerraDrive.UrgentVRQA", false)) return;
            GameSave.ActiveProfile = "QA_UrgentVRHotfix";
            var save = new GameSave(GameSave.ActiveProfile); save.Data.controlMode = 0; save.Save();
        }
        static void StateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                phase = 0; due = EditorApplication.timeSinceStartup + 1.5;
                EditorApplication.update += Tick;
            }
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool("TerraDrive.UrgentVRQA", false);
                sceneIndex++; EditorApplication.delayCall += OpenNext;
            }
        }
        static void Field(string name, object value) => typeof(MozaDrivingInput).GetField(name, Fields).SetValue(source, value);
        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < due) return;
            try
            {
                switch (phase++)
                {
                    case 0:
                        flow = Object.FindFirstObjectByType<GameFlow>(); source = flow.menuInput.source;
                        flow.ReloadProfile("QA_UrgentVRHotfix");
                        source.RetryDevice(); source.Mode = DrivingInputMode.MOZA; source.backend = MozaBackend.WindowsSdk;
                        sdk = new FakeSdk(); buffered = new BufferedMozaDevice(sdk); buffered.Start();
                        Field("device", buffered); Field("configured", true); Field("appliedMode", DrivingInputMode.MOZA); Field("appliedBackend", MozaBackend.WindowsSdk);
                        break;
                    case 1:
                        Check(Scenes[sceneIndex] + " acquires fake MOZA", source.WheelAvailable && (flow.mainMenu || source.Selected == DrivingInputSource.MOZA));
                        Thread.Sleep(600);
                        break;
                    case 2:
                        Check(Scenes[sceneIndex] + " does not pause after slow frame", source.DrivingFault == null && (flow.mainMenu || flow.State == GameFlow.FlowState.Driving));
                        if (flow.mainMenu) { FinishScene(); return; }
                        sdk.Mode = 1; break;
                    case 3:
                        Check(Scenes[sceneIndex] + " disconnect still invokes safe pause", source.DrivingFault != null && flow.State == GameFlow.FlowState.Paused && flow.vehicleStop.vehicle.CurrentInput.Throttle == 0);
                        Check(Scenes[sceneIndex] + " platform remains stopped", !Object.FindFirstObjectByType<XDOFTelemetryAdapter>().Running);
                        sdk.Gas = .8f; sdk.Mode = 0; break;
                    case 4:
                        flow.Resume(); Check(Scenes[sceneIndex] + " reconnect with held throttle cannot resume", flow.State == GameFlow.FlowState.Paused);
                        sdk.Gas = 0; break;
                    case 5:
                        flow.Resume(); Check(Scenes[sceneIndex] + " deliberate safe resume restores driving", flow.State == GameFlow.FlowState.Driving);
                        Check(Scenes[sceneIndex] + " FFB stays disabled", !ForceFeedbackPolicy.GameOutputEnabled);
                        FinishScene(); return;
                }
                due = EditorApplication.timeSinceStartup + (phase == 5 ? 2 : .8);
            }
            catch (Exception e)
            {
                EditorApplication.update -= Tick;
                buffered?.Dispose();
                Save("play.json", new { status = "FAIL", sceneIndex, phase, checks, error = e.ToString() });
                RestorePlayOptions();
                Debug.LogException(e); EditorApplication.Exit(1);
            }
        }
        static void FinishScene()
        {
            EditorApplication.update -= Tick;
            playResults.Add(new { scene = Scenes[sceneIndex], status = "PASS", sdkReads = sdk.Reads });
            buffered.Dispose(); source.Mode = DrivingInputMode.Keyboard;
            Check("native SDK not used in Play", NativeMozaSdkApi.InstallCalls == 0);
            EditorApplication.isPlaying = false;
        }
        static void RestorePlayOptions()
        {
            EditorSettings.enterPlayModeOptions = previousPlayOptions;
            EditorSettings.enterPlayModeOptionsEnabled = previousPlayOptionsEnabled;
        }

        public static void Build()
        {
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            AssetDatabase.SaveAssets();
            var settings = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            if (settings.Length != 1 || settings[0] != GraphicsDeviceType.Direct3D11) throw new InvalidOperationException("D3D11 build settings were not applied");
            const string staging = "Builds/University_VRHotfix_Staging";
            typeof(SimulatorPreparationChecks).GetMethod("BuildWindowsAt", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { staging });
            // Preserve the actual packaged stand configuration and documentation.
            foreach (string file in Directory.GetFiles("Builds/University"))
                if (new[] { ".md", ".json", ".txt", ".ini" }.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    File.Copy(file, Path.Combine(staging, Path.GetFileName(file)), true);
            Save("build.json", new { status = "PASS", graphics = settings.Select(x => x.ToString()).ToArray(), scenes = EditorBuildSettings.scenes.Where(x => x.enabled).Select(x => x.path).ToArray(), folder = Path.GetFullPath(staging), ffbOutputEnabled = ForceFeedbackPolicy.GameOutputEnabled });
        }
        public static void RecheckAndBuild() { RunOffline(); Build(); }
    }
}
#endif
