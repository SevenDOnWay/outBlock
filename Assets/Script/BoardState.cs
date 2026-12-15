using System.Collections.Generic;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {

    // Which block sits on which cell. Cells are (x = col, y = row), row 0 at the top.
    public class BoardState {

        readonly LevelSO level;
        readonly Block[] occupants;

        public int Rows => level.maxRows;
        public int Cols => level.maxCols;

        public BoardState(LevelSO level, IEnumerable<Block> blocks) {
            this.level = level;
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
