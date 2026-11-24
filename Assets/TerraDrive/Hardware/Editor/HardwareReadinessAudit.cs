using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Input.Moza;
using TerraDrive.Motion;
using TerraDrive.VR;
using TerraDrive.Game;
using Object = UnityEngine.Object;

namespace TerraDrive.Hardware.Editor
{
    /// <summary>Read-only audit. Does not start SDKs, XR or any transport.</summary>
    public static class HardwareReadinessAudit
    {
        public const string Results = "Library/HardwareAudit-20261117";
        public static readonly string[] Scenes = {"Assets/Scenes/Level01_ForestValley.unity", "Assets/Scenes/Level02_MountainPass.unity", "Assets/Scenes/Level03_AfterRain.unity"};
        public static string Save(string name, object result)
        { Directory.CreateDirectory(Results);string json=JsonConvert.SerializeObject(result,Formatting.Indented);File.WriteAllText(Results+"/"+name+".json",json);return json; }

        public static string AuditScenes()
        {
            if(EditorApplication.isPlaying||Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty))
                throw new InvalidOperationException("Stop Play and save pending scene edits first.");
            var setup=EditorSceneManager.GetSceneManagerSetup();var records=new List<object>();var configurations=new List<Dictionary<string,JToken>>();
            try
            {
                foreach(string path in Scenes)
                {
                    var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                    var objects=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Select(t=>t.gameObject).ToArray();
                    T[] Find<T>() where T:Component => objects.SelectMany(g=>g.GetComponents<T>()).ToArray();
                    var cars=Find<BasicCarController>();if(cars.Length!=1)throw new InvalidOperationException(path+": expected one buggy");
                    var car=cars[0];var body=car.GetComponent<Rigidbody>();var router=Find<MozaDrivingInput>();var motion=Find<VehicleMotionTelemetry>();var rig=Find<VehicleXRMode>();var input=car.GetComponent<VehicleInput>();
                    var broken=new List<string>();foreach(var go in objects)foreach(var c in go.GetComponents<Component>())
                    {
                        if(c==null)continue;var so=new SerializedObject(c);var p=so.GetIterator();
                        while(p.NextVisible(true))if(p.propertyType==SerializedPropertyType.ObjectReference&&p.objectReferenceValue==null&&p.objectReferenceInstanceIDValue!=0)broken.Add(go.name+"/"+c.GetType().Name+"."+p.propertyPath);
                    }
                    var configuration=new Dictionary<string,JToken>();
                    foreach(var c in car.GetComponentsInChildren<Component>(true))
                    {
                        if(c is not Rigidbody&&c is not WheelCollider&&c is not BasicCarController)continue;
                        var json=JObject.Parse(EditorJsonUtility.ToJson(c));
                        foreach(var property in json.Properties().Where(p=>p.Name.StartsWith("m_")&&(p.Name.Contains("Prefab")||p.Name.Contains("GameObject")||p.Name.Contains("Corresponding")||p.Name.Contains("Script"))).ToArray())property.Remove();
                        foreach(var reference in json.Descendants().OfType<JObject>().Where(o=>o.Property("instanceID")!=null||o.Property("fileID")!=null).ToArray())reference.Replace(JValue.CreateString("reference checked separately"));
                        configuration[AnimationUtility.CalculateTransformPath(c.transform,car.transform)+"/"+c.GetType().Name]=json;
                    }
                    configurations.Add(configuration);
                    records.Add(new{scene=path,buggyPrefab=PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(car.gameObject),cars=cars.Length,
                        wheels=car.GetComponentsInChildren<WheelCollider>(true).Length,missingScripts=objects.Sum(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount),brokenReferences=broken,
                        mozaCount=router.Length,mozaLinked=router.Length==1&&router[0].vehicleInput==input,mozaMode=router.FirstOrDefault()?.Mode.ToString(),mozaBackend=router.FirstOrDefault()?.backend.ToString(),
                        selectors=Find<TerraDrive.Input.T16000MDirectionSelector>().Select(s=>new{path=s.name,configuration=JObject.Parse(EditorJsonUtility.ToJson(s))}).ToArray(),
                        telemetryCount=motion.Length,telemetryLinked=motion.Length==1&&motion[0].body==body,telemetryMode=motion.FirstOrDefault()?.mode.ToString(),hardwareOutput=false,
                        xrOwners=rig.Length,xrLinked=rig.Length==1&&rig[0].seatAnchor!=null&&rig[0].seatAnchor.seat!=null&&rig[0].seatAnchor.seat.GetComponentInParent<Rigidbody>()==body,
                        xrStart=rig.FirstOrDefault()?.startMode.ToString(),flowCount=Find<GameFlow>().Length,engineAudioCount=Find<BuggyEngineAudio>().Length,
                        activeCameras=Find<Camera>().Count(c=>c.enabled&&c.gameObject.activeInHierarchy),activeListeners=Find<AudioListener>().Count(c=>c.enabled&&c.gameObject.activeInHierarchy),
                        unsafeSampleComponents=Find<MonoBehaviour>().Where(c=>c!=null&&(c.GetType().Namespace=="MOZA"||c.GetType().Name=="CarMotionTelemetrySample"||c.GetType().Name=="T16000MCarControllerSample")).Select(c=>c.GetType().FullName).ToArray()});
                }
            }
            finally{EditorSceneManager.RestoreSceneManagerSetup(setup);}
            var differences=configurations[0].Keys.Union(configurations[1].Keys).Where(k=>!configurations[0].TryGetValue(k,out var a)||!configurations[1].TryGetValue(k,out var b)||!JToken.DeepEquals(a,b)).ToArray();
            Save("physics-configurations",configurations);
            return Save("scene-audit",new{records,physicsConfigurationDifferences=differences,readOnly=true,activeBuildTarget=EditorUserBuildSettings.activeBuildTarget.ToString()});
        }

