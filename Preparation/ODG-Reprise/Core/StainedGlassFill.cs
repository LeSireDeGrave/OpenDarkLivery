// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Immutable canonical vector contour. Editing always takes a detached Path copy.</summary>
public sealed class StainedGlassPath
{
    public Guid Id { get; }
    public IReadOnlyList<PathNodeState> Nodes { get; }
    public IReadOnlyList<PathSegmentState> Segments { get; }
    public bool IsClosed { get; }
    public StainedGlassPath(Guid id, IEnumerable<PathNodeState> nodes, IEnumerable<PathSegmentState> segments, bool isClosed)
    {
        Id=id; Nodes=Array.AsReadOnly(nodes.ToArray()); Segments=Array.AsReadOnly(segments.ToArray()); IsClosed=isClosed;
        if(id==Guid.Empty || Nodes.Count<2 || Nodes.Any(n=>!double.IsFinite(n.Position.X)||!double.IsFinite(n.Position.Y)))
            throw new ArgumentException("Contour Vitrail invalide.");
        _=ToPath();
    }
    public static StainedGlassPath FromPath(ITypedPathShape path, Guid? id=null)
    {
        var c=PathCanonicalState.Capture(path).Contours.Single();
        return new(id??Guid.NewGuid(),c.Nodes,c.Segments,c.IsClosed);
    }
    public ITypedPathShape ToPath()=>new PathShape(Nodes.Select(n=>new PathNode(n.Position,n.Id,n.CornerRadius,n.CornerProfile,n.NodeType)),
        Segments.Select(s=>s.Kind==PathSegmentKind.CubicBezier?(IPathSegment)new PathCubicBezierSegment(s.Id,s.Start,s.End,s.Control1,s.Control2):new PathLineSegment(s.Id,s.Start,s.End)),IsClosed,new StrokeStyle());
    public StainedGlassPath Transform(Func<Point,Point> f)=>new(Id,Nodes.Select(n=>n with {Position=f(n.Position)}),
        Segments.Select(s=>s.Kind==PathSegmentKind.CubicBezier?s with {Control1=f(s.Control1),Control2=f(s.Control2)}:s),IsClosed);
}

public sealed record StainedGlassRegion(Guid Id, IReadOnlyList<StainedGlassPath> Contours, VectorColor Color, string Topology, string Identity = "")
{
    public ITypedPathShape ToPath()=>Contours.Count==1?Contours[0].ToPath():new CompoundPathShape(Contours.Select(c=>c.ToPath()));
}

