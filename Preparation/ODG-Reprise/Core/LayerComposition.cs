// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record LayerComposition(RasterBlend Blend = RasterBlend.Normal, double Opacity = 1,
    Guid? Mask = null, bool Disabled = false, Guid? Anchor = null, DocumentAffine? AnchorFrame = null,
    DocumentAffine? MaskTransform = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Guid? ClipLayer = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? MaskDensity = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    GraphicStack? Graphics = null)
{
    internal bool IsValid => Enum.IsDefined(Blend) && double.IsFinite(Opacity) && Opacity is >= 0 and <= 1
        && (Mask == null || Mask != Guid.Empty) && (Anchor == null || Anchor != Guid.Empty)
        && (AnchorFrame == null || AnchorFrame.Value.TryInverse(out _))
        && ClipLayer != Guid.Empty && MaskDensity is null or >= 0 and <= 1 && Graphics is not {Valid:false}
        && (MaskTransform == null || MaskTransform.Value.TryInverse(out _));
    internal bool Active => Blend != RasterBlend.Normal || Opacity != 1 || Mask != null && !Disabled || ClipLayer != null || Graphics!=null;

    internal static DocumentAffine Frame(IShape shape)
    {
        if (shape is ImageShape image)
            return AffineGeometry.EffectiveTransform(image) * image.PixelPlacement;
        var bounds = AffineGeometry.NativeBounds(shape);
        return AffineGeometry.EffectiveTransform(shape) * DocumentAffine.Translation(bounds.MinX, bounds.MinY)
            * DocumentAffine.Scale(Math.Max(1e-6, bounds.Width), Math.Max(1e-6, bounds.Height));
    }

    internal DocumentAffine ResolveMask(Document document)
    {
        var placement = MaskTransform ?? DocumentAffine.Identity;
        if (Anchor is not Guid anchor || AnchorFrame is not {} initial || !initial.TryInverse(out var inverse))
            return placement;
        var shape = document.Layers.SelectMany(layer => layer.Shapes).SelectMany(GroupHierarchy.Nodes)
            .FirstOrDefault(item => item.Id == anchor);
        return shape == null ? placement : Frame(shape) * inverse * placement;
    }

    internal static LayerComposition ForLayer(LiveryProject project, ILayer layer)
    {
        var settings = project.Settings(layer);
        var effect = settings.Composition ?? new();
        return effect with { Blend = settings.Raster?.Blend ?? effect.Blend, Opacity = settings.Opacity };
    }

    internal static bool RequiresComposition(LiveryProject? project) => project != null &&
        (project.ObjectGraphics is { Count:>0 } || project.LayerSettings?.Any(settings => settings.Composition is { Active: true }) == true ||
         project.FolderCompositions?.Any(folder => folder.Effect.Active) == true);
}

internal sealed record FolderComposition(string Path, LayerComposition Effect);
