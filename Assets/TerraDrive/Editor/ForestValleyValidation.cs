using System;
using System.Linq;
using MotionCore.Vehicle.Controllers;
using MotionCore.Vehicle.Core;
using MotionCore.Vehicle.Input;
using TerraDrive.Environment;
using UnityEditor;
using UnityEngine;

namespace TerraDrive.Editor
{
    /// <summary>Geometry checks and an editor-only driving test using the production controller.</summary>
    public static partial class ForestValleyValidation
    {
        public static string Result { get; private set; } = "Not run";
        // Optional visual QA checkpoint. This pauses the editor, never the saved game logic.
        public static float PauseAtStation {get;set;}=float.PositiveInfinity;
        private static ForestRoute route;
        private static BasicCarController car;
        private static VehicleInput input;
        private static Rigidbody body;
        private static bool wasInputEnabled;
        private static bool previousBackgroundExecution;
        private static float began, maxSpeed, maxLateral, lastProgressTime, lastProgress, minUp, initialFov, fovError;
        private static int minimumGrounded;
        private static WheelCollider[] testedWheels;
        private static float[] leastCompression,mostCompression;
        private static float maximumPitch,maximumRoll;
        private static int peakEditorTriangles,peakEditorBatches,peakEditorSetPass;
        private static double statisticsAfter;

        [MenuItem("Tools/Terra Drive/Validate Forest Valley Geometry")]
        public static void Inspect()
        {
            var path = UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            var terrain = Terrain.activeTerrain;
            if (path == null || terrain == null) throw new InvalidOperationException("Open Forest Valley first.");
            Physics.SyncTransforms();
            float minClearance = float.PositiveInfinity, maxGrade = 0f;
            int probes = 0, blocked = 0, missing = 0;
            for (float station = 2f; station < path.Length - 2f; station += 2f)
            {
                Vector3 p = path.PointAt(station), tangent = path.PointAt(station + 0.5f) - path.PointAt(station - 0.5f);
                maxGrade = Mathf.Max(maxGrade, Mathf.Atan2(Mathf.Abs(tangent.y), new Vector2(tangent.x,tangent.z).magnitude) * Mathf.Rad2Deg);
                tangent.y = 0; Vector3 right = Vector3.Cross(Vector3.up,tangent.normalized);
                foreach (float lateral in new[] { -1.12f, 0f, 1.12f })
                {
                    Vector3 point = p + right * lateral;
                    var hits = Physics.RaycastAll(point + Vector3.up * 30f,Vector3.down,60f)
                        .Where(h => !h.collider.isTrigger && h.rigidbody == null).OrderBy(h => h.distance).ToArray();
                    probes++;
                    if (hits.Length == 0 || hits.All(h => h.collider.GetComponent<RoadSurfaceSection>() == null)) { missing++; continue; }
                    var road = hits.First(h => h.collider.GetComponent<RoadSurfaceSection>() != null);
                    if (hits[0].collider.GetComponent<RoadSurfaceSection>() == null) blocked++;
                    float ground = terrain.SampleHeight(point) + terrain.transform.position.y;
                    minClearance = Mathf.Min(minClearance,road.point.y-ground);
                }
            }
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            int badMaterials = renderers.Sum(r => r.sharedMaterials.Count(m => m == null || m.shader == null
                || m.shader.name == "Hidden/InternalErrorShader" || ShaderUtil.ShaderHasError(m.shader)));
            Result = $"Geometry: length={path.Length:F2} m, maximum grade={maxGrade:F2} degrees, probes={probes}, missing road={missing}, blocked wheel paths={blocked}, minimum road/Terrain clearance={minClearance:F3} m, invalid materials={badMaterials}.";
            if (missing > 0 || blocked > 0 || minClearance < 0.06f || maxGrade > path.designMaxGrade || badMaterials > 0)
                throw new InvalidOperationException(Result);
        }

