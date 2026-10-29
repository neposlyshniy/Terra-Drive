using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TerraDrive.Editor
{
    /// <summary>Deterministic, editor-only terrain/road authoring; no runtime generation cost.</summary>
    public static partial class ForestValleyBuilder
    {
        public const string Root = "Assets/TerraDrive/ForestValley";
        public const string ScenePath = "Assets/Scenes/Level01_ForestValley.unity";
        private const float TerrainSize = 300f;
        private static readonly Vector3 TerrainOrigin = new Vector3(-150f, 0f, -45f);
        private static readonly List<Vector3> route = new List<Vector3>();
        private static readonly List<float> distance = new List<float>();
        private static System.Random random;
        private static TerrainData terrainData;
        private static Material natureMaterial, rockMaterial, barkMaterial, leafMaterial;
        private static int serial;

        private struct Projection
        {
            public float distance, lateral, station;
            public Vector3 center;
        }

        [MenuItem("Tools/Terra Drive/Build Forest Valley")]
        public static void Build()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Exit Play Mode first.");
            if (File.Exists(ScenePath) || AssetDatabase.IsValidFolder(Root))
                throw new InvalidOperationException("Forest Valley already exists. Refusing to overwrite authored assets.");
            if (SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Active scene has unsaved changes; save them before building.");
            random = new System.Random(63017); serial = 0;
            Directory.CreateDirectory(Root + "/Textures"); Directory.CreateDirectory(Root + "/Materials");
            Directory.CreateDirectory(Root + "/Meshes"); Directory.CreateDirectory(Root + "/Terrain");
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Level01_ForestValley";
            BuildRoute();
            Material[] earth = BuildMaterials();
            BuildTerrain(earth);
            var routeObject = new GameObject("Forest route - authored centreline");
            var definition = routeObject.AddComponent<ForestRoute>();
            definition.points = route.ToArray(); definition.distances = distance.ToArray();
            definition.halfWidths = distance.Select(HalfWidth).ToArray();
            BuildRoad(routeObject.transform, earth);
            BuildScenery();
            BuildLighting();
            BuildVehicle();
            BuildWayfinding();
            RecordScenePrefabOverrides();
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"Forest Valley created: {distance.Last():F1} m, {route.Count} route samples. Original assets untouched.");
        }

        private static void BuildRoute()
        {
            route.Clear(); distance.Clear();
            Vector3[] controls = {
                new Vector3(0,0,-5), new Vector3(0,0,18), new Vector3(-8,0,42),
                new Vector3(-22,0,64), new Vector3(-13,0,86), new Vector3(7,0,108),
                new Vector3(24,0,128), new Vector3(29,0,148), new Vector3(17,0,169), new Vector3(3,0,190)
            };
            var dense = new List<Vector3>();
            for (int i = 0; i < controls.Length - 1; i++)
                for (int j = 0; j < 60; j++)
                {
                    float t = j / 60f;
                    Vector3 a = controls[Mathf.Max(0,i-1)], b = controls[i];
                    Vector3 c = controls[i+1], d = controls[Mathf.Min(controls.Length-1,i+2)];
                    dense.Add(0.5f*((2*b)+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t));
                }
            dense.Add(controls.Last());
            route.Add(dense[0]); distance.Add(0f);
            float accumulated = 0f, next = 0.7f;
            for (int i = 1; i < dense.Count; i++)
            {
                float length = Vector3.Distance(dense[i-1], dense[i]);
                while (accumulated + length >= next)
                {
                    route.Add(Vector3.Lerp(dense[i-1],dense[i],(next-accumulated)/length));
                    distance.Add(next); next += 0.7f;
                }
                accumulated += length;
            }
            route.Add(dense.Last()); distance.Add(accumulated);
            for (int i = 0; i < route.Count; i++)
            { var p = route[i]; p.y = RouteHeight(distance[i]); route[i] = p; }
        }

        public static float RouteHeight(float station) => 5.2f + Mathf.Sin(station*0.032f)
            - 0.6f*Mathf.Cos(station*0.061f) + 1.4f*Mathf.Exp(-Mathf.Pow((station-125f)/28f,2));
        public static float HalfWidth(float station) => 2.85f + 0.35f*Mathf.Sin(station*0.047f) + 0.15f*Mathf.Sin(station*0.11f);

        public static float Profile(float station, float lateral)
        {
            float half = HalfWidth(station);
            float rut = (0.045f + 0.035f*(0.5f+0.5f*Mathf.Sin(station*0.13f)))
                * Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.28f,2));
            float rough = 0.014f*Mathf.Sin(station*1.6f+lateral*0.6f) + 0.009f*Mathf.Sin(station*3.1f-lateral);
            float crown = -0.035f*Mathf.Pow(Mathf.Clamp(lateral/half,-1.5f,1.5f),2);
            return crown - rut + rough + 0.012f*Mathf.Sin(station*0.042f)*lateral;
        }

        private static Projection Project(Vector3 p)
        {
            float best = float.PositiveInfinity; var result = new Projection();
            for (int i = 0; i < route.Count - 1; i++)
            {
                Vector3 a = route[i], delta = route[i+1]-a; a.y=0; delta.y=0;
                Vector3 flat = p; flat.y=0;
                float t = Mathf.Clamp01(Vector3.Dot(flat-a,delta)/Mathf.Max(delta.sqrMagnitude,0.0001f));
                Vector3 offset=flat-(a+delta*t); float sq=offset.sqrMagnitude;
                if (sq>=best) continue;
                best=sq; Vector3 right=Vector3.Cross(Vector3.up,delta.normalized);
                result=new Projection{distance=Mathf.Sqrt(sq),lateral=Vector3.Dot(offset,right),
                    station=Mathf.Lerp(distance[i],distance[i+1],t),center=Vector3.Lerp(route[i],route[i+1],t)};
            }
            return result;
        }

        private static float NaturalHeight(float x,float z)
        {
            float n=Mathf.PerlinNoise((x+370)*0.013f,(z+150)*0.013f)*8f
                +Mathf.PerlinNoise((x+100)*0.034f,(z+500)*0.034f)*2f;
            float west=13f*Mathf.Exp(-((x+67)*(x+67)+(z-80)*(z-80))/2800f);
            float east=16f*Mathf.Exp(-((x-88)*(x-88)+(z-152)*(z-152))/3600f);
            return 2f+n+west+east;
        }

        private static float GroundHeight(Vector3 p)
        {
            var projection=Project(p); float width=HalfWidth(projection.station);
            float cover=width+2f;
            float clearance=0.27f*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(width+0.6f,cover,projection.distance)));
            float road=projection.center.y+Profile(projection.station,projection.lateral)-clearance;
            float blend=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(cover,cover+10f,projection.distance));
            return Mathf.Lerp(road,NaturalHeight(p.x,p.z),blend);
        }

        private static void BuildTerrain(Material[] materials)
        {
            terrainData=new TerrainData{name="Forest Valley Terrain",heightmapResolution=513,
                alphamapResolution=256,size=new Vector3(TerrainSize,45f,TerrainSize)};
            var layers=new TerrainLayer[4];
            for(int i=0;i<4;i++)
            {
                layers[i]=new TerrainLayer{name=new[]{"Forest Grass","Earth","Gravel","Weathered Rock"}[i],
                    diffuseTexture=(Texture2D)materials[i].GetTexture("_BaseMap"),
                    normalMapTexture=(Texture2D)materials[i].GetTexture("_BumpMap"),
                    tileSize=new Vector2(5f,5f),normalScale=0.45f,smoothness=0.08f};
                AssetDatabase.CreateAsset(layers[i],Root+"/Terrain/"+layers[i].name+".terrainlayer");
            }
            terrainData.terrainLayers=layers;
            var heights=new float[513,513];
            for(int z=0;z<513;z++) for(int x=0;x<513;x++)
                heights[z,x]=GroundHeight(TerrainOrigin+new Vector3(x*TerrainSize/512f,0,z*TerrainSize/512f))/45f;
            terrainData.SetHeights(0,0,heights);
            var map=new float[256,256,4];
            for(int z=0;z<256;z++)for(int x=0;x<256;x++)
            {
                var p=TerrainOrigin+new Vector3(x*TerrainSize/255f,0,z*TerrainSize/255f);
                var projection=Project(p); float slope=terrainData.GetSteepness(x/255f,z/255f);
                float dirt=(1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(3f,8f,projection.distance)))*0.85f;
                float rock=Mathf.Clamp01((slope-19f)/24f)*0.75f;
                float gravel=(1-rock)*(0.07f+0.12f*Mathf.PerlinNoise(x*0.065f,z*0.065f));
                float grass=Mathf.Max(0.05f,1f-dirt-rock-gravel);float sum=grass+dirt+rock+gravel;
                map[z,x,0]=grass/sum;map[z,x,1]=dirt/sum;map[z,x,2]=gravel/sum;map[z,x,3]=rock/sum;
            }
            terrainData.SetAlphamaps(0,0,map);
            AssetDatabase.CreateAsset(terrainData,Root+"/Terrain/ForestValleyTerrain.asset");
            var go=Terrain.CreateTerrainGameObject(terrainData);go.name="Forest Valley - sculpted terrain";
            go.transform.position=TerrainOrigin;
            var terrain=go.GetComponent<Terrain>();terrain.heightmapPixelError=6;terrain.basemapDistance=100;
            terrain.drawInstanced=true;terrain.detailObjectDistance=35f;
            var mat=new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));
            mat.name="Forest Terrain URP";AssetDatabase.CreateAsset(mat,Root+"/Materials/ForestTerrain.mat");terrain.materialTemplate=mat;
        }

        private static void BuildRoad(Transform parent,Material[] earth)
        {
            var mat=new Material(Shader.Find("Terra Drive/Forest Road")){name="Blended forest road"};
            mat.SetTexture("_BaseMap",earth[1].GetTexture("_BaseMap"));mat.SetTexture("_GravelMap",earth[2].GetTexture("_BaseMap"));
            mat.SetTexture("_GrassMap",earth[0].GetTexture("_BaseMap"));mat.SetTexture("_BumpMap",earth[1].GetTexture("_BumpMap"));
            mat.SetTexture("_GravelNormal",earth[2].GetTexture("_BumpMap"));
            AssetDatabase.CreateAsset(mat,Root+"/Materials/BlendedRoad.mat");
            const int columns=49,rowsPerChunk=40;
            for(int start=0;start<route.Count-1;start+=rowsPerChunk)
            {
                int end=Mathf.Min(route.Count-1,start+rowsPerChunk);int rows=end-start+1;
                var vertices=new Vector3[rows*columns];var uv=new Vector2[vertices.Length];var colors=new Color[vertices.Length];
                var triangles=new int[(rows-1)*(columns-1)*6];int ti=0;
                for(int row=0;row<rows;row++)
                {
                    int index=start+row;float station=distance[index],half=HalfWidth(station);
                    Vector3 tangent=route[Mathf.Min(route.Count-1,index+1)]-route[Mathf.Max(0,index-1)];tangent.y=0;
                    Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                    for(int col=0;col<columns;col++)
                    {
                        float lateral=Mathf.Lerp(-half-2f,half+2f,col/(columns-1f));int v=row*columns+col;
                        vertices[v]=route[index]+right*lateral+Vector3.up*Profile(station,lateral);
                        uv[v]=new Vector2(vertices[v].x,vertices[v].z)*0.24f;
                        float shoulder=Mathf.SmoothStep(0,1,Mathf.InverseLerp(half-0.5f,half+1.9f,Mathf.Abs(lateral)));
                        float gravel=Mathf.Clamp01(0.22f+0.45f*Mathf.PerlinNoise(station*0.07f,lateral*0.2f+30));
                        float worn=Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.38f,2));
                        colors[v]=new Color(gravel,shoulder,worn*(1-shoulder),1);
                        if(row<rows-1&&col<columns-1)
                        {
                            triangles[ti++]=v;triangles[ti++]=v+columns;triangles[ti++]=v+1;
                            triangles[ti++]=v+1;triangles[ti++]=v+columns;triangles[ti++]=v+columns+1;
                        }
                    }
                }
                var mesh=new Mesh{name=$"ForestRoad_{start:000}"};mesh.vertices=vertices;mesh.uv=uv;mesh.colors=colors;mesh.triangles=triangles;
                mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh,Root+$"/Meshes/{mesh.name}.asset");
                var go=new GameObject($"Road {distance[start]:000}-{distance[end]:000} m");go.transform.SetParent(parent,false);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
                go.AddComponent<MeshCollider>().sharedMesh=mesh;
                var section=go.AddComponent<RoadSurfaceSection>();section.startDistance=distance[start];section.endDistance=distance[end];
                section.surface=start>100&&start<180?GroundSurfaceKind.Gravel:GroundSurfaceKind.DryEarth;
                GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            }
        }

        private static Material[] BuildMaterials()
        {
            string[] names={"ForestGrass","DryEarth","FineGravel","WeatheredRock"};
            var mats=new Material[4];
            for(int type=0;type<4;type++)
            {
                var textures=GenerateTextures(type,names[type]);
                mats[type]=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=names[type],enableInstancing=true};
                mats[type].SetTexture("_BaseMap",textures[0]);mats[type].SetTexture("_BumpMap",textures[1]);
                mats[type].EnableKeyword("_NORMALMAP");mats[type].SetFloat("_BumpScale",0.6f);
                mats[type].SetFloat("_Smoothness",0.08f);mats[type].SetFloat("_Metallic",0);
                AssetDatabase.CreateAsset(mats[type],Root+"/Materials/"+names[type]+".mat");
            }
            var source=AssetDatabase.LoadAssetAtPath<Material>("Assets/EmbersStorm -  Free Nature Pack/Materials/Texture.mat");
            natureMaterial=new Material(source){name="Muted forest atlas",enableInstancing=true};
            natureMaterial.SetColor("_BaseColor",new Color(0.72f,0.76f,0.65f));natureMaterial.SetFloat("_Smoothness",0);
            AssetDatabase.CreateAsset(natureMaterial,Root+"/Materials/NatureAtlas.mat");
            PrepareSummerAtlas();
            rockMaterial=ConvertMaterial("Assets/Hill Rock Mountain Terrain/Materials/Rock/rock_set_mat.mat","RockPBR",false);
            barkMaterial=ConvertMaterial("Assets/Hill Rock Mountain Terrain/Materials/Trees/tree_02/bark_02.mat","PineBark",false);
            leafMaterial=ConvertMaterial("Assets/Hill Rock Mountain Terrain/Materials/Trees/tree_02/leaves_02.mat","PineNeedles",true);
            return mats;
        }

        private static Material ConvertMaterial(string path,string name,bool alpha)
        {
            var source=AssetDatabase.LoadAssetAtPath<Material>(path);
            var mat=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name,enableInstancing=true};
            mat.SetTexture("_BaseMap",source.GetTexture("_MainTex"));mat.SetTexture("_BumpMap",source.GetTexture("_BumpMap"));
            mat.EnableKeyword("_NORMALMAP");mat.SetFloat("_BumpScale",0.7f);mat.SetFloat("_Smoothness",0.08f);mat.SetFloat("_Metallic",0f);
            if(alpha){mat.SetFloat("_AlphaClip",1);mat.EnableKeyword("_ALPHATEST_ON");mat.SetFloat("_Cutoff",0.45f);mat.SetFloat("_Cull",0);mat.renderQueue=2450;}
            AssetDatabase.CreateAsset(mat,Root+"/Materials/"+name+".mat");return mat;
        }

        // Four-way blended Perlin noise wraps exactly at texture boundaries.
        private static float Noise(float u,float v,float scale,float seed)
        {
            return Mathf.Lerp(Mathf.Lerp(Mathf.PerlinNoise(seed+u*scale,seed+v*scale),
                    Mathf.PerlinNoise(seed+(u-1)*scale,seed+v*scale),u),
                Mathf.Lerp(Mathf.PerlinNoise(seed+u*scale,seed+(v-1)*scale),
                    Mathf.PerlinNoise(seed+(u-1)*scale,seed+(v-1)*scale),u),v);
        }

        private static Texture2D[] GenerateTextures(int type,string name)
        {
            const int size=512;var pixels=new Color[size*size];var heights=new float[pixels.Length];
            Color[] low={new Color(0.16f,0.21f,0.08f),new Color(0.23f,0.17f,0.105f),new Color(0.29f,0.26f,0.20f),new Color(0.25f,0.26f,0.23f)};
            Color[] high={new Color(0.38f,0.43f,0.20f),new Color(0.48f,0.36f,0.23f),new Color(0.54f,0.48f,0.36f),new Color(0.51f,0.51f,0.44f)};
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float u=x/(float)size,v=y/(float)size;
                float coarse=Noise(u,v,7,30+type*19),medium=Noise(u,v,39,91+type*13),fine=Noise(u,v,170,17+type*7);
                float grain=((x*73856093u ^ y*19349663u ^ (uint)(type*83492791))%1024)/1023f;
                float t=Mathf.Clamp01(0.45f*coarse+0.35f*medium+0.2f*fine);
                Color c=Color.Lerp(low[type],high[type],Mathf.Clamp01((t-0.25f)*1.8f));
                c*=0.87f+0.21f*grain;
                float pebble=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0.57f,0.72f,Noise(u,v,type==2?95:65,251)));
                if(type==2||type==3)c=Color.Lerp(c,new Color(0.61f,0.58f,0.48f),pebble*0.55f);
                if(type==0)c=Color.Lerp(c,new Color(0.46f,0.42f,0.22f),Mathf.Pow(grain,22)*0.5f);
                pixels[y*size+x]=new Color(c.r,c.g,c.b,1);
                heights[y*size+x]=medium*0.35f+fine*0.16f+pebble*(type==2?0.7f:0.25f)+grain*0.07f;
            }
            var colorTexture=new Texture2D(size,size,TextureFormat.RGBA32,false);colorTexture.SetPixels(pixels);colorTexture.Apply();
            File.WriteAllBytes(Root+"/Textures/"+name+"_Albedo.png",colorTexture.EncodeToPNG());UnityEngine.Object.DestroyImmediate(colorTexture);
            var normals=new Color[pixels.Length];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float dx=heights[y*size+(x+1)%size]-heights[y*size+(x+size-1)%size];
                float dy=heights[((y+1)%size)*size+x]-heights[((y+size-1)%size)*size+x];
                Vector3 n=new Vector3(-dx*2f,-dy*2f,1).normalized;normals[y*size+x]=new Color(n.x*0.5f+0.5f,n.y*0.5f+0.5f,n.z*0.5f+0.5f,1);
            }
            var normalTexture=new Texture2D(size,size,TextureFormat.RGBA32,false,true);normalTexture.SetPixels(normals);normalTexture.Apply();
            File.WriteAllBytes(Root+"/Textures/"+name+"_Normal.png",normalTexture.EncodeToPNG());UnityEngine.Object.DestroyImmediate(normalTexture);
            var result=new Texture2D[2];
            for(int i=0;i<2;i++)
            {
                string path=Root+"/Textures/"+name+(i==0?"_Albedo.png":"_Normal.png");AssetDatabase.ImportAsset(path);
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.wrapMode=TextureWrapMode.Repeat;
                importer.mipmapEnabled=true;importer.anisoLevel=4;importer.maxTextureSize=512;
                importer.textureType=i==0?TextureImporterType.Default:TextureImporterType.NormalMap;
                importer.sRGBTexture=i==0;
                var android=importer.GetPlatformTextureSettings("Android");android.overridden=true;android.maxTextureSize=512;
                android.format=TextureImporterFormat.ASTC_6x6;importer.SetPlatformTextureSettings(android);importer.SaveAndReimport();
                result[i]=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            return result;
        }

        private static string[] Prefabs(string category)
        {
            return AssetDatabase.FindAssets("t:Prefab",new[]{"Assets/EmbersStorm -  Free Nature Pack/Prefabs/"+category})
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p=>p).ToArray();
        }

        private static bool IsSummer(string path)
        {
            var go=AssetDatabase.LoadAssetAtPath<GameObject>(path);int green=0,total=0;
            // UV palette classification avoids spawning the pack's snow/autumn variants.
            foreach(var filter in go.GetComponentsInChildren<MeshFilter>(true))
            {
                using(var data=MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh))
                using(var uv=new Unity.Collections.NativeArray<Vector2>(data[0].vertexCount,Unity.Collections.Allocator.Temp))
                {
                    data[0].GetUVs(0,uv);
                    foreach(var p in uv)
                    {
                        Color c=palette.GetPixelBilinear(p.x,p.y);total++;
                        if(c.g>c.r*1.12f&&c.g>c.b*1.12f)green++;
                    }
                }
            }
            return total>0&&green/(float)total>0.17f;
        }
        private static Texture2D palette;

        private static void BuildScenery()
        {
            palette=new Texture2D(2,2);palette.LoadImage(File.ReadAllBytes("Assets/EmbersStorm -  Free Nature Pack/Texture/Texture.png"));
            string[] pines=Prefabs("Trees/Pine tree").Where(IsSummer).ToArray();
            string[] oaks=Prefabs("Trees/Oak").Where(IsSummer).ToArray();
            string[] bushes=Prefabs("Trees/Bush").Where(IsSummer).ToArray();
            string[] grasses=Prefabs("Plants/Grass").Where(IsSummer).ToArray();
            if(pines.Length==0||oaks.Length==0||bushes.Length==0||grasses.Length==0)
                throw new InvalidOperationException("No suitable summer palette variants found.");
            var treesRoot=new GameObject("Forest - clustered trees").transform;
            var plantsRoot=new GameObject("Verges - bushes and grass").transform;
            var rocksRoot=new GameObject("Rock outcrops and roadside stones").transform;
            var occupied=new List<Vector3>();
            for(int i=0;i<370;i++)
            {
                Vector3 p;
                if(i<205)
                {
                    int index=random.Next(15,route.Count-15);var tangent=route[index+1]-route[index-1];tangent.y=0;
                    Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                    p=route[index]+right*Range(8f,28f)*(random.Next(2)==0?-1:1)+tangent.normalized*Range(-5,5);
                }
                else p=new Vector3(Range(-132,132),0,Range(-29,238));
                var projection=Project(p);
                if(projection.distance<HalfWidth(projection.station)+4f||Clearance(p)<12f
                    ||occupied.Any(q=>(q-p).sqrMagnitude<12f))continue;
                occupied.Add(p);
                bool detailed=i<205?i%4!=0:i%3==0;
                string path=detailed?"Assets/Hill Rock Mountain Terrain/Prefab/tree_02.prefab":Pick(i%4==0?oaks:pines);
                var tree=Place(path,p,Range(0.8f,1.3f),treesRoot,detailed?1:0);
                // Two real materials on close pines; palette trees share one atlas.
                AddCullLOD(tree,0.018f);
            }
            for(int i=0;i<590;i++)
            {
                int index=random.Next(6,route.Count-6);var tangent=route[index+1]-route[index-1];tangent.y=0;
                Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                float side=random.Next(2)==0?-1:1;
                var p=route[index]+right*(HalfWidth(distance[index])+Range(1.5f,11f))*side+tangent.normalized*Range(-4,4);
                if(Clearance(p)<7f)continue;
                bool bush=i%7==0;var plant=Place(Pick(bush?bushes:grasses),p,Range(0.6f,1.15f),plantsRoot,0);
                foreach(var collider in plant.GetComponentsInChildren<Collider>())collider.enabled=false;
                AddCullLOD(plant,bush?0.025f:0.045f);
            }
            for(int i=0;i<85;i++)
            {
                int index=random.Next(12,route.Count-12);var tangent=route[index+1]-route[index-1];tangent.y=0;
                Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                var p=route[index]+right*Range(6.2f,23f)*(random.Next(2)==0?-1:1);
                if(Clearance(p)<10f)continue;
                string path="Assets/Hill Rock Mountain Terrain/Prefab/rock_set_0"+(1+i%4)+".prefab";
                var rock=Place(path,p,Range(0.25f,0.7f),rocksRoot,2);AddCullLOD(rock,0.012f);
            }
            // A few grouped larger formations create landmarks, off the drivable corridor.
            foreach(var anchor in new[]{new Vector3(-39,0,66),new Vector3(47,0,139),new Vector3(-26,0,177)})
                for(int i=0;i<4;i++)Place("Assets/Hill Rock Mountain Terrain/Prefab/rock_set_0"+(i%4+1)+".prefab",
                    anchor+new Vector3(Range(-3,3),0,Range(-3,3)),Range(0.8f,1.6f),rocksRoot,2);
            UnityEngine.Object.DestroyImmediate(palette);palette=null;
            NormalizeScenery();
        }

        /// <summary>Imported assets have very different native scales; normalize only level instances.</summary>
        public static void NormalizeScenery()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Normalize scenery outside Play Mode.");
            foreach(string groupName in new[]{"Forest - clustered trees","Verges - bushes and grass"})
            {
                var group=GameObject.Find(groupName);if(group==null)continue;
                foreach(Transform child in group.transform)
                {
                    bool tree=groupName.StartsWith("Forest");
                    uint hash=17;foreach(char c in child.name)hash=hash*31+c;
                    float variation=0.85f+(hash%1000)/1000f*0.35f;
                    float target=tree?(child.name.StartsWith("oak")?9f:11f)
                        :child.name.StartsWith("bush")?1.1f:0.42f;
                    NormalizeInstance(child.gameObject,target*variation,tree);
                }
            }
        }

        private static void NormalizeInstance(GameObject go,float height,bool trunk)
        {
            var renderers=go.GetComponentsInChildren<Renderer>();if(renderers.Length==0)return;
            var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
            go.transform.localScale*=height/Mathf.Max(0.01f,bounds.size.y);
            bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
            float ground=Terrain.activeTerrain.SampleHeight(go.transform.position)+Terrain.activeTerrain.transform.position.y;
            go.transform.position+=Vector3.up*(ground-0.04f-bounds.min.y);
            if(trunk)
            {
                foreach(var c in go.GetComponentsInChildren<Collider>())c.enabled=false;
                var capsule=go.GetComponent<CapsuleCollider>();if(capsule==null)capsule=go.AddComponent<CapsuleCollider>();
                capsule.enabled=true;capsule.direction=1;
                float scale=Mathf.Abs(go.transform.lossyScale.y);
                capsule.height=height*0.66f/scale;
                capsule.radius=Mathf.Clamp(height*0.021f,0.13f,0.34f)/scale;
                capsule.center=go.transform.InverseTransformPoint(new Vector3(go.transform.position.x,ground+height*0.32f,go.transform.position.z));
            }
            var lod=go.GetComponent<LODGroup>();if(lod!=null)lod.RecalculateBounds();
        }

        public static void PolishExistingLevel()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Polish level outside Play Mode.");
            if(GameObject.Find(RefinementGroup)!=null||GameObject.Find(LinearGroup)!=null)throw new InvalidOperationException("The refined scene has authored tree variations; baseline polish would reset them.");
            PrepareSummerAtlas();
            var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Hill Rock Mountain Terrain/Prefab/tree_02.prefab");
            var sourceMesh=source.GetComponentInChildren<MeshFilter>().sharedMesh;
            var bark=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/PineBark.mat");
            var leaves=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/PineNeedles.mat");
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            var trees=GameObject.Find("Forest - clustered trees");
            foreach(Transform tree in trees.transform)
            {
                if(!tree.name.StartsWith("pine tree"))continue;
                Vector3 offset=tree.position-path.points[path.NearestIndex(tree.position)];offset.y=0;
                if(offset.magnitude>35f)continue;
                var filter=tree.GetComponentInChildren<MeshFilter>();filter.sharedMesh=sourceMesh;
                var renderer=filter.GetComponent<MeshRenderer>();renderer.sharedMaterials=new[]{bark,leaves};
                PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            NormalizeScenery();
            RefreshRoadAppearance();
            RecordScenePrefabOverrides();
            DynamicGI.UpdateEnvironment();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());AssetDatabase.SaveAssets();
        }

        public static void RecordScenePrefabOverrides()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Record scene overrides outside Play Mode.");
            foreach(var component in UnityEngine.Object.FindObjectsByType<Component>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(component!=null&&PrefabUtility.IsPartOfPrefabInstance(component))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            foreach(var go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if(PrefabUtility.IsPartOfPrefabInstance(go))PrefabUtility.RecordPrefabInstancePropertyModifications(go);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        public static void RefreshRoadAppearance()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Edit road assets outside Play Mode.");
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            foreach(var section in UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None))
            {
                var mesh=section.GetComponent<MeshFilter>().sharedMesh;
                var vertices=mesh.vertices;var colors=mesh.colors;
                for(int row=0;row<vertices.Length/49;row++)
                {
                    int index=path.NearestIndex(vertices[row*49+24]);
                    Vector3 tangent=path.points[Mathf.Min(index+1,path.points.Length-1)]-path.points[Mathf.Max(0,index-1)];
                    tangent.y=0;Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                    for(int col=0;col<49;col++)
                    {
                        int v=row*49+col;float lateral=Vector3.Dot(vertices[v]-path.points[index],right);
                        colors[v].b=Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.38f,2))*(1-colors[v].g);
                    }
                }
                mesh.colors=colors;EditorUtility.SetDirty(mesh);
            }
            AssetDatabase.SaveAssets();
        }

        private static void PrepareSummerAtlas()
        {
            var image=new Texture2D(2,2);image.LoadImage(File.ReadAllBytes("Assets/EmbersStorm -  Free Nature Pack/Texture/Texture.png"));
            var colors=image.GetPixels();
            for(int i=0;i<colors.Length;i++)
            {
                var c=colors[i];float max=Mathf.Max(c.r,c.g,c.b),min=Mathf.Min(c.r,c.g,c.b);
                if(min>0.52f&&max-min<0.28f)
                    colors[i]=new Color(0.26f,0.34f,0.19f,c.a)*Mathf.Lerp(0.85f,1.08f,max);
            }
            image.SetPixels(colors);image.Apply();string path=Root+"/Textures/SummerNatureAtlas.png";
            File.WriteAllBytes(path,image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);AssetDatabase.ImportAsset(path);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);importer.mipmapEnabled=true;importer.maxTextureSize=512;
            importer.anisoLevel=2;var android=importer.GetPlatformTextureSettings("Android");android.overridden=true;
            android.maxTextureSize=512;android.format=TextureImporterFormat.ASTC_6x6;importer.SetPlatformTextureSettings(android);importer.SaveAndReimport();
            var mat=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/NatureAtlas.mat");
            mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(path));EditorUtility.SetDirty(mat);
        }

        private static float Clearance(Vector3 p)
        {
            Vector3 start=route[0],end=route.Last();start.y=p.y;end.y=p.y;
            return Mathf.Min(Vector3.Distance(start,p),Vector3.Distance(end,p));
        }

        private static GameObject Place(string path,Vector3 p,float scale,Transform parent,int materialKind)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
            go.name=prefab.name+" "+(++serial).ToString("000");p.y=GroundHeight(p)-0.04f;
            go.transform.position=p;go.transform.rotation=Quaternion.Euler(0,Range(0,360),0);
            go.transform.localScale=Vector3.one*scale;
            foreach(var renderer in go.GetComponentsInChildren<Renderer>())
            {
                if(materialKind==0)renderer.sharedMaterials=renderer.sharedMaterials.Select(_=>natureMaterial).ToArray();
                else if(materialKind==2)renderer.sharedMaterials=renderer.sharedMaterials.Select(_=>rockMaterial).ToArray();
                else renderer.sharedMaterials=renderer.sharedMaterials.Select(m=>m.name.Contains("leaves")?leafMaterial:barkMaterial).ToArray();
            }
            GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            return go;
        }

        private static void AddCullLOD(GameObject go,float height)
        {
            var group=go.AddComponent<LODGroup>();group.SetLODs(new[]{new LOD(height,go.GetComponentsInChildren<Renderer>())});group.RecalculateBounds();
        }

        private static void BuildLighting()
        {
            var sun=new GameObject("Late afternoon sun");var light=sun.AddComponent<Light>();
            light.type=LightType.Directional;light.color=new Color(1f,0.91f,0.73f);light.intensity=1.65f;
            light.shadows=LightShadows.Soft;sun.transform.rotation=Quaternion.Euler(38,-32,0);
            var sky=new Material(Shader.Find("Skybox/Procedural")){name="Forest afternoon sky"};
            sky.SetColor("_SkyTint",new Color(0.48f,0.57f,0.65f));sky.SetColor("_GroundColor",new Color(0.26f,0.29f,0.22f));
            sky.SetFloat("_AtmosphereThickness",1.25f);AssetDatabase.CreateAsset(sky,Root+"/Materials/ForestSky.mat");
            RenderSettings.skybox=sky;RenderSettings.sun=light;RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(0.48f,0.55f,0.62f);RenderSettings.ambientEquatorColor=new Color(0.4f,0.43f,0.35f);
            RenderSettings.ambientGroundColor=new Color(0.22f,0.24f,0.17f);RenderSettings.fog=true;RenderSettings.fogMode=FogMode.Linear;
            RenderSettings.fogColor=new Color(0.62f,0.68f,0.66f);RenderSettings.fogStartDistance=100f;RenderSettings.fogEndDistance=260f;
        }

        private static void BuildVehicle()
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/CharacterController/Prefabs/Buggy_Vehicle.prefab");
            var vehicle=(GameObject)PrefabUtility.InstantiatePrefab(prefab);vehicle.name="Buggy Vehicle";
            Vector3 direction=route[8]-route[0];direction.y=0;vehicle.transform.rotation=Quaternion.LookRotation(direction,Vector3.up);
            vehicle.transform.position=route[4]+Vector3.up*0.13f;
            var seat=new GameObject("Cockpit Seat - future XR origin").transform;seat.SetParent(vehicle.transform,false);
            seat.localPosition=new Vector3(0f,1.35f,-0.42f);
            var cameraObject=new GameObject("Main Camera - cockpit only");cameraObject.tag="MainCamera";
            var camera=cameraObject.AddComponent<Camera>();camera.nearClipPlane=0.06f;camera.farClipPlane=350;camera.fieldOfView=75;
            cameraObject.AddComponent<AudioListener>();cameraObject.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing=false;
            var cockpit=cameraObject.AddComponent<VehicleCockpitCamera>();cockpit.seat=seat;cockpit.fieldOfView=75;
            camera.transform.SetPositionAndRotation(seat.position,seat.rotation);
        }

        private static void BuildWayfinding()
        {
            var root=new GameObject("Quiet trail markers").transform;
            Sign(root,route[7]+new Vector3(-4.6f,0,0),"ЛЕСНАЯ ДОЛИНА",false);
            Sign(root,route[route.Count-8]+new Vector3(4.5f,0,0),"Лесная поляна",true);
        }

        private static void Sign(Transform parent,Vector3 p,string label,bool finish)
        {
            p.y=GroundHeight(p);var post=new GameObject(label);post.transform.SetParent(parent);post.transform.position=p;
            var mesh=new Mesh{name="Trail sign post"};
            Vector3[] corners={new Vector3(-0.05f,0,-0.05f),new Vector3(0.05f,0,-0.05f),new Vector3(0.05f,1.7f,-0.05f),new Vector3(-0.05f,1.7f,-0.05f),new Vector3(-0.05f,0,0.05f),new Vector3(0.05f,0,0.05f),new Vector3(0.05f,1.7f,0.05f),new Vector3(-0.05f,1.7f,0.05f)};
            mesh.vertices=corners;mesh.triangles=new[]{0,2,1,0,3,2,4,5,6,4,6,7,0,4,7,0,7,3,1,2,6,1,6,5,3,7,6,3,6,2};mesh.RecalculateNormals();
            AssetDatabase.CreateAsset(mesh,Root+"/Meshes/Sign"+(finish?"End":"Start")+".asset");
            post.AddComponent<MeshFilter>().sharedMesh=mesh;post.AddComponent<MeshRenderer>().sharedMaterial=barkMaterial;
            var text=new GameObject("Trail name");text.transform.SetParent(post.transform,false);text.transform.localPosition=new Vector3(0,1.5f,-0.065f);
            text.transform.localRotation=Quaternion.Euler(0,180,0);var tm=text.AddComponent<TextMesh>();tm.text=label;tm.fontSize=40;tm.characterSize=0.035f;tm.anchor=TextAnchor.MiddleCenter;tm.color=new Color(0.86f,0.84f,0.65f);
        }

        private static float Range(float min,float max) => Mathf.Lerp(min,max,(float)random.NextDouble());
        private static string Pick(string[] values) => values[random.Next(values.Length)];
    }
}
