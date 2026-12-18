using Assets.Script.LevelFolder;
using UnityEngine;

namespace Assets.Script.Features {

    // Runtime side of a block feature, added to the block's root by its BlockFeatureData.
    // Features never talk to each other: they answer the hooks below, call Block, and listen to LevelEvents.
    // Block combines the answers of all its features.
    public abstract class BlockFeature : MonoBehaviour {

        protected Block Block { get; private set; }
        protected BuildContext Context { get; private set; }
        protected LevelEvents Events => Context.Events;

        internal void Bind(Block block, BuildContext context) {
            Block = block;
            Context = context;
        }

        // False blocks the player from grabbing the block. The block is draggable only if every feature allows it.
        public virtual bool AllowsDrag => true;

        // True shows the block grey instead of its color (and doors should treat it as having no color).
        public virtual bool HidesColor => false;

        // Called after the block's look is refreshed, e.g. when a cover hides or reveals it.
        // Override to hide visuals that would give the hidden color away.
        public virtual void OnLookChanged() { }

        // False keeps the block from leaving through a door right now.
        public virtual bool AllowsExit => true;

        // Called when the block is about to leave through a door and every feature allows it.
        // Return true if this feature used up the exit (e.g. peeled a layer) and the block stays on the board.
        public virtual bool ConsumeExit() => false;

        // Spawns a visual under the block's root. Uses the prefab registered under key in the level's
        // FeatureVisualsSO, or a placeholder primitive (tinted fallbackTint) when there is none.
        protected GameObject SpawnVisual(string key, PrimitiveType fallback, Vector3 fallbackScale,
                                         Vector3 localPosition, Color fallbackTint) {
            GameObject prefab = Context.Visuals != null ? Context.Visuals.Get(key) : null;
            GameObject visual;
            if ( prefab != null ) {
                visual = Instantiate(prefab, transform);
                visual.SetActive(true);
            }
            else {
                visual = GameObject.CreatePrimitive(fallback);
                // Visuals must not catch the drag raycast or push blocks around.
                DestroyImmediate(visual.GetComponent<Collider>());
                visual.transform.SetParent(transform, false);
                visual.transform.localScale = fallbackScale;
                // Without this the primitive keeps the built-in Default-Material, which is magenta in URP builds.
                if ( Context.PlaceholderMaterial != null )
                    visual.GetComponent<Renderer>().sharedMaterial = Context.PlaceholderMaterial;
                RendererTint.Apply(visual, fallbackTint);
            }
            visual.transform.localPosition = localPosition;
            visual.name = key;
            return visual;
        }
    }
}
