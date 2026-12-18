using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Assets.Script.GamePlay {

    public class WinPanel : MonoBehaviour {
        [SerializeField] GameObject root;
        [SerializeField] Button continueButton;
        [SerializeField] TMP_Text continueLabel;
        [SerializeField] Button menuButton;
        [Tooltip("Optional. Reads \"Time's up!\" after a time out, otherwise keeps the text set in the scene.")]
        [SerializeField] TMP_Text titleLabel;

        string defaultTitle; // the scene's title text, saved before ShowTimeUp first overwrites it

        public event Action ContinueClicked;
        public event Action MenuClicked;


        private void OnEnable() {
            continueButton.onClick.AddListener(OnContinueClicked);
            menuButton.onClick.AddListener(OnMenuClicked);
        }

        private void OnDisable() {
            continueButton.onClick.RemoveListener(OnContinueClicked);
            menuButton.onClick.RemoveListener(OnMenuClicked);
        }

        public void Show( bool hasNextLevel, int levelNumber = -1) {
            // Out of levels, the same button starts over from level 1.
            if ( continueLabel != null ) continueLabel.text = hasNextLevel ? "Continue" : "Play Again Level 1";
            if ( titleLabel != null ) titleLabel.text = levelNumber >= 1 ? $"Level {levelNumber} Win!" : "Level Cleared!";
            root.SetActive(true);
        }

        // Time ran out. Continue replays the level.
        public void ShowTimeUp() {
            if ( continueLabel != null ) continueLabel.text = "Try Again";
            if ( titleLabel != null ) {
                defaultTitle ??= titleLabel.text;
                titleLabel.text = "Time's up!";
            }
            root.SetActive(true);
        }

        public void Hide() {
            root.SetActive(false);
        }

        void OnContinueClicked() {
            ContinueClicked?.Invoke();
        }

        void OnMenuClicked() {
            MenuClicked?.Invoke();
        }
    }
}
