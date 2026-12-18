using System;
using System.Collections.Generic;
using Assets.Script.LevelFolder;
using UnityEngine;
using UnityEngine.Serialization;

namespace Assets.Script.Features {

    [Serializable]
    public class LockFeatureData : BlockFeatureData {
        [Tooltip("Blocks that must leave the board (through any door) before this block can be dragged.")]
        [FormerlySerializedAs("movesToUnlock")]
        [Min(1)] public int exitsToUnlock = 1;

        public override string EditorBadge => $"L{exitsToUnlock}";

        public override void Validate( LevelSO level, BlockData block, List<string> errors ) {
            int others = CountOtherLeavers(level, block);
            if ( exitsToUnlock > others ) {
                errors.Add($"Block {block.id}: Lock needs {exitsToUnlock} exits, but only {others} other block(s) " +
                           "can leave the board. It never unlocks.");
            }
        }

        public override void Apply( Block block, BuildContext context ) =>
            Attach<LockFeature>(block, context).Init(this);

        // Painted blocks, other than this one, whose color has a door: the ones that can exit first.
        static int CountOtherLeavers( LevelSO level, BlockData self ) {
            if ( level.blockMap == null ) return 0;
            var painted = new HashSet<int>();
            foreach ( int id in level.blockMap ) {
                if ( id > 0 && id != self.id ) painted.Add(id);
            }
            int count = 0;
            foreach ( var block in level.blocks ) {
                if ( painted.Contains(block.id) && HasDoor(level, block.color) ) count++;
            }
            return count;
        }

        static bool HasDoor( LevelSO level, BlockColor color ) {
            foreach ( var door in level.doors ) {
                if ( door != null && door.color == color ) return true;
            }
            return false;
        }
    }

    // Can't be dragged until exitsToUnlock blocks have left the board through a door.
    public class LockFeature : BlockFeature {

        public const string VisualKey = "Lock";

        int exitsLeft;
        GameObject icon;

        public int ExitsLeft => exitsLeft;
        public override bool AllowsDrag => exitsLeft <= 0;

        internal void Init( LockFeatureData data ) {
            exitsLeft = data.exitsToUnlock;
            icon = SpawnVisual(VisualKey, PrimitiveType.Cube, new Vector3(0.35f, 0.35f, 0.35f),
                               new Vector3(0f, 0.8f, 0f), new Color(0.15f, 0.15f, 0.15f));
            Events.BlockExited += HandleBlockExited;
        }

        void HandleBlockExited( Block exited ) {
            if ( exitsLeft <= 0 || exited == Block ) return;
            exitsLeft--;
            if ( exitsLeft > 0 ) return;
            if ( icon != null ) Destroy(icon);
            Events.BlockExited -= HandleBlockExited;
        }

        void OnDestroy() {
            if ( Context != null ) Events.BlockExited -= HandleBlockExited;
        }
    }
}
