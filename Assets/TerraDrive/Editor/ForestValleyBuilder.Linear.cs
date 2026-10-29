using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TerraDrive.Editor
{
    /// <summary>In-place linear valley authoring. Imported resources and the vehicle prefab remain unchanged.</summary>
    public static partial class ForestValleyBuilder
    {
        public const string LinearGroup="Forest Valley - linear forest v3";
        public const string LinearAssets=Root+"/Linear";
        public const string LinearBounds="Woodland bank safeguards - closed contour";
        private const string NaturePack="Assets/Polyeler/EssentialNaturePack/";
        private static readonly Dictionary<string,Material> localNatureMats=new Dictionary<string,Material>();
        private static readonly Dictionary<string,Mesh> middleTreeMeshes=new Dictionary<string,Mesh>();
        private static readonly List<Vector3> occupiedTrees=new List<Vector3>();
        public static string LinearResult {get;private set;}="Not authored";

        public static float LinearElevation(float s)
            => 5.8f+13.8f*Ease(32,119,s)-13.4f*Ease(149,230,s)
                +Hump(s,270,12,0.8f)-Hump(s,295,9,0.55f);
        public static float LinearHalfWidth(float s)
            => 2.8f+0.23f*Mathf.Sin(s*0.043f)+0.12f*Mathf.Sin(s*0.12f)
                +2f*(1-Ease(5,19,s))+2.3f*Ease(315,335,s);
        public static float LinearBank(float s)
            => Mathf.Tan(3.5f*Mathf.Deg2Rad)*Ease(242,255,s)*(1-Ease(277,291,s))
                -Mathf.Tan(2.5f*Mathf.Deg2Rad)*Ease(92,103,s)*(1-Ease(121,133,s));
        public static float LinearProfile(float s,float lateral)
        {
            float half=LinearHalfWidth(s);
            float rut=(0.05f+0.025f*(0.5f+0.5f*Mathf.Sin(s*0.09f)))
                *Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.29f,2));
            float texture=(0.017f*Mathf.Sin(s*1.7f+lateral)+0.008f*Mathf.Sin(s*3.2f-lateral*1.3f));
            float work=Hump(s,247,2.2f,0.09f)-Hump(s,253,2.3f,0.065f)+Hump(s,307,2.7f,0.075f);
            return -0.035f*Mathf.Pow(lateral/half,2)-rut+texture+work+LinearBank(s)*lateral;
        }
        public static float LinearLimit(float s,float side)
        {
            float baseWidth=side<0?14.5f:16f;
            float width=baseWidth+2.5f*Mathf.Sin(s*0.041f+side*1.7f)
                +2f*Mathf.PerlinNoise(s*0.027f,side+19f)
                +Hump(s,135,17,side>0?4f:0f)+Hump(s,270,16,side<0?4f:0f);
            return Mathf.Lerp(width,12f,Ease(308,332,s));
        }
        public static void LoadLinearRoute()
        {
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            if(path==null)throw new InvalidOperationException("Forest route is missing.");
            route.Clear();route.AddRange(path.points);distance.Clear();distance.AddRange(path.distances);
            terrainData=Terrain.activeTerrain.terrainData;
        }
        public static float LinearSignedBoundary(Vector3 p)
        {var q=Project(p);return q.distance-LinearLimit(q.station,q.lateral<0?-1:1);}
        public static Vector3 LinearPoint(float s)
        {
            if(s<0)return route[0]+(route[1]-route[0]).normalized*s;
            if(s>distance.Last())return route.Last()+(route.Last()-route[route.Count-2]).normalized*(s-distance.Last());
            int i=distance.BinarySearch(s);if(i>=0)return route[i];i=Mathf.Clamp(~i-1,0,route.Count-2);
            return Vector3.Lerp(route[i],route[i+1],Mathf.InverseLerp(distance[i],distance[i+1],s));
        }
        public static Vector3 LinearRight(float s)
        {var d=LinearPoint(s+0.4f)-LinearPoint(s-0.4f);d.y=0;return Vector3.Cross(Vector3.up,d.normalized);}

        [MenuItem("Tools/Terra Drive/Evolve existing Forest Valley to linear woodland")]
        public static void EvolveLinearValley()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlaying||scene.path!=ScenePath||scene.isDirty)
                throw new InvalidOperationException("Open the saved Forest Valley outside Play Mode.");
            if(GameObject.Find(LinearGroup)!=null)throw new InvalidOperationException("Linear woodland already exists; refusing to overwrite manual edits.");
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();var terrain=Terrain.activeTerrain;
            var roads=UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None).OrderBy(r=>r.startDistance).ToArray();
            if(path==null||terrain==null||roads.Length!=9)throw new InvalidOperationException("Unexpected existing scene; no authoring performed.");
            foreach(string folder in new[]{"","/Materials","/Textures","/Meshes","/Terrain"})Directory.CreateDirectory(LinearAssets+folder);
            AssetDatabase.Refresh();
            var archived=new GameObject("Previous Forest Valley - preserved authoring snapshot");archived.tag="EditorOnly";
            foreach(string n in new[]{"Forest - clustered trees","Verges - bushes and grass","Rock outcrops and roadside stones","Quiet trail markers",RefinementGroup})
            {var old=GameObject.Find(n);if(old!=null)old.transform.SetParent(archived.transform,true);}
            archived.SetActive(false);
            var added=new GameObject(LinearGroup);terrainData=terrain.terrainData;CreateLinearRoute(path);
            PrepareLinearGround(roads[0].GetComponent<MeshRenderer>().sharedMaterial);
            SculptLinearTerrain(terrain);RebuildLinearRoad(path,roads);
            CreateLinearBounds(added.transform);CreateLandscapeSkirt(added.transform);
            CreateTrailEndpoints(added.transform,path);
            var buggy=UnityEngine.Object.FindFirstObjectByType<MotionCore.Vehicle.Controllers.BasicCarController>();
            buggy.transform.SetPositionAndRotation(LinearPoint(7f)+Vector3.up*0.15f,
                Quaternion.LookRotation(Vector3.Cross(LinearRight(7),Vector3.up),Vector3.up));
            path.inspectionStations=new[]{7f,43f,85f,155f,185f,275f,path.Length-0.65f};
            path.designMaxGrade=17f;
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            LinearResult=$"Linear woodland authored in existing scene: {path.Length:F2} m; road sections={path.GetComponentsInChildren<RoadSurfaceSection>().Length}; Terrain preserved at 300x300 m.";
            Debug.Log(LinearResult);
        }
        private static void CreateLinearRoute(ForestRoute path)
        {
            Vector3[] controls={new Vector3(0,0,-8),new Vector3(0,0,14),new Vector3(-12,0,35),
                new Vector3(-29,0,53),new Vector3(-34,0,78),new Vector3(-31,0,105),new Vector3(-16,0,123),
                new Vector3(8,0,136),new Vector3(33,0,153),new Vector3(40,0,176),new Vector3(23,0,194),
                new Vector3(-4,0,204),new Vector3(-30,0,222),new Vector3(-42,0,239)};
            var dense=new List<Vector3>();
            for(int i=0;i<controls.Length-1;i++)for(int j=0;j<80;j++)
            {
                float t=j/80f;var a=controls[Mathf.Max(i-1,0)];var b=controls[i];var c=controls[i+1];var d=controls[Mathf.Min(i+2,controls.Length-1)];
                dense.Add(0.5f*(2*b+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t));
            }
            dense.Add(controls.Last());route.Clear();distance.Clear();route.Add(dense[0]);distance.Add(0);
            float accumulated=0,next=0.65f;
            for(int i=1;i<dense.Count;i++)
            {
                float length=Vector3.Distance(dense[i-1],dense[i]);
                while(accumulated+length>=next)
                {route.Add(Vector3.Lerp(dense[i-1],dense[i],(next-accumulated)/length));distance.Add(next);next+=0.65f;}
                accumulated+=length;
            }
            route.Add(dense.Last());distance.Add(accumulated);
            for(int i=0;i<route.Count;i++){var p=route[i];p.y=LinearElevation(distance[i]);route[i]=p;}
            path.points=route.ToArray();path.distances=distance.ToArray();path.halfWidths=distance.Select(LinearHalfWidth).ToArray();
            path.leftLimits=distance.Select(s=>LinearLimit(s,-1)).ToArray();path.rightLimits=distance.Select(s=>LinearLimit(s,1)).ToArray();
            EditorUtility.SetDirty(path);
        }
        private static Texture2D GroundCopy(string source,string name,bool normal,int maxSize=1024)
        {
            string p=LinearAssets+"/Textures/"+name+Path.GetExtension(source);
            if(AssetDatabase.LoadAssetAtPath<Texture2D>(p)==null&&!AssetDatabase.CopyAsset(source,p))throw new IOException(source);
            var imp=(TextureImporter)AssetImporter.GetAtPath(p);
            imp.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;imp.sRGBTexture=!normal;
            imp.maxTextureSize=maxSize;imp.mipmapEnabled=true;imp.wrapMode=TextureWrapMode.Repeat;imp.anisoLevel=4;
            imp.SetPlatformTextureSettings(new TextureImporterPlatformSettings{name="Android",overridden=true,maxTextureSize=maxSize,format=TextureImporterFormat.ASTC_6x6});
            imp.SaveAndReimport();return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }
        private static Texture2D Tex(string p)=>AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        private static Material SaveLinearMaterial(Material m,string name)
        {m.name=name;AssetDatabase.CreateAsset(m,LinearAssets+"/Materials/"+name+".mat");return m;}
        private static void PrepareLinearGround(Material road)
        {
            string raw="Assets/dry_ground_rocks_4k.blend/textures/";
            var dry=GroundCopy(raw+"dry_ground_rocks_diff_4k.jpg","DryGround",false,2048);
            var normal=GroundCopy(raw+"dry_ground_rocks_nor_gl_4k.exr","DryGround_Normal",true,1024);
            var grass=GroundCopy(NaturePack+"Materials/Textures/Forest_GreenGround.png","ForestGrass",false);
            var grassN=GroundCopy(NaturePack+"Materials/Textures/Forest_GreenGround_N.png","ForestGrass_Normal",true);
            var litter=GroundCopy(NaturePack+"Materials/Textures/Forest_Leaves.png","ForestLitter",false);
            var litterN=GroundCopy(NaturePack+"Materials/Textures/Forest_Leaves_N.png","ForestLitter_Normal",true);
            var gravel=Tex("Assets/YughuesFreeGroundMaterials/Textures/T_YFGM_SoilGravel03_d.tga");
            var gravelN=Tex("Assets/YughuesFreeGroundMaterials/Textures/T_YFGM_SoilGravel03_n.tga");
            // Roughness is data: load without sRGB conversion and pack Unity smoothness explicitly.
            var rough=new Texture2D(2,2,TextureFormat.RGBA32,false,true);rough.LoadImage(File.ReadAllBytes(raw+"dry_ground_rocks_rough_4k.jpg"));
            var mask=new Texture2D(1024,1024,TextureFormat.RGBA32,false,true);var pixels=new Color32[1024*1024];
            for(int y=0;y<1024;y++)for(int x=0;x<1024;x++)
            {float r=rough.GetPixelBilinear((x+0.5f)/1024,(y+0.5f)/1024).r;pixels[y*1024+x]=new Color(0,1,0,1-r);}
            mask.SetPixels32(pixels);mask.Apply();string maskPath=LinearAssets+"/Textures/DryGround_Mask.png";
            File.WriteAllBytes(maskPath,mask.EncodeToPNG());UnityEngine.Object.DestroyImmediate(rough);UnityEngine.Object.DestroyImmediate(mask);
            AssetDatabase.ImportAsset(maskPath);var mi=(TextureImporter)AssetImporter.GetAtPath(maskPath);mi.sRGBTexture=false;mi.mipmapEnabled=true;mi.maxTextureSize=1024;
            mi.SetPlatformTextureSettings(new TextureImporterPlatformSettings{name="Android",overridden=true,maxTextureSize=1024,format=TextureImporterFormat.ASTC_6x6});mi.SaveAndReimport();
            road.SetTexture("_BaseMap",dry);road.SetTexture("_BumpMap",normal);road.SetTexture("_GravelMap",gravel);road.SetTexture("_GravelNormal",gravelN);
            road.SetTexture("_GrassMap",grass);road.SetTexture("_GrassNormal",grassN);road.SetTexture("_SurfaceMask",Tex(maskPath));road.SetFloat("_UseSurfaceMask",1);
            road.SetFloat("_TextureScale",0.35f);road.SetFloat("_GrassTextureScale",0.5f);road.SetColor("_BaseColor",Color.white);road.enableInstancing=true;EditorUtility.SetDirty(road);
            var layers=new TerrainLayer[4];Texture2D[] albedo={grass,litter,dry,Tex("Assets/YughuesFreeRockMaterials/Textures/T_YFRM_03_d.tga")};
            Texture2D[] normals={grassN,litterN,normal,Tex("Assets/YughuesFreeRockMaterials/Textures/T_YFRM_03_n.tga")};
            for(int i=0;i<4;i++)
            {
                layers[i]=new TerrainLayer{diffuseTexture=albedo[i],normalMapTexture=normals[i],tileSize=Vector2.one*(i<2?2f:3f),normalScale=0.55f,smoothness=0.04f,metallic=0};
                AssetDatabase.CreateAsset(layers[i],LinearAssets+"/Terrain/"+new[]{"Grass","ForestLitter","DryEarth","Rock"}[i]+".terrainlayer");
            }
            terrainData.terrainLayers=layers;
            for(int i=3;i<=4;i++)
            {
                string b="Assets/YughuesFreeRockMaterials/Textures/T_YFRM_"+i.ToString("00");
                var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){enableInstancing=true};
                m.SetFloat("_WorkflowMode",0);m.EnableKeyword("_SPECULAR_SETUP");m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetTexture("_BaseMap",Tex(b+"_d.tga"));m.SetTexture("_BumpMap",Tex(b+"_n.tga"));m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_SpecGlossMap",Tex(b+"_s.tga"));m.SetFloat("_Smoothness",0.22f);m.SetFloat("_BumpScale",0.7f);SaveLinearMaterial(m,"ForestRock"+i);
            }
            var background=new Material(road);background.SetTexture("_BaseMap",litter);background.SetTexture("_BumpMap",litterN);
            background.SetFloat("_UseSurfaceMask",0);SaveLinearMaterial(background,"WoodlandBackground");
        }
        private static float NaturalLandscape(float x,float z)
        {
            return 3f+2.8f*Mathf.PerlinNoise(x*0.019f+20,z*0.019f+14)+1.6f*Mathf.PerlinNoise(x*0.047f+7,z*0.047f+9)
                +15f*Mathf.Exp(-Mathf.Pow((x+105)/42,2)-Mathf.Pow((z-205)/65,2))
                +19f*Mathf.Exp(-Mathf.Pow((x-113)/48,2)-Mathf.Pow((z-66)/76,2))
                +8f*Mathf.Exp(-Mathf.Pow((x+60)/65,2)-Mathf.Pow((z+65)/50,2));
        }
        private static float LinearTerrainHeight(Vector3 p)
        {
            var q=Project(p);float s=q.station,side=q.lateral<0?-1:1,d=q.distance;
            float half=LinearHalfWidth(s),limit=LinearLimit(s,side),floor=q.center.y;
            float natural=NaturalLandscape(p.x,p.z);
            float nearby=floor-0.18f+0.45f*Mathf.Sin(p.x*0.12f+p.z*0.055f)+0.45f*Mathf.PerlinNoise(p.x*0.19f+32,p.z*0.19f+41);
            // Real wooded banks hide the secondary closed safeguard. There is no perimeter mountain ring.
            float bank=(3.1f+1.6f*Mathf.PerlinNoise(s*0.024f,side+5))*Ease(limit-6.5f,limit+1.5f,d);
            float gully=-1.2f*Hump(s,side<0?215:285,24,1)*Mathf.Exp(-Mathf.Pow((d-(limit-5))/2.3f,2));
            float shoulder=nearby+bank+gully;
            float h=Mathf.Lerp(shoulder,natural,Ease(limit+6,limit+27,d));
            if(d<half+3.5f)
            {
                float bed=floor+LinearProfile(s,q.lateral)-0.38f;
                h=Mathf.Lerp(bed,h,Ease(half+1.0f,half+3.5f,d));
            }
            // The mesh apron extends outside the centreline ends; carve its complete wheel envelope.
            if(s<0.05f||s>distance.Last()-0.05f)
            {
                Vector3 end=s<1?route[0]:route.Last(),f=Vector3.Cross(LinearRight(s),Vector3.up);
                float along=Vector3.Dot(p-end,f),lat=Vector3.Dot(p-end,LinearRight(s));
                bool apron=s<1?along>=-6&&along<=0:along>=0&&along<=6;
                if(apron&&Mathf.Abs(lat)<half+2.1f)h=Mathf.Min(h,floor+LinearProfile(s,lat)-0.38f);
                // A broad earthen run-out rises before the final outcrop. It avoids a vertical
                // rock impact immediately beyond the finish and still hides the buried safeguard.
                if(s>distance.Last()-0.05f&&along>0&&Mathf.Abs(lat)<10)
                {
                    float clearing=floor+LinearProfile(s,lat)-0.38f+3.7f*Ease(3.5f,14f,along);
                    h=Mathf.Lerp(clearing,h,Ease(7.5f,10,Mathf.Abs(lat)));
                }
            }
            return Mathf.Max(0.5f,h);
        }
        private static void SculptLinearTerrain(Terrain terrain)
        {
            int n=terrainData.heightmapResolution;var heights=new float[n,n];
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
                heights[z,x]=LinearTerrainHeight(TerrainOrigin+new Vector3(x*300f/(n-1),0,z*300f/(n-1)))/terrainData.size.y;
            terrainData.SetHeights(0,0,heights);
            int a=terrainData.alphamapResolution;var alpha=new float[a,a,4];
            for(int z=0;z<a;z++)for(int x=0;x<a;x++)
            {
                var p=TerrainOrigin+new Vector3(x*300f/(a-1),0,z*300f/(a-1));var q=Project(p);
                float noise=Mathf.PerlinNoise(p.x*0.061f+23,p.z*0.061f+7);
                float soil=(1-Ease(LinearHalfWidth(q.station)-0.2f,LinearHalfWidth(q.station)+2.4f,q.distance))*0.92f;
                float rock=Ease(LinearLimit(q.station,q.lateral<0?-1:1)-4,LinearLimit(q.station,q.lateral<0?-1:1)+1,q.distance)*0.36f
                    *(0.25f+0.75f*Mathf.PerlinNoise(p.x*0.08f+43,p.z*0.08f+11));
                float grass=Mathf.Clamp01(0.35f+noise*0.8f)*(1-soil)*(1-rock);
                float litter=Mathf.Max(0.04f,1-soil-rock-grass);float total=soil+rock+grass+litter;
                alpha[z,x,0]=grass/total;alpha[z,x,1]=litter/total;alpha[z,x,2]=soil/total;alpha[z,x,3]=rock/total;
            }
            terrainData.SetAlphamaps(0,0,alpha);terrainData.SetBaseMapDirty();terrain.heightmapPixelError=4;terrain.drawInstanced=true;
            terrain.Flush();EditorUtility.SetDirty(terrainData);
        }
        private static void RebuildLinearRoad(ForestRoute path,RoadSurfaceSection[] previous)
        {
            var stations=new List<float>();for(float s=-6;s<0;s+=0.65f)stations.Add(s);
            stations.AddRange(distance);for(float s=distance.Last()+0.65f;s<distance.Last()+6;s+=0.65f)stations.Add(s);stations.Add(distance.Last()+6);
            var made=new List<Mesh>();int chunk=0;
            for(int start=0;start<stations.Count-1;start+=40,chunk++)
            {
                int end=Mathf.Min(start+40,stations.Count-1),rows=end-start+1;var verts=new Vector3[rows*49];var uv=new Vector2[verts.Length];var meta=new Vector2[verts.Length];var colours=new Color[verts.Length];var tris=new int[(rows-1)*48*6];int ti=0;
                for(int row=0;row<rows;row++)
                {
                    float s=stations[start+row],half=LinearHalfWidth(s);var centre=LinearPoint(s);var right=LinearRight(s);
                    for(int col=0;col<49;col++)
                    {
                        int v=row*49+col;float lateral=Mathf.Lerp(-half-2.2f,half+2.2f,col/48f),shoulder=Ease(half-0.3f,half+2.15f,Mathf.Abs(lateral));
                        var p=centre+right*lateral;float top=centre.y+LinearProfile(s,lateral);
                        float ground=Terrain.activeTerrain.SampleHeight(p)+TerrainOrigin.y;
                        float apron=Mathf.Max(Ease(-3,-6,s),Ease(distance.Last()+3,distance.Last()+6,s));
                        // InverseLerp supports reversed ranges; taper only beyond usable route.
                        p.y=Mathf.Lerp(top,ground+0.025f,Mathf.Max(shoulder*shoulder,apron));
                        verts[v]=p;uv[v]=new Vector2(p.x,p.z);meta[v]=new Vector2(s,lateral);
                        float gravel=Mathf.Clamp01(0.15f+0.32f*Mathf.PerlinNoise(s*0.063f,lateral*0.28f+21)+0.16f*Hump(s,276,13,1));
                        float wear=Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.34f,2));
                        colours[v]=new Color(gravel,shoulder,0.18f*wear*(1-shoulder),1);
                        if(row<rows-1&&col<48){tris[ti++]=v;tris[ti++]=v+49;tris[ti++]=v+1;tris[ti++]=v+1;tris[ti++]=v+49;tris[ti++]=v+50;}
                    }
                }
                RoadSurfaceSection section;Mesh mesh;
                if(chunk<previous.Length){section=previous[chunk];mesh=section.GetComponent<MeshFilter>().sharedMesh;mesh.Clear();}
                else
                {
                    var go=new GameObject();go.transform.SetParent(path.transform,false);section=go.AddComponent<RoadSurfaceSection>();go.AddComponent<MeshFilter>();go.AddComponent<MeshRenderer>();go.AddComponent<MeshCollider>();
                    mesh=new Mesh{name=$"ForestRoad_{start:000}"};AssetDatabase.CreateAsset(mesh,Root+$"/Meshes/{mesh.name}.asset");
                }
                mesh.vertices=verts;mesh.uv=uv;mesh.uv2=meta;mesh.colors=colours;mesh.triangles=tris;mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();made.Add(mesh);
                section.name=$"Road {stations[start]:000}-{stations[end]:000} m";section.startDistance=stations[start];section.endDistance=stations[end];section.surface=stations[start]>240?GroundSurfaceKind.Gravel:GroundSurfaceKind.DryEarth;
                section.GetComponent<MeshFilter>().sharedMesh=mesh;section.GetComponent<MeshRenderer>().sharedMaterial=previous[0].GetComponent<MeshRenderer>().sharedMaterial;
                section.GetComponent<MeshCollider>().sharedMesh=null;section.GetComponent<MeshCollider>().sharedMesh=mesh;
                GameObjectUtility.SetStaticEditorFlags(section.gameObject,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);EditorUtility.SetDirty(mesh);
            }
            for(int i=0;i<made.Count-1;i++)
            {
                var a=made[i].normals;var b=made[i+1].normals;int offset=a.Length-49;
                for(int j=0;j<49;j++){var n=(a[offset+j]+b[j]).normalized;a[offset+j]=b[j]=n;}
                made[i].normals=a;made[i+1].normals=b;EditorUtility.SetDirty(made[i]);EditorUtility.SetDirty(made[i+1]);
            }
        }
        private static void CreateLinearBounds(Transform parent)
        {
            var group=new GameObject(LinearBounds);group.transform.SetParent(parent,false);
            // March the union of route-distance envelopes, avoiding self-intersecting offset splines.
            const float step=2f;int count=0;
            for(float z=-30;z<258;z+=step)for(float x=-85;x<85;x+=step)
            {
                Vector3[] corners={new Vector3(x,0,z),new Vector3(x+step,0,z),new Vector3(x+step,0,z+step),new Vector3(x,0,z+step)};
                float[] values=corners.Select(LinearSignedBoundary).ToArray();var crossings=new List<Vector3>();
                for(int e=0;e<4;e++){int b=(e+1)%4;if((values[e]<0)==(values[b]<0))continue;crossings.Add(Vector3.Lerp(corners[e],corners[b],values[e]/(values[e]-values[b])));}
                for(int k=0;k+1<crossings.Count;k+=2)
                {
                    Vector3 a=crossings[k],b=crossings[k+1],mid=(a+b)*0.5f;var q=Project(mid);
                    var go=new GameObject($"Buried bank safeguard {count++:000}");go.transform.SetParent(group.transform,false);
                    go.transform.SetPositionAndRotation(new Vector3(mid.x,q.center.y+10,mid.z),Quaternion.LookRotation(b-a));
                    go.AddComponent<BoxCollider>().size=new Vector3(1.2f,36,Vector3.Distance(a,b)+0.65f);
                    GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.OccludeeStatic);
                }
            }
        }
        public static void RefitLinearFinish()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Author outside Play Mode.");
            LoadLinearRoute();var parent=GameObject.Find(LinearGroup).transform;var terrain=Terrain.activeTerrain;
            var anchors=new List<PlantAnchor>();
            foreach(string n in new[]{"Habitat forest - near and middle distance","Habitat forest - background clusters","Forest floor - shrubs young trees and herbs","Natural banks - rock and fallen timber","Bank woodland - dense mixed groups","Final clearing - woodland canopy backdrop"})
            {
                var group=parent.Find(n);if(group==null)continue;
                foreach(Transform child in group)anchors.Add(new PlantAnchor{transform=child,ground=terrain.SampleHeight(child.position)});
            }
            SculptLinearTerrain(terrain);
            foreach(var filter in parent.Find("Distant landscape continuation - visual only").GetComponentsInChildren<MeshFilter>())
            {
                var m=filter.sharedMesh;var v=m.vertices;
                for(int i=0;i<v.Length;i++)
                {var p=v[i];bool edge=Mathf.Abs(p.x+150)<0.01f||Mathf.Abs(p.x-150)<0.01f||Mathf.Abs(p.z+45)<0.01f||Mathf.Abs(p.z-255)<0.01f;p.y=edge?terrain.SampleHeight(p):LinearTerrainHeight(p);v[i]=p;}
                m.vertices=v;m.RecalculateNormals();m.RecalculateBounds();EditorUtility.SetDirty(m);
            }
            foreach(var a in anchors)a.transform.position+=Vector3.up*(terrain.SampleHeight(a.transform.position)-a.ground);
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            path.leftLimits=distance.Select(s=>LinearLimit(s,-1)).ToArray();path.rightLimits=distance.Select(s=>LinearLimit(s,1)).ToArray();
            var roads=UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None).OrderBy(s=>s.startDistance).ToArray();RebuildLinearRoad(path,roads);
            // Only this generated safeguard group is replaced; no imported or archived objects are removed.
            UnityEngine.Object.DestroyImmediate(GameObject.Find(LinearBounds));CreateLinearBounds(parent);
            foreach(int i in new[]{3,4})
            {var m=AssetDatabase.LoadAssetAtPath<Material>(LinearAssets+"/Materials/ForestRock"+i+".mat");m.DisableKeyword("_SPECGLOSSMAP");m.EnableKeyword("_METALLICSPECGLOSSMAP");EditorUtility.SetDirty(m);}
            foreach(var g in parent.GetComponentsInChildren<LODGroup>())
            {
                if(!g.name.Contains(" - ")||g.name.Contains("sapling"))continue;
                foreach(var r in g.GetLODs()[0].renderers)
                    if(Project(g.transform.position).distance>11)r.shadowCastingMode=ShadowCastingMode.Off;
            }
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }
        public static void SoftenFinalClearing()
        {
            RefitLinearFinish();var parent=GameObject.Find(LinearGroup).transform;float s=distance.Last();
            Vector3 forward=Vector3.Cross(LinearRight(s),Vector3.up);
            var stones=parent.Find("Natural banks - rock and fallen timber");
            var cap=stones.Cast<Transform>().Where(t=>Vector3.Dot(t.position-route.Last(),forward)>7&&Vector3.Distance(new Vector2(t.position.x,t.position.z),new Vector2(route.Last().x,route.Last().z))<23&&t.name.StartsWith("Forest rock")).OrderBy(t=>Vector3.Dot(t.position-route.Last(),LinearRight(s))).ToArray();
            for(int i=0;i<cap.Length;i++)
            {
                var rock=cap[i];var p=route.Last()+forward*(13.5f+0.7f*Mathf.Sin(i*2.1f))+LinearRight(s)*((i-(cap.Length-1)*0.5f)*2.5f);
                float oldGround=Terrain.activeTerrain.SampleHeight(rock.position);p.y=rock.position.y+Terrain.activeTerrain.SampleHeight(p)-oldGround;rock.position=p;
                foreach(var c in rock.GetComponentsInChildren<Collider>())c.enabled=false;
            }
            var sign=GameObject.Find("Wooden trail sign - finish").transform;var signP=LinearPoint(s+7)+LinearRight(s)*4.5f;signP.y=Terrain.activeTerrain.SampleHeight(signP);sign.position=signP;
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }
        public static void StrengthenBankWoodland()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Plant outside Play Mode.");
            LoadLinearRoute();var parent=GameObject.Find(LinearGroup).transform;
            if(parent.Find("Bank woodland - dense mixed groups")!=null)throw new InvalidOperationException("Bank woodland is already authored.");
            random=new System.Random(631103);occupiedTrees.Clear();localNatureMats.Clear();middleTreeMeshes.Clear();
            foreach(var g in parent.GetComponentsInChildren<LODGroup>())if(g.GetLODs().Length==3)occupiedTrees.Add(g.transform.position);
            var group=new GameObject("Bank woodland - dense mixed groups");group.transform.SetParent(parent,false);int count=0;
            for(float s=13;s<distance.Last()-17;s+=Range(4.7f,7.1f))foreach(float side in new[]{-1f,1f})
            {
                for(int j=0;j<2;j++)
                {
                    float st=s+Range(-2.1f,2.1f),offset=LinearLimit(st,side)+Range(-3,3.5f);var p=LinearPoint(st)+LinearRight(st)*side*offset;
                    if(CanPlantTree(p,2.65f)){PlantHabitatTree(p,group.transform,st,false,false);count++;}
                }
            }
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            LinearResult="Additional mixed bank trees="+count;Debug.Log(LinearResult);
        }
        public static void PolishFinishSightline()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Author outside Play Mode.");
            LoadLinearRoute();var parent=GameObject.Find(LinearGroup).transform;float s=distance.Last();
            var sign=GameObject.Find("Wooden trail sign - finish").transform;
            var signP=LinearPoint(s+7)+LinearRight(s)*4.5f;signP.y=Terrain.activeTerrain.SampleHeight(signP);
            sign.SetPositionAndRotation(signP,Quaternion.LookRotation(Vector3.Cross(LinearRight(s),Vector3.up)));
            if(parent.Find("Final clearing - woodland canopy backdrop")==null)
            {
                random=new System.Random(631105);occupiedTrees.Clear();localNatureMats.Clear();middleTreeMeshes.Clear();
                foreach(var g in parent.GetComponentsInChildren<LODGroup>())if(g.GetLODs().Length==3)occupiedTrees.Add(g.transform.position);
                var group=new GameObject("Final clearing - woodland canopy backdrop");group.transform.SetParent(parent,false);int added=0;
                for(int attempt=0;attempt<80&&added<14;attempt++)
                {
                    var p=route.Last()+Vector3.Cross(LinearRight(s),Vector3.up)*Range(10.5f,16)+LinearRight(s)*Range(-13,13);
                    if(p.z>253.5f||LinearSignedBoundary(p)<0.4f||occupiedTrees.Any(q=>new Vector2(q.x-p.x,q.z-p.z).sqrMagnitude<2.7f*2.7f))continue;
                    occupiedTrees.Add(p);PlantHabitatTree(p,group.transform,s,true,false);added++;
                }
                LinearResult="Finish canopy trees="+added;
            }
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }
        private static void CreateLandscapeSkirt(Transform parent)
        {
            var group=new GameObject("Distant landscape continuation - visual only");group.transform.SetParent(parent,false);
            Vector4[] strips={new Vector4(-260,-145,150,-45),new Vector4(150,-145,260,365),new Vector4(-260,255,150,365),new Vector4(-260,-45,-150,255)};
            int index=0;
            foreach(var r in strips)
            {
                int nx=Mathf.CeilToInt((r.z-r.x)/8),nz=Mathf.CeilToInt((r.w-r.y)/8);var v=new Vector3[(nx+1)*(nz+1)];var c=new Color[v.Length];var triangles=new List<int>();
                for(int iz=0;iz<=nz;iz++)for(int ix=0;ix<=nx;ix++)
                {
                    int i=iz*(nx+1)+ix;float x=Mathf.Lerp(r.x,r.z,ix/(float)nx),z=Mathf.Lerp(r.y,r.w,iz/(float)nz);var p=new Vector3(x,0,z);
                    bool edge=Mathf.Abs(x+150)<0.01f||Mathf.Abs(x-150)<0.01f||Mathf.Abs(z+45)<0.01f||Mathf.Abs(z-255)<0.01f;
                    float y=edge?Terrain.activeTerrain.SampleHeight(p):LinearTerrainHeight(p);
                    v[i]=new Vector3(x,y,z);c[i]=new Color(0.1f,0.3f+0.2f*Mathf.PerlinNoise(x*0.03f,z*0.03f),0,1);
                    if(ix<nx&&iz<nz){triangles.AddRange(new[]{i,i+nx+1,i+1,i+1,i+nx+1,i+nx+2});}
                }
                var m=new Mesh{name="LandscapeSkirt"+index};m.vertices=v;m.colors=c;m.triangles=triangles.ToArray();m.RecalculateNormals();m.RecalculateBounds();AssetDatabase.CreateAsset(m,LinearAssets+"/Meshes/"+m.name+".asset");
                var go=new GameObject("Background land "+index++);go.transform.SetParent(group.transform,false);go.AddComponent<MeshFilter>().sharedMesh=m;
                go.AddComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(LinearAssets+"/Materials/WoodlandBackground.mat");
                GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            }
        }
        private static void CreateTrailEndpoints(Transform parent,ForestRoute path)
        {
            var group=new GameObject("Trailhead and final forest clearing");group.transform.SetParent(parent,false);
            CreateTrailSign(group.transform,15,5.4f,"ЛЕСНАЯ ДОЛИНА\nЛЕСНАЯ ТРОПА");
            CreateTrailSign(group.transform,path.Length+7,4.5f,"ЛЕСНАЯ ПОЛЯНА\nКОНЕЦ МАРШРУТА");
        }
        private static void CreateTrailSign(Transform parent,float s,float lateral,string text)
        {
            Vector3 p=LinearPoint(s)+LinearRight(s)*lateral;p.y=Terrain.activeTerrain.SampleHeight(p);var root=new GameObject("Wooden trail sign - "+(s<30?"start":"finish"));root.transform.SetParent(parent,false);
            root.transform.SetPositionAndRotation(p,Quaternion.LookRotation(Vector3.Cross(LinearRight(s),Vector3.up)));
            var mat=CopyNatureMaterial(AssetDatabase.LoadAssetAtPath<Material>(NaturePack+"Materials/Decayed_wood.mat"));
            bool finish=s>distance.Last();float boardHeight=finish?2.45f:1.65f,poleHeight=finish?2.7f:1.9f;
            foreach(var item in new[]{new Vector4(0,poleHeight*0.5f,0.12f,poleHeight),new Vector4(0,boardHeight,2.35f,0.65f)})
            {
                var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name="Weathered timber";go.transform.SetParent(root.transform,false);go.transform.localPosition=new Vector3(item.x,item.y,0);
                go.transform.localScale=new Vector3(item.z,item.w,0.15f);go.GetComponent<MeshRenderer>().sharedMaterial=mat;
            }
            var label=new GameObject("Trail inscription");label.transform.SetParent(root.transform,false);label.transform.localPosition=new Vector3(0,boardHeight+0.01f,-0.081f);
            var tm=label.AddComponent<TextMesh>();tm.text=text;tm.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");tm.fontSize=40;tm.characterSize=0.07f;tm.anchor=TextAnchor.MiddleCenter;tm.alignment=TextAlignment.Center;tm.color=new Color(0.9f,0.86f,0.69f);label.GetComponent<MeshRenderer>().sharedMaterial=tm.font.material;
        }
        private static Material CopyNatureMaterial(Material source)
        {
            if(source==null)throw new InvalidOperationException("Missing nature material.");
            if(localNatureMats.TryGetValue(source.name,out var cached))return cached;
            string p=LinearAssets+"/Materials/"+source.name+".mat";var m=AssetDatabase.LoadAssetAtPath<Material>(p);
            if(m==null){m=new Material(source){enableInstancing=true};SaveLinearMaterial(m,source.name);}
            // Repair only local copies of the imported bark assignments.
            if(source.name=="SawtoothOak_wood"||source.name=="PlaneTree_wood")
            {m.SetTexture("_BumpMap",Tex(NaturePack+"Materials/Textures/"+source.name+"_N.png"));m.EnableKeyword("_NORMALMAP");}
            m.SetFloat("_Smoothness",0.12f);EditorUtility.SetDirty(m);localNatureMats[source.name]=m;return m;
        }

        [MenuItem("Tools/Terra Drive/Plant linear woodland (once)")]
        public static void PlantLinearForest()
        {
            if(EditorApplication.isPlaying||GameObject.Find(LinearGroup)==null)throw new InvalidOperationException("Author linear route first.");
            var parent=GameObject.Find(LinearGroup).transform;
            if(parent.Find("Habitat forest - near and middle distance")!=null)throw new InvalidOperationException("Forest already planted; preserving manual edits.");
            LoadLinearRoute();random=new System.Random(631030);occupiedTrees.Clear();localNatureMats.Clear();middleTreeMeshes.Clear();
            var near=new GameObject("Habitat forest - near and middle distance");near.transform.SetParent(parent,false);
            var back=new GameObject("Habitat forest - background clusters");back.transform.SetParent(parent,false);
            var under=new GameObject("Forest floor - shrubs young trees and herbs");under.transform.SetParent(parent,false);
            var stones=new GameObject("Natural banks - rock and fallen timber");stones.transform.SetParent(parent,false);
            int adult=0,young=0,shrubs=0,herbs=0,rocks=0;
            // Irregular groups follow habitats and sight lines, rather than filling a square grid.
            for(float s=0;s<distance.Last();s+=Range(5.2f,8.4f))foreach(float side in new[]{-1f,1f})
            {
                for(int j=0;j<2;j++)
                {
                    float st=Mathf.Clamp(s+Range(-3,3),0,distance.Last()),offset=side*Range(j==0?6.3f:11.5f,j==0?9.3f:20.5f);
                    var p=LinearPoint(st)+LinearRight(st)*offset;if(CanPlantTree(p,3.2f)){PlantHabitatTree(p,near.transform,st,false,false);adult++;}
                }
            }
            for(int cluster=0;cluster<48;cluster++)
            {
                float s=Range(0,distance.Last()),side=random.Next(2)==0?-1:1;var centre=LinearPoint(s)+LinearRight(s)*side*Range(21,49);
                for(int j=0;j<10;j++)
                {
                    float angle=Range(0,Mathf.PI*2),radius=Range(0,10);var p=centre+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*radius;
                    if(CanPlantTree(p,3.4f)){PlantHabitatTree(p,back.transform,s,true,false);adult++;}
                }
            }
            for(int i=0;i<90;i++)
            {
                float s=Range(0,distance.Last()),side=random.Next(2)==0?-1:1;var p=LinearPoint(s)+LinearRight(s)*side*Range(6.2f,19);
                if(CanPlantTree(p,2.1f)){PlantHabitatTree(p,under.transform,s,false,true);young++;}
            }
            for(int i=0;i<260;i++)
            {
                float s=Range(2,distance.Last()-2),side=random.Next(2)==0?-1:1;var p=LinearPoint(s)+LinearRight(s)*side*Range(5.3f,22);
                if(!ClearOfRoad(p,1.6f))continue;
                PlantSmall(random.Next(2)==0?"JapaneseEurya":"JapaneseLaurel",p,Range(0.8f,1.65f),under.transform,false);shrubs++;
            }
            for(int i=0;i<430;i++)
            {
                float s=Range(2,distance.Last()-2),side=random.Next(2)==0?-1:1;var p=LinearPoint(s)+LinearRight(s)*side*Range(3.7f,16);
                if(!ClearOfRoad(p,0.7f))continue;
                PlantSmall(random.Next(3)==0?"ViolaGrypoceras":"Mugwort",p,Range(0.18f,0.48f),under.transform,false);herbs++;
            }
            // Broken outcrops at selected banks, not an unbroken wall of repeated rocks.
            foreach(float s in new[]{8f,49f,87f,123f,175f,218f,267f,306f,distance.Last()-2})
            {
                float side=((int)s%3)==0?-1:1;
                for(int j=0;j<6;j++)
                {
                    float st=Mathf.Clamp(s+Range(-6,6),0,distance.Last());var p=LinearPoint(st)+LinearRight(st)*side*(LinearLimit(st,side)+Range(-3,2));
                    PlantRock(p,Range(1.7f,4.4f),stones.transform,rocks++);
                }
            }
            for(int i=0;i<55;i++)
            {
                float s=Range(12,distance.Last()-12),side=random.Next(2)==0?-1:1;var p=LinearPoint(s)+LinearRight(s)*side*Range(5.2f,13);
                if(ClearOfRoad(p,2f))PlantRock(p,Range(0.35f,1.05f),stones.transform,rocks++);
            }
            for(int i=0;i<38;i++)
            {
                float s=Range(10,distance.Last()-10),side=random.Next(2)==0?-1:1;var p=LinearPoint(s)+LinearRight(s)*side*Range(7.5f,18);
                if(ClearOfRoad(p,3f))PlantSmall("Decayed_wood_"+new[]{"A","B","C","D","E"}[i%5],p,Range(0.45f,0.9f),stones.transform,true);
            }
            // Behind both clearings, visible rocky woodland closes the route without a sudden road-end wall.
            foreach(float s in new[]{0f,distance.Last()})
            {
                Vector3 forward=Vector3.Cross(LinearRight(s),Vector3.up);float direction=s<1?-1:1;
                for(int j=-3;j<=3;j++)
                {
                    var p=LinearPoint(s)+forward*direction*11f+LinearRight(s)*j*3.2f;
                    PlantRock(p,Range(1.7f,2.7f),stones.transform,rocks++);
                    var t=p+forward*direction*3;if(CanPlantTree(t,2.4f)){PlantHabitatTree(t,near.transform,s,false,false);adult++;}
                }
            }
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            LinearResult=$"Habitat forest planted: adults={adult}, young={young}, shrubs={shrubs}, herbs={herbs}, rocks={rocks}. Full source LOD0 retained with an intermediate canopy LOD and distant source cards.";Debug.Log(LinearResult);
        }
        private static bool ClearOfRoad(Vector3 p,float extra)
        {var q=Project(p);return q.distance>LinearHalfWidth(q.station)+extra;}
        private static bool CanPlantTree(Vector3 p,float spacing)
        {
            if(p.x<-143||p.x>143||p.z<-37||p.z>249||!ClearOfRoad(p,3.1f))return false;
            foreach(var q in occupiedTrees){var d=q-p;d.y=0;if(d.sqrMagnitude<spacing*spacing)return false;}
            occupiedTrees.Add(p);return true;
        }
        private static void PlantHabitatTree(Vector3 p,Transform parent,float station,bool background,bool young)
        {
            bool high=station>65&&station<185;int pick=random.Next(100);string species;
            if(high)species=pick<42?"JapaneseCedar":pick<76?"JapaneseCypress":pick<90?"Pine":"SawtoothOak";
            else species=pick<32?"SawtoothOak":pick<51?"PlaneTree":pick<72?"JapaneseCedar":pick<88?"JapaneseCypress":"Pine";
            float height=species=="JapaneseCypress"?Range(13,18):species=="JapaneseCedar"?Range(12,17):species=="Pine"?Range(11,14):Range(8,12);
            if(young)height*=0.38f;
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(NaturePack+"Prefabs/"+species+".prefab");
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab);go.name=species+(young?" sapling":"")+" - "+occupiedTrees.Count;go.transform.SetParent(parent,false);
            go.transform.SetPositionAndRotation(p,Quaternion.Euler(0,Range(0,360),0));var group=go.GetComponent<LODGroup>();var original=group.GetLODs();var full=original[0].renderers[0];
            float scale=height/Mathf.Max(full.bounds.size.y,0.01f);go.transform.localScale*=scale;
            p.y=Terrain.activeTerrain.SampleHeight(p)+go.transform.position.y-full.bounds.min.y-0.04f;go.transform.position=p;
            foreach(var col in go.GetComponentsInChildren<Collider>())col.enabled=false;
            foreach(var r in go.GetComponentsInChildren<Renderer>()){r.sharedMaterials=r.sharedMaterials.Select(CopyNatureMaterial).ToArray();r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=true;}
            full.shadowCastingMode=background||young||Project(p).distance>11?ShadowCastingMode.Off:ShadowCastingMode.On;
            Mesh mid=GetMiddleTree(species,full.GetComponent<MeshFilter>().sharedMesh);
            var midGo=new GameObject(species+" intermediate canopy");midGo.transform.SetParent(full.transform.parent,false);midGo.transform.localPosition=full.transform.localPosition;midGo.transform.localRotation=full.transform.localRotation;midGo.transform.localScale=full.transform.localScale;
            midGo.AddComponent<MeshFilter>().sharedMesh=mid;var mr=midGo.AddComponent<MeshRenderer>();mr.sharedMaterials=full.sharedMaterials;mr.shadowCastingMode=ShadowCastingMode.Off;
            group.SetLODs(new[]{new LOD(0.13f,new[]{full}){fadeTransitionWidth=0.18f},new LOD(0.045f,new Renderer[]{mr}){fadeTransitionWidth=0.2f},new LOD(0.009f,original[1].renderers){fadeTransitionWidth=0.2f}});
            group.fadeMode=LODFadeMode.CrossFade;group.animateCrossFading=true;group.RecalculateBounds();
            if(!background||LinearSignedBoundary(p)<8)
            {
                var capsule=go.AddComponent<CapsuleCollider>();float rootScale=go.transform.lossyScale.x;
                capsule.height=height*0.62f/rootScale;capsule.radius=(young?0.12f:Mathf.Clamp(height*0.018f,0.16f,0.31f))/rootScale;
                capsule.center=go.transform.InverseTransformPoint(new Vector3(p.x,Terrain.activeTerrain.SampleHeight(p)+capsule.height*rootScale*0.5f-0.06f,p.z));
            }
            foreach(var r in go.GetComponentsInChildren<Renderer>())GameObjectUtility.SetStaticEditorFlags(r.gameObject,StaticEditorFlags.OccludeeStatic);
        }
        private static Mesh GetMiddleTree(string name,Mesh source)
        {
            if(middleTreeMeshes.TryGetValue(name,out var existing))return existing;
            existing=AssetDatabase.LoadAssetAtPath<Mesh>(LinearAssets+"/Meshes/"+name+"_MiddleCanopy.asset");
            if(existing!=null){middleTreeMeshes[name]=existing;return existing;}
            var data=ReadTreeMesh(source);var v=data.vertices.ToArray();var triangles=new int[data.triangles.Length][];
            triangles[0]=data.triangles[0];
            for(int sub=1;sub<triangles.Length;sub++)
            {
                var list=new List<int>();int[] indices=data.triangles[sub];
                // The imported foliage uses independent two-triangle cards. Keep alternate cards,
                // modestly widen those retained, and never discard trunk geometry.
                for(int t=0;t<indices.Length;t+=12)
                {
                    int count=Mathf.Min(6,indices.Length-t);var unique=indices.Skip(t).Take(count).Distinct().ToArray();Vector3 centre=Vector3.zero;
                    foreach(int i in unique)centre+=data.vertices[i];centre/=unique.Length;
                    foreach(int i in unique)v[i]=centre+(data.vertices[i]-centre)*1.22f;
                    for(int j=0;j<count;j++)list.Add(indices[t+j]);
                }
                triangles[sub]=list.ToArray();
            }
            var mesh=new Mesh{name=name+"_MiddleCanopy"};mesh.vertices=v;mesh.normals=data.normals;mesh.uv=data.uv;mesh.subMeshCount=triangles.Length;
            for(int sub=0;sub<triangles.Length;sub++)mesh.SetTriangles(triangles[sub],sub);mesh.RecalculateBounds();mesh.RecalculateTangents();
            string path=LinearAssets+"/Meshes/"+mesh.name+".asset";AssetDatabase.CreateAsset(mesh,path);middleTreeMeshes[name]=mesh;return mesh;
        }
        private static GameObject PlantSmall(string name,Vector3 p,float height,Transform parent,bool collide)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(NaturePack+"Prefabs/"+name+".prefab");var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab);go.transform.SetParent(parent,false);go.transform.SetPositionAndRotation(p,Quaternion.Euler(0,Range(0,360),0));
            NormalizeInstance(go,height,false);
            foreach(var c in go.GetComponentsInChildren<Collider>())c.enabled=false;
            foreach(var r in go.GetComponentsInChildren<Renderer>()){r.sharedMaterials=r.sharedMaterials.Select(CopyNatureMaterial).ToArray();r.shadowCastingMode=ShadowCastingMode.Off;}
            if(collide){var box=go.AddComponent<BoxCollider>();FitRockBoxToLocalMesh(go,box);}
            var lod=go.GetComponent<LODGroup>();
            if(lod==null){lod=go.AddComponent<LODGroup>();lod.SetLODs(new[]{new LOD(0.012f,go.GetComponentsInChildren<Renderer>())});}
            else {var levels=lod.GetLODs();levels[levels.Length-1].screenRelativeTransitionHeight=0.012f;lod.SetLODs(levels);}
            lod.RecalculateBounds();return go;
        }
        private static void PlantRock(Vector3 p,float height,Transform parent,int index)
        {
            var go=PlantSmall("Rock_"+new[]{"A","B","C","D"}[index%4],p,height,parent,true);
            go.name="Forest rock - "+index;go.transform.Rotate(Range(-12,12),0,Range(-10,10));
            foreach(var r in go.GetComponentsInChildren<Renderer>())r.sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(LinearAssets+"/Materials/ForestRock"+(index%2+3)+".mat");
            var box=go.GetComponent<BoxCollider>();FitRockBoxToLocalMesh(go,box);
        }
    }
}
