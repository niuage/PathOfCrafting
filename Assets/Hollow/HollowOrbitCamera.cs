using UnityEngine;
using UnityEngine.InputSystem;

namespace Hollow
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class HollowOrbitCamera : MonoBehaviour
    {
        [Tooltip("Distance from the starting camera to the orbit centre along its line of sight.")]
        [SerializeField, Min(.1f)] float orbitDistance = 32f;
        [SerializeField, Min(.01f)] float degreesPerPixel = .23f;
        [SerializeField, Range(.01f, .5f)] float zoomPerTick = .12f;
        [Tooltip("WASD pan speed along the world X and Z axes, in units per second.")]
        [SerializeField, Min(0f)] float panSpeed = 5f;

        Camera sceneCamera;
        Vector3 centre;
        float yaw;
        float pitch;

        void OnEnable()
        {
            sceneCamera = GetComponent<Camera>();
            centre = transform.position + transform.forward * orbitDistance;
            yaw = transform.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
        }

        void LateUpdate()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                float x = keyboard.dKey.ReadValue() - keyboard.aKey.ReadValue();
                float z = keyboard.wKey.ReadValue() - keyboard.sKey.ReadValue();
                Vector3 move = Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f)
                    * (panSpeed * Time.unscaledDeltaTime);
                centre += move;
                transform.position += move;
            }

            var mouse = Mouse.current;
            if (mouse == null) return;

            if (mouse.rightButton.isPressed)
            {
                Vector2 drag = mouse.delta.ReadValue();
                yaw = Mathf.Repeat(yaw + drag.x * degreesPerPixel, 360f);
                pitch = Mathf.Clamp(pitch - drag.y * degreesPerPixel, 6f, 82f);
                Quaternion facing = Quaternion.Euler(pitch, yaw, 0f);
                transform.SetPositionAndRotation(centre - facing * Vector3.forward * orbitDistance, facing);
            }

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f)
            {
                float size = sceneCamera.orthographicSize * Mathf.Exp(-scroll * zoomPerTick);
                sceneCamera.orthographicSize = Mathf.Clamp(size, 3f, 15f);
            }
        }
    }
}
