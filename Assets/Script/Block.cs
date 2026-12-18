using System.Collections.Generic;
using Assets.Script.Features;
using Assets.Script.Helper;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {

    public enum ExitResult {
        Refused,  // a feature keeps the block from leaving right now
        Consumed, // a feature used up the exit (e.g. a stack peeled a layer): the block stays on the board
        Allowed,  // the block leaves the board
    }

    // A block on the board. Special behavior (lock, stack, cover…) comes from BlockFeature components
    // on the same object; this class only combines their answers and never names a feature.
    public class Block : MonoBehaviour, IDraggableBlock {

        public int Id { get; private set; }

        // The block's real color, used to match doors. Changes when a stack peels a layer.
        public BlockColor Color { get; private set; }

        // The color the player sees: None (grey) while a feature hides it.
        public BlockColor DisplayColor {
            get {
                foreach ( var feature in features ) {
                    if ( feature.HidesColor ) return BlockColor.None;
                }
                return Color;
            }
        }

        // Board cell (x = col, y = row) the block's pivot sits on.
        public Vector2Int Anchor { get; private set; }

        // The block's cells as offsets from Anchor. Fixed for the block's lifetime.
        public IReadOnlyList<Vector2Int> Shape => shape;
        readonly List<Vector2Int> shape = new List<Vector2Int>();

        // Board cells the block covers right now (Anchor + each Shape offset).
        public IReadOnlyList<Vector2Int> Cells => cells;
        readonly List<Vector2Int> cells = new List<Vector2Int>();

        public IReadOnlyList<BlockFeature> Features => features;
        readonly List<BlockFeature> features = new List<BlockFeature>();

        // The objects that show the block's color (one per cell). Feature visuals are not in here.
        readonly List<GameObject> cellVisuals = new List<GameObject>();

        public Transform Transform => gameObject.transform;

        public bool CanDrag {
            get {
                if ( IsExiting ) return false;
                foreach ( var feature in features ) {
                    if ( !feature.AllowsDrag ) return false;
                }
                return true;
            }
        }

        // True once the block has started leaving through a door. It is off the board from then on.
        public bool IsExiting { get; private set; }

        public void BeginExit() => IsExiting = true;

        // occupiedCells[0] becomes the anchor, which is where the builder puts the pivot.
        public void Initialize( int id, BlockColor color, IReadOnlyList<Vector2Int> occupiedCells,
                                IEnumerable<GameObject> cellObjects ) {
            Id = id;
            Color = color;

            shape.Clear();
            Vector2Int anchor = occupiedCells[0];
            foreach ( var cell in occupiedCells ) shape.Add(cell - anchor);
            SetAnchor(anchor);

            cellVisuals.Clear();
            cellVisuals.AddRange(cellObjects);
        }

        // Height of the top of the block's cells above its pivot, so feature visuals can sit on it
        // whatever cell prefab is used. Falls back to the placeholder cube's height.
        public float CellTop {
            get {
                float top = float.MinValue;
                foreach ( var visual in cellVisuals ) {
                    if ( visual == null ) continue;
                    foreach ( var renderer in visual.GetComponentsInChildren<Renderer>() ) {
                        top = Mathf.Max(top, renderer.bounds.max.y);
                    }
                }
                return top == float.MinValue ? 0.6f : top - transform.position.y;
            }
        }

        public void SetAnchor( Vector2Int anchor ) {
            Anchor = anchor;
            cells.Clear();
            foreach ( var offset in shape ) cells.Add(anchor + offset);
        }

        public void SetColor( BlockColor color ) {
            if ( Color == color ) return;
            Color = color;
            RefreshTint();
        }

        // Re-applies DisplayColor to the cells. Call after anything that changes what the player should see.
        public void RefreshTint() {
            // Fully qualified: inside Block, "Color" means the Color property.
            UnityEngine.Color tint = BlockColorPalette.ToColor(DisplayColor);
            foreach ( var visual in cellVisuals ) {
                if ( visual != null ) RendererTint.Apply(visual, tint);
            }
        }

        public T GetFeature<T>() where T : BlockFeature {
            foreach ( var feature in features ) {
                if ( feature is T match ) return match;
            }
            return null;
        }

        internal void AddFeature( BlockFeature feature ) => features.Add(feature);

        // Ask before removing the block through a door. Only call this once the door matches the block's Color.
        public ExitResult TryExit() {
            foreach ( var feature in features ) {
                if ( !feature.AllowsExit ) return ExitResult.Refused;
            }
            foreach ( var feature in features ) {
                if ( feature.ConsumeExit() ) return ExitResult.Consumed;
            }
            return ExitResult.Allowed;
        }
    }
}
