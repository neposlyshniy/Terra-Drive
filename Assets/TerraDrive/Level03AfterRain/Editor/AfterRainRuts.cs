using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerraDrive.Level03.Editor
{
    internal sealed class AfterRainRuts
    {
        internal const float MaximumCut = .28f;
        private const float BinSize = 10f;
        private readonly List<Track>[] bins = new List<Track>[71];
        private readonly AfterRainLayout layout;

        internal AfterRainRuts(AfterRainLayout layout)
        {
            this.layout = layout;
            for (int i = 0; i < bins.Length; i++) bins[i] = new List<Track>();

            // Staggered traces represent repeated passes, evasive steering and wheels following older tracks.
            Scatter(8, 45, .11f, .6f, 2, .1f);
            Scatter(38, 77, .18f, .88f, 4, -.25f);
            Scatter(70, 121, .22f, .78f, 5, .25f);
            Scatter(114, 153, .13f, .63f, 3, -.28f);
            Scatter(146, 179, .23f, 1.15f, 5, .26f);
            Scatter(171, 207, .15f, .79f, 3, .05f);
            Scatter(197, 237, .22f, .65f, 5, .13f);
            Scatter(227, 273, .25f, 1.25f, 5, -.24f);
            Scatter(270, 305, .15f, .70f, 3, -.28f);
            Scatter(300, 347, .20f, .97f, 5, -.11f);
            Scatter(340, 370, .10f, .68f, 3, .15f);
            Scatter(367, 415, .22f, .86f, 5, .22f);
            Scatter(406, 448, .16f, .79f, 4, -.22f);
            Scatter(444, 481, .24f, 1.08f, 5, -.15f);
            Scatter(473, 500, .13f, .65f, 3, .15f);
            Scatter(493, 551, .23f, .95f, 6, .30f);
            Scatter(541, 585, .22f, .85f, 5, -.23f);
            Scatter(582, 614, .12f, .68f, 3, .23f);
            Scatter(609, 644, .18f, .91f, 4, .09f);
            Scatter(635, 672, .26f, 1.11f, 5, -.20f);
            Scatter(667, 692, .13f, .67f, 3, .20f);

            // These shorter widenings have shallower ends and closed floors near natural low points.
            Add(new Track(248, 267, -.28f, -.03f, .31f, .12f, 1.28f, .265f, 12));
            Add(new Track(451, 467, .32f, .16f, -.34f, -.29f, 1.18f, .275f, 27));
            Add(new Track(641, 657, -.36f, -.17f, .24f, .40f, 1.14f, .275f, 34));
        }

        private void Scatter(float from, float to, float depth, float halfWidth, int tracks, float drift)
        {
            var random = new System.Random(2531 + (int)from * 17);
            float Vary(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
            for (int i = 0; i < tracks; i++)
            {
                float a = Mathf.Lerp(-.74f, .74f, i / (tracks - 1f)) + Vary(-.16f, .16f);
                float b = Mathf.Clamp(a + Vary(-.66f, .66f) + drift, -.82f, .82f);
                // Reverse the lateral order of some outgoing traces to make the intersections irregular.
                float c = Mathf.Clamp((i % 3 == 1 ? -.8f * a : a) + Vary(-.29f, .29f) + drift, -.82f, .82f);
                float d = Mathf.Clamp(c + Vary(-.43f, .43f), -.83f, .83f);
                float start = from + Vary(-3f, (to - from) * .27f);
                float end = to - Vary(-2f, (to - from) * .24f);
                Add(new Track(start, end, a, b, c, d, halfWidth * Vary(.56f, 1f),
                    depth * Vary(.49f, 1f), Vary(0f, 120f)));
            }
        }

        private void Add(Track track)
        {
            int first = Mathf.FloorToInt(track.Start / BinSize);
            int last = Mathf.FloorToInt(track.End / BinSize);
            for (int i = first; i <= last; i++) bins[i].Add(track);
        }

        internal float HeightChange(float station, float lateral)
        {
            if (station <= 2f || station >= AfterRainLayout.Length) return 0f;
            float half = AfterRainLayout.HalfWidth(station);
            float edge = half - Mathf.Abs(lateral);
            if (edge <= .10f) return 0f;
            float depression = 0f, totalDepth = 0f, berm = 0f;
            foreach (var track in bins[Mathf.FloorToInt(station / BinSize)])
            {
                if (station <= track.Start || station >= track.End) continue;
                float t = Mathf.InverseLerp(track.Start, track.End, station);
                float fade = Ease(Mathf.Min(t, 1f - t) / .23f);
                float center = (track.Offset(t) + .10f * Mathf.Sin(t * 7.5f + track.Seed)) * (half - .39f);
                float width = track.HalfWidth * (.84f + .19f * Mathf.Sin(t * 9.6f + track.Seed));
                float distance = Mathf.Abs(lateral - center) / width;
                float depth = track.Depth * fade * (.85f + .15f * Mathf.Sin(t * 13f + track.Seed));
                float cut = depth * (1f - Ease(distance));
                depression = Mathf.Max(depression, cut);
                totalDepth += cut;
                float shoulder = (lateral > center ? .17f : .105f) * depth;
                berm = Mathf.Max(berm, shoulder * (1f - Ease(Mathf.Abs(distance - 1.08f) / .39f)));
            }

            float overlap = Mathf.Min(.035f, (totalDepth - depression) * .16f);
            float lift = berm * (1f - Ease(depression / .055f));
            return (lift - Mathf.Min(MaximumCut, depression + overlap)) * Ease((edge - .10f) / .39f);
        }

        internal Vector4 Paint(Vector2 point)
        {
            float macro = Mathf.PerlinNoise(point.x * .053f + 36, point.y * .053f + 80);
            float detail = Mathf.PerlinNoise(point.x * .19f + 57, point.y * .19f + 14);
            float earth = Mathf.Lerp(.10f, .59f, Ease(.65f * macro + .45f * detail - .06f));
            if (!layout.Project(point, out float s, out float lateral)) return new Vector4(1f - earth, earth, 0, 0);

            float edge = Mathf.Abs(lateral) - AfterRainLayout.HalfWidth(s) + (detail - .5f) * .42f;
            float endFade = Ease((s + 15f) / 11f) * (1f - Ease((s - 717f) / 9f));
            float road = endFade * (1f - Ease((edge + .43f) / 1.04f));
            float verge = endFade * (1f - Ease((edge + .18f) / 1.85f));
            float moisture = Ease((.60f * macro + .40f * detail - .37f) / .43f);
            float worn = Ease((-HeightChange(s, lateral) - .012f) / .175f);
            float mud = road * Mathf.Clamp01(.08f + .37f * moisture + .57f * worn);
            earth = Mathf.Lerp(earth, .78f, verge) * (1f - road);
            return new Vector4(1f - road - earth, earth, road - mud, mud);
        }

        private static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private readonly struct Track
        {
            internal readonly float Start, End, HalfWidth, Depth, Seed;
            private readonly float first, second, third, last;

            internal Track(float start, float end, float first, float second, float third, float last,
                float halfWidth, float depth, float seed)
            {
                Start = start;
                End = end;
                HalfWidth = halfWidth;
                Depth = depth;
                Seed = seed;
                this.first = first;
                this.second = second;
                this.third = third;
                this.last = last;
            }

            internal float Offset(float t)
            {
                // A cubic Bézier avoids sudden steering changes where traces merge.
                float u = 1f - t;
                return u * u * u * first + 3f * u * u * t * second + 3f * u * t * t * third + t * t * t * last;
            }
        }
    }
}
