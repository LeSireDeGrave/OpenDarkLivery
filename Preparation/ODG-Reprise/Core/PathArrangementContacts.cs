// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

internal static partial class PathArrangementGeometry
{
    internal readonly record struct Contact(double A, double B);

    // Null denotes a collinear cubic: its extent is an overlap, not a set of roots.
    internal static List<(double A,double B)>? LineCubic(Edge a, Edge b)
    {
        var line = a.Curve.C1 == null ? a : b;
        var cubic = ReferenceEquals(line,a) ? b : a;
        var direction = Sub(line.Curve.B,line.Curve.A);
        var length = line.Curve.A.DistanceTo(line.Curve.B);
        if (length <= Epsilon) return new();
        double Height(Point p) => Cross(Sub(p,line.Curve.A),direction)/length;
        var h0=Height(cubic.Curve.A);var h1=Height(cubic.Curve.C1!.Value);
        var h2=Height(cubic.Curve.C2!.Value);var h3=Height(cubic.Curve.B);
        if (new[]{h0,h1,h2,h3}.All(h=>Math.Abs(h)<=Epsilon)) return null;
        var roundoff=Math.Max(1e-15,new[]{h0,h1,h2,h3}.Max(Math.Abs)*2e-15);
        double Value(double t) { var u=1-t;return u*u*u*h0+3*u*u*t*h1+3*u*t*t*h2+t*t*t*h3; }
        var stops = new[]{cubic.Start,cubic.End}.Concat(CubicBezierGeometry.Extrema(h0,h1,h2,h3,0)
            .Where(t=>t>cubic.Start&&t<cubic.End)).Order().ToArray();
        var roots = stops.Where(t=>Math.Abs(Value(t))<=roundoff).ToList();
        for(var i=1;i<stops.Length;i++)
        {
            var lo=stops[i-1];var hi=stops[i];var f=Value(lo);
            if(Math.Abs(f)<=roundoff||Math.Abs(Value(hi))<=roundoff||f*Value(hi)>=0)continue;
            for(var n=0;n<60;n++) { var mid=(lo+hi)/2;if(f*Value(mid)>0)lo=mid;else hi=mid; }
            roots.Add((lo+hi)/2);
        }
        var result = new List<(double,double)>();
        foreach(var t in roots.Order())
        {
            var s=Parameter(cubic.Curve.At(t),line.Curve.A,line.Curve.B);
            if(s<line.Start-1e-12||s>line.End+1e-12)continue;
            s=Math.Clamp(s,line.Start,line.End);
            if(line.Curve.At(s).DistanceTo(cubic.Curve.At(t))>Epsilon)continue;
            result.Add(ReferenceEquals(line,a)?(s,t):(t,s));
        }
        return result;
    }

    internal static Curve Restrict(Curve curve,double start,double end)
    {
        if(curve.C1==null)return new(curve.At(start),curve.At(end),null,null,curve.Owner);
        var reverse=end<start;var lo=Math.Min(start,end);var hi=Math.Max(start,end);
        var p=curve.A;var c1=curve.C1.Value;var c2=curve.C2!.Value;var q=curve.B;
        if(hi<1) { var cut=CubicBezierGeometry.SubdivideAt(p,c1,c2,q,hi);c1=cut.LeftControl1;c2=cut.LeftControl2;q=cut.Point; }
        if(lo>0) { var cut=CubicBezierGeometry.SubdivideAt(p,c1,c2,q,lo/hi);p=cut.Point;c1=cut.RightControl1;c2=cut.RightControl2; }
        return reverse?new(q,p,c2,c1,curve.Owner):new(p,q,c1,c2,curve.Owner);
    }

