using System;
using Assets.Script.LevelFolder;

namespace Assets.Script.Features {

    [Serializable]
    public class FixedFeatureData : BlockFeatureData {
        public override string EditorBadge => "F";

        public override void Apply( Block block, BuildContext context ) => Attach<FixedFeature>(block, context);
    }

    // The player can never drag this block (an obstacle).
    public class FixedFeature : BlockFeature {
        public override bool AllowsDrag => false;
    }
}
