using UnityEngine;

namespace TerraDrive.VR
{
    [DefaultExecutionOrder(250)]
    public sealed class SeatAnchor : MonoBehaviour
    {
        public Transform seat;
        private void OnEnable() => Application.onBeforeRender += FollowSeat;
        private void OnDisable() => Application.onBeforeRender -= FollowSeat;
        private void LateUpdate() => FollowSeat();
        public void FollowSeat()
        {
            if (seat != null)
            {
                transform.SetPositionAndRotation(seat.position, seat.rotation);
            }
        }
    }
}
