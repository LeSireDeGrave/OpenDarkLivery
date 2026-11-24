// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal readonly record struct ImportedDrawingPlacementResult(ShapeBounds Bounds, bool ExceedsPage);

/// <summary>Place a detached drawing in document space, independently of reconstruction and viewport state.</summary>
internal static class ImportedDrawingPlacement
{
    internal const string PageOverflowWarning = "Le contenu importé dépasse la page ODG. Sa taille réelle est conservée ; aucune réduction automatique n'a été appliquée.";

    internal static ImportedDrawingPlacementResult Apply(IDocument drawing, ShapeBounds page)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        var roots = drawing.Layers.SelectMany(l => l.Shapes).ToArray();
        if (roots.Length == 0) throw new InvalidDataException("Aucun contenu graphique à placer dans le document ODG.");
        if (!ValidBounds(page) || page.Width <= 0 || page.Height <= 0)
            throw new InvalidDataException("Limites de page ODG invalides pour le placement.");
        foreach (var root in roots)
        {
            var bounds = root.GetWorldBounds();
            if (!ValidBounds(bounds) || bounds.Width == 0 && bounds.Height == 0)
                throw new InvalidDataException("Limites du contenu importé vides ou invalides. Aucun placement appliqué.");
        }
        var source = AffineShear.Bounds(roots);
        if (!ValidBounds(source))
            throw new InvalidDataException("Limites de l'ensemble importé invalides. Aucun placement appliqué.");
        var translation = DocumentAffine.Translation(page.CenterX - source.CenterX, page.CenterY - source.CenterY);
        // Only the drawing roots receive the common world-space translation.
        // Native nodes, image pixels and descendant matrices stay untouched.
        AffineGeometry.ApplyWorld(roots, translation);
        return new(AffineShear.Bounds(roots), source.Width > page.Width || source.Height > page.Height);
    }

    private static bool ValidBounds(ShapeBounds bounds) =>
        double.IsFinite(bounds.MinX) && double.IsFinite(bounds.MinY) && double.IsFinite(bounds.MaxX) && double.IsFinite(bounds.MaxY) &&
        double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) && double.IsFinite(bounds.CenterX) && double.IsFinite(bounds.CenterY) &&
        bounds.MinX <= bounds.MaxX && bounds.MinY <= bounds.MaxY;
}
