// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

public sealed class BooleanGeometryException : Exception
{
    public BooleanGeometryException(string message, IReadOnlyList<IShape>? objects = null) : base(message)
        => Objects = objects ?? Array.Empty<IShape>();
    public IReadOnlyList<IShape> Objects { get; }
}

public sealed record BooleanGeometryResult(IShape? Shape, IShape? A, IShape? B, IShape? Affected,
    bool NoEffect, string Message)
{
    // A multistyle result may be grouped; the area preview remains a single silhouette.
    public IShape? PreviewShape { get; init; }
    public bool IsEmpty => Shape == null;
    public bool CanApply => !IsEmpty && !NoEffect;
}

/// <summary>
/// Skia PathOps on temporary paths, in document mm. Cubics are never flattened.
/// A shared local origin limits float coordinate rounding to less than 0.00025 mm
/// per coordinate (4096 mm maximum local magnitude). Larger spans are rejected.
/// Rounded path corners use cubic arcs of at most 22.5 degrees.
/// </summary>
public static partial class BooleanGeometry
{
    public static string Name(BooleanOperation operation) => operation switch
    {
        BooleanOperation.Union => "Union", BooleanOperation.Difference => "Différence A − B",
        BooleanOperation.Intersection => "Intersection", BooleanOperation.Xor => "Exclusion (XOR)",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    public static void ValidateSelection(IDocument document, IReadOnlyList<IShape> shapes)
    {
        if (shapes.Any(s => s is LinkedCloneShape || LinkedCloneService.HasClones(document, s)))
            throw new BooleanGeometryException("Rompre les liens de clonage avant une opération booléenne.");
        if (shapes.Count != 2 || ReferenceEquals(shapes[0], shapes[1]))
            throw new BooleanGeometryException("Sélectionnez deux formes pour cette opération.");
        var locations = shapes.Select(s => DocumentHierarchyLocator.Find(document, s)).ToArray();
        if (locations.Any(l => l == null)) throw new BooleanGeometryException("Un objet n’appartient plus au document.");
        if (ReferenceEquals(locations[0]!.Layer, locations[1]!.Layer) &&
            !ReferenceEquals(locations[0]!.ParentGroup, locations[1]!.ParentGroup))
            throw new BooleanGeometryException("Les objets doivent appartenir au même groupe ou conteneur pour cette opération.");
        if (shapes.Any(s => !ShapeEditPolicy.CanEdit(document, s, ShapeEditingLocks.All) || !s.IsVisible) || locations.Any(l => l!.IsEffectivelyLocked ||
            !l.Layer.IsVisible || l.Ancestors.Any(g => !g.IsVisible)))
            throw new BooleanGeometryException("Cette opération nécessite deux objets visibles et déverrouillés.");
        if (shapes.Any(s => s.VisualStyle.StainedGlass != null)) throw new BooleanGeometryException("Le Mode Vitrail doit être développé en chemins avant une opération booléenne. Cette conversion sera proposée ultérieurement.");
        var open = shapes.Where(s => ShapeAreaGeometry.Topology(s) == ShapeTopology.Open).ToArray();
        if (open.Length > 0)
            throw new BooleanGeometryException($"Cette opération nécessite des formes fermées.\n{open.Length} chemin(s) ouvert(s) : {string.Join(", ", open.Select(s => s.Name))}.", open);
        var invalid = shapes.Where(s => s is not ITextShape && !IsClosedPathGroup(s) && ShapeAreaGeometry.Topology(s) != ShapeTopology.Closed).ToArray();
        if (invalid.Length > 0) throw new BooleanGeometryException("Ces objets ne possèdent pas de géométrie d’aire compatible.", invalid);
    }

    // Input objects must be detached snapshots when this runs on a worker thread.
    public static BooleanGeometryResult Calculate(IShape a, IShape b, BooleanOperation operation,
        Func<ITextShape, IReadOnlyList<IShape>> textConverter)
    {
        if(a.VisualStyle.StainedGlass!=null||b.VisualStyle.StainedGlass!=null)
            throw new BooleanGeometryException("Le Mode Vitrail doit être développé en chemins avant une opération booléenne. Cette conversion sera proposée ultérieurement.");
        try
        {
            if (a is IGroupShape || b is IGroupShape) return CalculateVectorGroups(a, b, operation, textConverter);
            var ca = Prepare(a, textConverter); var cb = Prepare(b, textConverter);
            var points = ca.Concat(cb).SelectMany(group => group.Contours.SelectMany(p => p.Nodes.Select(n => n.Position)
                .Concat(p.Segments.OfType<PathCubicBezierSegment>().SelectMany(s => new[] { s.Control1, s.Control2 })))
                .Select(group.ToDocument.Apply)).ToArray();
            if (points.Length == 0 || points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
                throw new BooleanGeometryException("Géométrie invalide : vérifiez les contours des objets.");
            var origin = new Point(points.Min(p => p.X) / 2 + points.Max(p => p.X) / 2,
                points.Min(p => p.Y) / 2 + points.Max(p => p.Y) / 2);
            using var pa = BuildOperand(ca, origin, ShapeAreaGeometry.IsEvenOdd(a));
            using var pb = BuildOperand(cb, origin, ShapeAreaGeometry.IsEvenOdd(b));
            using var areaA = new SKPath(); using var areaB = new SKPath();
            if (!pa.Simplify(areaA) || !pb.Simplify(areaB) || areaA.IsEmpty || areaB.IsEmpty ||
                areaA.TightBounds.Width <= 0 || areaA.TightBounds.Height <= 0 || areaB.TightBounds.Width <= 0 || areaB.TightBounds.Height <= 0)
                throw new BooleanGeometryException("Géométrie invalide : un objet ne contient aucune aire fermée.");
            using var result = new SKPath(); using var affected = new SKPath();
            var op = operation switch
            {
                BooleanOperation.Union => SKPathOp.Union, BooleanOperation.Difference => SKPathOp.Difference,
                BooleanOperation.Intersection => SKPathOp.Intersect, BooleanOperation.Xor => SKPathOp.Xor,
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            if (!pa.Op(pb, op, result) || !pa.Op(pb, SKPathOp.Intersect, affected))
                throw new BooleanGeometryException("Le calcul n’a pas abouti. Vérifiez la géométrie des objets.");
            var noEffect = operation == BooleanOperation.Difference && affected.IsEmpty;
            var shape = ReadResult(result, origin, a);
            return new(shape, ReadResult(pa, origin, a), ReadResult(pb, origin, b), ReadResult(affected, origin, a), noEffect,
                shape == null ? "Résultat vide : aucune aire ne sera conservée. Application désactivée ; les sources restent intactes."
                : noEffect ? "Aucune intersection : B ne retire aucune aire de A. Cette différence est sans effet."
                : affected.IsEmpty ? "Les formes ne se touchent pas : le résultat conserve des îlots distincts."
                : operation == BooleanOperation.Difference ? "B retire son empreinte de A. La zone commune sera retirée."
                : "Le contour accentué représente le résultat après application.");
        }
        catch (BooleanGeometryException) { throw; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        { throw new BooleanGeometryException("Géométrie invalide ou non convertible. Vérifiez les contours et le contenu du texte."); }
    }

    private sealed record OperandContours(ITypedPathShape[] Contours, DocumentAffine ToDocument);

    private static OperandContours[] Prepare(IShape source, Func<ITextShape, IReadOnlyList<IShape>> convert)
    {
        var shapes = source is ITextShape text ? convert(text) : new[] { source };
        var result = new List<OperandContours>();
        // Primitive/text conversion and typed paths provide native contours. Keep the
        // source's document frame explicitly: conversion does not carry that matrix.
        var toDocument = AffineGeometry.EffectiveTransform(source);
        foreach (var shape in shapes)
        {
            if (ShapeAreaGeometry.Topology(shape) != ShapeTopology.Closed)
                throw new BooleanGeometryException("Cette opération nécessite des formes fermées.", new[] { source });
            var path = ShapeAreaGeometry.NativePath(shape);
            result.Add(new(path is CompoundPathShape compound ? compound.Contours.ToArray() : new[] { path }, toDocument));
        }
        if (result.Count == 0) throw new BooleanGeometryException("Cet objet ne contient aucune aire convertible.");
        return result.ToArray();
    }

    private static SKPath BuildOperand(OperandContours[] groups, Point origin, bool evenOdd)
    {
        var result = BuildPath(groups[0].Contours, origin, groups[0].ToDocument);
        if (evenOdd) result.FillType = SKPathFillType.EvenOdd;
        try
        {
            // Text converter decorations are independent filled objects. Union them
            // as areas so an opposite glyph winding cannot cancel a highlight.
            foreach (var group in groups.Skip(1))
            {
                using var piece = BuildPath(group.Contours, origin, group.ToDocument); var union = new SKPath();
                if (!result.Op(piece, SKPathOp.Union, union))
                { union.Dispose(); throw new BooleanGeometryException("Le texte ne peut pas être converti en aire."); }
                result.Dispose(); result = union;
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    internal static SKPath BuildPath(IEnumerable<ITypedPathShape> contours, Point origin)
        => BuildPath(contours, origin, DocumentAffine.Identity);

    private static SKPath BuildPath(IEnumerable<ITypedPathShape> contours, Point origin, DocumentAffine toDocument)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        SKPoint P(Point p)
        {
            // Apply once to endpoints, cubic controls and rounded-corner cubics,
            // before the precision origin. ReadResult restores document coordinates.
            p = toDocument.Apply(p);
            var x = p.X - origin.X; var y = p.Y - origin.Y;
            if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 4096 || Math.Abs(y) > 4096)
                throw new BooleanGeometryException("La géométrie dépasse la plage de précision du moteur (8192 mm). Réduisez l’étendue des objets.");
            return new((float)x, (float)y);
        }
        try
        {
            foreach (var contour in contours)
            {
                if (!contour.IsClosed || contour.Nodes.Count < 2 || contour.Segments.Count != contour.Nodes.Count)
                    throw new BooleanGeometryException("Géométrie invalide : contour fermé incomplet.");
                var corners = contour.RoundedGeometry.Corners;
                path.MoveTo(P(corners[0].TangentOut));
                for (var i = 0; i < corners.Count; i++)
                {
                    var next = (i + 1) % corners.Count; var corner = corners[next];
                    if (contour.Segments[i] is PathCubicBezierSegment cubic)
                        path.CubicTo(P(cubic.Control1), P(cubic.Control2), P(corner.TangentIn));
                    else path.LineTo(P(corner.TangentIn));
                    if (corner.Radius <= GeometryConstants.Tolerance) continue;
                    var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(corner.SweepAngle) / (Math.PI / 8)));
                    for (var j = 0; j < count; j++)
                    {
                        var start = corner.StartAngle + corner.SweepAngle * j / count;
                        var end = corner.StartAngle + corner.SweepAngle * (j + 1) / count;
                        var alpha = 4d / 3 * Math.Tan((end - start) / 4);
                        var c1 = new Point(corner.Center.X + corner.Radius * (Math.Cos(start) - alpha * Math.Sin(start)),
                            corner.Center.Y + corner.Radius * (Math.Sin(start) + alpha * Math.Cos(start)));
                        var c2 = new Point(corner.Center.X + corner.Radius * (Math.Cos(end) + alpha * Math.Sin(end)),
                            corner.Center.Y + corner.Radius * (Math.Sin(end) - alpha * Math.Cos(end)));
                        var point = j == count - 1 ? corner.TangentOut : new Point(corner.Center.X + corner.Radius * Math.Cos(end), corner.Center.Y + corner.Radius * Math.Sin(end));
                        path.CubicTo(P(c1), P(c2), P(point));
                    }
                }
                path.Close();
            }
            return path;
        }
        catch { path.Dispose(); throw; }
    }

    internal static IShape? ReadResult(SKPath path, Point origin, IShape styleSource)
    {
        if (path.IsEmpty) return null;
        using var winding = ToCoreWinding(path);
        var contours = new List<ITypedPathShape>(); var nodes = new List<PathNode>(); var segments = new List<IPathSegment>();
        Point P(SKPoint p) => new(p.X + origin.X, p.Y + origin.Y);
        void Finish()
        {
            if (nodes.Count >= 2 && segments.Count > 0)
            {
                if (nodes[^1].Position.Equals(nodes[0].Position))
                {
                    var last = segments[^1];
                    segments[^1] = last is PathCubicBezierSegment c ? c with { EndNodeId = nodes[0].Id }
                        : ((PathLineSegment)last) with { EndNodeId = nodes[0].Id };
                    nodes.RemoveAt(nodes.Count - 1);
                }
                else segments.Add(new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, nodes[0].Id));
                if (nodes.Count >= 2) contours.Add(new PathShape(nodes, segments, true, new StrokeStyle()));
            }
            nodes = new(); segments = new();
        }
        using var iterator = winding.CreateRawIterator(); var points = new SKPoint[4];
        while (true)
        {
            var verb = iterator.Next(points);
            if (verb == SKPathVerb.Done) { Finish(); break; }
            if (verb == SKPathVerb.Move) { Finish(); nodes.Add(new PathNode(P(points[0]))); continue; }
            if (verb == SKPathVerb.Close) { Finish(); continue; }
            if (verb == SKPathVerb.Conic) throw new BooleanGeometryException("Le résultat contient une courbe rationnelle non prise en charge.");
            if (nodes.Count == 0) throw new BooleanGeometryException("Le résultat contient un contour invalide.");
            var end = P(verb == SKPathVerb.Cubic ? points[3] : verb == SKPathVerb.Quad ? points[2] : points[1]);
            var node = new PathNode(end);
            if (verb == SKPathVerb.Cubic) segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, node.Id, P(points[1]), P(points[2])));
            else if (verb == SKPathVerb.Quad)
            {
                var start = nodes[^1].Position; var control = P(points[1]);
                segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), nodes[^1].Id, node.Id,
                    new Point(start.X + (control.X - start.X) * 2 / 3, start.Y + (control.Y - start.Y) * 2 / 3),
                    new Point(end.X + (control.X - end.X) * 2 / 3, end.Y + (control.Y - end.Y) * 2 / 3)));
            }
            else segments.Add(new PathLineSegment(Guid.NewGuid(), nodes[^1].Id, node.Id));
            nodes.Add(node);
        }
        if (contours.Count == 0) return null;
        // Verify the native even-odd -> non-zero conversion before adapting to Core.
        using var discrepancy = new SKPath();
        if (!path.Op(winding, SKPathOp.Xor, discrepancy) || !discrepancy.IsEmpty)
            throw new BooleanGeometryException("La topologie du résultat ne peut pas être représentée fidèlement.");
        IShape result = contours.Count == 1 ? (IShape)contours[0] : new CompoundPathShape(contours);
        result.Name = styleSource.Name + " — booléen";
        result.VisualStyle.FillEnabled = styleSource.VisualStyle.FillEnabled;
        result.VisualStyle.FillColor = styleSource.VisualStyle.FillColor;result.VisualStyle.FillKey=styleSource.VisualStyle.FillKey; result.VisualStyle.FillGradient = styleSource.VisualStyle.FillGradient;
        result.VisualStyle.Opacity = styleSource.VisualStyle.Opacity;
        result.VisualStyle.Stroke = styleSource.VisualStyle.Stroke.Clone();
        return result;
    }

    // Skia's AsWinding can leave touching contours with the same orientation (XOR).
    // Classify whole contours by native area subtraction, not a point/bounds guess.
    // Only PathOps' non-overlapping output needs this even-odd -> non-zero adapter.
    private static SKPath ToCoreWinding(SKPath source)
    {
        if (source.FillType == SKPathFillType.Winding) return new SKPath(source);
        var contours = new List<(SKPath Path, double Area)>();
        SKPath? current = null; double area = 0; SKPoint first = default, last = default;
        void Finish()
        {
            if (current == null) return;
            area += ((double)last.X * first.Y - (double)last.Y * first.X) / 2;
            current.Close(); contours.Add((current, area)); current = null; area = 0;
        }
        try
        {
            using var iterator = source.CreateRawIterator(); var p = new SKPoint[4];
            while (true)
            {
                var verb = iterator.Next(p);
                if (verb == SKPathVerb.Done) { Finish(); break; }
                if (verb == SKPathVerb.Move) { Finish(); current = new SKPath(); first = last = p[0]; current.MoveTo(first); continue; }
                if (verb == SKPathVerb.Close) { Finish(); continue; }
                if (current == null) throw new BooleanGeometryException("Contour booléen invalide.");
                if (verb == SKPathVerb.Line)
                {
                    current.LineTo(p[1]); area += ((double)p[0].X * p[1].Y - (double)p[0].Y * p[1].X) / 2; last = p[1];
                }
                else if (verb is SKPathVerb.Quad or SKPathVerb.Cubic)
                {
                    if (verb == SKPathVerb.Quad) { current.QuadTo(p[1], p[2]); last = p[2]; }
                    else { current.CubicTo(p[1], p[2], p[3]); last = p[3]; }
                    area += CurveArea(p, verb == SKPathVerb.Quad);
                }
                else throw new BooleanGeometryException("Le résultat contient une courbe rationnelle non prise en charge.");
            }
            var result = new SKPath { FillType = SKPathFillType.Winding };
            try
            {
                for (var i = 0; i < contours.Count; i++)
                {
                    var depth = 0;
                    for (var j = 0; j < contours.Count; j++)
                    {
                        if (i == j || Math.Abs(contours[j].Area) <= Math.Abs(contours[i].Area)) continue;
                        using var outside = new SKPath();
                        if (!contours[i].Path.Op(contours[j].Path, SKPathOp.Difference, outside))
                            throw new BooleanGeometryException("La hiérarchie des contours n’a pas pu être calculée.");
                        if (outside.IsEmpty) depth++;
                    }
                    if ((contours[i].Area > 0) == (depth % 2 == 0)) result.AddPath(contours[i].Path);
                    else result.AddPathReverse(contours[i].Path);
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        finally { current?.Dispose(); foreach (var contour in contours) contour.Path.Dispose(); }
    }

    // Three-point Gauss-Legendre integrates x*y' - y*x' exactly for a cubic
    // (degree <= 5). Used for orientation only; no flattening or screen tolerance.
    private static double CurveArea(SKPoint[] p, bool quadratic)
    {
        double sum = 0; var root = Math.Sqrt(3d / 5);
        foreach (var (t, weight) in new[] { ((1 - root) / 2, 5d / 18), (.5, 4d / 9), ((1 + root) / 2, 5d / 18) })
        {
            var u = 1 - t; double x, y, dx, dy;
            if (quadratic)
            {
                x = u * u * p[0].X + 2 * u * t * p[1].X + t * t * p[2].X;
                y = u * u * p[0].Y + 2 * u * t * p[1].Y + t * t * p[2].Y;
                dx = 2 * (u * (p[1].X - p[0].X) + t * (p[2].X - p[1].X));
                dy = 2 * (u * (p[1].Y - p[0].Y) + t * (p[2].Y - p[1].Y));
            }
            else
            {
                x = u * u * u * p[0].X + 3 * u * u * t * p[1].X + 3 * u * t * t * p[2].X + t * t * t * p[3].X;
                y = u * u * u * p[0].Y + 3 * u * u * t * p[1].Y + 3 * u * t * t * p[2].Y + t * t * t * p[3].Y;
                dx = 3 * (u * u * (p[1].X - p[0].X) + 2 * u * t * (p[2].X - p[1].X) + t * t * (p[3].X - p[2].X));
                dy = 3 * (u * u * (p[1].Y - p[0].Y) + 2 * u * t * (p[2].Y - p[1].Y) + t * t * (p[3].Y - p[2].Y));
            }
            sum += weight * (x * dy - y * dx) / 2;
        }
        return sum;
    }
}
