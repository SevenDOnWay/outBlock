using System.Collections;
using Assets.Script.LevelFolder;
using UnityEngine;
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

        [Tooltip("Levels in play order: element 0 is level 1. After the last one it loops back to the first.")]
        [SerializeField] LevelSO[] levels;

        [Tooltip("Seconds to wait after the last block leaves before the win panel pops up.")]
        [SerializeField] float winPanelDelay = 0.6f;
        [Tooltip("Scene the Menu button opens. It must be in File > Build Profiles' scene list.")]
        [SerializeField] string menuSceneName = "MainMenu";

        PlayerData playerData;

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

        void Start() {
            winPanel.Hide();
            LoadCurrentLevel();
        }

        void LoadCurrentLevel() {
            int index = (playerData.level - 1) % levels.Length;
            loader.Load(levels[index]);
        }

        void HandleLevelCleared() {
            int beaten = playerData.level;
            // Save before the popup, so quitting on the win screen keeps the progress.
            playerData.CompleteLevel();
            StartCoroutine(ShowWinPanelAfterDelay(beaten));
        }

        IEnumerator ShowWinPanelAfterDelay( int beatenLevel ) {
            // Let the last block finish sliding out through its door.
            yield return new WaitForSeconds(winPanelDelay);
            winPanel.Show();
        }

        void HandleContinue() {
            winPanel.Hide();
            LoadCurrentLevel(); // PlayerData.level already points at the next level
        }

        void HandleMenu() {
            SceneManager.LoadScene(menuSceneName);
        }
    }
}