    internal static IReadOnlyList<Contact> Contacts(Edge a,Edge b,CancellationToken token,Action? unresolved=null)
    {
        token.ThrowIfCancellationRequested();
        var aa=new Edge(a.Curve,a.Start,a.End);var bb=new Edge(b.Curve,b.Start,b.End);
        var refinementFailed=false;
        try { Intersect(aa,bb,true); }
        catch(InvalidOperationException) { refinementFailed=true; }
        var result=new List<Contact>();
        foreach(var ta in aa.Cuts.Select(t=>aa.Start+(aa.End-aa.Start)*t))
            foreach(var tb in bb.Cuts.Select(t=>bb.Start+(bb.End-bb.Start)*t))
                if(a.Curve.At(ta).DistanceTo(b.Curve.At(tb))<=Epsilon)result.Add(new(ta,tb));
        if(a.Curve.C1==null||b.Curve.C1==null)return result;
        if(result.Any(c=>c.A==0||c.A==1||c.B==0||c.B==1))return result;

        // A tangent has no transverse chord crossing. Adaptive leaves are monotone
        // along their common tangent: minimize the canonical separation on that axis.
        var u=Sub(a.B,a.A);var v=Sub(b.B,b.A);
        var lengths=Math.Sqrt((u.X*u.X+u.Y*u.Y)*(v.X*v.X+v.Y*v.Y));
        if(lengths<=1e-24||Math.Abs(Cross(u,v))>lengths*.05)
        {if(refinementFailed&&result.Count==0)unresolved?.Invoke();return result;}
        var x=Math.Abs(u.X)>=Math.Abs(u.Y);
        double Axis(Point p)=>x?p.X:p.Y;
        var lo=Math.Max(Math.Min(Axis(a.A),Axis(a.B)),Math.Min(Axis(b.A),Axis(b.B)));
        var hi=Math.Min(Math.Max(Axis(a.A),Axis(a.B)),Math.Max(Axis(b.A),Axis(b.B)));
        if(hi<lo){if(refinementFailed&&result.Count==0)unresolved?.Invoke();return result;}
        double At(Edge edge,double coordinate)
        {
            var left=edge.Start;var right=edge.End;var ascending=Axis(edge.A)<Axis(edge.B);
            for(var i=0;i<48;i++) { var mid=(left+right)/2;if((Axis(edge.Curve.At(mid))<coordinate)==ascending)left=mid;else right=mid; }
            return (left+right)/2;
        }
        double Distance(double coordinate) { var p=a.Curve.At(At(a,coordinate));var q=b.Curve.At(At(b,coordinate));return p.DistanceTo(q); }
        double SlopeDifference(double coordinate)
        {
            var da=a.Curve.Derivative(At(a,coordinate));var db=b.Curve.Derivative(At(b,coordinate));
            return x?da.Y/da.X-db.Y/db.X:da.X/da.Y-db.X/db.Y;
        }
        var leftSlope=SlopeDifference(lo);var rightSlope=SlopeDifference(hi);
        if(double.IsFinite(leftSlope+rightSlope)&&leftSlope*rightSlope<0)
        {
            var left=lo;var right=hi;
            for(var i=0;i<56;i++) { token.ThrowIfCancellationRequested();var mid=(left+right)/2;if(leftSlope*SlopeDifference(mid)>0)left=mid;else right=mid; }
            var axis=(left+right)/2;var ta=At(a,axis);var tb=At(b,axis);
            var roundoff=Math.Max(1,a.Curve.At(ta).DistanceTo(default))*4e-15;
            if(Distance(axis)<=roundoff)
            { result.Clear();result.Add(new(ta,tb));return result; }
        }
        if(result.Count>0)return result;
        for(var i=0;i<56;i++)
        {
            token.ThrowIfCancellationRequested();
            var left=lo+(hi-lo)/3;var right=hi-(hi-lo)/3;
            if(Distance(left)<Distance(right))hi=right;else lo=left;
        }
        var coordinate=(lo+hi)/2;var pa=At(a,coordinate);var pb=At(b,coordinate);
        if(a.Curve.At(pa).DistanceTo(b.Curve.At(pb))<=Epsilon)result.Add(new(pa,pb));
        if(refinementFailed&&result.Count==0)unresolved?.Invoke();
        return result;
    }
}
