// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Exact parity witnesses, indexed by ordinate. The original crossing
/// predicate is unchanged; only edges which cannot cross the ray are omitted.</summary>
internal sealed class VectorizationContainment
{
    private readonly Point[] _ring;
    private readonly int[]? _next;
    private readonly List<int>[]? _rows;
    private readonly double _minY, _maxY, _maxX;
    internal VectorizationContainment(Point[] ring, CancellationToken token):this(ring,null,token) { }
    private VectorizationContainment(Point[] ring,int[]? next,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _ring=ring;
        _next=next;
        _minY=double.PositiveInfinity;_maxY=_maxX=double.NegativeInfinity;
        foreach(var p in ring){_minY=Math.Min(_minY,p.Y);_maxY=Math.Max(_maxY,p.Y);_maxX=Math.Max(_maxX,p.X);}
        if(ring.Length<32||_minY==_maxY)return;
        var rows=new List<int>[Math.Min(256,(int)Math.Ceiling(Math.Sqrt(ring.Length)))];
        for(var row=0;row<rows.Length;row++)rows[row]=new();
        var entries=0;
        for(var i=0;i<ring.Length;i++)
        {
            if((i&1023)==0)token.ThrowIfCancellationRequested();
            var a=ring[i];var b=ring[Next(i)];if(a.Y==b.Y)continue;
            var first=Row(Math.Min(a.Y,b.Y),rows.Length);var last=Row(Math.Max(a.Y,b.Y),rows.Length);
            for(var row=first;row<=last;row++)
            {
                // Bounded indexing memory; the same exact traversal is the fallback.
                if(++entries>1_000_000)return;
                rows[row].Add(i);
            }
        }
        _rows=rows;
    }
    // XOR of contour parities equals parity of their combined crossings. Explicit
    // successors close each contour independently, with no connecting edges.
    internal static VectorizationContainment Combine(IEnumerable<VectorizationContainment> contours,CancellationToken token)
    {
        var points=new List<Point>();var next=new List<int>();
        foreach(var contour in contours)
        {
            token.ThrowIfCancellationRequested();var offset=points.Count;
            for(var i=0;i<contour._ring.Length;i++)
            {
                if((i&1023)==0)token.ThrowIfCancellationRequested();
                points.Add(contour._ring[i]);next.Add(offset+contour.Next(i));
            }
        }
        return new(points.ToArray(),next.ToArray(),token);
    }
    private int Next(int i)=>_next?[i]??(i+1)%_ring.Length;
    private int Row(double y,int count)=>Math.Clamp((int)((y-_minY)/(_maxY-_minY)*count),0,count-1);
    internal bool Contains(Point p,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(p.Y<_minY||p.Y>=_maxY||p.X>=_maxX)return false;
        var inside=false;
        bool Crosses(int i)
        {
            var a=_ring[i];var b=_ring[Next(i)];
            return (a.Y>p.Y)!=(b.Y>p.Y)&&p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X;
        }
        if(_rows is { } rows)
        {
            var candidates=rows[Row(p.Y,rows.Length)];
            for(var i=0;i<candidates.Count;i++){if((i&255)==0)token.ThrowIfCancellationRequested();if(Crosses(candidates[i]))inside=!inside;}
        }
        else for(var i=0;i<_ring.Length;i++){if((i&255)==0)token.ThrowIfCancellationRequested();if(Crosses(i))inside=!inside;}
        return inside;
    }
}
