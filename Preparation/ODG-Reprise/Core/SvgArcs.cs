// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace OpenDarkLivery.Candidate.Core;

public static partial class SvgParser
{
    // SVG flags are single characters, including compact forms such as A10 10 0 0110 20.
    private static bool ArcFlag(string[] tokens, ref int index, out bool flag)
    {
        flag = false;
        if (index >= tokens.Length || tokens[index][0] is not ('0' or '1')) return false;
        flag = tokens[index][0] == '1';
        if (tokens[index].Length == 1) index++; else tokens[index] = tokens[index][1..];
        return true;
    }

    private static void AppendArc(PathData path, Matrix matrix, Point from, Point to,
        double rx, double ry, double rotation, bool large, bool sweep)
    {
        if (from.Equals(to)) return; // Identical endpoints omit the arc (SVG implementation notes).
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        if (rx == 0 || ry == 0) { path.Line(matrix.Apply(to)); return; }
        var phi = rotation % 360 * Math.PI / 180; var cos = Math.Cos(phi); var sin = Math.Sin(phi);
        var dx = (from.X - to.X) / 2; var dy = (from.Y - to.Y) / 2;
        var x = cos * dx + sin * dy; var y = -sin * dx + cos * dy;
        var ratio = x * x / (rx * rx) + y * y / (ry * ry);
        if (ratio > 1) { var scale = Math.Sqrt(ratio); rx *= scale; ry *= scale; }
        var u = x / rx; var v = y / ry; var norm = u * u + v * v;
        var factor = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, (1 - norm) / norm));
        var cx = factor * rx * v; var cy = -factor * ry * u;
        var center = new Point(cos * cx - sin * cy + (from.X + to.X) / 2,
            sin * cx + cos * cy + (from.Y + to.Y) / 2);
        var begin = Math.Atan2((y - cy) / ry, (x - cx) / rx);
        var end = Math.Atan2((-y - cy) / ry, (-x - cx) / rx);
        var angle = end - begin;
        if (sweep && angle < 0) angle += Math.Tau;
        if (!sweep && angle > 0) angle -= Math.Tau;
        // Cubic Hermite interpolation: ||error|| <= max||f''''|| * h^4 / 384.
        // The Frobenius norm bounds the transformed ellipse radius. Error <= 0.001 mm,
        // with cubic segments (not a polygonal approximation), including affine parents.
        var radius = Math.Max(rx, ry) * Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B + matrix.C * matrix.C + matrix.D * matrix.D);
        var step = Math.Min(Math.PI / 2, Math.Pow(.001 * 384 / Math.Max(radius, 1e-15), .25));
        var segments = Math.Ceiling(Math.Abs(angle) / step);
        if (!double.IsFinite(radius) || !double.IsFinite(segments) || segments > 4096) throw new SvgLimitException("Arc SVG hors limites géométriques.");
        var count = Math.Max(1, (int)segments);
        Point Position(double t) => new(center.X + cos * rx * Math.Cos(t) - sin * ry * Math.Sin(t),
            center.Y + sin * rx * Math.Cos(t) + cos * ry * Math.Sin(t));
        Point Derivative(double t) => new(-cos * rx * Math.Sin(t) - sin * ry * Math.Cos(t),
            -sin * rx * Math.Sin(t) + cos * ry * Math.Cos(t));
        var h = angle / count;
        for (var i = 0; i < count; i++)
        {
            var a = begin + i * h; var b = a + h;
            var p = i == 0 ? from : Position(a); var q = i == count - 1 ? to : Position(b);
            var da = Derivative(a); var db = Derivative(b);
            path.Cubic(matrix.Apply(p.X + h * da.X / 3, p.Y + h * da.Y / 3),
                matrix.Apply(q.X - h * db.X / 3, q.Y - h * db.Y / 3), matrix.Apply(q));
        }
    }
}
