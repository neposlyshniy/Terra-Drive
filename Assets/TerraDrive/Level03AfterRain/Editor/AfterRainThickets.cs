using System;
using System.Collections.Generic;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TerraDrive.Level03.Editor
{
    public static class AfterRainThickets
    {
        internal const string RockGroup = "After Rain - forest and road stones";
        private const string AssetFolder = "Assets/TerraDrive/Level03AfterRain/Forest";

        [MenuItem("Terra Drive/Level03/Thicken forest and scatter stones")]
        public static string Apply()
        {
            var terrain = Terrain.activeTerrain;
            var route = Object.FindFirstObjectByType<ForestRoute>();
            var existingTrunks = GameObject.Find("After Rain - roadside trunks");
            var water = Object.FindFirstObjectByType<RoadWaterResistance>();
            if (EditorApplication.isPlayingOrWillChangePlaymode || terrain == null || route == null ||
                terrain.gameObject.scene.path != AfterRainFoundation.ScenePath || terrain.gameObject.scene != route.gameObject.scene ||
                terrain.gameObject.scene.isDirty || existingTrunks == null || water == null || GameObject.Find(RockGroup) != null ||
                terrain.terrainData.treeInstanceCount == 0 || terrain.terrainData.treePrototypes.Length != 3)
                throw new InvalidOperationException("Open the saved, wooded After Rain scene before applying this pass once.");

            var rocks = Enumerable.Range(0,4).Select(i => RockSource((char)('A'+i))).ToArray();
            var data = terrain.terrainData;
            Vector3 origin = terrain.transform.position;
            var layout = new AfterRainLayout(origin, data.size);
            var random = new System.Random(704519);
            var trunks = new Spacing();
            var stones = new Spacing();
            var presets = data.treePrototypes.Select(t => t.prefab.GetComponent<CapsuleCollider>()).ToArray();
            var trees = data.treeInstances.ToList();
            int previous = trees.Count;
            foreach (var tree in trees)
                trunks.Add(Flat(origin + Vector3.Scale(tree.position, data.size)), presets[tree.prototypeIndex].radius * tree.widthScale);
            foreach (var tree in existingTrunks.GetComponentsInChildren<CapsuleCollider>())
                trunks.Add(Flat(tree.bounds.center), tree.radius * Mathf.Max(tree.transform.lossyScale.x,tree.transform.lossyScale.z));

            // Infill the old clearings first. Every candidate is offset and tested against the whole route.
            for (int attempt = 0; attempt < 85000 && trees.Count - previous < 2800; attempt++)
            {
                float station = Range(2, route.Length - 2);
                var center = route.PointAt(station);
                var normal = Right(station);
                float offset = Range(3.4f, 27.5f) * (random.Next(2)==0 ? -1 : 1);
                var p = Flat(center + normal * offset);
                float noise = Mathf.PerlinNoise(p.x*.043f+31,p.y*.043f+64);
                Plant(p, Mathf.Lerp(2.40f,3.50f,noise) * Range(.88f,1.12f), Range(.62f,1.26f));
            }
            // Younger growth fills the gaps between taller stands. Keep it spread over the forest
            // floor so it closes driving gaps without creating a repeated line of trunks at the verge.
            int matureNear = trees.Count;
            for (int attempt = 0; attempt < 68000 && trees.Count - matureNear < 1950; attempt++)
            {
                float station = Range(0, route.Length);
                var near = route.PointAt(station);
                float offset = Range(2.65f,19.5f) * (random.Next(2)==0 ? -1 : 1);
                Vector2 p = Flat(near+Right(station)*offset);
                float spacing = Range(1.70f,2.13f) + .16f*Mathf.PerlinNoise(p.x*.097f+41,p.y*.097f+63);
                Plant(p,spacing,Range(.47f,.86f));
            }
            int closeAdded = trees.Count - previous;
            for (int attempt = 0; attempt < 74000 && trees.Count - previous - closeAdded < 4050; attempt++)
            {
                var p = new Vector2(origin.x + Range(3.5f,data.size.x-3.5f), origin.z + Range(3.5f,data.size.z-3.5f));
                float stand = Mathf.PerlinNoise(p.x*.014f+25,p.y*.014f+91);
                float mixed = Mathf.PerlinNoise(p.x*.038f+51,p.y*.038f+26);
                float spacing = Mathf.Lerp(4.2f,7.9f, .73f*stand+.27f*mixed) * Range(.80f,1.18f);
                Plant(p,spacing,Range(.68f,1.36f));
            }

            var root = new GameObject(RockGroup).transform;
            Undo.RegisterCreatedObjectUndo(root.gameObject,"Scatter After Rain stones");
            var woodland = Child("Woodland stones and boulders", root);
            var shoulders = Child("Shoulder boulders", root);
            var road = Child("Small stones in the road", root);
            var source = rocks[0].Material;
            var instanced = AssetDatabase.LoadAssetAtPath<Material>(AssetFolder+"/Woodland rock.mat");
            if (instanced == null)
            {
                instanced = new Material(source) { name = "Woodland rock", enableInstancing = true };
                AssetDatabase.CreateAsset(instanced,AssetFolder+"/Woodland rock.mat");
            }

            int woodlandCount = 0;
            for (int attempt=0; attempt<6200 && woodlandCount<248; attempt++)
            {
                Vector2 p;
                if (attempt % 5 < 3)
                {
                    var tree = trees[random.Next(trees.Count)];
                    var around = Quaternion.Euler(0,Range(0,360),0) * (Vector3.right*Range(1.0f,5.9f));
                    p = Flat(origin + Vector3.Scale(tree.position,data.size) + around);
                }
                else p = new Vector2(origin.x+Range(8,data.size.x-8),origin.z+Range(8,data.size.z-8));
                float width = attempt%7==0 ? Range(1.65f,2.65f) : Range(.36f,1.55f);
                if (Place(p,width,woodland, rocks[random.Next(rocks.Length)], true, false)) woodlandCount++;
            }

            int shoulderCount=0;
            var previousStation=new[] { -20f, -20f };
            for (float s=12f; s<route.Length-12f; s+=Range(8.5f,18f))
            {
                int side = random.Next(2);
                if(s-previousStation[side]<14f||AfterRainLayout.TreeGateStations.Any(g=>Mathf.Abs(g-s)<7f)) continue;
                float width=Range(.63f,1.92f);
                var p=Flat(route.PointAt(s)+Right(s)*(side==0?-1:1)*(AfterRainLayout.HalfWidth(s)+width*.5f+Range(.50f,1.6f)));
                if(!Place(p,width,shoulders,rocks[random.Next(rocks.Length)],true,false)) continue;
                previousStation[side]=s;
                shoulderCount++;
            }

            int roadCount=0, physical=0;
            for (float s=16f; s<route.Length-14 && roadCount<90; s+=Range(2.9f,8.8f))
            {
                if (AfterRainLayout.TreeGateStations.Any(g=>Mathf.Abs(g-s)<6f)) continue;
                float edge=AfterRainLayout.HalfWidth(s);
                float lateral=(random.Next(2)==0?-1f:1f) * Range(.29f,Mathf.Min(edge-.20f,1.52f));
                bool touch = physical<18 && random.NextDouble()<.29 && Mathf.Abs(lateral)>.65f;
                float width = touch ? Range(.26f,.43f) : Range(.095f,.29f);
                var p=Flat(route.PointAt(s)+Right(s)*lateral);
                if (!Place(p,width,road,rocks[random.Next(rocks.Length)],touch,true)) continue;
                roadCount++;
                if(touch)physical++;
            }

            Undo.RegisterCompleteObjectUndo(data,"Infill forest tree instances");
            data.SetTreeInstances(trees.ToArray(), true);
            terrain.Flush();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
            EditorSceneManager.SaveScene(terrain.gameObject.scene);
            return $"Trees {previous} -> {trees.Count} (+{closeAdded} in near stands), plus original roadside trunks. Stones {woodlandCount} woodland, {shoulderCount} shoulder, {roadCount} roadway ({physical} collidable).";

            float Range(float lo,float hi) => Mathf.Lerp(lo,hi,(float)random.NextDouble());
            Vector3 Right(float s) => Vector3.Cross(Vector3.up,route.PointAt(s+1f)-route.PointAt(s-1f)).normalized;
            float Ground(Vector2 p) => terrain.SampleHeight(new Vector3(p.x,0,p.y))+origin.y;
            bool InTerrain(Vector2 p) => p.x>origin.x+2 && p.x<origin.x+data.size.x-2 && p.y>origin.z+2 && p.y<origin.z+data.size.z-2;

            void Plant(Vector2 point,float separation,float size)
            {
                if(!InTerrain(point)||!trunks.Clear(point,separation,0)) return;
                float x=(point.x-origin.x)/data.size.x,z=(point.y-origin.z)/data.size.z;
                if(data.GetSteepness(x,z)>33f)return;
                int variant=random.Next(3);
                float spread=size*Range(.89f,1.12f);
                float radius=presets[variant].radius*spread;
                if(layout.Project(point,out float s,out float lateral)&&Mathf.Abs(lateral)<AfterRainLayout.HalfWidth(s)+.98f+radius) return;
                trunks.Add(point,radius);
                byte tint=(byte)random.Next(224,255);
                trees.Add(new TreeInstance { position=new Vector3(x,0,z),prototypeIndex=variant, rotation=Range(0,2*Mathf.PI),
                    widthScale=spread,heightScale=size*Range(.91f,1.20f), color=new Color32(tint,255,(byte)(tint+1),255),lightmapColor=Color.white });
            }

            bool Place(Vector2 point,float width,Transform parent,Rock model,bool solid,bool onRoad)
            {
                float radius=width*.51f;
                if(!InTerrain(point)||!stones.Clear(point,onRoad?1.5f:.80f,radius)||!trunks.Clear(point,.16f,radius))return false;
                bool projected=layout.Project(point,out float s,out float lateral);
                if(onRoad && (!projected || Mathf.Abs(lateral)+radius>AfterRainLayout.HalfWidth(s)-.06f))return false;
                if(!onRoad && projected && Mathf.Abs(lateral)-radius<AfterRainLayout.HalfWidth(s)+.31f)return false;
                float ground=Ground(point);
                float minimum=ground;
                for (int i=0;i<7;i++)
                {
                    float angle=i*2*Mathf.PI/7f;
                    Vector2 sample=point+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius*.63f;
                    float y=Ground(sample);
                    minimum=Mathf.Min(minimum,y);
                    if(onRoad&&water.DepthAt(new Vector3(sample.x,y-.012f,sample.y))>.001f)return false;
                }
                if(onRoad&&water.DepthAt(new Vector3(point.x,ground-.012f,point.y))>.001f)return false;

                Bounds bounds=model.Mesh.bounds;
                float uniform=width/Mathf.Max(bounds.size.x,bounds.size.z);
                float maxExposure=onRoad?(solid?Range(.032f,.061f):Range(.026f,.051f)):bounds.size.y*uniform*Range(.56f,.84f);
                float yScale=onRoad ? Mathf.Max(uniform*.56f,(ground-minimum+maxExposure+.026f)/bounds.size.y) : uniform;
                float top=onRoad?ground+maxExposure:Mathf.Min(ground+maxExposure,minimum+bounds.size.y*yScale*.91f);
                if(top<ground+(onRoad?.015f:.07f))return false;
                var rock=new GameObject(onRoad?(solid?"Embedded wheel stone":"Surface gravel"):(parent==shoulders?"Shoulder stone":"Woodland stone"));
                rock.transform.SetParent(parent,false);
                var rotation=Quaternion.Euler(0,Range(0,360),0);
                var scale=new Vector3(uniform,yScale,uniform);
                // Anchor the actual mesh bounds into the terrain, including along the downhill side.
                var anchor=new Vector3(point.x,top,point.y)-rotation*Vector3.Scale(new Vector3(bounds.center.x,bounds.max.y,bounds.center.z),scale);
                rock.transform.SetPositionAndRotation(anchor,rotation);
                rock.transform.localScale=scale;
                rock.AddComponent<MeshFilter>().sharedMesh=model.Mesh;
                var renderer=rock.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=instanced;
                renderer.shadowCastingMode=width>.85f?ShadowCastingMode.On:ShadowCastingMode.Off;
                var lod=rock.AddComponent<LODGroup>();
                lod.SetLODs(new[]{new LOD(onRoad?.008f:.021f,new Renderer[]{renderer})});
                lod.RecalculateBounds();
                if (solid&&onRoad)
                {
                    var collision=rock.AddComponent<MeshCollider>();
                    collision.sharedMesh=model.Mesh;
                }
                else if(solid&&width>.48f)
                {
                    var collision=rock.AddComponent<BoxCollider>();
                    collision.center=bounds.center;
                    collision.size=Vector3.Scale(bounds.size,new Vector3(.67f,.84f,.66f));
                }
                stones.Add(point,radius);
                return true;
            }
        }

        private static Transform Child(string name,Transform parent)
        {
            var child=new GameObject(name).transform;
            child.SetParent(parent,false);
            return child;
        }

        private static Rock RockSource(char suffix)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_"+suffix+".prefab");
            if(prefab==null)throw new InvalidOperationException("Missing woodland rock "+suffix);
            var filter=prefab.GetComponentInChildren<MeshFilter>();
            return new Rock(filter.sharedMesh,filter.GetComponent<MeshRenderer>().sharedMaterial);
        }

        private static Vector2 Flat(Vector3 p) => new(p.x,p.z);

        private readonly struct Rock
        {
            internal readonly Mesh Mesh;
            internal readonly Material Material;
            internal Rock(Mesh mesh,Material material){Mesh=mesh;Material=material;}
        }

        private sealed class Spacing
        {
            private const float CellSize=5f;
            private readonly Dictionary<Vector2Int,List<(Vector2 center,float radius)>> cells=new();
            private static Vector2Int Cell(Vector2 p)=>new(Mathf.FloorToInt(p.x/CellSize),Mathf.FloorToInt(p.y/CellSize));
            internal void Add(Vector2 p,float radius)
            {
                var key=Cell(p);
                if(!cells.TryGetValue(key,out var bucket))cells.Add(key,bucket=new List<(Vector2,float)>());
                bucket.Add((p,radius));
            }
            internal bool Clear(Vector2 p,float distance,float radius)
            {
                var key=Cell(p);
                int offset=Mathf.CeilToInt((distance+radius+1.5f)/CellSize);
                for(int z=-offset;z<=offset;z++)for(int x=-offset;x<=offset;x++)
                {
                    if(!cells.TryGetValue(key+new Vector2Int(x,z),out var bucket))continue;
                    foreach(var item in bucket)
                    {
                        float radiusSum=distance+radius+item.radius;
                        if((item.center-p).sqrMagnitude<radiusSum*radiusSum)return false;
                    }
                }
                return true;
            }
        }
    }
}
