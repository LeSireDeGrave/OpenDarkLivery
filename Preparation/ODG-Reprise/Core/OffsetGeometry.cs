// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;

namespace OpenDarkLivery.Candidate.Core;

public enum OffsetJoin { Miter, Round, Bevel }
public sealed record OffsetOptions(double DistanceMm = 1, OffsetJoin Join = OffsetJoin.Miter, double MiterLimit = 2)
{
    public void Validate()
    {
        if (!double.IsFinite(DistanceMm) || Math.Abs(DistanceMm) > 1000) throw new ContourToolException("Le décalage doit être compris entre −1000 et +1000 mm.");
        if (!Enum.IsDefined(Join) || !double.IsFinite(MiterLimit) || MiterLimit < 2 || MiterLimit > 20)
            throw new ContourToolException("La limite de pointe doit être comprise entre 2 et 20.");
    }
}
/// <summary>Point counts at the existing precision; diagnostics only, not simplification settings.</summary>
public sealed record OffsetStatistics(int FlattenedPoints, int ClipperInputPoints, int InflatedPoints,
    int SimplifiedPoints, int OutputPoints, int OutputContours);

public sealed record OffsetResult(IShape? Shape, IShape SourcePreview, string Message)
{
    public bool CanApply => Shape != null;
    public OffsetStatistics? Statistics { get; init; }
}

public static class OffsetGeometry
{
    public const double CurveToleranceMm = .0005;
    public const double ArcToleranceMm = .0005;
    public const double CleanupToleranceMm = .000001;
    public const int Precision = 6;

