using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerraDrive.Level03.Editor
{
    internal sealed class AfterRainLayout
    {
        public const float Length = 700f;
        public static readonly float[] TreeGateStations = { 93f, 220f, 397f, 568f };
        private const float CellSize = 8f;
        private const float BlendMargin = 22f;
        private const int GroundSamples = 350;
        private readonly Vector2[] spline;
        private readonly float[] arcDistances;
        private readonly float planScale;
        private readonly float splineLength;
        private readonly Segment[] segments;
        private readonly List<int>[] cells;
        private readonly Vector2 origin;
        private readonly int columns;
        private readonly int rows;

        private static readonly Vector2[] ControlPoints =
        {
            new(-64, 0), new(-64, 23), new(-53, 57), new(-22, 86), new(23, 106),
            new(54, 136), new(49, 160), new(9, 177), new(-30, 200), new(-48, 230),
            new(-39, 260), new(-2, 281), new(43, 296), new(59, 316), new(54, 337),
            new(21, 365), new(-22, 389), new(-36, 417), new(-21, 445), new(10, 464),
            new(38, 482), new(53, 508), new(45, 534), new(45, 552)
        };

        // Heights are in metres, indexed by distance along the road.
        private static readonly Vector2[] Profile =
        {
            new(0, 16), new(12, 16), new(52, 17), new(108, 21.1f), new(151, 19.8f),
            new(222, 13.1f), new(258, 12.7f), new(311, 17.1f), new(355, 20.6f),
            new(408, 15.4f), new(459, 13.6f), new(508, 18.9f), new(561, 21),
            new(612, 15.4f), new(649, 13.4f), new(687, 15), new(700, 15)
        };

        public AfterRainLayout(Vector3 terrainOrigin, Vector3 terrainSize)
        {
            const int subdivisions = 40;
            spline = new Vector2[(ControlPoints.Length - 1) * subdivisions + 1];
            arcDistances = new float[spline.Length];
            for (int i = 0; i < spline.Length; i++)
            {
                int segment = Mathf.Min(i / subdivisions, ControlPoints.Length - 2);
                float t = (i - segment * subdivisions) / (float)subdivisions;
                Vector2 start = ControlPoints[segment];
                Vector2 end = ControlPoints[segment + 1];
                Vector2 startTangent = segment == 0 ? end - start : (end - ControlPoints[segment - 1]) * .5f;
                Vector2 endTangent = segment == ControlPoints.Length - 2 ? end - start :
                    (ControlPoints[segment + 2] - start) * .5f;
                spline[i] = Hermite(start, startTangent, end, endTangent, t);
                if (i > 0) arcDistances[i] = arcDistances[i - 1] + Vector2.Distance(spline[i - 1], spline[i]);
            }
            splineLength = arcDistances[^1];

            // Solve for horizontal length so the measured route includes its climbs and descents.
            float horizontalLength = Length;
            for (int iteration = 0; iteration < 3; iteration++)
            {
                float length3D = 0f;
                float step = Length / GroundSamples;
                for (int i = 1; i <= GroundSamples; i++)
                {
                    float rise = Elevation(i * step) - Elevation((i - 1) * step);
                    float run = horizontalLength / GroundSamples;
                    length3D += Mathf.Sqrt(run * run + rise * rise);
                }
                horizontalLength -= length3D - Length;
            }
            planScale = horizontalLength / splineLength;

            origin = new Vector2(terrainOrigin.x, terrainOrigin.z);
            columns = Mathf.CeilToInt(terrainSize.x / CellSize);
            rows = Mathf.CeilToInt(terrainSize.z / CellSize);
            cells = new List<int>[columns * rows];
            segments = new Segment[GroundSamples + 2];
            float previous = -15f;
            for (int i = 0; i < segments.Length; i++)
            {
                float next = i <= GroundSamples ? i * Length / GroundSamples : Length + 26f;
                Vector2 a = Plan(previous);
                Vector2 b = Plan(next);
                segments[i] = new Segment(a, b, previous, next);
                Vector2 min = Vector2.Min(a, b) - Vector2.one * BlendMargin;
                Vector2 max = Vector2.Max(a, b) + Vector2.one * BlendMargin;
                for (int row = Row(min.y); row <= Row(max.y); row++)
                for (int col = Column(min.x); col <= Column(max.x); col++)
                    (cells[row * columns + col] ??= new List<int>()).Add(i);
                previous = next;
            }
        }

        public Vector3 Center(float station)
        {
            Vector2 point = Plan(station);
            return new Vector3(point.x, Elevation(station), point.y);
        }

        private Vector2 Plan(float station)
        {
            if (station < 0f) return spline[0] * planScale + (spline[1] - spline[0]).normalized * station;
            if (station > Length) return spline[^1] * planScale + (spline[^1] - spline[^2]).normalized * (station - Length);
            float distance = station * splineLength / Length;
            int found = Array.BinarySearch(arcDistances, distance);
            if (found >= 0) return spline[found] * planScale;
            int after = Mathf.Clamp(~found, 1, spline.Length - 1);
            return planScale * Vector2.Lerp(spline[after - 1], spline[after],
                Mathf.InverseLerp(arcDistances[after - 1], arcDistances[after], distance));
        }

        private static float Elevation(float station)
        {
            for (int i = 1; i < Profile.Length; i++)
                if (station <= Profile[i].x)
                    return Mathf.Lerp(Profile[i - 1].y, Profile[i].y,
                        Ease(Mathf.InverseLerp(Profile[i - 1].x, Profile[i].x, station)));
            return Profile[^1].y;
        }

        public static float HalfWidth(float station)
        {
            float width = 4.56f + .19f * Mathf.Sin(station * .079f) + .12f * Mathf.Sin(station * .027f);
            width = AdjustWidth(width, station, 53f, 3.4f, 4f, 13f);
            width = AdjustWidth(width, station, TreeGateStations[0], 2.92f, 4f, 13f);
            width = AdjustWidth(width, station, 160f, 6.50f, 6f, 18f);
            width = AdjustWidth(width, station, TreeGateStations[1], 2.86f, 4f, 13f);
            width = AdjustWidth(width, station, 278f, 3.34f, 5f, 12f);
            width = AdjustWidth(width, station, 326f, 6.24f, 6f, 16f);
            width = AdjustWidth(width, station, TreeGateStations[2], 2.94f, 4f, 14f);
            width = AdjustWidth(width, station, 468f, 3.32f, 5f, 14f);
            width = AdjustWidth(width, station, 518f, 6.74f, 6f, 17f);
            width = AdjustWidth(width, station, TreeGateStations[3], 2.83f, 4f, 14f);
            width = AdjustWidth(width, station, 634f, 3.34f, 5f, 13f);
            width = Mathf.Lerp(width, 6.45f, Ease(Mathf.InverseLerp(668f, 690f, station)));
            return width * .5f;
        }

        public float Height(Vector2 point)
        {
            float hill = 18.5f + 2.9f * Mathf.Sin(point.x * .018f - point.y * .015f)
                + 2.3f * Mathf.Cos(point.y * .027f + point.x * .01f)
                + 2.1f * Mathf.Sin(point.x * .039f + point.y * .016f)
                + 1.7f * (Mathf.PerlinNoise(point.x * .035f + 44f, point.y * .035f + 37f) - .5f);
            if (!Project(point, out float station, out float lateral)) return hill;

            float edge = Mathf.Abs(lateral) - HalfWidth(station);
            float shoulder = Ease(Mathf.InverseLerp(.3f, 3.2f, edge));
            float nearRoad = Elevation(station) - .045f * Mathf.Min(Mathf.Abs(lateral), 2.2f) / 2.2f;
            nearRoad += shoulder * (.22f * Mathf.Sin(station * .057f + Mathf.Sign(lateral)));
            float closeToRoad = 1f - Ease(Mathf.InverseLerp(1.2f, 17f, edge));
            return Mathf.Lerp(hill, nearRoad, closeToRoad * EndFade(station));
        }

        public Vector3 Paint(Vector2 point)
        {
            float scatter = Mathf.PerlinNoise(point.x * .092f + 17f, point.y * .092f + 61f);
            float litter = Mathf.Lerp(.10f, .55f, Ease(scatter));
            if (!Project(point, out float station, out float lateral)) return new Vector3(1f - litter, litter, 0);
            float edgeNoise = .34f * (Mathf.PerlinNoise(point.x * .46f + 29f, point.y * .46f + 43f) - .5f);
            float edge = Mathf.Abs(lateral) - HalfWidth(station) + edgeNoise;
            float fade = EndFade(station);
            float earth = fade * (1f - Ease(Mathf.InverseLerp(-.42f, .43f, edge))) * Mathf.Lerp(.90f, 1f, scatter);
            float shoulder = fade * (1f - Ease(Mathf.InverseLerp(-.20f, 1.85f, edge)));
            litter = Mathf.Lerp(litter, .84f, shoulder) * (1f - earth);
            return new Vector3(1f - earth - litter, litter, earth);
        }

        internal bool Project(Vector2 point, out float station, out float lateral)
        {
            station = lateral = 0f;
            var cell = cells[Row(point.y) * columns + Column(point.x)];
            if (cell == null) return false;
            float closest = BlendMargin * BlendMargin;
            bool found = false;
            foreach (int index in cell)
            {
                var segment = segments[index];
                Vector2 offset = point - segment.start;
                float t = Vector2.Dot(offset, segment.delta) * segment.inverseLengthSquared;
                if ((index == 0 && t < 0f) || (index == segments.Length - 1 && t > 1f)) continue;
                t = Mathf.Clamp01(t);
                Vector2 gap = offset - segment.delta * t;
                if (gap.sqrMagnitude >= closest) continue;
                closest = gap.sqrMagnitude;
                station = Mathf.Lerp(segment.first, segment.last, t);
                float side = segment.delta.y * gap.x - segment.delta.x * gap.y;
                lateral = Mathf.Sqrt(closest) * Mathf.Sign(side);
                found = true;
            }
            return found;
        }

        private int Column(float x) => Mathf.Clamp(Mathf.FloorToInt((x - origin.x) / CellSize), 0, columns - 1);
        private int Row(float z) => Mathf.Clamp(Mathf.FloorToInt((z - origin.y) / CellSize), 0, rows - 1);
        private static float AdjustWidth(float width, float station, float center, float target, float middle, float blend) =>
            Mathf.Lerp(width, target, 1f - Ease(Mathf.InverseLerp(middle, middle + blend, Mathf.Abs(station - center))));
        private static float EndFade(float station) => Ease(Mathf.InverseLerp(-15f, -5f, station)) *
            (1f - Ease(Mathf.InverseLerp(Length + 17f, Length + 26f, station)));
        private static float Ease(float t) => t * t * (3f - 2f * t);
        private static Vector2 Hermite(Vector2 a, Vector2 da, Vector2 b, Vector2 db, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * a + (t3 - 2f * t2 + t) * da
                + (-2f * t3 + 3f * t2) * b + (t3 - t2) * db;
        }

        private readonly struct Segment
        {
            public readonly Vector2 start, delta;
            public readonly float first, last, inverseLengthSquared;

            public Segment(Vector2 a, Vector2 b, float first, float last)
            {
                start = a;
                delta = b - a;
                inverseLengthSquared = 1f / delta.sqrMagnitude;
                this.first = first;
                this.last = last;
            }
        }
    }
}
