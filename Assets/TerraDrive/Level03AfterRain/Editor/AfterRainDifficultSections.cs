using UnityEngine;

namespace TerraDrive.Level03.Editor
{
    internal static class AfterRainDifficultSections
    {
        internal readonly struct Basin
        {
            internal readonly int Id;
            internal readonly float From, To, Level, Depth, Entry, Exit, DryFrom, DryTo, Side, RutScale, MudBase;
            internal readonly bool Heavy, SoftenExistingWetness;

            internal Basin(int id, float from, float to, float level, float depth, float entry, float exit,
                float dryFrom, float dryTo, float side, bool heavy, float rutScale = 1f, float mudBase = .73f,
                bool softenExistingWetness = false)
            {
                Id = id; From = from; To = to; Level = level; Depth = depth; Entry = entry; Exit = exit;
                DryFrom = dryFrom; DryTo = dryTo; Side = side; Heavy = heavy; RutScale = rutScale; MudBase = mudBase;
                SoftenExistingWetness = softenExistingWetness;
            }

            internal float BowlDepth(float station, float lateral, float half)
            {
                float u = Mathf.InverseLerp(From, To, station);
                // The bottom has a slight transverse bias and softer rounded pockets instead of a flat trough.
                float center = Side * (.49f + .51f * Mathf.Sin(u * 5.9f));
                float across = (lateral - center) / half;
                float ripples = .012f * Mathf.Sin(station * 1.14f + lateral * 4.3f) +
                    .007f * Mathf.Sin(station * .68f - lateral * 3.7f);
                return Depth * (1f - .16f * Square(Mathf.Clamp(across,-1f,1f))) + ripples;
            }

            internal float BowlInfluence(float s,float x,float half)
            {
                return Ease(From, From + Entry, s) * (1f - Ease(To - Exit, To, s)) *
                    Across(s,x,half);
            }

            internal float Across(float s,float x,float half) => Ease(.055f,
                Mathf.Lerp(.23f,.40f,.5f+.5f*Mathf.Sin(s*.82f + Side*8)),half-Mathf.Abs(x));

            internal float Tail(float station) => Ease(DryFrom, DryFrom + 2.8f, station) *
                (1f - Ease(DryTo - 3f, DryTo, station));
        }

        // Measured source stretch starts beyond the untouched pool at 510 m.
        internal const float ReferenceStart = 524f;
        internal const float ReferenceEnd = 542f;
        internal static readonly Basin[] Basins =
        {
            new(53, 45.5f, 62.5f, 16.806f, .178f, 3.8f, 5.8f, 59.5f, 74f, -.37f, false),
            new(222, 213.5f, 231.5f, 12.977f, .216f, 5.3f, 4.4f, 229f, 242f, .22f, false),
            new(258, 243.9f, 271f, 12.585f, .273f, 5.6f, 11.0f, 266.7f, 288.5f, .41f, true),
            new(459, 444.8f, 472f, 13.504f, .294f, 5.9f, 11.6f, 467f, 501f, -.32f, true, .70f, .63f, true)
        };

        internal static float RutDepth(float station,float offset,float half,Basin site)
        {
            float u = station - site.DryFrom;
            float left = Mathf.Max(-half + .42f, -.98f + .20f * Mathf.Sin(u * .36f + 1.66f));
            float right = Mathf.Min(half - .42f, .96f + .25f * Mathf.Sin(u * .29f - .59f));
            float first = (1f - Ease(.07f,.77f,Mathf.Abs(offset-left))) * (.218f + .050f*Mathf.Sin(.57f*u));
            float second = (1f - Ease(.09f,.82f,Mathf.Abs(offset-right))) * (.197f + .063f*Mathf.Sin(.48f*u+2.6f));
            float basin = .091f * (1f-Ease(.24f,half,Mathf.Abs(offset))) * (0.54f+.46f*Mathf.Sin(.37f*u+1.3f));
            return (Mathf.Max(first,second) + basin) * site.RutScale;
        }

        internal static float MudAt(Basin site,float station,float offset,float half,float prior)
        {
            float tail = site.Tail(station) * Ease(.075f,.47f,half - Mathf.Abs(offset));
            if (tail <= 0f) return prior;
            if (!site.Heavy) return Mathf.Lerp(prior,Mathf.Min(prior,.46f),tail);
            float grain = Mathf.PerlinNoise(station*.32f+27.4f,offset*.84f+13.8f);
            float target = Mathf.Clamp01(site.MudBase + .12f * grain + .10f * RutDepth(station,offset,half,site) / .31f);
            return Mathf.Lerp(prior,site.SoftenExistingWetness?target:Mathf.Max(prior,target),tail);
        }

        internal static float Ease(float a,float b,float x) => Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,x));
        private static float Square(float x) => x*x;
    }
}