/// <summary>One documentary fill, independent of selection, UI and production. All coordinates are world mm.</summary>
public sealed class StainedGlassFill
{
    private readonly Lazy<(StainedGlassRegion Region, SKPath Path)[]> _hitCache;
    private readonly Point _hitOrigin;
    public IReadOnlyList<StainedGlassPath> Outline { get; }
    public IReadOnlyList<StainedGlassPath> Boundaries { get; }
    public IReadOnlyList<StainedGlassRegion> Regions { get; }
    public IReadOnlyList<StainedGlassAttachment> Attachments { get; }
    public IReadOnlyList<StainedGlassRegion> RegionMemory { get; }
    public IReadOnlyList<Point> OpenEndpoints { get; }
    // Derived from face ownership, so the diagnostic also works on existing v23 documents.
    public IReadOnlyList<Guid> NonClosingBoundaryIds => Boundaries.Where(b=>!b.IsClosed &&
        Regions.Count(r=>r.Topology.Split('/').Contains(b.Id.ToString("N")))<2).Select(b=>b.Id).ToArray();
    public string? BoundaryDiagnostic
    {
        get
        {
            var invalid=NonClosingBoundaryIds;
            var labels=Boundaries.Select((b,i)=>(b,i)).Where(x=>invalid.Contains(x.b.Id) ||
                x.b.Nodes.Any(n=>OpenEndpoints.Contains(n.Position))).Select(x=>(x.i+1).ToString()).ToArray();
            return labels.Length==0?null:$"Séparation(s) {string.Join(", ",labels)} : cette séparation ne crée pas de région fermée. Ajustez les raccords.";
        }
    }
    public int ExpectedRegions { get; }
    public Guid? ActiveRegionId { get; }
    public string Status=>OpenEndpoints.Count>0?"Séparation ouverte — région non fermée.":Regions.Count==ExpectedRegions?$"✓ {Regions.Count} / {ExpectedRegions} zones":$"Zones détectées : {Regions.Count} / {ExpectedRegions}";
    public StainedGlassFill(IEnumerable<StainedGlassPath> outline,IEnumerable<StainedGlassPath> boundaries,
        IEnumerable<StainedGlassRegion> regions,int expectedRegions=5,Guid? activeRegionId=null,IEnumerable<Point>? openEndpoints=null,
        IEnumerable<StainedGlassAttachment>? attachments=null,IEnumerable<StainedGlassRegion>? regionMemory=null)
    {
        Outline=Array.AsReadOnly(outline.ToArray()); Boundaries=Array.AsReadOnly(boundaries.ToArray());
        Regions=Array.AsReadOnly(regions.Select(r=>r with {Contours=Array.AsReadOnly(r.Contours.ToArray())}).ToArray());
        Attachments=Array.AsReadOnly((attachments??StainedGlassAttachments.Capture(Outline,Boundaries)).ToArray());
        if(Attachments.Count>512 || Attachments.Any(a=>a==null||!double.IsFinite(a.Parameter)||a.Parameter<0||a.Parameter>1||
            !Boundaries.Any(b=>b.Id==a.BoundaryId&&b.Nodes.Any(n=>n.Id==a.NodeId))||
            !Outline.Concat(Boundaries).Any(c=>c.Id==a.ContourId&&c.Segments.Any(s=>s.Id==a.SegmentId))))
            throw new ArgumentException("Raccord Vitrail invalide.");
        RegionMemory=Array.AsReadOnly((regionMemory??Array.Empty<StainedGlassRegion>()).Concat(Regions)
            .GroupBy(r=>string.IsNullOrEmpty(r.Identity)?r.Id.ToString():r.Identity).Select(g=>g.Last()).ToArray());
        OpenEndpoints=Array.AsReadOnly((openEndpoints??Array.Empty<Point>()).ToArray());
        if(expectedRegions<1 || expectedRegions>10000 || Outline.Count==0 || Outline.Any(c=>!c.IsClosed) || Regions.Count==0 ||
            Regions.Any(r=>r.Id==Guid.Empty||r.Contours.Count==0||r.Contours.Any(c=>!c.IsClosed)) || Regions.Select(r=>r.Id).Distinct().Count()!=Regions.Count ||
            Boundaries.Select(b=>b.Id).Distinct().Count()!=Boundaries.Count || OpenEndpoints.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)))
            throw new ArgumentException("Remplissage Vitrail invalide.");
        ExpectedRegions=expectedRegions; ActiveRegionId=activeRegionId;
        var points=Outline.SelectMany(c=>c.Nodes).Select(n=>n.Position).ToArray();
        _hitOrigin=new((points.Min(p=>p.X)+points.Max(p=>p.X))/2,(points.Min(p=>p.Y)+points.Max(p=>p.Y))/2);
        // Native vector containment keeps narrow curved faces selectable; chord tessellation
        // at a fixed tolerance can collapse an otherwise valid region. SKPath owns its native handle.
        _hitCache=new(()=>Regions.Select(r=>(r,BooleanGeometry.BuildPath(r.Contours.Select(c=>c.ToPath()),_hitOrigin))).ToArray());
    }
    public StainedGlassFill WithExpected(int value)=>value==ExpectedRegions?this:new(Outline,Boundaries,Regions,value,ActiveRegionId,OpenEndpoints,Attachments,RegionMemory);
    public StainedGlassFill Paint(Guid id,VectorColor color)
    {
        if(!Regions.Any(r=>r.Id==id))throw new ArgumentException("Région absente.");
        if(id==ActiveRegionId&&Regions.First(r=>r.Id==id).Color==color)return this;
        return new(Outline,Boundaries,Regions.Select(r=>r.Id==id?r with {Color=color}:r),ExpectedRegions,id,OpenEndpoints,Attachments,RegionMemory);
    }
    public StainedGlassRegion? HitTest(Point p)
    {
        foreach(var item in _hitCache.Value)
            if(item.Path.Contains((float)(p.X-_hitOrigin.X),(float)(p.Y-_hitOrigin.Y)))return item.Region;
        return null;
    }
    public StainedGlassFill Transform(Func<Point,Point> f)=>new(Outline.Select(c=>c.Transform(f)),Boundaries.Select(c=>c.Transform(f)),
        Regions.Select(r=>r with {Contours=Array.AsReadOnly(r.Contours.Select(c=>c.Transform(f)).ToArray())}),ExpectedRegions,ActiveRegionId,OpenEndpoints.Select(f),Attachments,
        RegionMemory.Select(r=>r with {Contours=Array.AsReadOnly(r.Contours.Select(c=>c.Transform(f)).ToArray())}));
}

/// <summary>Future Mods/SDK contract only. Generators return the same editable boundaries as manual drawing.</summary>
public interface IStainedGlassPatternGenerator
{
    string Id { get; }
    bool IsCompatible(IReadOnlyList<StainedGlassPath> outline, ShapeType sourceType);
    IReadOnlyList<StainedGlassPath> Generate(IReadOnlyList<StainedGlassPath> outline, ShapeBounds bounds, IReadOnlyDictionary<string,double> parameters);
}

