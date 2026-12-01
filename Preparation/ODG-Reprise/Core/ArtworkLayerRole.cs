// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace OpenDarkLivery.Candidate.Core;

public enum ArtworkLayerRole { Decoration, UvReference, Protection, Material, ExportMask, Reference, BasePaint }

internal static class ArtworkLayerRoles
{
    internal static ArtworkLayerRole FromSourceName(string name)
    {
        var key = name.Split('·', 2)[0].Trim().ToUpperInvariant();
        return key switch
        {
            "WIREFRAME" or "WIRE" or "BODY_UV" or "UV" => ArtworkLayerRole.UvReference,
            "MASK(DISABLE FOR EXPORT)" or "BODY PAINT MASK" => ArtworkLayerRole.ExportMask,
            "REGION" or "PLASTIC" or "MATTE PLASTIC" => ArtworkLayerRole.Material,
            "CARBON" or "CLASS STICKERS" or "NUMBER PLATES(DON'T MOVE)"
                or "NUMBER PLATES (DON'T MOVE)" => ArtworkLayerRole.Protection,
            "CAR STICKERS" or "TRACÉS IMPORTÉS" => ArtworkLayerRole.Reference,
            _ when key.StartsWith("LEVELS ", StringComparison.Ordinal) => ArtworkLayerRole.Reference,
            _ => ArtworkLayerRole.Decoration
        };
    }

    internal static ArtworkLayerRole ForLayer(Document document, ILayer layer)
    {
        if (document.Livery is { } project)
        {
            if (project.IsPaintLayer(layer.Id)) return ArtworkLayerRole.BasePaint;
            if (project.GuideLayer == layer.Id) return ArtworkLayerRole.UvReference;
            if (project.RegionLayer == layer.Id) return ArtworkLayerRole.Material;
            if (project.ProtectedLayer == layer.Id) return ArtworkLayerRole.Protection;
            if (project.UvCoverage?.Layer == layer.Id) return ArtworkLayerRole.ExportMask;
            if (project.IsTechnical(layer.Id))
            {
                var technicalRole = FromSourceName(layer.Name);
                return technicalRole == ArtworkLayerRole.Decoration ? ArtworkLayerRole.Reference : technicalRole;
            }
        }
        return document.LayeredSource == null ? ArtworkLayerRole.Decoration
            : document.LayeredSource.LayerRoles?.GetValueOrDefault(layer.Id)
                ?? FromSourceName(layer.Name);
    }

    internal static ArtworkLayerRole ForShape(Document document, ILayer layer, IShape shape)
    {
        var role = ForLayer(document, layer);
        if (role != ArtworkLayerRole.Decoration || document.LayeredSource == null) return role;
        var node = shape;
        while (node != null)
        {
            var found = document.LayeredSource.LayerRoles?.GetValueOrDefault(node.Id)
                ?? FromSourceName(node.Name);
            if (found != ArtworkLayerRole.Decoration) return found;
            node = AffineGeometry.Parent(node);
        }
        return ArtworkLayerRole.Decoration;
    }

    internal static bool IncludesPaintLayer(Document document, LiveryProject project, ILayer layer, LiveryVariant? variant) =>
        project.IncludesPaintLayer(layer, variant) && ForLayer(document, layer) == ArtworkLayerRole.Decoration;

    internal static bool IsCreationLayer(Document document, ILayer layer) =>
        ForLayer(document, layer) is ArtworkLayerRole.Decoration or ArtworkLayerRole.BasePaint;

    internal static string Label(ArtworkLayerRole role) => role switch
    {
        ArtworkLayerRole.UvReference => "Référence UV · hors export",
        ArtworkLayerRole.Protection => "Protection",
        ArtworkLayerRole.Material => "Matériau · hors peinture",
        ArtworkLayerRole.ExportMask => "Masque · hors export",
        ArtworkLayerRole.Reference => "Référence · hors export",
        ArtworkLayerRole.BasePaint => "Peinture de base · couleur modifiable dans l’atelier",
        _ => "Décoration"
    };
}
