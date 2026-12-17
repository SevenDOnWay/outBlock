using System;

namespace Assets.Script.LevelFolder {
    public class LevelEvents {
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
