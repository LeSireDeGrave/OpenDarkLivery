// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class SmartGuideService
{
    // Gesture-owned immutable references. No cache survives a document change.
    internal sealed class PreparedBounds(IEnumerable<ShapeBounds> bounds)
    {
        internal readonly ShapeBounds[] Bounds = bounds.ToArray();
        private SpacingAxis? _horizontal, _vertical;
        private Dictionary<(SmartGuideAxis,double),byte>? _alignmentRoles;
        internal SpacingMatch? Spacing(ShapeBounds candidate, bool horizontal, double tolerance) =>
            (horizontal ? _horizontal ??= new(Bounds, true) : _vertical ??= new(Bounds, false))
                .Find(candidate, tolerance);
        internal double AlignmentDistance(SmartGuideLine line,ShapeBounds candidate)
        {
            if(_alignmentRoles==null)
            {
                _alignmentRoles=new();
                void Add(SmartGuideAxis axis,double position,byte role)
                {var key=(axis,position);_alignmentRoles[key]=(byte)(_alignmentRoles.GetValueOrDefault(key)|role);}
                foreach(var b in Bounds)
                {
                    Add(SmartGuideAxis.Vertical,b.CenterX,1);Add(SmartGuideAxis.Vertical,b.MinX,2);Add(SmartGuideAxis.Vertical,b.MaxX,2);
                    Add(SmartGuideAxis.Horizontal,b.CenterY,1);Add(SmartGuideAxis.Horizontal,b.MinY,2);Add(SmartGuideAxis.Horizontal,b.MaxY,2);
                }
            }
            var roles=_alignmentRoles.GetValueOrDefault((line.Axis,line.PositionMm));
            var vertical=line.Axis==SmartGuideAxis.Vertical;
            var distance=(roles&1)!=0?Math.Abs((vertical?candidate.CenterX:candidate.CenterY)-line.PositionMm):double.PositiveInfinity;
            if((roles&2)!=0)distance=Math.Min(distance,Math.Min(Math.Abs((vertical?candidate.MinX:candidate.MinY)-line.PositionMm),
                Math.Abs((vertical?candidate.MaxX:candidate.MaxY)-line.PositionMm)));
            return distance;
        }
    }

    // A merge-sort range tree: query a suffix/prefix in sibling order and the
    // nearest endpoint within that range. It represents references, never pairs.
    private sealed class EndpointRanges
    {
        private readonly (double Value, int Index)[][] _nodes;
        private readonly int _count;
        internal EndpointRanges(double[] values)
        {
            _count = values.Length;
            _nodes = new (double, int)[Math.Max(1, 4 * _count)][];
            if (_count > 0) Build(1, 0, _count);
            (double Value, int Index)[] Build(int node, int start, int end)
            {
                if (end-start == 1) return _nodes[node] = new[] { (values[start], start) };
                var middle = (start+end)/2;
                return _nodes[node] = Build(node*2,start,middle).Concat(Build(node*2+1,middle,end))
                    .OrderBy(v=>v.Value).ThenBy(v=>v.Index).ToArray();
            }
        }
        private static int Lower((double Value,int Index)[] values, double value, bool upper=false)
        {
            var low=0;var high=values.Length;
            while(low<high){var mid=(low+high)/2;if(values[mid].Value<value||upper&&values[mid].Value==value)low=mid+1;else high=mid;}
            return low;
        }
        internal void Nearest(int from,int to,double minimum,double maximum,double limit,Func<double,double> correction,Action<int> visit)
            => Nearest(1,0,_count,from,to,minimum,maximum,limit,correction,visit);
        private void Nearest(int node,int start,int end,int from,int to,double minimum,double maximum,double limit,Func<double,double> correction,Action<int> visit)
        {
            if(start>=to||end<=from||start==end)return;
            var entries=_nodes[node];
            if(entries[^1].Value<minimum||entries[0].Value>maximum||
                correction(Math.Max(minimum,entries[0].Value)) < -limit ||
                correction(Math.Min(maximum,entries[^1].Value)) > limit)return;
            if(start>=from&&end<=to)
            {
                var values=_nodes[node];var lo=Lower(values,minimum);var hi=Lower(values,maximum,true);
                var low=lo;var high=hi;
                while(low<high){var mid=(low+high)/2;if(correction(values[mid].Value)>0)low=mid+1;else high=mid;}
                Check(values,low,lo,hi,visit);Check(values,low-1,lo,hi,visit);
                return;
            }
            var middle=(start+end)/2;
            Nearest(node*2,start,middle,from,to,minimum,maximum,limit,correction,visit);
            Nearest(node*2+1,middle,end,from,to,minimum,maximum,limit,correction,visit);
        }
        private static void Check((double Value,int Index)[] values,int index,int lo,int hi,Action<int> visit)
        {
            if(index<lo||index>=hi)return;
            index=Lower(values,values[index].Value);
            visit(values[index].Index);
        }
    }

    private sealed class SpacingAxis
    {
        private readonly ShapeBounds[] _ordered;
        private readonly EndpointRanges _minimums,_maximums;
        private readonly bool _horizontal;
        internal SpacingAxis(ShapeBounds[] targets,bool horizontal)
        {
            _horizontal=horizontal;
            _ordered=targets.OrderBy(b=>Center(b,horizontal)).ToArray();
            _minimums=new(_ordered.Select(b=>Minimum(b,horizontal)).ToArray());
            _maximums=new(_ordered.Select(b=>Maximum(b,horizontal)).ToArray());
        }
        internal SpacingMatch? Find(ShapeBounds candidate,double tolerance)
        {
            using var performance=InteractionPerformance.Measure("SmartGuides.Spacing.Query");
            var h=_horizontal;var found=false;double best=0,referenceGap=0;var bestLeft=0;var bestRight=0;var bestKind=0;long visited=0;
            void Consider(int left,int right,int kind,double correction)
            {
                visited++;
                if(!(Math.Abs(correction)<=tolerance))return;
                if(found)
                {
                    var compare=Math.Abs(correction).CompareTo(Math.Abs(best));
                    if(compare==0)compare=correction.CompareTo(best);
                    if(compare==0)compare=left.CompareTo(bestLeft);
                    if(compare==0)compare=right.CompareTo(bestRight);
                    if(compare==0)compare=kind.CompareTo(bestKind);
                    if(compare>=0)return;
                }
                found=true;best=correction;bestLeft=left;bestRight=right;bestKind=kind;
                referenceGap=Minimum(_ordered[right],h)-Maximum(_ordered[left],h);
            }
            for(var i=0;i<_ordered.Length;i++)
            {
                var index=i;var b=_ordered[i];var min=Minimum(b,h);var max=Maximum(b,h);
                if(min-Maximum(candidate,h)>=-tolerance)
                _minimums.Nearest(i+1,_ordered.Length,max,double.PositiveInfinity,found?Math.Abs(best):tolerance,
                    value=>min-(value-max)-Maximum(candidate,h),
                    right=>Consider(index,right,0,min-(Minimum(_ordered[right],h)-max)-Maximum(candidate,h)));
                if(max-Minimum(candidate,h)<=tolerance)
                _maximums.Nearest(0,i,double.NegativeInfinity,min,found?Math.Abs(best):tolerance,
                    value=>max+(min-value)-Minimum(candidate,h),
                    left=>Consider(left,index,1,max+(min-Maximum(_ordered[left],h))-Minimum(candidate,h)));
                // Preserve the established 'between' relation, including thin
                // and degenerate bounds and the original pair tie ordering.
                // Compute its correction with the original arithmetic per pair.
                // For narrow/degenerate candidates preserve every floating-point
                // tie of the historical between formula. Wide selections cannot
                // match it (remaining space is minus their width).
                var roundoff=1e-14*(Math.Abs(min)+Math.Abs(Minimum(candidate,h))+Math.Abs(Maximum(candidate,h))+1);
                if(Maximum(candidate,h)-Minimum(candidate,h)<=tolerance+roundoff)
                for(var left=0;left<i;left++)
                {
                    var gap=min-Maximum(_ordered[left],h);if(gap<0)continue;
                    var exact=Maximum(_ordered[left],h)+gap-Minimum(candidate,h);
                    var rest=min-(Maximum(candidate,h)+exact);
                    if(Math.Abs(rest-gap)<=tolerance)Consider(left,i,2,exact);
                }
            }
            InteractionPerformance.Count("SmartGuides.Spacing.Candidates",visited);
            if(!found)return null;
            var moved=Translate(candidate,h,best);
            var all=_ordered.Append(moved).OrderBy(b=>Center(b,h)).ToArray();
            var candidateIndex=Array.IndexOf(all,moved);var start=candidateIndex;var end=candidateIndex;
            while(start>0&&Math.Abs(Minimum(all[start],h)-Maximum(all[start-1],h)-referenceGap)<=tolerance)start--;
            while(end<all.Length-1&&Math.Abs(Minimum(all[end+1],h)-Maximum(all[end],h)-referenceGap)<=tolerance)end++;
            var series=all.Skip(start).Take(end-start+1).ToArray();
            var markers=series.Zip(series.Skip(1),(a,b)=>new SmartSpacingMarker(h?SmartGuideAxis.Horizontal:SmartGuideAxis.Vertical,
                Maximum(a,h),Minimum(b,h),(CrossCenter(a,h)+CrossCenter(b,h))/2,Minimum(b,h)-Maximum(a,h))).ToArray();
            return new(best,markers);
        }
    }
}
