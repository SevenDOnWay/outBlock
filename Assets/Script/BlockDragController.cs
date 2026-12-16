using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {

    // Listens to InputController and moves the held block across the board one cell at a time,
    // stopping at walls, empty tiles, the board edge and other blocks. Blocks glide to their cell.
    public class BlockDragController : MonoBehaviour {

        [SerializeField] InputController input;
        [SerializeField] LevelLoader loader;

        [Tooltip("How fast blocks glide to their cell. Higher = snappier.")]
        [SerializeField] float followSharpness = 25f;
        [Tooltip("How high the held block lifts off the board.")]
        [SerializeField] float liftHeight = 0.15f;

        LevelBuilder builder;
        BoardState board;
        Block held;
        Vector2Int heldStartAnchor;

        public BoardState Board => board;

        void OnEnable() {
            input.OnBlockGrabbed += HandleGrabbed;
            input.OnBlockDragged += HandleDragged;
            input.OnBlockReleased += HandleReleased;
            input.OnBlockDragCanceled += HandleReleased;
            loader.OnLevelLoaded += HandleLevelLoaded;

            // The level may have been built before this component was enabled.
            if (loader.Builder != null) HandleLevelLoaded(loader.Level, loader.Builder);
        }

        void OnDisable() {
            input.OnBlockGrabbed -= HandleGrabbed;
            input.OnBlockDragged -= HandleDragged;
            input.OnBlockReleased -= HandleReleased;
            input.OnBlockDragCanceled -= HandleReleased;
            loader.OnLevelLoaded -= HandleLevelLoaded;
            held = null;
        }

        void HandleLevelLoaded(LevelSO level, LevelBuilder levelBuilder) {
            builder = levelBuilder;
            board = new BoardState(level, levelBuilder.Blocks);
            held = null;
        }

        void HandleGrabbed(IDraggableBlock draggable) {
            if (board == null) return;
            held = draggable as Block;
            if (held != null) heldStartAnchor = held.Anchor;
        }

        // Also handles canceled drags: the block stays where the drag left it, so that still counts as a move.
        void HandleReleased(IDraggableBlock draggable) {
            if (held == null || draggable as Block != held) return;
            Block moved = held;
            held = null;
            if (moved.Anchor != heldStartAnchor) builder.Events.RaiseMoveCompleted(moved);
        }

        // targetPosition is where the pivot would be if it followed the finger freely.
        void HandleDragged(IDraggableBlock draggable, Vector3 targetPosition) {
            if (held == null || draggable as Block != held) return;

            Vector2Int goal = builder.WorldToCell(targetPosition);
            Vector2Int current = held.Anchor;

            // Step one cell at a time so a fast drag can't jump through a wall or another block.
            // Try the axis with the most distance left first, then the other one, so blocks slide around corners.
            int maxSteps = board.Rows + board.Cols;
            for (int i = 0; i < maxSteps && current != goal; i++) {
                Vector2Int delta = goal - current;
                Vector2Int stepX = new Vector2Int(System.Math.Sign(delta.x), 0);
                Vector2Int stepY = new Vector2Int(0, System.Math.Sign(delta.y));
                bool xFirst = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y);
                Vector2Int first = xFirst ? stepX : stepY;
                Vector2Int second = xFirst ? stepY : stepX;

                if (first != Vector2Int.zero && board.CanPlace(held, current + first)) current += first;
                else if (second != Vector2Int.zero && board.CanPlace(held, current + second)) current += second;
                else break;
            }

            if (current != held.Anchor) board.Move(held, current);
        }

        void Update() {
            if (builder == null) return;

            float t = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            foreach (var block in builder.Blocks) {
                if (block == null) continue;
                Vector3 target = builder.CellToWorld(block.Anchor.y, block.Anchor.x);
                if (block == held) target += Vector3.up * liftHeight;

                Transform tr = block.transform;
                tr.position = (tr.position - target).sqrMagnitude < 1e-6f ? target : Vector3.Lerp(tr.position, target, t);
            }
        }
    }
}
