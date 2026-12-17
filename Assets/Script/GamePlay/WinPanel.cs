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

        public void Show( bool hasNextLevel ) {
            // Out of levels, the same button starts over from level 1.
            if ( continueLabel != null ) continueLabel.text = hasNextLevel ? "Continue" : "Play Again Level 1";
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