public static class StainedGlassEditing
{
    public static void RefreshOutline(IShape shape,bool synchronizeIdentities=false)
    {
        if(shape is IGroupShape group){foreach(var child in group.Children)RefreshOutline(child);return;}
        if(shape.VisualStyle.StainedGlass is not { } fill)return;
        Validate(shape);
        var path=SourcePath(shape);
        var current=ContourGeometry.Contours(path).ToArray();
        bool Same(ITypedPathShape a,StainedGlassPath b)=>a.Nodes.Count==b.Nodes.Count && a.Segments.Count==b.Segments.Count &&
            a.Nodes.Zip(b.Nodes).All(pair=>pair.First.Position.DistanceTo(pair.Second.Position)<1e-8&&pair.First.CornerRadius==pair.Second.CornerRadius&&pair.First.CornerProfile==pair.Second.CornerProfile) &&
            a.Segments.Zip(b.Segments).All(pair=>pair.First.Kind==pair.Second.Kind && (pair.First is not PathCubicBezierSegment c || c.Control1.DistanceTo(pair.Second.Control1)<1e-8&&c.Control2.DistanceTo(pair.Second.Control2)<1e-8));
        if(current.Length==fill.Outline.Count&&current.Zip(fill.Outline).All(pair=>Same(pair.First,pair.Second)&&
            (!synchronizeIdentities||pair.First.Segments.Select(s=>s.Id).SequenceEqual(pair.Second.Segments.Select(s=>s.Id)))))return;
        // v23 documents predate logical region words. Establish them on the stored
        // (still valid) partition before any region can disappear on the new contour.
        if(fill.Regions.All(r=>string.IsNullOrEmpty(r.Identity)))
        {
            var oldPath=fill.Outline.Count==1?fill.Outline[0].ToPath():new CompoundPathShape(fill.Outline.Select(c=>c.ToPath()));
            fill=StainedGlassGeometry.Calculate(oldPath,fill.Boundaries,fill,fill.Attachments);
        }
        var outline=current.Select((p,i)=>StainedGlassPath.FromPath(p,fill.Outline.ElementAtOrDefault(i)?.Id)).ToArray();
        var attached=StainedGlassAttachments.Reattach(fill,outline);
        shape.VisualStyle.StainedGlass=StainedGlassGeometry.Calculate(shape,attached.Boundaries,fill,attached.Attachments);
    }
    public static void Validate(IShape shape)
    {
        if(shape is ITextShape)throw new InvalidOperationException("Le Mode Vitrail nécessite de convertir le texte en chemin.");
        if (shape is VectorMasterShape master && master.Geometry.IsClosed && !IsCompatible(master))
            throw new InvalidOperationException("Le moteur Vitrail actuel ne peut pas conserver cette règle de remplissage ou les styles des régions.");
        if(!IsCompatible(shape))
            throw new InvalidOperationException("Le Mode Vitrail nécessite une forme fermée.");
    }
    public static bool IsCompatible(IShape shape) => shape is VectorMasterShape master
        ? master.Geometry.IsClosed && master.Geometry is not CompoundPathShape { FillRule: PathFillRule.EvenOdd }
            && master.Appearance.All(p => p.VisualStyle is { FillEnabled: true, FillGradient: null, Opacity: 1 }
                && !p.VisualStyle.Stroke.IsEnabled && p is not CompoundPathShape { FillRule: PathFillRule.EvenOdd })
        : ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed;
    internal static bool CanActivate(IShape shape)
    {
        if (!IsCompatible(shape)) return false;
        if (shape is not VectorMasterShape || shape.VisualStyle.StainedGlass != null) return true;
        try { _ = Create(shape); return true; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or BooleanGeometryException) { return false; }
    }
    internal static ITypedPathShape SourcePath(IShape shape) => shape is VectorMasterShape master
        ? master.CopyGeometry() : shape as ITypedPathShape ?? ShapeToPathConverter.Convert(shape, Math.PI/8);
    public static StainedGlassFill Create(IShape shape)
    {
        Validate(shape);
        return StainedGlassGeometry.Calculate(shape,Array.Empty<StainedGlassPath>());
    }
    public static bool Apply(IDocument document,IShape shape,StainedGlassFill fill,string label)
    {
        if(!ColorEditing.CanEdit(document,shape))return false;
        Validate(shape);
        if(ReferenceEquals(shape.VisualStyle.StainedGlass,fill)&&shape.VisualStyle.FillEnabled)return false;
        var before=ShapeStateCapture.CaptureMany(new[]{shape});
        shape.VisualStyle.FillEnabled=true;shape.VisualStyle.FillGradient=null;shape.VisualStyle.StainedGlass=fill;
        var after=ShapeStateCapture.CaptureMany(new[]{shape});
        document.History.Record(ShapeStateCapture.Command(label,before,after,document.NotifyModified));document.NotifyModified();return true;
    }
}
