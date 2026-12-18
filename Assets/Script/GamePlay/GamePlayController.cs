using System.Collections;
using System.Linq;
using Assets.Script.LevelFolder;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using VContainer;

namespace Assets.Script.GamePlay {

    public class GamePlayController : MonoBehaviour {
        [Header("Dependencies")]
        PlayerData playerData;


        [SerializeField] LevelLoader loader;
        [SerializeField] BlockDragController dragController;
        [SerializeField] WinPanel winPanel;
        [Tooltip("Empty = one is added to this GameObject, without a label.")]
        [SerializeField] LevelTimer timer;
        [SerializeField] AssetLabelReference levelLabel;

        [SerializeField] float winPanelDelay = 0.6f;
        [SerializeField] string menuSceneName = "MainMenu";

        AsyncOperationHandle<System.Collections.Generic.IList<LevelSO>> levelsHandle;
        LevelSO[] levels = System.Array.Empty<LevelSO>();

        // Time ran out on the current level: Continue replays it instead of moving on.
        bool timedOut;

        bool HasCurrentLevel => playerData.level >= 1 && playerData.level <= levels.Length;

        [Inject]
        public void Construct( PlayerData playerData ) {
            this.playerData = playerData;
        }

        void Awake() {
            // Not ?? : Unity's missing components only compare equal to null with ==.
            if ( timer == null ) timer = GetComponent<LevelTimer>();
            if ( timer == null ) timer = gameObject.AddComponent<LevelTimer>();
        }

        void OnEnable() {
            dragController.OnLevelCleared += HandleLevelCleared;
            loader.OnLevelLoaded += HandleLevelLoaded;
            timer.TimeUp += HandleTimeUp;
            winPanel.ContinueClicked += HandleContinue;
            winPanel.MenuClicked += HandleMenu;
        }

        void OnDisable() {
            dragController.OnLevelCleared -= HandleLevelCleared;
            loader.OnLevelLoaded -= HandleLevelLoaded;
            timer.TimeUp -= HandleTimeUp;
            winPanel.ContinueClicked -= HandleContinue;
            winPanel.MenuClicked -= HandleMenu;
        }

        IEnumerator Start() {
            winPanel.Hide();

            // Load every LevelSO with the label once, and wait for it before building a level.
            levelsHandle = Addressables.LoadAssetsAsync<LevelSO>(levelLabel, null);
            yield return levelsHandle;

            if ( levelsHandle.Status != AsyncOperationStatus.Succeeded ) {
                Debug.LogError($"GamePlayController: couldn't load levels with label '{levelLabel.labelString}'.", this);
                yield break;
            }
            levels = levelsHandle.Result.OrderBy(l => l.levelNumber).ToArray();
            LoadCurrentLevel();
        }

        void OnDestroy() {
            if ( levelsHandle.IsValid() ) Addressables.Release(levelsHandle);
        }

        void LoadCurrentLevel() {
            timer.Stop();
            timedOut = false;
            dragController.enabled = true;
            if ( !HasCurrentLevel ) {
                winPanel.Show(hasNextLevel: false);
                return;
            }
            loader.Load(levels[playerData.level - 1]);
        }

        // The board is built: start the clock.
        void HandleLevelLoaded( LevelSO level, LevelBuilder builder ) {
            timer.StartTimer(level.timeLimit);
        }

        void HandleTimeUp() {
            timedOut = true;
            // Stop the player moving blocks once time is up.
            dragController.enabled = false;
            // TODO: a real lose flow. For now reuse the win panel with a Try Again button.
            winPanel.ShowTimeUp();
        }

        void HandleLevelCleared() {
            if ( timedOut ) return; // a block still sliding out after time ran out doesn't count
            timer.Stop();
            playerData.CompleteLevel();
            StartCoroutine(ShowWinPanelAfterDelay());
        }

        IEnumerator ShowWinPanelAfterDelay() {
            yield return new WaitForSeconds(winPanelDelay);
            winPanel.Show(hasNextLevel: HasCurrentLevel, levelNumber: playerData.level - 1);
        }

        void HandleContinue() {
            // Every level beaten: start over from level 1. After a time out this replays the same level.
            if ( !timedOut && !HasCurrentLevel ) playerData.RestartFromFirstLevel();
            winPanel.Hide();
            LoadCurrentLevel();
        }

        void HandleMenu() {
            SceneManager.LoadScene(menuSceneName);
        }
    }
}
