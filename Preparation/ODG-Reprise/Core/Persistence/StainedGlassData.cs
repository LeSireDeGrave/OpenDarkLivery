// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

public sealed class StainedGlassData
{
    public List<StainedGlassPathData> Outline { get; set; }=new();
    public List<StainedGlassPathData> Boundaries { get; set; }=new();
    public List<StainedGlassRegionData> Regions { get; set; }=new();
    public List<StainedGlassRegionData> RegionMemory { get; set; }=new();
    public List<StainedGlassAttachment>? Attachments { get; set; }
    public List<PointData> OpenEndpoints { get; set; }=new();
    public int ExpectedRegions { get; set; }=5;
    public Guid? ActiveRegionId { get; set; }
}
public sealed class StainedGlassPathData
{
    public Guid Id { get; set; }
    public PathContourData Path { get; set; }=new();
}
public sealed class StainedGlassRegionData
{
    public Guid Id { get; set; }
    public List<StainedGlassPathData> Contours { get; set; }=new();
    public string Color { get; set; }="#000000";
    public string Topology { get; set; }="";
    public string Identity { get; set; }="";
}
internal static class StainedGlassMapper
{
    private static StainedGlassRegionData WriteRegion(StainedGlassRegion r)=>new(){Id=r.Id,Contours=r.Contours.Select(Write).ToList(),Color=r.Color.ToHex(),Topology=r.Topology,Identity=r.Identity};
    private static StainedGlassRegion ReadRegion(StainedGlassRegionData r)=>new(r.Id,Array.AsReadOnly(r.Contours.Select(Read).ToArray()),VectorColor.Parse(r.Color),r.Topology,r.Identity);
    private static StainedGlassPathData Write(StainedGlassPath p)=>new(){Id=p.Id,Path=new(){IsClosed=p.IsClosed,
        Nodes=p.Nodes.Select(n=>new PathNodeData{Id=n.Id,X=n.Position.X,Y=n.Position.Y,CornerRadius=n.CornerRadius,CornerProfile=n.CornerProfile,NodeType=n.NodeType}).ToList(),
        Segments=p.Segments.Select(s=>new PathSegmentData{Id=s.Id,Kind=s.Kind,StartNodeId=s.Start,EndNodeId=s.End,
            Control1=s.Kind==PathSegmentKind.CubicBezier?new(){X=s.Control1.X,Y=s.Control1.Y}:null,
            Control2=s.Kind==PathSegmentKind.CubicBezier?new(){X=s.Control2.X,Y=s.Control2.Y}:null}).ToList()}};
    private static StainedGlassPath Read(StainedGlassPathData p)
    {
        if(p==null || p.Path==null || p.Path.Nodes==null || p.Path.Segments==null || p.Path.Nodes.Count>12000 ||
            p.Path.Nodes.Any(n=>n==null) || p.Path.Segments.Any(s=>s==null || !Enum.IsDefined(s.Kind) || s.Kind==PathSegmentKind.CubicBezier&&(s.Control1==null||s.Control2==null)))
            throw new ArgumentException("Contour Vitrail invalide.");
        return new(p.Id,p.Path.Nodes.Select(n=>new PathNodeState(n.Id,new(n.X,n.Y),n.CornerRadius,n.CornerProfile??CornerProfile.Sharp,n.NodeType??BezierNodeType.Angle)),
            p.Path.Segments.Select(s=>new PathSegmentState(s.Id,s.Kind,s.StartNodeId,s.EndNodeId,new(s.Control1?.X??0,s.Control1?.Y??0),new(s.Control2?.X??0,s.Control2?.Y??0))),p.Path.IsClosed);
    }
    public static StainedGlassData? Write(StainedGlassFill? p)=>p==null?null:new(){Outline=p.Outline.Select(Write).ToList(),Boundaries=p.Boundaries.Select(Write).ToList(),
        Regions=p.Regions.Select(WriteRegion).ToList(),RegionMemory=p.RegionMemory.Select(WriteRegion).ToList(),Attachments=p.Attachments.ToList(),
        ExpectedRegions=p.ExpectedRegions,ActiveRegionId=p.ActiveRegionId,OpenEndpoints=p.OpenEndpoints.Select(v=>new PointData{X=v.X,Y=v.Y}).ToList()};
    public static StainedGlassFill? Read(StainedGlassData? p)
    {
        if(p==null)return null;
        if(p.Outline==null||p.Boundaries==null||p.Regions==null||p.RegionMemory==null||p.OpenEndpoints==null||p.Boundaries.Count>256||p.Regions.Count>10000||p.RegionMemory.Count>10000||
            p.Regions.Concat(p.RegionMemory).Any(r=>r==null||r.Contours==null||r.Contours.Count==0||r.Id==Guid.Empty||r.Identity==null)||p.OpenEndpoints.Any(v=>v==null))throw new ArgumentException("Données Vitrail invalides.");
        var fill=new StainedGlassFill(p.Outline.Select(Read),p.Boundaries.Select(Read),p.Regions.Select(ReadRegion),
            p.ExpectedRegions,p.ActiveRegionId,p.OpenEndpoints.Select(v=>new Point(v.X,v.Y)),p.Attachments,p.RegionMemory.Select(ReadRegion));
        try{StainedGlassGeometry.ValidatePartition(fill);}
        catch(Exception e) when(e is InvalidOperationException or BooleanGeometryException){throw new ArgumentException("Topologie Vitrail persistée invalide.",e);}
        return fill;
    }
}
