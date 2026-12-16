using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Assets.Script.GamePlay {

    // The "level complete" popup. Only shows/hides itself and reports button clicks:
    // GamePlayController decides what the buttons do.
    // Put it on an object that stays active (e.g. the Canvas) and point Root at the panel,
    // so hiding the panel doesn't disable this script.
    public class WinPanel : MonoBehaviour {

        [Tooltip("What gets shown and hidden. Defaults to this GameObject.")]
        [SerializeField] GameObject root;
        [SerializeField] Button continueButton;
        [Tooltip("The Continue button's text: says \"Out of levels\" once every level is beaten.")]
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
            if (continueLabel != null) continueLabel.text = hasNextLevel ? "Continue" : "Out of levels";
            continueButton.interactable = hasNextLevel;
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