        public static string AuditXR()
        {
            var settings=UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            var general=UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            return Save("xr-settings",new{settingsPresent=settings!=null,renderMode=settings?.renderMode.ToString(),
                features=settings?.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>().Where(f=>f.enabled).Select(f=>f.GetType().FullName).ToArray(),
                automaticInitialization=general!=null&&general.InitManagerOnStart,loaders=general?.Manager.activeLoaders.Select(l=>l.GetType().FullName).ToArray(),
                installedPackages=UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Where(p=>p.name.Contains("xr.")||p.name=="com.unity.inputsystem"||p.name=="com.unity.render-pipelines.universal").Select(p=>new{p.name,p.version}).ToArray()});
        }

        public static string PrepareDirectionSelectors()
        {
            if(EditorApplication.isPlaying||Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty))throw new InvalidOperationException("Save pending edits before preparing scene links.");
            var setup=EditorSceneManager.GetSceneManagerSetup();var changes=new List<string>();
            try
            {
                foreach(string path in Scenes)
                {
                    var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);var car=Object.FindFirstObjectByType<BasicCarController>();
                    var selector=car.GetComponent<TerraDrive.Input.T16000MDirectionSelector>();
                    if(selector==null){selector=Undo.AddComponent<TerraDrive.Input.T16000MDirectionSelector>(car.gameObject);changes.Add(path+": existing selector component added, buttons left unbound");}
                    if(!selector.enabled){Undo.RecordObject(selector,"Enable existing direction selector");selector.enabled=true;changes.Add(path+": selector enabled; no button numbers assigned");}
                    PrefabUtility.RecordPrefabInstancePropertyModifications(selector);EditorUtility.SetDirty(selector);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
                }
            }
            finally{EditorSceneManager.RestoreSceneManagerSetup(setup);}
            return Save("scene-link-fixes",changes);
        }
    }
}
