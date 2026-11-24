// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

internal enum PathSplitOperation { Only, Close, All, SeparateClosed, Here }
internal sealed class PathSplitRefusal(string code,string message):InvalidOperationException(message)
{ internal string Code { get; }=code; }
internal sealed record PathSplitContour(Guid Id,IReadOnlyList<Guid> Segments,bool Closed);
internal sealed record PathSplitSource(IShape Original,IShape Paint,DocumentNodeLocation Location,
    DocumentAffine NativeToWorld,DocumentAffine Transform,IReadOnlyList<PathSplitContour> Contours);
internal sealed record PathSplitRequest(IDocument Document,PathSplitOperation Operation,IReadOnlyList<IShape> Selection,
    IReadOnlyList<IShapeStateSnapshot> Before,IReadOnlyList<PathSplitSource> Sources,PathSplitInput Input);
internal sealed record PathSplitReplacement(PathSplitSource Source,IReadOnlyList<IShape> Pieces);
internal sealed record PathSplitPlan(PathSplitRequest Request,IReadOnlyList<PathSplitReplacement> Replacements,
    IReadOnlyList<PathSplitDiagnostic> Diagnostics)
{
    internal PathSeparateGroupingPlan? Grouping { get; init; }
    internal IReadOnlyList<IShape> Pieces => Replacements.SelectMany(r=>r.Pieces).ToArray();
}

/// <summary>Product materialization and one history operation around the qualified
/// CORE. Capture on the UI thread, calculate from detached data, publish on UI.</summary>
internal static class PathSplitEditing
{
    internal static string CommandId(PathSplitOperation operation)=>operation switch
    { PathSplitOperation.Only=>"path.split",PathSplitOperation.Close=>"path.separateIntersections",PathSplitOperation.All=>"path.splitAll",PathSplitOperation.Here=>"path.separateHere",_=>"path.separateForms" };
    internal static string ResourceKey(PathSplitOperation operation)=>"PathSplit."+operation;
    internal static string Label(PathSplitOperation operation)=>operation switch
    { PathSplitOperation.Only=>"Scinder seulement",PathSplitOperation.Close=>"Séparer aux intersections",PathSplitOperation.All=>"Scinder toutes les intersections",PathSplitOperation.Here=>"Séparer ici",_=>"Séparer les formes" };
    internal const string FilledMessage="Cette forme est remplie. Utilisez « Scinder + fermer » pour préserver correctement son apparence.";
    internal static bool VisibleFill(ShapeVisualStyle style)=>style.FillEnabled&&style.Opacity>0&&
        (style.FillGradient is {} gradient?gradient.Stops.Any(s=>s.Color.A>0):style.FillColor.A>0);

    internal static string? UnavailableReason(IDocument document,IReadOnlyList<IShape> selection,PathSplitOperation operation)
    {
        if(selection.Count==0||selection.Distinct().Count()!=selection.Count)return "Sélectionnez des chemins éditables.";
        foreach(var source in selection)
        {
            if(source is not ITypedPathShape path)return "Convertissez les objets sélectionnés en chemins avant cette opération.";
            if(path.Nodes.Any(n=>n.CornerRadius>0)||source is CompoundPathShape compound&&compound.Contours.Any(c=>!c.DocumentTransform.IsIdentity))
                return "Les chemins doivent contenir des lignes/cubiques canoniques, sans raccord arrondi implicite.";
            try { ContourGeometry.ValidateSource(document,source); }
            catch(ContourToolException e){return e.Message;}
        }
        if((operation is PathSplitOperation.Only or PathSplitOperation.All)&&selection.All(s=>VisibleFill(s.VisualStyle)))return FilledMessage;
        if(operation==PathSplitOperation.Only&&selection.All(s=>!InternalGeometry((ITypedPathShape)s)))return "Aucune auto-intersection possible dans ces chemins.";
        if(operation==PathSplitOperation.All&&selection.Count==1&&!InternalGeometry((ITypedPathShape)selection[0]))return "Sélectionnez plusieurs chemins ou un chemin auto-intersectant.";
        if(operation==PathSplitOperation.SeparateClosed&&selection.All(s=>s is not CompoundPathShape { IsClosed:true,Contours.Count:>1 }))
            return "Sélectionnez un chemin composé de plusieurs sous-contours fermés.";
        return null;
    }
    internal static bool CanApply(IDocument document,IReadOnlyList<IShape> selection,PathSplitOperation operation)=>UnavailableReason(document,selection,operation)==null;
    private static bool InternalGeometry(ITypedPathShape path)=>path.Segments.Count>=3||path.Segments.Any(s=>s is PathCubicBezierSegment)||
        path is CompoundPathShape {Contours.Count:>1};

