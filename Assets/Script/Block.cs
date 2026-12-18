using System.Collections.Generic;
using Assets.Script.Core;
using Assets.Script.Features;
using Assets.Script.Helper;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script {
    public class Block : MonoBehaviour, IDraggableBlock {

        public int Id { get; private set; }


        public BlockColor Color { get; private set; }

        public BlockColor DisplayColor => IsColorHidden ? BlockColor.None : Color;

        // True while a feature (a cover) keeps the player from seeing what this block is.
        public bool IsColorHidden {
            get {
                foreach ( var feature in features ) {
                    if ( feature.HidesColor ) return true;
                }
                return false;
            }
        }

        public Vector2Int Anchor { get; private set; }

        public IReadOnlyList<Vector2Int> Shape => shape;
        readonly List<Vector2Int> shape = new List<Vector2Int>();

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

        public bool IsExiting { get; private set; }

        public void BeginExit() => IsExiting = true;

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

        public void RefreshTint() {
            UnityEngine.Color tint = BlockColorPalette.ToColor(DisplayColor);
            foreach ( var visual in cellVisuals ) {
                if ( visual != null ) RendererTint.Apply(visual, tint);
            }
            foreach ( var feature in features ) feature.OnLookChanged();
        }

        public T GetFeature<T>() where T : BlockFeature {
            foreach ( var feature in features ) {
                if ( feature is T match ) return match;
            }
            return null;
        }

        internal void AddFeature( BlockFeature feature ) => features.Add(feature);

        public bool CanExit {
            get {
                foreach ( var feature in features ) {
                    if ( !feature.AllowsExit ) return false;
                }
                return true;
            }
        }

        public ExitResult TryExit() {
            if ( !CanExit ) return ExitResult.Refused;

            foreach ( var feature in features ) {
                if ( feature.ConsumeExit() ) return ExitResult.Consumed;
            }

            return ExitResult.Allowed;
        }
    }
}
