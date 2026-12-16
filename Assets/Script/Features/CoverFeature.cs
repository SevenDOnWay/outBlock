using System;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.Features {

    [Serializable]
    public class CoverFeatureData : BlockFeatureData {
        [Tooltip("Moves the player must make (with any block) before the block's color is revealed.")]
        [Min(1)] public int movesToReveal = 2;

        [Tooltip("Whether the player can drag the block while its color is still hidden.")]
        public bool draggableWhileCovered = true;

        public override string EditorBadge => $"?{movesToReveal}";

        public override void Apply( Block block, BuildContext context ) =>
            Attach<CoverFeature>(block, context).Init(this);
    }

    // Shows the block grey and keeps it from exiting until the player has made movesToReveal moves.
    public class CoverFeature : BlockFeature {

        int movesLeft;
        bool draggableWhileCovered;

        public bool IsCovered => movesLeft > 0;

        public override bool HidesColor => IsCovered;
        public override bool AllowsExit => !IsCovered;
        public override bool AllowsDrag => draggableWhileCovered || !IsCovered;

        internal void Init( CoverFeatureData data ) {
            movesLeft = data.movesToReveal;
            draggableWhileCovered = data.draggableWhileCovered;
            Events.MoveCompleted += HandleMoveCompleted;
        }

        void HandleMoveCompleted( Block moved ) {
            if ( movesLeft <= 0 ) return;
            movesLeft--;
            if ( movesLeft <= 0 ) Block.RefreshTint();
        }

        void OnDestroy() {
            if ( Context != null ) Events.MoveCompleted -= HandleMoveCompleted;
        }
    }
}
