using System;
using System.Linq;
using TerraDrive.Environment;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    public static partial class ForestValleyValidation
    {
        public static string RefinementReport {get;private set;}="Not inspected";
        public static string BoundaryCollisionReport {get;private set;}="Not run";
        private static Rigidbody[] boundaryProbes;
        private static BoxCollider[] testedBarriers;
        private static Vector3[] barrierInward;
        private static float boundaryTestStart;
        private static bool boundaryPreviousBackground;

        public static void StartBoundaryCollisionTest()
        {
            if(!EditorApplication.isPlaying||boundaryProbes!=null)throw new InvalidOperationException("Start a fresh boundary test in Play Mode.");
            testedBarriers=GameObject.Find(ForestValleyBuilder.BoundsGroup).GetComponentsInChildren<BoxCollider>();
            boundaryProbes=new Rigidbody[testedBarriers.Length];barrierInward=new Vector3[testedBarriers.Length];
            var terrain=Terrain.activeTerrain;var centre=terrain.transform.position+terrain.terrainData.size*0.5f;
            for(int i=0;i<testedBarriers.Length;i++)
            {
                var barrier=testedBarriers[i];Vector3 inward=centre-barrier.bounds.center;inward.y=0;inward.Normalize();barrierInward[i]=inward;
                var go=new GameObject($"Boundary physics probe {i}"){hideFlags=HideFlags.DontSave};
                // Isolate contact with the barrier above vegetation, without touching the real buggy.
                go.transform.position=new Vector3(barrier.bounds.center.x,60,barrier.bounds.center.z)+inward*9;
                go.transform.rotation=Quaternion.LookRotation(-inward);
                go.AddComponent<BoxCollider>().size=new Vector3(2,1,3);
                var body=go.AddComponent<Rigidbody>();body.mass=720;body.useGravity=false;
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;body.linearVelocity=-inward*8;
                boundaryProbes[i]=body;
            }
            boundaryPreviousBackground=Application.runInBackground;Application.runInBackground=true;
            boundaryTestStart=Time.time;BoundaryCollisionReport="Testing four barriers with 720 kg dynamic bodies at 8 m/s";
            EditorApplication.update+=TickBoundaryCollision;
            EditorApplication.playModeStateChanged+=BoundaryPlayState;
        }

        private static void TickBoundaryCollision()
        {
            if(!EditorApplication.isPlaying){FinishBoundaryCollision("Interrupted");return;}
            EditorApplication.QueuePlayerLoopUpdate();if(Time.time-boundaryTestStart<1.8f)return;
            int failed=0;var stops=new System.Collections.Generic.List<string>();
            for(int i=0;i<boundaryProbes.Length;i++)
            {
                var body=boundaryProbes[i];
                float inside=Vector3.Dot(body.position-testedBarriers[i].bounds.center,barrierInward[i]);
                float outwardSpeed=Vector3.Dot(body.linearVelocity,-barrierInward[i]);
                if(inside<3.25f||inside>4f||outwardSpeed>0.25f)failed++;
                stops.Add($"{testedBarriers[i].name}: inside={inside:F3} m, outward speed={outwardSpeed:F3} m/s");
            }
            FinishBoundaryCollision($"{(failed==0?"PASS":"FAIL")}: four dynamic 720 kg collision probes, failed={failed}; "+string.Join("; ",stops));
        }

        private static void BoundaryPlayState(PlayModeStateChange state)
        {if(state==PlayModeStateChange.ExitingPlayMode)FinishBoundaryCollision("Interrupted by exit");}

        private static void FinishBoundaryCollision(string result)
        {
            EditorApplication.update-=TickBoundaryCollision;EditorApplication.playModeStateChanged-=BoundaryPlayState;
            if(boundaryProbes!=null)foreach(var body in boundaryProbes)if(body!=null)UnityEngine.Object.Destroy(body.gameObject);
            boundaryProbes=null;Application.runInBackground=boundaryPreviousBackground;BoundaryCollisionReport=result;
        }

        [MenuItem("Tools/Terra Drive/Validate Refined Valley and Boundaries")]
        public static void InspectRefinement()
        {
            if(GameObject.Find(ForestValleyBuilder.LinearGroup)!=null){InspectLinearValley();RefinementReport=LinearInspection;return;}
            Inspect();string basic=Result;
            var terrain=Terrain.activeTerrain;
            var route=UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            var sections=UnityEngine.Object.FindObjectsByType<RoadSurfaceSection>(FindObjectsSortMode.None).OrderBy(s=>s.startDistance).ToArray();
            float seam=0,normalAngle=0,minCoreClearance=float.PositiveInfinity,maxBank=0;
            int verticesChecked=0,missingMeshCollider=0;
            for(int s=0;s<sections.Length;s++)
            {
                var filter=sections[s].GetComponent<MeshFilter>();var mesh=filter.sharedMesh;
                var collider=sections[s].GetComponent<MeshCollider>();
                if(collider==null||!collider.enabled||collider.sharedMesh!=mesh||collider.isTrigger)missingMeshCollider++;
                var vertices=mesh.vertices;
                for(int row=0;row<vertices.Length/49;row++)
                {
                    int index=route.NearestIndex(filter.transform.TransformPoint(vertices[row*49+24]));
                    float half=route.halfWidths[index];
                    for(int col=0;col<49;col++)
                    {
                        var p=filter.transform.TransformPoint(vertices[row*49+col]);
                        Vector3 d=p-route.points[index];d.y=0;
                        if(d.magnitude>half+0.15f)continue;
                        minCoreClearance=Mathf.Min(minCoreClearance,p.y-terrain.SampleHeight(p)-terrain.transform.position.y);verticesChecked++;
                    }
                    var left=filter.transform.TransformPoint(vertices[row*49+19]);
                    var right=filter.transform.TransformPoint(vertices[row*49+29]);
                    float across=new Vector2(right.x-left.x,right.z-left.z).magnitude;
                    maxBank=Mathf.Max(maxBank,Mathf.Atan2(Mathf.Abs(right.y-left.y),across)*Mathf.Rad2Deg);
                }
                if(s==0)continue;
                var previous=sections[s-1].GetComponent<MeshFilter>();var pm=previous.sharedMesh;var pv=pm.vertices;
                for(int col=0;col<49;col++)
                {
                    int last=pm.vertexCount-49+col;
                    seam=Mathf.Max(seam,Vector3.Distance(previous.transform.TransformPoint(pv[last]),filter.transform.TransformPoint(vertices[col])));
                    normalAngle=Mathf.Max(normalAngle,Vector3.Angle(previous.transform.TransformDirection(pm.normals[last]),filter.transform.TransformDirection(mesh.normals[col])));
                }
            }
            var boundary=GameObject.Find(ForestValleyBuilder.BoundsGroup);
            if(boundary==null)throw new InvalidOperationException("Boundary group is missing.");
            var walls=boundary.GetComponentsInChildren<BoxCollider>();
            if(walls.Length!=4||walls.Any(c=>!c.enabled||c.isTrigger)||boundary.GetComponentsInChildren<Renderer>().Length!=0)
                throw new InvalidOperationException("Expected four active, non-trigger fallback barriers without renderers.");
            Physics.SyncTransforms();int escapes=0;
            Vector3 origin=terrain.transform.position+new Vector3(terrain.terrainData.size.x/2,50,terrain.terrainData.size.z/2);
            for(int i=0;i<720;i++)
            {
                float angle=i*Mathf.PI/360;var direction=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var hits=Physics.RaycastAll(origin,direction,500,~0,QueryTriggerInteraction.Ignore);
                if(!hits.Any(h=>h.collider.transform.IsChildOf(boundary.transform)))escapes++;
            }
            float nearestWall=float.PositiveInfinity;
            foreach(var point in route.points)foreach(var wall in walls)
            {
                var p=new Vector3(point.x,35,point.z);var near=wall.ClosestPoint(p);
                nearestWall=Mathf.Min(nearestWall,new Vector2(p.x-near.x,p.z-near.z).magnitude);
            }
            float minConcealment=float.PositiveInfinity;
            foreach(var wall in walls)
            {
                Vector3 inward=(origin-wall.bounds.center);inward.y=0;inward.Normalize();
                bool alongZ=wall.size.z>wall.size.x;
                for(float t=-0.45f;t<=0.45f;t+=0.05f)
                {
                    var p=wall.bounds.center+(alongZ?Vector3.forward*wall.bounds.size.z:Vector3.right*wall.bounds.size.x)*t;
                    float crest=terrain.SampleHeight(p);
                    for(float step=2;step<=20;step+=2)crest=Mathf.Max(crest,terrain.SampleHeight(p+inward*step));
                    float inside=terrain.SampleHeight(p+inward*32);
                    minConcealment=Mathf.Min(minConcealment,crest-inside);
                }
            }
            RefinementReport=basic+$" Dense road: vertices={verticesChecked}, clearance={minCoreClearance:F3} m, bank={maxBank:F2} deg, seam step={seam:F6} m, seam normals={normalAngle:F3} deg, collider mismatches={missingMeshCollider}. Bounds: 720 radial rays, gaps={escapes}, road/barrier distance={nearestWall:F2} m, minimum crest rise over inner approach={minConcealment:F2} m.";
            Result=RefinementReport;
            if(seam>0.002f||normalAngle>0.1f||minCoreClearance<0.15f||missingMeshCollider>0||escapes>0||nearestWall<20||minConcealment<3||maxBank>7)
                throw new InvalidOperationException(RefinementReport);
        }
    }
}
