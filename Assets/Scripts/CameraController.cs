using UnityEngine;
using UnityEngine.InputSystem;

public class CameraController : MonoBehaviour
{
    [Header("Movement Settings")]
    public float moveSpeed = 20f;
    public float dragSpeed = 2f;
    public bool useEdgeScrolling = false;
    public float edgeBorderThickness = 15f;

    [Header("Zoom Settings")]
    public float zoomSpeed = 4f;
    public float maxZoomIn = 50f;
    public float maxZoomOut = 20f;
    public float smoothing = 10f;

    [Header("Bounds")]
    public bool useBounds = true;
    public Vector2 maxOffsetFromStart = new Vector2(50f, 50f);

    private Vector3 startPosition;
    private Vector3 targetPosition;
    private float currentZoom = 0f;
    private Vector2 lastMousePosition;

    void Start()
    {
        // Store the initial scene position as the anchor for bounds and zoom
        startPosition = transform.position;
        targetPosition = startPosition;
        currentZoom = 0f;
    }

    void Update()
    {
        if (Keyboard.current == null || Mouse.current == null) return;

        HandleKeyboardMovement();
        HandleMouseDrag();

        if (useEdgeScrolling)
        {
            HandleEdgeScrolling();
        }

        HandleZoom();
        ApplyBounds();
        ApplyTransform();
    }

    private void HandleKeyboardMovement()
    {
        float h = 0f;
        float v = 0f;

        if (Keyboard.current.leftArrowKey.isPressed || Keyboard.current.aKey.isPressed || Keyboard.current.qKey.isPressed) h -= 1f;
        if (Keyboard.current.rightArrowKey.isPressed || Keyboard.current.dKey.isPressed) h += 1f;
        if (Keyboard.current.downArrowKey.isPressed || Keyboard.current.sKey.isPressed) v -= 1f;
        if (Keyboard.current.upArrowKey.isPressed || Keyboard.current.wKey.isPressed || Keyboard.current.zKey.isPressed) v += 1f;

        Vector3 moveDirection = new Vector3(h, 0f, v).normalized;
        targetPosition += moveDirection * moveSpeed * Time.deltaTime;
    }

    private void HandleMouseDrag()
    {
        var mouse = Mouse.current;
        if (mouse.leftButton.wasPressedThisFrame)
        {
            lastMousePosition = mouse.position.ReadValue();
        }

        if (mouse.leftButton.isPressed)
        {
            Vector2 currentMousePosition = mouse.position.ReadValue();
            Vector2 delta = currentMousePosition - lastMousePosition;

            // Invert delta
            Vector3 move = new Vector3(-delta.x, 0f, -delta.y) * dragSpeed * (Time.deltaTime * 10f);

            targetPosition += move;
            lastMousePosition = currentMousePosition;
        }
    }

    private void HandleEdgeScrolling()
    {
        Vector2 mousePos = Mouse.current.position.ReadValue();
        Vector3 pos = targetPosition;

        if (mousePos.y >= Screen.height - edgeBorderThickness) pos.z += moveSpeed * Time.deltaTime;
        if (mousePos.y <= edgeBorderThickness) pos.z -= moveSpeed * Time.deltaTime;
        if (mousePos.x >= Screen.width - edgeBorderThickness) pos.x += moveSpeed * Time.deltaTime;
        if (mousePos.x <= edgeBorderThickness) pos.x -= moveSpeed * Time.deltaTime;

        targetPosition = pos;
    }

    private void HandleZoom()
    {
        float scroll = Mouse.current.scroll.ReadValue().y;
        if (scroll == 0f) return;

        float zoomDelta = scroll * zoomSpeed * Time.deltaTime;
        float nextZoom = Mathf.Clamp(currentZoom + zoomDelta, -maxZoomOut, maxZoomIn);
        float actualDelta = nextZoom - currentZoom;

        currentZoom = nextZoom;
        targetPosition += transform.forward * actualDelta;
    }

    private void ApplyBounds()
    {
        if (!useBounds) return;

        float minX = startPosition.x - maxOffsetFromStart.x;
        float maxX = startPosition.x + maxOffsetFromStart.x;
        float minZ = startPosition.z - maxOffsetFromStart.y;
        float maxZ = startPosition.z + maxOffsetFromStart.y;

        targetPosition.x = Mathf.Clamp(targetPosition.x, minX, maxX);
        targetPosition.z = Mathf.Clamp(targetPosition.z, minZ, maxZ);
    }

    private void ApplyTransform()
    {
        transform.position = Vector3.Lerp(transform.position, targetPosition, Time.deltaTime * smoothing);
    }

    // Draw the allowed movement area
    private void OnDrawGizmosSelected()
    {
        if (!useBounds) return;

        Vector3 center = Application.isPlaying ? startPosition : transform.position;
        Vector3 size = new Vector3(maxOffsetFromStart.x * 2f, 0.1f, maxOffsetFromStart.y * 2f);

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(center, size);
    }
}
