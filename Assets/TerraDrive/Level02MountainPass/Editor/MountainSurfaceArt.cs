using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Local baked visual/small-scale surface authoring. Never changes the route,
    /// vehicle settings, surface response coefficients or imported source assets.</summary>
    public static class MountainSurfaceArt
    {
        public const string Root="Assets/TerraDrive/Level02MountainPass/SurfaceArt";
        public const string Baselines="Assets/TerraDrive/Level02MountainPass/Editor/SurfaceBaselines";
        public static Terrain Terrain;public static ForestRoute Route;public static Transform Foundation;
        public static Material RoadMaterial;
        static string Ground="Assets/YughuesFreeGroundMaterials/Textures/T_YFGM_";
        static string Rock="Assets/YughuesFreeRockMaterials/Textures/T_YFRM_";
        public static T Save<T>(T obj,string path) where T:UnityEngine.Object
        {
            var old=AssetDatabase.LoadAssetAtPath<T>(path);if(old!=null){EditorUtility.CopySerialized(obj,old);UnityEngine.Object.DestroyImmediate(obj);EditorUtility.SetDirty(old);return old;}
            AssetDatabase.CreateAsset(obj,path);return obj;
        }
        public static Texture2D Tex(string path)=>AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        public static Vector3 Cover(float s)
        {
            float gravel=Window(s,30,45,145,165)+Window(s,355,372,440,458);
            float stone=Window(s,230,245,325,345)+Window(s,635,650,737,755)+Window(s,791,803,852,868)+Window(s,992,1008,1105,1127);
            float plate=Window(s,495,510,615,635);
            var v=new Vector3(gravel,stone,plate);return v/Mathf.Max(1,v.x+v.y+v.z);
        }
        static float Window(float s,float a,float b,float c,float d)=>G.Smooth(a,b,s)*(1-G.Smooth(c,d,s));
        public static float MicroHeight(float s,float t)
        {
            var w=Cover(s);float gate=G.Smooth(0,.24f,Mathf.Abs(t))*(1-G.Smooth(.76f,1,Mathf.Abs(t)));
            float plates=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.45f,.60f,Mathf.Sin(s*.92f+t*5.5f)*Mathf.Sin(s*.33f-t*4)));
            float stones=.5f+.5f*Mathf.Sin(s*2.7f+t*9.2f)*Mathf.Sin(s*1.1f-t*8.3f);
            return gate*(w.x*.009f*stones+w.y*.035f*stones+w.z*.048f*plates);
        }
        public static string Apply()
        {
            if(EditorApplication.isPlaying||UnityEngine.SceneManagement.SceneManager.GetActiveScene().path!=MountainPassBuilder.ScenePath)throw new InvalidOperationException("Open Level02 outside Play Mode.");
            foreach(var p in new[]{Root,Root+"/Textures",Root+"/Materials",Root+"/Layers",Root+"/Meshes",Baselines})Directory.CreateDirectory(p);
            Foundation=GameObject.Find("Mountain Pass - authored foundation").transform;Terrain=Foundation.GetComponentInChildren<Terrain>();Route=Foundation.GetComponentInChildren<ForestRoute>();
            var group=GameObject.Find("ExistingVehicleSystems");var protectedComponents=group.GetComponentsInChildren<Component>(true).Concat(Foundation.GetComponentsInChildren<WheelSurfaceResponse>(true)).Concat(Foundation.GetComponentsInChildren<RoadSurfacePatch>(true)).Concat(new Component[]{Route}).Where(c=>c!=null).ToArray();
            var before=protectedComponents.ToDictionary(c=>c,c=>EditorJsonUtility.ToJson(c));
            CreateMaterials();CoatRoad();MountainCreekArt.Build();PaintTerrain();
            var changes=protectedComponents.Where(c=>before[c]!=EditorJsonUtility.ToJson(c)).Select(c=>c.name+":"+c.GetType().Name).ToArray();
            Directory.CreateDirectory(MountainSurfaceAudit.Review);File.WriteAllText(MountainSurfaceAudit.Review+"/simulation-guard.txt",$"Compared {protectedComponents.Length} simulator/route/patch components. Differences={changes.Length}\n"+string.Join("\n",changes));
            if(changes.Length>0)throw new InvalidOperationException("Protected configuration changed: "+string.Join(",",changes));
            Foundation.GetComponentInChildren<RoadSurfaceSystem>().CollectPatches();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(Foundation.gameObject.scene);EditorSceneManager.SaveScene(Foundation.gameObject.scene);
            return "Local materials, road relief and creek baked. Route and simulator configuration unchanged.";
        }
        static Texture2D CorrectPbrNormal(string folder,string stem)
        {
            string path=Root+"/Textures/"+stem+"_Normal.png";if(Tex(path)!=null)return Tex(path);
            var source=Tex(folder+"/"+stem+"_nor_gl_4k.exr");var image=MountainSurfaceAudit.Read(source,1024);var colors=image.GetPixels();
            bool gamma=(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source)) as TextureImporter).sRGBTexture;
            if(gamma)for(int i=0;i<colors.Length;i++)colors[i]=colors[i].gamma;
            image.SetPixels(colors);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);AssetDatabase.ImportAsset(path);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.textureType=TextureImporterType.NormalMap;importer.sRGBTexture=false;importer.maxTextureSize=1024;importer.SaveAndReimport();return Tex(path);
        }
        static TerrainLayer Layer(string name,Texture2D albedo,Texture2D normal,float tile,Color tint,float smooth)
        {
            var layer=new TerrainLayer {name=name,diffuseTexture=albedo,normalMapTexture=normal,tileSize=new Vector2(tile,tile),normalScale=.75f,metallic=0,smoothness=smooth,diffuseRemapMin=Vector4.zero,diffuseRemapMax=new Vector4(tint.r,tint.g,tint.b,1)};
            return Save(layer,Root+"/Layers/"+name+".terrainlayer");
        }
        static Texture2D LocalAlbedo(string name,string source,Color tint)
        {
            string path=Root+"/Textures/"+name+".png";
            var image=MountainSurfaceAudit.Read(Tex(source),1024);var pixels=image.GetPixels();
            for(int i=0;i<pixels.Length;i++){var c=pixels[i].gamma;float grey=c.grayscale;c=Color.Lerp(c,new Color(grey,grey,grey,1),name.Contains("Earth")||name.Contains("Shoulder")?.78f:.25f);c.r*=tint.r;c.g*=tint.g;c.b*=tint.b;pixels[i]=c;}
            image.SetPixels(pixels);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);AssetDatabase.ImportAsset(path);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.sRGBTexture=true;importer.maxTextureSize=1024;importer.SaveAndReimport();return Tex(path);
        }
        public static void CreateMaterials()
        {
            var floorNormal=CorrectPbrNormal("Assets/forest_floor_4k.blend/textures","forest_floor");var mudNormal=CorrectPbrNormal("Assets/mud_forest_4k 1.blend/textures","mud_forest");
            var material=new Material(Shader.Find("Terra Drive/Level02/Mountain Road")){name="Mountain road - earth gravel stone plates",enableInstancing=true};
            var earth=LocalAlbedo("Mountain Brown Earth",Ground+"GroundStones01_d.tga",new Color(.66f,.60f,.54f));
            var rock=LocalAlbedo("Mountain Grey Rock",Rock+"05_d.tga",new Color(.84f,.87f,.89f));
            var cliff=LocalAlbedo("Mountain Cliff",Rock+"03_d.tga",new Color(.82f,.86f,.90f));
            var grass=LocalAlbedo("Mountain Green Ground",Ground+"Grass03_d.tga",new Color(.62f,.76f,.62f));
            var shoulder=LocalAlbedo("Forest Shoulder","Assets/forest_floor_4k.blend/textures/forest_floor_diff_4k.jpg",new Color(.52f,.49f,.44f));
            material.SetTexture("_Earth",earth);material.SetTexture("_EarthNormal",Tex(Ground+"GroundStones01_n.tga"));
            material.SetTexture("_Gravel",Tex(Ground+"Ground01_d.tga"));material.SetTexture("_GravelNormal",Tex(Ground+"Ground01_n.tga"));
            material.SetTexture("_Stone",Tex(Rock+"09_d.tga"));material.SetTexture("_StoneNormal",Tex(Rock+"09_n.tga"));
            material.SetTexture("_Plate",rock);material.SetTexture("_PlateNormal",Tex(Rock+"05_n.tga"));
            material.SetTexture("_Shoulder",shoulder);material.SetTexture("_ShoulderNormal",floorNormal);
            material.SetTexture("_CoverageMap",Tex(MountainPassBuilder.Folder+"/Textures/Surface Coverage.asset"));
            RoadMaterial=Save(material,Root+"/Materials/Mountain Road Covers.mat");
            var layers=new[]{Layer("Mountain Earth",earth,Tex(Ground+"GroundStones01_n.tga"),5,Color.white,.09f),
                Layer("Grey Rock",cliff,Tex(Rock+"03_n.tga"),18,Color.white,.13f),
                Layer("Moss and Grass",grass,Tex(Ground+"Grass03_n.tga"),4,Color.white,.07f),
                Layer("Wet Mountain Soil",Tex("Assets/mud_forest_4k 1.blend/textures/mud_forest_diff_4k.jpg"),mudNormal,3,new Color(.74f,.76f,.74f),.24f)};
            Terrain.terrainData.terrainLayers=layers;
            var bank=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Creek gravel and wet stones",enableInstancing=true};bank.SetTexture("_BaseMap",Tex(Ground+"Ground01_d.tga"));bank.SetTexture("_BumpMap",Tex(Ground+"Ground01_n.tga"));bank.EnableKeyword("_NORMALMAP");bank.SetColor("_BaseColor",new Color(.48f,.51f,.50f));bank.SetFloat("_Smoothness",.15f);bank.SetTextureScale("_BaseMap",new Vector2(.9f,.9f));Save(bank,Root+"/Materials/Creek Gravel.mat");
        }
        public static void CoatRoad()
        {
            foreach(var section in Foundation.Find("Road - continuous collidable ribbon").GetComponentsInChildren<RoadSurfaceSection>())
            {
                var mesh=section.GetComponent<MeshFilter>().sharedMesh;string path=Baselines+"/"+mesh.name.Replace('/','_')+".asset";var baseline=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(baseline==null){baseline=UnityEngine.Object.Instantiate(mesh);AssetDatabase.CreateAsset(baseline,path);}
                var vertices=baseline.vertices;var normals=baseline.normals;var colors=new Color[vertices.Length];
                for(int i=0;i<vertices.Length;i++)
                {
                    float s=section.startDistance+(i/17)*.5f,t=i%17/16f*2-1;var w=Cover(s);float shoulder=G.Smooth(.82f,1,Mathf.Abs(t));
                    vertices[i].y+=MicroHeight(s,t);colors[i]=new Color(w.x,w.y,w.z,shoulder);
                    float along=(MicroHeight(s+.2f,t)-MicroHeight(s-.2f,t))/.4f;
                    float across=(MicroHeight(s,t+.02f)-MicroHeight(s,t-.02f))/.04f/(G.HalfWidth(s)+.8f);
                    normals[i]=(normals[i]-G.Forward(s)*along-G.Right(s)*across).normalized;
                }
                mesh.vertices=vertices;mesh.normals=normals;mesh.colors=colors;mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
                section.GetComponent<MeshRenderer>().sharedMaterial=RoadMaterial;var collider=section.GetComponent<MeshCollider>();collider.sharedMesh=null;collider.sharedMesh=mesh;
            }
        }
        static void PaintTerrain()
        {
            var data=Terrain.terrainData;int n=data.alphamapResolution;var nearest=new float[n,n];var station=new float[n,n];for(int z=0;z<n;z++)for(int x=0;x<n;x++)nearest[z,x]=999;
            float cell=data.size.x/(n-1);var origin=Terrain.transform.position;
            for(int i=0;i<Route.points.Length-1;i+=4)
            {
                int j=Mathf.Min(i+4,Route.points.Length-1);var a=Route.points[i];var b=Route.points[j];var d=b-a;d.y=0;
                int x0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)-origin.x-14)/cell)),x1=Mathf.Min(n-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)-origin.x+14)/cell));
                int z0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.z,b.z)-origin.z-14)/cell)),z1=Mathf.Min(n-1,Mathf.CeilToInt((Mathf.Max(a.z,b.z)-origin.z+14)/cell));
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){var p=new Vector3(origin.x+x*cell,0,origin.z+z*cell);var v=p-a;v.y=0;float t=Mathf.Clamp01(Vector3.Dot(v,d)/d.sqrMagnitude);var q=p-Vector3.Lerp(a,b,t);q.y=0;float distance=q.magnitude;if(distance<nearest[z,x]){nearest[z,x]=distance;station[z,x]=Mathf.Lerp(Route.distances[i],Route.distances[j],t);}}
            }
            var alpha=new float[n,n,4];
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                float u=x/(float)(n-1),v=z/(float)(n-1),slope=data.GetSteepness(u,v),height=data.GetInterpolatedHeight(u,v);var p=new Vector3(origin.x+u*data.size.x,0,origin.z+v*data.size.z);
                float noise=Mathf.PerlinNoise(p.x*.022f+100,p.z*.022f+100),rock=Mathf.Clamp01(G.Smooth(16,47,slope)*.88f+G.Smooth(105,175,height)*.20f);
                float grass=(1-rock)*(1-G.Smooth(17,33,slope))*(.22f+.4f*noise)*(1-G.Smooth(125,190,height));
                float wet=MountainCreekArt.WetWeight(p)*.68f*(1-G.Smooth(20,45,slope));
                float edge=1-G.Smooth(G.HalfWidth(station[z,x])+1,G.HalfWidth(station[z,x])+7,nearest[z,x]);var cover=Cover(station[z,x]);
                rock=Mathf.Lerp(rock,Mathf.Max(rock,(cover.x*.25f+cover.y*.55f+cover.z*.72f)),edge*.8f);grass*=1-edge*.75f;wet=Mathf.Min(wet,1-rock-grass);
                float soil=Mathf.Max(0,1-rock-grass-wet),sum=soil+rock+grass+wet;alpha[z,x,0]=soil/sum;alpha[z,x,1]=rock/sum;alpha[z,x,2]=grass/sum;alpha[z,x,3]=wet/sum;
            }
            data.SetAlphamaps(0,0,alpha);data.SetBaseMapDirty();Terrain.Flush();EditorUtility.SetDirty(data);
        }
        [MenuItem("Terra Drive/Level02/Bake covers and creek (keeps route)")]
        static void FromMenu(){if(EditorUtility.DisplayDialog("Level02 surfaces","Перезапечь локальные покрытия и русло? Траектория и игровые системы сохранятся.","Перезапечь","Отмена"))Debug.Log(Apply());}
    }
}
