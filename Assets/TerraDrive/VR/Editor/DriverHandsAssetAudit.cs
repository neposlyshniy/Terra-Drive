using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.VR.Editor
{
    public static class DriverHandsAssetAudit
    {
        public static string SampleGrip()
        {
            var path="Assets/FirstPersonHands/MaleHands/firstPersonHand.FBX";
            var go=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try {
                var clip=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c=>c.name=="hand_hold_stick");
                clip.SampleAnimation(go,clip.length*0.8f);
                var hand=go.GetComponentsInChildren<Transform>().First(t=>t.name=="BoneHand");
                return Newtonsoft.Json.JsonConvert.SerializeObject(go.GetComponentsInChildren<Transform>().Select(t=>new{t.name,p=t.position.ToString("F5"),inHand=hand.InverseTransformPoint(t.position).ToString("F5"),r=t.localEulerAngles.ToString("F2")}));
            } finally {Object.DestroyImmediate(go);}
        }
        public static string Inspect()
        {
            var models = AssetDatabase.FindAssets("t:Model", new[] { "Assets/FirstPersonHands" }).Select(AssetDatabase.GUIDToAssetPath).Select(path =>
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                var transforms = model.GetComponentsInChildren<Transform>(true);
                return new { path, importer.globalScale, importer.animationType, scale = model.transform.localScale.ToString("F5"),
                    bones = transforms.Select(t => new { t.name, parent = t.parent ? t.parent.name : "", p = model.transform.InverseTransformPoint(t.position).ToString("F5"), r = t.localEulerAngles.ToString("F2") }),
                    meshes = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => new {r.name, vertices=r.sharedMesh.vertexCount, triangles=r.sharedMesh.triangles.Length/3, bounds=r.sharedMesh.bounds.ToString(), materials=r.sharedMaterials.Select(m => m ? m.name+":"+m.shader.name : "missing"), bones=r.bones.Select(t=>t.name)}),
                    clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__")).Select(c => new {c.name,c.length, curveCount=AnimationUtility.GetCurveBindings(c).Length,animatedBones=AnimationUtility.GetCurveBindings(c).Select(b=>b.path.Split('/').Last()).Distinct().ToArray()})
                };
            }).ToArray();
            return Newtonsoft.Json.JsonConvert.SerializeObject(models);
        }
    }
}
