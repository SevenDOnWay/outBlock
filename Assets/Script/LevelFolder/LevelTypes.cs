using System;
using System.Collections.Generic;
using Assets.Script.Features;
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
    }

    public static class BlockColorPalette {
        public static Color ToColor(BlockColor color) {
            switch (color) {
                case BlockColor.Red: return new Color(0.90f, 0.25f, 0.25f);
                case BlockColor.Blue: return new Color(0.25f, 0.45f, 0.95f);
                case BlockColor.Green: return new Color(0.30f, 0.80f, 0.35f);
                case BlockColor.Yellow: return new Color(0.98f, 0.85f, 0.20f);
                case BlockColor.Purple: return new Color(0.60f, 0.35f, 0.85f);
                case BlockColor.Orange: return new Color(1.00f, 0.55f, 0.15f);
                case BlockColor.Cyan: return new Color(0.20f, 0.85f, 0.90f);
                case BlockColor.Pink: return new Color(0.98f, 0.50f, 0.75f);
                default: return Color.gray;
            }
        }
    }
}
