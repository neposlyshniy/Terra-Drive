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
        [Range(.3f, 4f)] public float maximumDeceleration = 2.8f;
        [Range(.1f, 1f)] public float transitionSeconds = .24f;

        public float Depth { get; private set; }
        public float DragNewtons { get; private set; }

        private WheelCollider[] wheels;
        private Vector3[] forces;
        private float[] depth;
        private BoxCollider hull;
        private Vector3 hullForce;

        private void Awake()
        {
            if (body == null)
            {
                enabled = false;
                return;
            }
            wheels = body.GetComponentsInChildren<WheelCollider>();
            forces = new Vector3[wheels.Length];
            depth = new float[wheels.Length];
            foreach (var collider in body.GetComponentsInChildren<BoxCollider>())
            {
                if (collider.isTrigger || collider.attachedRigidbody != body) continue;
                hull = collider;
                break;
            }
        }

        public float DepthAt(Vector3 point)
        {
            float result = 0f;
            if (waters == null) return result;
            // Adjacent creek reaches can overlap: sample their maximum, never sum them.
            foreach (var water in waters)
                if (water != null && water.isActiveAndEnabled)
                    result = Mathf.Max(result, water.DepthAt(point));
            return result;
        }

        private void FixedUpdate()
        {
            float blend = 1f - Mathf.Exp(-Time.fixedDeltaTime / Mathf.Max(.05f, transitionSeconds));
            float total = 0f;
            Depth = 0f;

            for (int i = 0; i < wheels.Length; i++)
            {
                var wheel = wheels[i];
                Vector3 point = wheel.transform.TransformPoint(wheel.center) - wheel.transform.up * wheel.radius;
                if (wheel.GetGroundHit(out var hit)) point = hit.point;
                depth[i] = DepthAt(point);
                Depth = Mathf.Max(Depth, depth[i]);

                var velocity = Vector3.ProjectOnPlane(body.GetPointVelocity(point), Vector3.up);
                float speed = velocity.magnitude;
                float area = wheelWidth * Mathf.Min(depth[i], wheel.radius * 1.5f);
                // F = 1/2 rho Cd A v^2, with submerged frontal wheel area in square metres.
                var target = speed > .03f
                    ? -velocity.normalized * (.5f * 1000 * dragCoefficient * area * speed * speed)
                    : Vector3.zero;
                forces[i] = Vector3.Lerp(forces[i], target, blend);
                // Release the previous direction near rest and immediately when reversing.
                if (speed < .04f || Vector3.Dot(forces[i], velocity) > 0f) forces[i] = Vector3.zero;
                total += forces[i].magnitude;
            }

            Vector3 bottom = body.worldCenterOfMass;
            if (hull != null)
                bottom = new Vector3(hull.bounds.center.x, hull.bounds.min.y + .02f, hull.bounds.center.z);
            float immersion = DepthAt(bottom);
            Depth = Mathf.Max(Depth, immersion);
            var hullVelocity = Vector3.ProjectOnPlane(body.GetPointVelocity(bottom), Vector3.up);
            float hullArea = hull != null ? Mathf.Min(immersion, .4f) * Mathf.Min(hull.bounds.size.x, 1.8f) : 0f;
            var hullTarget = hullVelocity.sqrMagnitude > .001f
                ? -hullVelocity.normalized * (.5f * 1000 * dragCoefficient * hullArea * hullVelocity.sqrMagnitude)
                : Vector3.zero;
            hullForce = Vector3.Lerp(hullForce, hullTarget, blend);
            if (Vector3.Dot(hullForce, hullVelocity) > 0f) hullForce = Vector3.zero;
            total += hullForce.magnitude;

            // This caps only water force; engine, suspension and WheelCollider settings stay intact.
            float factor = total > 0f ? Mathf.Min(1f, body.mass * maximumDeceleration / total) : 0f;
            DragNewtons = total * factor;
            for (int i = 0; i < wheels.Length; i++)
            {
                var point = wheels[i].transform.TransformPoint(wheels[i].center)
                    - Vector3.up * (wheels[i].radius - depth[i] * .5f);
                body.AddForceAtPosition(forces[i] * factor, point, ForceMode.Force);
            }
            body.AddForceAtPosition(hullForce * factor, bottom, ForceMode.Force);
        }

        private void OnDisable()
        {
            if (forces != null) System.Array.Clear(forces, 0, forces.Length);
            hullForce = Vector3.zero;
            DragNewtons = Depth = 0f;
        }
    }
}
