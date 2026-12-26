using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class CameraController : MonoBehaviour
{
    [Header("Movement Settings")]
    public bool canMove = true;
    [SerializeField] private float moveSpeed = 20f;
    [SerializeField] private float dragSpeed = 2f;
    [SerializeField] private bool useEdgeScrolling = false;
    [SerializeField] private float edgeBorderThickness = 15f;

    [Header("Zoom Settings")]
    [SerializeField] private float zoomSpeed = 220f;
    [SerializeField] private float maxZoomIn = 114f;
    [SerializeField] private float maxZoomOut = 100f;
    [SerializeField] private float smoothing = 10f;

    [Header("Bounds")]
    [SerializeField] private bool useBounds = true;
    [SerializeField] private float maxSideOffset = 100f;
    [SerializeField] private float maxForwardOffset = 150f;
    [SerializeField] private float maxBackwardOffset = 50f;

    private Vector3 startPosition;
    private Vector3 targetPosition;
    private float currentZoom = 0f;
    private Vector2 lastMousePosition;
    private bool isDragging = false;

    void Start()
    {
        // Store the initial scene position 
        startPosition = transform.position;
        targetPosition = startPosition;
        currentZoom = 0f;
    }

    void Update()
    {
        if (Keyboard.current == null || Mouse.current == null) return;

        if (!canMove) return;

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

    private bool IsPointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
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
            // Trying to prevent dragging when clicking on UI elements but doesn't work
            if (!IsPointerOverUI())
            {
                isDragging = true;
                lastMousePosition = mouse.position.ReadValue();
            }
        }

        if (mouse.leftButton.wasReleasedThisFrame)
        {
            isDragging = false;
        }

        if (isDragging && mouse.leftButton.isPressed)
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
        if (IsPointerOverUI()) return;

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
        // Prevent zooming when scrolling over UI elements (like dropdowns or lists)
        if (IsPointerOverUI()) return;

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

        float minX = startPosition.x - maxSideOffset;
        float maxX = startPosition.x + maxSideOffset;
        float minZ = startPosition.z - maxBackwardOffset;
        float maxZ = startPosition.z + maxForwardOffset;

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

        Vector3 anchor = Application.isPlaying ? startPosition : transform.position;
        Vector3 center = new Vector3(
            anchor.x,
            anchor.y,
            anchor.z + (maxForwardOffset - maxBackwardOffset) * 0.5f
        );
        Vector3 size = new Vector3(
            maxSideOffset * 2f,
            0.1f,
            maxForwardOffset + maxBackwardOffset
        );

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(center, size);
    }

    public void ResetCameraPosition()
    {
        transform.position = startPosition;
        currentZoom = 0f;
    }
}
