using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionMountains
    {
        public static bool InArea(Vector3 p)=>p.x>=-465&&p.x<=65&&p.z>=-485&&p.z<=-270;
        public static string Build()
        {
            const string marker="Local mountain patch - south opening (baked)";
            if(GameObject.Find(marker)!=null)return "Local mountain patch already applied; scene marker retained";
            if(File.Exists(CompletionSurvey.Review+"/mountains-applied.txt")){Mark(marker);return "Local mountain patch already applied; scene marker saved";}
            G.Design();var t=CompletionSurvey.Terrain;var td=t.terrainData;int n=td.heightmapResolution;
            var h=td.GetHeights(0,0,n,n);var change=new bool[n,n];int count=0;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                var p=new Vector3(-500+x*1000f/(n-1),0,-500+z*1000f/(n-1));if(!InArea(p))continue;
                float d=G.Project(p).distance;if(d<=45)continue;
                float mountain=Peak(p,-340,-365,145,105,115)+Peak(p,-185,-388,155,95,153)+Peak(p,-35,-376,100,100,122);
                float edge=G.Smooth(-485,-455,p.z)*(1-G.Smooth(-302,-270,p.z))*G.Smooth(-465,-430,p.x)*(1-G.Smooth(35,65,p.x));
                float detail=.90f+.15f*Mathf.PerlinNoise(p.x*.018f+50,p.z*.018f+90)+.05f*Mathf.Sin(p.x*.055f+p.z*.021f);
                float add=mountain*edge*G.Smooth(45,85,d)*detail;if(add<.02)continue;h[z,x]=Mathf.Min(.96f,h[z,x]+add/280f);change[z,x]=true;count++;
            }
            td.SetHeights(0,0,h);
            int a=td.alphamapResolution;var alpha=td.GetAlphamaps(0,0,a,a);
            for(int z=0;z<a;z++)for(int x=0;x<a;x++)
            {
                int hx=Mathf.RoundToInt(x*(n-1)/(float)(a-1)),hz=Mathf.RoundToInt(z*(n-1)/(float)(a-1));if(!change[hz,hx])continue;
                float slope=td.GetSteepness(x/(float)(a-1),z/(float)(a-1)),height=td.GetInterpolatedHeight(x/(float)(a-1),z/(float)(a-1));
                float rock=Mathf.Clamp01(G.Smooth(16,47,slope)*.88f+G.Smooth(105,175,height)*.20f);
                float grass=(1-rock)*(1-G.Smooth(17,33,slope))*.4f*(1-G.Smooth(125,190,height));
                alpha[z,x,0]=1-rock-grass;alpha[z,x,1]=rock;alpha[z,x,2]=grass;alpha[z,x,3]=0;
            }
            td.SetAlphamaps(0,0,alpha);td.SetBaseMapDirty();t.Flush();EditorUtility.SetDirty(td);Mark(marker);AssetDatabase.SaveAssets();File.WriteAllText(CompletionSurvey.Review+"/mountains-applied.txt",count+" samples in local south opening only");return count+" local mountain samples raised";
        }
        static void Mark(string name)
        {
            var marker=new GameObject(name);marker.transform.SetParent(GameObject.Find("Mountain Pass - authored foundation").transform,false);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(marker.scene);UnityEditor.SceneManagement.EditorSceneManager.SaveScene(marker.scene);
        }
        static float Peak(Vector3 p,float x,float z,float rx,float rz,float height)
        {float d=Mathf.Pow((p.x-x)/rx,2)+Mathf.Pow((p.z-z)/rz,2);return height*Mathf.Pow(Mathf.Max(0,1-d),2);}
    }
}
