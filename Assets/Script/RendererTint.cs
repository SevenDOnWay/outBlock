using UnityEngine;

namespace Assets.Script {

    // Tints every renderer under an object without creating material copies.
    public static class RendererTint {

        static readonly MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        public static void Apply( GameObject target, Color color ) {
            foreach ( var renderer in target.GetComponentsInChildren<Renderer>() ) {
                renderer.GetPropertyBlock(propertyBlock);
                propertyBlock.SetColor(BaseColorId, color); // URP / HDRP Lit
                propertyBlock.SetColor(ColorId, color);     // Built-in Standard
                renderer.SetPropertyBlock(propertyBlock);
            }
        }
    }
}
