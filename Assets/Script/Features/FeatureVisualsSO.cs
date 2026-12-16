using System;
using System.Collections.Generic;
using UnityEngine;

namespace Assets.Script.Features {

    // Art for block features, looked up by key (each feature names its keys, e.g. LockFeature.VisualKey).
    // A key with no prefab falls back to a placeholder primitive, so this asset is optional.
    [CreateAssetMenu(fileName = "FeatureVisuals", menuName = "Level/Feature Visuals")]
    public class FeatureVisualsSO : ScriptableObject {

        [Serializable]
        public class Entry {
            public string key;
            public GameObject prefab;
        }

        public List<Entry> entries = new List<Entry>();

        public GameObject Get(string key) {
            foreach ( var entry in entries ) {
                if ( entry.key == key ) return entry.prefab;
            }
            return null;
        }
    }
}
