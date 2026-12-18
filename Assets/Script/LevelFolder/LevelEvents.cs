using System;
using System.Collections.Generic;

namespace Assets.Script.LevelFolder {

    // Things that happen while a level is played. One instance per loaded level.
    // Features subscribe here instead of being called by gameplay code, so gameplay never names a feature.
    public class LevelEvents {

        // Moves made so far: a drag that ended with the block on a different cell.
        public int MoveCount { get; private set; }

        // Blocks that have left the board through a door so far. Locked doors open on this.
        public int ExitCount { get; private set; }

        public event Action<Block> MoveCompleted;
        public event Action<Block> BlockExited;
        // A key reached its door. One key opens exactly one door.
        public event Action<DoorData> KeyDelivered;

        readonly HashSet<DoorData> keyedDoors = new HashSet<DoorData>();

        public bool HasKeyFor( DoorData door ) => keyedDoors.Contains(door);

        public void RaiseKeyDelivered( DoorData door ) {
            if ( door == null || !keyedDoors.Add(door) ) return;
            KeyDelivered?.Invoke(door);
        }

        public void RaiseMoveCompleted( Block block ) {
            MoveCount++;
            MoveCompleted?.Invoke(block);
        }

        public void RaiseBlockExited( Block block ) {
            ExitCount++;
            BlockExited?.Invoke(block);
        }
    }
}
