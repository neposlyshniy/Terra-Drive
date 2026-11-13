using System;
using UnityEngine;

namespace TerraDrive.Level02.Editor
{
    /// <summary>Deterministic map geometry only. Arc-length integration keeps design stations meaningful.
    /// No vehicle, input or telemetry behavior is implemented here.</summary>
    public static class MountainPassGeometry
    {
        public const float Finish = 1200f, Length = 1245f, Step = .5f;
        public static readonly Vector3 TerrainOrigin = new Vector3(-500, 0, -500);
        public static readonly Vector3 TerrainSize = new Vector3(1000, 280, 1000);
        private static readonly Vector2[] HeadingKeys = {
            new Vector2(0,0),
            new Vector2(20,-20),
            new Vector2(55,-60),
            new Vector2(90,-10),
            new Vector2(125,40),
            new Vector2(165,75),
            new Vector2(205,85),
            new Vector2(245,60),
            new Vector2(255,65),
            new Vector2(320,235),
            new Vector2(360,235),
            new Vector2(430,60),
            new Vector2(465,35),
            new Vector2(500,85),
            new Vector2(550,20),
            new Vector2(585,80),
            new Vector2(620,130),
            new Vector2(655,50),
            new Vector2(695,100),
            new Vector2(730,45),
            new Vector2(750,10),
            new Vector2(780,-25),
            new Vector2(805,10),
            new Vector2(825,5),
            new Vector2(845,5),
            new Vector2(870,40),
            new Vector2(900,75),
            new Vector2(925,75),
            new Vector2(935,75),
            new Vector2(1015,-95),
            new Vector2(1040,-95),
            new Vector2(1080,-55),
            new Vector2(1115,-105),
            new Vector2(1150,-20),
            new Vector2(1185,0),
            new Vector2(1245,0)};
        private static readonly Vector2[] GradeKeys = {
            new Vector2(0,0),
            new Vector2(12,0),
            new Vector2(40,7),
            new Vector2(70,11),
            new Vector2(95,5),
            new Vector2(125,10),
            new Vector2(150,6),
            new Vector2(180,12),
            new Vector2(210,7),
            new Vector2(245,10),
            new Vector2(280,9),
            new Vector2(320,7),
            new Vector2(350,-5),
            new Vector2(375,-6),
            new Vector2(400,6),
            new Vector2(430,10),
            new Vector2(470,11),
            new Vector2(500,5),
            new Vector2(520,-5),
            new Vector2(550,-10),
            new Vector2(580,-6),
            new Vector2(620,-11),
            new Vector2(650,-4),
            new Vector2(680,-10),
            new Vector2(715,-5),
            new Vector2(750,-10),
            new Vector2(780,-7),
            new Vector2(805,-3),
            new Vector2(815,0),
            new Vector2(845,0),
            new Vector2(860,5),
            new Vector2(885,10),
            new Vector2(910,12),
            new Vector2(935,7),
            new Vector2(980,9),
            new Vector2(1015,5),
            new Vector2(1040,-7),
            new Vector2(1065,-6),
            new Vector2(1090,6),
            new Vector2(1115,11),
            new Vector2(1140,7),
            new Vector2(1160,4),
            new Vector2(1180,0),
            new Vector2(1245,0)};
        public const float Ford = 830f;
        public static Vector3[] Points { get; private set; }
        public static float[] Distances { get; private set; }
        public static void Design()
        {
            int count = Mathf.RoundToInt(Length / Step) + 1;
            Points = new Vector3[count]; Distances = new float[count]; Points[0] = new Vector3(0,30,0);
            Vector3 min = Points[0], max = Points[0];
            for (int i = 1; i < count; i++)
            {
                float s = i * Step - Step * .5f, heading = Key(HeadingKeys, s) * Mathf.Deg2Rad, grade = Key(GradeKeys, s) * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(Mathf.Sin(heading) * Mathf.Cos(grade), Mathf.Sin(grade), Mathf.Cos(heading) * Mathf.Cos(grade));
                Points[i] = Points[i - 1] + direction * Step;
                Distances[i] = Distances[i - 1] + Vector3.Distance(Points[i], Points[i - 1]);
                min = Vector3.Min(min, Points[i]); max = Vector3.Max(max, Points[i]);
            }
            var centre = (min + max) * .5f; centre.y = 0;
            for (int i = 0; i < count; i++) Points[i] -= centre;
        }
        public static Vector3 At(float station)
        {
            if (Points == null) Design();
            float index = Mathf.Clamp(station / Step, 0, Points.Length - 1); int a = Mathf.Min((int)index, Points.Length - 2);
            return Vector3.Lerp(Points[a], Points[a + 1], index - a);
        }
        public static Vector3 Forward(float station) => Vector3.ProjectOnPlane(At(station + .2f) - At(station - .2f), Vector3.up).normalized;
        public static Vector3 Right(float station) => Vector3.Cross(Vector3.up, Forward(station));
        public static float HalfWidth(float s)
        {
            float width=2.65f+.20f*Mathf.Sin(s*.041f)+.12f*Mathf.Sin(s*.097f);
            width+=.95f*Window(s,248,266,321,339)+1.05f*Window(s,355,371,432,447)+.95f*Window(s,929,945,1018,1035);
            width-=.34f*Window(s,570,580,610,622)+.25f*Window(s,693,702,718,731);
            return width+.55f*Window(s,0,1,13,25)+.45f*Window(s,805,813,847,862)+1.0f*Smooth(1170,1190,s);
        }
        public static float Profile(float s,float x)
        {
            float rocky=Window(s,500,521,733,752),ford=Window(s,809,816,844,852),end=1-Smooth(1160,1183,s);
            float rough=(.012f*Mathf.Sin(s*1.1f)+.014f*Mathf.Sin(s*.41f+x*.83f)+rocky*(.022f*Mathf.Sin(s*1.63f+x*.7f)+.015f*Mathf.Sin(s*.77f-x*1.8f)))*(1-ford)*end;
            float rut=Mathf.Exp(-Mathf.Pow((Mathf.Abs(x)-1.06f-.06f*Mathf.Sin(s*.10f))/.36f,2))*(.032f+.038f*rocky+.025f*Window(s,32,50,240,252))*(1-ford)*end;
            float shelves=.10f*(Smooth(93,94.6f,s)-Smooth(96,98,s))+.10f*(Smooth(212,213.4f,s)-Smooth(215,217,s))
                +.115f*(Smooth(546,547.5f,s)-Smooth(550,552,s))+.12f*Bump(s,613,1.5f)+.10f*Bump(s,711,1.45f)+.11f*Bump(s,1094,1.7f);
            float gullies=-.065f*Bump(s,175,1.5f)-.075f*Bump(s,575,1.6f)-.065f*Bump(s,1027,1.5f);
            float bank=Mathf.Tan(1.8f*Mathf.Deg2Rad)*Mathf.Sin(s*.027f)*x*(1-ford)*end;
            float cobbles=ford*(.018f*Mathf.Sin(s*2.4f+x*2.2f)+.017f*Mathf.Cos(s*1.3f-x*2.0f));
            return rough-rut+shelves+gullies+bank+cobbles-.02f*Mathf.Pow(x/HalfWidth(s),2)*(1-ford)*end;
        }
        public static Vector3 Surface(float s, float lateral)
        { var p = At(s) + Right(s) * lateral; p.y += Profile(s, lateral); return p; }
        public static Vector3 Normal(float s, float lateral)
        {
            Vector3 along = Surface(Mathf.Min(Length,s+.08f),lateral) - Surface(Mathf.Max(0,s-.08f),lateral);
            Vector3 across = Surface(s,lateral+.04f) - Surface(s,lateral-.04f);
            return Vector3.Cross(along,across).normalized;
        }
        public static float TerrainHeight(float x, float z)
        {
            float ridge = 177f * Mathf.Exp(-Mathf.Pow((x - 240 - z * .12f) / 175f,2) - Mathf.Pow((z - 15) / 380f,2));
            float north = 145f * Mathf.Exp(-Mathf.Pow((x + 25) / 250f,2) - Mathf.Pow((z - 290) / 175f,2));
            float west = 95f * Mathf.Exp(-Mathf.Pow((x + 330) / 140f,2) - Mathf.Pow((z - 80) / 290f,2));
            float ridged = 1f - Mathf.Abs(Mathf.PerlinNoise((x+1300)*.007f,(z+1700)*.007f)*2-1);
            float detail = 8f * ridged + 3f * Mathf.Sin(x * .025f + z * .014f) + 2f * Mathf.Sin(z * .061f - x * .019f);
            float spine=16f*Mathf.Pow(1-Mathf.Abs(Mathf.Sin((x-z*.27f)*.018f)),3);
            float ravine=-24f*Mathf.Exp(-Mathf.Pow((x+140+z*.4f)/25f,2)-Mathf.Pow((z-100)/180f,2));
            float h = 12 + ridge + north + west + detail + spine + ravine;
            var river = At(Ford); var stream = Right(Ford); var crossing = Forward(Ford);
            Vector3 delta = new Vector3(x-river.x,0,z-river.z);
            float along = Mathf.Abs(Vector3.Dot(delta,stream)), across = Mathf.Abs(Vector3.Dot(delta,crossing));
            float channel = (1-Smooth(5.6f,18,across)) * (1-Smooth(42,62,along));
            float bed = river.y - .19f + .025f * Mathf.Sin(Vector3.Dot(delta,stream)*.19f);
            h = Mathf.Lerp(h,bed,channel);
            return Mathf.Clamp(h, 3, 270);
        }
        public static (float station,float lateral,float distance) Project(Vector3 p)
        {
            float best=float.MaxValue, station=0, lateral=0;
            for(int i=0;i<Points.Length-4;i+=4)
            {
                var a=Points[i];var b=Points[Mathf.Min(i+4,Points.Length-1)];var d=b-a;d.y=0;var v=p-a;v.y=0;
                float t=Mathf.Clamp01(Vector3.Dot(v,d)/d.sqrMagnitude);var nearest=Vector3.Lerp(a,b,t);var off=p-nearest;off.y=0;
                if(off.sqrMagnitude<best){best=off.sqrMagnitude;station=(i+t*4)*Step;lateral=Vector3.Dot(off,Vector3.Cross(Vector3.up,d.normalized));}
            }
            return(station,lateral,Mathf.Sqrt(best));
        }
        public static float Smooth(float a,float b,float s) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,s));
        private static float Window(float s,float a,float b,float c,float d) => Smooth(a,b,s)*(1-Smooth(c,d,s));
        private static float Bump(float s,float centre,float radius) => Mathf.Exp(-Mathf.Pow((s-centre)/radius,2));
        private static float Key(Vector2[] keys,float s)
        {int i=0;while(i<keys.Length-2&&keys[i+1].x<s)i++;return Mathf.Lerp(keys[i].y,keys[i+1].y,Smooth(keys[i].x,keys[i+1].x,s));}
    }
}
