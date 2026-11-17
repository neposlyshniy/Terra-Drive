using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionForest
    {
        static System.Random random;
        static Terrain terrain;
        static MountainAlternateRoute[] branches;
        static Dictionary<Material,Material> materials;
        static readonly Dictionary<(int,int),List<Vector2>> occupied=new();
        static float[,] distanceGrid;
        static float Fast(Vector3 p){float x=Mathf.Clamp((p.x+500)/5,0,199.999f),z=Mathf.Clamp((p.z+500)/5,0,199.999f);int a=(int)x,b=(int)z;return Mathf.Lerp(Mathf.Lerp(distanceGrid[b,a],distanceGrid[b,a+1],x-a),Mathf.Lerp(distanceGrid[b+1,a],distanceGrid[b+1,a+1],x-a),z-b);}
        static float R(float a,float b)=>Mathf.Lerp(a,b,(float)random.NextDouble());
        static Material Local(Material original)
        {
            if(materials.TryGetValue(original,out var old))return old;
            var copy=new Material(original){name=original.name+" - Level02 instanced",enableInstancing=true};
            if(original.shader.name=="Standard"){copy.shader=Shader.Find("Universal Render Pipeline/Lit");copy.SetTexture("_BaseMap",original.mainTexture);if(original.HasProperty("_BumpMap"))copy.SetTexture("_BumpMap",original.GetTexture("_BumpMap"));if(original.name.ToLowerInvariant().Contains("leav")){copy.SetFloat("_AlphaClip",1);copy.SetFloat("_Cutoff",.4f);copy.SetFloat("_Cull",0);copy.EnableKeyword("_ALPHATEST_ON");copy.SetOverrideTag("RenderType","TransparentCutout");copy.renderQueue=2450;}}
            var result=CompletionRoads.Save(copy,"Vegetation/"+original.name+" instanced.mat");materials[original]=result;return result;
        }
        public static float DistanceToRoad(Vector3 p)
        {
            float best=G.Project(p).distance;
            if(branches!=null)foreach(var route in branches)for(int i=0;i<route.points.Length-2;i+=3)
            {
                var a=route.points[i];var b=route.points[Mathf.Min(i+3,route.points.Length-1)];var d=b-a;d.y=0;var q=p-a;q.y=0;float u=Mathf.Clamp01(Vector3.Dot(q,d)/Mathf.Max(.01f,d.sqrMagnitude));q-=d*u;best=Mathf.Min(best,q.magnitude);
            }
            return best;
        }
        static bool Space(Vector3 p,float separation)
        {
            var cell=(Mathf.FloorToInt(p.x/7),Mathf.FloorToInt(p.z/7));var xy=new Vector2(p.x,p.z);
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)if(occupied.TryGetValue((cell.Item1+x,cell.Item2+z),out var list))foreach(var v in list)if((v-xy).sqrMagnitude<separation*separation)return false;
            if(!occupied.ContainsKey(cell))occupied[cell]=new List<Vector2>();occupied[cell].Add(xy);return true;
        }
        public static string DensifyTrails()
        {
            var root=GameObject.Find("Conifer forest - instanced LOD groups").transform;
            if(root.Find("Dense trail-side stands")!=null)return "Trail-side stands already placed";
            random=new System.Random(79431);terrain=CompletionSurvey.Terrain;branches=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);G.Design();materials=new();occupied.Clear();
            distanceGrid=new float[201,201];for(int zz=0;zz<=200;zz++)for(int xx=0;xx<=200;xx++)distanceGrid[zz,xx]=DistanceToRoad(new Vector3(-500+xx*5,0,-500+zz*5));
            foreach(var lod in root.GetComponentsInChildren<LODGroup>()){var p=lod.transform.position;Space(p,0);}
            var group=CompletionRoads.Group("Dense trail-side stands",root);
            var species=new[]{"Pine","JapaneseCedar","JapaneseCypress"};int placed=0,firs=0;
            for(int attempt=0;attempt<18000&&placed<820;attempt++)
            {
                Vector3 p,forward;
                if(random.NextDouble()<.35){var path=branches[random.Next(branches.Length)];float s=R(20,path.Length-20);p=CompletionRoads.At(path,s);forward=CompletionRoads.Forward(path,s);}
                else{float s=R(10,CompletionSurvey.Route.Length-12);p=CompletionSurvey.Route.PointAt(s);forward=G.Forward(s);}
                p+=Vector3.Cross(Vector3.up,forward).normalized*(random.Next(2)==0?-1:1)*R(12,38);
                if(Fast(p)<10.5f||terrain.terrainData.GetSteepness((p.x+500)/1000,(p.z+500)/1000)>31||!Space(p,5))continue;
                p.y=terrain.SampleHeight(p);bool fir=firs<90&&random.NextDouble()<.13;
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(fir?"Assets/Hill Rock Mountain Terrain/Prefab/tree_02.prefab":"Assets/Polyeler/EssentialNaturePack/Prefabs/"+species[random.Next(species.Length)]+".prefab");
                Plant(prefab,p,group,fir?R(2.8f,3.8f):R(.85f,1.3f),true);placed++;if(fir)firs++;
            }
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(root.gameObject.scene);EditorSceneManager.SaveScene(root.gameObject.scene);
            System.IO.File.WriteAllText(CompletionSurvey.Review+"/dense-forest.txt",placed+" additional near-trail conifers, including "+firs+" tree_02 fir variants. All material conversions are local copies.");return placed+" additional trail-side conifers; firs "+firs;
        }
        public static string ReviewFarLods()
        {
            var root=GameObject.Find("Conifer forest - instanced LOD groups");int count=0;
            foreach(var group in root.GetComponentsInChildren<LODGroup>())
            {
                var lods=group.GetLODs();if(lods.Length<2)continue;lods[lods.Length-1].screenRelativeTransitionHeight=.018f;
                foreach(var r in lods[lods.Length-1].renderers)r.shadowCastingMode=ShadowCastingMode.Off;
                group.SetLODs(lods);count++;
            }
            EditorSceneManager.MarkSceneDirty(root.scene);EditorSceneManager.SaveScene(root.scene);return count+" low vertex far LODs retained; expensive one-LOD firs keep their shorter cull distance";
        }
        public static string ReviewSimplifyTrunks()
        {
            var root=GameObject.Find("Conifer forest - instanced LOD groups");int count=0;
            foreach(var lod in root.GetComponentsInChildren<LODGroup>())
            {
                var meshes=lod.GetComponentsInChildren<MeshCollider>();if(meshes.Length==0)continue;
                foreach(var mesh in meshes)Object.DestroyImmediate(mesh);
                if(!lod.GetComponentsInChildren<Collider>().Any())
                {var box=lod.GetComponentsInChildren<Renderer>().First().bounds;var capsule=lod.gameObject.AddComponent<CapsuleCollider>();capsule.radius=.28f/lod.transform.lossyScale.x;capsule.height=box.size.y*.55f/lod.transform.lossyScale.y;capsule.center=Vector3.up*capsule.height*.5f;}
                count++;
            }
            EditorSceneManager.MarkSceneDirty(root.scene);EditorSceneManager.SaveScene(root.scene);return count+" tree mesh colliders replaced with simple trunks";
        }
        public static string ReviewReplaceGeneratedForest()
        {
            var old=GameObject.Find("Conifer forest - instanced LOD groups");if(old!=null&&old.transform.parent.name==CompletionRoads.RootName)Object.DestroyImmediate(old);return Build();
        }
        public static string Build()
        {
            if(GameObject.Find("Conifer forest - instanced LOD groups")!=null)return "Forest already authored; manual changes retained";
            random=new System.Random(863572);terrain=CompletionSurvey.Terrain;branches=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);G.Design();materials=new();occupied.Clear();
            distanceGrid=new float[201,201];for(int zz=0;zz<=200;zz++)for(int xx=0;xx<=200;xx++)distanceGrid[zz,xx]=DistanceToRoad(new Vector3(-500+xx*5,0,-500+zz*5));
            var root=CompletionRoads.Group("Conifer forest - instanced LOD groups",GameObject.Find(CompletionRoads.RootName).transform);
            var near=CompletionRoads.Group("Mature pines - detailed near trails",root);var far=CompletionRoads.Group("Conifer stands - low polygon crowns",root);var young=CompletionRoads.Group("Young pines and understory",root);
            var detailed=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Pine.prefab");
            string[] low={"Assets/Polyeler/EssentialNaturePack/Prefabs/JapaneseCedar.prefab","Assets/Polyeler/EssentialNaturePack/Prefabs/JapaneseCypress.prefab","Assets/Polyeler/EssentialNaturePack/Prefabs/Pine.prefab"};
            string[] bushes={"Assets/Polyeler/EssentialNaturePack/Prefabs/JapaneseLaurel.prefab","Assets/Polyeler/EssentialNaturePack/Prefabs/JapaneseEurya.prefab"};
            int mature=0,saplings=0,shrubs=0;
            for(int attempt=0;attempt<30000&&mature<1550;attempt++)
            {
                var p=new Vector3(R(-460,460),0,R(-460,460));float y=terrain.SampleHeight(p),u=(p.x+500)/1000,v=(p.z+500)/1000,slope=terrain.terrainData.GetSteepness(u,v);
                if(slope>31||y>160)continue;float cluster=Mathf.PerlinNoise(p.x*.012f+90,p.z*.012f+73);if(random.NextDouble()>Mathf.Lerp(.12f,.95f,Mathf.InverseLerp(.28f,.67f,cluster)))continue;
                float distance=Fast(p);if(distance<9f)continue;var pr=G.Project(p);if(pr.station>245&&pr.station<440&&pr.distance<14)continue;
                if(!Space(p,R(6.5f,9.5f)))continue;p.y=y;
                bool detail=distance<48&&random.NextDouble()<.38;var prefab=detail?detailed:AssetDatabase.LoadAssetAtPath<GameObject>(low[random.Next(low.Length)]);
                Plant(prefab,p,detail?near:far,detail?R(1.0f,1.65f):R(.72f,1.3f),true);mature++;
            }
            for(int attempt=0;attempt<15000&&(saplings<320||shrubs<520);attempt++)
            {
                var p=new Vector3(R(-340,300),0,R(-330,310));float y=terrain.SampleHeight(p),slope=terrain.terrainData.GetSteepness((p.x+500)/1000,(p.z+500)/1000);if(slope>30||y>135)continue;
                float distance=Fast(p);if(distance<6.2f||distance>75||!Space(p,2.5f))continue;p.y=y;
                if(saplings<320&&random.NextDouble()<.45){Plant(detailed,p,young,R(.28f,.58f),false);saplings++;}
                else if(shrubs<520){Plant(AssetDatabase.LoadAssetAtPath<GameObject>(bushes[random.Next(bushes.Length)]),p,young,R(.7f,1.2f),false);shrubs++;}
            }
            // Road overlays need a more accurate terrain render mesh; height/collision data stay intact.
            terrain.heightmapPixelError=.5f;Grass();Boundaries(root);
            var result=new{mature,saplings,shrubs,treeSources=new[]{AssetDatabase.GetAssetPath(detailed),"JapaneseCedar / JapaneseCypress LOD"},grassDrawDistance=52,boundaryRoadClearance=55};
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(result,Newtonsoft.Json.Formatting.Indented);System.IO.File.WriteAllText(CompletionSurvey.Review+"/forest.json",json);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(root.gameObject.scene);EditorSceneManager.SaveScene(root.gameObject.scene);return json;
        }
        static void Plant(GameObject prefab,Vector3 position,Transform parent,float scale,bool collider)
        {
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab);go.transform.SetParent(parent,false);go.name=prefab.name+" - forest";go.isStatic=true;go.transform.SetPositionAndRotation(position,Quaternion.Euler(0,R(0,360),0));go.transform.localScale=new Vector3(scale*R(.9f,1.1f),scale*R(.94f,1.1f),scale*R(.9f,1.1f));
            var renderers=go.GetComponentsInChildren<MeshRenderer>(true);foreach(var r in renderers){r.sharedMaterials=r.sharedMaterials.Select(Local).ToArray();r.shadowCastingMode=ShadowCastingMode.On;r.receiveShadows=true;r.gameObject.isStatic=true;}
            float min=renderers.Min(r=>r.bounds.min.y);go.transform.position+=Vector3.up*(position.y-min-.04f);
            var lod=go.GetComponent<LODGroup>();
            if(lod!=null){var list=lod.GetLODs();if(list.Length>=2){list[0].screenRelativeTransitionHeight=.15f;list[list.Length-1].screenRelativeTransitionHeight=.018f;}else if(list.Length==1)list[0].screenRelativeTransitionHeight=.04f;lod.SetLODs(list);lod.fadeMode=LODFadeMode.None;lod.RecalculateBounds();}
            else{lod=go.AddComponent<LODGroup>();lod.SetLODs(new[]{new LOD(.04f,renderers)});lod.RecalculateBounds();}
            foreach(var mesh in go.GetComponentsInChildren<MeshCollider>(true))Object.DestroyImmediate(mesh);
            if(collider&&!go.GetComponentsInChildren<Collider>(true).Any())
            {var box=new Bounds(position,Vector3.zero);foreach(var r in renderers)box.Encapsulate(r.bounds);float height=box.size.y/scale;var c=go.AddComponent<CapsuleCollider>();c.radius=.2f;c.height=height*.55f;c.center=Vector3.up*(c.height*.5f);}
        }
        static void Grass()
        {
            var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Mugwort.prefab");
            var filter=source.GetComponentInChildren<MeshFilter>(true);var temp=new GameObject("Level02 grass clump",typeof(MeshFilter),typeof(MeshRenderer));temp.GetComponent<MeshFilter>().sharedMesh=filter.sharedMesh;temp.GetComponent<MeshRenderer>().sharedMaterials=filter.GetComponent<Renderer>().sharedMaterials.Select(Local).ToArray();
            string path=CompletionSurvey.Folder+"/Vegetation/Instanced grass.prefab";var prefab=PrefabUtility.SaveAsPrefabAsset(temp,path);Object.DestroyImmediate(temp);
            var td=terrain.terrainData;td.SetDetailResolution(512,16);var proto=new DetailPrototype{prototype=prefab,usePrototypeMesh=true,renderMode=DetailRenderMode.VertexLit,useInstancing=true,minWidth=.65f,maxWidth=1.1f,minHeight=.65f,maxHeight=1.25f,noiseSpread=.22f,healthyColor=Color.white,dryColor=new Color(.8f,.82f,.68f)};
            td.detailPrototypes=new[]{proto};int n=td.detailResolution;var map=new int[n,n];int density=0;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                var p=new Vector3(-500+(x+.5f)*1000/n,0,-500+(z+.5f)*1000/n);float slope=td.GetSteepness((p.x+500)/1000,(p.z+500)/1000);if(slope>27||terrain.SampleHeight(p)>145)continue;
                float distance=Fast(p);if(distance<5.1f||distance>85)continue;
                float noise=Mathf.PerlinNoise(p.x*.09f+78,p.z*.09f+43);if(noise<.47)continue;map[z,x]=noise>.65?2:1;density+=map[z,x];
            }
            td.SetDetailLayer(0,0,0,map);terrain.detailObjectDistance=52;terrain.detailObjectDensity=.8f;EditorUtility.SetDirty(td);System.IO.File.WriteAllText(CompletionSurvey.Review+"/grass.txt",density+" instanced clumps before density factor; draw distance 52 m");
        }
        static void Boundaries(Transform parent)
        {
            var root=CompletionRoads.Group("Safety perimeter - 55m beyond every route",parent);
            const float step=10;float[,] d=new float[101,101];for(int z=0;z<=100;z++)for(int x=0;x<=100;x++)d[z,x]=Fast(new Vector3(-500+x*step,0,-500+z*step))-55;
            int count=0;
            for(int z=0;z<100;z++)for(int x=0;x<100;x++)
            {
                var corners=new[]{new Vector3(-500+x*step,0,-500+z*step),new Vector3(-500+(x+1)*step,0,-500+z*step),new Vector3(-500+(x+1)*step,0,-500+(z+1)*step),new Vector3(-500+x*step,0,-500+(z+1)*step)};var values=new[]{d[z,x],d[z,x+1],d[z+1,x+1],d[z+1,x]};var cross=new List<Vector3>();
                for(int i=0;i<4;i++){int j=(i+1)%4;if((values[i]<0)==(values[j]<0))continue;cross.Add(Vector3.Lerp(corners[i],corners[j],values[i]/(values[i]-values[j])));}
                for(int i=0;i+1<cross.Count;i+=2)
                {
                    var a=cross[i];var b=cross[i+1];var p=(a+b)*.5f;p.y=terrain.transform.position.y+terrain.terrainData.size.y*.5f;var go=CompletionRoads.Group("Unrendered outer safety "+count++,root).gameObject;go.transform.SetPositionAndRotation(p,Quaternion.LookRotation(b-a));var c=go.AddComponent<BoxCollider>();c.size=new Vector3(2,terrain.terrainData.size.y+40,Vector3.Distance(a,b)+1.2f);
                }
            }
            System.IO.File.WriteAllText(CompletionSurvey.Review+"/boundaries.txt",count+" static outer safety segments at 55 m from the union of all roads");
        }
    }
}
