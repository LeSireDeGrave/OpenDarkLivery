// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record PathSeparateDecoration(IShape Original,IShape Copy,ShapeBounds Bounds,int Index,bool Eligible);
internal sealed record PathSeparateGroupingScene(IReadOnlyList<IShape> Before,IReadOnlyList<IShapeStateSnapshot> States,
    IReadOnlyList<ShapeBounds> Bounds,IReadOnlyList<PathSeparateDecoration> Decorations,DateTime Modified,bool OtherContainers);
internal sealed record PathSeparateGroup(GroupShape Group,IReadOnlyList<IShape> Children,int Anchor);
internal sealed record PathSeparateGroupingPlan(PathSeparateGroupingScene Scene,IReadOnlyList<PathSeparateGroup> Groups);

/// <summary>Ordinary groups around separated paths and whole sibling objects.
/// Classification uses detached geometry; original objects acquire parents only
/// in the single UI history transaction. No changes to grouping or rendering engines.</summary>
internal static class PathSeparateHereGrouping
{
    private const string Ambiguous="Certains objets traversent une frontière ou leur appartenance est ambiguë. Ils ont été conservés sans rattachement.";
    internal static PathSeparateGroupingScene Capture(PathSplitRequest request)
    {
        var source=request.Sources.Single();var at=source.Location;
        if(at.Ancestors.Count+1>IGroupShape.MaxNestingDepth)
            throw new PathSplitRefusal("HereGroupingLocked","La profondeur maximale des groupes serait dépassée. Aucun changement n’a été appliqué.");
        var before=(at.ParentGroup?.Children??at.Layer.Shapes).ToArray();
        var beforeBounds=before.Select(GroupingBounds).ToArray();
        var bounds=source.Original.GetWorldBounds();var decorations=new List<PathSeparateDecoration>();
        foreach(var (shape,index) in before.Select((s,i)=>(s,i)))
        {
            if(shape==source.Original)continue;
            var box=beforeBounds[index];if(!Overlap(bounds,box))continue;
            var copy=shape.Clone();copy.DocumentTransform=AffineGeometry.EffectiveTransform(shape);
            var eligible=GroupHierarchy.Depth(shape)+at.Ancestors.Count+1<=IGroupShape.MaxNestingDepth&&
                GroupHierarchy.Leaves(shape).Append(shape).All(s=>ShapeEditPolicy.CanEdit(request.Document,s,ShapeEditingLocks.All));
            decorations.Add(new(shape,copy,box,index,eligible));
        }
        // GroupingService requires siblings. Other containers/layers are never
        // flattened or moved across their ordering and editing boundaries.
        bool Other(IEnumerable<IShape> items)
        {
            foreach(var item in items)
            {
                if(item==source.Original||before.Contains(item))continue;
                if(item is IGroupShape group&&GroupHierarchy.Contains(group,source.Original))
                {if(Other(group.Children))return true;}
                else if(Overlap(bounds,item.GetWorldBounds()))return true;
            }
            return false;
        }
        return new(before,ShapeStateCapture.CaptureMany(before),beforeBounds,decorations,request.Document.Modified,
            request.Document.Layers.Any(layer=>Other(layer.Shapes)));
    }

