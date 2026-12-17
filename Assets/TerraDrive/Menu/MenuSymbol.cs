using UnityEngine;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    public enum MenuIcon
    {
        None,
        Play,
        Gear,
        Power,
        Restart,
        Home,
        Arrow,
        Check,
        Cross,
        Speaker,
        Gamepad,
        Headset,
        Lock,
        Flags,
        Pause
    }

    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MenuSymbol : MaskableGraphic
    {
        public MenuIcon icon;
        private VertexHelper mesh;
        private float scale;
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            mesh = vh;
            scale = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height);
            switch (icon)
            {
                case MenuIcon.Play:
                    Poly(new Vector2(-.27f, -.38f), new Vector2(.38f, 0), new Vector2(-.27f, .38f));
                    break;
                case MenuIcon.Pause:
                    Box(-.3f, -.38f, .2f, .76f);
                    Box(.1f, -.38f, .2f, .76f);
                    break;
                case MenuIcon.Arrow:
                    Line(-.4f, 0, .4f, 0, .10f);
                    Line(.06f, .32f, .4f, 0, .10f);
                    Line(.06f, -.32f, .4f, 0, .10f);
                    break;
                case MenuIcon.Check:
                    Line(-.35f, 0, -.08f, -.28f, .12f);
                    Line(-.08f, -.28f, .38f, .32f, .12f);
                    break;
                case MenuIcon.Cross:
                    Line(-.3f, -.3f, .3f, .3f, .09f);
                    Line(-.3f, .3f, .3f, -.3f, .09f);
                    break;
                case MenuIcon.Power:
                    Arc(.36f, 130, 410, .085f);
                    Line(0, .44f, 0, .02f, .105f);
                    break;
                case MenuIcon.Restart:
                    Arc(.36f, -40, 275, .08f);
                    Poly(new Vector2(.38f, .34f), new Vector2(.14f, .30f), new Vector2(.34f, .10f));
                    break;
                case MenuIcon.Gear:
                    for (int i = 0; i < 12; i++)
                    {
                        float a = i * Mathf.PI / 6f;
                        var p = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        Line(p.x * .24f, p.y * .24f, p.x * .46f, p.y * .46f, .15f);
                    }
                    Arc(.29f, 0, 360, .12f);
                    break;
                case MenuIcon.Home:
                    Poly(new Vector2(-.44f, .02f), new Vector2(0, .43f), new Vector2(.44f, .02f), new Vector2(.32f, -.08f),
                        new Vector2(0, .22f), new Vector2(-.32f, -.08f));
                    Box(-.28f, -.39f, .18f, .43f);
                    Box(.1f, -.39f, .18f, .43f);
                    Box(-.1f, -.02f, .2f, .08f);
                    break;
                case MenuIcon.Speaker:
                    Box(-.4f, -.14f, .18f, .28f);
                    Poly(new Vector2(-.22f, -.14f), new Vector2(.06f, -.35f), new Vector2(.06f, .35f), new Vector2(-.22f,
                        .14f));
                    Arc(.25f, -60, 60, .06f);
                    Arc(.42f, -55, 55, .06f);
                    break;
                case MenuIcon.Gamepad:
                    Arc(.38f, 0, 360, .09f);
                    Line(-.36f, .09f, 0, -.02f, .085f);
                    Line(.36f, .09f, 0, -.02f, .085f);
                    Line(0, -.02f, 0, -.36f, .085f);
                    break;
                case MenuIcon.Headset:
                    Line(-.4f, .26f, .4f, .26f, .075f);
                    Line(-.4f, .26f, -.4f, -.25f, .075f);
                    Line(.4f, .26f, .4f, -.25f, .075f);
                    Line(-.4f, -.25f, -.15f, -.25f, .075f);
                    Line(.4f, -.25f, .15f, -.25f, .075f);
                    Line(-.15f, -.25f, 0, -.10f, .075f);
                    Line(.15f, -.25f, 0, -.10f, .075f);
                    break;
                case MenuIcon.Lock:
                    Arc(.23f, 0, 180, .09f, new Vector2(0, .12f));
                    Line(-.23f, .12f, -.23f, -.04f, .09f);
                    Line(.23f, .12f, .23f, -.04f, .09f);
                    Box(-.35f, -.4f, .28f, .48f);
                    Box(.07f, -.4f, .28f, .48f);
                    Box(-.07f, -.4f, .14f, .1f);
                    Box(-.07f, -.05f, .14f, .13f);
                    break;
                case MenuIcon.Flags:
                    Line(-.36f, -.44f, .18f, .4f, .045f);
                    Line(.36f, -.44f, -.18f, .4f, .045f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        for (int x = 0; x < 4; x++)
                        {
                            for (int y = 0; y < 3; y++)
                            {
                                if ((x + y) % 2 == 0)
                                {
                                    float px = side * (.12f + x * .105f), py = .37f - y * .105f;
                                    Box(px - .05f, py - .05f, .1f, .1f);
                                }
                            }
                        }
                    }

                    break;
            }
        }

        private void Box(float x, float y, float w, float h) => Poly(new Vector2(x, y), new Vector2(x + w, y),
            new Vector2(x + w, y + h), new Vector2(x, y + h));
        private void Line(float x1, float y1, float x2, float y2, float width)
        {
            var a = new Vector2(x1, y1);
            var b = new Vector2(x2, y2);
            var d = (b - a).normalized;
            var n = new Vector2(-d.y, d.x) * width * .5f;
            Poly(a + n, b + n, b - n, a - n);
        }

        private void Arc(float radius, float from, float to, float width, Vector2 center = default)
        {
            int segments = Mathf.Max(3, Mathf.CeilToInt((to - from) / 12f));
            for (int i = 0; i < segments; i++)
            {
                float a = Mathf.Lerp(from, to, (float)i / segments) * Mathf.Deg2Rad, b = Mathf.Lerp(from, to, (float)(i +
                    1) / segments) * Mathf.Deg2Rad;
                Line(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius, center.x + Mathf.Cos(b) * radius,
                    center.y + Mathf.Sin(b) * radius, width);
            }
        }

        private void Poly(params Vector2[] points)
        {
            int first = mesh.currentVertCount;
            foreach (var p in points)
            {
                mesh.AddVert(p * scale, color, Vector2.zero);
            }

            for (int i = 1; i < points.Length - 1; i++)
            {
                mesh.AddTriangle(first, first + i, first + i + 1);
            }
        }
    }
}
