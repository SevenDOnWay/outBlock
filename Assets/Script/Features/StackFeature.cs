using System;
using System.Collections.Generic;
using Assets.Script.Helper;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.Features {

    [Serializable]
    public class StackFeatureData : BlockFeatureData {
        [Tooltip("Colors under the block's own color, next one first. Each exit through a matching door " +
                 "peels the block to the next color instead of removing it; it leaves for real after the last one.")]
        public List<BlockColor> layersBelow = new List<BlockColor>();

        public override string EditorBadge => layersBelow.Count > 0 ? $"S{layersBelow.Count}" : "S!";

        public override void Validate( LevelSO level, BlockData block, List<string> errors ) {
            if ( layersBelow.Count == 0 ) errors.Add($"Block {block.id}: Stack has no layers.");
            foreach ( var color in layersBelow ) {
                if ( color == BlockColor.None ) {
                    errors.Add($"Block {block.id}: Stack has a layer with color None.");
                    continue;
                }
                if ( level.doors.Count > 0 && !HasDoor(level, color) ) {
                    errors.Add($"Block {block.id}: Stack layer {color} has no {color} door to exit through.");
                }
            }
        }

        public override void Apply( Block block, BuildContext context ) =>
            Attach<StackFeature>(block, context).Init(this);

        static bool HasDoor( LevelSO level, BlockColor color ) {
            foreach ( var door in level.doors ) {
                if ( door.color == color ) return true;
            }
            return false;
        }
    }

    // Leaving through a door peels the block to its next color until no layers are left.
    public class StackFeature : BlockFeature {

        public const string VisualKey = "StackLayer";

        readonly Queue<BlockColor> layers = new Queue<BlockColor>();
        readonly List<GameObject> markers = new List<GameObject>();

        public int LayersLeft => layers.Count;

        internal void Init( StackFeatureData data ) {
            foreach ( var color in data.layersBelow ) {
                if ( color != BlockColor.None ) layers.Enqueue(color);
            }
            RebuildMarkers();
        }

        // The layer slabs show the colors underneath, so they hide while the block is covered.
        public override void OnLookChanged() {
            foreach ( var marker in markers ) {
                if ( marker != null ) marker.SetActive(!Block.IsColorHidden);
            }
        }

        public override bool ConsumeExit() {
            if ( layers.Count == 0 ) return false;
            Block.SetColor(layers.Dequeue());
            RebuildMarkers();
            return true;
        }

        // Size of the lowest slab (fraction of a cell) and how much each slab above it shrinks.
        const float BaseSize = 0.55f;
        const float ShrinkStep = 0.15f;
        const float MinSize = 0.12f;
        const float SlabHeight = 0.08f;

        // A stepped pyramid on top of the block, centered on its shape: the next color is the lowest and
        // widest slab, each later color sits on it a bit smaller. Seen from above that reads as rings —
        // the block's current color outside, then the next color, and so on inward — so nothing is hidden.
        void RebuildMarkers() {
            foreach ( var marker in markers ) Destroy(marker);
            markers.Clear();
            if ( layers.Count == 0 ) return;

            Vector3 center = ShapeCenter();
            float top = Block.CellTop;
            bool customArt = Context.Visuals != null && Context.Visuals.Get(VisualKey) != null;

            int i = 0;
            foreach ( var color in layers ) {
                float size = Mathf.Max(MinSize, BaseSize - i * ShrinkStep);
                Vector3 position = center + Vector3.up * (top + SlabHeight * (i + 0.5f));
                GameObject marker = SpawnVisual(VisualKey, PrimitiveType.Cube, new Vector3(size, SlabHeight, size),
                                                position, Color.white);
                // Custom art keeps its own scale; only shrink it the same way the placeholder shrinks.
                if ( customArt ) {
                    float f = size / BaseSize;
                    marker.transform.localScale = Vector3.Scale(marker.transform.localScale, new Vector3(f, 1f, f));
                }
                RendererTint.Apply(marker, BlockColorPalette.ToColor(color));
                markers.Add(marker);
                i++;
            }
        }

        // Middle of the block's cells, relative to its pivot (the anchor cell).
        Vector3 ShapeCenter() {
            Vector2Int anchor = Block.Anchor;
            Vector3 origin = Context.Builder.CellToWorld(anchor.y, anchor.x);
            Vector3 sum = Vector3.zero;
            foreach ( var offset in Block.Shape ) {
                Vector2Int cell = anchor + offset;
                sum += Context.Builder.CellToWorld(cell.y, cell.x) - origin;
            }
            Vector3 center = sum / Mathf.Max(1, Block.Shape.Count);
            center.y = 0f;
            return center;
        }
    }
}
