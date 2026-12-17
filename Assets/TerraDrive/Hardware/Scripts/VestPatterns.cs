using System;
using System.Text;
using UnityEngine;

namespace TerraDrive.Hardware
{
    internal enum VestCue
    {
        Accelerate,
        Brake,
        Rough,
        Collision,
        Landing,
        Ignition,
        Shift,
        EngineLoad,
        Turn,
        Drift,
        Takeoff,
        Shutdown
    }

    internal static class VestPatterns
    {
        internal readonly struct Pulse
        {
            internal readonly int Delay, Duration, Strength;
            internal readonly int Area;
            internal Pulse(int delay, int duration, int strength, int area)
            {
                Delay = delay;
                Duration = duration;
                Strength = strength;
                Area = area;
            }
        }

        internal readonly struct Pattern
        {
            internal readonly string Name;
            internal readonly int Priority;
            internal readonly Pulse[] Beats;
            internal Pattern(string name, int priority, params Pulse[] beats)
            {
                Name = name;
                Priority = priority;
                Beats = beats;
            }
        }

        internal static readonly Pattern[] All =
        {
            new("Разгон", 2, new Pulse(0, 100, 44, 0x0600), new Pulse(110, 125, 64, 0x0900)),
            new("Торможение", 3, new Pulse(0, 130, 80, 0x000F), new Pulse(145, 80, 56, 0x0006)),
            new("Неровности", 2, new Pulse(0, 65, 50, 0x00F0), new Pulse(90, 65, 40, 0xF000)),
            new("Столкновение", 6, new Pulse(0, 145, 90, 0x00FF), new Pulse(155, 75, 58, 0x0099)),
            new("Приземление", 5, new Pulse(0, 120, 84, 0xF0F0), new Pulse(135, 100, 46, 0x0F00)),
            new("Пуск двигателя", 3, new Pulse(0, 95, 36, 0x0060), new Pulse(110, 150, 52, 0xFF00)),
            new("Смена направления", 3, new Pulse(0, 85, 46, 0x9000), new Pulse(105, 70, 38, 0x0060)),
            new("Тяга двигателя", 1, new Pulse(0, 95, 34, 0x6000)),
            new("Поворот", 2, new Pulse(0, 120, 54, 0x0099)),
            new("Занос", 4, new Pulse(0, 95, 56, 0x0090), new Pulse(115, 95, 60, 0x9000)),
            new("Отрыв от земли", 4, new Pulse(0, 80, 40, 0x0660), new Pulse(95, 65, 30, 0x0909)),
            new("Выключение двигателя", 3, new Pulse(0, 120, 50, 0x0F00), new Pulse(145, 85, 28, 0x6000))
        };
        internal const string Stop = "{\"Submit\":[{\"type\":\"turnOff\",\"key\":\"TerraDriveFront\"},{\"type\":\"turnOff\",\"key\":\"TerraDriveBack\"}]}";
        internal static string Frame(Pulse beat, float gain, Vector3 hit)
        {
            int strength = Mathf.RoundToInt(System.Math.Min(80, (int)beat.Strength) * Mathf.Clamp01(gain));
            if (strength <= 0)
            {
                return null;
            }

            int area = beat.Area;
            if (hit != Vector3.zero)
            {
                if (Mathf.Abs(hit.z) < .35f)
                {
                    area |= area << 8;
                }
                else if (hit.z < 0f)
                {
                    area <<= 8;
                }
                if (Mathf.Abs(hit.x) > .35f)
                {
                    area &= hit.x < 0f ? 0x3333 : 0xCCCC;
                }
            }
            var json = new StringBuilder(512).Append("{\"Register\":[],\"Submit\":[");
            Panel("Front", area & 255);
            if ((area & 255) != 0 && (area >> 8) != 0)
            {
                json.Append(',');
            }
            Panel("Back", area >> 8);
            return json.Append("]}").ToString();
            void Panel(string panel, int mask)
            {
                if (mask == 0)
                {
                    return;
                }
                json.Append("{\"type\":\"frame\",\"key\":\"TerraDrive").Append(panel).Append("\",\"Frame\":{\"position\":\"Vest").Append(panel).Append("\",\"durationMillis\":").Append(beat.Duration).Append(",\"pathPoints\":[],\"dotPoints\":[");
                bool comma = false;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((mask & (1 << bit)) == 0)
                    {
                        continue;
                    }
                    if (comma)
                    {
                        json.Append(',');
                    }
                    comma = true;
                    json.Append("{\"index\":").Append(bit < 4 ? bit : bit +
                        8).Append(",\"intensity\":").Append(strength).Append('}');
                }
                json.Append("]}}");
            }
        }
    }
}
