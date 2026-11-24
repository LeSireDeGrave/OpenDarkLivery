// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public readonly record struct RoundedCorner(
    Point TangentIn, Point TangentOut, Point Center, double Radius, double StartAngle, double SweepAngle,
    CornerProfile Profile = CornerProfile.Rounded);

/// <summary>
/// Contour métier dérivé composé de segments et d'arcs circulaires. Les profils
/// <see cref="CornerProfile.Rounded"/> sont des congés tangents. Les profils
/// <see cref="CornerProfile.InvertedRounded"/> sont des encoches circulaires
/// locales : ils ne revendiquent pas la tangence d'un congé classique.
/// </summary>
public sealed class RoundedPolygonGeometry
{
    public RoundedPolygonGeometry(IReadOnlyList<RoundedCorner> corners) => Corners = corners;
    public IReadOnlyList<RoundedCorner> Corners { get; }

    public IReadOnlyList<Point> Tessellate(double maxChordError = 0.001)
    {
        if (!double.IsFinite(maxChordError) || maxChordError <= 0) throw new ArgumentOutOfRangeException(nameof(maxChordError));
        var result = new List<Point>();
        foreach (var corner in Corners)
        {
            if (result.Count == 0 || result[^1].DistanceTo(corner.TangentIn) > GeometryConstants.Tolerance)
                result.Add(corner.TangentIn);
            if (corner.Radius <= GeometryConstants.Tolerance)
            {
                result.Add(corner.TangentOut);
                continue;
            }
            var maxStep = 2 * Math.Acos(Math.Clamp(1 - maxChordError / corner.Radius, -1, 1));
            var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(corner.SweepAngle) / maxStep));
            for (var step = 1; step <= count; step++)
            {
                var angle = corner.StartAngle + corner.SweepAngle * step / count;
                result.Add(new Point(corner.Center.X + corner.Radius * Math.Cos(angle),
                    corner.Center.Y + corner.Radius * Math.Sin(angle)));
            }
        }
        return result;
    }
}

public static class RoundedCornerGeometry
{
    public static RoundedPolygonGeometry Create(IReadOnlyList<Point> vertices, IReadOnlyList<double> requestedRadii)
        => Create(vertices, requestedRadii, Enumerable.Repeat(CornerProfile.Rounded, vertices.Count).ToArray());

