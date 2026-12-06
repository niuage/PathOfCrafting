using UnityEngine;

namespace Hollow
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)] // Follow after the orbit camera pans in LateUpdate.
    public sealed class GroundMistFollow : MonoBehaviour
    {
        [Tooltip("Leave empty to follow the orbit pivot, or assign the player to follow its world X/Z position.")]
        public Transform followTarget;
        public HollowOrbitCamera orbitCamera;

        void LateUpdate()
        {
            Vector3 destination;
            if (followTarget)
                destination = followTarget.position;
            else if (orbitCamera && orbitCamera.isActiveAndEnabled)
                destination = orbitCamera.OrbitPivot;
            else
                return;

            destination.y = transform.position.y;
            transform.position = destination;
        }
    }
}
