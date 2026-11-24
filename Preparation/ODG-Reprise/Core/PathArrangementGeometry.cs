// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Managed canonical curve and half-edge primitives shared with Vitrail.</summary>
internal static partial class PathArrangementGeometry
{
    internal const double CurveToleranceMm=.001;
    internal const double Epsilon=1e-8;
    internal sealed record Curve(Point A,Point B,Point? C1,Point? C2,string Owner)
    {
        public Point At(double t)=>C1 is { } c?CubicBezierGeometry.Evaluate(A,c,C2!.Value,B,Math.Clamp(t,0,1)):Lerp(A,B,t);
        public Point Derivative(double t)
        {
            if(C1 is not { } c)return Sub(B,A);
            var u=1-t;var d=C2!.Value;
            return new(3*(u*u*(c.X-A.X)+2*u*t*(d.X-c.X)+t*t*(B.X-d.X)),3*(u*u*(c.Y-A.Y)+2*u*t*(d.Y-c.Y)+t*t*(B.Y-d.Y)));
        }
        public Point SecondDerivative(double t)
        {
            if(C1 is not {} c)return default;var d=C2!.Value;
            return new(6*((1-t)*(d.X-2*c.X+A.X)+t*(B.X-2*d.X+c.X)),
                6*((1-t)*(d.Y-2*c.Y+A.Y)+t*(B.Y-2*d.Y+c.Y)));
        }
    }
    internal sealed class Edge(Curve curve,double start,double end)
    {
        public Curve Curve=curve;
        public double Start=start,End=end;
        public readonly Point A=curve.At(start);
        public readonly Point B=curve.At(end);
        public string Owner=>Curve.Owner;
        public List<double> Cuts=new(){0,1};
        public Point At(double t)=>Curve.At(Start+(End-Start)*t);
    }
    internal sealed record Half(int A,int B,int Twin,Curve Curve,double Start,double End);
    internal sealed record Face(Point[] Points,Half[] Edges,string Topology,double Area,string Identity);
    internal static string FaceIdentity(IEnumerable<Half> edges)
    {
        // A directed cyclic word distinguishes opposite sides of the same separators.
        // Subdivision and geometry changes do not change this logical boundary walk.
        var word=new List<string>();
        foreach(var edge in edges)
        {
            var token=edge.Curve.Owner+(edge.End>edge.Start?"+":"-");
            if(word.Count==0||word[^1]!=token)word.Add(token);
        }
        if(word.Count>1&&word[0]==word[^1])word.RemoveAt(word.Count-1);
        return Enumerable.Range(0,word.Count).Select(i=>string.Join("/",word.Skip(i).Concat(word.Take(i))))
            .Order(StringComparer.Ordinal).First();
    }
    internal static Point Lerp(Point a,Point b,double t)=>new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
    internal static double Cross(Point a,Point b)=>a.X*b.Y-a.Y*b.X;
    internal static Point Sub(Point a,Point b)=>new(a.X-b.X,a.Y-b.Y);
    internal static double SignedArea(IReadOnlyList<Point> p)
    {double a=0;for(var i=0;i<p.Count;i++)a+=Cross(Sub(p[i],p[0]),Sub(p[(i+1)%p.Count],p[0]));return a/2;}
    internal static IEnumerable<Edge> Subdivide(Curve curve,Point a,Point c1,Point c2,Point b,double start,double end,int depth)
    {
        double Distance(Point p){var t=a.DistanceTo(b)<Epsilon?0:Math.Clamp(Parameter(p,a,b),0,1);return Lerp(a,b,t).DistanceTo(p);}
        if(Math.Max(Distance(c1),Distance(c2))<=CurveToleranceMm||depth>=24){yield return new(curve,start,end);yield break;}
        var split=CubicBezierGeometry.SubdivideAt(a,c1,c2,b,.5);var mid=(start+end)/2;
        foreach(var edge in Subdivide(curve,a,split.LeftControl1,split.LeftControl2,split.Point,start,mid,depth+1))yield return edge;
        foreach(var edge in Subdivide(curve,split.Point,split.RightControl1,split.RightControl2,b,mid,end,depth+1))yield return edge;
    }
    internal static double Parameter(Point p,Point a,Point b)
    {var v=Sub(b,a);return ((p.X-a.X)*v.X+(p.Y-a.Y)*v.Y)/(v.X*v.X+v.Y*v.Y);}
    internal static void Intersect(Edge a,Edge b,bool relativeDeterminant=false)
    {
        var padding=a.Curve.C1!=null||b.Curve.C1!=null?CurveToleranceMm*2:Epsilon;
        if(Math.Max(a.A.X,a.B.X)+padding<Math.Min(b.A.X,b.B.X)||Math.Max(b.A.X,b.B.X)+padding<Math.Min(a.A.X,a.B.X)||
           Math.Max(a.A.Y,a.B.Y)+padding<Math.Min(b.A.Y,b.B.Y)||Math.Max(b.A.Y,b.B.Y)+padding<Math.Min(a.A.Y,a.B.Y))return;
        // The shared line/cubic primitive also finds double roots (tangencies),
        // which a crossing-only chord test cannot discover.
        if ((a.Curve.C1 == null) != (b.Curve.C1 == null) && LineCubic(a,b) is { } contacts)
        {
            foreach (var (ta,tb) in contacts)
            {
                a.Cuts.Add(Math.Clamp((ta-a.Start)/(a.End-a.Start),0,1));
                b.Cuts.Add(Math.Clamp((tb-b.Start)/(b.End-b.Start),0,1));
            }
            return;
        }
        void Contact(Edge endpoint,Edge target)
        {
            if(ReferenceEquals(endpoint.Curve,target.Curve)||target.Curve.C1 is not { } c)return;
            foreach(var end in new[]{0d,1d})
            {
                if(end==0&&endpoint.Start!=0||end==1&&endpoint.End!=1)continue;
                var p=endpoint.At(end);
                if(Lerp(target.A,target.B,Math.Clamp(Parameter(p,target.A,target.B),0,1)).DistanceTo(p)>padding)continue;
                var t=CubicBezierGeometry.FindClosestParameter(target.Curve.A,c,target.Curve.C2!.Value,target.Curve.B,p);
                if(t>=target.Start-1e-10&&t<=target.End+1e-10&&target.Curve.At(t).DistanceTo(p)<=Epsilon)
                {endpoint.Cuts.Add(end);target.Cuts.Add(Math.Clamp((t-target.Start)/(target.End-target.Start),0,1));}
            }
        }
        Contact(a,b);Contact(b,a);
        var u=Sub(a.B,a.A);var v=Sub(b.B,b.A);var d=Sub(b.A,a.A);var den=Cross(u,v);
        var determinantThreshold=relativeDeterminant?1e-14*Math.Sqrt((u.X*u.X+u.Y*u.Y)*(v.X*v.X+v.Y*v.Y)):1e-14;
        if(Math.Abs(den)>determinantThreshold)
        {
            var t=Cross(d,v)/den;var s=Cross(d,u)/den;
            if(t>=-1e-12&&t<=1+1e-12&&s>=-1e-12&&s<=1+1e-12)
            {
                var ta=a.Start+(a.End-a.Start)*t;var tb=b.Start+(b.End-b.Start)*s;
                if(a.Curve.C1!=null||b.Curve.C1!=null)
                {
                    for(var iteration=0;iteration<16;iteration++)
                    {
                        var delta=Sub(b.Curve.At(tb),a.Curve.At(ta));if(Math.Abs(delta.X)+Math.Abs(delta.Y)<1e-10)break;
                        var da=a.Curve.Derivative(ta);var db=b.Curve.Derivative(tb);var determinant=Cross(da,db);
                        if(Math.Abs(determinant)<1e-16)break;
                        ta+=Cross(delta,db)/determinant;tb+=Cross(delta,da)/determinant;
                    }
                    if(ta<a.Start-1e-8||ta>a.End+1e-8||tb<b.Start-1e-8||tb>b.End+1e-8||a.Curve.At(ta).DistanceTo(b.Curve.At(tb))>Epsilon)
                        throw new InvalidOperationException("Intersection de courbes ambiguë. Écartez légèrement les tangentes ; l’état précédent est conservé.");
                    t=(ta-a.Start)/(a.End-a.Start);s=(tb-b.Start)/(b.End-b.Start);
                }
                a.Cuts.Add(Math.Clamp(t,0,1));b.Cuts.Add(Math.Clamp(s,0,1));
            }
        }
        else if(Math.Abs(Cross(d,u))<=Epsilon*Math.Sqrt(u.X*u.X+u.Y*u.Y))
        {
            foreach(var p in new[]{b.A,b.B}){var t=Parameter(p,a.A,a.B);if(t>0&&t<1)a.Cuts.Add(t);}
            foreach(var p in new[]{a.A,a.B}){var t=Parameter(p,b.A,b.B);if(t>0&&t<1)b.Cuts.Add(t);}
        }
    }
    internal static double CurvedArea(IReadOnlyList<Half> ring,IReadOnlyList<Point> vertices)
        {
            // Three-point Gaussian integration is exact for cross(cubic, derivative), degree <= 5.
            var origin=vertices[ring[0].A];double area=0;var g=Math.Sqrt(3d/5);
            foreach(var e in ring)
            {
                var mid=(e.Start+e.End)/2;var half=(e.End-e.Start)/2;
                double At(double t)=>Cross(Sub(e.Curve.At(t),origin),e.Curve.Derivative(t));
                area+=half*(5d/9*At(mid-half*g)+8d/9*At(mid)+5d/9*At(mid+half*g))/2;
            }
            return area;
        }
    internal sealed record Arrangement(List<Point> Vertices,List<Half> Halves,List<int>[] Outgoing,List<Face> Faces,Func<Point,int> Vertex);
    internal static Arrangement Build(IEnumerable<Edge> edges,string[] cutOwners,bool preserveCoincident=false,CancellationToken token=default,
        int maxFaces=int.MaxValue,bool extractFaces=true)
    {
        var vertices=new List<Point>();var buckets=new Dictionary<(long,long),List<int>>();
        int Vertex(Point p)
        {
            var x=(long)Math.Floor(p.X/Epsilon);var y=(long)Math.Floor(p.Y/Epsilon);
            for(var dx=-1;dx<=1;dx++)for(var dy=-1;dy<=1;dy++)if(buckets.TryGetValue((x+dx,y+dy),out var list))
                foreach(var n in list)if(vertices[n].DistanceTo(p)<=Epsilon)return n;
            var index=vertices.Count;vertices.Add(p);if(!buckets.TryGetValue((x,y),out var bucket))buckets[(x,y)]=bucket=new();bucket.Add(index);return index;
        }
        var halves=new List<Half>();var seen=new Dictionary<(int,int),List<int>>();
        foreach(var edge in edges)
        {
            token.ThrowIfCancellationRequested();
            var ts=edge.Cuts.Distinct().Order().ToArray();
            for(var i=1;i<ts.Length;i++)
            {
                var a=Vertex(edge.At(ts[i-1]));var b=Vertex(edge.At(ts[i]));
                if(a==b&&(!preserveCoincident||edge.Curve.C1==null))continue;
                var t0=edge.Start+(edge.End-edge.Start)*ts[i-1];var t1=edge.Start+(edge.End-edge.Start)*ts[i];
                var key=(Math.Min(a,b),Math.Max(a,b));
                if(!seen.TryGetValue(key,out var coincident))seen[key]=coincident=new();
                // Equal vertices do not imply equal curves: two arcs can enclose a face.
                bool Same(Half other)
                {
                    var start=other.A==a?other.Start:other.End;var end=other.A==a?other.End:other.Start;
                    return new[]{1d/3,2d/3}.All(t=>edge.Curve.At(t0+(t1-t0)*t).DistanceTo(other.Curve.At(start+(end-start)*t))<=Epsilon);
                }
                var duplicate=preserveCoincident?-1:coincident.FirstOrDefault(i=>Same(halves[i]),-1);
                if(duplicate>=0&&!preserveCoincident)
                {
                    var first=Array.IndexOf(cutOwners,halves[duplicate].Curve.Owner);
                    var second=Array.IndexOf(cutOwners,edge.Owner);
                    if(first>=0&&second>=0&&first!=second)
                        throw new InvalidOperationException($"Séparations {first+1} et {second+1} superposées — intersection ambiguë, ajustez la séparation.");
                    continue;
                }
                coincident.Add(halves.Count);
                var index=halves.Count;halves.Add(new(a,b,index+1,edge.Curve,t0,t1));halves.Add(new(b,a,index,edge.Curve,t1,t0));
            }
        }
        var outgoing=Enumerable.Range(0,vertices.Count).Select(_=>new List<int>()).ToArray();
        for(var i=0;i<halves.Count;i++)outgoing[halves[i].A].Add(i);
        foreach(var list in outgoing)list.Sort((a,b)=>preserveCoincident?CompareDirections(halves[a],halves[b]):Angle(halves[a]).CompareTo(Angle(halves[b])));
        int CompareDirections(Half a,Half b)
        {
            double Direction(Half edge)
            {
                var angle=Angle(edge);if(Math.Abs(angle)<1e-12)return 0;
                return angle<0?angle+2*Math.PI:angle;
            }
            var first=Direction(a);var second=Direction(b);
            if(Math.Abs(first-second)>1e-12)return first.CompareTo(second);
            // Equal tangent directions need the infinitesimal curvature order.
            // Otherwise tangent loops can be walked as an exterior figure-eight
            // and their bounded faces disappear. Vitrail retains its old policy.
            double Curvature(Half edge)
            {
                var tangent=edge.Curve.Derivative(edge.Start);var length=Math.Sqrt(tangent.X*tangent.X+tangent.Y*tangent.Y);
                return length<=Epsilon?0:Math.Sign(edge.End-edge.Start)*Cross(tangent,edge.Curve.SecondDerivative(edge.Start))/(length*length*length);
            }
            var order=Curvature(a).CompareTo(Curvature(b));
            return order!=0?order:string.CompareOrdinal(a.Curve.Owner,b.Curve.Owner);
        }
        double Angle(Half e)
        {
            var tangent=e.Curve.Derivative(e.Start);var direction=Math.Sign(e.End-e.Start);
            if(Math.Abs(tangent.X)+Math.Abs(tangent.Y)<=Epsilon)return Math.Atan2(vertices[e.B].Y-vertices[e.A].Y,vertices[e.B].X-vertices[e.A].X);
            return Math.Atan2(direction*tangent.Y,direction*tangent.X);
        }
        var visited=new bool[halves.Count];var faces=new List<Face>();
        if(!extractFaces)return new(vertices,halves,outgoing,faces,Vertex);
        for(var start=0;start<halves.Count;start++)
        {
            token.ThrowIfCancellationRequested();
            if(visited[start])continue;var ring=new List<Point>();var ringEdges=new List<Half>();var owners=new HashSet<string>();var current=start;
            do
            {
                token.ThrowIfCancellationRequested();
                if(visited[current]&&current!=start)throw new InvalidOperationException("Topologie Vitrail ambiguë. L’état précédent est conservé.");
                visited[current]=true;var e=halves[current];ring.Add(vertices[e.A]);ringEdges.Add(e);owners.Add(e.Curve.Owner);
                var next=outgoing[e.B];current=next[(next.IndexOf(e.Twin)+next.Count-1)%next.Count];
            }while(current!=start);
            var area=CurvedArea(ringEdges,vertices);if(area>1e-10)
            {
                if(faces.Count>=maxFaces)throw new PathSplitBudgetException("cycles");
                // Only Vitrail needs the historical region-identity word. The
                // general CORE keeps segment provenance instead; avoid building
                // every cyclic rotation of a many-segment contour here.
                faces.Add(new(ring.ToArray(),ringEdges.ToArray(),string.Join("/",owners.Order()),area,preserveCoincident?"":FaceIdentity(ringEdges)));
            }
        }
        return new(vertices,halves,outgoing,faces,Vertex);
    }
}