        [MenuItem("Tools/Terra Drive/Test Drive Forest Valley")]
        public static void StartDrive()
        {
            if (!EditorApplication.isPlaying || car != null) throw new InvalidOperationException("Enter Play Mode first; finish the previous drive.");
            route = UnityEngine.Object.FindFirstObjectByType<ForestRoute>();
            car = UnityEngine.Object.FindFirstObjectByType<BasicCarController>();
            if (route == null || car == null) throw new InvalidOperationException("Forest route or buggy missing.");
            input = car.GetComponent<VehicleInput>();wasInputEnabled=input.enabled;input.enabled=false;
            previousBackgroundExecution=Application.runInBackground;Application.runInBackground=true;
            body=car.GetComponent<Rigidbody>();
            began=Time.time;lastProgressTime=began;lastProgress=maxSpeed=maxLateral=fovError=0;minUp=1;minimumGrounded=4;
            initialFov=UnityEngine.Camera.main.fieldOfView;
            testedWheels=car.GetComponentsInChildren<WheelCollider>();
            leastCompression=Enumerable.Repeat(float.PositiveInfinity,testedWheels.Length).ToArray();
            mostCompression=Enumerable.Repeat(float.NegativeInfinity,testedWheels.Length).ToArray();
            maximumPitch=maximumRoll=0;
            peakEditorTriangles=peakEditorBatches=peakEditorSetPass=0;
            statisticsAfter=EditorApplication.timeSinceStartup+1;
            Result="Driving: started";
            EditorApplication.update+=Tick;
            EditorApplication.playModeStateChanged+=OnState;
        }

        private static void Tick()
        {
            if(car==null||!EditorApplication.isPlaying){Finish("Interrupted");return;}
            EditorApplication.QueuePlayerLoopUpdate();
            // Screenshot rendering changes global editor counters. Ignore paused captures and
            // the first second after resuming; these still are not isolated device GPU timings.
            if(EditorApplication.isPaused)statisticsAfter=EditorApplication.timeSinceStartup+1;
            else if(EditorApplication.timeSinceStartup>statisticsAfter)
            {
                peakEditorTriangles=Mathf.Max(peakEditorTriangles,UnityStats.triangles);
                peakEditorBatches=Mathf.Max(peakEditorBatches,UnityStats.batches);
                peakEditorSetPass=Mathf.Max(peakEditorSetPass,UnityStats.setPassCalls);
            }
            int nearest=route.NearestIndex(body.position);float station=route.distances[nearest];
            if(station>=PauseAtStation){PauseAtStation=float.PositiveInfinity;EditorApplication.isPaused=true;}
            Vector3 tangent=route.PointAt(Mathf.Min(route.Length,station+1))-route.PointAt(Mathf.Max(0,station-1));tangent.y=0;
            float lateral=Mathf.Abs(Vector3.Dot(body.position-route.points[nearest],Vector3.Cross(Vector3.up,tangent.normalized)));
            maxLateral=Mathf.Max(maxLateral,lateral);maxSpeed=Mathf.Max(maxSpeed,car.SpeedKph);
            minUp=Mathf.Min(minUp,Vector3.Dot(car.transform.up,Vector3.up));
            fovError=Mathf.Max(fovError,Mathf.Abs(UnityEngine.Camera.main.fieldOfView-initialFov));
            if(Time.time-began>1f)minimumGrounded=Mathf.Min(minimumGrounded,car.GroundedWheelCount);
            maximumPitch=Mathf.Max(maximumPitch,Mathf.Abs(Mathf.Asin(Mathf.Clamp(car.transform.forward.y,-1,1))*Mathf.Rad2Deg));
            maximumRoll=Mathf.Max(maximumRoll,Mathf.Abs(Mathf.Asin(Mathf.Clamp(car.transform.right.y,-1,1))*Mathf.Rad2Deg));
            if(Time.time-began>1f)for(int wheel=0;wheel<testedWheels.Length;wheel++)
            {
                var wc=testedWheels[wheel];if(!wc.GetGroundHit(out _))continue;
                wc.GetWorldPose(out var centre,out _);
                float travel=Vector3.Dot(wc.transform.TransformPoint(wc.center)-centre,wc.transform.up);
                float compression=Mathf.Clamp(wc.suspensionDistance-travel,0,wc.suspensionDistance);
                leastCompression[wheel]=Mathf.Min(leastCompression[wheel],compression);
                mostCompression[wheel]=Mathf.Max(mostCompression[wheel],compression);
            }
            if(station>lastProgress+0.5f){lastProgress=station;lastProgressTime=Time.time;}
            if(station>=route.Length-0.65f){Finish("PASS: route completed with production Rigidbody/WheelCollider physics");return;}
            if(Time.time-began>180f||Time.time-lastProgressTime>12f||lateral>3f||minUp<0.65f)
            {Finish("FAIL: route test exceeded time, clearance, or stability limits");return;}
            Vector3 target=car.transform.InverseTransformPoint(route.PointAt(station+5f+Mathf.Clamp(car.SpeedKph/12f,0,2)));
            float desiredAngle=Mathf.Atan2(2f*2.682f*target.x,target.x*target.x+target.z*target.z)*Mathf.Rad2Deg;
            float available=Mathf.Lerp(32f,6f,Mathf.Sqrt(Mathf.Clamp01(car.SpeedKph/95f)));
            float desiredSpeed=station<5f?8f:Mathf.Lerp(14f,9f,Mathf.InverseLerp(5f,18f,Mathf.Abs(desiredAngle)));
            float error=desiredSpeed-car.SpeedKph;
            // Grade feed-forward belongs to this editor test driver, never to vehicle physics.
            Vector3 gradeVector=route.PointAt(station+2f)-route.PointAt(station-2f);
            float grade=gradeVector.y/Mathf.Max(new Vector2(gradeVector.x,gradeVector.z).magnitude,0.1f);
            var command=new CarInput{Steer=Mathf.Clamp(desiredAngle/available,-1,1),Throttle=Mathf.Clamp(0.12f+Mathf.Max(0,grade)*2.1f+error*0.09f,0f,0.9f)};
            if(error < -1.5f){command.Throttle=0;command.Brake=Mathf.Clamp01(-error*0.045f);}
            car.SetInput(command);
            Result=$"Driving: {station:F1}/{route.Length:F1} m, speed={car.SpeedKph:F1} km/h, lateral={lateral:F2} m, grounded={car.GroundedWheelCount}";
        }

