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
using MotionCore.Vehicle.Controllers;
using G = TerraDrive.Level02.Editor.MountainPassGeometry;

namespace TerraDrive.Level02.Editor
{
    public static class MountainPassSystems
    {
        static GameObject[] originals;
        public static string PrepareCopy()
        {
            var source=SceneManager.GetSceneByPath("Assets/Scenes/Level01_ForestValley.unity");
            var target=SceneManager.GetSceneByPath(MountainPassBuilder.ScenePath);
            if(!source.isLoaded||!target.isLoaded||EditorApplication.isPlaying)throw new InvalidOperationException("Both maps must be open outside Play Mode.");
            if(target.GetRootGameObjects().Any(x=>x.name=="ExistingVehicleSystems"))throw new InvalidOperationException("Systems already connected; refusing to duplicate.");
            string[] names={"Buggy Vehicle","Main Camera - cockpit only","Buggy_SeatedXR","Buggy motion telemetry - MEMORY ONLY","Buggy input - Keyboard MOZA Auto","Terra Drive - Game Flow"};
            originals=names.Select(name=>source.GetRootGameObjects().Single(x=>x.name==name)).Concat(source.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<WheelSurfaceResponse>(true)).Select(x=>x.gameObject)).ToArray();
            SceneManager.SetActiveScene(source);Selection.objects=originals;
            return "Selected "+originals.Length+" configured source objects. Use Edit/Duplicate, then AcceptCopy.";
        }
        public static string AcceptCopy()
        {
            if(originals==null)
            {
                var src=SceneManager.GetSceneByPath("Assets/Scenes/Level01_ForestValley.unity");
                string[] names={"Buggy Vehicle","Main Camera - cockpit only","Buggy_SeatedXR","Buggy motion telemetry - MEMORY ONLY","Buggy input - Keyboard MOZA Auto","Terra Drive - Game Flow"};
                originals=names.Select(n=>src.GetRootGameObjects().Single(x=>x.name==n&&!Selection.gameObjects.Contains(x))).Concat(src.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<WheelSurfaceResponse>(true)).Where(x=>!Selection.gameObjects.Contains(x.gameObject)).Select(x=>x.gameObject)).ToArray();
            }
            var target=SceneManager.GetSceneByPath(MountainPassBuilder.ScenePath);
            var selected=Selection.gameObjects;
            if(selected.Length!=originals.Length||selected.Any(x=>originals.Contains(x)))throw new InvalidOperationException("Selection must contain only the duplicated systems.");
            var clones=originals.Select(o=>selected.Single(c=>c.name==o.name||c.name.StartsWith(o.name+" (",StringComparison.Ordinal))).ToArray();
            var map=new Dictionary<UnityEngine.Object,UnityEngine.Object>();
            for(int i=0;i<originals.Length;i++){clones[i].name=originals[i].name;Map(originals[i].transform,clones[i].transform,map);}
            var newRoute=target.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<ForestRoute>(true)).Single();
            var newSurfaces=target.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<RoadSurfaceSystem>(true)).Single();
            var source=originals[0].scene;
            map[source.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<ForestRoute>(true)).Single(x=>x.gameObject.activeInHierarchy)]=newRoute;
            map[source.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<RoadSurfaceSystem>(true)).Single(x=>x.gameObject.activeInHierarchy)]=newSurfaces;
            foreach(var clone in clones)foreach(var component in clone.GetComponentsInChildren<Component>(true))
            {
                if(component==null)throw new InvalidOperationException("Missing script in copied configuration.");
                var so=new SerializedObject(component);var p=so.GetIterator();
                while(p.Next(true))if(p.propertyType==SerializedPropertyType.ObjectReference&&p.objectReferenceValue!=null&&map.TryGetValue(p.objectReferenceValue,out var replacement))p.objectReferenceValue=replacement;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            var differences=new List<string>();int compared=0;
            for(int i=0;i<originals.Length;i++)foreach(var original in originals[i].GetComponentsInChildren<Component>(true))
            {
                if(original==null||!map.TryGetValue(original,out var replacement))continue;
                var a=new SerializedObject(original);var b=new SerializedObject(replacement);var p=a.GetIterator();
                while(p.Next(true))
                {
                    if(p.propertyPath.StartsWith("m_Prefab")||p.propertyPath=="m_CorrespondingSourceObject"||p.propertyPath=="m_RootOrder"||p.propertyPath=="m_Father"||p.propertyPath.EndsWith(".m_FileID")||p.propertyType==SerializedPropertyType.Generic)continue;
                    var q=b.FindProperty(p.propertyPath);if(q==null)continue;
                    compared++;
                    if(p.propertyType==SerializedPropertyType.ObjectReference)
                    {var expected=p.objectReferenceValue;if(expected!=null&&map.TryGetValue(expected,out var mapped))expected=mapped;if(q.objectReferenceValue!=expected)differences.Add(original.name+":"+original.GetType().Name+"."+p.propertyPath+" reference differs");}
                    else if(!SerializedProperty.DataEquals(p,q))differences.Add(original.name+":"+original.GetType().Name+"."+p.propertyPath+" value differs");
                }
            }
            Directory.CreateDirectory("Library/MountainPassReview");
            File.WriteAllText("Library/MountainPassReview/configuration-copy-audit.txt","Compared serialized properties: "+compared+"\nDifferences before map-specific positioning:\n"+string.Join("\n",differences));
            if(differences.Count>0)throw new InvalidOperationException("Copy differences require review: "+string.Join(" | ",differences.Take(12)));
            // The complete rigid placement changes only the level's spawn, never the seat/camera offsets.
            var car=clones.SelectMany(x=>x.GetComponentsInChildren<BasicCarController>(true)).Single();
            Vector3 originalPosition=car.transform.position;Quaternion rotation=Quaternion.LookRotation(G.Forward(5))*Quaternion.Inverse(car.transform.rotation);
            float clearance=originalPosition.y-originals[0].scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Terrain>(true)).First(x=>x.gameObject.activeInHierarchy).SampleHeight(originalPosition);
            // Source road lies above its terrain. Preserve the actual source road clearance.
            if(Physics.Raycast(originalPosition+Vector3.up*1.5f,Vector3.down,out var hit,5f,~0,QueryTriggerInteraction.Ignore)&&hit.collider.GetComponent<RoadSurfaceSection>()!=null)clearance=originalPosition.y-hit.point.y;
            clearance=Mathf.Clamp(clearance,.40f,1.25f);
            Vector3 spawn=G.Surface(5,0)+Vector3.up*clearance;
            var group=new GameObject("ExistingVehicleSystems");SceneManager.MoveGameObjectToScene(group,target);
            for(int i=0;i<clones.Length;i++)
            {
                var t=clones[i].transform;var position=spawn+rotation*(t.position-originalPosition);var orientation=rotation*t.rotation;
                t.SetParent(null,true);SceneManager.MoveGameObjectToScene(clones[i],target);t.SetPositionAndRotation(position,orientation);t.SetParent(group.transform,true);
            }
            var finish=group.GetComponentInChildren<RouteFinish>(true);finish.route=newRoute;finish.transform.SetPositionAndRotation(G.Surface(1200,0)+Vector3.up*1.5f,Quaternion.LookRotation(G.Forward(1200)));
            var box=finish.GetComponent<BoxCollider>();box.center=Vector3.zero;box.size=new Vector3(2*G.HalfWidth(1200)+2,5,2);
            var effects=group.GetComponentInChildren<WheelSurfaceResponse>(true);effects.surfaces=newSurfaces;effects.transform.SetParent(newSurfaces.transform,true);
            var selector=car.gameObject.AddComponent<TerraDrive.Input.T16000MDirectionSelector>();selector.enabled=false;
            foreach(var o in target.GetRootGameObjects().Where(x=>x.name=="Main Camera").ToArray())UnityEngine.Object.DestroyImmediate(o);
            var escaped=new List<string>();
            foreach(var c in target.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<Component>(true)))
            {
                if(c==null)continue;var so=new SerializedObject(c);var p=so.GetIterator();
                while(p.Next(true))if(p.propertyType==SerializedPropertyType.ObjectReference)
                {var o=p.objectReferenceValue;GameObject go=o is GameObject g?g:o is Component comp?comp.gameObject:null;if(go!=null&&go.scene.IsValid()&&go.scene!=target)escaped.Add(c.name+"."+p.propertyPath);}
            }
            if(escaped.Count>0)throw new InvalidOperationException("Cross-scene references: "+string.Join(",",escaped));
            SceneManager.SetActiveScene(target);EditorSceneManager.SaveScene(target);
            EditorSceneManager.CloseScene(source,true); // Deliberately discard the temporary source-scene duplication.
            Register();
            return "Copied "+clones.Length+" systems; "+compared+" serialized properties match. Clearance "+clearance.ToString("F3")+" m. No cross-scene references. Source closed without saving.";
        }
        static void Map(Transform a,Transform b,Dictionary<UnityEngine.Object,UnityEngine.Object> map)
        {
            map[a.gameObject]=b.gameObject;var ac=a.GetComponents<Component>();var bc=b.GetComponents<Component>();
            if(ac.Length!=bc.Length||a.childCount!=b.childCount)throw new InvalidOperationException("Hierarchy changed while copying "+a.name);
            for(int i=0;i<ac.Length;i++)if(ac[i]!=null)map[ac[i]]=bc[i];
            for(int i=0;i<a.childCount;i++)Map(a.GetChild(i),b.GetChild(i),map);
        }
        static void Register()
        {
            var catalog=AssetDatabase.LoadAssetAtPath<LevelCatalog>("Assets/TerraDrive/Game/Content/TerraDrive Levels.asset");
            catalog.levels[1].scenePath=MountainPassBuilder.ScenePath;EditorUtility.SetDirty(catalog);
            if(!EditorBuildSettings.scenes.Any(x=>x.path==MountainPassBuilder.ScenePath))EditorBuildSettings.scenes=EditorBuildSettings.scenes.Concat(new[]{new EditorBuildSettingsScene(MountainPassBuilder.ScenePath,true)}).ToArray();
            AssetDatabase.SaveAssets();
        }
    }
}
