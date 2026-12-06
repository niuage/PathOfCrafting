using UnityEngine;
using UnityEngine.InputSystem;

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public class IsometricCameraController : MonoBehaviour
{
    [Header("Initial Rotation")]
    public Vector3 fixedRotation = new Vector3(13.206f, 51.511f, 1.494f);

    [Header("Follow Target")]
    public Transform target;

    [Header("Smoothing")]
    public float smoothing = 30f;

    [Header("Orbit (Right Mouse Drag)")]
    public float orbitSensitivity = 0.3f;
    public float minPitch = 5f;
    public float maxPitch = 60f;

    [Header("Zoom")]
    [Tooltip("Orthographic size change per scroll wheel step.")]
    public float zoomSpeed = 2f;
    public float minZoom = 3f;
    public float maxZoom = 15f;
    public float defaultZoom = 5f;

    [Header("Pixel-Perfect")]
    public bool usePixelSnap = true;
    public PixelRendererFeature pixelRendererFeature;

    private Camera _cam;
    private Vector3 _truePosition;
    private Vector3 _targetPosition;
    private float _targetZoom;
    private float _currentYRotation;
    private float _targetYRotation;
    private float _currentXRotation;
    private float _targetXRotation;

    public Vector2 PixelPanOffset { get; private set; }
    private void OnDisable() => PixelPanOffset = Vector2.zero;

    private void Awake()
    {
        _cam = GetComponentInChildren<Camera>();
        if (_cam == null)
        {
            Debug.LogError("[IsometricCamera] No Camera found in CameraPivot children!");
            return;
        }

        if (!_cam.orthographic)
        {
            Debug.LogWarning("[IsometricCamera] Camera is not Orthographic. Forcing adjustment.");
            _cam.orthographic = true;
        }

        _currentYRotation = fixedRotation.y;
        _targetYRotation = fixedRotation.y;
        _currentXRotation = fixedRotation.x;
        _targetXRotation = fixedRotation.x;

        transform.rotation = Quaternion.Euler(_currentXRotation, _currentYRotation, fixedRotation.z);

        if (target != null)
        {
            _truePosition = target.position;
        }
        else
        {
            _truePosition = transform.position;
        }

        _targetPosition = _truePosition;
        _targetZoom = defaultZoom;
        _cam.orthographicSize = _targetZoom;

        Debug.Log("[IsometricCamera] Camera Pivot initialized successfully.");
    }

    private void LateUpdate()
    {
        if (_cam == null) return;

        HandleOrbitInput();
        HandleZoomInput();
        HandleFollowTarget();
        ApplyTransformations();
    }

    private void HandleOrbitInput()
    {
        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            float mouseX = Mouse.current.delta.ReadValue().x * 0.1f;
            float mouseY = Mouse.current.delta.ReadValue().y * 0.1f;

            _targetYRotation += mouseX * orbitSensitivity * 10f;
            _targetXRotation -= mouseY * orbitSensitivity * 10f;

            _targetXRotation = Mathf.Clamp(_targetXRotation, minPitch, maxPitch);
        }

        _currentYRotation = _targetYRotation;
        _currentXRotation = _targetXRotation;
    }

    private void HandleZoomInput()
    {
        float scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
        // Input System normalizes wheel steps by default. Only the optional
        // legacy Windows input range still reports 120 units per wheel step.
        if (InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange &&
            (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer))
            scroll /= 120f;
        if (scroll != 0f)
        {
            _targetZoom -= scroll * zoomSpeed;
            _targetZoom = Mathf.Clamp(_targetZoom, minZoom, maxZoom);
        }
    }

    private void HandleFollowTarget()
    {
        if (target != null)
        {
            _targetPosition = target.position;
        }
    }

    private void ApplyTransformations()
    {
        // Apply rotation to pivot.
        transform.rotation = Quaternion.Euler(_currentXRotation, _currentYRotation, fixedRotation.z);

        // Smooth zoom.
        _cam.orthographicSize = Mathf.Lerp(_cam.orthographicSize, _targetZoom, smoothing * Time.deltaTime);

        // Smooth pivot translation.
        _truePosition = Vector3.Lerp(_truePosition, _targetPosition, smoothing * Time.deltaTime);

        ApplyPixelSnap(pixelRendererFeature != null ? pixelRendererFeature.settings.width : 640,
            pixelRendererFeature != null ? pixelRendererFeature.settings.height : 360);
    }

    // The renderer calls this again with its actual dimensions, including after quality changes.
    public void ApplyPixelSnap(int width, int height)
    {
        if (_cam == null) return;
        if (usePixelSnap)
        {
            Vector2 texelSize = GetWorldTexelSize(_cam.orthographicSize, _cam.aspect, width, height);
            Vector3 cameraOffset = _cam.transform.position - transform.position;
            Vector3 trueCameraPosition = _truePosition + cameraOffset;
            Vector3 snapped = SnapToGrid(trueCameraPosition, _cam.transform.rotation, texelSize, out Vector2 error);
            transform.position = snapped - cameraOffset;
            PixelPanOffset = new Vector2(error.x / (_cam.orthographicSize * 2f * _cam.aspect),
                error.y / (_cam.orthographicSize * 2f));
        }
        else
        {
            transform.position = _truePosition;
            PixelPanOffset = Vector2.zero;
        }
    }

    public static Vector2 GetWorldTexelSize(float orthographicSize, float aspect, int width, int height)
    {
        return new Vector2(orthographicSize * 2f * aspect / Mathf.Max(1, width),
            orthographicSize * 2f / Mathf.Max(1, height));
    }

    public static Vector3 SnapToGrid(Vector3 position, Quaternion rotation, Vector2 step, out Vector2 error)
    {
        Vector3 local = Quaternion.Inverse(rotation) * position;
        Vector3 snapped = new Vector3(Mathf.Round(local.x / step.x) * step.x,
            Mathf.Round(local.y / step.y) * step.y, local.z);
        error = new Vector2(local.x - snapped.x, local.y - snapped.y);
        return rotation * snapped;
    }
}