    internal static PathSplitPlan Calculate(PathSplitPlan split,PathSeparateGroupingScene scene,CancellationToken token=default)
    {
        var source=split.Request.Sources.Single();var paths=split.Pieces.ToArray();
        var points=paths.Cast<ITypedPathShape>().SelectMany(ContourGeometry.Contours).SelectMany(p=>p.Nodes).Select(n=>n.Position).ToArray();
        var origin=new Point((points.Min(p=>p.X)+points.Max(p=>p.X))/2,(points.Min(p=>p.Y)+points.Max(p=>p.Y))/2);
        var inverse=source.NativeToWorld.Inverse();var diagnostics=split.Diagnostics.ToList();
        var owners=new Dictionary<PathSeparateDecoration,int>();
        var regions=new List<SKPath>();
        try
        {
            foreach(var piece in paths)
            {
                token.ThrowIfCancellationRequested();var path=(ITypedPathShape)piece;
                var area=BooleanGeometry.BuildPath(ContourGeometry.Contours(path),origin);
                area.FillType=ShapeAreaGeometry.IsEvenOdd(piece)?SKPathFillType.EvenOdd:SKPathFillType.Winding;
                // Classify against the actual piece. Subtracting a stroked safety
                // band can corrupt a curved region in PathOp, well away from its
                // boundary. Candidate geometry/stroke still has to be wholly inside;
                // zero or multiple owners are refused without shrinking the region.
                regions.Add(area);
            }
            foreach(var decoration in scene.Decorations)
            {
                token.ThrowIfCancellationRequested();
                if(!decoration.Eligible){diagnostics.Add(new("HereGroupingLocked","Des objets verrouillés ou trop imbriqués ont été conservés sans rattachement."));continue;}
                var matches=new List<int>();
                try
                {
                    for(var i=0;i<regions.Count;i++)
                        if(Contains(regions[i],decoration.Copy,inverse,origin,token))matches.Add(i);
                }
                catch(Exception e) when(e is ArgumentException or InvalidOperationException or NotSupportedException or BooleanGeometryException or ContourToolException)
                {diagnostics.Add(new("HereGroupingAmbiguous",Ambiguous));continue;}
                if(matches.Count==1)owners.Add(decoration,matches[0]);
                else diagnostics.Add(new("HereGroupingAmbiguous",Ambiguous));
            }
        }
        finally{foreach(var region in regions)region.Dispose();}

        // Each group is inserted at its earliest member. Only members moved past
        // a non-member can change painter order; bounds alone do not prove that
        // their actual paint overlaps. Children retain their original relative Z.
        var pieceCopies=paths.Select(p=>{var copy=p.Clone();copy.DocumentTransform=source.NativeToWorld;return copy;}).ToArray();
        var pieceBounds=pieceCopies.Select(p=>p.GetWorldBounds()).ToArray();
        var copies=scene.Decorations.ToDictionary(d=>d.Index,d=>d.Copy);
        var allBounds=scene.Bounds;
        bool changed;
        do
        {
            changed=false;
            foreach(var (decoration,owner) in owners.ToArray())
            {
                token.ThrowIfCancellationRequested();
                var sourceIndex=source.Location.Index;
                var anchor=Math.Min(sourceIndex,owners.Where(o=>o.Value==owner).Min(o=>o.Key.Index));
                bool Blocks(int index,IShape moving,ShapeBounds bounds)=>index!=sourceIndex&&
                    !owners.Any(o=>o.Key.Index==index&&o.Value==owner)&&Overlap(allBounds[index],bounds)&&
                    (!copies.TryGetValue(index,out var other)||MayOverlapPaint(moving,other,inverse,origin,token));
                var movesContour=decoration.Index<sourceIndex&&
                    Enumerable.Range(decoration.Index+1,sourceIndex-decoration.Index-1)
                        .Any(index=>Blocks(index,pieceCopies[owner],pieceBounds[owner]));
                var movesDecoration=Enumerable.Range(anchor+1,Math.Max(0,decoration.Index-anchor-1))
                    .Any(index=>Blocks(index,decoration.Copy,decoration.Bounds));
                if(movesContour||movesDecoration)
                {owners.Remove(decoration);changed=true;diagnostics.Add(new("HereGroupingZ","Certains objets restent indépendants pour préserver leur ordre d’affichage."));}
            }
        }while(changed);
        if(scene.OtherContainers)diagnostics.Add(new("HereGroupingScope","Les objets d’un autre groupe ou calque restent dans leur conteneur d’origine."));
        var groups=paths.Select((path,i)=>
        {
            var members=owners.Where(o=>o.Value==i).Select(o=>(Shape:o.Key.Original,Index:o.Key.Index))
                .Append((Shape:path,Index:source.Location.Index)).OrderBy(x=>x.Index).ToArray();
            return new PathSeparateGroup(new GroupShape(Array.Empty<IShape>()),members.Select(x=>x.Shape).ToArray(),members.Min(x=>x.Index));
        }).ToArray();
        return split with{Grouping=new(scene,groups),Diagnostics=diagnostics.Distinct().ToArray()};
    }

