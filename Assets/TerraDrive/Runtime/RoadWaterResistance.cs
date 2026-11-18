using UnityEngine;

namespace TerraDrive.Environment
{
    /// <summary>
    /// Applies drag inside existing RoadPuddle footprints. Does not simulate current,
    /// buoyancy, wheel friction or a second engine. Attach once per vehicle.
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(110)]
    public sealed class RoadWaterResistance : MonoBehaviour
    {
        public Rigidbody body;
        public RoadPuddle[] waters;
        [Min(.05f)] public float wheelWidth = .22f;
        [Range(.2f, 2f)] public float dragCoefficient = .9f;
        [Range(.3f, 5f)] public float maximumDeceleration = 2.8f;
        [Range(.04f, 1f)] public float transitionSeconds = .24f;

        public float Depth { get; private set; }
        public float DragNewtons { get; private set; }

        private WheelCollider[] wheels;
        private float[] forces, targets;
        private Vector3[] directions, forcePoints;
        private BoxCollider hull;

        private void Awake()
        {
            if (body == null)
            {
                enabled = false;
                return;
            }
            wheels = body.GetComponentsInChildren<WheelCollider>();
            int samples = wheels.Length + 1;
            forces = new float[samples];
            targets = new float[samples];
            directions = new Vector3[samples];
            forcePoints = new Vector3[samples];
            foreach (var collider in body.GetComponentsInChildren<BoxCollider>())
            {
                if (collider.isTrigger || collider.attachedRigidbody != body) continue;
                hull = collider;
                break;
            }
        }

        private float SampleDepth(Vector3 point, out float weightedDepth)
        {
            float result = 0f;
            weightedDepth = 0f;
            if (waters == null) return result;
            // Adjacent creek reaches can overlap: sample their maximum, never sum them.
            foreach (var water in waters)
                if (water != null && water.isActiveAndEnabled)
                {
                    float depth = water.DepthAt(point);
                    result = Mathf.Max(result, depth);
                    weightedDepth = Mathf.Max(weightedDepth, depth * water.resistanceScale);
                }
            return result;
        }

        public float DepthAt(Vector3 point) => SampleDepth(point, out _);

        private void FixedUpdate()
        {
            Depth = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                wheel.GetWorldPose(out var centre, out _);
                Vector3 tyreBottom = centre - wheel.transform.up * wheel.radius;
                if (wheel.GetGroundHit(out var hit)) tyreBottom.y = Mathf.Max(tyreBottom.y, hit.point.y);
                SampleForce(i, tyreBottom, wheelWidth);
            }

            Vector3 bottom = body.worldCenterOfMass;
            if (hull != null)
                bottom = new Vector3(hull.bounds.center.x, hull.bounds.min.y + .02f, hull.bounds.center.z);
            SampleForce(wheels.Length, bottom, hull != null ? Mathf.Min(hull.bounds.size.x, 1.8f) : 0f);

            float total = 0f;
            foreach (float target in targets) total += target;
            // Cap the targets before smoothing. An uncapped accumulator can leave metres
            // of saturated force after a fast crossing has already ended.
            float factor = total > 0f ? Mathf.Min(1f, body.mass * maximumDeceleration / total) : 0f;
            float blend = 1f - Mathf.Exp(-Time.fixedDeltaTime / Mathf.Max(.04f, transitionSeconds));
            DragNewtons = 0f;
            for (int i = 0; i < forces.Length; i++)
            {
                forces[i] = directions[i] == Vector3.zero ? 0f : Mathf.Lerp(forces[i], targets[i] * factor, blend);
                DragNewtons += forces[i];
                if (forces[i] > .01f)
                    body.AddForceAtPosition(directions[i] * forces[i], forcePoints[i], ForceMode.Force);
            }
        }

        private void SampleForce(int index, Vector3 point, float width)
        {
            float depth = SampleDepth(point, out float weightedDepth);
            Depth = Mathf.Max(Depth, depth);
            forcePoints[index] = point + Vector3.up * (.5f * depth);
            Vector3 velocity = Vector3.ProjectOnPlane(body.GetPointVelocity(forcePoints[index]), Vector3.up);
            directions[index] = velocity.sqrMagnitude > .04f * .04f ? -velocity.normalized : Vector3.zero;
            // F = 1/2 rho Cd A v², with the immersed frontage as the wetted area.
            targets[index] = .5f * 1000f * dragCoefficient * width * weightedDepth * velocity.sqrMagnitude;
        }

        private void OnDisable()
        {
            if (forces != null) System.Array.Clear(forces, 0, forces.Length);
            DragNewtons = Depth = 0f;
        }
    }
}
