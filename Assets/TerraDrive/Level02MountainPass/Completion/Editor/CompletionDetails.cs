using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using TerraDrive.Environment;
using Object=UnityEngine.Object;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionDetails
    {
        public static string Build()
        {
            var root=GameObject.Find(CompletionRoads.RootName).transform;if(root.Find("Trail roots and natural rock margins")!=null)return "Details already placed";
            var group=CompletionRoads.Group("Trail roots and natural rock margins",root);
            var rock=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Polyeler/EssentialNaturePack/Prefabs/Rock_C.prefab");var source=rock.GetComponentsInChildren<MeshFilter>(true).First();
            var branches=Object.FindObjectsByType<MountainAlternateRoute>(FindObjectsSortMode.None);int count=0;
            foreach(var path in branches)
            {
                for(float s=28;s<path.Length-25;s+=17)
                {
                    int n=(int)s;float side=n%2==0?1.9f:-1.9f;var p=CompletionRoads.Surface(path,s,side);var go=CompletionRoads.Group("Shoulder stone "+path.routeLabel[0]+" "+n,group).gameObject;
                    var size=new Vector3(.45f,.14f,.52f);go.transform.localScale=new Vector3(size.x/source.sharedMesh.bounds.size.x,size.y/source.sharedMesh.bounds.size.y,size.z/source.sharedMesh.bounds.size.z);go.transform.rotation=Quaternion.Euler(0,n*17,0);go.transform.position=p-go.transform.TransformVector(source.sharedMesh.bounds.min)-Vector3.up*.04f;
                    go.isStatic=true;go.AddComponent<MeshFilter>().sharedMesh=source.sharedMesh;go.AddComponent<MeshRenderer>().sharedMaterials=source.GetComponent<MeshRenderer>().sharedMaterials;go.AddComponent<MeshCollider>().sharedMesh=source.sharedMesh;go.AddComponent<RoadSurfaceSection>().surface=GroundSurfaceKind.Rock;count++;
                }
                if(!path.heavyMud)for(float s=38;s<path.Length-30;s+=36)
                {
                    var p=CompletionRoads.Surface(path,s,0);var right=Vector3.Cross(Vector3.up,CompletionRoads.Forward(path,s));var log=GameObject.CreatePrimitive(PrimitiveType.Cylinder);log.name="Low exposed root "+(int)s;log.transform.SetParent(group,false);log.transform.SetPositionAndRotation(p+Vector3.up*.015f,Quaternion.FromToRotation(Vector3.up,right));log.transform.localScale=new Vector3(.11f,1.1f,.11f);log.GetComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(CompletionSurvey.Folder+"/Materials/Trail wood.mat");log.AddComponent<RoadSurfaceSection>().surface=GroundSurfaceKind.DryEarth;
                }
            }
            // Off-road boulder clusters make the distant safety perimeter read as natural terrain.
            var rnd=new System.Random(713);for(int attempt=0,placed=0;attempt<3000&&placed<100;attempt++)
            {
                var p=new Vector3((float)rnd.NextDouble()*700-350,0,(float)rnd.NextDouble()*700-350);float d=CompletionForest.DistanceToRoad(p);if(d<39||d>53)continue;float slope=CompletionSurvey.Terrain.terrainData.GetSteepness((p.x+500)/1000,(p.z+500)/1000);if(slope>40)continue;
                p.y=CompletionSurvey.Terrain.SampleHeight(p);var go=CompletionRoads.Group("Outer boulder "+placed++,group).gameObject;go.isStatic=true;go.transform.position=p;go.transform.rotation=Quaternion.Euler(0,rnd.Next(360),0);var size=new Vector3(2.5f+(float)rnd.NextDouble()*2,1.9f,2.6f);go.transform.localScale=new Vector3(size.x/source.sharedMesh.bounds.size.x,size.y/source.sharedMesh.bounds.size.y,size.z/source.sharedMesh.bounds.size.z);go.transform.position-=go.transform.TransformVector(source.sharedMesh.bounds.min);go.transform.position-=Vector3.up*.45f;go.AddComponent<MeshFilter>().sharedMesh=source.sharedMesh;go.AddComponent<MeshRenderer>().sharedMaterials=source.GetComponent<MeshRenderer>().sharedMaterials;var box=go.AddComponent<BoxCollider>();box.center=source.sharedMesh.bounds.center;box.size=source.sharedMesh.bounds.size*.9f;
            }
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);EditorSceneManager.SaveScene(root.gameObject.scene);return count+" branch stones, low roots and 100 off-road boulders placed";
        }
    }
}
