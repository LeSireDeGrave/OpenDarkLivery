// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Filled outlines of the actual paint, stored locally so moves, clones,
/// reflections and nonuniform resize retain a world-space hit tolerance.</summary>
internal sealed class TextInkHitGeometry(IEnumerable<Geometry> ink)
{
    private readonly Geometry[] _ink = ink.ToArray();

    public double DistanceTo(ITextShape text, WorldPoint point)
    {
        if (_ink.Length == 0) return double.PositiveInfinity;
        var layout = text.RenderBounds.LayoutBounds;
        var transform = text.PathBinding == null ? AffineGeometry.EffectiveTransform(text) : DocumentAffine.Identity;
        var matrix = Matrix.CreateTranslation(-layout.CenterX, -layout.CenterY) *
            Matrix.CreateScale(text.ScaleX, text.ScaleY * (text.Reflection.FlipY ? -1 : 1)) *
            Matrix.CreateRotation(ReflectionGeometry.VisualRotation(text) * Math.PI / 180) *
            Matrix.CreateTranslation(text.PositionX, text.PositionY) *
            new Matrix(transform.A,transform.B,transform.C,transform.D,transform.E,transform.F);
        var world = _ink.Select(geometry =>
        {
            var placed = new GeometryGroup { Transform = new MatrixTransform(matrix) };
            placed.Children.Add(geometry);
            return placed;
        }).ToArray();
        var p = new Avalonia.Point(point.X, point.Y);
        if (world.Any(geometry => geometry.FillContains(p))) return 0;
        bool Within(double radius) => world.Any(geometry =>
            geometry.StrokeContains(new Pen(Brushes.Black, radius * 2, lineJoin: PenLineJoin.Round), p));
        var hi = 1d;
        while (hi < 1048576 && !Within(hi)) hi *= 2;
        if (!Within(hi)) return double.PositiveInfinity;
        var lo = 0d;
        for (var i = 0; i < 32; i++)
        {
            var mid = (lo + hi) / 2;
            if (Within(mid)) hi = mid; else lo = mid;
        }
        return hi;
    }
}
