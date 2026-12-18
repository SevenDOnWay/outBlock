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
        [SerializeField] AssetLabelReference levelLabel;

        [SerializeField] float winPanelDelay = 0.6f;
        [SerializeField] string menuSceneName = "MainMenu";

        AsyncOperationHandle<System.Collections.Generic.IList<LevelSO>> levelsHandle;
        LevelSO[] levels = System.Array.Empty<LevelSO>();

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
            if ( !HasCurrentLevel ) {
                winPanel.Show(hasNextLevel: false);
                return;
            }
            loader.Load(levels[playerData.level - 1]);
        }

        void HandleLevelCleared() {
            playerData.CompleteLevel();
            StartCoroutine(ShowWinPanelAfterDelay());
        }

        IEnumerator ShowWinPanelAfterDelay() {
            yield return new WaitForSeconds(winPanelDelay);
            winPanel.Show(hasNextLevel: HasCurrentLevel);
        }

        void HandleContinue() {
            // Every level beaten: start over from level 1.
            if ( !HasCurrentLevel ) playerData.RestartFromFirstLevel();
            winPanel.Hide();
            LoadCurrentLevel();
        }

        void HandleMenu() {
            SceneManager.LoadScene(menuSceneName);
        }
    }
}
