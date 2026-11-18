using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionRoads
    {
        public const string RootName="Level02 - authored additions";
        public static Transform Root;
        public static Material Earth,Mud,Water;
        public static RoadSurfaceResponse Deep,Forest;
        static bool reviewingMeshes;
        static Transform originalRoad;
        public static T Save<T>(T asset,string relative) where T:Object
        {
            string path=CompletionSurvey.Folder+"/"+relative;Directory.CreateDirectory(Path.GetDirectoryName(path));
            var old=AssetDatabase.LoadAssetAtPath<T>(path);if(old!=null){if(reviewingMeshes&&asset is Mesh) {EditorUtility.CopySerialized(asset,old);EditorUtility.SetDirty(old);}Object.DestroyImmediate(asset);return old;}AssetDatabase.CreateAsset(asset,path);return asset;
        }
        public static Transform Group(string name,Transform parent)
        {var g=new GameObject(name).transform;g.SetParent(parent,false);return g;}
        public static string Build()
        {
            if(GameObject.Find(RootName)!=null)return "Already baked. Existing additions and manual edits retained.";
            originalRoad=GameObject.Find("Road - continuous collidable ribbon").transform;CompletionRoutePlanner.Survey();if(CompletionRoutePlanner.Plans.Any(p=>CompletionRoutePlanner.Grade(p.points)>17))throw new Exception("Branch grade exceeds local design limit");
            Root=Group(RootName,GameObject.Find("Mountain Pass - authored foundation").transform);
            Materials();var surfaces=Object.FindFirstObjectByType<RoadSurfaceSystem>();var surfaceRoot=Group("Alternative surface areas - editable",surfaces.transform);
            foreach(var plan in CompletionRoutePlanner.Plans)
            {
                var group=Group(plan.mud?"Alternative A - deep mud forest":"Alternative B - conifer contour trail",Root);
                var data=group.gameObject.AddComponent<MountainAlternateRoute>();data.routeLabel=plan.name;data.entryStation=plan.start;data.exitStation=plan.end;data.points=plan.points;data.distances=plan.distances;data.heavyMud=plan.mud;
                for(int from=0;from<plan.points.Length-1;from+=32)RoadSegment(data,group,from,Mathf.Min(from+32,plan.points.Length-1));
                float spacing=plan.mud?12:24;
                for(float station=24;station<data.Length-32;station+=spacing)
                {
                    var p=At(data,station);var f=Forward(data,station);var patch=Group((plan.mud?"Deep wet ruts ":"Forest soil ")+Mathf.RoundToInt(station),surfaceRoot).gameObject.AddComponent<RoadSurfacePatch>();
                    patch.transform.SetPositionAndRotation(p,Quaternion.LookRotation(f));patch.radii=new Vector2(plan.mud?3.1f:2.8f,plan.mud?10:15);patch.cover=plan.mud?RoadCover.Mud:RoadCover.WetDirt;patch.intensity=plan.mud?.97f:.55f;patch.feather=.55f;patch.irregularity=.14f;patch.seed=(int)station+31;
                    patch.response=plan.mud?Deep:Forest;
                }
                // Shallow basin water is authored after both trail meshes exist.
                // Simple trail posts mark both mouths without UI labels or new progression.
                foreach(float s in new[]{8f,data.Length-8})
                {var p=Surface(data,s,3.6f);var post=GameObject.CreatePrimitive(PrimitiveType.Cylinder);post.name="Weathered branch marker";post.transform.SetParent(group,false);post.transform.position=p+Vector3.up*.5f;post.transform.localScale=new Vector3(.12f,.5f,.12f);post.GetComponent<Renderer>().sharedMaterial=Save(new Material(Shader.Find("Universal Render Pipeline/Lit")){color=new Color(.24f,.18f,.12f)},"Materials/Trail wood.mat");Object.DestroyImmediate(post.GetComponent<Collider>());}
            }
            Physics.SyncTransforms();ReviewBasins();surfaces.CollectPatches();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(Root.gameObject.scene);EditorSceneManager.SaveScene(Root.gameObject.scene);return "Two long terrain-following branches baked; main road untouched";
        }
        public static void Materials()
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            var earth=new Material(shader){name="Local forest earth",enableInstancing=true};earth.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/TerraDrive/Level02MountainPass/SurfaceArt/Textures/Forest Shoulder.png"));earth.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/TerraDrive/Level02MountainPass/SurfaceArt/Textures/forest_floor_Normal.png"));earth.EnableKeyword("_NORMALMAP");earth.SetFloat("_Smoothness",.13f);Earth=Save(earth,"Materials/Forest earth.mat");
            var mud=new Material(shader){name="Saturated deep mud",enableInstancing=true};mud.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/mud_forest_4k 1.blend/textures/mud_forest_diff_4k.jpg"));mud.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/TerraDrive/Level02MountainPass/SurfaceArt/Textures/mud_forest_Normal.png"));mud.EnableKeyword("_NORMALMAP");mud.SetColor("_BaseColor",new Color(.72f,.63f,.51f));mud.SetFloat("_Smoothness",.3f);mud.SetFloat("_BumpScale",.9f);Mud=Save(mud,"Materials/Deep mud.mat");
            var water=new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/Level02MountainPass/SurfaceArt/Materials/Flowing Creek.mat"));water.name="Forest rut water";water.SetColor("_WaterColor",new Color(.24f,.23f,.19f,.9f));Water=Save(water,"Materials/Rut water.mat");
            var deep=ScriptableObject.CreateInstance<RoadSurfaceResponse>();deep.forwardGrip=.64f;deep.sidewaysGrip=.68f;deep.rollingResistance=.12f;Deep=Save(deep,"Surfaces/Deep mud.asset");
            var forest=ScriptableObject.CreateInstance<RoadSurfaceResponse>();forest.forwardGrip=.89f;forest.sidewaysGrip=.91f;forest.rollingResistance=.018f;Forest=Save(forest,"Surfaces/Damp forest.asset");
        }
        public static Vector3 At(MountainAlternateRoute path,float station)
        {int a=Array.BinarySearch(path.distances,station);if(a<0)a=Mathf.Max(0,~a-1);a=Mathf.Min(a,path.points.Length-2);return Vector3.Lerp(path.points[a],path.points[a+1],Mathf.InverseLerp(path.distances[a],path.distances[a+1],station));}
        public static Vector3 Forward(MountainAlternateRoute path,float s)=>(At(path,Mathf.Min(path.Length,s+.5f))-At(path,Mathf.Max(0,s-.5f))).normalized;
        public static Vector3 Surface(MountainAlternateRoute path,float s,float across)
        {
            var p=At(path,s);var r=Vector3.Cross(Vector3.up,Forward(path,s)).normalized;var world=p+r*across;
            float edge=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.4f,7.5f,Mathf.Abs(across)));
            float gate=G.Smooth(12,25,s)*(1-G.Smooth(path.Length-25,path.Length-12,s));
            float rut=Mathf.Exp(-Mathf.Pow((Mathf.Abs(across)-1.04f-.05f*Mathf.Sin(s*.14f))/.35f,2));
            float relief=gate*((path.heavyMud?-.09f:-.06f)*rut+.018f*Mathf.Sin(s*.61f+across*1.2f));
            world.y=Mathf.Max(CompletionSurvey.Terrain.SampleHeight(world)+.018f,p.y+relief);
            if(Mathf.Abs(across)>2.4f)world.y=Mathf.Lerp(world.y,CompletionSurvey.Terrain.SampleHeight(world)+.018f,1-edge);
            if(path.heavyMud&&path.basinStations!=null)foreach(float basinStation in path.basinStations)
            {
                float along=Mathf.Abs(s-basinStation),lateral=Mathf.Abs(across);
                float mask=(1-G.Smooth(3.5f,5.5f,along))*(1-G.Smooth(2,3,lateral));
                float radius=Mathf.Clamp01(Mathf.Max(along/3.5f,lateral/2));
                float bowl=At(path,basinStation).y-.035f+.13f*radius*radius;
                world.y=Mathf.Max(CompletionSurvey.Terrain.SampleHeight(world)+.018f,Mathf.Lerp(world.y,bowl,mask));
            }
            // Join heights come from the protected original road, never from a replacement road bake.
            if(s<42||s>path.Length-42)
            {
                var project=G.Project(world);float gap=project.distance-G.HalfWidth(project.station);
                if(gap<10)
                {
                    var q=G.Surface(project.station,Mathf.Clamp(project.lateral,-G.HalfWidth(project.station)+.07f,G.HalfWidth(project.station)-.07f));
                    float y=q.y;
                    foreach(var hit in Physics.RaycastAll(q+Vector3.up*3,Vector3.down,6,~0,QueryTriggerInteraction.Ignore))
                        if(originalRoad!=null&&hit.collider.transform.IsChildOf(originalRoad))y=hit.point.y;
                    world.y=Mathf.Max(CompletionSurvey.Terrain.SampleHeight(world)+.014f,Mathf.Lerp(y+.008f,world.y,G.Smooth(.15f,10,gap)));
                }
            }
            return world;
        }
        public static string RebakeSelectedNewPuddle()
        {
            var puddle=Selection.activeGameObject!=null?Selection.activeGameObject.GetComponent<RoadPuddle>():null;
            if(EditorApplication.isPlaying||puddle==null||puddle.transform.parent==null||puddle.transform.parent.name!="Alternative surface areas - editable")return "Select a new branch puddle outside Play Mode.";
            string path=AssetDatabase.GetAssetPath(puddle.GetComponent<MeshFilter>().sharedMesh);
            if(!path.StartsWith(CompletionSurvey.Folder+"/Meshes/",StringComparison.Ordinal))return "Only local completion water meshes may be rebaked here.";
            reviewingMeshes=true;
            try{BakePuddle(puddle,puddle.GetComponent<MeshRenderer>().sharedMaterial,path.Substring(CompletionSurvey.Folder.Length+1),null);}
            finally{reviewingMeshes=false;}
            EditorUtility.SetDirty(puddle);AssetDatabase.SaveAssetIfDirty(puddle.GetComponent<MeshFilter>().sharedMesh);
            EditorSceneManager.MarkSceneDirty(puddle.gameObject.scene);EditorSceneManager.SaveScene(puddle.gameObject.scene);return "Selected puddle clipped to the actual ground and depth grid rebuilt.";
        }
        public static string ReviewBasins()
        {
            Materials();var paths=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);
            var mud=paths.Single(p=>p.heavyMud);mud.basinStations=new[]{84f};EditorUtility.SetDirty(mud);ReviewSoftenEmbankments();
            var system=Object.FindFirstObjectByType<RoadSurfaceSystem>();var parent=system.transform.Find("Alternative surface areas - editable");
            reviewingMeshes=true;
            try
            {
                Put(mud,"Rut puddle A 0",31,-1.04f,new Vector2(.6f,2.2f),.05f);
                Put(mud,"Rut puddle A 1",31,1.04f,new Vector2(.6f,2.2f),.05f);
                Put(mud,"Shallow mud basin A",84,0,new Vector2(2,3.4f),.07f,true);
                var forest=paths.Single(p=>!p.heavyMud);float station=Enumerable.Range(25,(int)forest.Length-50).OrderBy(s=>Mathf.Abs(Forward(forest,s).y)).First();
                Put(forest,"Rut puddle B 0",station,1.04f,new Vector2(.68f,2.2f),.05f);
            }
            finally{reviewingMeshes=false;}
            system.CollectPatches();var drag=Object.FindFirstObjectByType<RoadWaterResistance>();if(drag!=null){drag.waters=system.GetComponentsInChildren<RoadPuddle>(true);EditorUtility.SetDirty(drag);}
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(mud.gameObject.scene);EditorSceneManager.SaveScene(mud.gameObject.scene);return "Three contained mud puddles and one forest rut puddle baked on the new roads";
            void Put(MountainAlternateRoute path,string name,float station,float side,Vector2 radii,float depth,bool basin=false)
            {
                var child=parent.Find(name);var puddle=child!=null?child.GetComponent<RoadPuddle>():Group(name,parent).gameObject.AddComponent<RoadPuddle>();
                var point=Surface(path,station,side);float waterY=basin?At(path,station).y+.035f:point.y+depth;
                puddle.transform.SetPositionAndRotation(new Vector3(point.x,waterY,point.z),Quaternion.LookRotation(Vector3.ProjectOnPlane(Forward(path,station),Vector3.up)));puddle.surveyRadii=radii;puddle.desiredDepth=depth;
                BakePuddle(puddle,Water,"Meshes/"+name+".asset",null);EditorUtility.SetDirty(puddle);
            }
        }
        public static string ReviewClearEntryRock()
        {
            CompletionRoutePlanner.Survey();
            foreach(var plan in CompletionRoutePlanner.Plans)
            {
                var data=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None).Single(p=>p.heavyMud==plan.mud);
                data.points=plan.points;data.distances=plan.distances;data.entryStation=plan.start;data.exitStation=plan.end;EditorUtility.SetDirty(data);
                var posts=data.transform.Cast<Transform>().Where(t=>t.name.StartsWith("Weathered branch marker")).OrderBy(t=>Vector3.Distance(t.position,data.points[0])).ToArray();
                for(int i=0;i<posts.Length;i++){float s=i==0?8:data.Length-8;posts[i].position=Surface(data,s,3.6f)+Vector3.up*.5f;}
            }
            var mud=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None).Single(p=>p.heavyMud);
            var system=Object.FindFirstObjectByType<RoadSurfaceSystem>();
            foreach(var patch in system.GetComponentsInChildren<RoadSurfacePatch>())
                if(patch.name.StartsWith("Deep wet ruts ")&&float.TryParse(patch.name.Substring(14),out float s))patch.transform.SetPositionAndRotation(At(mud,s),Quaternion.LookRotation(Forward(mud,s)));
            return ReviewSoftenEmbankments();
        }
        public static string ReviewSoftenEmbankments()
        {
            G.Design();originalRoad=GameObject.Find("Road - continuous collidable ribbon").transform;Materials();reviewingMeshes=true;
            try{foreach(var path in Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None)){foreach(var child in path.transform.Cast<Transform>().Where(t=>t.name.StartsWith("Trail ribbon ")&&int.TryParse(t.name.Substring(13),out int first)&&first>=path.points.Length-1).ToArray())Object.DestroyImmediate(child.gameObject);for(int from=0;from<path.points.Length-1;from+=32)RoadSegment(path,path.transform,from,Mathf.Min(from+32,path.points.Length-1));}}
            finally{reviewingMeshes=false;}AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());return "Only new branch embankment meshes softened";
        }
        static void RoadSegment(MountainAlternateRoute path,Transform parent,int first,int last)
        {
            const int cols=31;int rows=last-first+1;var vertices=new Vector3[rows*cols];var uv=new Vector2[vertices.Length];
            for(int j=0;j<rows;j++)for(int c=0;c<cols;c++){float x=(c/(float)(cols-1)*2-1)*7.5f;int i=j*cols+c;vertices[i]=Surface(path,path.distances[first+j],x);uv[i]=new Vector2((x+3.5f)/3,path.distances[first+j]/3);}
            var tris=new List<int>();var shoulders=new List<int>();
            for(int j=0;j<rows-1;j++)for(int c=0;c<cols-1;c++)
            {
                int a=j*cols+c,b=a+cols;Add(a,b,a+1);Add(a+1,b,b+1);
                void Add(int i,int k,int l){var mid=(vertices[i]+vertices[k]+vertices[l])/3;var project=G.Project(mid);if(project.distance<G.HalfWidth(project.station)-.16f)return;float ac=Mathf.Abs((i%cols+k%cols+l%cols)/3f/(cols-1)*2-1)*7.5f;var list=ac>2.4f?shoulders:tris;list.Add(i);list.Add(k);list.Add(l);}
            }
            var mesh=new Mesh{name=path.routeLabel+" "+first,vertices=vertices,uv=uv,triangles=tris.ToArray()};mesh.subMeshCount=2;mesh.SetTriangles(tris,0);mesh.SetTriangles(shoulders,1);mesh.RecalculateNormals();mesh.RecalculateBounds();mesh=Save(mesh,"Meshes/"+path.routeLabel[0]+" road "+first+".asset");
            var existing=parent.Find("Trail ribbon "+first);var go=existing!=null?existing.gameObject:Group("Trail ribbon "+first,parent).gameObject;go.isStatic=true;var mf=go.GetComponent<MeshFilter>();if(mf==null)mf=go.AddComponent<MeshFilter>();mf.sharedMesh=mesh;var mr=go.GetComponent<MeshRenderer>();if(mr==null)mr=go.AddComponent<MeshRenderer>();mr.sharedMaterials=new[]{path.heavyMud?Mud:Earth,Earth};var mc=go.GetComponent<MeshCollider>();if(mc==null)mc=go.AddComponent<MeshCollider>();mc.sharedMesh=null;mc.sharedMesh=mesh;var section=go.GetComponent<RoadSurfaceSection>();if(section==null)section=go.AddComponent<RoadSurfaceSection>();section.surface=path.heavyMud?GroundSurfaceKind.Mud:GroundSurfaceKind.WetEarth;
        }
        public static void BakePuddle(RoadPuddle puddle,Material mat,string asset,Func<Vector3,float> shape)
        {
            Physics.SyncTransforms();const int cols=31,rows=49;var values=new float[cols*rows];var vertices=new Vector3[values.Length];var colors=new Color[values.Length];var uv=new Vector2[values.Length];
            for(int z=0;z<rows;z++)for(int x=0;x<cols;x++)
            {
                int i=z*cols+x;var p=new Vector3((x/(float)(cols-1)*2-1)*puddle.surveyRadii.x,0,(z/(float)(rows-1)*2-1)*puddle.surveyRadii.y);var world=puddle.transform.TransformPoint(p);float ground=CompletionSurvey.Terrain.SampleHeight(world);
                foreach(var hit in Physics.RaycastAll(world+Vector3.up*4,Vector3.down,12,~0,QueryTriggerInteraction.Ignore))if(hit.collider is TerrainCollider||hit.collider.GetComponent<RoadSurfaceSection>()!=null)ground=Mathf.Max(ground,hit.point.y);
                float ellipse=(1-Mathf.Pow(p.x/puddle.surveyRadii.x,2)-Mathf.Pow(p.z/puddle.surveyRadii.y,2))*.1f;
                values[i]=Mathf.Min(puddle.transform.position.y-ground,shape!=null?shape(world):ellipse);vertices[i]=p;uv[i]=new Vector2(world.x,world.z);colors[i]=new Color(1,1,1,Mathf.Clamp01(values[i]/(puddle.desiredDepth>.1f?.22f:.085f)));
            }
            var shoreVertices = vertices.ToList();
            var shoreColors = colors.ToList();
            var shoreUv = uv.ToList();
            var triangles = new List<int>();
            var polygon = new int[4];
            for (int z = 0; z < rows - 1; z++)
            for (int x = 0; x < cols - 1; x++)
            {
                int a = z * cols + x, b = a + cols;
                Clip(a, b, a + 1);
                Clip(a + 1, b, b + 1);
            }
            var mesh = new Mesh { name = puddle.name, vertices = shoreVertices.ToArray(),
                uv = shoreUv.ToArray(), colors = shoreColors.ToArray(), triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh=Save(mesh,asset);puddle.GetComponent<MeshFilter>().sharedMesh=mesh;puddle.GetComponent<MeshRenderer>().sharedMaterial=mat;puddle.SetBakedDepths(cols,rows,puddle.surveyRadii,values,.25f);

            void Clip(int a, int b, int c)
            {
                int count = 0;
                Edge(c, a); Edge(a, b); Edge(b, c);
                for (int i = 2; i < count; i++)
                {
                    triangles.Add(polygon[0]); triangles.Add(polygon[i - 1]); triangles.Add(polygon[i]);
                }
                void Edge(int from, int to)
                {
                    bool inside = values[from] > .001f, next = values[to] > .001f;
                    if (inside != next)
                    {
                        float f = (values[from] - .001f) / (values[from] - values[to]);
                        polygon[count++] = shoreVertices.Count;
                        shoreVertices.Add(Vector3.Lerp(vertices[from], vertices[to], f));
                        shoreUv.Add(Vector2.Lerp(uv[from], uv[to], f));
                        shoreColors.Add(new Color(1, 1, 1, 0));
                    }
                    if (next) polygon[count++] = to;
                }
            }
        }
    }
}
