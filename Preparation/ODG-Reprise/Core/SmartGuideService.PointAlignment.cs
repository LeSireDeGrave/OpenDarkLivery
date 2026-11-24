// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class SmartGuideService
{
    // Obliques are visual feedback, never positional snap references. Small
    // inputs retain their exhaustive order; dense feedback keeps the nearest
    // axes, including distant reference pairs, without sampling the references.
    internal sealed class PointAlignmentQuery
    {
        internal const int ExhaustiveReferenceCount = 128; // <= 8128 pairs
        internal const int ObliqueFeedbackLimit = 32;
        private readonly Point[] _points;
        private int[] _order=Array.Empty<int>();
        private readonly double[] _angles, _radii, _unitX, _unitY;
        private readonly IComparer<int> _angularComparer;
        private readonly List<Node> _nodes;
        private SmartGuideLine[] _axes=Array.Empty<SmartGuideLine>();
        private bool _collinear;
        private bool _densePrepared;
        private bool _axesPrepared;
        private double _coordinateMagnitude;
        private Point _lastPoint;
        private double _lastTolerance;
        private IReadOnlyList<SmartGuideLine>? _last;
        private List<Candidate>? _lastCandidates;
        private Point[]? _lastMoving;
        private double _lastMovingTolerance;
        private IReadOnlyList<SmartGuideLine>? _lastMany;
        private bool _lastManyBounded;
        private bool _lastManyAxes;
        private readonly record struct Node(double MinAngle,double MaxAngle,double MinRadius,
            int Start,int Count,int MinimumOrder,int MaximumOrder,int Left,int Right);
        private readonly record struct Candidate(int First,int Second,double Rank,SmartGuideLine Line,Point Direction,double Offset);

        internal PointAlignmentQuery(IEnumerable<Point> references)
        {
            using var timing=InteractionPerformance.Measure("PathGuides.Index.Build");
            var unique=new HashSet<(double X,double Y)>();var points=new List<Point>();
            foreach(var p in references)if(unique.Add((p.X,p.Y)))
            {points.Add(p);_coordinateMagnitude=Math.Max(_coordinateMagnitude,Math.Max(Math.Abs(p.X),Math.Abs(p.Y)));}
            _points=points.ToArray();
            _angles=new double[_points.Length];_radii=new double[_points.Length];
            _unitX=new double[_points.Length];_unitY=new double[_points.Length];
            _angularComparer=Comparer<int>.Create((a,b)=>{var c=_angles[a].CompareTo(_angles[b]);return c!=0?c:a.CompareTo(b);});
            _nodes=new(Math.Max(1,_points.Length/3));
            if(_points.Length>ExhaustiveReferenceCount)PrepareDense();
            InteractionPerformance.Count("PathGuides.Index.References",_points.Length);
        }

        private void PrepareDense()
        {
            if(_densePrepared)return;
            _order=Enumerable.Range(0,_points.Length).ToArray();
            _collinear=_points.Length<3||_points.Skip(2).All(p=>
                (p.X-_points[0].X)*(_points[1].Y-_points[0].Y)==(p.Y-_points[0].Y)*(_points[1].X-_points[0].X));
            _densePrepared=true;
        }
        private void EnsureAxes()
        {
            if(_axesPrepared)return;
            var axes=new List<SmartGuideLine>(_points.Length*2);var xs=new HashSet<double>();var ys=new HashSet<double>();
            foreach(var p in _points)
            {
                if(xs.Add(p.X))axes.Add(new(SmartGuideAxis.Vertical,p.X,SmartGuideKind.Alignment));
                if(ys.Add(p.Y))axes.Add(new(SmartGuideAxis.Horizontal,p.Y,SmartGuideKind.Alignment));
            }
            _axes=axes.ToArray();
            _axesPrepared=true;
        }

        private void PrepareAngular(Point point)
        {
            using var timing=InteractionPerformance.Measure("PathGuides.AngularIndex.Build");
            for(var i=0;i<_points.Length;i++)
            {
                var x=_points[i].X-point.X;var y=_points[i].Y-point.Y;
                var angle=Math.Atan2(y,x);if(angle<0)angle+=Math.PI;if(angle>=Math.PI)angle-=Math.PI;
                _angles[i]=angle;var radius=_radii[i]=double.Hypot(x,y);
                _unitX[i]=radius>0?x/radius:0;_unitY[i]=radius>0?y/radius:0;
            }
            Array.Sort(_order,_angularComparer);
            _nodes.Clear();Build(0,_points.Length);
        }
        private int Build(int start,int count)
        {
            var minAngle=_angles[_order[start]];var maxAngle=_angles[_order[start+count-1]];
            var radius=double.PositiveInfinity;
            var minimum=int.MaxValue;var maximum=-1;
            var at=_nodes.Count;_nodes.Add(default);var left=-1;var right=-1;
            if(count>8)
            {
                left=Build(start,count/2);right=Build(start+count/2,count-count/2);
                radius=Math.Min(_nodes[left].MinRadius,_nodes[right].MinRadius);
                minimum=Math.Min(_nodes[left].MinimumOrder,_nodes[right].MinimumOrder);
                maximum=Math.Max(_nodes[left].MaximumOrder,_nodes[right].MaximumOrder);
            }
            else for(var i=start;i<start+count;i++)
            {
                var id=_order[i];minimum=Math.Min(minimum,id);maximum=Math.Max(maximum,id);radius=Math.Min(radius,_radii[id]);
            }
            _nodes[at]=new(minAngle,maxAngle,radius,start,count,minimum,maximum,left,right);return at;
        }

        internal IReadOnlyList<SmartGuideLine> Near(Point point,double tolerance)
        {
            if(!double.IsFinite(tolerance)||tolerance<0)throw new ArgumentOutOfRangeException(nameof(tolerance));
            if(_last!=null&&point.X==_lastPoint.X&&point.Y==_lastPoint.Y&&tolerance==_lastTolerance)
            {InteractionPerformance.Count("PathGuides.Query.CacheHit");return _last;}
            using var timing=InteractionPerformance.Measure("PathGuides.Query");
            InteractionPerformance.Count("PathGuides.Query.References",_points.Length);
            IReadOnlyList<SmartGuideLine> result;
            if(_points.Length<=ExhaustiveReferenceCount)
            {
                _lastCandidates=null;
                result=PointAlignmentLinesFromUniquePoints(_points,point,tolerance);
                InteractionPerformance.Count("PathGuides.Query.PairsTested",(long)_points.Length*(_points.Length-1)/2);
            }
            else {EnsureAxes();result=_axes.Concat(CandidatesNear(point,tolerance).Select(c=>c.Line)).ToArray();}
            InteractionPerformance.Count("PathGuides.Query.ObliqueProduced",result.Count(l=>l.Axis==SmartGuideAxis.Oblique));
            _lastPoint=point;_lastTolerance=tolerance;return _last=result;
        }

        private List<Candidate> CandidatesNear(Point point,double tolerance)
        {
            if(_lastCandidates!=null&&point.X==_lastPoint.X&&point.Y==_lastPoint.Y&&tolerance==_lastTolerance)return _lastCandidates;
            using var timing=InteractionPerformance.Measure("PathGuides.Query.Search");
            InteractionPerformance.Count("PathGuides.Query.References",_points.Length);
            _last=null;_lastPoint=point;_lastTolerance=tolerance;return _lastCandidates=DenseNear(point,tolerance);
        }

        // Merge nearest-per-point queries as a stream. A global nearest guide
        // must be among the nearest K at one moving point; no M*N line arrays
        // or quadratic renderer scan over a growing feedback set are needed.
        internal IReadOnlyList<SmartGuideLine> NearMany(Point[] moving,double tolerance,bool bounded=false,bool includeAxes=true)
        {
            if(!double.IsFinite(tolerance)||tolerance<0)throw new ArgumentOutOfRangeException(nameof(tolerance));
            if(_lastMany!=null&&bounded==_lastManyBounded&&includeAxes==_lastManyAxes&&tolerance==_lastMovingTolerance&&_lastMoving!.Length==moving.Length&&
                !_lastMoving.Where((p,i)=>p.X!=moving[i].X||p.Y!=moving[i].Y).Any())
            {InteractionPerformance.Count("PathGuides.Query.FrameCacheHit");return _lastMany;}
            IReadOnlyList<SmartGuideLine> result;
            if(!bounded&&_points.Length<=ExhaustiveReferenceCount&&moving.Length<=ExhaustiveReferenceCount)
                result=moving.SelectMany(p=>Near(p,tolerance)).Distinct().Where(line=>includeAxes||line.Axis==SmartGuideAxis.Oblique).ToArray();
            else
            {
                PrepareDense();
                var best=new List<(Candidate Guide,int Moving,int Order)>(ObliqueFeedbackLimit);var order=0;
                int Compare((Candidate Guide,int Moving,int Order) a,(Candidate Guide,int Moving,int Order) b)
                {var c=a.Guide.Rank.CompareTo(b.Guide.Rank);return c!=0?c:a.Order.CompareTo(b.Order);}
                for(var m=0;m<moving.Length;m++)
                foreach(var guide in CandidatesNear(moving[m],tolerance))
                {
                    var item=(Guide:guide,Moving:m,Order:order++);var same=-1;
                    for(var k=0;k<best.Count;k++)if(best[k].Guide.Direction.X==guide.Direction.X&&
                        best[k].Guide.Direction.Y==guide.Direction.Y&&best[k].Guide.Offset==guide.Offset){same=k;break;}
                    if(same>=0)
                    {
                        if(guide.Rank<best[same].Guide.Rank)best[same]=(guide,best[same].Moving,best[same].Order);
                        continue;
                    }
                    if(best.Count<ObliqueFeedbackLimit)best.Add(item);
                    else
                    {
                        var worst=0;for(var k=1;k<best.Count;k++)if(Compare(best[k],best[worst])>0)worst=k;
                        if(Compare(item,best[worst])<0)best[worst]=item;
                    }
                }
                if(includeAxes)EnsureAxes();
                result=(includeAxes?_axes:Array.Empty<SmartGuideLine>()).Concat(best.OrderBy(c=>c.Order).Select(c=>c.Guide.Line)).ToArray();
            }
            _lastMoving=moving.ToArray();_lastMovingTolerance=tolerance;_lastManyBounded=bounded;_lastManyAxes=includeAxes;
            InteractionPerformance.Count("PathGuides.Feedback.ObliqueProduced",result.Count(l=>l.Axis==SmartGuideAxis.Oblique));
            return _lastMany=result;
        }

        private List<Candidate> DenseNear(Point point,double tolerance)
        {
            var best=new List<Candidate>(ObliqueFeedbackLimit);
            if(!_collinear&&_points.Length>1)PrepareAngular(point);
            // Match the renderer's existing sub-micropixel visual equality.
            var visualTie=tolerance*(1e-6/PathTolerancePixels);
            // Expand pruning bounds for cancellation at large document offsets;
            // the final acceptance tolerance and model coordinates stay exact.
            var slack=1e-12*(1+Math.Max(_coordinateMagnitude,Math.Max(Math.Abs(point.X),Math.Abs(point.Y))));
            long visits=0,pairs=0,matching=0;
            int Compare(Candidate a,Candidate b)
            {var c=a.Rank.CompareTo(b.Rank);if(c==0)c=a.First.CompareTo(b.First);return c!=0?c:a.Second.CompareTo(b.Second);}
            var worstIndex=0;var cutoff=tolerance;
            void UpdateWorst()
            {
                worstIndex=0;for(var j=1;j<best.Count;j++)if(Compare(best[j],best[worstIndex])>0)worstIndex=j;
                cutoff=best.Count<ObliqueFeedbackLimit?tolerance:Math.Min(tolerance,best[worstIndex].Rank+visualTie);
            }
            void Consider(int i,int j)
            {
                pairs++;var a=_points[i];var b=_points[j];var dx=b.X-a.X;var dy=b.Y-a.Y;
                if(dx==0||dy==0)return;
                var cross=(point.X-a.X)*dy-(point.Y-a.Y)*dx;
                var limit=cutoff+slack;var squaredCross=cross*cross;var squaredLimit=limit*limit*(dx*dx+dy*dy);
                if(double.IsFinite(squaredCross)&&double.IsFinite(squaredLimit)&&squaredCross>squaredLimit)return;
                var length=double.Hypot(dx,dy);
                if(Math.Abs(cross)>tolerance*length)return;
                var direction=new Point(dx/length,dy/length);if(direction.X<0)direction=new(-direction.X,-direction.Y);
                var line=new SmartGuideLine(SmartGuideAxis.Oblique,0,SmartGuideKind.Alignment){Anchor=a,Direction=direction};
                // The same final geometric tolerance used by feedback.
                var distance=line.DistanceTo(point);if(distance>tolerance)return;matching++;
                var item=new Candidate(i,j,Math.Max(0,distance-visualTie),line,direction,a.X*direction.Y-a.Y*direction.X);
                for(var k=0;k<best.Count;k++)
                    if(best[k].Direction.X==item.Direction.X&&best[k].Direction.Y==item.Direction.Y&&best[k].Offset==item.Offset)
                    {if(i<best[k].First||i==best[k].First&&j<best[k].Second){best[k]=item;UpdateWorst();}return;}
                if(best.Count<ObliqueFeedbackLimit){best.Add(item);UpdateWorst();}
                else if(Compare(item,best[worstIndex])<0){best[worstIndex]=item;UpdateWorst();}
            }
            void Visit(int i,int at,double bound)
            {
                var node=_nodes[at];if(node.MaximumOrder<=i)return;visits++;
                if(bound>cutoff+slack)return;
                if(best.Count==ObliqueFeedbackLimit)
                {
                    var worst=best[worstIndex];
                    if(worst.Rank==0&&(i>worst.First||i==worst.First&&node.MinimumOrder>worst.Second))return;
                }
                if(node.Left<0)
                {for(var k=node.Start;k<node.Start+node.Count;k++)if(_order[k]>i)Consider(i,_order[k]);return;}
                var l=MinimumLineDistance(i,_nodes[node.Left]);
                var r=MinimumLineDistance(i,_nodes[node.Right]);
                if(l<r||l==r&&_nodes[node.Left].MinimumOrder<_nodes[node.Right].MinimumOrder)
                {Visit(i,node.Left,l);Visit(i,node.Right,r);}else{Visit(i,node.Right,r);Visit(i,node.Left,l);}
            }
            if(_collinear)
            {
                if(_points.Length>1)Consider(0,1);
            }
            else
            {
            // Adjacent projective directions seed a tight global cutoff. The
            // conservative traversal still proves the complete nearest set.
            for(var k=0;k<_order.Length;k++)
            {var a=_order[k];var b=_order[(k+1)%_order.Length];Consider(Math.Min(a,b),Math.Max(a,b));}
            for(var i=0;i<_points.Length-1;i++)
            {
                if(best.Count==ObliqueFeedbackLimit&&best[worstIndex] is {Rank:0} worst&&i>worst.First)break;
                Visit(i,0,MinimumLineDistance(i,_nodes[0]));
            }
            }
            best.Sort((a,b)=>a.First!=b.First?a.First.CompareTo(b.First):a.Second.CompareTo(b.Second));
            InteractionPerformance.Count("PathGuides.Query.NodesVisited",visits);
            InteractionPerformance.Count("PathGuides.Query.PairsTested",pairs);
            InteractionPerformance.Count("PathGuides.Query.PairsWithinTolerance",matching);
            return best;
        }

        private const double PathTolerancePixels=8;
        // For rays r,s from the query, |P-Q| <= r+s. Therefore distance to
        // their line >= r*s/(r+s)*|sin(angle)|. Intervals are projective angles
        // modulo pi, so opposite rays stay adjacent across the circular seam.
        // No sampling radius/visit budget; overflow only broadens the search.
        private double MinimumLineDistance(int i,Node n)
        {
            var angle=_angles[i];var r=_radii[i];var s=n.MinRadius;
            if(r==0||s==0||angle>=n.MinAngle&&angle<=n.MaxAngle)return 0;
            var a=_order[n.Start];var b=_order[n.Start+n.Count-1];
            var sine=Math.Min(Math.Abs(_unitX[i]*_unitY[a]-_unitY[i]*_unitX[a]),
                Math.Abs(_unitX[i]*_unitY[b]-_unitY[i]*_unitX[b]));
            var radius=r<=s?r/(1+r/s):s/(1+s/r);
            var bound=radius*sine;
            return double.IsFinite(bound)?Math.Max(0,bound):0;
        }
    }
}
