using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Bakes a meandering creek using the existing RoadPuddle depth/provider model.
    /// Water animation is visual only. The road and its height profile are never carved.</summary>
    public static class MountainCreekArt
    {
        static Vector3 origin,across,along;static float waterY;static Terrain terrain;static TerrainData baseline;
        static Transform root;static Material waterMaterial;
        static readonly RaycastHit[] hits=new RaycastHit[64];
        public static float Centre(float u)=>2.4f*Mathf.Sin(u*.105f)+.75f*Mathf.Sin(u*.23f);
        public static float Half(float u)=>1.55f+.22f*Mathf.Sin(u*.075f+1.7f)+.10f*Mathf.Sin(u*.31f);
        static float Level(float u)=>waterY;
        static Vector3 World(float x,float u,float y)=>origin+across*x+along*u+Vector3.up*(y-origin.y);
        static Vector2 Local(Vector3 p){var d=p-origin;return new Vector2(Vector3.Dot(d,across),Vector3.Dot(d,along));}
        public static float WetWeight(Vector3 p)
        {var q=Local(p);float d=Mathf.Abs(q.x-Centre(q.y));return (1-G.Smooth(Half(q.y)+.5f,Half(q.y)+6,d))*(1-G.Smooth(53,64,Mathf.Abs(q.y)));}
        static float RoadDistance(Vector3 p,out float half)
        {var q=G.Project(p);half=G.HalfWidth(q.station);return q.distance;}
        public static void Build()
        {
            G.Design();terrain=MountainSurfaceArt.Terrain;origin=MountainSurfaceArt.Route.PointAt(G.Ford);across=G.Forward(G.Ford);along=G.Right(G.Ford);waterY=origin.y+.055f;
            string path=MountainSurfaceArt.Baselines+"/TerrainBeforeSurfaces.asset";baseline=AssetDatabase.LoadAssetAtPath<TerrainData>(path);
            if(baseline==null){baseline=UnityEngine.Object.Instantiate(terrain.terrainData);AssetDatabase.CreateAsset(baseline,path);}
            RestoreSourceStones();CarveOutsideRoad();
            var surfaces=MountainSurfaceArt.Foundation.GetComponentInChildren<RoadSurfaceSystem>();
            var previous=surfaces.transform.Find("Creek - curved channel and banks");if(previous!=null)UnityEngine.Object.DestroyImmediate(previous.gameObject);
            root=new GameObject("Creek - curved channel and banks").transform;root.SetParent(surfaces.transform,false);
            var water=new Material(Shader.Find("Terra Drive/Level02/Shallow Stream")){name="Shallow flowing mountain creek",enableInstancing=true};water.SetColor("_WaterColor",new Color(.36f,.49f,.50f,.95f));water.SetTexture("_FlowNormal",MountainSurfaceArt.Tex("Assets/Phantom Studios/AURW/Resources/Textures/WaterStream.png"));waterMaterial=MountainSurfaceArt.Save(water,MountainSurfaceArt.Root+"/Materials/Flowing Creek.mat");
            BuildBed();PlaceBankStones();Physics.SyncTransforms();
            var original=surfaces.GetComponentsInChildren<RoadPuddle>(true).First(p=>p.transform.parent!=root);original.name="Ford - existing shallow-water provider";
            for(int k=-3;k<=3;k++)
            {
                float u=k*16;var puddle=k==0?original:new GameObject("Creek reach "+k).AddComponent<RoadPuddle>();
                if(k!=0)puddle.transform.SetParent(root,false);puddle.transform.SetPositionAndRotation(World(Centre(u),u,Level(u)),Quaternion.LookRotation(along));puddle.transform.localScale=Vector3.one;
                // Adjacent coplanar reaches meet exactly, without doubled transparency.
                puddle.surveyRadii=new Vector2(7.5f,8f);puddle.desiredDepth=.055f;BakeReach(puddle,u,k);
            }
            surfaces.CollectPatches();
        }
        // Keep repeated bakes from accumulating the bank-height adjustment on existing stones.
        static void RestoreSourceStones()
        {
            var obstacles=MountainSurfaceArt.Foundation.Cast<Transform>().FirstOrDefault(t=>t.name.StartsWith("Technical obstacles -"));if(obstacles==null)return;
            string path=MountainSurfaceArt.Baselines+"/CreekSourceStones.json";
            Dictionary<string,float[]> positions;
            if(File.Exists(path))positions=Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string,float[]>>(File.ReadAllText(path));
            else
            {
                positions=new Dictionary<string,float[]>();string backup=MountainSurfaceAudit.Review+"/Level02-before.unity";
                string yaml=File.Exists(backup)?File.ReadAllText(backup):null;
                foreach(Transform stone in obstacles)
                {
                    string id=GlobalObjectId.GetGlobalObjectIdSlow(stone).targetObjectId.ToString();var p=stone.localPosition;
                    if(yaml!=null)
                    {
                        var match=Regex.Match(yaml,@"--- !u!4 &"+id+@"\r?\nTransform:(?:(?!---).)*?m_LocalPosition: \{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}",RegexOptions.Singleline);
                        if(!match.Success)throw new InvalidOperationException("Missing original stone transform "+id);
                        p=new Vector3(float.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),float.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),float.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture));
                    }
                    positions[id]=new[]{p.x,p.y,p.z};
                }
                File.WriteAllText(path,Newtonsoft.Json.JsonConvert.SerializeObject(positions,Newtonsoft.Json.Formatting.Indented));AssetDatabase.ImportAsset(path);
            }
            foreach(Transform stone in obstacles)if(positions.TryGetValue(GlobalObjectId.GetGlobalObjectIdSlow(stone).targetObjectId.ToString(),out var v))stone.localPosition=new Vector3(v[0],v[1],v[2]);
        }
        static void CarveOutsideRoad()
        {
            int n=baseline.heightmapResolution;var h=baseline.GetHeights(0,0,n,n);float cell=baseline.size.x/(n-1);var start=terrain.transform.position;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {
                var p=new Vector3(start.x+x*cell,0,start.z+z*cell);var q=Local(p);if(Mathf.Abs(q.y)>66||Mathf.Abs(q.x)>14)continue;
                float distance=RoadDistance(p,out var half);if(distance<half+1.4f)continue;
                float d=Mathf.Abs(q.x-Centre(q.y));float width=Half(q.y);float weight=(1-G.Smooth(width+.4f,width+5,d))*(1-G.Smooth(54,65,Mathf.Abs(q.y)))*G.Smooth(half+1.4f,half+3.2f,distance);
                float bed=Level(q.y)-.19f+.028f*Mathf.Sin(q.y*.71f+q.x*1.9f);
                float shore=Mathf.Pow(Mathf.Max(0,d-width)/4f,1.25f)*.65f;
                h[z,x]=Mathf.Lerp(h[z,x],(bed+shore-start.y)/baseline.size.y,weight);
            }
            terrain.terrainData.SetHeights(0,0,h);EditorUtility.SetDirty(terrain.terrainData);
            // Re-seat existing off-road boulders affected by the small local bank edit.
            var obstacles=MountainSurfaceArt.Foundation.Cast<Transform>().FirstOrDefault(t=>t.name.StartsWith("Technical obstacles -"));
            if(obstacles!=null)foreach(Transform stone in obstacles)
            {
                var renderer=stone.GetComponent<Renderer>();if(renderer==null)continue;var p=renderer.bounds.center;var q=Local(p);
                if(Mathf.Abs(q.y)>65||Mathf.Abs(q.x)>14)continue;if(RoadDistance(p,out var half)<=half+.8f)continue;
                float old=baseline.GetInterpolatedHeight((p.x-start.x)/baseline.size.x,(p.z-start.z)/baseline.size.z)+start.y;
                stone.position+=Vector3.up*(terrain.SampleHeight(p)+start.y-old);
            }
        }
        static void BuildBed()
        {
            const int rows=225,cols=19;var vertices=new Vector3[rows*cols];var uv=new Vector2[vertices.Length];var keep=new bool[vertices.Length];
            for(int r=0;r<rows;r++)for(int c=0;c<cols;c++)
            {
                float u=-56+r*.5f,t=c/(float)(cols-1)*2-1,x=Centre(u)+t*(Half(u)+2.2f);int i=r*cols+c;var p=World(x,u,0);float y=terrain.SampleHeight(p)+terrain.transform.position.y+.014f;
                p.y=y;vertices[i]=p;uv[i]=new Vector2(p.x,p.z);keep[i]=RoadDistance(p,out var half)>half+1.25f;
            }
            var triangles=new List<int>();for(int r=0;r<rows-1;r++)for(int c=0;c<cols-1;c++)
            {int a=r*cols+c,b=a+cols;if(keep[a]&&keep[b]&&keep[a+1]){triangles.Add(a);triangles.Add(b);triangles.Add(a+1);}if(keep[a+1]&&keep[b]&&keep[b+1]){triangles.Add(a+1);triangles.Add(b);triangles.Add(b+1);}}
            // World-space axes are road-forward then stream-forward: reverse the strip winding.
            for(int i=0;i<triangles.Count;i+=3){int swap=triangles[i+1];triangles[i+1]=triangles[i+2];triangles[i+2]=swap;}
            var mesh=new Mesh{name="Curved creek gravel bed",vertices=vertices,uv=uv,triangles=triangles.ToArray()};mesh.RecalculateNormals();mesh.RecalculateBounds();mesh=MountainSurfaceArt.Save(mesh,MountainSurfaceArt.Root+"/Meshes/Creek Bed.asset");
            var go=new GameObject("Gravel banks - same visible and collision mesh");go.transform.SetParent(root,false);go.isStatic=true;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(MountainSurfaceArt.Root+"/Materials/Creek Gravel.mat");go.AddComponent<MeshCollider>().sharedMesh=mesh;go.AddComponent<RoadSurfaceSection>().surface=GroundSurfaceKind.Rock;
        }
        static void PlaceBankStones()
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_C.prefab");var filter=prefab.GetComponentsInChildren<MeshFilter>(true).First();var mesh=filter.sharedMesh;
            foreach(float u in new float[]{-52,-45,-38,-31,-22,-14,14,21,29,36,44,51})
            foreach(int side in new[]{-1,1})
            {
                float x=Centre(u)+side*(Half(u)+.25f);var p=World(x,u,0);float y=terrain.SampleHeight(p);if(RoadDistance(p,out var half)<half+1.3f)continue;
                var go=new GameObject($"Creek bank stone {u:F0} {side}");go.transform.SetParent(root,false);go.isStatic=true;var size=new Vector3(.7f+.2f*Mathf.Abs(Mathf.Sin(u)),.44f,.8f);var scale=new Vector3(size.x/mesh.bounds.size.x,size.y/mesh.bounds.size.y,size.z/mesh.bounds.size.z);var rotation=Quaternion.Euler(0,u*11,0);
                go.transform.localScale=scale;go.transform.rotation=rotation;p.y=y-.25f;go.transform.position=p-rotation*Vector3.Scale(mesh.bounds.min,scale);go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterials=filter.GetComponent<Renderer>().sharedMaterials;go.AddComponent<MeshCollider>().sharedMesh=mesh;go.AddComponent<RoadSurfaceSection>().surface=GroundSurfaceKind.Rock;
            }
        }
        static float Ground(Vector3 p)
        {
            int n=Physics.RaycastNonAlloc(p+Vector3.up*15,Vector3.down,hits,35,~0,QueryTriggerInteraction.Ignore);float y=terrain.SampleHeight(p)+terrain.transform.position.y;
            for(int i=0;i<n;i++)if(hits[i].collider is TerrainCollider||hits[i].collider.GetComponent<RoadSurfaceSection>()!=null)y=Mathf.Max(y,hits[i].point.y);return y;
        }
        static void BakeReach(RoadPuddle puddle,float centreU,int index)
        {
            const int cols=41,rows=49;var values=new float[cols*rows];var vertices=new Vector3[values.Length];
            for(int z=0;z<rows;z++)for(int x=0;x<cols;x++)
            {
                int i=z*cols+x;var p=new Vector3((x/(float)(cols-1)*2-1)*puddle.surveyRadii.x,0,(z/(float)(rows-1)*2-1)*puddle.surveyRadii.y);vertices[i]=p;var world=puddle.transform.TransformPoint(p);var q=Local(world);
                float shape=(Half(q.y)-Mathf.Abs(q.x-Centre(q.y)))*.12f;values[i]=Mathf.Min(puddle.transform.position.y-Ground(world),shape);
            }
            var output=new List<Vector3>();var colors=new List<Color>();var uv=new List<Vector2>();var tris=new List<int>();
            for(int z=0;z<rows-1;z++)for(int x=0;x<cols-1;x++){int a=z*cols+x,b=a+cols;Clip(a,b,a+1);Clip(a+1,b,b+1);}
            void Clip(int a,int b,int c)
            {
                var source=new List<(Vector3 p,float d)>{(vertices[a],values[a]),(vertices[b],values[b]),(vertices[c],values[c])};var clipped=new List<(Vector3 p,float d)>();
                for(int i=0;i<3;i++){var start=source[i];var end=source[(i+1)%3];bool inside=start.d>.0005f,next=end.d>.0005f;if(inside)clipped.Add(start);if(inside!=next){float t=(.0005f-start.d)/(end.d-start.d);clipped.Add((Vector3.Lerp(start.p,end.p,t),.0005f));}}
                if(clipped.Count<3)return;int first=output.Count;foreach(var v in clipped){output.Add(v.p);colors.Add(new Color(1,1,1,Mathf.Clamp01(v.d/.055f)));var q=Local(puddle.transform.TransformPoint(v.p));uv.Add(new Vector2(q.x,q.y));}for(int i=1;i<clipped.Count-1;i++){tris.Add(first);tris.Add(first+i);tris.Add(first+i+1);}
            }
            var mesh=new Mesh{name="Creek water reach "+index};mesh.SetVertices(output);mesh.SetColors(colors);mesh.SetUVs(0,uv);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();mesh=MountainSurfaceArt.Save(mesh,MountainSurfaceArt.Root+"/Meshes/Creek Reach "+index+".asset");
            puddle.GetComponent<MeshFilter>().sharedMesh=mesh;puddle.GetComponent<MeshRenderer>().sharedMaterial=waterMaterial;puddle.SetBakedDepths(cols,rows,puddle.surveyRadii,values);EditorUtility.SetDirty(puddle);
        }
    }
}
