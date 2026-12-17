using MotionCore.Vehicle.Controllers;
using TerraDrive.Environment;
using UnityEngine;

namespace TerraDrive.Game
{
    public sealed class RouteFinish : MonoBehaviour
    {
        public Buggy vehicle;
        public ForestRoute route;
        public GameFlow flow;
        public Transform stopTarget;
        [Range(.7f, .98f)]
        public float requiredCoverage = .90f;
        public float Coverage { get; private set; }
        public float Station { get; private set; }
        public bool Completed { get; private set; }
        public float FinishStation { get; private set; }

        private Rigidbody body;
        private bool armed, sampled;
        private Vector3 previousPosition;
        private float previousStation;
        private BoxCollider zone;
        private void Start()
        {
            body = vehicle.GetComponent<Rigidbody>();
            zone = GetComponent<BoxCollider>();
            FinishStation = route.distances[route.NearestIndex(transform.position)];
        }

        private void FixedUpdate()
        {
            Station = route.distances[route.NearestIndex(body.position)];
            float lateral = Vector3.ProjectOnPlane(body.position - route.PointAt(Station), Vector3.up).magnitude;
            if (Station < 12f && lateral < 7f)
            {
                armed = true;
            }
            if (sampled && armed && lateral < 7f)
            {
                float increment = Station - previousStation;
                float moved = Vector3.Distance(body.position, previousPosition);
                if (increment >= 0f && increment <= Mathf.Max(2.0f, moved * 1.7f))
                {
                    Coverage = Mathf.Max(Coverage, previousStation + increment);
                }
                else if (increment > 3f)
                {
                    armed = false;
                }
            }
            sampled = true;
            previousStation = Station;
            previousPosition = body.position;
        }

        public bool TryFinish(Collider other)
        {
            if (other == null || zone == null || Completed || !armed || other.attachedRigidbody != body ||
                    flow.State != GameFlow.FlowState.Driving || !zone.bounds.Intersects(other.bounds) ||
                    Coverage < FinishStation * requiredCoverage)
            {
                return false;
            }
            if (Vector3.Dot(body.linearVelocity, transform.forward) < .1f)
            {
                return false;
            }
            if (Vector3.Dot(body.position - transform.position, transform.forward) < 0f)
            {
                return false;
            }
            if (!flow.CompleteLevel(route, stopTarget))
            {
                return false;
            }
            Completed = true;
            return true;
        }

        private void OnTriggerEnter(Collider other) => TryFinish(other);
        private void OnTriggerStay(Collider other) => TryFinish(other);
    }
}
