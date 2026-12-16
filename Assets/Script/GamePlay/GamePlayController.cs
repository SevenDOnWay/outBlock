using System.Collections;
using System.Linq;
using Assets.Script.LevelFolder;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using VContainer;

namespace Assets.Script.GamePlay {

    // Runs the GamePlay scene: loads the level PlayerData says the player is on,
    // and when it's cleared saves the progress and shows the win panel.
    // Runs before LevelLoader so the loader doesn't build its own inspector level first.
    [DefaultExecutionOrder(-100)]
    public class GamePlayController : MonoBehaviour {

        [SerializeField] LevelLoader loader;
        [SerializeField] BlockDragController dragController;
        [SerializeField] WinPanel winPanel;

        [Tooltip("Addressables label on the level assets. Levels are played in levelNumber order.")]
        [SerializeField] AssetLabelReference levelLabel = new AssetLabelReference { labelString = "Level" };

        [Tooltip("Seconds to wait after the last block leaves before the win panel pops up.")]
        [SerializeField] float winPanelDelay = 0.6f;
        [Tooltip("Scene the Menu button opens. It must be in File > Build Profiles' scene list.")]
        [SerializeField] string menuSceneName = "MainMenu";

        [Inject] PlayerData playerData;
        AsyncOperationHandle<System.Collections.Generic.IList<LevelSO>> levelsHandle;
        LevelSO[] levels = System.Array.Empty<LevelSO>();

        // PlayerData.level is 1-based: level N is levels[N - 1].
        bool HasCurrentLevel => playerData.level >= 1 && playerData.level <= levels.Length;

        [Inject]
        public void Construct( PlayerData playerData ) {
            this.playerData = playerData;
        }

        void OnEnable() {
            dragController.OnLevelCleared += HandleLevelCleared;
            winPanel.ContinueClicked += HandleContinue;
            winPanel.MenuClicked += HandleMenu;
        }

        void OnDisable() {
            dragController.OnLevelCleared -= HandleLevelCleared;
            winPanel.ContinueClicked -= HandleContinue;
            winPanel.MenuClicked -= HandleMenu;
        }

        IEnumerator Start() {
            winPanel.Hide();

            // Load every LevelSO with the label once, and wait for it before building a level.
            levelsHandle = Addressables.LoadAssetsAsync<LevelSO>(levelLabel, null);
            yield return levelsHandle;

            if (levelsHandle.Status != AsyncOperationStatus.Succeeded) {
                Debug.LogError($"GamePlayController: couldn't load levels with label '{levelLabel.labelString}'.", this);
                yield break;
            }
            levels = levelsHandle.Result.OrderBy(l => l.levelNumber).ToArray();
            LoadCurrentLevel();
        }

        void OnDestroy() {
            if (levelsHandle.IsValid()) Addressables.Release(levelsHandle);
        }

        void LoadCurrentLevel() {
            if (!HasCurrentLevel) {
                // Every level is already beaten (e.g. reopening the game after the last one).
                winPanel.Show(hasNextLevel: false);
                return;
            }
            loader.Load(levels[playerData.level - 1]);
        }

        void HandleLevelCleared() {
            // Save before the popup, so quitting on the win screen keeps the progress.
            playerData.CompleteLevel();
            StartCoroutine(ShowWinPanelAfterDelay());
        }

        IEnumerator ShowWinPanelAfterDelay() {
            // Let the last block finish sliding out through its door.
            yield return new WaitForSeconds(winPanelDelay);
            winPanel.Show(hasNextLevel: HasCurrentLevel);
        }

        void HandleContinue() {
            if (!HasCurrentLevel) return;
            winPanel.Hide();
            LoadCurrentLevel(); // PlayerData.level already points at the next level
        }

        void HandleMenu() {
            SceneManager.LoadScene(menuSceneName);
        }
    }
}
