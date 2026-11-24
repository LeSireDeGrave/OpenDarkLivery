// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record PathNodeDeletionConcern(int Index, int RemainingNodes, double WidthMm, double HeightMm, string Reason);

/// <summary>A prepared native node edit. An emptied object is removed by the
/// document command, never published as an empty Path or CompoundPath.</summary>
internal sealed record PathNodeDeletionPlan(PathNodeRemovalResult Result, bool DeletesObject, Action? Apply)
{
    internal const double LocalContourMaximumMm=1;
    internal PathNodeDeletionPlan? AfterConfirmation { get; init; }
    internal bool RequiresConfirmation=>AfterConfirmation!=null;
    internal IReadOnlyList<PathNodeDeletionConcern> Concerns { get; init; }=Array.Empty<PathNodeDeletionConcern>();
    internal IReadOnlyList<int> AutomaticallyRemovedContours { get; init; }=Array.Empty<int>();

    internal static PathNodeDeletionPlan Prepare(ITypedPathShape path, IEnumerable<Guid> selection)
    {
        try{return PrepareTolerant(path,selection.ToHashSet());}
        catch(Exception error) when(error is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {return new(new(false,PathNodeRemovalFailure.ReconstructionUnavailable){Detail=error.Message},false,null);}
    }

    private static PathNodeDeletionPlan PrepareTolerant(ITypedPathShape path, HashSet<Guid> ids)
    {
        var valid=path.Nodes.Select(n=>n.Id).ToHashSet();
        if(ids.Count==0||ids.Any(id=>!valid.Contains(id)))return new(new(false,PathNodeRemovalFailure.InvalidSelection),false,null);
        if(ids.Count==valid.Count||path.VisualStyle.StainedGlass!=null||path is not (PathShape or CompoundPathShape))return PrepareExact(path,ids);
        var contours=ContourGeometry.Contours(path).Cast<PathShape>().ToArray();
        var expanded=ids.ToHashSet();var removed=new HashSet<int>();var concerns=new List<PathNodeDeletionConcern>();
        var automatic=new List<int>();var needsConfirmation=false;
        var matrix=AffineGeometry.EffectiveTransform(path);
        DocumentAffine Placement(int index)=>ReferenceEquals(contours[index],path)?matrix:matrix*contours[index].DocumentTransform;
        PathNodeDeletionConcern Concern(int index,int remaining,string reason)
        {
            var bounds=AffineGeometry.PathBounds(contours[index],Placement(index));
            return new(index+1,remaining,bounds.Width,bounds.Height,reason);
        }
        for(var index=0;index<contours.Length;index++)
        {
            var contour=contours[index];var local=contour.Nodes.Where(n=>ids.Contains(n.Id)).Select(n=>n.Id).ToHashSet();
            if(local.Count==0)continue;
            if(local.Count==contour.Nodes.Count){removed.Add(index);continue;}
            var result=contour.PrepareNodeRemoval(local,out _,allowTwoNodeClosedCurve:true);
            if(result.Removed)continue;
            var remaining=contour.Nodes.Count-local.Count;
            var concern=Concern(index,remaining,result.Detail??(remaining<3
                ?"Il ne resterait plus assez de nœuds pour conserver ce contour."
                :"Les segments restants ne peuvent pas être raccordés sans déformer ce contour."));
            concerns.Add(concern);removed.Add(index);expanded.UnionWith(contour.Nodes.Select(n=>n.Id));
            var placement=Placement(index);
            var scale=Math.Sqrt(placement.A*placement.A+placement.B*placement.B+placement.C*placement.C+placement.D*placement.D);
            var paint=path.VisualStyle.Stroke;
            var stroke=paint.IsEnabled?paint.Width*scale*(paint.LineJoin==StrokeJoin.Miter?Math.Max(1,paint.MiterLimit):Math.Sqrt(2)):0;
            var localLoss=remaining<=2 && concern.WidthMm+stroke<LocalContourMaximumMm && concern.HeightMm+stroke<LocalContourMaximumMm &&
                contour.Segments.All(s=>s is PathLineSegment) && contour.Nodes.All(n=>n.CornerRadius==0) &&
                !path.VisualStyle.Shadow.Enabled && path.VisualStyle.FillGradient==null &&
                (!paint.IsEnabled||paint.StartMarker==StrokeMarker.None&&paint.EndMarker==StrokeMarker.None);
            if(localLoss)automatic.Add(index+1);else needsConfirmation=true;
        }
        if(path is CompoundPathShape compound)
        {
            while(UnselectedNestedContour(compound,removed) is {} nested)
            {
                concerns.Add(Concern(nested,contours[nested].Nodes.Count,"Sous-chemin non sélectionné, imbriqué dans une frontière qui disparaîtrait."));
                removed.Add(nested);expanded.UnionWith(contours[nested].Nodes.Select(n=>n.Id));needsConfirmation=true;
            }
        }
        var prepared=PrepareExact(path,expanded) with {AutomaticallyRemovedContours=automatic.ToArray()};
        if(!prepared.Result.Removed||!needsConfirmation)return prepared;
        return new(new(false,PathNodeRemovalFailure.InvalidSelection){ContourIndex=concerns[0].Index,
            Detail="Le retrait de parties non sélectionnées nécessite votre accord."},false,null)
            {AfterConfirmation=prepared,Concerns=concerns.OrderBy(c=>c.Index).ToArray()};
    }

    private static PathNodeDeletionPlan PrepareExact(ITypedPathShape path, IEnumerable<Guid> selection)
    {
        var ids=selection.ToHashSet(); var valid=path.Nodes.Select(n=>n.Id).ToHashSet();
        if(ids.Count==0||ids.Any(id=>!valid.Contains(id)))return new(new(false,PathNodeRemovalFailure.InvalidSelection),false,null);
        if(ids.Count==valid.Count)return new(new(true,PathNodeRemovalFailure.None),true,null);
        Action? apply; PathNodeRemovalResult result;
        try
        {
            if(path is CompoundPathShape compound)result=compound.PrepareNodeRemoval(ids,out apply,allowTwoNodeClosedCurve:true);
            else if(path is PathShape native)result=native.PrepareNodeRemoval(ids,out apply,allowTwoNodeClosedCurve:true);
            else return new(new(false,PathNodeRemovalFailure.InvalidSelection),false,null);
        }
        catch(Exception error) when(error is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {return new(new(false,PathNodeRemovalFailure.ReconstructionUnavailable){Detail=error.Message},false,null);}
        return new(result,false,apply);
    }

    // Removing an enclosing boundary must not silently turn an unselected hole
    // (or nested island) into its opposite. No implicit cascading deletion.
    internal static int? UnselectedNestedContour(CompoundPathShape path, IReadOnlySet<int> removed)
    {
        if(!path.VisualStyle.FillEnabled||removed.Count==0)return null;
        var contours=path.Contours;
        var bounds=contours.Select(c=>AffineGeometry.PathBounds(c,c.DocumentTransform)).ToArray();
        var paths=new Dictionary<int,SKPath>();
        SKPath Native(int i)
        {
            if(!paths.TryGetValue(i,out var native))paths[i]=native=BooleanGeometry.BuildPath(new[]{contours[i]},default);
            return native;
        }
        try
        {
            foreach(var i in removed)
            {
                if(!contours[i].IsClosed)continue;
                for(var j=0;j<contours.Count;j++)
                {
                    if(removed.Contains(j)||!contours[j].IsClosed)continue;
                    var a=bounds[i];var b=bounds[j];
                    if(a.MinX>b.MinX||a.MinY>b.MinY||a.MaxX<b.MaxX||a.MaxY<b.MaxY)continue;
                    if(PathCutTopology.Contains(Native(i),Native(j))&&!PathCutTopology.Contains(Native(j),Native(i)))return j;
                }
            }
            return null;
        }
        finally{foreach(var native in paths.Values)native.Dispose();}
    }
}
