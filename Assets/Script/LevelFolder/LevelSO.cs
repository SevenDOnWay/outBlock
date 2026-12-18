using System.Collections.Generic;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    [CreateAssetMenu(fileName = "Level", menuName = "Level/Level", order = 0)]
    public class LevelSO : ScriptableObject {
        public int levelNumber;
        public int maxRows = 6;
        public int maxCols = 6;

        [Tooltip("Row-major, index = row * maxCols + col. Values are TileTypeId.")]
        public int[] tiles;

        [Tooltip("Row-major, same size as tiles. 0 = no block, otherwise the BlockData.id occupying that cell.")]
        public int[] blockMap;

        public List<BlockData> blocks = new List<BlockData>();
        public List<DoorData> doors = new List<DoorData>();
    }
}
