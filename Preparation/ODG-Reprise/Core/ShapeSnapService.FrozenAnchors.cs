// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class ShapeSnapService
{
    // Broad phase for the existing exact axis snap, scoped to a captured gesture.
    // Axis ranges reuse the sorted/binary-search strategy of the exact snap.
    // Original order preserves the existing coincident-anchor metadata/ties.
    internal sealed class FrozenAnchors
    {
        private readonly SnapAnchor[] _anchors;
        private readonly double[] _x=Array.Empty<double>(),_y=Array.Empty<double>();
        private readonly int[] _xOrder=Array.Empty<int>(),_yOrder=Array.Empty<int>();
        private readonly bool _canQuery;
        private Dictionary<double,int>? _firstX,_firstY;
        internal FrozenAnchors(IEnumerable<SnapAnchor> anchors)
        {
            using var timing=InteractionPerformance.Measure("Snap.TargetAnchors.Build");
            _anchors=anchors.ToArray();
            _canQuery=_anchors.All(a=>double.IsFinite(a.Position.X)&&double.IsFinite(a.Position.Y));
            if(!_canQuery)return;
            _x=new double[_anchors.Length];_y=new double[_anchors.Length];_xOrder=new int[_anchors.Length];_yOrder=new int[_anchors.Length];
            for(int i=0;i<_anchors.Length;i++){_x[i]=_anchors[i].Position.X;_y[i]=_anchors[i].Position.Y;_xOrder[i]=i;_yOrder[i]=i;}
            Array.Sort(_x,_xOrder);Array.Sort(_y,_yOrder);
        }
        internal IReadOnlyList<SnapAnchor> Near(ShapeBounds bounds,IReadOnlyList<SnapAnchor> sources,double tolerance)
            => Near(bounds,sources,tolerance,true);
        internal IReadOnlyList<SnapAnchor> NearBounds(ShapeBounds projectedBounds,double tolerance)
            => Near(projectedBounds,Array.Empty<SnapAnchor>(),tolerance,false);
        private IReadOnlyList<SnapAnchor> Near(ShapeBounds bounds,IReadOnlyList<SnapAnchor> sources,double tolerance,bool nearestAllowed)
        {
            using var timing=InteractionPerformance.Measure("Snap.TargetAnchors.Query");
            if(!_canQuery||!double.IsFinite(bounds.MinX)||!double.IsFinite(bounds.MinY)||!double.IsFinite(bounds.MaxX)||!double.IsFinite(bounds.MaxY)||
                !double.IsFinite(tolerance)||tolerance<0)return _anchors;
            double minX=bounds.MinX,maxX=bounds.MaxX,minY=bounds.MinY,maxY=bounds.MaxY;
            foreach(var source in sources)
            {
                if(!double.IsFinite(source.Position.X)||!double.IsFinite(source.Position.Y))return _anchors;
                minX=Math.Min(minX,source.Position.X);maxX=Math.Max(maxX,source.Position.X);
                minY=Math.Min(minY,source.Position.Y);maxY=Math.Max(maxY,source.Position.Y);
            }
            // A few moving anchors against a dense background need only their
            // nearest references per axis. The exact engine chooses by distance,
            // coordinate and source; coincident references keep original order.
            if(nearestAllowed&&(long)(sources.Count+3)*4<_anchors.Length)
            {
                _firstX??=FirstReferences(_x,_xOrder);_firstY??=FirstReferences(_y,_yOrder);
                var nearest=new HashSet<int>();
                void AddNearest(double value,double[] coordinates,Dictionary<double,int> first)
                {
                    if(!double.IsFinite(value))return;
                    var at=Array.BinarySearch(coordinates,value);if(at<0)at=~at;
                    if(at>0&&Math.Abs(coordinates[at-1]-value)<=tolerance)nearest.Add(first[coordinates[at-1]]);
                    if(at<coordinates.Length&&Math.Abs(coordinates[at]-value)<=tolerance)nearest.Add(first[coordinates[at]]);
                }
                AddNearest(bounds.MinX,_x,_firstX);AddNearest(bounds.CenterX,_x,_firstX);AddNearest(bounds.MaxX,_x,_firstX);
                AddNearest(bounds.MinY,_y,_firstY);AddNearest(bounds.CenterY,_y,_firstY);AddNearest(bounds.MaxY,_y,_firstY);
                foreach(var source in sources){AddNearest(source.Position.X,_x,_firstX);AddNearest(source.Position.Y,_y,_firstY);}
                InteractionPerformance.Count("Snap.TargetAnchors.Total",_anchors.Length);
                InteractionPerformance.Count("Snap.TargetAnchors.Near",nearest.Count);
                return nearest.OrderBy(i=>i).Select(i=>_anchors[i]).ToArray();
            }
            var near=new List<int>();var seen=new HashSet<int>();
            void Add(double[] coordinates,int[] order,double minimum,double maximum)
            {
                int first=0,end=coordinates.Length;
                while(first<end){var middle=first+(end-first)/2;if(coordinates[middle]<minimum)first=middle+1;else end=middle;}
                for(int i=first;i<coordinates.Length&&coordinates[i]<=maximum;i++)if(seen.Add(order[i]))near.Add(order[i]);
            }
            // Distance/subtraction comparisons in the exact engine are rounded
            // doubles. Broaden the search for cancellation/large origins too.
            const double epsilon=2.2204460492503131e-16;
            var guardX=(Math.Max(Math.Abs(minX),Math.Abs(maxX))+tolerance)*8*epsilon;
            var guardY=(Math.Max(Math.Abs(minY),Math.Abs(maxY))+tolerance)*8*epsilon;
            Add(_x,_xOrder,minX-tolerance-guardX,maxX+tolerance+guardX);
            Add(_y,_yOrder,minY-tolerance-guardY,maxY+tolerance+guardY);
            near.Sort();
            InteractionPerformance.Count("Snap.TargetAnchors.Total",_anchors.Length);
            InteractionPerformance.Count("Snap.TargetAnchors.Near",near.Count);
            return near.Select(i=>_anchors[i]).ToArray();
        }
        private static Dictionary<double,int> FirstReferences(double[] coordinates,int[] order)
        {
            var first=new Dictionary<double,int>();
            for(int i=0;i<coordinates.Length;i++)
                if(!first.TryGetValue(coordinates[i],out var index)||order[i]<index)first[coordinates[i]]=order[i];
            return first;
        }
    }
}