    internal static PathSplitRequest Capture(IDocument document,IReadOnlyList<IShape> selection,PathSplitOperation operation,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(UnavailableReason(document,selection,operation) is {} reason)throw new InvalidOperationException(reason);
        // Document order, rather than pointer/selection order, owns insertion order.
        var order=document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Select((s,i)=>(s,i)).ToDictionary(x=>x.s,x=>x.i);
        var sources=new List<PathSplitSource>();
        foreach(var source in selection.OrderBy(s=>order[s]))
        {
            token.ThrowIfCancellationRequested();var path=(ITypedPathShape)source;var paint=source.Clone();
            ContourGeometry.CopyStyle(source,paint);paint.VisualStyle.Shadow=source.VisualStyle.Shadow;
            sources.Add(new(source,paint,DocumentHierarchyLocator.Find(document,source)!,AffineGeometry.EffectiveTransform(source),source.DocumentTransform,
                Array.AsReadOnly(ContourGeometry.Contours(path).Select(c=>new PathSplitContour(c.Id,Array.AsReadOnly(c.Segments.Select(s=>s.Id).ToArray()),c.IsClosed)).ToArray())));
        }
        return new(document,operation,Array.AsReadOnly(selection.ToArray()),ShapeStateCapture.CaptureMany(selection),
            Array.AsReadOnly(sources.ToArray()),PathSplitCore.Prepare(sources.Select(s=>s.Original),token:token));
    }

