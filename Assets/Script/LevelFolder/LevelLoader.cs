using System;
using Assets.Script.Features;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    // Drop on a GameObject with (or next to) a Grid to build a level when the scene starts.
    // Leave prefabs empty to get placeholder cubes.
    public class LevelLoader : MonoBehaviour {

        [SerializeField] LevelSO level;
        [Tooltip("Board grid. Set its Cell Swizzle to XZY so the board lies flat on XZ.")]
        [SerializeField] Grid grid;

        [Header("Prefabs (optional)")]
        [SerializeField] GameObject floorPrefab;
        [SerializeField] GameObject wallPrefab;
        [SerializeField] GameObject blockCellPrefab;
        [SerializeField] GameObject doorPrefab;
        [Tooltip("Art for block features (lock icon, stack layers…). Optional: placeholders are used without it.")]
        [SerializeField] FeatureVisualsSO featureVisuals;

        public LevelSO Level => level;
        public LevelBuilder Builder { get; private set; }
        public LevelEvents Events => Builder?.Events;

        // Fired after a level has been built.
        public event Action<LevelSO, LevelBuilder> OnLevelLoaded;

        void Start() {
            // Skip if something (e.g. GamePlayController) already loaded a level this frame.
            if (level != null && Builder == null) Load(level);
        }

        public void Load(LevelSO levelToLoad) {
            Clear();
            level = levelToLoad;
            Builder = new LevelBuilder(level, grid, transform, floorPrefab, wallPrefab, blockCellPrefab, doorPrefab, featureVisuals);
            Builder.BuildLevel();
            OnLevelLoaded?.Invoke(level, Builder);
        }

        public void Clear() {
            for (int i = transform.childCount - 1; i >= 0; i--) {
                Destroy(transform.GetChild(i).gameObject);
            }
            Builder = null;
        }
    }
}
