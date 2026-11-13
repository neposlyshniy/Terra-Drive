using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Authored level geometry, not a vehicle behavior. All colliders match visible meshes.</summary>
    public static class MountainPassObstacles
    {
        static Transform root;static Terrain terrain;static int rocks,logs;
        const string AssetsRoot="Assets/Polyeler/EssentialNaturePack/Prefabs/";
        static GameObject Shape(string asset,string name,float station,float lateral,Vector3 size,float exposed,float yaw,bool surface)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetsRoot+asset+".prefab");if(prefab==null)throw new InvalidOperationException("Missing existing environment asset: "+asset);
            var original=prefab.GetComponentsInChildren<MeshFilter>(true).First(m=>m.sharedMesh!=null);
            var mesh=original.sharedMesh;var go=new GameObject(name);go.transform.SetParent(root,false);go.isStatic=true;
            var scale=new Vector3(size.x/mesh.bounds.size.x,size.y/mesh.bounds.size.y,size.z/mesh.bounds.size.z);
            var position=G.Surface(station,lateral);if(Mathf.Abs(lateral)>G.HalfWidth(station)+.8f)position.y=terrain.SampleHeight(position);
            Quaternion rotation=Quaternion.LookRotation(G.Forward(station))*Quaternion.Euler(0,yaw,0);
            go.transform.localScale=scale;go.transform.rotation=rotation;go.transform.position=position+Vector3.up*(exposed-size.y)-rotation*Vector3.Scale(mesh.bounds.min,scale);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterials=original.GetComponent<Renderer>().sharedMaterials;
            go.AddComponent<MeshCollider>().sharedMesh=mesh;
            if(surface){var section=go.AddComponent<RoadSurfaceSection>();section.surface=GroundSurfaceKind.Rock;section.startDistance=station-size.z;section.endDistance=station+size.z;}
            return go;
        }
        static void Rock(float s,float x,float top,float width,float length)
        {
            string asset="Rock_"+new[]{"A","C","B","D"}[rocks%4];
            Shape(asset,$"Stone {++rocks:000} - {s:F1} m",s,x,new Vector3(width,Mathf.Max(.24f,top*1.65f),length),top,(rocks*47)%170,true);
        }
        static void Log(string asset,float s,float x,float length,float exposed,float yaw)
        {
            var p=AssetDatabase.LoadAssetAtPath<GameObject>(AssetsRoot+asset+".prefab");var mesh=p.GetComponentsInChildren<MeshFilter>(true).First().sharedMesh;float k=length/mesh.bounds.size.x;
            Shape(asset,$"Fallen wood {++logs} - {s:F1} m",s,x,mesh.bounds.size*k,exposed,yaw,true);
        }
        public static void Build(Transform foundation,Terrain ground)
        {
            terrain=ground;var previous=foundation.Cast<Transform>().FirstOrDefault(x=>x.name.StartsWith("Technical obstacles -",StringComparison.Ordinal));if(previous!=null)UnityEngine.Object.DestroyImmediate(previous.gameObject);
            root=new GameObject("Technical obstacles - authored placements").transform;root.SetParent(foundation,false);rocks=logs=0;
            // Larger offset stones define a left/right line choice. No centre-line wall of boulders.
            foreach(var p in new[]{new Vector3(77,1.9f,.30f),new Vector3(173,-2.0f,.35f),new Vector3(228,2.3f,.40f),new Vector3(302,-2.9f,.42f),new Vector3(347,1.9f,.32f),new Vector3(386,-1.7f,.32f),new Vector3(475,2.4f,.40f),new Vector3(517,-1.65f,.35f),new Vector3(548,1.8f,.32f),new Vector3(582,-1.8f,.32f),new Vector3(633,-1.7f,.34f),new Vector3(675,1.9f,.34f),new Vector3(702,-1.7f,.32f),new Vector3(728,1.9f,.32f),new Vector3(905,-1.8f,.32f),new Vector3(1028,1.8f,.32f),new Vector3(1090,-1.8f,.33f)})Rock(p.x,p.y,p.z,1.05f+(rocks%3)*.12f,1.1f+(rocks%2)*.2f);
            // Small embedded stones are genuine suspension inputs, grouped in technical patches.
            foreach(var p in new[]{new Vector2(64,-.95f),new Vector2(111,1.0f),new Vector2(146,-1.1f),new Vector2(208,1.1f),new Vector2(260,.8f),new Vector2(332,-.8f),new Vector2(404,1),new Vector2(451,-1),new Vector2(505,.9f),new Vector2(532,-1),new Vector2(557,.9f),new Vector2(600,-1),new Vector2(611,1),new Vector2(625,0),new Vector2(648,-1),new Vector2(685,1),new Vector2(714,0),new Vector2(740,-1),new Vector2(772,.9f),new Vector2(795,-.9f),new Vector2(876,1),new Vector2(914,-.9f),new Vector2(1039,1),new Vector2(1080,-1),new Vector2(1124,.8f)})Rock(p.x,p.y,.10f+(rocks%3)*.015f,.78f+(rocks%3)*.14f,1.0f+(rocks%3)*.12f);
            // Rock ford: two irregular wheel lines plus central cobbles and bank stones.
            foreach(float s in new float[]{816.5f,820.4f,824.2f,828.7f,833.1f,837.6f,843.2f})
            {Rock(s,-1.05f,.105f+(rocks%3)*.012f,1.0f,1.35f);Rock(s+1.15f,1.02f,.11f+(rocks%3)*.012f,1.1f,1.3f);}
            foreach(float s in new float[]{819,827,836,845})Rock(s,.1f,.085f,1.1f,1.25f);
            int index=0;foreach(float s in new float[]{58,119,163,244,266,309,365,399,432,474,512,559,593,650,682,726,781,811,852,894,922,959,991,1041,1104,1138})
            {
                float side=index++%2==0?-1:1,half=G.HalfWidth(s);
                Rock(s,side*(half+2.1f),.7f+(index%3)*.28f,1.8f+(index%2)*.5f,2.1f);
                if(index%2==0){Rock(s+2.7f,side*(half+3.2f),1.4f,2.7f,2.2f);Rock(s-3.1f,side*(half+3.8f),.60f,1.5f,1.7f);}
            }
            Log("Decayed_wood_B",190,-.45f,2.7f,.13f,12);
            Log("Decayed_wood_C",662,2.65f,3.5f,.42f,-18);
            Log("Decayed_wood_B",1077,.55f,2.9f,.15f,-22);
            root.name=$"Technical obstacles - {rocks} stones and {logs} fallen logs";
        }
        /// <summary>Editor replay driver's chosen line through authored obstacles; no runtime input use.</summary>
        public static float TestLine(float s)
        {
            float offset=0;foreach(var p in new[]{new Vector2(77,-.35f),new Vector2(173,.4f),new Vector2(347,-.55f),new Vector2(386,.65f),new Vector2(517,.85f),new Vector2(548,-.7f),new Vector2(582,.65f),new Vector2(633,.75f),new Vector2(662,-.65f),new Vector2(675,-.65f),new Vector2(702,.65f),new Vector2(728,-.6f),new Vector2(905,.65f),new Vector2(1028,-.7f),new Vector2(1090,.65f)})offset+=p.y*Mathf.Exp(-Mathf.Pow((s-p.x)/9f,2));return offset;
        }
    }
}