    internal static PathSplitPlan Calculate(PathSplitRequest request,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();var diagnostics=new List<PathSplitDiagnostic>();var replacements=new List<PathSplitReplacement>();
        var batches=request.Operation==PathSplitOperation.Only
            ?request.Sources.Select(s=>new[]{s}).ToArray():new[]{request.Sources.ToArray()};
        foreach(var batch in batches)
        {
            var ids=batch.Select(s=>s.Original.Id).ToHashSet();
            var input=new PathSplitInput(request.Input.Segments.Where(s=>ids.Contains(s.SourceId)),request.Input.Budgets);
            var all=PathSplitCore.CollectIntersections(input,token);
            if(all.Intersections.Any(h=>h.Kind==PathIntersectionKind.Overlap))
                throw new PathSplitRefusal("Overlap","Chevauchement non résolu : aucune source de la sélection n'a été remplacée.");
            if(all.Diagnostics.Any(d=>d.Code=="IntersectionAmbiguous"))
                throw new PathSplitRefusal("IntersectionAmbiguous","Une intersection reste ambiguë : aucune source de la sélection n'a été remplacée.");
            foreach(var component in Components(batch,all.Intersections))
            {
                token.ThrowIfCancellationRequested();var componentIds=component.Select(s=>s.Original.Id).ToHashSet();
                var local=new PathSplitInput(input.Segments.Where(s=>componentIds.Contains(s.SourceId)),input.Budgets);
                var hits=all.Intersections.Where(h=>componentIds.Contains(h.A.SourceId)&&componentIds.Contains(h.B.SourceId)).ToArray();
                if(request.Operation is PathSplitOperation.Only or PathSplitOperation.All)
                {
                    if(component.Any(s=>VisibleFill(s.Paint.VisualStyle)))
                    {diagnostics.Add(new("Filled",FilledMessage));continue;}
                    var useful=hits.Where(h=>UsefulOpenContact(h)&&!ExistingOpenEnds(h,component)).ToArray();
                    if(useful.Length==0)continue;
                    var set=new PathIntersectionSet(local,useful,Array.Empty<PathSplitDiagnostic>(),all.CandidateCount);
                    var pieces=PathSplitCore.SplitAtIntersections(local,set,token);
                    foreach(var source in component)
                    {
                        var paths=OpenPieces(source,pieces,useful,token);
                        if(paths.Count>0)replacements.Add(new(source,paths));
                    }
                    continue;
                }
                if(request.Operation==PathSplitOperation.SeparateClosed&&
                    (component.Length!=1||component[0].Paint is not CompoundPathShape {IsClosed:true}||hits.Any(UsefulOpenContact)))
                {diagnostics.Add(new("SeparateIntersecting","Ces formes se croisent. Utilisez « Séparer aux intersections »."));continue;}
                var closedSet=new PathIntersectionSet(local,hits,Array.Empty<PathSplitDiagnostic>(),all.CandidateCount);
                var topology=PathSplitCore.BuildTopology(PathSplitCore.SplitAtIntersections(local,closedSet,token),token);
                var cycles=PathSplitCore.ExtractClosedCycles(topology,token);
                var chains=ResidualChains(PathSplitCore.ExtractOpenChains(topology,token),cycles);
                if(cycles.Count==0)
                {
                    if(request.Operation==PathSplitOperation.Close)
                    {
                        if(component.Any(s=>VisibleFill(s.Paint.VisualStyle)))
                        {diagnostics.Add(new("Filled",FilledMessage));continue;}
                        var useful=hits.Where(h=>UsefulOpenContact(h)&&!ExistingOpenEnds(h,component)).ToArray();
                        var openSet=new PathIntersectionSet(local,useful,Array.Empty<PathSplitDiagnostic>(),all.CandidateCount);
                        var openPieces=PathSplitCore.SplitAtIntersections(local,openSet,token);
                        foreach(var source in component)
                        {
                            var paths=OpenPieces(source,openPieces,useful,token);
                            if(paths.Count>0)replacements.Add(new(source,paths));
                        }
                        if(useful.Length>0)continue;
                    }
                    diagnostics.Add(new("NoCycles","Aucun cycle fermé démontré ; aucune fermeture ajoutée."));continue;
                }
                if(cycles.Any(c=>c.StyleConflict)||chains.Any(c=>c.StyleConflict)||
                    component.Length>1&&local.Segments.Select(s=>s.FillRule).Distinct().Count()>1||
                    component.Select(s=>(s.Location.Layer,s.Location.ParentGroup)).Distinct().Count()>1)
                {diagnostics.Add(new("StyleConflict","Composante conservée : styles ou conteneurs contributeurs incompatibles."));continue;}
                if(chains.Any(c=>c.Fragments.Any(f=>VisibleFill(f.Source.Style))))
                {diagnostics.Add(new("Filled",FilledMessage));continue;}
                // Indeterminate nesting across sources must not turn a hole into a
                // solid object. A single native compound can keep that nesting and
                // its original winding/fill-rule intact, without choosing a role.
                if(cycles.Any(c=>c.Depth>0&&c.Role==PathCycleRole.Unresolved)&&component.Length>1)
                {diagnostics.Add(new("FillBoundaryUnresolved","Composante conservée : rôle de remplissage imbriqué indéterminé."));continue;}
                var outputs=component.ToDictionary(s=>s.Original.Id,_=>new List<IShape>());
                var grouped=new HashSet<int>();
                foreach(var index in Enumerable.Range(0,cycles.Count).Where(i=>cycles[i].Parent==null||cycles[i].Role==PathCycleRole.Island))
                {
                    var members=Enumerable.Range(0,cycles.Count).Where(i=>Belongs(i,index,cycles)).OrderBy(i=>cycles[i].Depth).ThenBy(i=>i).ToArray();
                    var fragments=members.SelectMany(i=>cycles[i].Fragments).ToArray();var owner=Owner(component,fragments);
                    var contours=members.Select(i=>Materialize(owner,OriginalDirection(cycles[i].Fragments),true)).Cast<ITypedPathShape>().ToArray();
                    IShape shape=contours.Length>1||owner.Paint is CompoundPathShape?new CompoundPathShape(contours):(IShape)contours[0];
                    CopyAppearance(owner,shape);outputs[owner.Original.Id].Add(shape);foreach(var member in members)grouped.Add(member);
                }
                if(grouped.Count!=cycles.Count)
                {diagnostics.Add(new("FillBoundaryUnresolved","Composante conservée : contours impossibles à rattacher sans ambiguïté."));continue;}
                foreach(var chain in chains)
                {
                    var owner=Owner(component,chain.Fragments);outputs[owner.Original.Id].Add(Materialize(owner,chain.Fragments,false,component));
                }
                if(component.Length==1&&hits.All(h=>!UsefulOpenContact(h))&&outputs.Values.Sum(p=>p.Count)==1&&chains.Count==0)
                    continue;
                foreach(var source in component)replacements.Add(new(source,Array.AsReadOnly(outputs[source.Original.Id].ToArray())));
            }
        }
        if(replacements.Count==0&&diagnostics.Count==0)diagnostics.Add(new("NoChange","Aucune intersection ou forme indépendante utile à scinder."));
        return new(request,Array.AsReadOnly(replacements.ToArray()),Array.AsReadOnly(diagnostics.Distinct().ToArray()));
    }

