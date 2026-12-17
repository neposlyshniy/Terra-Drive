using UnityEngine;
using UnityEngine.UI;

namespace TerraDrive.Game
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MenuPlate : MaskableGraphic
    {
        public Color lower = new Color(.08f, .085f, .09f, .96f);
        public Color border = Color.gray;
        public float borderWidth = 2f, slant = 22f;
        public void Paint(Color upper, Color bottom, Color edge, float width)
        {
            if (color == upper && lower == bottom && border == edge && borderWidth == width)
            {
                return;
            }
            color = upper;
            lower = bottom;
            border = edge;
            borderWidth = width;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = rectTransform.rect;
            var outer = Shape(r);
            r.xMin += borderWidth;
            r.xMax -= borderWidth;
            r.yMin += borderWidth;
            r.yMax -= borderWidth;
            var inner = Shape(r);
            for (int i = 0; i < outer.Length; i++)
            {
                int next = (i + 1) % outer.Length, first = vh.currentVertCount;
                vh.AddVert(outer[i], border, Vector2.zero);
                vh.AddVert(outer[next], border, Vector2.zero);
                vh.AddVert(inner[next], border, Vector2.zero);
                vh.AddVert(inner[i], border, Vector2.zero);
                vh.AddTriangle(first, first + 1, first + 2);
                vh.AddTriangle(first, first + 2, first + 3);
            }

            int fill = vh.currentVertCount;
            foreach (var p in inner)
            {
                vh.AddVert(p, Color.Lerp(lower, color, Mathf.InverseLerp(r.yMin, r.yMax, p.y)), Vector2.zero);
            }

            for (int i = 1; i < inner.Length - 1; i++)
            {
                vh.AddTriangle(fill, fill + i, fill + i + 1);
            }
        }

        private Vector2[] Shape(Rect r)
        {
            float s = Mathf.Min(slant, r.width * .12f);
            float cut = Mathf.Min(9f, r.height * .12f);
            return new[]
            {
                new Vector2(r.xMin + s, r.yMax),
                new Vector2(r.xMax - cut, r.yMax),
                new Vector2(r.xMax, r.yMax - cut),
                new Vector2(r.xMax - s, r.yMin),
                new Vector2(r.xMin + cut, r.yMin),
                new Vector2(r.xMin, r.yMin + cut)
            };
        }
    }
}
