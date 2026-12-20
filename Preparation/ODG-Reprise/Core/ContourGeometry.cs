// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

public sealed class ContourToolException : Exception
{
    public ContourToolException(string message) : base(message) { }
}

internal static class ContourGeometry
{
    public static DocumentNodeLocation ValidateSource(IDocument document, IShape source, bool allowLinked = false)
    {
        if (!allowLinked && (source is LinkedCloneShape || LinkedCloneService.HasClones(document, source)))
            throw new ContourToolException("Rompre les liens de clonage avant cette opération destructive.");
        if(source.VisualStyle.StainedGlass != null) throw new ContourToolException("Le Mode Vitrail doit être développé en chemins avant Offset / Réparation. Cette conversion sera proposée ultérieurement.");
        var location = DocumentHierarchyLocator.Find(document, source)
            ?? throw new ContourToolException("L’objet n’appartient plus au document.");
        if (!ShapeEditPolicy.CanEdit(document, source, ShapeEditingLocks.All) || location.IsEffectivelyLocked)
            throw new ContourToolException($"{source.Name} : l’objet, son groupe ou son calque est verrouillé.");
        if (!source.IsVisible || !location.Layer.IsVisible || location.Ancestors.Any(g => !g.IsVisible))
            throw new ContourToolException($"{source.Name} : l’objet doit être visible.");
        return location;
    }
    public static IEnumerable<ITypedPathShape> Contours(ITypedPathShape path) =>
        path is CompoundPathShape compound ? compound.Contours : new[] { path };
    public static void CopyStyle(IShape source, IShape target)
    {
        target.VisualStyle.FillEnabled = source.VisualStyle.FillEnabled;
        target.VisualStyle.FillColor = source.VisualStyle.FillColor; target.VisualStyle.FillKey=source.VisualStyle.FillKey; target.VisualStyle.FillGradient = source.VisualStyle.FillGradient; target.VisualStyle.StainedGlass = source.VisualStyle.StainedGlass;
        target.VisualStyle.Opacity = source.VisualStyle.Opacity;
        target.VisualStyle.Stroke = source.VisualStyle.Stroke.Clone();
        target.Name = source.Name;
        if (source is CompoundPathShape a && target is CompoundPathShape b) b.FillRule = a.FillRule;
    }
    public static IShape PathCopy(ITypedPathShape source)
    {
        var contours = Contours(source).Select(c => (ITypedPathShape)new PathShape(c.Nodes.Select(n =>
            new PathNode(n.Position, n.Id, n.CornerRadius, n.CornerProfile, n.NodeType)), c.Segments.ToArray(), c.IsClosed, c.Stroke.Clone())).ToArray();
        IShape copy = source is CompoundPathShape ? new CompoundPathShape(contours) : (IShape)contours[0];
        CopyStyle((IShape)source, copy); return copy;
    }

    // Local, document-mm tessellation. Unlike a distance to the infinite chord line,
    // distance to the chord segment also detects collinear Béziers that turn back.
    public static List<Point> Flatten(ITypedPathShape path, double tolerance, CancellationToken token = default)
    {
        var corners = path.RoundedGeometry.Corners;
        if (corners.Count < 2) throw new ContourToolException("Contour incomplet.");
        var result = new List<Point> { corners[0].TangentOut };
        void Add(Point p)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) throw new ContourToolException("Coordonnées géométriques invalides.");
            if (!result[^1].Equals(p)) result.Add(p);
            if (result.Count > 500000) throw new ContourToolException("Contour trop complexe pour cette précision.");
        }
        void Cubic(Point a, Point c1, Point c2, Point b, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (Math.Max(Distance(c1, a, b), Distance(c2, a, b)) <= tolerance) { Add(b); return; }
            if (depth >= 32) throw new ContourToolException("La précision demandée ne peut pas être atteinte sur cette courbe.");
            var split = CubicBezierGeometry.SubdivideAt(a, c1, c2, b, .5);
            Cubic(a, split.LeftControl1, split.LeftControl2, split.Point, depth + 1);
            Cubic(split.Point, split.RightControl1, split.RightControl2, b, depth + 1);
        }
        for (var i = 0; i < path.Segments.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var next = (i + 1) % corners.Count; var corner = corners[next];
            if (path.Segments[i] is PathCubicBezierSegment c)
                Cubic(corners[i].TangentOut, c.Control1, c.Control2, corner.TangentIn, 0);
            else Add(corner.TangentIn);
            if (corner.Radius <= GeometryConstants.Tolerance) { Add(corner.TangentOut); continue; }
            var step = 2 * Math.Acos(Math.Clamp(1 - tolerance / corner.Radius, -1, 1));
            var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(corner.SweepAngle) / step));
            for (var j = 1; j <= count; j++)
            {
                var angle = corner.StartAngle + corner.SweepAngle * j / count;
                Add(j == count ? corner.TangentOut : new Point(corner.Center.X + corner.Radius * Math.Cos(angle), corner.Center.Y + corner.Radius * Math.Sin(angle)));
            }
        }
        return result;
    }
    private static double Distance(Point p, Point a, Point b)
    {
        var dx = b.X - a.X; var dy = b.Y - a.Y; var length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        return p.DistanceTo(new Point(a.X + t * dx, a.Y + t * dy));
    }
}
