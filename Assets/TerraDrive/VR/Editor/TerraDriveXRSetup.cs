using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TerraDrive.Environment;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.OpenXR;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    /// <summary>Explicit, scoped setup. Never runs automatically on project load.</summary>
    public static class TerraDriveXRSetup
    {
        public const string Folder = "Assets/TerraDrive/VR";
        public const string RigPath = Folder + "/Prefabs/Buggy_SeatedXR.prefab";
        public const string ScenePath = "Assets/Scenes/Level01_ForestValley.unity";

        [MenuItem("Tools/Terra Drive/VR/Configure XR Infrastructure")]
        public static void Configure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play Mode first.");
            if (SceneManager.GetActiveScene().path != ScenePath || SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Open a saved Forest Valley scene first. Existing edits must be saved explicitly.");
            if (Object.FindFirstObjectByType<VehicleXRMode>() != null)
                throw new InvalidOperationException("XR rig already exists. Inspect it instead of recreating the scene.");
            EnsureFolder(Folder + "/Settings");
            EnsureFolder(Folder + "/Prefabs");

            ConfigureLoaders();
            ConfigurePlayer();
            var pc = MakePipeline("PCVR", "Assets/Settings/PC_RPAsset.asset", false);
            var quest = MakePipeline("Quest3", "Assets/Settings/Mobile_RPAsset.asset", true);
            RegisterQuality("PCVR", pc, false);
            RegisterQuality("Quest3 VR", quest, true);
            CreateRig(pc, quest);

            var scenes = EditorBuildSettings.scenes.ToList();
            // The game build starts in Forest Valley. SampleScene remains available, disabled for this build list.
            scenes.RemoveAll(s => s.path == ScenePath);
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            foreach (var scene in scenes.Where(s => s.path == "Assets/Scenes/SampleScene.unity")) scene.enabled = false;
            EditorBuildSettings.scenes = scenes.ToArray();
            SaveOwnedAssets();
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            Debug.Log("Terra Drive XR configured. Active platform unchanged; desktop is the Windows default.");
        }

        private static void ConfigureLoaders()
        {
            const string path = "Assets/XR/Settings/XRGeneralSettingsPerBuildTarget.asset";
            EnsureFolder("Assets/XR/Settings");
            var store = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(path);
            if (store == null)
            {
                store = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(store, path);
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, store, true);
            }
            const string loaderPath = "Assets/XR/Loaders/OpenXRLoader.asset";
            EnsureFolder("Assets/XR/Loaders");
            var loader = AssetDatabase.LoadAssetAtPath<OpenXRLoader>(loaderPath);
            if (loader == null)
            {
                loader = ScriptableObject.CreateInstance<OpenXRLoader>();
                AssetDatabase.CreateAsset(loader, loaderPath);
            }
            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                var general = store.SettingsForBuildTarget(group);
                if (general == null)
                {
                    general = ScriptableObject.CreateInstance<XRGeneralSettings>();
                    general.name = group + " Settings";
                    AssetDatabase.AddObjectToAsset(general, store);
                    store.SetSettingsForBuildTarget(group, general);
                }
                if (general.Manager == null)
                {
                    general.Manager = ScriptableObject.CreateInstance<XRManagerSettings>();
                    general.Manager.name = group + " Providers";
                    AssetDatabase.AddObjectToAsset(general.Manager, store);
                }
                general.InitManagerOnStart = false;
                general.Manager.automaticLoading = false;
                general.Manager.automaticRunning = false;
                if (general.Manager.activeLoaders.Any(l => !(l is OpenXRLoader)))
                    throw new InvalidOperationException("Another XR provider exists; do not silently replace it.");
                if (!general.Manager.activeLoaders.Contains(loader)) general.Manager.TryAddLoader(loader);
                EditorUtility.SetDirty(general);
                EditorUtility.SetDirty(general.Manager);
                // Public package API creates and populates the OpenXR settings asset.
                FeatureHelpers.RefreshFeatures(group);
                var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                if (settings == null) throw new InvalidOperationException("OpenXR settings were not created.");
                settings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
                settings.depthSubmissionMode = OpenXRSettings.DepthSubmissionMode.None;
                if (group == BuildTargetGroup.Android)
                    settings.latencyOptimization = OpenXRSettings.LatencyOptimization.PrioritizeInputPolling;
                SetFeature<OculusTouchControllerProfile>(settings);
                SetFeature<MetaQuestTouchPlusControllerProfile>(settings);
                if (group == BuildTargetGroup.Android)
                {
                    var quest = SetFeature<MetaQuestFeature>(settings);
                    var serialized = new SerializedObject(quest);
                    var devices = serialized.FindProperty("targetDevices");
                    for (int i = 0; i < devices.arraySize; i++)
                    {
                        var device = devices.GetArrayElementAtIndex(i);
                        device.FindPropertyRelative("enabled").boolValue = device.FindPropertyRelative("manifestName").stringValue == "eureka";
                    }
                    // Conservative Vulkan settings; experimental render-region optimizations stay off.
                    var regions = serialized.FindProperty("m_multiviewRenderRegionsOptimizationMode");
                    if (regions != null) regions.enumValueIndex = 0;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                EditorUtility.SetDirty(settings);
            }
            EditorUtility.SetDirty(store);
        }

        private static T SetFeature<T>(OpenXRSettings settings) where T : OpenXRFeature
        {
            var feature = settings.GetFeature<T>();
            if (feature == null) throw new InvalidOperationException("Missing OpenXR feature " + typeof(T).Name);
            feature.enabled = true;
            EditorUtility.SetDirty(feature);
            return feature;
        }

        private static void ConfigurePlayer()
        {
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel35;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
            // No platform switch and no changes to PC graphics API, vehicle input, or physics timing.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        }

        private static UniversalRenderPipelineAsset MakePipeline(string name, string sourcePath, bool mobile)
        {
            string rendererPath = Folder + "/Settings/" + name + "_Renderer.asset";
            string pipelinePath = Folder + "/Settings/" + name + "_URP.asset";
            if (AssetDatabase.LoadAssetAtPath<Object>(pipelinePath) != null)
                throw new InvalidOperationException("Do not overwrite existing XR render settings: " + pipelinePath);
            AssetDatabase.CopyAsset("Assets/Settings/Mobile_Renderer.asset", rendererPath);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            renderer.name = name + "_Renderer";
            renderer.renderingMode = RenderingMode.Forward;
            var rendererData = new SerializedObject(renderer);
            rendererData.FindProperty("m_RendererFeatures").arraySize = 0;
            rendererData.ApplyModifiedPropertiesWithoutUndo();
            renderer.SetDirty();
            AssetDatabase.CopyAsset(sourcePath, pipelinePath);
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
            pipeline.name = name + "_URP";
            var data = new SerializedObject(pipeline);
            data.FindProperty("m_RendererDataList").GetArrayElementAtIndex(0).objectReferenceValue = renderer;
            data.FindProperty("m_DefaultRendererIndex").intValue = 0;
            data.FindProperty("m_SoftShadowsSupported").boolValue = false;
            data.FindProperty("m_AdditionalLightsRenderingMode").intValue = (int)LightRenderingMode.PerVertex;
            data.FindProperty("m_AdditionalLightShadowsSupported").boolValue = false;
            data.ApplyModifiedPropertiesWithoutUndo();
            pipeline.supportsHDR = false;
            pipeline.supportsCameraDepthTexture = false;
            pipeline.supportsCameraOpaqueTexture = false;
            pipeline.msaaSampleCount = 4;
            pipeline.renderScale = 1f;
            pipeline.useSRPBatcher = true;
            pipeline.shadowDistance = mobile ? 25f : 40f;
            pipeline.shadowCascadeCount = mobile ? 1 : 2;
            EditorUtility.SetDirty(pipeline);
            EditorUtility.SetDirty(renderer);
            return pipeline;
        }

        private static void RegisterQuality(string name, UniversalRenderPipelineAsset pipeline, bool android)
        {
            var asset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset").First();
            var data = new SerializedObject(asset);
            var levels = data.FindProperty("m_QualitySettings");
            int index = -1;
            for (int i = 0; i < levels.arraySize; i++)
                if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name) index = i;
            if (index < 0) { index = levels.arraySize; levels.InsertArrayElementAtIndex(index); }
            var level = levels.GetArrayElementAtIndex(index);
            level.FindPropertyRelative("name").stringValue = name;
            level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = pipeline;
            level.FindPropertyRelative("vSyncCount").intValue = 0;
            level.FindPropertyRelative("lodBias").floatValue = android ? 1f : 2f;
            var excluded = level.FindPropertyRelative("excludedTargetPlatforms");
            excluded.arraySize = android ? 1 : 2;
            excluded.GetArrayElementAtIndex(0).stringValue = android ? "Standalone" : "Android";
            if (!android) excluded.GetArrayElementAtIndex(1).stringValue = "iPhone";
            if (android)
            {
                var defaults = data.FindProperty("m_PerPlatformDefaultQuality");
                for (int i = 0; i < defaults.arraySize; i++)
                {
                    var item = defaults.GetArrayElementAtIndex(i);
                    if (item.FindPropertyRelative("first").stringValue == "Android") item.FindPropertyRelative("second").intValue = index;
                }
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        private static void CreateRig(UniversalRenderPipelineAsset pc, UniversalRenderPipelineAsset quest)
        {
            var desktop = Object.FindFirstObjectByType<VehicleCockpitCamera>();
            if (desktop == null || desktop.seat == null) throw new InvalidOperationException("Existing cockpit camera or seat missing.");
            var root = new GameObject("Terra Drive - seated XR");
            var mode = root.AddComponent<VehicleXRMode>();
            var anchor = Child(root.transform, "Vehicle seat anchor");
            mode.seatAnchor = anchor.AddComponent<VehicleXRSeatAnchor>();
            var compensation = Child(anchor.transform, "Motion compensation - identity until 4DOF integration");
            mode.motionCompensationSpace = compensation.transform;
            var originObject = Child(compensation.transform, "XR Origin - seated calibration");
            originObject.SetActive(false);
            var origin = originObject.AddComponent<XROrigin>();
            origin.enabled = false;
            var offset = Child(originObject.transform, "Camera offset - zero seated height");
            var head = Child(offset.transform, "XR Camera - tracked head only");
            var camera = head.AddComponent<Camera>();
            EditorUtility.CopySerialized(desktop.GetComponent<Camera>(), camera);
            camera.enabled = false;
            camera.nearClipPlane = 0.06f;
            camera.allowHDR = false;
            camera.allowMSAA = true;
            head.tag = "Untagged";
            var additional = camera.GetUniversalAdditionalCameraData();
            additional.renderPostProcessing = false;
            additional.allowXRRendering = true;
            var listener = head.AddComponent<AudioListener>();
            listener.enabled = false;
            var pose = head.AddComponent<TrackedPoseDriver>();
            pose.enabled = false;
            pose.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            pose.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            pose.ignoreTrackingState = false;
            // Embedded actions are enabled/disabled by TPD, no action asset lifetime conflicts.
            pose.positionInput = new InputActionProperty(new InputAction("Head Position", InputActionType.Value, "<XRHMD>/centerEyePosition", expectedControlType: "Vector3"));
            pose.rotationInput = new InputActionProperty(new InputAction("Head Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion"));
            pose.trackingStateInput = new InputActionProperty(new InputAction("Head Tracking State", InputActionType.Value, "<XRHMD>/trackingState", expectedControlType: "Integer"));
            origin.Origin = originObject;
            origin.Camera = camera;
            origin.CameraFloorOffsetObject = offset;
            origin.CameraYOffset = 0;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
            mode.origin = origin;
            mode.xrCamera = camera;
            mode.headTracking = pose;
            mode.pcVRPipeline = pc;
            mode.questPipeline = quest;
            // Prefab has no external scene references; only the scene instance binds the existing buggy.
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, RigPath);
            Object.DestroyImmediate(root);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var configured = instance.GetComponent<VehicleXRMode>();
            configured.desktopCamera = desktop.GetComponent<Camera>();
            configured.desktopCameraFollow = desktop;
            configured.seatAnchor.seat = desktop.seat;
            PrefabUtility.RecordPrefabInstancePropertyModifications(configured);
            PrefabUtility.RecordPrefabInstancePropertyModifications(configured.seatAnchor);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        private static GameObject Child(Transform parent, string name)
        {
            var result = new GameObject(name);
            result.transform.SetParent(parent, false);
            return result;
        }

        private static void EnsureFolder(string path)
        {
            var parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static void SaveOwnedAssets()
        {
            foreach (var guid in AssetDatabase.FindAssets("", new[] { Folder, "Assets/XR" }))
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(guid)))
                    if (asset != null) AssetDatabase.SaveAssetIfDirty(asset);
        }

        public static string Inspect()
        {
            var reports = new List<object>();
            foreach (var group in new[] { BuildTargetGroup.Standalone, BuildTargetGroup.Android })
            {
                var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
                var issues = new List<OpenXRFeature.ValidationRule>();
                // OpenXR 1.16.1 has Android predicates which incorrectly read selectedBuildTargetGroup.
                // Collect the same rules, then report individual evaluation failures without switching platforms.
                var collect = typeof(OpenXRProjectValidation).GetMethod("GetAllValidationIssues", BindingFlags.NonPublic | BindingFlags.Static);
                if (collect == null) throw new InvalidOperationException("OpenXR validation API changed; inspect package version.");
                collect.Invoke(null, new object[] { issues, group });
                var failed = new List<object>();
                foreach (var rule in issues)
                {
                    try
                    {
                        if (rule.checkPredicate != null && !rule.checkPredicate())
                            failed.Add(new { rule.message, rule.error, evaluationError = (string)null });
                    }
                    catch (Exception exception)
                    {
                        failed.Add(new { rule.message, rule.error, evaluationError = exception.GetType().Name + ": " + exception.Message });
                    }
                }
                reports.Add(new { platform = group.ToString(), automatic = general?.InitManagerOnStart,
                    loaders = general?.Manager.activeLoaders.Select(l => l.GetType().Name).ToArray(),
                    stereo = settings?.renderMode.ToString(), enabledFeatures = settings?.GetFeatures<OpenXRFeature>().Where(f => f.enabled).Select(f => f.GetType().Name).ToArray(),
                    issues = failed });
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(reports);
        }

        [MenuItem("Tools/Terra Drive/VR/Play Mode - Desktop")]
        public static void Desktop() => Active()?.RequestMode(VehicleXRMode.ViewMode.Desktop);
        [MenuItem("Tools/Terra Drive/VR/Play Mode - OpenXR")]
        public static void VR() => Active()?.RequestMode(VehicleXRMode.ViewMode.VirtualReality);
        [MenuItem("Tools/Terra Drive/VR/Play Mode - Head Preview")]
        public static void Preview() => Active()?.RequestMode(VehicleXRMode.ViewMode.HeadPreview);
        private static VehicleXRMode Active() => EditorApplication.isPlaying ? Object.FindFirstObjectByType<VehicleXRMode>() : null;
    }
}
