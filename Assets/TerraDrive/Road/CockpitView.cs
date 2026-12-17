using UnityEngine;

namespace TerraDrive.Environment
{
    [DefaultExecutionOrder(200)]
    [RequireComponent(typeof(Camera))]
    public sealed class CockpitView : MonoBehaviour
    {
        public Transform seat;
        [Range(45f, 100f)]
        public float fieldOfView = 75f;
        private Camera view;
        private void Awake() => view = GetComponent<Camera>();
        private void LateUpdate()
        {
            if (seat == null)
            {
                return;
            }
            transform.SetPositionAndRotation(seat.position, seat.rotation);
            view.fieldOfView = fieldOfView;
        }
    }
}
