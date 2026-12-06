using RadiationSim.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace RadiationSim.Interaction
{
    /// <summary>
    /// Static-camera mouse interaction: click to select (with outline),
    /// drag horizontally on testbench (or vertically with Shift), Q/E to rotate,
    /// without pausing the simulation.
    /// </summary>
    public sealed class StaticCameraInteraction : MonoBehaviour
    {
        [SerializeField] private MonoBehaviour simulationControllerSource;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private LayerMask interactableMask = ~0;
        [SerializeField] private Vector2 benchHalfExtents = new Vector2(7.5f, 4.8f);

        private ISimulationController _controller;
        private RadiationSim.Simulation.SceneInteractableView _draggedView;
        private Plane _dragPlane;
        private Vector3 _dragOffset;
        private bool _isDragging;
        private float _lastMouseY;

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            _controller = simulationControllerSource as ISimulationController;
            if (_controller == null)
            {
                foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
                {
                    if (mb is ISimulationController sc)
                    {
                        _controller = sc;
                        break;
                    }
                }
            }
        }

        private void Update()
        {
            if (_controller == null || targetCamera == null || Mouse.current == null) return;

            var mouse = Mouse.current;
            var kb = Keyboard.current;
            Vector2 mousePos = mouse.position.ReadValue();

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                    return;

                Ray ray = targetCamera.ScreenPointToRay(mousePos);
                if (Physics.Raycast(ray, out RaycastHit hit, 100f, interactableMask))
                {
                    var view = hit.collider.GetComponentInParent<RadiationSim.Simulation.SceneInteractableView>();
                    if (view != null)
                    {
                        _controller.SelectObject(view.ObjectId);
                        _draggedView = view;
                        _isDragging = true;
                        float planeY = view.transform.position.y;
                        _dragPlane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
                        if (_dragPlane.Raycast(ray, out float enter))
                        {
                            _dragOffset = view.transform.position - ray.GetPoint(enter);
                        }
                        else
                        {
                            _dragOffset = Vector3.zero;
                        }
                        _lastMouseY = mousePos.y;
                        return;
                    }
                }

                _controller.SelectObject(-1);
                _draggedView = null;
                _isDragging = false;
            }

            if (_isDragging && mouse.leftButton.isPressed && _draggedView != null)
            {
                bool shiftHeld = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
                if (shiftHeld)
                {
                    float dy = (mousePos.y - _lastMouseY) * 0.01f;
                    _lastMouseY = mousePos.y;
                    Vector3 pos = _draggedView.transform.position;
                    pos.y = Mathf.Clamp(pos.y + dy, 0f, 2.5f);
                    _draggedView.transform.position = pos;

                    _dragPlane = new Plane(Vector3.up, new Vector3(0f, pos.y, 0f));
                    Ray ray = targetCamera.ScreenPointToRay(mousePos);
                    if (_dragPlane.Raycast(ray, out float enter))
                    {
                        _dragOffset = pos - ray.GetPoint(enter);
                    }
                }
                else
                {
                    Ray ray = targetCamera.ScreenPointToRay(mousePos);
                    if (_dragPlane.Raycast(ray, out float enter))
                    {
                        Vector3 hitPt = ray.GetPoint(enter) + _dragOffset;
                        hitPt.x = Mathf.Clamp(hitPt.x, -benchHalfExtents.x, benchHalfExtents.x);
                        hitPt.z = Mathf.Clamp(hitPt.z, -benchHalfExtents.y, benchHalfExtents.y);
                        hitPt.y = _draggedView.transform.position.y;
                        _draggedView.transform.position = hitPt;
                    }
                    _lastMouseY = mousePos.y;
                }
                _draggedView.SyncToCore();
            }

            if (mouse.leftButton.wasReleasedThisFrame)
            {
                _isDragging = false;
                _draggedView = null;
            }

            if (_controller.SelectedObjectId > 0 && kb != null)
            {
                float rotDir = 0f;
                if (kb.qKey.isPressed) rotDir -= 1f;
                if (kb.eKey.isPressed || kb.rKey.isPressed) rotDir += 1f;
                if (Mathf.Abs(rotDir) > 0.1f)
                {
                    if (_controller.TryGetObjectSnapshot(_controller.SelectedObjectId, out var snap))
                    {
                        float deltaYaw = rotDir * 90f * Time.unscaledDeltaTime;
                        snap.YawDeg = Mathf.Repeat(snap.YawDeg + deltaYaw, 360f);
                        _controller.UpdateObjectProperties(snap);
                    }
                }
                if (kb.deleteKey.wasPressedThisFrame)
                {
                    if (_draggedView != null && _draggedView.ObjectId == _controller.SelectedObjectId)
                    {
                        _isDragging = false;
                        _draggedView = null;
                    }
                    _controller.DeleteSelectedObject();
                }
            }
        }
    }
}
