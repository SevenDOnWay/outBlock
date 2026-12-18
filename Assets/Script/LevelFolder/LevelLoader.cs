using System;
using Assets.Script.Features;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    // Drop on a GameObject with (or next to) a Grid to build a level when the scene starts.
    // Leave prefabs empty to get placeholder cubes.
    public class LevelLoader : MonoBehaviour {
        [SerializeField] Grid grid;

        [Header("Prefabs (optional)")]
        [SerializeField] GameObject floorPrefab;
        [SerializeField] GameObject wallPrefab;
        [SerializeField] GameObject blockCellPrefab;
        [SerializeField] GameObject doorPrefab;
        [SerializeField] FeatureVisualsSO featureVisuals;

        [Header("Screen fit")]
        [Tooltip("Sizes the board to the safe area. Uncheck to keep the Grid's own scale and position.")]
        [SerializeField] bool fitToScreen = true;
        [SerializeField] BoardFitSettings boardFit = new BoardFitSettings();

        public LevelBuilder Builder { get; private set; }
        public LevelEvents Events => Builder?.Events;

        // Fired after a level has been built.
        public event Action<LevelSO, LevelBuilder> OnLevelLoaded;


        public void Load( LevelSO levelToLoad ) {
            Clear();
            Builder = new LevelBuilder(levelToLoad, grid, transform, floorPrefab, wallPrefab, blockCellPrefab, doorPrefab, featureVisuals,
                                      fitToScreen ? boardFit : null);
            Builder.BuildLevel();

            Debug.Log($"LevelLoader: loaded level {levelToLoad.name} (#{levelToLoad.levelNumber})");

            OnLevelLoaded?.Invoke(levelToLoad, Builder);
        }

        public void Clear() {
            for ( int i = transform.childCount - 1; i >= 0; i-- ) {
                Destroy(transform.GetChild(i).gameObject);
            }
            Builder = null;
        }
    }
}
