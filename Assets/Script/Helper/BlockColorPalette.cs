using Assets.Script.LevelFolder;
using System.Collections;
using UnityEngine;

namespace Assets.Script.Helper {
    public static class BlockColorPalette {
        public static Color ToColor( BlockColor color ) {
            switch ( color ) {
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
