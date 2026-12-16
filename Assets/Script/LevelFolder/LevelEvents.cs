using System;

namespace Assets.Script.LevelFolder {

    // Things that happen while a level is played. One instance per loaded level.
    // Features subscribe here instead of being called by gameplay code, so gameplay never names a feature.
    public class LevelEvents {

        // Moves made so far: a drag that ended with the block on a different cell.
        public int MoveCount { get; private set; }

        public event Action<Block> MoveCompleted;
        public event Action<Block> BlockExited;

        public void RaiseMoveCompleted( Block block ) {
            MoveCount++;
            MoveCompleted?.Invoke(block);
        }

        public void RaiseBlockExited( Block block ) => BlockExited?.Invoke(block);
    }
}
