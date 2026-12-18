using System;
using TMPro;
using UnityEngine;

namespace Assets.Script.GamePlay {

    // Counts a level's time limit down to zero and fires TimeUp once when it gets there.
    // GamePlayController starts it after a level is built and stops it when the level is cleared.
    public class LevelTimer : MonoBehaviour {
        [Tooltip("Optional. Shows the time left as m:ss.")]
        [SerializeField] TMP_Text label;

        public event Action TimeUp;

        public float TimeLeft { get; private set; }
        public bool IsRunning { get; private set; }

        // A limit of 0 or less means the level has no timer.
        public void StartTimer( float seconds ) {
            TimeLeft = Mathf.Max(0f, seconds);
            IsRunning = TimeLeft > 0f;
            UpdateLabel();
        }

        public void Stop() {
            IsRunning = false;
        }

        void Update() {
            if ( !IsRunning ) return;

            TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
            UpdateLabel();

            if ( TimeLeft <= 0f ) {
                IsRunning = false;
                TimeUp?.Invoke();
            }
        }

        void UpdateLabel() {
            if ( label == null ) return;
            // Round up so the label reads 0:00 only when time is really up.
            int seconds = Mathf.CeilToInt(TimeLeft);
            label.text = $"{seconds / 60}:{seconds % 60:00}";
        }
    }
}
