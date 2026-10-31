using UnityEngine;

namespace TerraDrive.VR
{
    /// <summary>Copies the interpolated seat pose; never writes to the vehicle or tracked head.</summary>
    [DefaultExecutionOrder(250)]
    public sealed class VehicleXRSeatAnchor : MonoBehaviour
    {
        public Transform seat;

        private void OnEnable() => Application.onBeforeRender += FollowSeat;
        private void OnDisable() => Application.onBeforeRender -= FollowSeat;
        private void LateUpdate() => FollowSeat();

        public void FollowSeat()
        {
            if (seat != null) transform.SetPositionAndRotation(seat.position, seat.rotation);
        }
    }
}