    public static OffsetResult Calculate(IShape source, OffsetOptions options,
        Func<ITextShape, IReadOnlyList<IShape>> textConverter, CancellationToken token = default)
    {
        options.Validate();
        if(source.VisualStyle.StainedGlass!=null)throw new ContourToolException("Le Mode Vitrail doit être développé en chemins avant Offset. Cette conversion sera proposée ultérieurement.");
        if (source is not ITextShape && ShapeTopologyInspector.GetTopology(source) != ShapeTopology.Closed)
            throw new ContourToolException($"Cette opération nécessite une forme fermée. Objet concerné : {source.Name}.");
        if (source is ITypedPathShape typed && PathRepairGeometry.Analyze(typed, new RepairOptions(ToleranceMm: CleanupToleranceMm))
            .Any(a => a.Kind is RepairAnomalyKind.DuplicateNode or RepairAnomalyKind.TinySegment))
            throw new ContourToolException($"{source.Name} : nœud dupliqué ou segment quasi nul. Utilisez Analyser / Réparer avant le décalage.");
        try
        {
            var shapes = source is ITextShape text ? textConverter(text) : new[] { source };
            var input = new PathsD();
            var flattenedPoints = 0;
            foreach (var shape in shapes)
            {
                token.ThrowIfCancellationRequested();
                var path = shape as ITypedPathShape ?? ShapeToPathConverter.Convert(shape, Math.PI / 8);
                if (!path.IsClosed) throw new ContourToolException("La conversion contient un contour ouvert.");
                var group = new PathsD();
                foreach (var contour in ContourGeometry.Contours(path))
                {
                    var points = ContourGeometry.Flatten(contour, CurveToleranceMm, token);
                    if (points.Count > 1 && points[0].Equals(points[^1])) points.RemoveAt(points.Count - 1);
                    if (points.Count < 3) throw new ContourToolException("Contour sans aire exploitable.");
                    flattenedPoints += points.Count;
                    group.Add(new PathD(points.Select(p => new PointD(p.X, p.Y))));
                }
                if (HasCrossings(group, token))
                    throw new ContourToolException($"{source.Name} : contours croisés ou auto-intersection. Le décalage ne répare pas les sources.");
                // Canonical non-zero orientation; text decorations are separate areas.
                var area = Clipper.Union(group, new PathsD(), path is CompoundPathShape { FillRule: PathFillRule.EvenOdd } ? FillRule.EvenOdd : FillRule.NonZero, Precision);
                input = input.Count == 0 ? area : Clipper.Union(input, area, FillRule.NonZero, Precision);
            }
            if (input.Count == 0) throw new ContourToolException("L’objet ne contient aucune aire exploitable.");
            var sourcePreview = ToShape(input, source)!;
            if (options.DistanceMm == 0) return new(null, sourcePreview, "Décalage nul : choisissez une valeur positive (extérieur) ou négative (intérieur).");
            token.ThrowIfCancellationRequested();
            var join = options.Join switch { OffsetJoin.Round => JoinType.Round, OffsetJoin.Bevel => JoinType.Bevel, _ => JoinType.Miter };
            var inflated = Clipper.InflatePaths(input, options.DistanceMm, join, EndType.Polygon, options.MiterLimit, Precision, ArcToleranceMm);
            // Clean the generated result only, never the source. Clipping removes
            // offset self-intersections; simplification is bounded at one nanometre.
            var simplified = Clipper.SimplifyPaths(inflated, CleanupToleranceMm);
            var output = Clipper.Union(simplified, new PathsD(), FillRule.NonZero, Precision);
            var result = ToShape(output, source);
            if (result != null) result.Name = source.Name + " — décalage";
            var beforeComponents = input.Count(p => Clipper.Area(p) > 0);
            var afterComponents = output.Count(p => Clipper.Area(p) > 0);
            return new(result, sourcePreview, result == null ? "Résultat vide : ce décalage intérieur fait disparaître toutes les composantes. Appliquer est désactivé."
                : afterComponents < beforeComponents ? $"{beforeComponents - afterComponents} composante(s) disparue(s) ou réunie(s). La source sera conservée."
                : $"{(options.DistanceMm > 0 ? "Extérieur" : "Intérieur")} : {options.DistanceMm:0.###} mm. Un nouvel objet sera créé ; la source sera conservée.")
            {
                Statistics = new(flattenedPoints, input.Sum(p => p.Count), inflated.Sum(p => p.Count),
                    simplified.Sum(p => p.Count), output.Sum(p => p.Count), output.Count)
            };
        }
        catch (ContourToolException) { throw; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        { throw new ContourToolException("La géométrie ne peut pas être décalée. Vérifiez ses contours avec Analyser / Réparer."); }
    }

    internal static IShape? ToShape(PathsD paths, IShape source)
    {
        var contours = paths.Where(p => p.Count >= 3 && Math.Abs(Clipper.Area(p)) > CleanupToleranceMm * CleanupToleranceMm)
            .Select(p => (ITypedPathShape)new PathShape(p.Select(v => new Point(v.x, v.y)), true)).ToArray();
        if (contours.Length == 0) return null;
        if (contours.SelectMany(p => p.Nodes).Any(n => Math.Abs(n.Position.X) > GeometryConstants.MaxCoordinate || Math.Abs(n.Position.Y) > GeometryConstants.MaxCoordinate))
            throw new ContourToolException("Le résultat dépasse les limites géométriques du document.");
        IShape result = contours.Length == 1 ? (IShape)contours[0] : new CompoundPathShape(contours);
        ContourGeometry.CopyStyle(source, result); return result;
    }

    // Broad phase sorted by X, followed by exact segment orientation tests. This
    // only diagnoses crossed inputs; all actual offset/clipping uses Clipper2.
    internal static bool HasCrossings(PathsD paths, CancellationToken token = default)
    {
        var edges = paths.SelectMany((p, c) => p.Select((a, i) => (A: a, B: p[(i + 1) % p.Count], C: c, I: i, N: p.Count)))
            .OrderBy(e => Math.Min(e.A.x, e.B.x)).ToArray();
        static double Cross(PointD a, PointD b, PointD p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
        for (var i = 0; i < edges.Length; i++)
        {
            token.ThrowIfCancellationRequested(); var a = edges[i];
            for (var j = i + 1; j < edges.Length && Math.Min(edges[j].A.x, edges[j].B.x) <= Math.Max(a.A.x, a.B.x); j++)
            {
                var b = edges[j];
                if (a.C == b.C && (Math.Abs(a.I - b.I) == 1 || Math.Abs(a.I - b.I) == a.N - 1)) continue;
                if (Math.Max(a.A.y, a.B.y) < Math.Min(b.A.y, b.B.y) || Math.Max(b.A.y, b.B.y) < Math.Min(a.A.y, a.B.y)) continue;
                var c1 = Cross(a.A, a.B, b.A); var c2 = Cross(a.A, a.B, b.B); var c3 = Cross(b.A, b.B, a.A); var c4 = Cross(b.A, b.B, a.B);
                if (c1 * c2 < -1e-20 && c3 * c4 < -1e-20) return true;
                if (Math.Abs(c1) < 1e-12 && Math.Abs(c2) < 1e-12 &&
                    (Math.Min(Math.Max(a.A.x,a.B.x),Math.Max(b.A.x,b.B.x)) - Math.Max(Math.Min(a.A.x,a.B.x),Math.Min(b.A.x,b.B.x)) > CleanupToleranceMm ||
                     Math.Min(Math.Max(a.A.y,a.B.y),Math.Max(b.A.y,b.B.y)) - Math.Max(Math.Min(a.A.y,a.B.y),Math.Min(b.A.y,b.B.y)) > CleanupToleranceMm)) return true;
            }
        }
        return false;
    }
}