    private static bool Contains(SKPath region,IShape candidate,DocumentAffine inverse,Point origin,CancellationToken token)
    {
        if(candidate is IGroupShape group)
            return group.Children.Count>0&&group.Children.All(child=>Contains(region,child,inverse,origin,token));
        token.ThrowIfCancellationRequested();
        if(candidate.VisualStyle.Shadow.Enabled||candidate.VisualStyle.Stroke.StartMarker!=StrokeMarker.None||
            candidate.VisualStyle.Stroke.EndMarker!=StrokeMarker.None)return false;
        if(candidate is not ITypedPathShape&&DetachedPath(candidate) is {} projection)
            return Contains(region,projection,inverse,origin,token);
        // A full bounds certificate handles text, images and primitives without
        // conversion. Groups are checked by their children, not their empty gaps.
        var b=candidate.GetWorldBounds();
        using var box=new SKPath();
        var corners=new[]{new Point(b.MinX,b.MinY),new Point(b.MaxX,b.MinY),new Point(b.MaxX,b.MaxY),new Point(b.MinX,b.MaxY)};
        SKPoint P(Point p)
        {p=inverse.Apply(p);var x=p.X-origin.X;var y=p.Y-origin.Y;
            if(!double.IsFinite(x+y)||Math.Abs(x)>4096||Math.Abs(y)>4096)throw new ArgumentException("Plage de précision du rattachement dépassée.");
            return new((float)x,(float)y);}
        box.MoveTo(P(corners[0]));foreach(var corner in corners.Skip(1))box.LineTo(P(corner));box.Close();
        if(!box.IsEmpty&&Inside(box,region))return true;
        // Actual path geometry resolves concave bounds and open Béziers. Stroke
        // is included; markers/effects and unsupported geometry stay conservative.
        if(candidate is not ITypedPathShape path||candidate.VisualStyle.StainedGlass!=null||candidate.VisualStyle.Shadow.Enabled||
            path.Stroke.StartMarker!=StrokeMarker.None||path.Stroke.EndMarker!=StrokeMarker.None)return false;
        var contours=ContourGeometry.Contours(path).ToArray();
        if(path is CompoundPathShape compound&&(compound.FillRule==PathFillRule.Legacy||compound.Contours.Any(c=>!c.DocumentTransform.IsIdentity)))return false;
        var offset=new Point(contours.SelectMany(c=>c.Nodes).Min(n=>n.Position.X),contours.SelectMany(c=>c.Nodes).Min(n=>n.Position.Y));
        var matrix=DocumentAffine.Translation(-origin.X,-origin.Y)*inverse*AffineGeometry.EffectiveTransform(candidate)*DocumentAffine.Translation(offset.X,offset.Y);
        if(contours.SelectMany(c=>c.Nodes.Select(n=>n.Position).Concat(c.Segments.OfType<PathCubicBezierSegment>().SelectMany(s=>new[]{s.Control1,s.Control2})))
            .Any(p=>Math.Max(Math.Abs(p.X-offset.X),Math.Abs(p.Y-offset.Y))*matrix.MaxScale>4096))return false;
        using var center=new SKPath();
        foreach(var contour in contours)
        {
            var copy=(ITypedPathShape)ContourGeometry.PathCopy(contour);
            ReflectionGeometry.TransformPath(copy,p=>new(p.X-offset.X,p.Y-offset.Y));
            using var line=PathStrokeGeometry.Centerline(copy);center.AddPath(line);
        }
        center.FillType=ShapeAreaGeometry.IsEvenOdd(candidate)?SKPathFillType.EvenOdd:SKPathFillType.Winding;
        var transform=new SKMatrix{ScaleX=(float)matrix.A,SkewX=(float)matrix.C,TransX=(float)matrix.E,
            SkewY=(float)matrix.B,ScaleY=(float)matrix.D,TransY=(float)matrix.F,Persp2=1};
        if(path.IsClosed)
        {using var area=new SKPath(center);area.Transform(transform);if(!Inside(area,region))return false;
            if(!path.Stroke.IsEnabled)return true;}
        using var stroke=new SKPath();using var paint=new SKPaint{Style=SKPaintStyle.Stroke,
            StrokeWidth=(float)(path.Stroke.IsEnabled?path.Stroke.Width:.004),
            StrokeCap=(SKStrokeCap)(int)path.Stroke.Cap,StrokeJoin=(SKStrokeJoin)(int)path.Stroke.LineJoin,StrokeMiter=(float)path.Stroke.MiterLimit};
        if(!paint.GetFillPath(center,stroke))return false;stroke.Transform(transform);return Inside(stroke,region);
    }
    private static bool Inside(SKPath area,SKPath region)
    {using var outside=new SKPath();return !area.IsEmpty&&area.TightBounds.Width>0&&area.TightBounds.Height>0&&area.Op(region,SKPathOp.Difference,outside)&&outside.IsEmpty;}
    private static bool Overlap(ShapeBounds a,ShapeBounds b)=>a.MinX<=b.MaxX&&a.MaxX>=b.MinX&&a.MinY<=b.MaxY&&a.MaxY>=b.MinY;

