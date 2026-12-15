// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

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

internal sealed class VariantProjection(VariantChange[] changes)
{
    private readonly Dictionary<Guid, VariantChange> _changes = changes.ToDictionary(c => c.Shape);
    internal VariantChange? For(IShape shape) => _changes.GetValueOrDefault(shape.Id);
    internal DocumentAffine Transform(IShape shape)
    {
        var result = DocumentAffine.Identity;
        for (IShape? node = shape; node != null; node = AffineGeometry.Parent(node))
            if (For(node) is { } change) result = change.Matrix(node) * result;
        return result;
    }
}
