using UnityEngine;

namespace TerraDrive.Level03.Editor
{
    internal sealed class AfterRainMud
    {
        internal const float CutLimit = .39f;

        internal readonly struct Basin
        {
            internal readonly float Station, Offset, Length, Width, Cut, Fill;
            internal Basin(float station, float offset, float length, float width, float cut, float fill)
            { Station = station; Offset = offset; Length = length; Width = width; Cut = cut; Fill = fill; }
        }

        // Length and width are radii; the flood survey computes the actual wetted outline.
        internal static readonly Basin[] Pools =
        {
            new(53, -.67f, 4.4f, 1.16f, .23f, .145f),
            new(107, .66f, 4.9f, 1.17f, .25f, .16f),
            new(152, -.28f, 6.8f, 2.18f, .29f, .22f),
            new(222, -.80f, 5.5f, 1.04f, .26f, .175f),
            new(258, .30f, 8.6f, 1.85f, .25f, .23f),
            new(309, .80f, 4.3f, 1.13f, .25f, .145f),
            new(356, -.59f, 4.7f, 1.24f, .28f, .18f),
            new(400, .58f, 3.85f, 1.04f, .21f, .11f),
            new(459, -.13f, 7.8f, 2.02f, .27f, .24f),
            new(510, .63f, 6.3f, 1.79f, .28f, .21f),
            new(563, -.62f, 5.0f, 1.22f, .29f, .18f),
            new(610, .65f, 4.3f, 1.30f, .23f, .14f),
            new(649, .15f, 7.85f, 1.93f, .30f, .24f)
        };

        private static readonly Vector3[] Bands =
        {
            new(28, 36, .64f), new(85, 37, .96f), new(157, 31, .94f),
            new(218, 27, .93f), new(256, 26, .98f), new(311, 25, .67f),
            new(362, 26, .80f), new(397, 24, .95f), new(456, 29, .97f),
            new(508, 31, .92f), new(557, 29, .97f), new(611, 22, .69f),
            new(649, 25, .98f), new(680, 18, .54f)
        };

        private readonly AfterRainRuts original;

        internal AfterRainMud(AfterRainLayout layout) => original = new AfterRainRuts(layout);

        internal float PreserveEdge(float station, float lateral) =>
            Smooth(.16f, .52f, AfterRainLayout.HalfWidth(station) - Mathf.Abs(lateral)) *
            Smooth(9f, 18f, station) * (1f - Smooth(685f, 698f, station));

        internal float Cut(float station, float lateral, out float rutDepth)
        {
            float previous = Mathf.Max(0f, -original.HeightChange(station, lateral));
            float edge = PreserveEdge(station, lateral);
            rutDepth = previous;
            if (edge <= 0f) return 0f;

            float mud = MudBand(station);
            // Sideways scrapes weave around older grooves and fade independently at both ends.
            float half = AfterRainLayout.HalfWidth(station) - .38f;
            float line = half * (.49f * Mathf.Sin(station * .118f) + .30f * Mathf.Sin(station * .203f + 1.7f));
            float second = half * (.65f * Mathf.Sin(station * .084f + 3f) - .17f * Mathf.Sin(station * .33f));
            float width = .46f + .24f * Noise(station * .125f, 7.31f);
            float scrape = 1f - Smooth(.025f, width, Mathf.Abs(lateral - line));
            float oldCrossing = 1f - Smooth(.04f, width * 1.16f, Mathf.Abs(lateral - second));
            float tornSoil = mud * Mathf.Max(scrape * .108f * Noise(station * .25f, 20.1f),
                oldCrossing * .104f * Noise(station * .122f, 43.9f));
            float churn = mud * previous * Mathf.Lerp(.18f, .48f, Noise(station * .28f, lateral * 1.4f + 9.3f));
            float washout = 0f;
            foreach (var basin in Pools)
            {
                float along = (station - basin.Station) / basin.Length;
                if (Mathf.Abs(along) >= 1f) continue;
                float center = basin.Offset + .27f * along + .15f * Mathf.Sin(4.9f * along);
                float across = (lateral - center) / (basin.Width * (1f + .13f * Mathf.Sin(4.5f * along + 1f)));
                float radius = Mathf.Sqrt(along * along + across * across);
                float target = basin.Cut * (1f - Smooth(.15f, 1f, radius));
                washout = Mathf.Max(washout, target - .20f * previous);
            }

            float cut = Mathf.Min(CutLimit - previous, edge * Mathf.Max(churn + tornSoil, washout));
            float lip = .041f * mud * edge * (1f - Smooth(.12f, .26f, previous))
                * (1f - Smooth(.095f, .21f, Mathf.Abs(Mathf.Abs(lateral - line) - width * .91f)))
                * Noise(station * .30f, 83.1f) * (1f - Smooth(.025f, .095f, cut));
            rutDepth = Mathf.Max(0f, previous + cut - lip);
            return cut - lip;
        }

        internal float MudWeight(float station, float lateral)
        {
            float edge = PreserveEdge(station, lateral);
            if (edge <= 0f) return 0f;
            float wetness = MudBand(station);
            Cut(station, lateral, out float rutDepth);
            float softness = Smooth(.025f, .25f, rutDepth);
            float mottling = Noise(.29f * station + 17f, .87f * lateral + 33f);
            return Mathf.Clamp01(edge * Mathf.Max(wetness * (.62f + .34f * softness + .15f * mottling),
                softness * .72f));
        }

        private static float MudBand(float station)
        {
            float weight = 0f;
            foreach (var band in Bands)
            {
                float distance = Mathf.Abs(station - band.x);
                weight = Mathf.Max(weight, band.z * (1f - Smooth(band.y * .45f, band.y, distance)));
            }
            return weight;
        }

        private static float Noise(float x, float y) => Mathf.Clamp01(Mathf.PerlinNoise(x, y));

        private static float Smooth(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));
    }
}