    private static bool MayOverlapPaint(IShape a,IShape b,DocumentAffine inverse,Point origin,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(a is IGroupShape ga)return ga.Children.Any(child=>MayOverlapPaint(child,b,inverse,origin,token));
        if(b is IGroupShape gb)return gb.Children.Any(child=>MayOverlapPaint(a,child,inverse,origin,token));
        if(!Overlap(GroupingBounds(a),GroupingBounds(b)))return false;
        List<SKPath>? left=null,right=null;
        try
        {
            left=PaintPaths(a,inverse,origin);right=PaintPaths(b,inverse,origin);
            if(left==null||right==null)return true; // Unsupported paint cannot certify a safe reorder.
            foreach(var x in left)foreach(var y in right)
            {
                token.ThrowIfCancellationRequested();using var intersection=new SKPath();
                if(!x.Op(y,SKPathOp.Intersect,intersection)||!intersection.IsEmpty)return true;
            }
            return false;
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or NotSupportedException or BooleanGeometryException or ContourToolException)
        {return true;}
        finally
        {if(left!=null)foreach(var p in left)p.Dispose();if(right!=null)foreach(var p in right)p.Dispose();}
    }

    // Detached painted areas for the Z proof only. No union, flattening, mutation
    // or conversion of the original children. An unpainted gap is not an overlap.
    private static List<SKPath>? PaintPaths(IShape shape,DocumentAffine inverse,Point origin)
    {
        var path=DetachedPath(shape);
        if(path==null||shape.VisualStyle.StainedGlass!=null||shape.VisualStyle.Shadow.Enabled||
            path.Stroke.StartMarker!=StrokeMarker.None||path.Stroke.EndMarker!=StrokeMarker.None)return null;
        if(path is CompoundPathShape compound&&(compound.FillRule==PathFillRule.Legacy||compound.Contours.Any(c=>!c.DocumentTransform.IsIdentity)))return null;
        var contours=ContourGeometry.Contours(path).ToArray();
        var offset=new Point(contours.SelectMany(c=>c.Nodes).Min(n=>n.Position.X),contours.SelectMany(c=>c.Nodes).Min(n=>n.Position.Y));
        var matrix=DocumentAffine.Translation(-origin.X,-origin.Y)*inverse*AffineGeometry.EffectiveTransform(shape)*DocumentAffine.Translation(offset.X,offset.Y);
        if(contours.SelectMany(c=>c.Nodes.Select(n=>n.Position).Concat(c.Segments.OfType<PathCubicBezierSegment>().SelectMany(s=>new[]{s.Control1,s.Control2})))
            .Any(p=>Math.Max(Math.Abs(p.X-offset.X),Math.Abs(p.Y-offset.Y))*matrix.MaxScale>4096))return null;
        using var center=new SKPath();
        foreach(var contour in contours)
        {
            var copy=(ITypedPathShape)ContourGeometry.PathCopy(contour);
            ReflectionGeometry.TransformPath(copy,p=>new(p.X-offset.X,p.Y-offset.Y));
            using var line=PathStrokeGeometry.Centerline(copy);center.AddPath(line);
        }
        center.FillType=ShapeAreaGeometry.IsEvenOdd(shape)?SKPathFillType.EvenOdd:SKPathFillType.Winding;
        var transform=new SKMatrix{ScaleX=(float)matrix.A,SkewX=(float)matrix.C,TransX=(float)matrix.E,
            SkewY=(float)matrix.B,ScaleY=(float)matrix.D,TransY=(float)matrix.F,Persp2=1};
        var result=new List<SKPath>();
        try
        {
            if(shape.VisualStyle.FillEnabled){var area=new SKPath(center);result.Add(area);area.Transform(transform);}
            if(path.Stroke.IsEnabled)
            {
                if(path.Stroke.Width<=0){foreach(var p in result)p.Dispose();return null;}
                var stroke=new SKPath();result.Add(stroke);
                using var paint=new SKPaint{Style=SKPaintStyle.Stroke,StrokeWidth=(float)path.Stroke.Width,
                    StrokeCap=(SKStrokeCap)(int)path.Stroke.Cap,StrokeJoin=(SKStrokeJoin)(int)path.Stroke.LineJoin,StrokeMiter=(float)path.Stroke.MiterLimit};
                var pattern=path.Stroke.EffectiveDashPattern;
                using var dash=pattern.Count==0?null:SKPathEffect.CreateDash(
                    (pattern.Count%2==0?pattern:pattern.Concat(pattern)).Select(v=>(float)v).ToArray(),(float)path.Stroke.DashOffset);
                paint.PathEffect=dash;
                if(!paint.GetFillPath(center,stroke)){foreach(var p in result)p.Dispose();return null;}
                stroke.Transform(transform);
            }
            return result;
        }
        catch{foreach(var p in result)p.Dispose();throw;}
    }

