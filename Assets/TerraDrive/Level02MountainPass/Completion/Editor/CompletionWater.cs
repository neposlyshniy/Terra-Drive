using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Environment;
using MotionCore.Vehicle.Controllers;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionWater
    {
        public static string Build()
        {
            if(GameObject.Find("Level02 hydrodynamic resistance")!=null)return "Hydrodynamic resistance already configured";
            G.Design();var river=G.At(G.Ford);var across=G.Forward(G.Ford);var along=G.Right(G.Ford);
            var system=Object.FindFirstObjectByType<RoadSurfaceSystem>();int count=0;
            foreach(var puddle in system.GetComponentsInChildren<RoadPuddle>(true).Where(p=>p.name.StartsWith("Creek reach")||p.name.StartsWith("Ford -")))
            {
                puddle.transform.position+=Vector3.up*.105f;puddle.desiredDepth=.16f;
                CompletionRoads.BakePuddle(puddle,AssetDatabase.LoadAssetAtPath<Material>("Assets/TerraDrive/Level02MountainPass/SurfaceArt/Materials/Flowing Creek.mat"),"Meshes/Deeper "+puddle.name+".asset",world=>
                {
                    var d=world-river;float u=Vector3.Dot(d,along),x=Vector3.Dot(d,across);
                    return (TerraDrive.Level02.Editor.MountainCreekArt.Half(u)-Mathf.Abs(x-TerraDrive.Level02.Editor.MountainCreekArt.Centre(u)))*.16f;
                });count++;
            }
            system.CollectPatches();system.hydrodynamicWater=true;
            var go=new GameObject("Level02 hydrodynamic resistance");go.transform.SetParent(CompletionRoads.Root!=null?CompletionRoads.Root:GameObject.Find(CompletionRoads.RootName).transform,false);
            var drag=go.AddComponent<RoadWaterResistance>();drag.body=Object.FindFirstObjectByType<BasicCarController>().GetComponent<Rigidbody>();drag.waters=system.GetComponentsInChildren<RoadPuddle>(true);
            EditorSceneManager.MarkSceneDirty(go.scene);AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(go.scene);return count+" existing creek reaches retain the same ground and gain depth-aware water resistance";
        }
    }
}
