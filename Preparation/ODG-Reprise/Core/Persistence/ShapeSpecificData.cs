// SPDX-License-Identifier: GPL-3.0-or-later

namespace OpenDarkLivery.Candidate.Core.Persistence;

using System;
using System.Text.Json.Serialization;

/// <summary>
/// Enveloppe v6 fortement typee des donnees propres a une famille de formes.
/// Une seule branche peut etre renseignee.
/// </summary>
public sealed class ShapeSpecificData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LineShapeData? Line { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RectangleShapeData? Rectangle { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiamondShapeData? Diamond { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TriangleShapeData? Triangle { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RegularPolygonShapeData? RegularPolygon { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StarShapeData? Star { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpiralShapeData? Spiral { get; set; }
}

public sealed class LineShapeData
{
    public double Width { get; set; } = StrokeStyle.DefaultWidth;
    public StrokeCap Cap { get; set; } = StrokeCap.Round;
    public StrokeDashStyle DashStyle { get; set; }
    public double[] DashPattern { get; set; } = Array.Empty<double>();
    public double DashOffset { get; set; }
    public StrokeMarker StartMarker { get; set; }
    public StrokeMarker EndMarker { get; set; }
    public double MarkerSize { get; set; } = StrokeStyle.DefaultMarkerSize;
}

public sealed class TriangleShapeData
{
    public TriangleKind Kind { get; set; }
    public double CornerRadius { get; set; }
}

public sealed class RectangleShapeData { public double CornerRadius { get; set; } }
public sealed class DiamondShapeData
{
    public double Width { get; set; }
    public double Height { get; set; }
    public double CornerRadius { get; set; }
}

public sealed class RegularPolygonShapeData
{
    public int SideCount { get; set; }
    public double OuterWidth { get; set; }
    public double OuterHeight { get; set; }
    public double CornerRadius { get; set; }
}

public sealed class StarShapeData
{
    public int PointCount { get; set; }
    public double InnerRadiusRatio { get; set; }
    public double OuterWidth { get; set; }
    public double OuterHeight { get; set; }
    public double OuterCornerRadius { get; set; }
    public double InnerCornerRadius { get; set; }
}

public sealed class SpiralShapeData
{
    public double StartRadius { get; set; }
    public double EndRadius { get; set; }
    public double Turns { get; set; }
    public SpiralDirection Direction { get; set; }
}