    private static ITypedPathShape? DetachedPath(IShape shape)
    {
        if(shape is ITypedPathShape path)return path;
        if(shape is VectorMasterShape||!ShapeToPathConverter.CanConvert(shape))return null;
        // Primitive documentary bounds omit stroke. Certify a detached projection
        // with the existing converter, preserving the original primitive identity.
        var projection=ShapeToPathConverter.Convert(shape,Math.PI/8);
        ContourGeometry.CopyStyle(shape,projection);
        projection.DocumentTransform=AffineGeometry.EffectiveTransform(shape);
        return projection;
    }

    private static ShapeBounds GroupingBounds(IShape shape)
    {
        if(shape is IGroupShape group&&group.Children.Count>0)
        {
            var bounds=group.Children.Select(GroupingBounds).ToArray();
            return new(bounds.Min(b=>b.MinX),bounds.Min(b=>b.MinY),bounds.Max(b=>b.MaxX),bounds.Max(b=>b.MaxY));
        }
        return shape is not ITypedPathShape&&DetachedPath(shape) is {} path?path.GetWorldBounds():shape.GetWorldBounds();
    }

    internal static IReadOnlyList<IShape> Apply(PathSplitPlan plan,Action<IReadOnlyList<IShape>> select)
    {
        var grouping=plan.Grouping!;var scene=grouping.Scene;var request=plan.Request;var at=request.Sources.Single().Location;
        IReadOnlyList<IShape> Current()=>(at.ParentGroup?.Children??at.Layer.Shapes).ToArray();
        if(request.Document.Modified!=scene.Modified||!Current().SequenceEqual(scene.Before)||
            !ShapeStateCapture.Equivalent(scene.States,ShapeStateCapture.CaptureMany(scene.Before)))
            throw new InvalidOperationException("Le document ou ses décorations ont changé ; relancez la commande.");
        var roots=grouping.Groups.Select(g=>(IShape)g.Group).ToArray();
        var originals=grouping.Groups.SelectMany(g=>g.Children).Where(scene.Before.Contains)
            .Append(request.Sources.Single().Original).Distinct().OrderBy(s=>scene.Before.ToList().IndexOf(s)).ToArray();
        var after=new List<IShape>();
        for(var i=0;i<scene.Before.Count;i++)
        {
            after.AddRange(grouping.Groups.Where(g=>g.Anchor==i).Select(g=>(IShape)g.Group));
            if(!originals.Contains(scene.Before[i]))after.Add(scene.Before[i]);
        }
        void Remove(IShape item)
        {var index=Current().ToList().IndexOf(item);if(at.ParentGroup==null)at.Layer.Shapes.RemoveAt(index);else at.ParentGroup.RemoveChild(item);}
        var action=new UndoableAction(PathSplitEditing.Label(PathSplitOperation.Here),()=>
        {
            foreach(var root in roots)Remove(root);
            foreach(var g in grouping.Groups)foreach(var child in g.Children)g.Group.RemoveChild(child);
            foreach(var original in originals)at.Insert(scene.Before.ToList().IndexOf(original),original);
            select(request.Selection);request.Document.NotifyModified();
        },()=>
        {
            foreach(var original in originals.Reverse())Remove(original);
            foreach(var g in grouping.Groups)foreach(var child in g.Children)g.Group.AddChild(child);
            foreach(var root in roots.OrderBy(s=>after.IndexOf(s)))at.Insert(after.IndexOf(root),root);
            select(roots);request.Document.NotifyModified();
        });
        request.Document.History.Push(new GroupHistory(action));return roots;
    }
    private sealed class GroupHistory(UndoableAction action):ICommand
    {public string Name=>action.Name;public string HistoryLabelKey=>PathSplitEditing.ResourceKey(PathSplitOperation.Here);
        public void Execute()=>action.Execute();public void Undo()=>action.Undo();}
}