    private static bool UsefulOpenContact(PathIntersection h)
    {
        if(h.Kind==PathIntersectionKind.Overlap)return false;
        if(h.NodeA is {} a&&h.NodeB==a&&h.A.SourceId==h.B.SourceId&&h.A.ContourId==h.B.ContourId)return false;
        if(h.Kind==PathIntersectionKind.Tangent)return h.A.SourceId==h.B.SourceId&&h.A.ContourId==h.B.ContourId;
        return h.Kind==PathIntersectionKind.Crossing||h.TA>0&&h.TA<1||h.TB>0&&h.TB<1||h.A.SourceId==h.B.SourceId;
    }
    private static bool ExistingOpenEnds(PathIntersection h,IReadOnlyList<PathSplitSource> sources)
    {
        if(h.A.SourceClosed||h.A.SourceId!=h.B.SourceId||h.A.ContourId!=h.B.ContourId||h.NodeA==null||h.NodeB==null)return false;
        var contour=sources.Single(s=>s.Original.Id==h.A.SourceId).Contours.Single(c=>c.Id==h.A.ContourId);
        return h.A.SegmentId==contour.Segments[0]&&h.TA==0&&h.B.SegmentId==contour.Segments[^1]&&h.TB==1||
               h.B.SegmentId==contour.Segments[0]&&h.TB==0&&h.A.SegmentId==contour.Segments[^1]&&h.TA==1;
    }
    private static IReadOnlyList<PathSplitChain> ResidualChains(IReadOnlyList<PathSplitChain> chains,IReadOnlyList<PathSplitCycle> cycles)
    {
        static (Guid,double,double) Key(PathSplitFragment f)=>(f.Source.SegmentId,Math.Min(f.StartParameter,f.EndParameter),Math.Max(f.StartParameter,f.EndParameter));
        var boundaries=cycles.SelectMany(c=>c.Fragments).Select(Key).ToHashSet();
        var result=new List<PathSplitChain>();
        foreach(var chain in chains)
        {
            var current=new List<PathSplitFragment>();
            foreach(var fragment in chain.Fragments)
            {
                if(!boundaries.Contains(Key(fragment))){current.Add(fragment);continue;}
                if(current.Count>0){result.Add(new(current.ToArray(),chain.StyleConflict));current=new();}
            }
            if(current.Count>0)result.Add(new(current.ToArray(),chain.StyleConflict));
        }
        return result.AsReadOnly();
    }
    private static IEnumerable<PathSplitSource[]> Components(PathSplitSource[] sources,IReadOnlyList<PathIntersection> hits)
    {
        var parent=sources.ToDictionary(s=>s.Original.Id,s=>s.Original.Id);
        Guid Root(Guid id){while(parent[id]!=id)id=parent[id];return id;}
        foreach(var h in hits){var a=Root(h.A.SourceId);var b=Root(h.B.SourceId);if(a!=b)parent[b]=a;}
        return sources.GroupBy(s=>Root(s.Original.Id)).Select(g=>g.ToArray());
    }
    private static bool Belongs(int candidate,int root,IReadOnlyList<PathSplitCycle> cycles)
    {
        if(candidate==root)return true;int? current=candidate;
        while(current is {} i)
        {
            if(i!=root&&cycles[i].Role==PathCycleRole.Island)return false;
            if(i==root)return true;current=cycles[i].Parent;
        }
        return false;
    }
    private static PathSplitSource Owner(PathSplitSource[] sources,IEnumerable<PathSplitFragment> fragments)
    {var ids=fragments.Select(f=>f.Source.SourceId).ToHashSet();return sources.First(s=>ids.Contains(s.Original.Id));}
    internal static IReadOnlyList<PathSplitFragment> OriginalDirection(IReadOnlyList<PathSplitFragment> fragments)=>
        fragments.All(f=>f.Orientation<0)?Array.AsReadOnly(fragments.Reverse().Select(f=>f.Reverse()).ToArray()):fragments;

