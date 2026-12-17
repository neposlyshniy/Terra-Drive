using MotionCore.Vehicle.Core;
using UnityEngine;

namespace MotionCore.Vehicle.Controllers
{
    [DisallowMultipleComponent]
    public sealed class GearIndicator : MonoBehaviour
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        [SerializeField] private Buggy vehicle;
        [SerializeField] private MeshFilter letterMesh;
        [SerializeField] private MeshRenderer letterRenderer;
        [SerializeField] private Mesh forwardLetter;
        [SerializeField] private Mesh neutralLetter;
        [SerializeField] private Mesh reverseLetter;
        [SerializeField] private Color forwardColor = new Color(.96f, .98f, 1f);
        [SerializeField] private Color neutralColor = new Color(.30f, 1f, .38f);
        [SerializeField] private Color reverseColor = new Color(1f, .26f, .22f);
        [SerializeField, Range(0f, 1f)]
        private float brightness = .9f;
        private MaterialPropertyBlock letterProperties;
        private Color appliedColor;
        private void OnEnable()
        {
            letterProperties ??= new MaterialPropertyBlock();
            RefreshLetter();
        }

        private void LateUpdate() => RefreshLetter();
        private void OnDisable()
        {
            if (letterRenderer != null)
            {
                letterRenderer.enabled = false;
            }
        }

        private void RefreshLetter()
        {
            if (letterMesh == null || letterRenderer == null)
            {
                return;
            }
            if (vehicle == null || vehicle.IgnitionState != EngineState.Running)
            {
                if (letterRenderer.enabled)
                {
                    letterRenderer.enabled = false;
                }
                return;
            }

            (Mesh glyph, Color tint) = vehicle.Direction switch
            {
                DriveDirection.Forward => (forwardLetter, forwardColor),
                DriveDirection.Reverse => (reverseLetter, reverseColor),
                _ => (neutralLetter, neutralColor)};
            if (letterMesh.sharedMesh != glyph)
            {
                letterMesh.sharedMesh = glyph;
            }

            Color color = tint * brightness;
            color.a = 1f;
            if (!letterRenderer.enabled || color != appliedColor)
            {
                letterProperties.SetColor(BaseColor, color);
                letterRenderer.SetPropertyBlock(letterProperties);
                appliedColor = color;
            }
            if (!letterRenderer.enabled)
            {
                letterRenderer.enabled = true;
            }
        }
    }
}
