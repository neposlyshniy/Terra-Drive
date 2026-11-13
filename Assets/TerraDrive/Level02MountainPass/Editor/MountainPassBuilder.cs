using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using TerraDrive.Environment;
using TerraDrive.Game;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Authors only Level02 assets. Existing simulator components are connected separately.</summary>
    public static class MountainPassBuilder
    {
        public const string Folder = "Assets/TerraDrive/Level02MountainPass";
        public const string ScenePath = "Assets/Scenes/Level02_MountainPass.unity";
        static Transform foundation;
        static Terrain terrain;
        static ForestRoute route;
        static RoadSurfaceSystem surfaces;
        static Material roadMaterial;
        static GameObject Child(string name, Transform parent)
        { var go = new GameObject(name); go.transform.SetParent(parent,false); return go; }
        static void Asset(UnityEngine.Object obj,string path) => AssetDatabase.CreateAsset(obj,Folder+"/"+path);

        [MenuItem("Terra Drive/Level02/Create mountain foundation (empty scene only)")]
        public static void Build()
        {
            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.isLoaded || EditorApplication.isPlaying) throw new InvalidOperationException("Open Level02 outside Play Mode.");
            if (scene.GetRootGameObjects().Any(o=>o.name=="Mountain Pass - authored foundation"))
                throw new InvalidOperationException("Foundation already exists. Existing map and manual edits were preserved.");
            SceneManager.SetActiveScene(scene);
            foreach(var name in new[]{"Terrain","Meshes","Materials","Textures"}) Directory.CreateDirectory(Folder+"/"+name);
            AssetDatabase.Refresh(); G.Design();
            foundation = new GameObject("Mountain Pass - authored foundation").transform;
            route = Child("Route - 1200 m plus 45 m runout",foundation).AddComponent<ForestRoute>();
            route.points = (Vector3[])G.Points.Clone(); route.distances=(float[])G.Distances.Clone();
            route.halfWidths=G.Distances.Select(G.HalfWidth).ToArray();
            route.leftLimits=route.halfWidths.Select(x=>x+3.5f).ToArray(); route.rightLimits=(float[])route.leftLimits.Clone();
            route.designMaxGrade=18;route.inspectionStations=new float[]{0,150,250,320,360,430,500,620,750,830,900,1015,1100,1200,1245};
            surfaces=Child("SurfaceSystem",foundation).AddComponent<RoadSurfaceSystem>();
            BuildTerrain(); BuildSurfaces(); BuildRoad(); BuildRiver(); BuildMarkers(); EnsureStationBoards();MountainPassObstacles.Build(foundation,terrain);
            surfaces.CollectPatches(); AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        }

        static void BuildTerrain()
        {
            const int n=1025; const float cell=1000f/(n-1);
            var nearest=new float[n,n]; var station=new float[n,n];var lateral=new float[n,n];var weightedHeight=new float[n,n];var weights=new float[n,n];var weightedX=new float[n,n];var weightedZ=new float[n,n];
            for(int z=0;z<n;z++) for(int x=0;x<n;x++) nearest[z,x]=10000;
            // Rasterize a narrow corridor around the planned route, rather than searching every
            // terrain sample against all route segments. This also keeps nearby switchbacks distinct.
            for(int i=0;i<G.Points.Length-1;i+=4)
            {
                int j=Mathf.Min(i+4,G.Points.Length-1);var a=G.Points[i];var b=G.Points[j];var d=b-a;d.y=0;
                int x0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)+500-100)/cell));
                int x1=Mathf.Min(n-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)+500+100)/cell));
                int z0=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.z,b.z)+500-100)/cell));
                int z1=Mathf.Min(n-1,Mathf.CeilToInt((Mathf.Max(a.z,b.z)+500+100)/cell));
                for(int z=z0;z<=z1;z++) for(int x=x0;x<=x1;x++)
                {
                    var p=new Vector3(x*cell-500,0,z*cell-500);var v=p-a;v.y=0;
                    float t=Mathf.Clamp01(Vector3.Dot(v,d)/d.sqrMagnitude);var off=p-Vector3.Lerp(a,b,t);off.y=0;
                    float weight=Mathf.Exp(-off.sqrMagnitude/1800f);weights[z,x]+=weight;weightedHeight[z,x]+=weight*Mathf.Lerp(a.y,b.y,t);weightedX[z,x]+=weight*Mathf.Lerp(a.x,b.x,t);weightedZ[z,x]+=weight*Mathf.Lerp(a.z,b.z,t);
                    if(off.sqrMagnitude>=nearest[z,x])continue;
                    nearest[z,x]=off.sqrMagnitude;station[z,x]=Mathf.Lerp(i*G.Step,j*G.Step,t);
                    lateral[z,x]=Vector3.Dot(off,Vector3.Cross(Vector3.up,d.normalized));
                }
            }
            var heights=new float[n,n];
            for(int z=0;z<n;z++) for(int x=0;x<n;x++)
            {
                float h=G.TerrainHeight(x*cell-500,z*cell-500),s=station[z,x],distance=Mathf.Sqrt(nearest[z,x]);
                float bench=G.HalfWidth(s)+2.4f;
                float road=G.At(s).y+G.Profile(s,Mathf.Clamp(lateral[z,x],-bench,bench))-.38f;
                float blendedRoad=weights[z,x]>.0001f?weightedHeight[z,x]/weights[z,x]:road;
                float w=Mathf.Max(.0001f,weights[z,x]);
                var off=new Vector2(x*cell-500-weightedX[z,x]/w,z*cell-500-weightedZ[z,x]/w);
                var uphill=new Vector2(.7f+.2f*Mathf.Sin((x*cell+z*cell)*.004f),-.5f).normalized;
                float sideSlope=Vector2.Dot(off,uphill)*.40f;
                float nearHill=blendedRoad+sideSlope+2.4f*Mathf.Sin(x*cell*.021f+z*cell*.029f);
                h=Mathf.Lerp(nearHill,h,G.Smooth(32,105,distance));
                var river=G.At(G.Ford);var delta=new Vector3(x*cell-500-river.x,0,z*cell-500-river.z);
                float streamAlong=Mathf.Abs(Vector3.Dot(delta,G.Right(G.Ford))),streamAcross=Mathf.Abs(Vector3.Dot(delta,G.Forward(G.Ford)));
                float channel=(1-G.Smooth(5.6f,18,streamAcross))*(1-G.Smooth(42,62,streamAlong));
                h=Mathf.Lerp(h,river.y-.22f+.035f*Mathf.Sin(Vector3.Dot(delta,G.Right(G.Ford))*.19f),channel);
                float blend=1-G.Smooth(bench,10.5f,distance);
                h=Mathf.Lerp(h,road,blend);heights[z,x]=h/280f;
            }
            var data=AssetDatabase.LoadAssetAtPath<TerrainData>(Folder+"/Terrain/MountainPass.asset");bool fresh=data==null;
            if(fresh)data=new TerrainData {name="Mountain Pass Terrain",heightmapResolution=n,size=G.TerrainSize,alphamapResolution=512,baseMapResolution=512};
            data.SetHeights(0,0,heights);
            string source="Assets/TerraDrive/ForestValley/Linear/Terrain/";
            data.terrainLayers=new[]{"DryEarth","Rock","Grass","ForestLitter"}.Select(name=>
            {
                var existing=AssetDatabase.LoadAssetAtPath<TerrainLayer>(Folder+"/Terrain/"+name+".terrainlayer");if(existing!=null)return existing;
                var layer=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<TerrainLayer>(source+name+".terrainlayer"));
                layer.name="Mountain "+name;layer.tileSize=new Vector2(name=="Rock"?9:6,name=="Rock"?9:6);
                Asset(layer,"Terrain/"+name+".terrainlayer");return layer;
            }).ToArray();
            var alpha=new float[512,512,4];
            for(int z=0;z<512;z++)for(int x=0;x<512;x++)
            {
                float u=x/511f,v=z/511f,slope=data.GetSteepness(u,v),height=data.GetInterpolatedHeight(u,v);
                float rock=Mathf.Clamp01((slope-15)/30f+.28f*G.Smooth(100,190,height));
                float grass=(1-rock)*.34f*(1-G.Smooth(125,210,height));
                alpha[z,x,0]=(1-rock-grass)*.78f;alpha[z,x,1]=rock;alpha[z,x,2]=grass;alpha[z,x,3]=(1-rock-grass)*.22f;
            }
            data.SetAlphamaps(0,0,alpha); if(fresh)Asset(data,"Terrain/MountainPass.asset");else EditorUtility.SetDirty(data);
            var existingTerrain=foundation.GetComponentInChildren<Terrain>();
            var go=existingTerrain!=null?existingTerrain.gameObject:Terrain.CreateTerrainGameObject(data);go.name="Terrain - 1000 x 1000 m";go.transform.SetParent(foundation,false);go.transform.position=G.TerrainOrigin;
            terrain=go.GetComponent<Terrain>();terrain.heightmapPixelError=2;terrain.basemapDistance=500;terrain.drawInstanced=true;terrain.treeDistance=0;terrain.detailObjectDistance=0;
            terrain.materialTemplate=AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Linear/Materials/Forest Terrain.mat");
            if(terrain.materialTemplate==null){var m=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Mountain Terrain.mat");if(m==null){m=new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));Asset(m,"Materials/Mountain Terrain.mat");}terrain.materialTemplate=m;}
        }

        public static void RegradeTerrain()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath)throw new InvalidOperationException("Open Level02 outside Play Mode.");
            foundation=SceneManager.GetActiveScene().GetRootGameObjects().Single(x=>x.name=="Mountain Pass - authored foundation").transform;G.Design();BuildTerrain();
            var sky=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Mountain Sky.mat");
            if(sky==null){sky=new Material(Shader.Find("Skybox/Procedural"));sky.SetFloat("_AtmosphereThickness",.75f);sky.SetFloat("_Exposure",1.1f);sky.SetColor("_SkyTint",new Color(.49f,.57f,.65f));Asset(sky,"Materials/Mountain Sky.mat");}
            RenderSettings.skybox=sky;RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Trilight;RenderSettings.ambientSkyColor=new Color(.5f,.57f,.64f);RenderSettings.ambientEquatorColor=new Color(.38f,.41f,.43f);RenderSettings.ambientGroundColor=new Color(.25f,.24f,.22f);RenderSettings.fog=false;
            var light=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Light>()).First(x=>x.type==LightType.Directional);light.transform.rotation=Quaternion.Euler(49,-36,0);light.intensity=1.8f;light.color=new Color(1,.94f,.85f);RenderSettings.sun=light;
            DynamicGI.UpdateEnvironment();AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }

        static void Patch(string name,float s,RoadCover cover,Vector2 radii,float intensity)
        {
            var p=Child(name,surfaces.transform).AddComponent<RoadSurfacePatch>();
            p.transform.SetPositionAndRotation(G.At(s),Quaternion.LookRotation(G.Forward(s)));
            p.cover=cover;p.radii=radii;p.feather=.55f;p.intensity=intensity;p.seed=Mathf.RoundToInt(s);
        }
        static void BuildSurfaces()
        {
            Patch("Loose climbing soil - 150 m",150,RoadCover.LooseDirt,new Vector2(3.5f,14),.60f);
            Patch("Loose switchback shoulder - 350 m",350,RoadCover.LooseDirt,new Vector2(4,12),.55f);
            Patch("Wet descent hollow - 735 m",735,RoadCover.WetDirt,new Vector2(3.7f,11),.65f);
            Patch("Ford approach - 805 m",805,RoadCover.WetDirt,new Vector2(4.3f,14),.85f);
            Patch("Ford exit - small muddy bank 855 m",855,RoadCover.Mud,new Vector2(3.1f,8),.52f);
            Patch("Wet ford stones - 830 m",830,RoadCover.WetDirt,new Vector2(4.8f,13),.9f);
            surfaces.CollectPatches();
            var map=new Texture2D(1024,1024,TextureFormat.RGB24,false,true){name="Mountain surface coverage",wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color[1024*1024];
            for(int z=0;z<1024;z++)for(int x=0;x<1024;x++)
            {var s=surfaces.At(new Vector3(-500+x*1000f/1023,0,-500+z*1000f/1023),false);pixels[z*1024+x]=new Color(s.loose,s.wet,s.mud);}
            map.SetPixels(pixels);map.Apply();Asset(map,"Textures/Surface Coverage.asset");
            roadMaterial=new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Surfaces/Forest Covered Road.mat"));
            roadMaterial.name="Mountain dirt and stone";roadMaterial.SetTexture("_CoverageMap",map);roadMaterial.SetVector("_CoverageRect",new Vector4(-500,-500,.001f,.001f));
            Asset(roadMaterial,"Materials/Mountain Road.mat");
        }
        static void BuildRoad()
        {
            var parent=Child("Road - continuous collidable ribbon",foundation).transform;
            const int across=17, rows=61;
            for(int first=0;first<G.Points.Length-1;first+=rows-1)
            {
                int count=Mathf.Min(rows,G.Points.Length-first);var vertices=new Vector3[count*across];var normals=new Vector3[vertices.Length];var colors=new Color[vertices.Length];var uv=new Vector2[vertices.Length];
                for(int row=0;row<count;row++)for(int col=0;col<across;col++)
                {
                    float s=(first+row)*G.Step,t=col/(float)(across-1)*2-1,half=G.HalfWidth(s),x=t*(half+.8f);int index=row*across+col;
                    vertices[index]=RoadVertex(s,x);normals[index]=RoadNormal(s,x);uv[index]=new Vector2(col/(float)(across-1),s*.25f);
                    float gravel=s>500&&s<860?.92f:s>180?.56f:.23f;
                    colors[index]=new Color(gravel,G.Smooth(.82f,1,Mathf.Abs(t)),0,1);
                }
                var triangles=new int[(count-1)*(across-1)*6];int k=0;
                for(int r=0;r<count-1;r++)for(int c=0;c<across-1;c++)
                {int a=r*across+c,b=a+across;triangles[k++]=a;triangles[k++]=b;triangles[k++]=a+1;triangles[k++]=a+1;triangles[k++]=b;triangles[k++]=b+1;}
                var mesh=new Mesh {name="Mountain road "+first,vertices=vertices,normals=normals,uv=uv,colors=colors,triangles=triangles};mesh.RecalculateBounds();Asset(mesh,"Meshes/Road_"+first.ToString("D4")+".asset");
                var go=Child($"Road {first*G.Step:0000.0}-{(first+count-1)*G.Step:0000.0} m",parent);
                go.isStatic=true;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=roadMaterial;go.AddComponent<MeshCollider>().sharedMesh=mesh;
                var section=go.AddComponent<RoadSurfaceSection>();section.startDistance=first*G.Step;section.endDistance=(first+count-1)*G.Step;section.surface=first*G.Step>500&&first*G.Step<860?GroundSurfaceKind.Rock:GroundSurfaceKind.Gravel;
            }
        }
        static void BuildRiver()
        {
            var previous=surfaces.GetComponentInChildren<RoadPuddle>();var go=previous!=null?previous.gameObject:Child("RiverCrossing - stone ford 830 m",surfaces.transform);go.name="RiverCrossing - stone ford 830 m";
            var water=previous!=null?previous:go.AddComponent<RoadPuddle>();water.surveyRadii=new Vector2(7.2f,45);water.desiredDepth=.055f;
            var centre=G.At(G.Ford)+Vector3.up*.055f;go.transform.SetPositionAndRotation(centre,Quaternion.LookRotation(G.Right(G.Ford)));
            const int cols=25,rows=181;var depths=new float[cols*rows];var verts=new Vector3[depths.Length];var uv=new Vector2[depths.Length];var colors=new Color[depths.Length];
            for(int z=0;z<rows;z++)for(int x=0;x<cols;x++)
            {
                int i=z*cols+x;var p=new Vector3((x/(float)(cols-1)*2-1)*water.surveyRadii.x,0,(z/(float)(rows-1)*2-1)*water.surveyRadii.y);verts[i]=p;uv[i]=new Vector2(p.x*.25f,p.z*.25f);
                var world=go.transform.TransformPoint(p);var proj=G.Project(world);float bed=terrain.SampleHeight(world);
                if(proj.distance<G.HalfWidth(proj.station)+.8f)bed=Mathf.Max(bed,G.Surface(proj.station,proj.lateral).y);
                float ellipse=Mathf.Pow(p.x/7.2f,2)+Mathf.Pow(p.z/45,2);
                depths[i]=ellipse>1?-1:centre.y-bed;colors[i]=new Color(1,1,1,Mathf.Clamp01(depths[i]/.06f));
            }
            var tris=new List<int>();
            for(int z=0;z<rows-1;z++)for(int x=0;x<cols-1;x++)
            {int a=z*cols+x,b=a+cols;if(depths[a]>.003f&&depths[b]>.003f&&depths[a+1]>.003f){tris.Add(a);tris.Add(b);tris.Add(a+1);}if(depths[a+1]>.003f&&depths[b]>.003f&&depths[b+1]>.003f){tris.Add(a+1);tris.Add(b);tris.Add(b+1);}}
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(Folder+"/Meshes/River Water.asset");bool fresh=mesh==null;if(fresh)mesh=new Mesh{name="Shallow mountain stream"};else mesh.Clear();mesh.vertices=verts;mesh.uv=uv;mesh.colors=colors;mesh.triangles=tris.ToArray();mesh.RecalculateNormals();mesh.RecalculateBounds();if(fresh)Asset(mesh,"Meshes/River Water.asset");else EditorUtility.SetDirty(mesh);
            go.GetComponent<MeshFilter>().sharedMesh=mesh;var material=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Shallow River.mat");if(material==null){material=new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Surfaces/Puddle Water.mat"));Asset(material,"Materials/Shallow River.mat");}go.GetComponent<MeshRenderer>().sharedMaterial=material;
            water.SetBakedDepths(cols,rows,water.surveyRadii,depths);surfaces.CollectPatches();
        }
        static Vector3 RoadVertex(float s,float x){var p=G.Surface(s,x);p.y-=.44f*G.Smooth(G.HalfWidth(s),G.HalfWidth(s)+.8f,Mathf.Abs(x));return p;}
        static Vector3 RoadNormal(float s,float x)=>Vector3.Cross(RoadVertex(Mathf.Min(G.Length,s+.08f),x)-RoadVertex(Mathf.Max(0,s-.08f),x),RoadVertex(s,x+.04f)-RoadVertex(s,x-.04f)).normalized;
        public static void RefreshRoadAndFord()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath)throw new InvalidOperationException("Open Level02 outside Play Mode.");
            foundation=SceneManager.GetActiveScene().GetRootGameObjects().Single(x=>x.name=="Mountain Pass - authored foundation").transform;surfaces=foundation.GetComponentInChildren<RoadSurfaceSystem>();terrain=foundation.GetComponentInChildren<Terrain>();G.Design();
            foreach(var section in foundation.Find("Road - continuous collidable ribbon").GetComponentsInChildren<RoadSurfaceSection>())
            {
                var mesh=section.GetComponent<MeshFilter>().sharedMesh;var vertices=mesh.vertices;var normals=mesh.normals;
                var colors=mesh.colors;for(int i=0;i<vertices.Length;i++){float s=section.startDistance+(i/17)*G.Step,t=(i%17/16f*2-1),x=t*(G.HalfWidth(s)+.8f);vertices[i]=RoadVertex(s,x);normals[i]=RoadNormal(s,x);colors[i]=new Color(s>500&&s<860?.92f:s>180?.56f:.23f,G.Smooth(.82f,1,Mathf.Abs(t)),0,1);}
                mesh.vertices=vertices;mesh.normals=normals;mesh.colors=colors;mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);var collider=section.GetComponent<MeshCollider>();collider.sharedMesh=null;collider.sharedMesh=mesh;
            }
            BuildRiver();
            AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }
        static void BuildMarkers()
        {
            var parent=Child("RouteMarkers - editable station posts",foundation).transform;
            var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Mountain route post"};m.color=new Color(.42f,.25f,.11f);Asset(m,"Materials/Route Post.mat");
            foreach(float s in new float[]{0,90,250,320,360,430,500,620,750,805,830,850,900,1015,1100,1200,1242})
            foreach(int side in new[]{-1,1})
            {
                var p=G.Surface(s,side*(G.HalfWidth(s)+1.25f));var post=GameObject.CreatePrimitive(PrimitiveType.Cube);post.name=$"{s:0000} m - {(side<0?"left":"right")}";post.transform.SetParent(parent,false);post.transform.position=p+Vector3.up*.5f;post.transform.rotation=Quaternion.LookRotation(G.Forward(s));post.transform.localScale=new Vector3(.11f,1,.11f);post.GetComponent<Renderer>().sharedMaterial=m;
            }
            Child("StartArea - station 0000",foundation).transform.SetPositionAndRotation(G.At(0),Quaternion.LookRotation(G.Forward(0)));
            Child("FinishArea - line 1200 - runout to 1245",foundation).transform.SetPositionAndRotation(G.At(1200),Quaternion.LookRotation(G.Forward(1200)));
        }
        public static void EnsureStationBoards()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath)throw new InvalidOperationException("Open Level02 outside Play Mode.");
            foundation=SceneManager.GetActiveScene().GetRootGameObjects().Single(x=>x.name=="Mountain Pass - authored foundation").transform;terrain=foundation.GetComponentInChildren<Terrain>();G.Design();
            var markers=foundation.Find("RouteMarkers - editable station posts");
            foreach(Transform post in markers)if(post.name.Contains(" m - ")){var p=post.position;p.y=terrain.SampleHeight(p)+.5f;post.position=p;}
            if(markers.Find("Simple start and finish boards")!=null)return;
            var parent=Child("Simple start and finish boards",markers).transform;
            var material=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Route Post.mat");
            var theme=AssetDatabase.LoadAssetAtPath<MenuTheme>("Assets/TerraDrive/Game/Content/Offroad Menu Theme.asset");
            foreach(float s in new float[]{0,1200})
            {
                var marker=Child(s==0?"Start 0000 m":"Finish line 1200 m",parent).transform;var p=G.At(s)+G.Right(s)*(G.HalfWidth(s)+1.9f);p.y=terrain.SampleHeight(p);marker.SetPositionAndRotation(p,Quaternion.LookRotation(G.Forward(s)));
                var pole=GameObject.CreatePrimitive(PrimitiveType.Cube);pole.name="Marker post";pole.transform.SetParent(marker,false);pole.transform.localPosition=new Vector3(0,.7f,0);pole.transform.localScale=new Vector3(.10f,1.4f,.10f);pole.GetComponent<Renderer>().sharedMaterial=material;
                var board=GameObject.CreatePrimitive(PrimitiveType.Cube);board.name="Small route marker board";board.transform.SetParent(marker,false);board.transform.localPosition=new Vector3(0,1.23f,0);board.transform.localScale=new Vector3(1.4f,.48f,.065f);board.GetComponent<Renderer>().sharedMaterial=material;
                var label=Child("Painted route inscription",marker);label.transform.localPosition=new Vector3(0,1.23f,-.036f);var text=label.AddComponent<TextMesh>();text.text=s==0?"СТАРТ":"ФИНИШ";text.font=theme.bodyFont;text.fontSize=96;text.characterSize=.12f;text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;text.fontStyle=FontStyle.Bold;text.color=new Color(.95f,.89f,.72f);
                label.GetComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/ForestValley/Finish/Painted trail lettering.mat");label.AddComponent<ForestTrailLettering>();text.font.RequestCharactersInTexture(text.text,96,FontStyle.Bold);var size=label.GetComponent<MeshRenderer>().localBounds.size;if(size.x>.001f&&size.y>.001f)label.transform.localScale=Vector3.one*Mathf.Min(1.15f/size.x,.28f/size.y);
            }
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }

        /// <summary>Explicit revision of the generated Level02 geometry; keeps simulator objects,
        /// asset identities and all references to the route/surface provider intact.</summary>
        public static string RebuildRevision2()
        {
            var scene=SceneManager.GetActiveScene();if(EditorApplication.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open Level02 outside Play Mode.");
            foundation=scene.GetRootGameObjects().Single(x=>x.name=="Mountain Pass - authored foundation").transform;
            route=foundation.GetComponentInChildren<ForestRoute>();surfaces=foundation.GetComponentInChildren<RoadSurfaceSystem>();
            var group=scene.GetRootGameObjects().Single(x=>x.name=="ExistingVehicleSystems").transform;
            var protectedComponents=group.GetComponentsInChildren<Component>(true).Where(c=>c!=null&&!(c is Transform)&&!(c is BoxCollider&&c.GetComponent<RouteFinish>()!=null)).Concat(surfaces.GetComponentsInChildren<WheelSurfaceResponse>(true)).ToArray();
            var snapshot=protectedComponents.ToDictionary(c=>c.GetInstanceID(),c=>EditorJsonUtility.ToJson(c));
            var localPoses=group.GetComponentsInChildren<Transform>(true).Where(t=>t!=group&&t.parent!=group&&t.GetComponent<RouteFinish>()==null).ToDictionary(t=>t,t=>(t.localPosition,t.localRotation,t.localScale));
            var car=group.GetComponentInChildren<MotionCore.Vehicle.Controllers.BasicCarController>();
            var oldPosition=car.transform.position;var oldRotation=car.transform.rotation;
            G.Design();var rotation=Quaternion.LookRotation(G.Forward(5))*Quaternion.Inverse(oldRotation);var spawn=G.Surface(5,0)+Vector3.up*.543f;
            foreach(Transform child in group){var p=spawn+rotation*(child.position-oldPosition);var q=rotation*child.rotation;child.SetPositionAndRotation(p,q);}
            route.points=(Vector3[])G.Points.Clone();route.distances=(float[])G.Distances.Clone();route.halfWidths=G.Distances.Select(G.HalfWidth).ToArray();route.leftLimits=route.halfWidths.Select(v=>v+3.5f).ToArray();route.rightLimits=(float[])route.leftLimits.Clone();route.inspectionStations=new float[]{0,90,250,320,360,430,500,620,750,830,900,1015,1100,1200,1245};
            BuildTerrain();RefreshRoadAndFord();
            var old=foundation.Find("TemporaryObstacles - four embedded rocks");if(old!=null)UnityEngine.Object.DestroyImmediate(old.gameObject);
            foreach(var patch in surfaces.GetComponentsInChildren<RoadSurfacePatch>(true))UnityEngine.Object.DestroyImmediate(patch.gameObject);
            Patch("Loose climbing soil - 150 m",150,RoadCover.LooseDirt,new Vector2(3.5f,14),.60f);
            Patch("Loose switchback shoulder - 350 m",350,RoadCover.LooseDirt,new Vector2(4,12),.55f);
            Patch("Wet descent hollow - 735 m",735,RoadCover.WetDirt,new Vector2(3.7f,11),.65f);
            Patch("Ford approach - 805 m",805,RoadCover.WetDirt,new Vector2(4.3f,14),.85f);
            Patch("Ford exit - small muddy bank 855 m",855,RoadCover.Mud,new Vector2(3.1f,8),.52f);
            Patch("Wet ford stones - 830 m",830,RoadCover.WetDirt,new Vector2(4.8f,13),.9f);
            surfaces.CollectPatches();var map=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"/Textures/Surface Coverage.asset");var pixels=new Color[map.width*map.height];
            for(int z=0;z<map.height;z++)for(int x=0;x<map.width;x++){var sample=surfaces.At(new Vector3(-500+x*1000f/(map.width-1),0,-500+z*1000f/(map.height-1)),false);pixels[z*map.width+x]=new Color(sample.loose,sample.wet,sample.mud);}map.SetPixels(pixels);map.Apply();EditorUtility.SetDirty(map);
            foreach(var name in new[]{"RouteMarkers - editable station posts","StartArea - station 0000","FinishArea - line 1200 - runout to 1245"}){var child=foundation.Find(name);if(child!=null)UnityEngine.Object.DestroyImmediate(child.gameObject);}
            BuildMarkers();EnsureStationBoards();MountainPassObstacles.Build(foundation,terrain);
            var finish=group.GetComponentInChildren<RouteFinish>();finish.transform.SetPositionAndRotation(G.Surface(1200,0)+Vector3.up*1.5f,Quaternion.LookRotation(G.Forward(1200)));finish.GetComponent<BoxCollider>().size=new Vector3(2*G.HalfWidth(1200)+2,5,2);
            var changed=protectedComponents.Where(c=>snapshot[c.GetInstanceID()]!=EditorJsonUtility.ToJson(c)).Select(c=>c.name+":"+c.GetType().Name).ToList();
            foreach(var pair in localPoses)if(pair.Key.localPosition!=pair.Value.Item1||pair.Key.localRotation!=pair.Value.Item2||pair.Key.localScale!=pair.Value.Item3)changed.Add(pair.Key.name+":relative transform");
            Directory.CreateDirectory("Library/MountainPassRevision2");File.WriteAllText("Library/MountainPassRevision2/simulator-audit.txt",$"Protected simulator components: {protectedComponents.Length}\nProtected child local poses: {localPoses.Count}\nDifferences: {changed.Count}\n"+string.Join("\n",changed));
            if(changed.Count>0)throw new InvalidOperationException("Simulator configuration changed during map authoring: "+string.Join(", ",changed));
            surfaces.CollectPatches();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            return "Rebuilt only Level02 geometry. Simulator references, route and surface objects preserved.";
        }

        [MenuItem("Terra Drive/Level02/Rebuild authored route (replaces local geometry)")]
        static void RebuildFromMenu()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath)
            {EditorUtility.DisplayDialog("Level02", "Откройте Level02 вне Play Mode.", "OK");return;}
            if(EditorUtility.DisplayDialog("Перестроить Level02?", "Будут заменены сгенерированные Terrain, дорога, покрытия, маркеры и препятствия. Сохраните ручные изменения отдельно. Игровые компоненты не перестраиваются.", "Перестроить", "Отмена"))Debug.Log(RebuildRevision2());
        }
    }
}
