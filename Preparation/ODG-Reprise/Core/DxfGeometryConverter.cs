// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using ACadSharp.Entities;
using CSMath;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

internal sealed class DxfGeometryConverter(double scale, Action<string>? warn = null)
{
    internal double TransformScale { get; set; } = 1;
    // Cubic Hermite arc interpolation: Euclidean error <= sqrt(2)*R*h^4/384.
    // Bound uses physical millimetres, not zoom or tessellation pixels.
    public const double CurveToleranceMm = .001;
    private int _points;
    private Point Map(double x, double y)
    {
        x *= scale; y *= -scale; // WCS Y up -> ODG Y down, once, around the unchanged origin.
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Max(Math.Abs(x), Math.Abs(y)) > ProjectPersistenceLimits.MaxCoordinateMagnitude)
            throw new DxfImportException("Coordonnée DXF invalide ou excessive.");
        if (++_points > ProjectPersistenceLimits.MaxTotalPoints) throw new DxfImportException("Trop de points DXF.");
        return new(x, y);
    }
    private Point Map(XYZ p) { if (!double.IsFinite(p.Z) || Math.Abs(p.Z) > 1e-8) throw new DxfImportException("Géométrie DXF 3D hors du plan XY non prise en charge."); return Map(p.X, p.Y); }
    private static void Plane(XYZ normal, double elevation = 0, double thickness = 0)
    {
        if (!double.IsFinite(normal.X + normal.Y + normal.Z + elevation + thickness) || Math.Abs(normal.X) > 1e-8 || Math.Abs(normal.Y) > 1e-8 || Math.Abs(normal.Z - 1) > 1e-8 || Math.Abs(elevation) > 1e-8 || Math.Abs(thickness) > 1e-8)
            throw new DxfImportException("Plan OCS ou épaisseur DXF non représentable en 2D ; aucune projection silencieuse.");
    }
    internal IReadOnlyList<IShape>? Convert(Entity entity)
    {
        switch (entity)
        {
            case TextEntity text:
                Plane(text.Normal, text.InsertPoint.Z, text.Thickness);
                return new IShape[] { DxfTextConversion.Text(text, scale, Map, warn) };
            case MText text:
                Plane(text.Normal, text.InsertPoint.Z);
                return new IShape[] { DxfTextConversion.MultiLine(text, scale, Map, warn) };
            case Hatch hatch:
                Plane(hatch.Normal, hatch.Elevation);
                warn?.Invoke("HATCH : frontières importées en contours ; pattern et sémantique de remplissage non conservés.");
                return HatchContours(hatch);
            case Line line:
                Plane(line.Normal, thickness: line.Thickness);
                return new IShape[] { BuildLines(new[] { Map(line.StartPoint), Map(line.EndPoint) }, false) };
            case Arc arc:
                Plane(arc.Normal, arc.Center.Z, arc.Thickness);
                var arcSweep = arc.EndAngle - arc.StartAngle; if (arcSweep <= 0) arcSweep += 2 * Math.PI;
                return new IShape[] { ArcPath(arc.Center.X, arc.Center.Y, arc.Radius, arc.Radius, 0, arc.StartAngle, arcSweep) };
            case Circle circle:
                Plane(circle.Normal, circle.Center.Z, circle.Thickness);
                return new IShape[] { new EllipseShape(ShapeType.Circle, Map(circle.Center), 2 * circle.Radius * scale, 2 * circle.Radius * scale) };
            case Ellipse ellipse:
                Plane(ellipse.Normal, ellipse.Center.Z, ellipse.Thickness);
                var axis = ellipse.MajorAxisEndPoint;
                if (Math.Abs(axis.Z) > 1e-8) throw new DxfImportException("Ellipse DXF hors du plan XY.");
                var radius = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
                var rotation = Math.Atan2(axis.Y, axis.X);
                if (ellipse.IsFullEllipse) return new IShape[] { new EllipseShape(ShapeType.Ellipse, Map(ellipse.Center), 2 * radius * scale,
                    2 * radius * ellipse.RadiusRatio * scale, rotationDegrees: -rotation * 180 / Math.PI) };
                var sweep = ellipse.EndParameter - ellipse.StartParameter; if (sweep <= 0) sweep += 2 * Math.PI;
                return new IShape[] { ArcPath(ellipse.Center.X, ellipse.Center.Y, radius, radius * ellipse.RadiusRatio, rotation, ellipse.StartParameter, sweep) };
            case LwPolyline poly:
                Plane(poly.Normal, poly.Elevation, poly.Thickness);
                if (poly.Vertices.Any(v => v.StartWidth != 0 || v.EndWidth != 0)) throw new DxfImportException("Largeur variable de polyligne DXF non prise en charge.");
                return new IShape[] { Polyline(poly.Vertices.Select(v => (v.Location.X, v.Location.Y, v.Bulge)).ToArray(), poly.IsClosed) };
            case Polyline2D poly:
                Plane(poly.Normal, poly.Elevation, poly.Thickness);
                if (poly.StartWidth != 0 || poly.EndWidth != 0 || poly.Vertices.Any(v => v.StartWidth != 0 || v.EndWidth != 0) || ((int)poly.Flags & 6) != 0)
                    throw new DxfImportException("Polyligne DXF lissée ou avec largeur non prise en charge.");
                return new IShape[] { Polyline(poly.Vertices.Select(v => (v.Location.X, v.Location.Y, v.Bulge)).ToArray(), poly.IsClosed) };
            case Polyline3D poly:
                return new IShape[] { BuildLines(poly.Vertices.Select(v => Map(v.Location)).ToArray(), poly.IsClosed) };
            case Spline spline: return new IShape[] { Spline(spline) };
            default: return null;
        }
    }
    private static PathShape BuildLines(Point[] points, bool closed)
    {
        if (points.Length < 2) throw new DxfImportException("Polyligne DXF sans segment.");
        var nodes = points.Select(p => new PathNode(p)).ToArray();
        var segments = Enumerable.Range(0, closed ? nodes.Length : nodes.Length - 1)
            .Select(i => (IPathSegment)new PathLineSegment(Guid.NewGuid(), nodes[i].Id, nodes[(i + 1) % nodes.Length].Id)).ToArray();
        return new(nodes, segments, closed, new StrokeStyle());
    }
    private PathShape Polyline((double X, double Y, double Bulge)[] vertices, bool closed)
    {
        if (vertices.Length < 2) throw new DxfImportException("Polyligne DXF sans segment.");
        var builder = new Builder(Map(vertices[0].X, vertices[0].Y));
        for (var i = 0; i < (closed ? vertices.Length : vertices.Length - 1); i++)
        {
            var a = vertices[i]; var b = vertices[(i + 1) % vertices.Length];
            if (!double.IsFinite(a.Bulge)) throw new DxfImportException("Bulge DXF invalide.");
            if (a.Bulge == 0) { builder.Line(Map(b.X, b.Y)); continue; }
            var dx = b.X - a.X; var dy = b.Y - a.Y; var chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord == 0) throw new DxfImportException("Arc bulge DXF sans corde.");
            if (Math.Abs(a.Bulge) < 1e-8)
            {
                // Same Hermite arc, evaluated from its chord to avoid cancellation at a distant centre.
                // h/(6*sin(h/2)) = (1 + (h/2)^2/6 + O(h^4))/3; omitted terms are below roundoff here.
                var half = 2 * Math.Atan(a.Bulge); var factor = (1 + half * half / 6) / 3;
                var c = Math.Cos(half); var s = Math.Sin(half);
                builder.Cubic(Map(a.X + factor * (dx * c + dy * s), a.Y + factor * (dy * c - dx * s)),
                    Map(b.X - factor * (dx * c - dy * s), b.Y - factor * (dy * c + dx * s)), Map(b.X, b.Y));
                continue;
            }
            var offset = (1 / a.Bulge - a.Bulge) / 4;
            var cx = (a.X + b.X) / 2 - dy * offset; var cy = (a.Y + b.Y) / 2 + dx * offset;
            var r = chord * (Math.Abs(a.Bulge) + 1 / Math.Abs(a.Bulge)) / 4;
            AddArc(builder, cx, cy, r, r, 0, Math.Atan2(a.Y - cy, a.X - cx), 4 * Math.Atan(a.Bulge));
        }
        return builder.Finish(closed);
    }
    private PathShape ArcPath(double cx, double cy, double rx, double ry, double rotation, double start, double sweep)
    {
        var p = EllipsePoint(cx, cy, rx, ry, rotation, start); var builder = new Builder(Map(p.X, p.Y));
        AddArc(builder, cx, cy, rx, ry, rotation, start, sweep); return builder.Finish(false);
    }
    private static (double X, double Y) EllipsePoint(double cx, double cy, double rx, double ry, double rotation, double t) =>
        (cx + rx * Math.Cos(t) * Math.Cos(rotation) - ry * Math.Sin(t) * Math.Sin(rotation),
         cy + rx * Math.Cos(t) * Math.Sin(rotation) + ry * Math.Sin(t) * Math.Cos(rotation));
    private void AddArc(Builder builder, double cx, double cy, double rx, double ry, double rotation, double start, double sweep)
    {
        if (!double.IsFinite(rx + ry + sweep) || rx <= 0 || ry <= 0 || Math.Abs(sweep) > 2 * Math.PI + 1e-8) throw new DxfImportException("Arc DXF invalide.");
        var step = Math.Min(Math.PI / 2, Math.Pow(384 * CurveToleranceMm / (Math.Sqrt(2) * Math.Max(rx, ry) * scale * TransformScale), .25));
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / step));
        if (count > GeometryConstants.MaxPoints / 3) throw new DxfImportException("Arc DXF trop complexe.");
        for (int i = 0; i < count; i++)
        {
            var a = start + sweep * i / count; var b = start + sweep * (i + 1) / count; var h = (b - a) / 3;
            var p = EllipsePoint(cx, cy, rx, ry, rotation, a); var q = EllipsePoint(cx, cy, rx, ry, rotation, b);
            var da = EllipsePoint(0, 0, rx, ry, rotation, a + Math.PI / 2); var db = EllipsePoint(0, 0, rx, ry, rotation, b + Math.PI / 2);
            builder.Cubic(Map(p.X + h * da.X, p.Y + h * da.Y), Map(q.X - h * db.X, q.Y - h * db.Y), Map(q.X, q.Y));
        }
    }
    private PathShape Spline(Spline spline)
    {
        var degree = spline.Degree; var points = spline.ControlPoints; var knots = spline.Knots;
        if (degree is < 1 or > 3 || points.Count <= degree || knots.Count != points.Count + degree + 1 || spline.Weights.Any(w => !double.IsFinite(w) || Math.Abs(w - 1) > 1e-12))
            throw new DxfImportException("SPLINE DXF : seuls les degrés 1 à 3 non rationnels avec contrôles et knots valides sont représentables dans ce lot.");
        for (int i = 0; i < knots.Count; i++) if (!double.IsFinite(knots[i]) || i > 0 && knots[i] < knots[i - 1]) throw new DxfImportException("Knots SPLINE invalides.");
        foreach (var p in points) if (!double.IsFinite(p.X + p.Y + p.Z) || Math.Abs(p.Z) > 1e-8) throw new DxfImportException("SPLINE DXF hors du plan XY ou invalide.");
        // de Boor restricted to one span: a polynomial of degree <= 3. Four samples
        // recover its cubic Bezier controls exactly (up to floating-point roundoff).
        (double X, double Y) Evaluate(int span, double t)
        {
            var d = new (double X, double Y)[degree + 1];
            for (int j = 0; j <= degree; j++) { var p = points[span - degree + j]; d[j] = (p.X, p.Y); }
            for (int r = 1; r <= degree; r++) for (int j = degree; j >= r; j--)
            {
                var index = span - degree + j; var denominator = knots[index + degree - r + 1] - knots[index];
                var alpha = denominator == 0 ? 0 : (t - knots[index]) / denominator;
                d[j] = ((1 - alpha) * d[j - 1].X + alpha * d[j].X, (1 - alpha) * d[j - 1].Y + alpha * d[j].Y);
            }
            return d[degree];
        }
        Builder? builder = null;
        for (int span = degree; span < points.Count; span++)
        {
            var a = knots[span]; var h = knots[span + 1] - a; if (h == 0) continue;
            var p = Evaluate(span, a); var u = Evaluate(span, a + h / 3); var v = Evaluate(span, a + 2 * h / 3); var q = Evaluate(span, a + h);
            var start = Map(p.X, p.Y); builder ??= new(start);
            if (builder.Last.DistanceTo(start) > 1e-7) throw new DxfImportException("SPLINE DXF discontinue : aucune liaison artificielle ajoutée.");
            builder.Cubic(Map((-5 * p.X + 18 * u.X - 9 * v.X + 2 * q.X) / 6, (-5 * p.Y + 18 * u.Y - 9 * v.Y + 2 * q.Y) / 6),
                Map((2 * p.X - 9 * u.X + 18 * v.X - 5 * q.X) / 6, (2 * p.Y - 9 * u.Y + 18 * v.Y - 5 * q.Y) / 6), Map(q.X, q.Y));
        }
        if (builder == null) throw new DxfImportException("SPLINE DXF sans intervalle valide.");
        if (spline.IsClosed && builder.Last.DistanceTo(builder.First) > 1e-6) throw new DxfImportException("Fermeture SPLINE DXF incohérente.");
        return builder.Finish(spline.IsClosed);
    }
    private IReadOnlyList<IShape> HatchContours(Hatch hatch)
    {
        var contours = new List<IShape>();
        foreach (var boundary in hatch.Paths)
        {
            Builder? builder = null;
            foreach (var edge in boundary.Edges)
            {
                IReadOnlyList<IShape>? converted;
                if (edge is Hatch.BoundaryPath.Arc arc)
                {
                    converted = new IShape[] { HatchCurve(arc.Center.X, arc.Center.Y, arc.Radius, arc.Radius, 0, arc.StartAngle, arc.EndAngle, arc.CounterClockWise) };
                }
                else if (edge is Hatch.BoundaryPath.Ellipse ellipse)
                {
                    var radius = Math.Sqrt(ellipse.MajorAxisEndPoint.X*ellipse.MajorAxisEndPoint.X + ellipse.MajorAxisEndPoint.Y*ellipse.MajorAxisEndPoint.Y);
                    var angle = Math.Atan2(ellipse.MajorAxisEndPoint.Y, ellipse.MajorAxisEndPoint.X);
                    converted = new IShape[] { HatchCurve(ellipse.Center.X, ellipse.Center.Y, radius, radius*ellipse.RadiusRatio, angle, ellipse.StartAngle, ellipse.EndAngle, ellipse.CounterClockWise) };
                }
                else converted = Convert(edge.ToEntity());
                if (converted is not { Count: 1 } || converted[0] is not PathShape path)
                    throw new DxfImportException("Frontière HATCH non représentable en Path ; aucune frontière perdue silencieusement.");
                if (path.IsClosed && boundary.Edges.Count == 1) { contours.Add(path); builder = null; break; }
                var reverse = builder != null && builder.Last.DistanceTo(path.Nodes[0].Position) > 1e-6 && builder.Last.DistanceTo(path.Nodes[^1].Position) <= 1e-6;
                var first = reverse ? path.Nodes[^1].Position : path.Nodes[0].Position;
                builder ??= new(first);
                if (builder.Last.DistanceTo(first) > 1e-6) throw new DxfImportException("Frontière HATCH discontinue.");
                foreach (var i in reverse ? Enumerable.Range(0, path.Segments.Count).Reverse() : Enumerable.Range(0, path.Segments.Count))
                {
                    var end = path.Nodes[reverse ? i : i + 1].Position;
                    if (path.Segments[i] is PathCubicBezierSegment c) builder.Cubic(reverse ? c.Control2 : c.Control1, reverse ? c.Control1 : c.Control2, end);
                    else builder.Line(end);
                }
            }
            if (builder != null)
            {
                if (builder.Last.DistanceTo(builder.First) > 1e-6) throw new DxfImportException("Frontière HATCH ouverte ; aucune fermeture artificielle.");
                contours.Add(builder.Finish(true));
            }
        }
        if (contours.Count == 0) throw new DxfImportException("HATCH sans frontière exploitable.");
        return contours;
    }
    private PathShape HatchCurve(double cx, double cy, double rx, double ry, double rotation, double start, double end, bool counterClockwise)
    {
        var sweep = end - start;
        if (sweep == 0 || Math.Abs(Math.Abs(sweep)-2*Math.PI) <= 1e-8) sweep = counterClockwise ? 2*Math.PI : -2*Math.PI;
        else if (counterClockwise && sweep < 0) sweep += 2*Math.PI;
        else if (!counterClockwise && sweep > 0) sweep -= 2*Math.PI;
        var p = EllipsePoint(cx, cy, rx, ry, rotation, start);
        var builder = new Builder(Map(p.X,p.Y));
        AddArc(builder,cx,cy,rx,ry,rotation,start,sweep);
        return builder.Finish(Math.Abs(Math.Abs(sweep)-2*Math.PI) <= 1e-8);
    }
    private sealed class Builder(Point first)
    {
        private readonly List<PathNode> _nodes = new() { new(first) };
        private readonly List<IPathSegment> _segments = new();
        public Point First => _nodes[0].Position;
        public Point Last => _nodes[^1].Position;
        public void Line(Point end) { var node = new PathNode(end); _segments.Add(new PathLineSegment(Guid.NewGuid(), _nodes[^1].Id, node.Id)); _nodes.Add(node); }
        public void Cubic(Point a, Point b, Point end) { var node = new PathNode(end); _segments.Add(new PathCubicBezierSegment(Guid.NewGuid(), _nodes[^1].Id, node.Id, a, b)); _nodes.Add(node); }
        public PathShape Finish(bool closed)
        {
            if (closed && _nodes.Count > 2 && Last.DistanceTo(First) <= 1e-6)
            {
                _segments[^1] = _segments[^1] switch { PathCubicBezierSegment c => c with { EndNodeId = _nodes[0].Id }, PathLineSegment l => l with { EndNodeId = _nodes[0].Id }, _ => throw new InvalidOperationException() };
                _nodes.RemoveAt(_nodes.Count - 1);
            }
            else if (closed) Line(First);
            return new(_nodes, _segments, closed, new StrokeStyle());
        }
    }
}
