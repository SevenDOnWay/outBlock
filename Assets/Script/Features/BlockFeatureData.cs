using System;
using System.Collections.Generic;
using Assets.Script.LevelFolder;

namespace Assets.Script.Features {

    // Design-time settings of one block feature, stored on BlockData through [SerializeReference].
    //
    // To add a feature: subclass this (with [Serializable]) and BlockFeature. The level editor lists the
    // new class under "Add Feature" by itself; LevelSO, LevelBuilder and the editor don't change.
    //
    // Renaming, moving or re-namespacing a subclass breaks levels that already use it.
    // When you must, add [UnityEngine.Scripting.APIUpdating.MovedFrom(...)] to the class.
    [Serializable]
    public abstract class BlockFeatureData {

        // Short label drawn on the block in the level editor's grid, e.g. "L3". Keep it 1-3 characters.
        public virtual string EditorBadge => "";

        // Adds problems with this feature's settings to errors. Called by the editor's Validate button.
        public virtual void Validate(LevelSO level, BlockData block, List<string> errors) { }

        // Called by LevelBuilder once the block is built: add the runtime component and its visuals.
        public abstract void Apply(Block block, BuildContext context);

        protected static T Attach<T>(Block block, BuildContext context) where T : BlockFeature {
            T feature = block.gameObject.AddComponent<T>();
            feature.Bind(block, context);
            block.AddFeature(feature);
            return feature;
        }
    }
}