    internal static IReadOnlyList<IShape> OpenPieces(PathSplitSource source,PathSplitPieces pieces,IReadOnlyList<PathIntersection> hits,CancellationToken token)
    {
        var relevant=hits.SelectMany(h=>new[]{(h.A,h.TA),(h.B,h.TB)}).Where(x=>x.Item1.SourceId==source.Original.Id).ToArray();
        var bySegment=pieces.Fragments.Where(f=>f.Source.SourceId==source.Original.Id).GroupBy(f=>f.Source.SegmentId)
            .ToDictionary(g=>g.Key,g=>g.OrderBy(f=>f.StartParameter).ToArray());
        var result=new List<IShape>();
        foreach(var contour in source.Contours)
        {
            token.ThrowIfCancellationRequested();var ids=contour.Segments.ToHashSet();
            var cuts=relevant.Where(x=>ids.Contains(x.Item1.SegmentId)).ToArray();if(cuts.Length==0)continue;
            var nodes=cuts.Where(x=>x.Item2==0||x.Item2==1).Select(x=>x.Item2==0?x.Item1.StartNodeId:x.Item1.EndNodeId).ToHashSet();
            var fragments=contour.Segments.SelectMany(id=>bySegment.GetValueOrDefault(id,Array.Empty<PathSplitFragment>())).ToArray();
            var chains=new List<List<PathSplitFragment>>();var current=new List<PathSplitFragment>();
            foreach(var fragment in fragments)
            {
                token.ThrowIfCancellationRequested();
                current.Add(fragment);
                var cut=fragment.EndParameter==1?nodes.Contains(fragment.Source.EndNodeId):cuts.Any(x=>x.Item1.SegmentId==fragment.Source.SegmentId&&Math.Abs(x.Item2-fragment.EndParameter)<=1e-8);
                if(cut){chains.Add(current);current=new();}
            }
            if(current.Count>0)chains.Add(current);
            if(contour.Closed&&chains.Count>1&&!nodes.Contains(fragments[0].Source.StartNodeId))
            {var joined=chains[^1].Concat(chains[0]).ToList();chains.RemoveAt(chains.Count-1);chains[0]=joined;}
            foreach(var chain in chains)
            {
                var shape=Materialize(source,chain,false);
                // Keep dash phase in the native paint frame. Cutting an axis must
                // not restart a dashed pattern at every new intersection.
                if(shape.VisualStyle.Stroke.EffectiveDashPattern.Count>0)
                {
                    var first=chain[0];var prefix=0d;var inverse=source.NativeToWorld.Inverse();
                    foreach(var fragment in fragments)
                    {
                        if(ReferenceEquals(fragment,first))break;
                        var a=inverse.Apply(fragment.Start);var b=inverse.Apply(fragment.End);
                        prefix+=fragment.Control1 is {} c?CubicBezierGeometry.Length(a,inverse.Apply(c),inverse.Apply(fragment.Control2!.Value),b):a.DistanceTo(b);
                    }
                    shape.VisualStyle.Stroke.DashOffset+=prefix;
                }
                result.Add(shape);
            }
        }
        // Untouched contours of a replaced compound remain present and retain
        // their existing open/closed flag. No new closing edge is introduced.
        var touched=result.Count>0;
        if(touched)foreach(var contour in source.Contours.Where(c=>!relevant.Any(x=>x.Item1.ContourId==c.Id)))
        {
            var fragments=contour.Segments.SelectMany(id=>bySegment.GetValueOrDefault(id,Array.Empty<PathSplitFragment>())).ToArray();
            if(fragments.Length>0)result.Add(Materialize(source,fragments,contour.Closed));
        }
        return Array.AsReadOnly(result.ToArray());
    }
    internal static IShape Materialize(PathSplitSource source,IReadOnlyList<PathSplitFragment> fragments,bool closed,IReadOnlyList<PathSplitSource>? contributors=null)
    {
        var path=new PathSplitChain(fragments,false).MaterializeGeometry(closed);
        ReflectionGeometry.TransformPath(path,source.NativeToWorld.Inverse().Apply);
        CopyAppearance(source,(IShape)path);
        if(!closed)
        {
            var sources=contributors??new[]{source};
            StrokeMarker Marker(PathSplitFragment fragment,double parameter)
            {
                var contributor=sources.Single(s=>s.Original.Id==fragment.Source.SourceId);
                var contour=contributor.Contours.Single(c=>c.Id==fragment.Source.ContourId);
                if(contour.Closed)return StrokeMarker.None;
                if(parameter==0&&fragment.Source.SegmentId==contour.Segments[0])return contributor.Paint.VisualStyle.Stroke.StartMarker;
                if(parameter==1&&fragment.Source.SegmentId==contour.Segments[^1])return contributor.Paint.VisualStyle.Stroke.EndMarker;
                return StrokeMarker.None;
            }
            path.Stroke.StartMarker=Marker(fragments[0],fragments[0].StartParameter);
            path.Stroke.EndMarker=Marker(fragments[^1],fragments[^1].EndParameter);
        }
        return (IShape)path;
    }
    internal static void CopyAppearance(PathSplitSource source,IShape shape)
    {
        ContourGeometry.CopyStyle(source.Paint,shape);shape.VisualStyle.Shadow=source.Paint.VisualStyle.Shadow;
        shape.DocumentTransform=source.Transform;shape.IsVisible=source.Paint.IsVisible;shape.IsFlattened=false;
        if(shape is CompoundPathShape compound&&source.Paint is CompoundPathShape original)compound.FillRule=original.FillRule;
    }

