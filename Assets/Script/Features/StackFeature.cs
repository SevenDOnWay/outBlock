using System;
using System.Collections.Generic;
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

        // One thin slab per remaining layer on top of the anchor cell, next color lowest.
        void RebuildMarkers() {
            foreach ( var marker in markers ) Destroy(marker);
            markers.Clear();

            int i = 0;
            foreach ( var color in layers ) {
                GameObject marker = SpawnVisual(VisualKey, PrimitiveType.Cube, new Vector3(0.6f, 0.08f, 0.6f),
                                                new Vector3(0f, 0.66f + i * 0.1f, 0f), Color.white);
                RendererTint.Apply(marker, BlockColorPalette.ToColor(color));
                markers.Add(marker);
                i++;
            }
        }
    }
}
