using UnityEngine;
using VContainer.Unity;

namespace Assets.Script {

    public class PlayerData : IInitializable {

        const string LevelKey = "level";

        // 1-based number of the level the player is on (the next one to play).
        public int level;

        //public float masterVolume;
        //public float musicVolume;
        //public float sfxVolume;

        public void Initialize() {
            LoadData();
        }

        // The current level was beaten: move on to the next one and save right away.
        public void CompleteLevel() {
            level++;
            SaveData();
        }

        // Every level was beaten: start over from level 1 and save right away.
        public void RestartFromFirstLevel() {
            level = 1;
            SaveData();
        }

        public void SaveData() {
            PlayerPrefs.SetInt(LevelKey, level);

            //PlayerPrefs.SetFloat("masterVolume", masterVolume);
            //PlayerPrefs.SetFloat("musicVolume", musicVolume);
            //PlayerPrefs.SetFloat("sfxVolume", sfxVolume);

            PlayerPrefs.Save();
        }

        private void LoadData() {
            level = Mathf.Max(1, PlayerPrefs.GetInt(LevelKey, 1));

            //masterVolume = PlayerPrefs.GetFloat("masterVolume", 1f);
            //musicVolume = PlayerPrefs.GetFloat("musicVolume", 1f);
            //sfxVolume = PlayerPrefs.GetFloat("sfxVolume", 1f);
        }
    }
}
