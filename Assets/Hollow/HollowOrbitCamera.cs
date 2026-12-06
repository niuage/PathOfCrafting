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

        [Header("Depth blur and haze")]
        [Tooltip("Strength of the foreground and background blur around the orbit pivot.")]
        [SerializeField, Range(0f, 1f)] float depthSoftness = .60f;
        [Tooltip("Width of the sharp depth range. It also grows as you zoom out.")]
        [SerializeField, Range(.25f, 3f)] float focusRange = 1f;
        [Tooltip("Maximum amount of atmospheric tint on distant surfaces. Set to zero to disable.")]
        [SerializeField, Range(0f, 1f)] float distantHaze = .09f;
        [SerializeField, ColorUsage(false)] Color hazeColor = new Color(.40f, .46f, .64f);

        internal bool HasDepthEffects => depthSoftness > 0f || distantHaze > 0f;
        internal Vector4 DepthSettings(Camera view)
        {
            // The orbit pivot stays this far down the view axis while orbiting and panning.
            float halfHeight = view.orthographic ? view.orthographicSize
                : orbitDistance * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            return new Vector4(orbitDistance, Mathf.Max(.01f, halfHeight * focusRange),
                depthSoftness, distantHaze);
        }

        internal Color HazeTint => QualitySettings.activeColorSpace == ColorSpace.Linear ? hazeColor.linear : hazeColor;

        Camera sceneCamera;
        Vector3 centre;
        public Vector3 OrbitPivot => centre;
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