        private static void OnState(PlayModeStateChange state)
        {if(state==PlayModeStateChange.ExitingPlayMode)Finish("Interrupted by exit");}

        private static void Finish(string reason)
        {
            EditorApplication.update-=Tick;EditorApplication.playModeStateChanged-=OnState;
            PauseAtStation=float.PositiveInfinity;
            Result=$"{reason}; progress={lastProgress:F1} m; elapsed={Time.time-began:F1} s; peak speed={maxSpeed:F1} km/h; max lateral error={maxLateral:F3} m; minimum up dot={minUp:F4}; minimum grounded={minimumGrounded}; FOV deviation={fovError:F4}.";
            if(testedWheels!=null)
            {
                var strokes=Enumerable.Range(0,testedWheels.Length).Select(i=>float.IsInfinity(leastCompression[i])?0:mostCompression[i]-leastCompression[i]);
                Result+=$" Pitch peak={maximumPitch:F2} deg; roll peak={maximumRoll:F2} deg; suspension stroke ranges (m)=[{string.Join(", ",strokes.Select(v=>v.ToString("F3")))}].";
            }
            Result+=$" Editor rendering peaks: triangles={peakEditorTriangles}, batches={peakEditorBatches}, SetPass={peakEditorSetPass}; paused screenshots excluded, not an isolated GPU/Quest benchmark.";
            if(car!=null)car.SetInput(default);if(input!=null)input.enabled=wasInputEnabled;
            Application.runInBackground=previousBackgroundExecution;car=null;
        }
    }
}
