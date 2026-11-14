using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Level02.Editor
{
    public static class MountainSurfaceAudit
    {
        public const string Review="Library/Level02SurfacePass";
        public static string Run()
        {
            Directory.CreateDirectory(Review);
            string ground="Assets/YughuesFreeGroundMaterials/Materials/M_YFGM_";
            var groundNames=new[]{"Ground01","Ground02","GroundStones01","GroundStones02","SoilGravel01","SoilGravel02","SoilGravel03","SoilGravel04","MossStones","Grass01","Grass02","Grass03","Grass04","Grass05","Grass06","GrassLeafs01","GrassLeafs02","Dry01","Dry02","Dry03"};
            var materials=groundNames.Select(n=>AssetDatabase.LoadAssetAtPath<Material>(ground+n+".mat")).Where(m=>m!=null).ToArray();
            var rock=AssetDatabase.FindAssets("t:Material",new[]{"Assets/YughuesFreeRockMaterials/Materials"}).Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<Material>).OrderBy(m=>m.name).ToArray();
            var records=new List<object>();
            Sheet("ground",materials,records);Sheet("rock",rock,records);
            var paths=AssetDatabase.FindAssets("t:Texture2D").Select(AssetDatabase.GUIDToAssetPath).Where(p=>p.Contains("dry_ground_rocks_4k.blend/")||p.Contains("forest_floor_4k.blend/")||p.Contains("mud_forest_4k 1.blend/")).ToArray();
            foreach(var p in paths){var t=AssetDatabase.LoadAssetAtPath<Texture2D>(p);var imp=AssetImporter.GetAtPath(p) as TextureImporter;records.Add(new{path=p,width=t.width,height=t.height,type=imp?.textureType.ToString(),sRGB=imp?.sRGBTexture});}
            var waterPaths=AssetDatabase.FindAssets("t:Material").Select(AssetDatabase.GUIDToAssetPath).Where(p=>p.Contains("/AURW/")||p.Contains("/OriginalWater/")).ToArray();
            foreach(var p in waterPaths){var m=AssetDatabase.LoadAssetAtPath<Material>(p);records.Add(new{waterMaterial=p,shader=m.shader.name,properties=Enumerable.Range(0,m.shader.GetPropertyCount()).Select(i=>m.shader.GetPropertyName(i)).ToArray()});}
            File.WriteAllText(Review+"/asset-audit.json",Newtonsoft.Json.JsonConvert.SerializeObject(records,Newtonsoft.Json.Formatting.Indented));
            return string.Join("\n",materials.Select((m,i)=>$"ground {i}: {m.name}"))+"\n"+string.Join("\n",rock.Select((m,i)=>$"rock {i}: {m.name}"));
        }
        static void Sheet(string name,Material[] materials,List<object> records)
        {
            const int tile=192,cols=4;int rows=Mathf.CeilToInt(materials.Length/(float)cols);var sheet=new Texture2D(cols*tile,rows*tile,TextureFormat.RGB24,false);
            for(int i=0;i<materials.Length;i++)
            {
                var m=materials[i];var texture=m.HasProperty("_BaseMap")?m.GetTexture("_BaseMap"):m.HasProperty("_MainTex")?m.GetTexture("_MainTex"):m.mainTexture;
                var norm=m.HasProperty("_BumpMap")?m.GetTexture("_BumpMap"):null;var imp=norm!=null?AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(norm)) as TextureImporter:null;
                records.Add(new{sheet=name,index=i,material=AssetDatabase.GetAssetPath(m),shader=m.shader.name,diffuse=texture!=null?AssetDatabase.GetAssetPath(texture):null,normal=norm!=null?AssetDatabase.GetAssetPath(norm):null,normalType=imp?.textureType.ToString(),normalSRGB=imp?.sRGBTexture});
                if(texture==null)continue;var sample=Read(texture,tile);sheet.SetPixels((i%cols)*tile,(rows-1-i/cols)*tile,tile,tile,sample.GetPixels().Select(c=>c.gamma).ToArray());UnityEngine.Object.DestroyImmediate(sample);
            }
            sheet.Apply();File.WriteAllBytes(Review+"/audit-"+name+".png",sheet.EncodeToPNG());UnityEngine.Object.DestroyImmediate(sheet);
        }
        public static Texture2D Read(Texture texture,int size)
        {
            var rt=RenderTexture.GetTemporary(size,size,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);var before=RenderTexture.active;
            try{Graphics.Blit(texture,rt);RenderTexture.active=rt;var result=new Texture2D(size,size,TextureFormat.RGBA32,false,true);result.ReadPixels(new Rect(0,0,size,size),0,0);result.Apply();return result;}
            finally{RenderTexture.active=before;RenderTexture.ReleaseTemporary(rt);}
        }
        public static string CaptureResult()
        {
            GDesign();var results=new List<string>();
            Add("01-mountain-ground",new Vector3(0,550,-430),new Vector3(0,65,0),400);
            float[] stations={105,280,565};string[] names={"02-gravel-road","03-stone-road","04-rock-plates"};
            for(int i=0;i<stations.Length;i++){float s=stations[i];var p=MountainPassGeometry.At(s);Add(names[i],p-MountainPassGeometry.Forward(s)*12+MountainPassGeometry.Right(s)*5+Vector3.up*5,p+MountainPassGeometry.Forward(s)*5);}
            var river=MountainPassGeometry.At(MountainPassGeometry.Ford);
            Add("05-creek-overview",river+new Vector3(-28,43,-24),river,0);
            Add("06-creek-bank",river+MountainPassGeometry.Right(830)*25-MountainPassGeometry.Forward(830)*9+Vector3.up*5,river+MountainPassGeometry.Right(830)*12);
            Add("07-ford-approach",river-MountainPassGeometry.Forward(830)*13+Vector3.up*2.5f,river+Vector3.up*.2f);
            return string.Join("\n",results);
            void Add(string name,Vector3 position,Vector3 aim,float ortho=0){string source=MountainPassReview.Capture("surface-"+name,position,aim,ortho);string destination=Review+"/"+name+".png";File.Copy(source,destination,true);results.Add(Path.GetFullPath(destination));}
        }
        static void GDesign()=>MountainPassGeometry.Design();
    }
}