    public static RoundedPolygonGeometry Create(IReadOnlyList<Point> vertices, IReadOnlyList<double> requestedRadii,
        IReadOnlyList<CornerProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(requestedRadii);
        if (vertices.Count < 3 || requestedRadii.Count != vertices.Count || profiles.Count != vertices.Count) throw new ArgumentException("Contour invalide.");
        var count = vertices.Count;
        var tangents = new double[count];
        var halfAngles = new double[count];
        var previousUnits = new Point[count];
        var nextUnits = new Point[count];
        var validCorners = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var radius = requestedRadii[i];
            if (!double.IsFinite(radius) || radius < 0 || !Enum.IsDefined(profiles[i])) throw new ArgumentOutOfRangeException(nameof(requestedRadii));
            if (!TryUnit(vertices[(i - 1 + count) % count], vertices[i], out var uPrev) ||
                !TryUnit(vertices[(i + 1) % count], vertices[i], out var uNext))
                continue;
            previousUnits[i] = uPrev;
            nextUnits[i] = uNext;
            validCorners[i] = true;
            var half = Math.Acos(Math.Clamp(uPrev.X * uNext.X + uPrev.Y * uNext.Y, -1, 1)) / 2;
            halfAngles[i] = half;
            tangents[i] = profiles[i] switch
            {
                CornerProfile.Sharp => 0,
                CornerProfile.InvertedRounded => radius,
                _ => half <= 1e-9 ? 0 : radius / Math.Tan(half)
            };
        }
        // Clamp simultané et indépendant de l'ordre : chaque sommet reçoit le
        // minimum des facteurs imposés par ses deux arêtes adjacentes.
        var factors = Enumerable.Repeat(1d, count).ToArray();
        for (var i = 0; i < count; i++)
        {
            var next = (i + 1) % count;
            var sum = tangents[i] + tangents[next];
            if (sum <= 0) continue;
            var factor = Math.Min(1, vertices[i].DistanceTo(vertices[next]) / sum);
            factors[i] = Math.Min(factors[i], factor);
            factors[next] = Math.Min(factors[next], factor);
        }
        var corners = new RoundedCorner[count];
        for (var i = 0; i < count; i++)
        {
            var vertex = vertices[i];
            if (!validCorners[i])
            {
                corners[i] = Sharp(vertex);
                continue;
            }
            var prevUnit = previousUnits[i];
            var nextUnit = nextUnits[i];
            var distance = tangents[i] * factors[i];
            var radius = profiles[i] == CornerProfile.InvertedRounded
                ? distance
                : distance * Math.Tan(halfAngles[i]);
            var tangentIn = new Point(vertex.X + prevUnit.X * distance, vertex.Y + prevUnit.Y * distance);
            var tangentOut = new Point(vertex.X + nextUnit.X * distance, vertex.Y + nextUnit.Y * distance);
            if (radius <= GeometryConstants.Tolerance)
            {
                corners[i] = Sharp(vertex);
                continue;
            }
            if (profiles[i] == CornerProfile.InvertedRounded)
            {
                // Encoche circulaire locale. B reste le sommet logique et le
                // centre du cercle. Les raccords restent sur [B,A] et [B,C],
                // à une distance égale, clampée conjointement sur les arêtes.
                // Le sweep signé est l'arc mineur ordonné de BA vers BC : sa
                // valeur reste donc dans [-pi, pi] et ne peut former de boucle.
                var notchStart = Math.Atan2(tangentIn.Y - vertex.Y, tangentIn.X - vertex.X);
                var dot = prevUnit.X * nextUnit.X + prevUnit.Y * nextUnit.Y;
                var notchCross = prevUnit.X * nextUnit.Y - prevUnit.Y * nextUnit.X;
                var notchSweep = Math.Atan2(notchCross, Math.Clamp(dot, -1, 1));
                corners[i] = new RoundedCorner(tangentIn, tangentOut, vertex, radius, notchStart, notchSweep,
                    CornerProfile.InvertedRounded);
                continue;
            }

            if (!TryUnit(new Point(prevUnit.X + nextUnit.X, prevUnit.Y + nextUnit.Y), default, out var bisector))
            {
                corners[i] = Sharp(vertex);
                continue;
            }
            var centerDistance = radius / Math.Sin(halfAngles[i]);
            var center = new Point(vertex.X + bisector.X * centerDistance, vertex.Y + bisector.Y * centerDistance);
            var start = Math.Atan2(tangentIn.Y - center.Y, tangentIn.X - center.X);
            var end = Math.Atan2(tangentOut.Y - center.Y, tangentOut.X - center.X);
            var cross = (tangentIn.X - center.X) * (tangentOut.Y - center.Y) -
                (tangentIn.Y - center.Y) * (tangentOut.X - center.X);
            var sweep = NormalizeSweep(end - start, cross >= 0);
            corners[i] = new RoundedCorner(tangentIn, tangentOut, center, radius, start, sweep, profiles[i]);
        }
        return new RoundedPolygonGeometry(corners);
    }

    private static RoundedCorner Sharp(Point vertex) =>
        new(vertex, vertex, vertex, 0, 0, 0, CornerProfile.Sharp);

    private static bool TryUnit(Point target, Point origin, out Point unit)
    {
        var x = target.X - origin.X; var y = target.Y - origin.Y;
        var length = Math.Sqrt(x * x + y * y);
        if (!double.IsFinite(length) || length <= GeometryConstants.Tolerance)
        {
            unit = default;
            return false;
        }
        unit = new Point(x / length, y / length);
        return true;
    }

    private static double NormalizeSweep(double value, bool positive)
    {
        if (positive) { while (value < 0) value += 2 * Math.PI; }
        else { while (value > 0) value -= 2 * Math.PI; }
        return value;
    }
}
