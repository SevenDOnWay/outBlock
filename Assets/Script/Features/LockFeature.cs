using System;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.Features {

    [Serializable]
    public class LockFeatureData : BlockFeatureData {
        [Tooltip("Moves the player must make (with any block) before this block can be dragged.")]
        [Min(1)] public int movesToUnlock = 3;

        public override string EditorBadge => $"L{movesToUnlock}";

        public override void Apply( Block block, BuildContext context ) =>
            Attach<LockFeature>(block, context).Init(this);
    }

    // Can't be dragged until the player has made movesToUnlock moves.
    public class LockFeature : BlockFeature {

        public const string VisualKey = "Lock";

        int movesLeft;
        GameObject icon;

        public int MovesLeft => movesLeft;
        public override bool AllowsDrag => movesLeft <= 0;

        internal void Init( LockFeatureData data ) {
            movesLeft = data.movesToUnlock;
            icon = SpawnVisual(VisualKey, PrimitiveType.Cube, new Vector3(0.35f, 0.35f, 0.35f),
                               new Vector3(0f, 0.8f, 0f), new Color(0.15f, 0.15f, 0.15f));
            Events.MoveCompleted += HandleMoveCompleted;
        }

        void HandleMoveCompleted( Block moved ) {
            if ( movesLeft <= 0 ) return;
            movesLeft--;
            if ( movesLeft <= 0 && icon != null ) Destroy(icon);
        }

        void OnDestroy() {
            if ( Context != null ) Events.MoveCompleted -= HandleMoveCompleted;
        }
    }
}
