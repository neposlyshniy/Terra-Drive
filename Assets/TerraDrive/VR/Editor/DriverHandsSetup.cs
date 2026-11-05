using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerraDrive.VR.Editor
{
    public static class DriverHandsSetup
    {
        public static void ConfigureHandover()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode||scene.isDirty||scene.path!="Assets/Scenes/Level01_ForestValley.unity")throw new InvalidOperationException("Saved Forest Valley outside Play required.");
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();
            h.regripThreshold=55;h.regripAnticipation=45;h.animationSpeed=1;h.transferSeconds=.26f;h.transferClearance=.08f;
            h.steering.steeringVisualRatio=450f/32f;h.steering.steeringVisualLimit=450;h.steering.steeringVisualSpeed=180;
            EditorUtility.SetDirty(h);EditorUtility.SetDirty(h.steering);
            PrefabUtility.RecordPrefabInstancePropertyModifications(h);PrefabUtility.RecordPrefabInstancePropertyModifications(h.steering);
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        }
        public const string Root = "Assets/TerraDrive/VR/DriverHands";
        public const string PrefabPath = Root + "/DriverGlovedArms.prefab";
        public const string Source = "Assets/FirstPersonHands/FirstPersonHandsWithGloves/Models/firstPersonHandsWithGloves.FBX";
        private const string SourceTextures = "Assets/FirstPersonHands/FirstPersonHandsWithGloves/MaterialsAndTextures/";
        [MenuItem("Tools/Terra Drive/VR/Install driver gloved arms")]
        public static void Install()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != "Assets/Scenes/Level01_ForestValley.unity") throw new InvalidOperationException("Open saved Forest Valley outside Play.");
            if(Object.FindFirstObjectByType<DriverSteeringHands>())throw new InvalidOperationException("Hands already installed; do not duplicate them.");
            Ensure(Root); Ensure(Root+"/Textures");
            Material material = CreateMaterial();
            var root = new GameObject("Driver gloved arms - steering IK");
            try
            {
                var hands = root.AddComponent<DriverSteeringHands>();
                hands.left = CreateArm(root.transform,true,material); hands.right = CreateArm(root.transform,false,material);
                PrefabUtility.SaveAsPrefabAsset(root,PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
            var car=Object.FindFirstObjectByType<BasicCarController>();
            var grip=Object.FindFirstObjectByType<DriverSteeringGripTargets>();
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath),scene);
            Undo.RegisterCreatedObjectUndo(instance,"Add driver arms"); instance.transform.SetParent(car.transform,false);
            var receiver=instance.GetComponent<DriverSteeringHands>(); receiver.steering=car.GetComponent<BuggyRigVisuals>();
            grip.handsRig=receiver;
            PreviewPose();
            EditorUtility.SetDirty(receiver);EditorUtility.SetDirty(grip);
            PrefabUtility.RecordPrefabInstancePropertyModifications(receiver);
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
            Selection.activeGameObject=instance;
        }
        public static void PreviewPose()
        {
            var h=Object.FindFirstObjectByType<DriverSteeringHands>();var g=Object.FindFirstObjectByType<DriverSteeringGripTargets>();
            var anchor=Object.FindFirstObjectByType<VehicleXRSeatAnchor>();
            var position=anchor.transform.position;var rotation=anchor.transform.rotation;
            try {
                anchor.FollowSeat();h.steering.UpdateSteeringVisual(0);
                h.ApplyGripPose(new DriverGripPose(g.leftGrip,g.rightGrip,g.driverSpace,g.leftElbowHint,g.rightElbowHint));
            }finally {anchor.transform.SetPositionAndRotation(position,rotation);}
        }
        private static DriverArmIK CreateArm(Transform parent,bool left,Material material)
        {
            var model=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Source),parent);
            model.name=left?"LEFT - original mirrored gloved forearm":"RIGHT - original gloved forearm";
            model.transform.localScale=left?new Vector3(-1,1,1):Vector3.one;
            foreach(var animator in model.GetComponentsInChildren<Animator>())Object.DestroyImmediate(animator);
            var all=model.GetComponentsInChildren<Transform>();
            Transform Bone(string name)=>all.First(t=>t.name==name);
            var arm=new DriverArmIK {forearm=Bone("BoneArm"),wristRoll=Bone("BoneWristRoll"),hand=Bone("BoneHand"),renderer=model.GetComponentInChildren<SkinnedMeshRenderer>(),shoulderOffset=new Vector3(left?-.20f:.20f,-.25f,.05f)};
            arm.forearmRest=arm.forearm.localRotation;arm.rollRest=arm.wristRoll.localRotation;
            var finger=all.Where(t=>t.IsChildOf(arm.hand)&&t!=arm.hand).ToArray();
            arm.fingers=finger.Select(t=>new DriverFingerJoint{bone=t,open=t.localRotation}).ToArray();
            // Retarget only finger local rotations from the vendor's matching generic skeleton.
            var clip=AssetDatabase.LoadAllAssetsAtPath("Assets/FirstPersonHands/MaleHands/firstPersonHand.FBX").OfType<AnimationClip>().First(c=>c.name=="hand_hold_stick");
            var sample=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Source));
            try {clip.SampleAnimation(sample,clip.length*.8f);var sampled=sample.GetComponentsInChildren<Transform>();foreach(var j in arm.fingers)j.closed=sampled.First(t=>t.name==j.bone.name).localRotation;}
            finally {Object.DestroyImmediate(sample);}
            arm.renderer.sharedMaterial=material;arm.renderer.updateWhenOffscreen=true;
            arm.renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            arm.renderer.localBounds=new Bounds(Vector3.zero,Vector3.one*3);
            return arm;
        }
        private static Material CreateMaterial()
        {
            var albedo=CopyTexture("ArmWithGloveAlbedo.png",false,true);
            var normal=CopyTexture("ArmWithGloveNormal.png",true,false);
            var spec=CopyTexture("ArmWithGloves_SpecGlossA.tga",false,true);
            var material=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Driver gloves and forearms - URP"};
            material.SetTexture("_BaseMap",albedo);material.SetColor("_BaseColor",Color.white);
            material.SetTexture("_BumpMap",normal);material.SetFloat("_BumpScale",.65f);material.EnableKeyword("_NORMALMAP");
            material.SetFloat("_WorkflowMode",0);material.SetTexture("_SpecGlossMap",spec);material.SetColor("_SpecColor",new Color(.12f,.12f,.12f));
            material.SetFloat("_Smoothness",.35f);material.EnableKeyword("_SPECULAR_SETUP");material.EnableKeyword("_SPECGLOSSMAP");
            material.enableInstancing=true;
            AssetDatabase.CreateAsset(material,Root+"/DriverGlovesURP.mat"); return material;
        }
        private static Texture2D CopyTexture(string name,bool normal,bool srgb)
        {
            string to=Root+"/Textures/"+name;
            if(!AssetDatabase.CopyAsset(SourceTextures+name,to))throw new InvalidOperationException("Cannot copy hand texture "+name);
            var importer=(TextureImporter)AssetImporter.GetAtPath(to);importer.maxTextureSize=1024;importer.sRGBTexture=srgb;
            importer.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            importer.SaveAndReimport();return AssetDatabase.LoadAssetAtPath<Texture2D>(to);
        }
        private static void Ensure(string path){if(AssetDatabase.IsValidFolder(path))return;int i=path.LastIndexOf('/');Ensure(path.Substring(0,i));AssetDatabase.CreateFolder(path.Substring(0,i),path.Substring(i+1));}
    }
}
