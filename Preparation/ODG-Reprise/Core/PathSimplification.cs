// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static OpenDarkLivery.Candidate.Core.PathSimplificationCertificate;

namespace OpenDarkLivery.Candidate.Core;

public enum PathSimplificationMode { Exact, Controlled }
public sealed record PathSimplificationOptions(PathSimplificationMode Mode = PathSimplificationMode.Exact, double ToleranceMm = .1);
public sealed class PathSimplificationException(string message) : InvalidOperationException(message);
public sealed record PathSimplificationResult(int BeforeNodes, int AfterNodes, double MaximumErrorMm, int RetainedCandidates, string Message)
{
    internal PathCanonicalState State { get; init; } = null!;
    public bool CanApply => AfterNodes < BeforeNodes;
}

/// <summary>Detached reduction of the existing canonical Path model. No raster, tessellation or alternative Path representation.</summary>
public static class PathSimplification
{
    public const int MaximumNodes = 2048;
    private sealed class Contour(PathContourState source)
    {
        internal readonly PathContourState Original = source;
        internal readonly List<PathNodeState> Nodes = source.Nodes.ToList();
        internal readonly List<PathSegmentState> Segments = source.Segments.ToList();
        internal readonly List<double> Errors = source.Segments.Select(_ => 0d).ToList();
        internal PathContourState State => Original with { Nodes = Nodes.ToArray(), Segments = Segments.ToArray() };
    }
    private sealed record Edge(int Contour, Guid Start, Guid End, Point A, Point B, Point[] Controls)
    {
        internal P[] Hull => PathSimplificationCertificate.Hull(Controls);
    }
    public static PathSimplificationResult Calculate(ITypedPathShape source, PathSimplificationOptions options,
        DocumentAffine sourceToDocument, IEnumerable<Guid>? protectedNodeIds = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(options);
        token.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(options.Mode) || !double.IsFinite(options.ToleranceMm) || options.ToleranceMm <= 0 || options.ToleranceMm > 100)
            throw new PathSimplificationException("Tolérance attendue : nombre fini strictement positif, au plus 100 mm.");
        sourceToDocument.Validate();
        if (source is not PathShape and not CompoundPathShape || ((IShape)source).VisualStyle.StainedGlass != null)
            throw new PathSimplificationException("Sélectionnez un Path natif sans Vitrail vivant.");
        var before = PathCanonicalState.Capture(source);
        var count = before.Contours.Sum(c => c.Nodes.Length);
        if (count > MaximumNodes) throw new PathSimplificationException($"Limite de certification : {MaximumNodes} nœuds. Aucun résultat partiel.");
        if (before.Contours.Any(c => c.Nodes.Any(n => n.CornerRadius != 0 || n.CornerProfile != CornerProfile.Sharp)))
            throw new PathSimplificationException("Arrondis vivants protégés : cette géométrie ne peut pas être simplifiée sans garantie sur ses raccords.");
        // Internal contour transforms must not be silently interpreted as top-level coordinates.
        if (source is CompoundPathShape compound && compound.Contours.Any(c => !((IShape)c).DocumentTransform.IsIdentity))
            throw new PathSimplificationException("Transformation propre à un sous-contour : certification non disponible.");
        var contours = before.Contours.Select(c => new Contour(c)).ToArray();
        var protectedIds = protectedNodeIds?.ToHashSet() ?? new HashSet<Guid>();
        var budget = new Budget(token); var checkedTopology = false; var retained = 0;
        foreach (var contour in contours)
        {
            // Keep the first node (closed-path anchor) and open endpoints, including their identities.
            for (var i = 1; i < contour.Nodes.Count - (contour.Original.IsClosed ? 0 : 1);)
            {
                budget.Tick();
                if (contour.Nodes.Count <= (contour.Original.IsClosed ? 3 : 2)) break;
                if (protectedIds.Contains(contour.Nodes[i].Id)) { i++; continue; }
                var next = (i + 1) % contour.Nodes.Count;
                var a = contour.Nodes[i - 1]; var b = contour.Nodes[i]; var c = contour.Nodes[next];
                var incoming = contour.Segments[i - 1]; var outgoing = contour.Segments[i];
                var candidate = ExactCandidate(a, b, c, incoming, outgoing);
                var error = 0d;
                if (candidate == null && options.Mode == PathSimplificationMode.Controlled)
                {
                    candidate = Approximate(a, b, c, incoming, outgoing);
                    if (candidate != null) error = Error(incoming, outgoing, candidate, a.Position, b.Position, c.Position, sourceToDocument);
                }
                if (candidate == null) { retained++; i++; continue; }
                var previousError = Math.Max(contour.Errors[i - 1], contour.Errors[i]);
                var totalError = error == 0 ? previousError : Math.BitIncrement(previousError + error);
                if (totalError > options.ToleranceMm) { retained++; i++; continue; }
                if (error != 0)
                {
                    if (!checkedTopology)
                    {
                        CertifyInput(contours, budget);
                        checkedTopology = true;
                    }
                    if (!SafeReplacement(contours, contour, i, candidate, budget)) { retained++; i++; continue; }
                }
                contour.Nodes.RemoveAt(i);
                contour.Segments[i - 1] = candidate; contour.Segments.RemoveAt(i);
                contour.Errors[i - 1] = totalError; contour.Errors.RemoveAt(i);
                i = Math.Max(1, i - 1);
            }
        }
        var after = contours.Sum(c => c.Nodes.Count);
        var bound = contours.SelectMany(c => c.Errors).DefaultIfEmpty().Max();
        return new(count, after, bound, retained, after < count
            ? $"{count} → {after} nœuds. Borne d’écart document : {bound:G6} mm. {retained} candidat(s) conservé(s)."
            : "Aucune réduction certifiée : nœuds protégés, tolérance ou géométrie non réductible dans ce mode.")
        { State = before with { Contours = contours.Select(c => c.State).ToArray() } };
    }

    private static PathSegmentState? ExactCandidate(PathNodeState a, PathNodeState b, PathNodeState c, PathSegmentState left, PathSegmentState right)
    {
        if (left.Kind == PathSegmentKind.Line && right.Kind == PathSegmentKind.Line && Straight(a.Position, b.Position, c.Position))
            return left with { End = c.Id };
        if (left.Kind != PathSegmentKind.CubicBezier || right.Kind != PathSegmentKind.CubicBezier) return null;
        var candidate = left with { End = c.Id,
            Control1 = new(2 * left.Control1.X - a.Position.X, 2 * left.Control1.Y - a.Position.Y),
            Control2 = new(2 * right.Control2.X - c.Position.X, 2 * right.Control2.Y - c.Position.Y) };
        return ExactHalf(left, right, candidate, a.Position, b.Position, c.Position) ? candidate : null;
    }
    private static PathSegmentState? Approximate(PathNodeState a, PathNodeState b, PathNodeState c, PathSegmentState left, PathSegmentState right)
    {
        if (left.Kind == PathSegmentKind.Line && right.Kind == PathSegmentKind.Line) return left with { End = c.Id };
        IPathSegment Segment(PathSegmentState s) => s.Kind == PathSegmentKind.Line
            ? new PathLineSegment(s.Id, s.Start, s.End) : new PathCubicBezierSegment(s.Id, s.Start, s.End, s.Control1, s.Control2);
        var result = PathNodeRemovalGeometry.ReconstructWithResult(new(a.Position, a.Id), new(b.Position, b.Id), new(c.Position, c.Id), Segment(left), Segment(right));
        return result.Segment is PathCubicBezierSegment p ? new(p.Id, p.Kind, p.StartNodeId, p.EndNodeId, p.Control1, p.Control2) : null;
    }
    private static Edge[] Edges(Contour[] contours) => contours.SelectMany((c, ci) => c.Segments.Select((s, i) =>
        new Edge(ci, s.Start, s.End, c.Nodes[i].Position, c.Nodes[(i + 1) % c.Nodes.Count].Position,
            Controls(s, c.Nodes[i].Position, c.Nodes[(i + 1) % c.Nodes.Count].Position)))).ToArray();
    private static HashSet<P> Shared(Edge a, Edge b)
    {
        var result = new HashSet<P>();
        if (a.Contour != b.Contour) return result;
        if (a.Start == b.Start || a.Start == b.End) result.Add(Exact(a.A));
        if (a.End == b.Start || a.End == b.End) result.Add(Exact(a.B));
        return result;
    }
    private static void CertifyInput(Contour[] contours, Budget budget)
    {
        var edges = Edges(contours);
        var hulls = edges.Select(e => e.Hull).ToArray();
        for (var i = 0; i < edges.Length; i++)
        {
            if (!Monotone(edges[i].Controls, edges[i].A, edges[i].B))
                throw new PathSimplificationException("Topologie non certifiable : segment avec retour, boucle ou dégénérescence. Le mode exact reste disponible.");
            for (var j = i + 1; j < edges.Length; j++)
                if (!Separated(hulls[i], hulls[j], Shared(edges[i], edges[j]), budget))
                    throw new PathSimplificationException("Topologie non certifiable : intersections, contacts ou enveloppes Bézier ambiguës. Aucun changement appliqué.");
        }
    }
    private static bool SafeReplacement(Contour[] contours, Contour contour, int node, PathSegmentState candidate, Budget budget)
    {
        var ci = Array.IndexOf(contours, contour);
        var a = contour.Nodes[node - 1]; var b = contour.Nodes[node]; var c = contour.Nodes[(node + 1) % contour.Nodes.Count];
        var old = Controls(contour.Segments[node - 1], a.Position, b.Position)
            .Concat(Controls(contour.Segments[node], b.Position, c.Position).Skip(1)).ToArray();
        var replacement = Controls(candidate, a.Position, c.Position);
        if (!Advances(a.Position, b.Position, a.Position, c.Position) || !Advances(b.Position, c.Position, a.Position, c.Position) ||
            !Monotone(old, a.Position, c.Position) || !Monotone(replacement, a.Position, c.Position)) return false;
        var hull = Hull(old.Concat(replacement));
        var merged = new Edge(ci, a.Id, c.Id, a.Position, c.Position, replacement);
        foreach (var edge in Edges(contours))
        {
            if (edge.Contour == ci && (edge.Start == a.Id && edge.End == b.Id || edge.Start == b.Id && edge.End == c.Id)) continue;
            if (!Separated(hull, edge.Hull, Shared(merged, edge), budget)) return false;
        }
        return true;
    }
}
