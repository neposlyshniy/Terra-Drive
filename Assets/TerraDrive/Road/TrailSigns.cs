using UnityEngine;

namespace TerraDrive.Environment
{
    [ExecuteAlways, RequireComponent(typeof(TextMesh), typeof(MeshRenderer))]
    public sealed class TrailSigns : MonoBehaviour
    {
        private TextMesh label;
        private MeshRenderer surface;
        private MaterialPropertyBlock properties;
        private void OnEnable()
        {
            label = GetComponent<TextMesh>();
            surface = GetComponent<MeshRenderer>();
            Font.textureRebuilt += TextureRebuilt;
            if (label.font != null)
            {
                label.font.RequestCharactersInTexture(label.text, label.fontSize, label.fontStyle);
            }
            Apply();
        }

        private void OnDisable() => Font.textureRebuilt -= TextureRebuilt;
        private void TextureRebuilt(Font font)
        {
            if (label != null && label.font == font)
            {
                Apply();
            }
        }

        private void Apply()
        {
            if (label == null || label.font == null || surface == null)
            {
                return;
            }

            properties ??= new MaterialPropertyBlock();
            surface.GetPropertyBlock(properties);
            properties.SetTexture("_MainTex", label.font.material.mainTexture);
            surface.SetPropertyBlock(properties);
        }
    }
}