    internal static IReadOnlyList<IShape> Apply(PathSplitPlan plan,Action<IReadOnlyList<IShape>> select)
    {
        var request=plan.Request;var document=request.Document;
        if(plan.Replacements.Count==0)return Array.Empty<IShape>();
        if(!ShapeStateCapture.Equivalent(request.Before,ShapeStateCapture.CaptureMany(request.Selection))||
            request.Sources.Any(s=>DocumentHierarchyLocator.Find(document,s.Original) is not {} at||
                at.Layer!=s.Location.Layer||at.ParentGroup!=s.Location.ParentGroup||at.Index!=s.Location.Index||AffineGeometry.EffectiveTransform(s.Original)!=s.NativeToWorld))
            throw new InvalidOperationException("La sélection ou le document a changé ; relancez la commande.");
        foreach(var source in request.Sources)ContourGeometry.ValidateSource(document,source.Original);
        if(plan.Grouping!=null)return PathSeparateHereGrouping.Apply(plan,select);
        var pieces=plan.Pieces;var removed=plan.Replacements.Select(r=>r.Source.Original).ToHashSet();
        var afterSelection=request.Selection.Where(s=>!removed.Contains(s)).Concat(pieces).ToArray();
        var action=new UndoableAction(Label(request.Operation),()=>
        {
            foreach(var piece in pieces)DocumentHierarchyLocator.Find(document,piece)!.RemoveAtIndex();
            foreach(var replacement in plan.Replacements.OrderBy(r=>r.Source.Location.Index))
                replacement.Source.Location.Insert(replacement.Source.Location.Index,replacement.Source.Original);
            select(request.Selection);document.NotifyModified();
        },()=>
        {
            foreach(var replacement in plan.Replacements.OrderByDescending(r=>r.Source.Location.Index))
            {
                replacement.Source.Location.RemoveAtIndex();
                for(var i=0;i<replacement.Pieces.Count;i++)replacement.Source.Location.Insert(replacement.Source.Location.Index+i,replacement.Pieces[i]);
            }
            select(afterSelection);document.NotifyModified();
        });
        document.History.Push(new SplitHistory(action,ResourceKey(request.Operation)));return pieces;
    }
    private sealed class SplitHistory(UndoableAction action,string key):ICommand
    {
        public string Name=>action.Name;public string HistoryLabelKey=>key;
        public void Execute()=>action.Execute();public void Undo()=>action.Undo();
    }
}
