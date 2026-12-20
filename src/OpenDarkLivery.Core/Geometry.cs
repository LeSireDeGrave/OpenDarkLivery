// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
namespace OpenDarkLivery.Core;

public readonly struct Point
{
    /// <summary>Coordonnée horizontale du modèle, exprimée en millimètres.</summary>
    public double X { get; }
    /// <summary>Coordonnée verticale du modèle, exprimée en millimètres.</summary>
    public double Y { get; }

    public Point(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double DistanceTo(Point other) =>
        System.Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));

    public override string ToString() => $"({X:F3}, {Y:F3})";
}

public readonly record struct ShapeBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
    public double CenterX => (MinX + MaxX) / 2;
    public double CenterY => (MinY + MaxY) / 2;
}
