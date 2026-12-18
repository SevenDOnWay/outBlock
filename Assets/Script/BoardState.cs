using System.Collections.Generic;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {

    // Which block sits on which cell. Cells are (x = col, y = row), row 0 at the top.
    public class BoardState {

        readonly LevelSO level;
        readonly LevelEvents events;
        readonly Block[] occupants;

        public int Rows => level.maxRows;
        public int Cols => level.maxCols;

        // events supplies the exit count and delivered keys that open locked doors. Without it every door counts as open.
        public BoardState(LevelSO level, IEnumerable<Block> blocks, LevelEvents events = null) {
            this.level = level;
            this.events = events;
            occupants = new Block[level.maxRows * level.maxCols];
            foreach (var block in blocks) Occupy(block);
        }

        public bool InBounds(Vector2Int cell) => cell.x >= 0 && cell.x < Cols && cell.y >= 0 && cell.y < Rows;

        public Block GetOccupant(Vector2Int cell) => InBounds(cell) ? occupants[Index(cell)] : null;

        // True if every cell of the block, moved to this anchor, is on floor and not taken by another block.
        public bool CanPlace(Block block, Vector2Int anchor) {
            foreach (var offset in block.Shape) {
                Vector2Int cell = anchor + offset;
                if (!InBounds(cell)) return false;
                int i = Index(cell);
                if (level.tiles == null || i >= level.tiles.Length || level.tiles[i] != (int)TileTypeId.Floor) return false;
                Block other = occupants[i];
                if (other != null && other != block) return false;
            }
            return true;
        }

        public void Move(Block block, Vector2Int anchor) {
            Vacate(block);
            block.SetAnchor(anchor);
            Occupy(block);
        }

        public void Remove(Block block) => Vacate(block);

        // Locked doors open once enough blocks have left the board and, if they need one, their key has.
        public bool IsDoorOpen(DoorData door) => events == null || door.IsOpen(events);

        // A block can leave through a door when:
        // - the door is open (enough blocks have left, and its key has arrived if it needs one),
        // - it is draggable and the door has the color the player sees (a covered block matches nothing),
        // - it touches the board edge the door sits on,
        // - every cell of it lines up with the door's span (a 3-wide block won't fit a 2-wide door),
        // - nothing (wall, empty tile, other block) sits between any of its cells and that edge.
        // Features get the last word through Block.TryExit(), which the caller asks after this.
        // Pass onlySide to consider only doors on that edge.
        // Returns the door and the cell direction the block leaves in.
        public bool TryFindExit(Block block, out DoorData exitDoor, out Vector2Int direction, BoardSide? onlySide = null) {
            exitDoor = null;
            direction = Vector2Int.zero;
            if (block == null || !block.CanDrag || level.doors == null) return false;

            foreach (var door in level.doors) {
                if (door == null || door.color == BlockColor.None || door.color != block.DisplayColor) continue;
                if (onlySide.HasValue && door.side != onlySide.Value) continue;
                if (!IsDoorOpen(door)) continue;
                Vector2Int dir = SideDirection(door.side);
                if (!TouchesSide(block, door.side)) continue;
                if (!FitsDoorSpan(block, door)) continue;
                if (!PathClear(block, dir)) continue;

                exitDoor = door;
                direction = dir;
                return true;
            }
            return false;
        }

        public bool HasDoorFor(BlockColor color) {
            if (level.doors == null || color == BlockColor.None) return false;
            foreach (var door in level.doors) {
                if (door != null && door.color == color) return true;
            }
            return false;
        }

        // Cell direction pointing out of the board through that side. Row 0 is the top.
        public static Vector2Int SideDirection(BoardSide side) {
            switch (side) {
                case BoardSide.Top: return new Vector2Int(0, -1);
                case BoardSide.Bottom: return new Vector2Int(0, 1);
                case BoardSide.Left: return new Vector2Int(-1, 0);
                default: return new Vector2Int(1, 0);
            }
        }

        // How many cells past that side the block would stick out if its anchor were at anchor (0 if none).
        // Used to tell when the finger is pushing a block out through an edge it can't move past.
        public int Overshoot(Block block, Vector2Int anchor, BoardSide side) {
            int most = 0;
            foreach (var offset in block.Shape) {
                Vector2Int cell = anchor + offset;
                int past;
                switch (side) {
                    case BoardSide.Top: past = -cell.y; break;
                    case BoardSide.Bottom: past = cell.y - (Rows - 1); break;
                    case BoardSide.Left: past = -cell.x; break;
                    default: past = cell.x - (Cols - 1); break;
                }
                if (past > most) most = past;
            }
            return most;
        }

        public bool TouchesSide(Block block, BoardSide side) {
            foreach (var cell in block.Cells) {
                switch (side) {
                    case BoardSide.Top: if (cell.y == 0) return true; break;
                    case BoardSide.Bottom: if (cell.y == Rows - 1) return true; break;
                    case BoardSide.Left: if (cell.x == 0) return true; break;
                    case BoardSide.Right: if (cell.x == Cols - 1) return true; break;
                }
            }
            return false;
        }

        static bool FitsDoorSpan(Block block, DoorData door) {
            bool horizontal = door.side == BoardSide.Top || door.side == BoardSide.Bottom;
            int last = door.start + door.length - 1;
            foreach (var cell in block.Cells) {
                int along = horizontal ? cell.x : cell.y;
                if (along < door.start || along > last) return false;
            }
            return true;
        }

        // Every cell must be able to slide straight out over floor that is free or the block's own.
        bool PathClear(Block block, Vector2Int dir) {
            foreach (var start in block.Cells) {
                for (Vector2Int cell = start + dir; InBounds(cell); cell += dir) {
                    int i = Index(cell);
                    Block other = occupants[i];
                    if (other == block) continue;
                    if (other != null) return false;
                    if (level.tiles == null || i >= level.tiles.Length || level.tiles[i] != (int)TileTypeId.Floor) return false;
                }
            }
            return true;
        }

        // How many cells the block spans along a direction (its depth when leaving that way).
        public static int Extent(Block block, Vector2Int dir) {
            int min = int.MaxValue, max = int.MinValue;
            foreach (var cell in block.Cells) {
                int v = dir.x != 0 ? cell.x : cell.y;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            return block.Cells.Count == 0 ? 0 : max - min + 1;
        }

        void Occupy(Block block) {
            foreach (var cell in block.Cells) {
                if (InBounds(cell)) occupants[Index(cell)] = block;
            }
        }

        void Vacate(Block block) {
            foreach (var cell in block.Cells) {
                if (InBounds(cell) && occupants[Index(cell)] == block) occupants[Index(cell)] = null;
            }
        }

        int Index(Vector2Int cell) => cell.y * Cols + cell.x;
    }
}
