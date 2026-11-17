using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using TerraDrive.Environment;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionSurvey
    {
        public const string Review="Library/Level02Completion",Folder="Assets/TerraDrive/Level02MountainPass/Completion";
        public static string BaselineFile(string name)=>File.Exists(Review+"/"+name)?Review+"/"+name:Folder+"/Review~/Baseline/"+name;
        public static Terrain Terrain=>Object.FindFirstObjectByType<Terrain>();
        public static ForestRoute Route=>Object.FindObjectsByType<ForestRoute>(FindObjectsSortMode.None).Single(r=>r.name.StartsWith("Route -"));
        public static string PathOf(Transform t)=>AnimationUtility.CalculateTransformPath(t,null);
        static string Hash(byte[] bytes){using var h=SHA256.Create();return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");}
        public static string MeshHash(Mesh m)
        {
            using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
            foreach(var v in m.vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);}foreach(int n in m.triangles)w.Write(n);
            foreach(var v in m.normals){w.Write(v.x);w.Write(v.y);w.Write(v.z);}foreach(var v in m.uv){w.Write(v.x);w.Write(v.y);}
            return Hash(stream.ToArray());
        }
        public static Dictionary<string,string> Protected()
        {
            var result=new Dictionary<string,string>();
            var foundation=GameObject.Find("Mountain Pass - authored foundation").transform;
            foreach(var group in new[]{"Road - continuous collidable ribbon","Technical obstacles - 112 stones and 3 fallen logs","RouteMarkers - editable station posts","StartArea - station 0000","FinishArea - line 1200 - runout to 1245"})
            {
                var root=foundation.Find(group);if(root==null)throw new Exception("Missing protected root "+group);
                foreach(var t in root.GetComponentsInChildren<Transform>(true))
                {
                    string path=PathOf(t);result[path+"/transform"]=JsonConvert.SerializeObject(new{p=new[]{t.position.x,t.position.y,t.position.z},q=new[]{t.rotation.x,t.rotation.y,t.rotation.z,t.rotation.w},s=new[]{t.localScale.x,t.localScale.y,t.localScale.z}});
                    foreach(var m in t.GetComponents<MeshFilter>())result[path+"/mesh"]=MeshHash(m.sharedMesh);
                    foreach(var m in t.GetComponents<Collider>())result[path+"/collider/"+m.GetType().Name]=EditorJsonUtility.ToJson(m);
                    foreach(var r in t.GetComponents<MeshRenderer>())result[path+"/materials"]=string.Join("|",r.sharedMaterials.Select(AssetDatabase.GetAssetPath));
                }
            }
            result["route"]=JsonUtility.ToJson(Route);
            foreach(var p in new[]{"Assets/CharacterController/Prefabs/Buggy_Vehicle.prefab","Assets/Scenes/Level01_ForestValley.unity","Assets/CharacterController/Scripts/Controllers/BasicCarController.cs","Assets/CharacterController/Scripts/Core/VehicleControllerBase.cs","Assets/TerraDrive/Game/RouteFinish.cs","Assets/TerraDrive/Game/VehicleMenuStop.cs","Assets/TerraDrive/Game/GameSave.cs","Assets/TerraDrive/Hardware/Resources/Simulator Controls.asset"})result[p]=Hash(File.ReadAllBytes(p));
            return result;
        }
        public static string Baseline()
        {
            if(EditorApplication.isPlaying||UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)throw new Exception("Save pending edits and stop Play.");
            Directory.CreateDirectory(Review);
            if(File.Exists(BaselineFile("protected-before.json")))return "Baseline already exists; retained";
            File.WriteAllText(Review+"/protected-before.json",JsonConvert.SerializeObject(Protected(),Formatting.Indented));
            File.Copy("Assets/Scenes/Level02_MountainPass.unity",Review+"/Level02-before.unity");
            var td=Terrain.terrainData;File.Copy(AssetDatabase.GetAssetPath(td),Review+"/Terrain-before.asset");
            using(var w=new BinaryWriter(File.Create(Review+"/heights-before.bin"))){w.Write(td.heightmapResolution);foreach(float v in td.GetHeights(0,0,td.heightmapResolution,td.heightmapResolution))w.Write(v);}
            using(var w=new BinaryWriter(File.Create(Review+"/alpha-before.bin"))){w.Write(td.alphamapResolution);w.Write(td.alphamapLayers);foreach(float v in td.GetAlphamaps(0,0,td.alphamapWidth,td.alphamapHeight))w.Write(v);}
            var snapshot=new{origin=Terrain.transform.position.ToString(),size=td.size.ToString(),td.heightmapResolution,materials=td.terrainLayers.Select(AssetDatabase.GetAssetPath).ToArray(),terrainMaterial=AssetDatabase.GetAssetPath(Terrain.materialTemplate),roads=Route.points.Length,Route.Length};
            File.WriteAllText(Review+"/map-before.json",JsonConvert.SerializeObject(snapshot,Formatting.Indented));return "Protected road/obstacles/start/finish and terrain baseline saved";
        }
        static string Normalize(string json)=>System.Text.RegularExpressions.Regex.Replace(json,"\"instanceID\":-?[0-9]+","\"instanceID\":0");
        public static string Verify()
        {
            Directory.CreateDirectory(Review);TerraDrive.Level02.Editor.MountainPassGeometry.Design();
            var before=JsonConvert.DeserializeObject<Dictionary<string,string>>(File.ReadAllText(BaselineFile("protected-before.json")));var after=Protected();
            var differences=before.Keys.Union(after.Keys).Where(k=>!before.ContainsKey(k)||!after.ContainsKey(k)||Normalize(before[k])!=Normalize(after[k])).ToArray();
            using var reader=new BinaryReader(File.OpenRead(BaselineFile("heights-before.bin")));int n=reader.ReadInt32();var h=Terrain.terrainData.GetHeights(0,0,n,n);int changed=0,outside=0,road=0;float raise=0;
            for(int z=0;z<n;z++)for(int x=0;x<n;x++)
            {float old=reader.ReadSingle();if(old==h[z,x])continue;changed++;var p=new Vector3(-500+x*1000f/(n-1),0,-500+z*1000f/(n-1));if(!CompletionMountains.InArea(p))outside++;if(TerraDrive.Level02.Editor.MountainPassGeometry.Project(p).distance<35)road++;raise=Mathf.Max(raise,(h[z,x]-old)*280);}
            var report=new{status=differences.Length==0&&outside==0&&road==0?"PASS":"FAIL",protectedEntries=before.Count,differences,terrainChangedSamples=changed,terrainChangesOutsideLocalMountainArea=outside,terrainChangesWithin35mOfMainRoad=road,maximumRaise=raise,terrainSize=Terrain.terrainData.size.ToString()};
            var json=JsonConvert.SerializeObject(report,Formatting.Indented);File.WriteAllText(Review+"/preservation.json",json);return json;
        }
        public static string Capture(string name,Vector3 eye,Vector3 target,float ortho=0)
        {
            Directory.CreateDirectory(Review);string old=TerraDrive.Level02.Editor.MountainPassReview.Capture(name,eye,target,ortho);string file=Review+"/"+name+".png";File.Copy(old,file,true);return Path.GetFullPath(file);
        }
    }
}
