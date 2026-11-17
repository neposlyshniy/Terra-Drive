using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using G=TerraDrive.Level02.Editor.MountainPassGeometry;
namespace TerraDrive.Level02.Completion.Editor
{
    public static class CompletionRoutePlanner
    {
        public sealed class Plan
        {
            public string name;public float start,end;public bool mud;public Vector3[] points;public float[] distances;
            public float Length=>distances[distances.Length-1];
        }
        public static Plan[] Plans;
        const float cell=3;
        static Terrain t;static Dictionary<(int,int),float> heights;
        static Vector3 origin;static int nx,nz;static float[] h,clearance;static bool[] valid;
        public static string Survey()
        {
            G.Design();t=CompletionSurvey.Terrain;
            Plans=new[]{Design("A - Deep mud woodland",40,215,new Vector2(-285,-158),true,new Rect(-355,-260,235,200)),
                Design("B - Conifer contour trail",495,740,new Vector2(42,-25),false,new Rect(-100,-195,290,205))};
            var json=Newtonsoft.Json.JsonConvert.SerializeObject(Plans.Select(p=>new{p.name,p.start,p.end,p.Length,maxGrade=Grade(p.points),bounds=new[]{p.points.Min(v=>v.x),p.points.Max(v=>v.x),p.points.Min(v=>v.z),p.points.Max(v=>v.z)}}),Newtonsoft.Json.Formatting.Indented);
            System.IO.File.WriteAllText(CompletionSurvey.Review+"/route-plan.json",json);return json;
        }
        static Plan Design(string name,float start,float end,Vector2 pivot,bool mud,Rect area)
        {
            origin=new Vector3(area.xMin,0,area.yMin);nx=Mathf.CeilToInt(area.width/cell)+1;nz=Mathf.CeilToInt(area.height/cell)+1;
            h=new float[nx*nz];clearance=new float[h.Length];valid=new bool[h.Length];
            Vector3 a=G.At(start),b=G.At(end);
            for(int z=0;z<nz;z++)for(int x=0;x<nx;x++)
            {
                int i=z*nx+x;var p=origin+new Vector3(x*cell,0,z*cell);h[i]=t.SampleHeight(p);var q=G.Project(p);clearance[i]=q.distance;
                bool endpoint=Vector2.Distance(new Vector2(p.x,p.z),new Vector2(a.x,a.z))<22||Vector2.Distance(new Vector2(p.x,p.z),new Vector2(b.x,b.z))<22;
                valid[i]=q.distance>G.HalfWidth(q.station)+6.5f||endpoint;
            }
            int Node(Vector3 p)=>Mathf.Clamp(Mathf.RoundToInt((p.z-origin.z)/cell),0,nz-1)*nx+Mathf.Clamp(Mathf.RoundToInt((p.x-origin.x)/cell),0,nx-1);
            int first=Node(a),last=Node(b),via=Node(new Vector3(pivot.x,0,pivot.y));valid[first]=valid[last]=valid[via]=true;
            var raw=Find(first,via).Concat(Find(via,last).Skip(1)).ToList();
            // Keep end tangents aligned with the original road, without touching its geometry.
            var controls=new List<Vector3>{a,a+G.Forward(start)*7};
            for(int i=3;i<raw.Count-3;i+=4)controls.Add(raw[i]);
            controls.Add(b-G.Forward(end)*7);controls.Add(b);
            var smooth=new List<Vector3>();
            for(int i=0;i<controls.Count-1;i++)
            {
                var p0=controls[Mathf.Max(0,i-1)];var p1=controls[i];var p2=controls[i+1];var p3=controls[Mathf.Min(i+2,controls.Count-1)];
                int count=Mathf.Max(3,Mathf.CeilToInt(Vector3.Distance(p1,p2)/.8f));
                for(int k=0;k<count;k++){float u=k/(float)count;var p=.5f*((2*p1)+(-p0+p2)*u+(2*p0-5*p1+4*p2-p3)*u*u+(-p0+3*p1-3*p2+p3)*u*u*u);smooth.Add(p);}
            }
            smooth.Add(b);var resampled=new List<Vector3>{a};
            for(int i=1;i<smooth.Count;i++)if(Vector2.Distance(new Vector2(smooth[i].x,smooth[i].z),new Vector2(resampled[resampled.Count-1].x,resampled[resampled.Count-1].z))>=.65f)resampled.Add(smooth[i]);if(Vector3.Distance(resampled[resampled.Count-1],b)>.01f)resampled.Add(b);
            var points=resampled.ToArray();
            for(int pass=0;pass<8;pass++){var copy=(Vector3[])points.Clone();for(int i=10;i<points.Length-10;i++){var mean=Vector3.zero;for(int k=-7;k<=7;k++)mean+=copy[i+k];var q=mean/15;points[i].x=q.x;points[i].z=q.z;}}
            if(mud){ClearEntryRock(points);points=BroadenCorner(points);}
            else{end=810;b=G.At(end);points=RoundForestExit(points,b,G.Forward(end));}
            // A shallow embankment sits above the existing terrain; no terrain is graded under this trail.
            for(int i=0;i<points.Length;i++)
            {
                var f=points[Mathf.Min(i+1,points.Length-1)]-points[Mathf.Max(0,i-1)];f.y=0;var right=Vector3.Cross(Vector3.up,f.normalized);
                float y=float.NegativeInfinity;for(float q=-2.3f;q<=2.3f;q+=.46f)y=Mathf.Max(y,t.SampleHeight(points[i]+right*q));
                points[i].y=y+.18f;
            }
            for(int pass=0;pass<4;pass++)
            {
                var copy=(Vector3[])points.Clone();for(int i=2;i<points.Length-2;i++){float mean=0;for(int k=-2;k<=2;k++)mean+=copy[i+k].y;points[i].y=Mathf.Max(points[i].y,mean/5);}
            }
            float[] ds=Distances(points);float length=ds[ds.Length-1];
            for(int i=0;i<points.Length;i++)
            {
                float blend=Mathf.Min(Mathf.SmoothStep(0,1,Mathf.Clamp01(ds[i]/14)),Mathf.SmoothStep(0,1,Mathf.Clamp01((length-ds[i])/14)));
                float join=ds[i]<length/2?a.y+(G.At(start+ds[i]).y-a.y):b.y+(G.At(end-(length-ds[i])).y-b.y);
                points[i].y=Mathf.Lerp(join+.018f,points[i].y,blend);
            }
            // Minimal grade-limited embankment envelope, keeping both existing junction heights fixed.
            for(int pass=0;pass<2;pass++)
            {
                for(int i=1;i<points.Length;i++){var d=points[i]-points[i-1];d.y=0;points[i].y=Mathf.Max(points[i].y,points[i-1].y-(ds[i]<32?.23f:.19f)*d.magnitude);}
                for(int i=points.Length-2;i>=0;i--){var d=points[i]-points[i+1];d.y=0;points[i].y=Mathf.Max(points[i].y,points[i+1].y-(ds[i]<32?.23f:.19f)*d.magnitude);}
            }
            if(Mathf.Abs(points[0].y-a.y)>.08f||Mathf.Abs(points[points.Length-1].y-b.y)>.08f)throw new Exception(name+" cannot join: start rise "+(points[0].y-a.y)+" end rise "+(points[points.Length-1].y-b.y));
            return new Plan{name=name,start=start,end=end,mud=mud,points=points,distances=Distances(points)};
        }
        static Vector3[] RoundForestExit(Vector3[] source,Vector3 end,Vector3 endForward)
        {
            var anchor=new Vector3(118.55f,0,-65.3f);
            int cut=Enumerable.Range(10,source.Length-20).OrderBy(i=>new Vector2(source[i].x-anchor.x,source[i].z-anchor.z).sqrMagnitude).First();
            var p0=source[cut];var forward=(source[cut]-source[cut-3]);forward.y=0;forward.Normalize();
            var p1=p0+forward*15;var p2=end-endForward*15;var points=source.Take(cut+1).ToList();
            for(int i=1;i<=65;i++){float t=i/65f,u=1-t;points.Add(u*u*u*p0+3*u*u*t*p1+3*u*t*t*p2+t*t*t*end);}return points.ToArray();
        }
        // Uniform spacing makes the new forest bend wider than the buggy's turning circle.
        static Vector3[] BroadenCorner(Vector3[] source)
        {
            var ds=new float[source.Length];for(int i=1;i<source.Length;i++){var d=source[i]-source[i-1];d.y=0;ds[i]=ds[i-1]+d.magnitude;}
            var list=new List<Vector3>();int j=0;
            for(float s=0;s<ds.Last();s+=.8f){while(j<ds.Length-2&&ds[j+1]<s)j++;list.Add(Vector3.Lerp(source[j],source[j+1],Mathf.InverseLerp(ds[j],ds[j+1],s)));}list.Add(source.Last());
            var p=list.ToArray();
            for(int pass=0;pass<12;pass++)
            {
                var copy=(Vector3[])p.Clone();
                for(int i=11;i<p.Length-11;i++)
                {
                    float s=i*.8f,blend=G.Smooth(55,68,s)*(1-G.Smooth(135,155,s));if(blend<=0)continue;
                    var mean=Vector3.zero;for(int k=-10;k<=10;k++)mean+=copy[i+k];mean/=21;
                    p[i].x=Mathf.Lerp(copy[i].x,mean.x,blend);p[i].z=Mathf.Lerp(copy[i].z,mean.z,blend);
                }
            }
            return p;
        }
        // Leave the existing roadside boulder at main station 58 untouched and take its north side.
        static void ClearEntryRock(Vector3[] points)
        {
            var ds=Distances(points);
            for(int i=1;i<points.Length;i++)if(ds[i]<58)points[i].z+=4.2f*G.Smooth(3,15,ds[i])*(1-G.Smooth(32,58,ds[i]));
            for(int pass=0;pass<5;pass++)
            {var copy=(Vector3[])points.Clone();for(int i=3;i<points.Length-3&&ds[i]<52;i++){var mean=(copy[i-2]+copy[i-1]+copy[i]+copy[i+1]+copy[i+2])/5;points[i].x=mean.x;points[i].z=mean.z;}}
        }
        static List<Vector3> Find(int start,int goal)
        {
            var cost=Enumerable.Repeat(float.PositiveInfinity,h.Length).ToArray();var previous=Enumerable.Repeat(-1,h.Length).ToArray();var open=new SortedSet<(float score,int serial,int node)>();int id=0;cost[start]=0;open.Add((0,id++,start));var done=new bool[h.Length];
            Vector3 Pos(int node)=>origin+new Vector3(node%nx*cell,h[node],node/nx*cell);
            while(open.Count>0)
            {
                var item=open.Min;open.Remove(item);int u=item.node;if(done[u])continue;done[u]=true;if(u==goal)break;
                int x=u%nx,z=u/nx;
                for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
                {
                    if(dx==0&&dz==0)continue;int xx=x+dx,zz=z+dz;if(xx<0||xx>=nx||zz<0||zz>=nz)continue;int v=zz*nx+xx;if(!valid[v])continue;
                    float distance=cell*Mathf.Sqrt(dx*dx+dz*dz),grade=Mathf.Abs(h[v]-h[u])/distance;if(grade>.31f)continue;
                    float next=cost[u]+distance*(1+grade*grade*14+.15f*Mathf.Exp(-clearance[v]/12));if(next>=cost[v])continue;cost[v]=next;previous[v]=u;
                    var off=Pos(v)-Pos(goal);off.y=0;open.Add((next+off.magnitude,id++,v));
                }
            }
            if(previous[goal]<0)throw new Exception("No terrain-following branch path to "+Pos(goal));
            var path=new List<Vector3>();for(int p=goal;p>=0;p=previous[p]){path.Add(Pos(p));if(p==start)break;}path.Reverse();return path;
        }
        public static float[] Distances(Vector3[] p){var d=new float[p.Length];for(int i=1;i<p.Length;i++)d[i]=d[i-1]+Vector3.Distance(p[i],p[i-1]);return d;}
        public static float Grade(Vector3[] p){float result=0;for(int i=2;i<p.Length-2;i++){var v=p[i+2]-p[i-2];result=Mathf.Max(result,Mathf.Atan2(Mathf.Abs(v.y),new Vector2(v.x,v.z).magnitude)*Mathf.Rad2Deg);}return result;}
    }
}
