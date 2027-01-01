// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

public enum TextPathAlignment { Start, Center, End }
public enum TextPathSide { Outside, Inside }

/// <summary>Explicit documentary relationship. Distances are in millimetres.
/// Either an external support identity or a captured autonomous contour.</summary>
public sealed record TextPathBinding(Guid SupportId, double PositionMm = 0,
    TextPathAlignment Alignment = TextPathAlignment.Start,
    double OffsetMm = 0, TextPathSide Side = TextPathSide.Outside, bool Reversed = false,
    InternalTextPath? InternalPath = null)
{
    public bool IsValid => (InternalPath == null ? SupportId != Guid.Empty : SupportId == Guid.Empty && InternalPath.IsValid)
        && double.IsFinite(PositionMm) && double.IsFinite(OffsetMm)
        && Enum.IsDefined(Alignment) && Enum.IsDefined(Side);
}

/// <summary>Transient output of the view's glyph layout, in world millimetres.
/// Excludes shadows from selection and hit testing, as ordinary text does.</summary>
internal sealed record TextPathVisualState(ShapeBounds Bounds, Point Anchor, Point Tangent,
    Func<Point, double> DistanceToInk, bool Overflows, double AdvanceMm);
