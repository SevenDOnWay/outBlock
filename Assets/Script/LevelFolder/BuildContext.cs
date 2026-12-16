using Assets.Script.Features;

namespace Assets.Script.LevelFolder {

    // What a feature gets when the level is built: the level, coordinate helpers, game events and art.
    public class BuildContext {
        public LevelSO Level { get; }
        public LevelBuilder Builder { get; }
        public LevelEvents Events { get; }
        public FeatureVisualsSO Visuals { get; } // may be null

        public BuildContext( LevelSO level, LevelBuilder builder, LevelEvents events, FeatureVisualsSO visuals ) {
            Level = level;
            Builder = builder;
            Events = events;
            Visuals = visuals;
        }
    }
}
