// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>The same vector stroker as Avalonia/Skia, in document units, independent of zoom.</summary>
internal static class PathStrokeGeometry
{
    private static readonly ConditionalWeakTable<PathShape, Entry> Cache = new();
    private sealed class Entry
    {
        internal long Revision = -1;
        internal double Width, Miter, DashOffset;
        internal StrokeCap Cap;
        internal double[] Pattern = Array.Empty<double>();
        internal StrokeJoin Join;
        internal SKPath? Outline;
        ~Entry() { Outline?.Dispose(); }
    }

    private static SKPath Outline(ITypedPathShape path, StrokeStyle style)
    {
        var concrete = (PathShape)path;
        var entry = Cache.GetOrCreateValue(concrete);
        var pattern = style.EffectiveDashPattern;
        if (entry.Outline != null && entry.Revision == concrete.GeometryRevision &&
            entry.Width == style.Width && entry.Miter == style.MiterLimit && entry.Join == style.LineJoin &&
            entry.Cap == style.Cap && entry.DashOffset == style.DashOffset && entry.Pattern.SequenceEqual(pattern))
            return entry.Outline;
        using var center = Centerline(path);
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)style.Width,
            StrokeCap = (SKStrokeCap)(int)style.Cap, StrokeJoin = (SKStrokeJoin)(int)style.LineJoin,
            StrokeMiter = (float)style.MiterLimit };
        using var effect = pattern.Count == 0 ? null : SKPathEffect.CreateDash(
            (pattern.Count % 2 == 0 ? pattern : pattern.Concat(pattern)).Select(v => (float)v).ToArray(), (float)style.DashOffset);
        paint.PathEffect = effect;
        var outline = new SKPath();
        if (!paint.GetFillPath(center, outline)) { outline.Dispose(); throw new InvalidOperationException("Contour non représentable."); }
        entry.Outline?.Dispose(); entry.Outline = outline;
        entry.Revision = concrete.GeometryRevision; entry.Width = style.Width;
        entry.Miter = style.MiterLimit; entry.Join = style.LineJoin;
        entry.Cap = style.Cap; entry.DashOffset = style.DashOffset; entry.Pattern = pattern.ToArray();
        return outline;
    }

    internal static SKPath Centerline(ITypedPathShape path)
    {
        var result = new SKPath(); var corners = path.RoundedGeometry.Corners;
        result.MoveTo((float)corners[0].TangentOut.X, (float)corners[0].TangentOut.Y);
        var count = path.IsClosed ? corners.Count : corners.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var next = corners[(i + 1) % corners.Count];
            if (path.Segments[i] is PathCubicBezierSegment c)
                result.CubicTo((float)c.Control1.X, (float)c.Control1.Y, (float)c.Control2.X, (float)c.Control2.Y,
                    (float)next.TangentIn.X, (float)next.TangentIn.Y);
            else result.LineTo((float)next.TangentIn.X, (float)next.TangentIn.Y);
            if (next.Radius > GeometryConstants.Tolerance)
                result.ArcTo(new SKRect((float)(next.Center.X-next.Radius), (float)(next.Center.Y-next.Radius),
                    (float)(next.Center.X+next.Radius), (float)(next.Center.Y+next.Radius)),
                    (float)(next.StartAngle*180/Math.PI), (float)(next.SweepAngle*180/Math.PI), false);
        }
        if (path.IsClosed) result.Close();
        return result;
    }

    internal static ShapeBounds IncludeBounds(ITypedPathShape path, ShapeBounds bounds, DocumentAffine? transform = null)
    {
        // The exact centerline bounds inflated by half the width already contain round/bevel
        // joins and smooth offsets. Square caps and miter tips can extend beyond them.
        // Use double precision so translation/centering never depends on float raster bounds.
        if (!path.Stroke.IsEnabled) return bounds;
        if (path.Stroke.Cap == StrokeCap.Square)
        {
            // Square caps at dash ends may occur anywhere along a curved path. This
            // conservative double-precision margin contains them under any affine transform.
            var m = transform ?? DocumentAffine.Identity;
            var extra = path.Stroke.Width / 2 * (Math.Sqrt(2) - 1);
            var x = extra * Math.Sqrt(m.A*m.A+m.C*m.C);
            var y = extra * Math.Sqrt(m.B*m.B+m.D*m.D);
            bounds = new(bounds.MinX-x, bounds.MinY-y, bounds.MaxX+x, bounds.MaxY+y);
        }
        if (path.Stroke.LineJoin != StrokeJoin.Miter) return bounds;
        var contours = path is CompoundPathShape compound ? compound.Contours : new[] { path };
        var matrix = transform ?? DocumentAffine.Identity;
        foreach (var contour in contours)
        {
            var corners = contour.RoundedGeometry.Corners;
            for (var i = contour.IsClosed ? 0 : 1; i < (contour.IsClosed ? corners.Count : corners.Count - 1); i++)
            {
                if (corners[i].Radius > GeometryConstants.Tolerance) continue;
                var previous = (i + corners.Count - 1) % corners.Count;
                var next = (i + 1) % corners.Count;
                var vertex = corners[i].TangentIn;
                var before = corners[previous].TangentOut;
                var after = corners[next].TangentIn;
                if (contour.Segments[previous] is PathCubicBezierSegment incoming)
                    before = !incoming.Control2.Equals(vertex) ? incoming.Control2 : !incoming.Control1.Equals(vertex) ? incoming.Control1 : before;
                if (contour.Segments[i] is PathCubicBezierSegment outgoing)
                    after = !outgoing.Control1.Equals(vertex) ? outgoing.Control1 : !outgoing.Control2.Equals(vertex) ? outgoing.Control2 : after;
                var u = new Point(vertex.X-before.X, vertex.Y-before.Y);
                var v = new Point(after.X-vertex.X, after.Y-vertex.Y);
                var ul = Math.Sqrt(u.X*u.X+u.Y*u.Y); var vl = Math.Sqrt(v.X*v.X+v.Y*v.Y);
                if (ul <= GeometryConstants.Tolerance || vl <= GeometryConstants.Tolerance) continue;
                u = new(u.X/ul,u.Y/ul); v = new(v.X/vl,v.Y/vl);
                var denominator = 1+u.X*v.X+u.Y*v.Y;
                if (denominator <= 0 || Math.Sqrt(2/denominator) > path.Stroke.MiterLimit) continue;
                var side = -Math.Sign(u.X*v.Y-u.Y*v.X);
                var scale = side*path.Stroke.Width/(2*denominator);
                var tip = matrix.Apply(new(vertex.X-(u.Y+v.Y)*scale, vertex.Y+(u.X+v.X)*scale));
                bounds = new(Math.Min(bounds.MinX,tip.X),Math.Min(bounds.MinY,tip.Y),
                    Math.Max(bounds.MaxX,tip.X),Math.Max(bounds.MaxY,tip.Y));
            }
        }
        return bounds;
    }

    internal static bool Hit(ITypedPathShape path, Point point, double tolerance)
    {
        if (!path.Stroke.IsEnabled) return false;
        var contours = path is CompoundPathShape compound ? compound.Contours : new[] { path };
        foreach (var contour in contours)
        {
            var outline = Outline(contour, path.Stroke);
            if (outline.Contains((float)point.X, (float)point.Y)) return true;
            if (tolerance <= 0) continue;
            var bounds = outline.Bounds; bounds.Inflate((float)tolerance, (float)tolerance);
            if (!bounds.Contains((float)point.X, (float)point.Y)) continue;
            using var pen = new SKPaint { Style=SKPaintStyle.Stroke, StrokeWidth=(float)(tolerance*2),
                StrokeJoin=SKStrokeJoin.Round, StrokeCap=SKStrokeCap.Round };
            using var margin = new SKPath();
            pen.GetFillPath(outline, margin);
            if (margin.Contains((float)point.X, (float)point.Y)) return true;
        }
        return false;
    }

    internal static double Distance(ITypedPathShape path, Point point, double upper)
    {
        if (Hit(path, point, 0)) return 0;
        if (!double.IsFinite(upper)) return upper;
        if (!path.Stroke.IsEnabled) return double.PositiveInfinity;
        // Distance to the outline, not to its centerline; selection tolerance remains in world units.
        double low=0, high=upper + path.Stroke.Width + 2 * path.Stroke.EffectiveDashPattern.Sum();
        if (!Hit(path, point, high)) return double.PositiveInfinity; // Empty/degenerate outline: bounded fallback, no unbounded dilation.
        for (var i=0; i<32 && high-low>1e-6; i++)
        { var middle=(low+high)/2; if (Hit(path, point, middle)) high=middle; else low=middle; }
        return high;
    }
}
