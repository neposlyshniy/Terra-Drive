using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TerraDrive.Editor
{
    public static partial class ForestValleyBuilder
    {
        public const string RefinementGroup = "Forest Valley - authored refinement v2";
        public const string BoundsGroup = "Boundary safeguards - behind terrain crests";
        private const string RefinementAssets = Root + "/Refinement";
        private const string DetailedTree = "Assets/Hill Rock Mountain Terrain/Prefab/tree_02.prefab";
        private static readonly Mesh[] treeShapes = new Mesh[4];
        private static readonly Mesh[,] treeLods = new Mesh[4,2];
        private static readonly Material[] foliagePalette = new Material[4];
        public static string RefinementResult { get; private set; } = "Not applied";

        // These functions add to the existing authored geometry; they never rebuild its X/Z path.
        private static float Ease(float a,float b,float x) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
        private static float Hump(float station,float centre,float width,float height)
            => height*Mathf.Exp(-Mathf.Pow((station-centre)/width,2));
        public static float RefinementElevation(float s)
            => 5f*(Ease(36,82,s)-Ease(104,154,s))
               +Hump(s,170,10,0.55f)-Hump(s,197,9,0.35f);
        public static float RefinementBank(float s)
            => Mathf.Tan(4f*Mathf.Deg2Rad)*Ease(155,165,s)*(1-Ease(181,193,s));
        private static float AddedRoadTexture(float s,float lateral)
            => Hump(s,23,1.9f,0.065f)+Hump(s,174,2.3f,0.085f)-Hump(s,184,2.1f,0.055f)
              +0.018f*Mathf.Sin(s*1.7f+lateral*1.2f)*Ease(160,166,s)*(1-Ease(188,195,s));

        [MenuItem("Tools/Terra Drive/Refine Existing Forest Valley (once)")]
        public static void RefineExistingLevel()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlaying||scene.path!=ScenePath||scene.isDirty)
                throw new InvalidOperationException("Open the saved Forest Valley scene outside Play Mode first.");
            if(GameObject.Find(RefinementGroup)!=null)
                throw new InvalidOperationException("This scene is already refined. Refusing to add elevation twice.");
            var definition=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            var ground=Terrain.activeTerrain;
            var roads=UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None)
                .OrderBy(s=>s.startDistance).ToArray();
            if(definition==null||ground==null||roads.Length!=9||definition.points.Length<300)
                throw new InvalidOperationException("Unexpected route, road sections or Terrain; no changes made.");
            foreach(var section in roads)
            {
                var mesh=section.GetComponent<MeshFilter>()?.sharedMesh;
                if(mesh==null||mesh.vertexCount%49!=0||section.GetComponent<MeshCollider>()==null)
                    throw new InvalidOperationException("Unexpected road topology; no changes made.");
            }
            if(AssetDatabase.LoadAssetAtPath<GameObject>(DetailedTree)==null)
                throw new InvalidOperationException("Installed detailed tree asset missing.");

            EnsureRefinementFolder();PrepareTreeVariants();
            random=new System.Random(631029);terrainData=ground.terrainData;
            Undo.IncrementCurrentGroup();int undoGroup=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Refine existing Forest Valley");
            Undo.RegisterCompleteObjectUndo(definition,"Road elevations");
            Undo.RegisterCompleteObjectUndo(terrainData,"Valley and perimeter relief");
            var planted=CapturePlantAnchors(ground);
            route.Clear();route.AddRange(definition.points);distance.Clear();distance.AddRange(definition.distances);
            for(int i=0;i<route.Count;i++)
            {var p=route[i];p.y+=RefinementElevation(distance[i]);route[i]=p;}
            definition.points=route.ToArray();EditorUtility.SetDirty(definition);
            RefineRoadGeometry(definition,roads);
            RefineTerrain(ground,roads);
            AccentuateNaturalRidges(ground);
            foreach(var anchor in planted)
            {
                if(anchor.transform==null)continue;
                Undo.RecordObject(anchor.transform,"Ground existing scenery");
                var p=anchor.transform.position;
                p.y+=ground.SampleHeight(p)+ground.transform.position.y-anchor.ground;
                anchor.transform.position=p;
            }
            var added=new GameObject(RefinementGroup);Undo.RegisterCreatedObjectUndo(added,"Forest refinement additions");
            new GameObject("Natural ridge accents - applied").transform.SetParent(added.transform,false);
            int replaced=ReplacePolygonTrees();
            int retained=AddLodsToRetainedTrees();
            int treesAdded=AddForestGroups(added.transform,ground);
            int rocksAdded=AddBoundaryOutcrops(added.transform,ground);
            int plantsAdded=AddUnderstory(added.transform,ground);
            AddPerimeterSafeguards(added.transform,ground);
            RefreshRefinedRoadColours(definition,roads);
            var roadMaterial=roads[0].GetComponent<MeshRenderer>().sharedMaterial;
            Undo.RecordObject(roadMaterial,"Grass shoulder normal map");
            if(roadMaterial.HasProperty("_GrassNormal"))
                roadMaterial.SetTexture("_GrassNormal",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/ForestGrass_Normal.png"));
            EditorUtility.SetDirty(roadMaterial);
            RecordScenePrefabOverrides();Physics.SyncTransforms();
            Undo.CollapseUndoOperations(undoGroup);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            RefinementResult=$"Refined existing route {definition.Length:F2} m. Replaced polygon trees={replaced}; retained detailed trees={retained}; added trees={treesAdded}, rocks={rocksAdded}, understory={plantsAdded}. Original vehicle and camera untouched.";
            Debug.Log(RefinementResult);
        }

        private struct PlantAnchor { public Transform transform;public float ground; }
        private static List<PlantAnchor> CapturePlantAnchors(Terrain terrain)
        {
            var anchors=new List<PlantAnchor>();
            foreach(string name in new[]{"Forest - clustered trees","Verges - bushes and grass","Rock outcrops and roadside stones","Quiet trail markers",
                "Forest additions - clustered birches","Natural boundary - rock outcrops","Forest understory - young trees and grass"})
            {
                var group=GameObject.Find(name);if(group==null)continue;
                foreach(Transform child in group.transform)
                    anchors.Add(new PlantAnchor{transform=child,ground=terrain.SampleHeight(child.position)+terrain.transform.position.y});
            }
            return anchors;
        }

        private static void RefineRoadGeometry(ForestRoute path,RoadSurfaceSection[] roads)
        {
            foreach(var section in roads)
            {
                var filter=section.GetComponent<MeshFilter>();var mesh=filter.sharedMesh;
                Undo.RegisterCompleteObjectUndo(mesh,"Road mesh relief");var vertices=mesh.vertices;
                for(int row=0;row<vertices.Length/49;row++)
                {
                    int index=path.NearestIndex(filter.transform.TransformPoint(vertices[row*49+24]));
                    float s=path.distances[index];
                    Vector3 tangent=path.points[Mathf.Min(index+1,path.points.Length-1)]-path.points[Mathf.Max(0,index-1)];tangent.y=0;
                    Vector3 right=Vector3.Cross(Vector3.up,tangent.normalized);
                    for(int col=0;col<49;col++)
                    {
                        int v=row*49+col;var world=filter.transform.TransformPoint(vertices[v]);
                        float lateral=Vector3.Dot(world-path.points[index],right);
                        world.y+=RefinementElevation(s)+RefinementBank(s)*lateral+AddedRoadTexture(s,lateral);
                        vertices[v]=filter.transform.InverseTransformPoint(world);
                    }
                }
                mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
                var collider=section.GetComponent<MeshCollider>();collider.sharedMesh=null;collider.sharedMesh=mesh;
            }
            // Both sides of every shared row use identical positions and shading normals.
            for(int i=1;i<roads.Length;i++)
            {
                var a=roads[i-1].GetComponent<MeshFilter>().sharedMesh;var b=roads[i].GetComponent<MeshFilter>().sharedMesh;
                var an=a.normals;var bn=b.normals;
                for(int col=0;col<49;col++)
                {int ai=a.vertexCount-49+col;Vector3 normal=(an[ai]+bn[col]).normalized;an[ai]=bn[col]=normal;}
                a.normals=an;b.normals=bn;a.RecalculateTangents();b.RecalculateTangents();EditorUtility.SetDirty(a);EditorUtility.SetDirty(b);
            }
            Physics.SyncTransforms();
        }

        private static float EdgeDistance(Terrain terrain,Vector3 p)
        {
            var o=terrain.transform.position;var size=terrain.terrainData.size;
            return Mathf.Min(p.x-o.x,o.x+size.x-p.x,p.z-o.z,o.z+size.z-p.z);
        }

        private static void RefineTerrain(Terrain terrain,RoadSurfaceSection[] roads)
        {
            var data=terrain.terrainData;int resolution=data.heightmapResolution;
            var heights=data.GetHeights(0,0,resolution,resolution);Vector3 origin=terrain.transform.position;
            var colliders=roads.Select(s=>s.GetComponent<MeshCollider>()).ToArray();
            for(int z=0;z<resolution;z++)for(int x=0;x<resolution;x++)
            {
                Vector3 p=origin+new Vector3(x*data.size.x/(resolution-1),0,z*data.size.z/(resolution-1));
                var projection=Project(p);float half=HalfWidth(projection.station);
                float old=origin.y+heights[z,x]*data.size.y;
                float influence=1-Ease(half+2,half+15,projection.distance);
                float y=old+influence*(RefinementElevation(projection.station)+RefinementBank(projection.station)*projection.lateral+AddedRoadTexture(projection.station,projection.lateral));
                float edge=EdgeDistance(terrain,p);
                // A continuous, irregular ridge hides the physical fallback behind steep visible slopes.
                float ridge=Ease(41,13,edge); // InverseLerp handles the reversed interval.
                float variation=0.8f+0.25f*Mathf.PerlinNoise((p.x+230)*0.025f,(p.z+100)*0.025f);
                y+=21f*ridge*variation*(1-Ease(9,0,edge)*0.28f);
                if(projection.distance<half+1.5f)
                {
                    var ray=new Ray(new Vector3(p.x,65,p.z),Vector3.down);float top=float.NegativeInfinity;
                    foreach(var road in colliders)if(road.Raycast(ray,out var hit,100))top=Mathf.Max(top,hit.point.y);
                    if(!float.IsNegativeInfinity(top))
                    {
                        float clearance=Mathf.Lerp(0.34f,0.04f,Ease(half+0.25f,half+1.5f,projection.distance));
                        y=Mathf.Min(y,top-clearance);
                    }
                }
                heights[z,x]=Mathf.Clamp((y-origin.y)/data.size.y,0.01f,0.97f);
            }
            data.SetHeights(0,0,heights);
            int mapSize=data.alphamapResolution;var paint=data.GetAlphamaps(0,0,mapSize,mapSize);
            for(int z=0;z<mapSize;z++)for(int x=0;x<mapSize;x++)
            {
                var p=origin+new Vector3(x*data.size.x/(mapSize-1),0,z*data.size.z/(mapSize-1));
                float ridge=Ease(43,16,EdgeDistance(terrain,p));if(ridge<0.001f)continue;
                float slope=data.GetSteepness(x/(mapSize-1f),z/(mapSize-1f));
                float rocky=Mathf.Clamp01((slope-24)/25f)*0.8f;
                float blend=ridge*0.85f;
                var target=new[]{Mathf.Max(0.12f,0.8f-rocky),0.12f,0.08f,rocky};float total=target.Sum();
                for(int layer=0;layer<4;layer++)paint[z,x,layer]=Mathf.Lerp(paint[z,x,layer],target[layer]/total,blend);
            }
            data.SetAlphamaps(0,0,paint);terrain.Flush();EditorUtility.SetDirty(data);Physics.SyncTransforms();
        }

        private static void EnsureRefinementFolder()
        {
            if(!AssetDatabase.IsValidFolder(RefinementAssets))AssetDatabase.CreateFolder(Root,"Refinement");
        }

        // A second, idempotent art pass for an already refined scene. No road/vehicle edits.
        public static void FinishNaturalRidgesAndCanopies()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath||GameObject.Find(RefinementGroup)==null)
                throw new InvalidOperationException("Open the refined scene outside Play Mode.");
            var path=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();var terrain=Terrain.activeTerrain;
            route.Clear();route.AddRange(path.points);distance.Clear();distance.AddRange(path.distances);
            if(GameObject.Find("Natural ridge accents - applied")==null)
            {
                var anchors=CapturePlantAnchors(terrain);Undo.RegisterCompleteObjectUndo(terrain.terrainData,"Irregular natural ridges");
                AccentuateNaturalRidges(terrain);
                foreach(var anchor in anchors)
                {
                    Undo.RecordObject(anchor.transform,"Ground hillside scenery");var p=anchor.transform.position;
                    p.y+=terrain.SampleHeight(p)+terrain.transform.position.y-anchor.ground;anchor.transform.position=p;
                }
                var marker=new GameObject("Natural ridge accents - applied");marker.transform.SetParent(GameObject.Find(RefinementGroup).transform,false);
                Undo.RegisterCreatedObjectUndo(marker,"Natural ridge art pass");
            }
            PrepareTreeVariants();
            var source=AssetDatabase.LoadAssetAtPath<GameObject>(DetailedTree).GetComponentInChildren<MeshFilter>().sharedMesh;
            var data=ReadTreeMesh(source);
            for(int variant=0;variant<4;variant++)for(int lod=1;lod<=2;lod++)
                CreateTreeMesh(data,TreeShapePoints(data,source.bounds,variant),variant,lod,true);
            foreach(var lod in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None))lod.RecalculateBounds();
            RecordScenePrefabOverrides();Physics.SyncTransforms();AssetDatabase.SaveAssets();
        }

        private static void AccentuateNaturalRidges(Terrain terrain)
        {
            // Peaks and spurs break the regular perimeter silhouette and vary its inner slopes.
            Vector4[] peaks={new Vector4(-86,40,6,24),new Vector4(-96,145,7,27),new Vector4(79,68,5,24),
                new Vector4(97,184,7,28),new Vector4(-24,232,7,22),new Vector4(35,-25,5,17),
                new Vector4(-124,224,8,29),new Vector4(125,12,8,28),new Vector4(30,241,7,23),
                new Vector4(-136,90,8,23),new Vector4(132,137,8,27)};
            var data=terrain.terrainData;var origin=terrain.transform.position;int size=data.heightmapResolution;
            var heights=data.GetHeights(0,0,size,size);
            for(int z=0;z<size;z++)for(int x=0;x<size;x++)
            {
                var p=origin+new Vector3(x*data.size.x/(size-1),0,z*data.size.z/(size-1));
                float mask=Ease(18,35,Project(p).distance);if(mask==0)continue;
                float added=0;foreach(var peak in peaks)
                    added+=peak.z*Mathf.Exp(-((p.x-peak.x)*(p.x-peak.x)+(p.z-peak.y)*(p.z-peak.y))/(peak.w*peak.w));
                heights[z,x]=Mathf.Min(0.97f,heights[z,x]+added*mask/data.size.y);
            }
            data.SetHeights(0,0,heights);int maps=data.alphamapResolution;var paint=data.GetAlphamaps(0,0,maps,maps);
            for(int z=0;z<maps;z++)for(int x=0;x<maps;x++)
            {
                var p=origin+new Vector3(x*data.size.x/(maps-1),0,z*data.size.z/(maps-1));
                if(Project(p).distance<18)continue;
                float rock=0.38f*Ease(27,47,data.GetSteepness(x/(maps-1f),z/(maps-1f)));
                for(int layer=0;layer<4;layer++)paint[z,x,layer]*=1-rock;
                paint[z,x,3]+=rock;
            }
            data.SetAlphamaps(0,0,paint);terrain.Flush();EditorUtility.SetDirty(data);
        }

        private sealed class TreeMeshData
        {
            public Vector3[] vertices,normals;public Vector2[] uv;public int[][] triangles;
        }

        private static TreeMeshData ReadTreeMesh(Mesh source)
        {
            using(var meshData=MeshUtility.AcquireReadOnlyMeshData(source))
            using(var v=new NativeArray<Vector3>(source.vertexCount,Allocator.Temp))
            using(var n=new NativeArray<Vector3>(source.vertexCount,Allocator.Temp))
            using(var uv=new NativeArray<Vector2>(source.vertexCount,Allocator.Temp))
            {
                var data=meshData[0];data.GetVertices(v);data.GetNormals(n);data.GetUVs(0,uv);
                var triangles=new int[source.subMeshCount][];
                for(int i=0;i<triangles.Length;i++)
                {
                    var sub=data.GetSubMesh(i);triangles[i]=new int[sub.indexCount];
                    if(source.indexFormat==IndexFormat.UInt16)
                    {var indices=data.GetIndexData<ushort>();for(int j=0;j<sub.indexCount;j++)triangles[i][j]=indices[sub.indexStart+j]+sub.baseVertex;}
                    else {var indices=data.GetIndexData<uint>();for(int j=0;j<sub.indexCount;j++)triangles[i][j]=(int)indices[sub.indexStart+j]+sub.baseVertex;}
                }
                return new TreeMeshData{vertices=v.ToArray(),normals=n.ToArray(),uv=uv.ToArray(),triangles=triangles};
            }
        }

        private static void PrepareTreeVariants()
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(DetailedTree);
            var source=prefab.GetComponentInChildren<MeshFilter>().sharedMesh;var sourceData=ReadTreeMesh(source);
            var originalLeaves=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/PineNeedles.mat");
            foliagePalette[0]=originalLeaves;
            Color[] tints={Color.white,new Color(0.91f,1,0.84f),new Color(0.86f,0.97f,0.79f),new Color(0.96f,1,0.92f)};
            for(int variant=0;variant<4;variant++)
            {
                if(variant>0)
                {
                    string matPath=RefinementAssets+$"/BirchFoliage_{variant}.mat";
                    foliagePalette[variant]=AssetDatabase.LoadAssetAtPath<Material>(matPath);
                    if(foliagePalette[variant]==null)
                    {var mat=new Material(originalLeaves){name=$"Birch summer foliage {variant}",enableInstancing=true};mat.SetColor("_BaseColor",tints[variant]);AssetDatabase.CreateAsset(mat,matPath);foliagePalette[variant]=mat;}
                }
                var points=TreeShapePoints(sourceData,source.bounds,variant);
                treeShapes[variant]=variant==0?source:CreateTreeMesh(sourceData,points,variant,0);
                for(int lod=1;lod<=2;lod++)treeLods[variant,lod-1]=CreateTreeMesh(sourceData,points,variant,lod);
            }
            barkMaterial=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/PineBark.mat");
            rockMaterial=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/RockPBR.mat");
            natureMaterial=AssetDatabase.LoadAssetAtPath<Material>(Root+"/Materials/NatureAtlas.mat");
        }

        private static Vector3[] TreeShapePoints(TreeMeshData data,Bounds bounds,int variant)
        {
            var points=(Vector3[])data.vertices.Clone();float bottom=bounds.min.y,height=bounds.size.y;
            for(int i=0;i<points.Length;i++)
            {
                var p=points[i];float t=Mathf.Clamp01((p.y-bottom)/height),crown=Ease(0.3f,0.85f,t);
                if(variant==1){p.x*=Mathf.Lerp(1,0.73f,crown);p.z*=Mathf.Lerp(1,0.84f,crown);p.x+=0.11f*t*t;}
                if(variant==2){p.x*=Mathf.Lerp(1,1.16f,crown);p.z*=Mathf.Lerp(1,1.09f,crown);p.z+=0.09f*Mathf.Sin(t*4)*t;}
                if(variant==3){p.x+=0.26f*t*t;p.z*=Mathf.Lerp(1,0.92f,crown);}
                points[i]=p;
            }
            return points;
        }

        private static Mesh CreateTreeMesh(TreeMeshData data,Vector3[] positions,int variant,int lod,bool refresh=false)
        {
            string path=RefinementAssets+$"/BirchShape_{variant}_LOD{lod}.asset";
            var existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);if(existing!=null&&!refresh)return existing;
            positions=(Vector3[])positions.Clone();
            var mesh=existing!=null?existing:new Mesh{name=$"Birch shape {variant} LOD{lod}"};
            mesh.subMeshCount=2;
            var bark=new List<int>();var leaves=new List<int>();
            for(int i=0;i<data.triangles[0].Length;i+=3)
            {
                var source=data.triangles[0];var centre=(positions[source[i]]+positions[source[i+1]]+positions[source[i+2]])/3;
                // The distant LOD keeps the central trunk; full branches remain in LOD0/1.
                if(lod==2&&centre.y>1.25f&&new Vector2(centre.x,centre.z).magnitude>0.25f)continue;
                bark.Add(source[i]);bark.Add(source[i+1]);bark.Add(source[i+2]);
            }
            int stride=lod==0?1:lod==1?2:3;
            var expanded=new System.Collections.Generic.HashSet<int>();
            // Imported leaf planes are consecutive triangle pairs; retain entire pairs.
            for(int i=0;i<data.triangles[1].Length;i+=6)
                if((i/6)%stride==0)
                {
                    int end=Mathf.Min(i+6,data.triangles[1].Length);var card=new System.Collections.Generic.HashSet<int>();
                    for(int j=i;j<end;j++){leaves.Add(data.triangles[1][j]);card.Add(data.triangles[1][j]);}
                    if(lod>0)
                    {
                        Vector3 centre=Vector3.zero;foreach(int index in card)centre+=positions[index];centre/=card.Count;
                        foreach(int index in card)if(expanded.Add(index))positions[index]=centre+(positions[index]-centre)*(lod==1?1.28f:1.55f);
                    }
                }
            mesh.vertices=positions;mesh.uv=data.uv;mesh.normals=data.normals;
            mesh.SetTriangles(bark,0);mesh.SetTriangles(leaves,1);
            if(variant!=0)mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
            if(existing==null)AssetDatabase.CreateAsset(mesh,path);else EditorUtility.SetDirty(mesh);return mesh;
        }

        private static void ConfigureTreeLods(GameObject root,MeshFilter full,int variant)
        {
            var renderer=full.GetComponent<MeshRenderer>();
            var group=root.GetComponent<LODGroup>();if(group==null)group=root.AddComponent<LODGroup>();
            var lods=new LOD[3];lods[0]=new LOD(0.14f,new Renderer[]{renderer});
            for(int lod=1;lod<=2;lod++)
            {
                string childName=$"Birch LOD{lod}";var found=full.transform.Find(childName);
                var child=found!=null?found.gameObject:new GameObject(childName);
                if(found==null){child.transform.SetParent(full.transform,false);Undo.RegisterCreatedObjectUndo(child,"Tree mesh LOD");}
                var mf=child.GetComponent<MeshFilter>();if(mf==null)mf=child.AddComponent<MeshFilter>();mf.sharedMesh=treeLods[variant,lod-1];
                var mr=child.GetComponent<MeshRenderer>();if(mr==null)mr=child.AddComponent<MeshRenderer>();mr.sharedMaterials=renderer.sharedMaterials;
                mr.shadowCastingMode=lod==2?ShadowCastingMode.Off:ShadowCastingMode.On;
                GameObjectUtility.SetStaticEditorFlags(child,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
                lods[lod]=new LOD(lod==1?0.055f:0.014f,new Renderer[]{mr});
            }
            group.fadeMode=LODFadeMode.None;group.SetLODs(lods);group.RecalculateBounds();
        }

        private static int ReplacePolygonTrees()
        {
            int replaced=0;var parent=GameObject.Find("Forest - clustered trees");
            foreach(Transform tree in parent.transform)
            {
                var filter=tree.GetComponentInChildren<MeshFilter>();
                if(!AssetDatabase.GetAssetPath(filter.sharedMesh).Contains("EmbersStorm"))continue;
                var renderer=filter.GetComponent<MeshRenderer>();float originalHeight=renderer.bounds.size.y;
                int variant=1+replaced%3;
                Undo.RecordObjects(new UnityEngine.Object[]{filter,renderer,tree},"Replace polygon tree mesh");
                filter.sharedMesh=treeShapes[variant];renderer.sharedMaterials=new[]{barkMaterial,foliagePalette[variant]};
                tree.name=$"Birch replacement {variant} ({tree.name})";
                NormalizeInstance(tree.gameObject,originalHeight,true);ConfigureTreeLods(tree.gameObject,filter,variant);replaced++;
            }
            return replaced;
        }

        private static int AddLodsToRetainedTrees()
        {
            int retained=0;var parent=GameObject.Find("Forest - clustered trees");
            foreach(Transform tree in parent.transform)
            {
                var filter=tree.GetComponentInChildren<MeshFilter>();
                if(AssetDatabase.GetAssetPath(filter.sharedMesh)!=AssetDatabase.GetAssetPath(treeShapes[0]))continue;
                ConfigureTreeLods(tree.gameObject,filter,0);retained++;
            }
            return retained;
        }

        private static GameObject AddDetailedTree(Transform parent,Vector3 p,float height,int variant,string label)
        {
            var tree=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(DetailedTree),parent);
            tree.name=label;tree.transform.position=p;tree.transform.rotation=Quaternion.Euler(0,Range(0,360),0);
            var filter=tree.GetComponentInChildren<MeshFilter>();filter.sharedMesh=treeShapes[variant];
            filter.GetComponent<MeshRenderer>().sharedMaterials=new[]{barkMaterial,foliagePalette[variant]};
            NormalizeInstance(tree,height,true);ConfigureTreeLods(tree,filter,variant);
            GameObjectUtility.SetStaticEditorFlags(tree,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            Undo.RegisterCreatedObjectUndo(tree,"Forest tree addition");return tree;
        }

        private static int AddForestGroups(Transform parent,Terrain terrain)
        {
            var forest=new GameObject("Forest additions - clustered birches").transform;forest.SetParent(parent,false);
            var occupied=new List<Vector3>();
            foreach(Transform t in GameObject.Find("Forest - clustered trees").transform)occupied.Add(t.position);
            Vector2[] anchors={new Vector2(-84,8),new Vector2(-117,53),new Vector2(-92,110),new Vector2(-118,178),
                new Vector2(-70,216),new Vector2(44,224),new Vector2(106,220),new Vector2(114,159),
                new Vector2(94,82),new Vector2(106,20),new Vector2(-44,36),new Vector2(54,55),
                new Vector2(-55,91),new Vector2(73,131),new Vector2(-46,161),new Vector2(55,184),
                new Vector2(-52,-18),new Vector2(40,-18)};
            int count=0;
            foreach(var anchor in anchors)for(int attempt=0;attempt<23&&count<180;attempt++)
            {
                float angle=Range(0,Mathf.PI*2),radius=Mathf.Sqrt(Range(0,1))*Range(11,20);
                var p=new Vector3(anchor.x+Mathf.Cos(angle)*radius,0,anchor.y+Mathf.Sin(angle)*radius);
                var projection=Project(p);
                if(EdgeDistance(terrain,p)<17||projection.distance<HalfWidth(projection.station)+7||Clearance(p)<12)continue;
                if(occupied.Any(q=>new Vector2(q.x-p.x,q.z-p.z).sqrMagnitude<24))continue;
                Vector3 local=p-terrain.transform.position;
                if(terrain.terrainData.GetSteepness(local.x/terrain.terrainData.size.x,local.z/terrain.terrainData.size.z)>35)continue;
                AddDetailedTree(forest,p,Range(7.5f,13.5f),count%4,$"Birch cluster {count:000}");occupied.Add(p);count++;
            }
            return count;
        }

        private static int AddBoundaryOutcrops(Transform parent,Terrain terrain)
        {
            var group=new GameObject("Natural boundary - rock outcrops").transform;group.SetParent(parent,false);int count=0;
            Vector2[] centres={new Vector2(-126,30),new Vector2(-114,119),new Vector2(-95,226),new Vector2(42,236),
                new Vector2(127,185),new Vector2(125,83),new Vector2(83,-24),new Vector2(-62,-24),
                new Vector2(-47,77),new Vector2(67,152)};
            foreach(var centre in centres)for(int i=0;i<5;i++)
            {
                var p=new Vector3(centre.x+Range(-8,8),0,centre.y+Range(-8,8));
                if(EdgeDistance(terrain,p)<8||Project(p).distance<16)continue;
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Hill Rock Mountain Terrain/Prefab/rock_set_0{1+count%4}.prefab");
                var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab,group);go.name=$"Boundary outcrop {count:00}";
                go.transform.position=p;go.transform.rotation=Quaternion.Euler(Range(-8,8),Range(0,360),Range(-7,7));
                var renderers=go.GetComponentsInChildren<Renderer>();var bounds=renderers[0].bounds;foreach(var r in renderers){bounds.Encapsulate(r.bounds);r.sharedMaterials=r.sharedMaterials.Select(_=>rockMaterial).ToArray();}
                float height=Range(2.7f,5.8f);go.transform.localScale*=height/Mathf.Max(0.01f,bounds.size.y);
                bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
                float ground=terrain.SampleHeight(p)+terrain.transform.position.y;go.transform.position+=Vector3.up*(ground-height*0.22f-bounds.min.y);
                foreach(var collider in go.GetComponentsInChildren<Collider>())collider.enabled=false;
                var box=go.AddComponent<BoxCollider>();FitRockBoxToLocalMesh(go,box);
                AddCullLOD(go,0.008f);GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
                Undo.RegisterCreatedObjectUndo(go,"Natural rock boundary");count++;
            }
            return count;
        }

        private static void FitRockBoxToLocalMesh(GameObject rock,BoxCollider box)
        {
            bool first=true;var localBounds=new Bounds();
            foreach(var filter in rock.GetComponentsInChildren<MeshFilter>())
            {
                var b=filter.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var corner=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    var p=rock.transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if(first){localBounds=new Bounds(p,Vector3.zero);first=false;}else localBounds.Encapsulate(p);
                }
            }
            if(first)throw new InvalidOperationException("Rock mesh missing.");
            box.center=localBounds.center;box.size=localBounds.size*0.72f;
        }

        public static void RefitAddedRockColliders()
        {
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().path!=ScenePath)throw new InvalidOperationException("Open the saved level outside Play Mode.");
            var group=GameObject.Find("Natural boundary - rock outcrops");
            foreach(Transform rock in group.transform)
            {
                var box=rock.GetComponent<BoxCollider>();Undo.RecordObject(box,"Fit simplified rock collider");FitRockBoxToLocalMesh(rock.gameObject,box);
            }
            RecordScenePrefabOverrides();Physics.SyncTransforms();
        }

        private static int AddUnderstory(Transform parent,Terrain terrain)
        {
            var group=new GameObject("Forest understory - young trees and grass").transform;group.SetParent(parent,false);int count=0;
            var detailed=GameObject.Find("Forest additions - clustered birches").transform;int treeIndex=0;
            foreach(Transform tree in detailed)
            {
                if(treeIndex++%4==0)
                {
                    var p=tree.position+new Vector3(Range(-4,4),0,Range(-4,4));
                    if(Project(p).distance>7){AddDetailedTree(group,p,Range(1.8f,3.8f),1,$"Birch sapling {count:000}");count++;}
                }
            }
            palette=new Texture2D(2,2);palette.LoadImage(System.IO.File.ReadAllBytes("Assets/EmbersStorm -  Free Nature Pack/Texture/Texture.png"));
            var grasses=Prefabs("Plants/Grass").Where(IsSummer).ToArray();int grassCount=0;
            for(int i=0;i<150;i++)
            {
                int index=random.Next(7,route.Count-7);var tangent=route[index+1]-route[index-1];tangent.y=0;
                var right=Vector3.Cross(Vector3.up,tangent.normalized);
                var p=route[index]+right*(HalfWidth(distance[index])+Range(1.4f,10))*(random.Next(2)==0?-1:1);
                p.y=terrain.SampleHeight(p)+terrain.transform.position.y;
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Pick(grasses));var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab,group);
                go.name=$"Verges grass {grassCount:000}";go.transform.position=p;go.transform.rotation=Quaternion.Euler(0,Range(0,360),0);
                foreach(var r in go.GetComponentsInChildren<Renderer>())r.sharedMaterials=r.sharedMaterials.Select(_=>natureMaterial).ToArray();
                foreach(var c in go.GetComponentsInChildren<Collider>())c.enabled=false;
                NormalizeInstance(go,Range(0.28f,0.62f),false);AddCullLOD(go,0.01f);grassCount++;
            }
            UnityEngine.Object.DestroyImmediate(palette);palette=null;
            // Old grass previously disappeared within a few metres of the cockpit.
            foreach(Transform plant in GameObject.Find("Verges - bushes and grass").transform)
            {
                var lod=plant.GetComponent<LODGroup>();if(lod==null)continue;
                var entries=lod.GetLODs();if(entries.Length!=1)continue;
                entries[0].screenRelativeTransitionHeight=plant.name.StartsWith("bush")?0.015f:0.01f;lod.SetLODs(entries);
            }
            return group.childCount;
        }

        private static void AddPerimeterSafeguards(Transform parent,Terrain terrain)
        {
            var group=new GameObject(BoundsGroup).transform;group.SetParent(parent,false);
            var o=terrain.transform.position;var size=terrain.terrainData.size;
            MakeBarrier(group,"West - behind rocky ridge",new Vector3(o.x+12,35,o.z+size.z/2),new Vector3(4,80,size.z-20));
            MakeBarrier(group,"East - behind wooded ridge",new Vector3(o.x+size.x-12,35,o.z+size.z/2),new Vector3(4,80,size.z-20));
            MakeBarrier(group,"South - behind start hillside",new Vector3(o.x+size.x/2,35,o.z+12),new Vector3(size.x-20,80,4));
            MakeBarrier(group,"North - behind finish hillside",new Vector3(o.x+size.x/2,35,o.z+size.z-12),new Vector3(size.x-20,80,4));
        }

        private static void MakeBarrier(Transform parent,string name,Vector3 centre,Vector3 size)
        {
            var go=new GameObject(name);go.transform.SetParent(parent,false);go.transform.position=centre;
            go.AddComponent<BoxCollider>().size=size;go.isStatic=true;
        }

        private static void RefreshRefinedRoadColours(ForestRoute path,RoadSurfaceSection[] roads)
        {
            foreach(var section in roads)
            {
                var filter=section.GetComponent<MeshFilter>();var mesh=filter.sharedMesh;
                var vertices=mesh.vertices;var colors=mesh.colors;
                for(int row=0;row<vertices.Length/49;row++)
                {
                    int index=path.NearestIndex(filter.transform.TransformPoint(vertices[row*49+24]));float s=path.distances[index],half=path.halfWidths[index];
                    Vector3 tangent=path.points[Mathf.Min(index+1,path.points.Length-1)]-path.points[Mathf.Max(0,index-1)];tangent.y=0;
                    var right=Vector3.Cross(Vector3.up,tangent.normalized);
                    for(int col=0;col<49;col++)
                    {
                        int v=row*49+col;var p=filter.transform.TransformPoint(vertices[v]);float lateral=Vector3.Dot(p-path.points[index],right);
                        float irregular=(Mathf.PerlinNoise(p.x*0.7f+11,p.z*0.35f)-0.5f)*0.5f;
                        float grass=Ease(half-0.7f,half+1.8f,Mathf.Abs(lateral)+irregular);
                        float gravel=Mathf.Clamp01(0.2f+0.3f*Mathf.PerlinNoise(s*0.09f,lateral*0.5f+13)
                            +Hump(s,31,7,0.3f)+Hump(s,135,10,0.38f));
                        float worn=Mathf.Exp(-Mathf.Pow((Mathf.Abs(lateral)-1.12f)/0.38f,2))*(1-grass);
                        colors[v]=new Color(gravel,grass,worn,1);
                    }
                }
                mesh.colors=colors;EditorUtility.SetDirty(mesh);
            }
        }
    }
}
