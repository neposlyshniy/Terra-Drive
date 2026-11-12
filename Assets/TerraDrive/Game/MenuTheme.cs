using UnityEngine;

namespace TerraDrive.Game
{
    [CreateAssetMenu(menuName = "Terra Drive/Menu theme")]
    public sealed class MenuTheme : ScriptableObject
    {
        public Font displayFont, bodyFont;
        public Sprite stackedLogo, horizontalLogo, sliderKnob, solidSprite;
        public Color orange = new Color(1f, .36f, .015f);
        public Color orangeLight = new Color(1f, .53f, .035f);
        public Color graphite = new Color(.095f, .10f, .105f, .96f);
        public Color graphiteLight = new Color(.16f, .17f, .18f, .96f);
        public Color white = new Color(.96f, .96f, .94f);
        public Color muted = new Color(.64f, .65f, .66f);
        public Color outline = new Color(.34f, .35f, .36f, .8f);
        [Range(.0008f,.003f)] public float worldScale = .0018f;
        [Range(1.4f,3f)] public float cockpitDistance = 2.1f;
        [Header("Main menu placement")]
        public float mainScale = .0023f, routeScale = .0027f, wideScale = .00255f;
        public float mainDistance = 2.5f, routeDistance = 2.8f, wideDistance = 2.6f;
        public Vector2 mainOffset = new Vector2(-1.45f, .15f);
        [Header("Typography in canvas units")]
        public int headingSize = 72, mainButtonSize = 61, buttonSize = 50, routeTitleSize = 65, routeDescriptionSize = 29;
    }
}
