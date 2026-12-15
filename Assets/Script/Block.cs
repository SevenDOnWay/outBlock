using System.Collections.Generic;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {
    public class Block : MonoBehaviour, IDraggableBlock {

        [SerializeField] bool isDraggable = true;

        public int Id { get; private set; }
        public BlockColor Color { get; private set; }

        // Board cell (x = col, y = row) the block's pivot sits on.
        public Vector2Int Anchor { get; private set; }

        // The block's cells as offsets from Anchor. Fixed for the block's lifetime.
        public IReadOnlyList<Vector2Int> Shape => shape;
        readonly List<Vector2Int> shape = new List<Vector2Int>();

        // Board cells the block covers right now (Anchor + each Shape offset).
        public IReadOnlyList<Vector2Int> Cells => cells;
        readonly List<Vector2Int> cells = new List<Vector2Int>();

        public Transform Transform => gameObject.transform;

        public bool CanDrag => isDraggable;

        // occupiedCells[0] becomes the anchor, which is where the builder puts the pivot.
        public void Initialize(int id, BlockColor color, bool draggable, IReadOnlyList<Vector2Int> occupiedCells) {
            Id = id;
            Color = color;
            isDraggable = draggable;

            shape.Clear();
            Vector2Int anchor = occupiedCells[0];
            foreach (var cell in occupiedCells) shape.Add(cell - anchor);
            SetAnchor(anchor);
        }

        public void SetAnchor(Vector2Int anchor) {
            Anchor = anchor;
            cells.Clear();
            foreach (var offset in shape) cells.Add(anchor + offset);
        }
    }
}
