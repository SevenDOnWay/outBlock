using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VContainer;

namespace Assets.Script {
    class InputController : MonoBehaviour {
        [Tooltip("Button action bound to <Pointer>/press (mouse left button, primary touch, pen tip). Leave empty to use a built-in one.")]
        [SerializeField] InputActionReference press;

        [SerializeField] LayerMask blockLayers = 1 << 10;

        [Tooltip("Normal of the plane the board lies on: (0,1,0) for a board on XZ, (0,0,-1) for a board on XY.")]
        [SerializeField] Vector3 boardNormal = Vector3.up;

        [Tooltip("How far the pointer must move, in inches, before a press counts as a drag. Keeps taps from nudging blocks.")]
        [SerializeField] float dragThresholdInches = 0.04f;

        [SerializeField] float maxRayDistance = 500f;

        //[Inject] CameraController cameraController;

        // Pointer went down on a draggable block.
        public event Action<IDraggableBlock> OnBlockGrabbed;

        // Where the block's pivot should be to stay under the finger (grab offset included).
        // Fired only once the pointer has passed the drag threshold, and only when the target changes.
        public event Action<IDraggableBlock, Vector3> OnBlockDragged;

        // Pointer released normally. Fired for taps too (grab with no drag).
        public event Action<IDraggableBlock> OnBlockReleased;

        // Drag ended without a release: app lost focus, device unplugged, block destroyed, controller disabled.
        // Listeners should snap the block back to a valid cell.
        public event Action<IDraggableBlock> OnBlockDragCanceled;

        // Lets the camera controller skip panning while a block is held.
        public bool IsHoldingBlock => heldBlock != null;

        InputAction pressAction;
        bool ownsAction;

        IDraggableBlock heldBlock;
        Pointer activePointer;
        Camera dragCamera;
        Plane dragPlane;
        Vector3 grabOffset;
        Vector2 pressScreenPos;
        Vector3 lastTarget;
        bool dragStarted;

        static readonly List<RaycastResult> uiHits = new();

        void Awake() {
            if ( press != null && press.action != null ) {
                pressAction = press.action;
            }
            else {
                pressAction = new InputAction("BlockPress", InputActionType.Button, "<Pointer>/press");
                ownsAction = true;
            }
        }

        void OnEnable() {
            // Enable the action itself rather than a separate map, so it works even if the
            // referenced action lives in a map nobody else enables.
            pressAction.Enable();
        }

        void OnDisable() {
            CancelDrag();
            // Don't disable a shared action from an asset: other scripts may be using it.
            if ( ownsAction ) pressAction.Disable();
        }

        void OnDestroy() {
            if ( ownsAction ) pressAction.Dispose();
        }

        // Phone call, notification shade, alt-tab: the release may never arrive.
        void OnApplicationFocus( bool hasFocus ) {
            if ( !hasFocus ) CancelDrag();
        }

        void OnApplicationPause( bool paused ) {
            if ( paused ) CancelDrag();
        }

        // Polled in Update rather than in action callbacks, so the UI check and raycast
        // run in a normal frame and a press + release inside one frame still works.
        void Update() {
            if ( heldBlock == null && pressAction.WasPressedThisFrame() ) {
                TryGrab();
            }

            if ( heldBlock != null ) {
                UpdateHeld();
            }
        }

        void TryGrab() {
            // Read from the device that pressed; Pointer.current can be another device.
            Pointer pointer = pressAction.activeControl?.device as Pointer ?? Pointer.current;
            if ( pointer == null ) return;

            Vector2 screenPos = pointer.position.ReadValue();

            //Camera cam = cameraController != null ? cameraController.Camera : Camera.main;

            Camera cam = Camera.main;

            if ( cam == null ) return;
            if ( !cam.pixelRect.Contains(screenPos) ) return;
            if ( IsOverUI(screenPos) ) return;

            Ray ray = cam.ScreenPointToRay(screenPos);
            if ( !Physics.Raycast(ray, out RaycastHit hit, maxRayDistance, blockLayers, QueryTriggerInteraction.Ignore) ) return;

            IDraggableBlock block = hit.collider.GetComponentInParent<IDraggableBlock>();
            if ( block == null || !block.CanDrag ) return;

            heldBlock = block;
            activePointer = pointer;
            dragCamera = cam;
            // Drag on a plane parallel to the board, through the point we grabbed,
            // and keep the offset so the block doesn't jump its pivot under the finger.
            dragPlane = new Plane(boardNormal.normalized, hit.point);
            grabOffset = block.Transform.position - hit.point;
            pressScreenPos = screenPos;
            lastTarget = block.Transform.position;
            dragStarted = false;

            OnBlockGrabbed?.Invoke(block);
        }

        void UpdateHeld() {
            if ( !activePointer.added || IsGone(heldBlock) ) {
                CancelDrag();
                return;
            }

            Vector2 screenPos = activePointer.position.ReadValue();

            if ( !dragStarted ) {
                float threshold = DragThresholdPixels();
                if ( (screenPos - pressScreenPos).sqrMagnitude >= threshold * threshold ) {
                    dragStarted = true;
                }
            }

            if ( dragStarted && TryGetPlanePoint(screenPos, out Vector3 point) ) {
                Vector3 target = point + grabOffset;
                if ( target != lastTarget ) {
                    lastTarget = target;
                    OnBlockDragged?.Invoke(heldBlock, target);
                    // A listener may have ended the drag (e.g. the block left through a door).
                    if ( heldBlock == null ) return;
                }
            }

            // Release is read from the owning device only, not from the shared action.
            if ( !activePointer.press.isPressed ) {
                IDraggableBlock block = heldBlock;
                ClearHold();
                OnBlockReleased?.Invoke(block);
            }
        }

        // Ends the current drag without a release. Safe to call when nothing is held.
        public void CancelDrag() {
            if ( heldBlock == null ) return;
            IDraggableBlock block = heldBlock;
            ClearHold();
            OnBlockDragCanceled?.Invoke(block);
        }

        void ClearHold() {
            heldBlock = null;
            activePointer = null;
            dragCamera = null;
            dragStarted = false;
        }

        bool TryGetPlanePoint( Vector2 screenPos, out Vector3 point ) {
            Ray ray = dragCamera.ScreenPointToRay(screenPos);
            if ( dragPlane.Raycast(ray, out float enter) ) {
                point = ray.GetPoint(enter);
                return true;
            }
            point = default;
            return false;
        }

        float DragThresholdPixels() {
            // Screen.dpi is 0 on some devices and in some editor setups.
            return Screen.dpi > 0f ? Mathf.Max(2f, dragThresholdInches * Screen.dpi) : 8f;
        }

        // Raycasts the UI directly instead of IsPointerOverGameObject(), which depends on
        // script order relative to the EventSystem and on which pointer id it guesses for touch.
        static bool IsOverUI( Vector2 screenPos ) {
            EventSystem eventSystem = EventSystem.current;
            if ( eventSystem == null ) return false;

            var data = new PointerEventData(eventSystem) { position = screenPos };
            uiHits.Clear();
            eventSystem.RaycastAll(data, uiHits);
            return uiHits.Count > 0;
        }

        // A destroyed MonoBehaviour behind an interface isn't == null in C#, only through UnityEngine.Object.
        static bool IsGone( IDraggableBlock block ) {
            return block is UnityEngine.Object obj && obj == null;
        }
    }
}