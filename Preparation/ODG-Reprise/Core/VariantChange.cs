// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record VariantLayer(Guid Id,bool Visible,double Opacity,GraphicStack? Graphics);
internal sealed record VariantPose(DocumentAffine Frame,bool Visible,ShapeVisualStyleData Style,LineShapeData Stroke,string? Text)
{
    internal static VariantPose Capture(IShape shape)
    {
        var source=shape is LinkedCloneShape clone?clone.Materialize():shape;
        return new(LayerComposition.Frame(source),shape.IsVisible,VisualStyleMapper.ToData(source.VisualStyle),
            OdlGraphMapper.CaptureStroke(source.VisualStyle.Stroke),(source as ITextShape)?.Content);
    }
    internal void Apply(ShapeVisualStyle style)
    {
        VisualStyleMapper.Apply(Style,style);
        OdlGraphMapper.ApplyStroke(Stroke,style.Stroke);
    }
}
internal sealed record VariantComposition(VariantLayer[] Layers,FinishSet? Finishes,Dictionary<Guid,GraphicStack>? Objects=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]Dictionary<Guid,VariantPose>? Poses=null)
{
    internal bool Valid=>Layers!=null && Layers.All(l=>l!=null&&l.Id!=Guid.Empty&&l.Opacity is >=0 and <=1
        && l.Graphics is not {Valid:false})&&Layers.Select(l=>l.Id).Distinct().Count()==Layers.Length
        && Objects?.Any(p=>p.Key==Guid.Empty||p.Value is not {Valid:true,Adjustment:false})!=true
        && Poses?.Any(p=>p.Key==Guid.Empty||p.Value is not {Style:not null,Stroke:not null}||!p.Value.Frame.TryInverse(out _))!=true
        && (Finishes==null||Finishes.Checked()!=null);
    internal static VariantComposition Capture(Document doc,LiveryProject project,LiveryVariant? owner=null)=>new(
        doc.Layers.Where(l=>owner?.Owns(l.Id)==true||owner?.Detached!=true&&!project.IsVariantLayer(l.Id)&&ArtworkLayerRoles.ForLayer(doc,l)==ArtworkLayerRole.Decoration)
            .Select(l=>new VariantLayer(l.Id,owner?.Owns(l.Id)==true||l.IsVisible,project.Settings(l).Opacity,project.Settings(l).Composition?.Graphics)).ToArray(),
        doc.Finishes?.Active(doc),project.ObjectGraphics?.ToDictionary(),
        doc.Layers.Where(l=>!project.IsRasterLayer(l.Id)&&(owner?.Owns(l.Id)==true||owner?.Detached!=true&&!project.IsVariantLayer(l.Id)
            &&ArtworkLayerRoles.ForLayer(doc,l)==ArtworkLayerRole.Decoration))
            .SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).DistinctBy(s=>s.Id)
            .ToDictionary(s=>s.Id,VariantPose.Capture));

    internal VariantComposition Remap(Dictionary<Guid,Guid> ids,bool baked)
    {
        Guid Map(Guid id)=>ids.GetValueOrDefault(id,id);
        return this with {
            Layers=Layers.Select(l=>l with {Id=Map(l.Id)}).ToArray(),
            Objects=Objects?.ToDictionary(k=>Map(k.Key),k=>k.Value),
            Poses=baked?null:Poses?.ToDictionary(k=>Map(k.Key),k=>k.Value),
            Finishes=Finishes==null?null:Finishes with {Values=Finishes.Values.ToDictionary(k=>Map(k.Key),k=>k.Value)}
        };
    }
}

// Local offsets in document units, independent factors in percent and relative angle.
// Null always follows the master, even for visibility and opacity.
internal sealed record VariantChange(Guid Shape, double? X = null, double? Y = null,
    double? Width = null, double? Height = null, double? Angle = null,
    double? Opacity = null, bool? Visible = null, string? Color = null, string? Text = null)
{
    internal bool Empty => this == new VariantChange(Shape);
    internal bool Valid => Shape != Guid.Empty && (Width == null || Width > 0) && (Height == null || Height > 0)
        && (Opacity == null || Opacity is >= 0 and <= 100)
        && double.IsFinite((X ?? 0)+(Y ?? 0)+(Width ?? 0)+(Height ?? 0)+(Angle ?? 0))
        && (Color == null || Color.Length == 7 && Color[0] == '#' && Color.Skip(1).All(Uri.IsHexDigit));

    internal DocumentAffine Matrix(IShape source)
    {
        var b = source.GetWorldBounds();
        var center = new Point(b.MinX+b.Width/2, b.MinY+b.Height/2);
        var delta = DocumentAffine.Translation(X ?? 0, Y ?? 0)
            * DocumentAffine.Around(center, DocumentAffine.Rotation(Angle ?? 0)
                * DocumentAffine.Scale((Width ?? 100)/100, (Height ?? 100)/100));
        delta.Validate();
        return delta;
    }

    internal void Style(IShape copy)
    {
        if (Opacity is double o) copy.VisualStyle.Opacity = o/100;
        if (Color != null)
        {
            copy.VisualStyle.FillEnabled = true;
            copy.VisualStyle.FillGradient = null;
            copy.VisualStyle.FillColor = VectorColor.Parse(Color);
        }
        if (Text != null && copy is ITextShape text) text.Content = Text;
    }
}

internal sealed class VariantProjection(VariantChange[] changes,VariantComposition? composition=null,
    Dictionary<Guid,string>? inks=null)
{
    internal static VariantProjection? Create(LiveryVariant? variant)=>variant!=null&&
        (variant.Changes is {Length:>0}||variant.Composition?.Poses!=null||variant.TeamInks?.Count>0)
        ?new(variant.Changes??[],variant.Composition,variant.TeamInks):null;
    internal VariantPose? Pose(IShape shape)=>composition?.Poses?.GetValueOrDefault(shape.Id);
    internal bool Visible(IShape shape)=>For(shape)?.Visible??Pose(shape)?.Visible??shape.IsVisible;
    internal void Style(IShape shape,IShape copy)
    {
        if(Pose(shape) is {} pose)
        {
            pose.Apply(copy.VisualStyle);
            if(copy is ITextShape text&&pose.Text!=null)text.Content=pose.Text;
        }
        if(inks is {Count:>0} && copy is not IGroupShape)
            foreach(var slot in LinkedInks.Slots([copy]))
                if(slot.Read().Key is {} key && inks.TryGetValue(key.Id,out var hex))
                    slot.Write((VectorColor.Parse(hex),key));
        For(shape)?.Style(copy);
    }
    private readonly Dictionary<Guid, VariantChange> _changes = changes.ToDictionary(c => c.Shape);
    internal VariantChange? For(IShape shape) => _changes.GetValueOrDefault(shape.Id);
    internal DocumentAffine Transform(IShape shape)
    {
        var result = Pose(shape) is {} pose?pose.Frame*LayerComposition.Frame(shape is LinkedCloneShape c?c.Materialize():shape).Inverse():DocumentAffine.Identity;
        for (IShape? node = shape; node != null; node = AffineGeometry.Parent(node))
            if (For(node) is { } change) result = change.Matrix(node) * result;
        return result;
    }
}
