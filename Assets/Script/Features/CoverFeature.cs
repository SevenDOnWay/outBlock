using System;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.Features {

    [Serializable]
    public class CoverFeatureData : BlockFeatureData {
        [Tooltip("Moves the player must make (with any other block) before the block is revealed. " +
                 "Until then it can't be dragged or leave, and shows neither its color nor its stack layers.")]
        [Min(1)] public int movesToReveal = 2;

        public override string EditorBadge => $"?{movesToReveal}";

        public override void Apply( Block block, BuildContext context ) =>
            Attach<CoverFeature>(block, context).Init(this);
    }

    // Hides the block until the player has made movesToReveal moves: it shows grey, can't be dragged and can't
    // leave, so the player can't find out what's under the cover by looking or by trying it.
    public class CoverFeature : BlockFeature {

        int movesLeft;

        public bool IsCovered => movesLeft > 0;

        public override bool HidesColor => IsCovered;
        public override bool AllowsExit => !IsCovered;
        public override bool AllowsDrag => !IsCovered;

        internal void Init( CoverFeatureData data ) {
            movesLeft = data.movesToReveal;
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
