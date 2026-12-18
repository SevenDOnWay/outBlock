using Assets.Script.Features;
using UnityEngine;

namespace Assets.Script.LevelFolder {

    // What a feature gets when the level is built: the level, coordinate helpers, game events and art.
    public class BuildContext {
        public LevelSO Level { get; }
        public LevelBuilder Builder { get; }
        public LevelEvents Events { get; }
        public FeatureVisualsSO Visuals { get; } // may be null
        // Material for placeholder primitives. In a build CreatePrimitive gets the built-in
        // Default-Material, which URP draws magenta. May be null.
        public Material PlaceholderMaterial { get; }

        public BuildContext( LevelSO level, LevelBuilder builder, LevelEvents events, FeatureVisualsSO visuals,
                             Material placeholderMaterial = null ) {
            Level = level;
            Builder = builder;
            Events = events;
            Visuals = visuals;
            PlaceholderMaterial = placeholderMaterial;
        }
    }
}
