using System;
using Assets.Script.Core;
using Assets.Script.LevelFolder;
using DG.Tweening;
using UnityEngine;

namespace Assets.Script {

    // Listens to InputController and moves the held block across the board one cell at a time,
    // stopping at walls, empty tiles, the board edge and other blocks. Blocks glide to their cell.
    public class BlockDragController : MonoBehaviour {

        [SerializeField] InputController input;
        [SerializeField] LevelLoader loader;

        [Tooltip("How fast blocks glide to their cell. Higher = snappier.")]
        [SerializeField] float followSharpness = 25f;
        [Tooltip("How high the held block lifts off the board, in cells.")]
        [SerializeField] float liftHeight = 0.15f;

        [Header("Door exit")]
        [Tooltip("Seconds a block takes to slide out through its door.")]
        [SerializeField] float exitDuration = 0.35f;
        [Tooltip("Extra cells the block travels past the board edge before it disappears.")]
        [SerializeField] float exitOvershootCells = 1f;

        // A block matched its door and started leaving the board.
        public event Action<Block, DoorData> OnBlockExited;
        // Every block that has a door of its color has left the board.
        public event Action OnLevelCleared;

        LevelBuilder builder;
        BoardState board;
        Block held;
        Vector2Int heldStartAnchor;
        // Set when pushing into a door peeled a stack layer: the finger has to stop pushing out
        // (or the block has to move) before the next push counts, so one push peels one layer.
        bool pushSpent;

        static readonly BoardSide[] Sides = { BoardSide.Top, BoardSide.Bottom, BoardSide.Left, BoardSide.Right };

        public BoardState Board => board;
        bool cleared;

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
            board = new BoardState(level, levelBuilder.Blocks, levelBuilder.Events);
            held = null;
            cleared = false;
        }

        void HandleGrabbed(IDraggableBlock draggable) {
            if (board == null) return;
            held = draggable as Block;
            pushSpent = false;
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

                // Check every cell on the way, so a fast drag can't slide past a door.
                board.Move(held, current);
                ExitResult result = TryExit(held);
                if (result == ExitResult.Allowed) return;
                // A layer peeled on arrival already used up this push.
                pushSpent = result == ExitResult.Consumed;
            }

            TryPushExit(goal);
        }

        // The block couldn't follow the finger any further. If that's because the finger is past a board edge,
        // the player is pushing the block into that edge: let it leave through a door there.
        // This is what lets a block that already sits at its door (or was just peeled/unlocked there) go out.
        void TryPushExit(Vector2Int goal) {
            BoardSide best = BoardSide.Top;
            int bestOvershoot = 0;
            BoardSide other = BoardSide.Top;
            int otherOvershoot = 0;
            foreach (BoardSide side in Sides) {
                if (!board.TouchesSide(held, side)) continue;
                int overshoot = board.Overshoot(held, goal, side);
                if (overshoot <= 0) continue;
                if (overshoot > bestOvershoot) {
                    other = best; otherOvershoot = bestOvershoot;
                    best = side; bestOvershoot = overshoot;
                } else if (overshoot > otherOvershoot) {
                    other = side; otherOvershoot = overshoot;
                }
            }

            if (bestOvershoot == 0) {
                pushSpent = false;
                return;
            }
            if (pushSpent) return;

            // Pushing into a corner: try the edge pushed hardest first, then the other one.
            ExitResult result = TryExit(held, best);
            if (result == ExitResult.Refused && otherOvershoot > 0) result = TryExit(held, other);
            if (result == ExitResult.Consumed) pushSpent = true;
        }

        // Sends the block out through a matching door if it lines up with one (only doors on onlySide, if given).
        // Its features decide first: a lock/cover can refuse, a stack peels a layer and the block stays.
        // Returns Refused when no door fits either.
        ExitResult TryExit(Block block, BoardSide? onlySide = null) {
            if (!board.TryFindExit(block, out DoorData door, out Vector2Int dir, onlySide)) return ExitResult.Refused;
            ExitResult result = block.TryExit();
            if (result != ExitResult.Allowed) return result;

            board.Remove(block);
            builder.Blocks.Remove(block);
            block.BeginExit();
            if (block == held) {
                held = null;
                input.CancelDrag();
            }

            // Slide from the cell it sits on (not from wherever the glide had got to) past the board edge.
            Vector3 from = builder.CellToWorld(block.Anchor.y, block.Anchor.x);
            float cells = BoardState.Extent(block, dir) + exitOvershootCells;
            Vector3 step = builder.CellToWorld(block.Anchor.y + dir.y, block.Anchor.x + dir.x) - from;
            Transform tr = block.transform;
            tr.DOKill();
            DOTween.Sequence()
                .Append(tr.DOMove(from, exitDuration * 0.25f).SetEase(Ease.OutQuad))
                .Append(tr.DOMove(from + step * cells, exitDuration).SetEase(Ease.InQuad))
                .Join(tr.DOScale(Vector3.zero, exitDuration).SetEase(Ease.InBack))
                .SetLink(block.gameObject)
                .OnComplete(() => { if (block != null) Destroy(block.gameObject); });

            // Leaving through a door ends the drag, so it counts as a move.
            builder.Events.RaiseMoveCompleted(block);
            builder.Events.RaiseBlockExited(block);
            OnBlockExited?.Invoke(block, door);
            CheckCleared();
            return ExitResult.Allowed;
        }

        void CheckCleared() {
            if (cleared) return;
            // Locked or covered blocks can't be dragged yet but still have to leave, so don't go by CanDrag.
            // A block whose real color has no door (an obstacle) never has to leave.
            foreach (var block in builder.Blocks) {
                if (block != null && board.HasDoorFor(block.Color)) return;
            }
            cleared = true;
            Debug.Log("Level cleared!");
            OnLevelCleared?.Invoke();
        }

        void Update() {
            if (builder == null) return;

            float t = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
            foreach (var block in builder.Blocks) {
                if (block == null) continue;
                Vector3 target = builder.CellToWorld(block.Anchor.y, block.Anchor.x);
                if (block == held) target += Vector3.up * (liftHeight * builder.CellSize);

                Transform tr = block.transform;
                tr.position = (tr.position - target).sqrMagnitude < 1e-6f ? target : Vector3.Lerp(tr.position, target, t);
            }
        }
    }
}
