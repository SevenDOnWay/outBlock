using System;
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

        // Whether the lock can ever open depends on the other blocks' locks and on locked doors, so the level
        // editor checks it for the whole level at once (LevelSOEditor.ValidateExitOrder), not here.

        public override void Apply( Block block, BuildContext context ) =>
            Attach<LockFeature>(block, context).Init(this);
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
