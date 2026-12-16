using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Assets.Script.GamePlay {
    class MainMenuScript : MonoBehaviour{

        [SerializeField] Button startButton;
        [SerializeField] Button settingButton;

        private void OnEnable() {
            startButton.onClick.AddListener(StartGame);
            settingButton.onClick.AddListener(OpenSettingPanel);
        }

        private void OnDisable() {
            startButton.onClick.RemoveListener(StartGame);
            settingButton.onClick.RemoveListener(OpenSettingPanel);
         
        }


        private void StartGame() {
            SceneManager.LoadSceneAsync("GamePlay");
        }

        private void OpenSettingPanel() {
            Debug.Log("Open Setting Panel");
        }
    }
}
