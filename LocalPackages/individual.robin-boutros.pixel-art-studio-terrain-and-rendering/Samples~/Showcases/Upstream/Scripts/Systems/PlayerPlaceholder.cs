using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(Collider))]
public class PlayerPlaceholder : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 5f;

    [Header("Jump")]
    public float jumpForce = 5f;
    public LayerMask groundLayer;
    [SerializeField, Min(0f), Tooltip("Remember a jump pressed shortly before landing.")]
    private float _jumpBufferTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("Allow jumping briefly after leaving an edge.")]
    private float _coyoteTime = 0.1f;

    [Header("Ground Check")]
    [SerializeField, Min(0.01f), Tooltip("Ground probe radius, clamped to fit inside the player collider.")]
    private float _groundCheckRadius = 0.3f;
    [SerializeField, Min(0f), Tooltip("Maximum gap below the collider feet that still counts as grounded.")]
    private float _groundCheckDistance = 0.08f;

    private readonly RaycastHit[] _groundHits = new RaycastHit[16];
    private Rigidbody _rb;
    private Collider _collider;
    private Vector2 _moveInput;
    private bool _isGrounded;
    private float _lastGroundedTime = float.NegativeInfinity;
    private float _lastJumpPressedTime = float.NegativeInfinity;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _collider = GetComponent<Collider>();
        if (_rb == null || _collider == null)
        {
            Debug.LogError("[Player] Movement requires a Rigidbody and a Collider.");
            enabled = false;
            return;
        }

        // Apply ideal physics settings for the player.
        _rb.freezeRotation = true;
        _rb.interpolation = RigidbodyInterpolation.Interpolate;
        _rb.collisionDetectionMode = CollisionDetectionMode.Continuous;

        Debug.Log("[Player] Placeholder initialized successfully.");
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        _moveInput = keyboard == null ? Vector2.zero : new Vector2(
            (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f),
            (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f));

        // Retain the press until a physics tick can consume it, including just before landing.
        if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame)
        {
            _lastJumpPressedTime = Time.time;
        }
    }

    private void FixedUpdate()
    {
        CheckGrounded();
        if (_isGrounded)
        {
            _lastGroundedTime = Time.time;
        }

        Move();
        if (Time.time - _lastJumpPressedTime <= _jumpBufferTime &&
            Time.time - _lastGroundedTime <= _coyoteTime)
        {
            Jump();
        }
    }

    private void CheckGrounded()
    {
        GetGroundProbe(out Vector3 origin, out float radius, out float distance);
        _isGrounded = false;
        if (_rb.linearVelocity.y > 0.1f) return;

        // Start above the feet so resting contact and small overlaps cannot hide the floor.
        // Ignore the player's own body and triggers, even when they share the ground layer.
        int count = Physics.SphereCastNonAlloc(origin, radius, Vector3.down, _groundHits,
            distance, groundLayer, QueryTriggerInteraction.Ignore);
        var hits = count == _groundHits.Length
            ? Physics.SphereCastAll(origin, radius, Vector3.down, distance, groundLayer, QueryTriggerInteraction.Ignore)
            : _groundHits;
        if (hits != _groundHits) count = hits.Length;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.attachedRigidbody == _rb || hits[i].normal.y < 0.5f) continue;
            _isGrounded = true;
            break;
        }
    }

    private void GetGroundProbe(out Vector3 origin, out float radius, out float distance)
    {
        var bounds = _collider.bounds;
        radius = Mathf.Max(0.001f, Mathf.Min(_groundCheckRadius, bounds.extents.x * 0.9f, bounds.extents.y * 0.9f, bounds.extents.z * 0.9f));
        float margin = Mathf.Max(0.01f, _groundCheckDistance);
        origin = bounds.center + Vector3.up * margin;
        distance = bounds.extents.y - radius + margin * 2f;
    }

    private void Move()
    {
        // Project camera vectors onto the XZ plane.
        var camera = Camera.main;
        Vector3 camForward = camera != null ? camera.transform.forward : Vector3.forward;
        camForward.y = 0f;
        camForward.Normalize();

        Vector3 camRight = camera != null ? camera.transform.right : Vector3.right;
        camRight.y = 0f;
        camRight.Normalize();

        // Calculate direction based on camera perspective.
        Vector3 moveDir = (camForward * _moveInput.y + camRight * _moveInput.x).normalized;

        // Use linearVelocity for Unity 6 compatibility.
        _rb.linearVelocity = new Vector3(moveDir.x * moveSpeed, _rb.linearVelocity.y, moveDir.z * moveSpeed);
    }

    private void Jump()
    {
        _lastJumpPressedTime = float.NegativeInfinity;
        _lastGroundedTime = float.NegativeInfinity;
        _isGrounded = false;
        // A buffered landing jump should not lose its impulse to downward velocity.
        var velocity = _rb.linearVelocity;
        velocity.y = Mathf.Max(0f, velocity.y);
        _rb.linearVelocity = velocity;
        _rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
    }

    private void OnDisable()
    {
        _moveInput = Vector2.zero;
        _isGrounded = false;
        _lastGroundedTime = float.NegativeInfinity;
        _lastJumpPressedTime = float.NegativeInfinity;
    }

    private void OnDrawGizmosSelected()
    {
        _collider = GetComponent<Collider>();
        if (_collider == null)
        {
            return;
        }

        GetGroundProbe(out Vector3 origin, out float radius, out float distance);
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(origin, radius);
        Gizmos.DrawLine(origin, origin + Vector3.down * distance);
        Gizmos.DrawWireSphere(origin + Vector3.down * distance, radius);
    }
}
