using System;
using System.Collections.Generic;
using Assets.Script.Features;
using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    // Values are stored as ints in LevelSO.tiles: don't renumber existing entries.
    public enum TileTypeId {
        Empty = 0,
        Floor = 1,
        Wall = 2,
    }

    public enum BlockColor {
        None = 0,
        Red = 1,
        Blue = 2,
        Green = 3,
        Yellow = 4,
        Purple = 5,
        Orange = 6,
        Cyan = 7,
        Pink = 8,
    }

    // Which edge of the board a door sits on. Row 0 is the top edge, col 0 the left edge.
    public enum BoardSide {
        Top = 0,
        Bottom = 1,
        Left = 2,
        Right = 3,
    }

    [Serializable]
    public class BlockData {
        [Tooltip("Matches the numbers painted in LevelSO.blockMap. Must be > 0.")]
        public int id = 1;
        public BlockColor color = BlockColor.Red;
        [Tooltip("Lock, Stack, Cover… Add them with the level editor's Add Feature button.")]
        [SerializeReference] public List<BlockFeatureData> features = new List<BlockFeatureData>();
    }

    [Serializable]
    public class DoorData {
        public BoardSide side = BoardSide.Top;
        [Tooltip("First column (Top/Bottom) or first row (Left/Right) the door covers.")]
        public int start;
        [Min(1)] public int length = 1;
        public BlockColor color = BlockColor.Red;
        [Tooltip("Blocks that must leave the board (through any door) before this door opens. 0 = open from the start.")]
        [Min(0)] public int exitsToUnlock;
        [Tooltip("Key id that opens this door: the block with a Key feature of the same id must leave the board, " +
                 "and its key flies here. One key opens one door. 0 = no key needed. " +
                 "Works together with exitsToUnlock: both must be met.")]
        [Min(0)] public int keyId;

        public bool NeedsKey => keyId > 0;
        public bool StartsLocked => exitsToUnlock > 0 || NeedsKey;

        // events == null means nothing has happened yet: no exits, no keys.
        public bool IsOpen(LevelEvents events) {
            int exits = events != null ? events.ExitCount : 0;
            if ( exits < exitsToUnlock ) return false;
            return !NeedsKey || (events != null && events.HasKeyFor(this));
        }
    }
}

