// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

internal enum AgentAnomaly { OpenPath, TinySegment, RedundantNode, DegenerateContour, DuplicateGeometry, OutsidePage }
internal enum AgentSeverity { Information, Warning, Error }
internal sealed record AgentDiagnostic(Guid Id, AgentAnomaly Kind, AgentSeverity Severity, Guid ObjectId,
    string ObjectName, int? ContourIndex, Guid? ElementId, Point Position, ShapeBounds Bounds,
    string Explanation, string Advice, string Certainty, bool CanClose = false)
{
    internal Point[] Evidence { get; init; } = Array.Empty<Point>();
    public override string ToString() => $"{SeverityLabel} · {Title} · {ObjectName}" + (ContourIndex is {} i ? $" · contour {i + 1}" : "");
    public string SeverityLabel => Severity switch { AgentSeverity.Information => "Information", AgentSeverity.Warning => "Avertissement", _ => "Erreur" };
    public string Title => Kind switch { AgentAnomaly.OpenPath => "Chemin ouvert", AgentAnomaly.TinySegment => "Segment très court",
        AgentAnomaly.RedundantNode => "Points superposés", AgentAnomaly.DegenerateContour => "Contour dégénéré",
        AgentAnomaly.DuplicateGeometry => "Géométrie dupliquée", _ => "Objet hors page" };
}
internal sealed record AgentContour(PathNodeState[] Nodes, PathSegmentState[] Segments, bool Closed, bool Rounded);
internal sealed record AgentObject(Guid Id, string Name, ShapeBounds Bounds, AgentContour[] Contours, PathFillRule FillRule, bool Editable, bool SimplePath);
internal sealed record AgentSnapshot(ShapeBounds Page, AgentObject[] Objects, double CaptureUiMs);
internal sealed record AgentAnalysisResult(AgentDiagnostic[] Diagnostics, int ObjectsInspected, int GeometriesInspected, bool Truncated, double DurationMs, long AllocatedBytes);

/// <summary>Closed local-only contract. No live document, network, file or command access.</summary>
internal interface ILocalDocumentAnalyzer
{
    AgentAnalysisResult Analyze(AgentSnapshot snapshot, CancellationToken token);
}

internal sealed class LocalGeometryAnalyzer : ILocalDocumentAnalyzer
{
    internal const double ShortSegmentMm = .01;
    internal const double DegenerateMm = 1e-9;
    internal const int MaxDiagnostics = 2000;
    public AgentAnalysisResult Analyze(AgentSnapshot snapshot, CancellationToken token)
    {
        var watch = Stopwatch.StartNew(); var allocated = GC.GetAllocatedBytesForCurrentThread();
        var diagnostics = new List<AgentDiagnostic>(); var duplicates = new Dictionary<string, AgentObject>(); var truncated = false;
        void Add(AgentObject o, AgentAnomaly kind, AgentSeverity severity, int? contour, Guid? element, Point at, string explanation, string advice, bool close = false, Point[]? evidence = null)
        {
            if (diagnostics.Count >= MaxDiagnostics) { truncated = true; return; }
            diagnostics.Add(new(Guid.NewGuid(), kind, severity, o.Id, o.Name, contour, element, at, o.Bounds, explanation, advice, "Condition mesurée", close) { Evidence = evidence ?? Array.Empty<Point>() });
        }
        foreach (var o in snapshot.Objects)
        {
            token.ThrowIfCancellationRequested();
            var b = o.Bounds; var page = snapshot.Page;
            if (b.MinX < page.MinX - DegenerateMm || b.MaxX > page.MaxX + DegenerateMm || b.MinY < page.MinY - DegenerateMm || b.MaxY > page.MaxY + DegenerateMm)
                Add(o, AgentAnomaly.OutsidePage, AgentSeverity.Warning, null, null, new(b.CenterX, b.CenterY),
                    "L’enveloppe documentaire, trait compris, dépasse la page. Cela peut être intentionnel.", "Vérifiez le format de page ou utilisez les commandes de placement de Propriétés. Aucun déplacement automatique.");
            for (var index = 0; index < o.Contours.Length; index++)
            {
                token.ThrowIfCancellationRequested(); var c = o.Contours[index];
                var nodes = c.Nodes.Select(n => new PathNode(n.Position, n.Id)).ToArray();
                var segments = c.Segments.Select(s => s.Kind == PathSegmentKind.CubicBezier
                    ? (IPathSegment)new PathCubicBezierSegment(s.Id, s.Start, s.End, s.Control1, s.Control2)
                    : new PathLineSegment(s.Id, s.Start, s.End)).ToArray();
                // Reuse the existing repair detector in world mm. Rounded native corners
                // have different visible segments: never diagnose their raw short chords.
                var path = new PathShape(nodes, segments, c.Closed, new StrokeStyle(), name: "Analyse locale");
                var allControls = c.Nodes.Select(n => n.Position).Concat(c.Segments.Where(s => s.Kind == PathSegmentKind.CubicBezier).SelectMany(s => new[] { s.Control1, s.Control2 })).ToArray();
                var axisPoint = allControls.Skip(1).FirstOrDefault(p => p.DistanceTo(allControls[0]) > DegenerateMm);
                var axisLength = allControls[0].DistanceTo(axisPoint);
                var hasAreaCandidate = axisLength > DegenerateMm && allControls.Any(p =>
                    Math.Abs((axisPoint.X - allControls[0].X) * (p.Y - allControls[0].Y) - (axisPoint.Y - allControls[0].Y) * (p.X - allControls[0].X)) / axisLength > DegenerateMm);
                var anomalies = PathRepairGeometry.Analyze(path, new(ShortSegmentMm, RemoveTinySegments: false));
                foreach (var a in anomalies)
                {
                    token.ThrowIfCancellationRequested();
                    if (a.Kind == RepairAnomalyKind.OpenPath)
                        Add(o, AgentAnomaly.OpenPath, AgentSeverity.Information, index, nodes[^1].Id, a.Location,
                            "Ce chemin est ouvert. Ce n’est pas nécessairement une erreur. " + a.Description,
                            "Conservez-le s’il est intentionnel ; sinon examinez la fermeture et ses effets sur le remplissage.",
                            o.Editable && o.SimplePath && !c.Rounded && hasAreaCandidate && nodes.Length >= 3 && nodes.Length <= 2000 && nodes[0].Position.DistanceTo(nodes[^1].Position) > ShortSegmentMm);
                    if (!c.Rounded && a.Kind == RepairAnomalyKind.DuplicateNode && a.CanCorrect)
                        Add(o, AgentAnomaly.RedundantNode, AgentSeverity.Warning, index, null, a.Location,
                            a.Description, "Examinez les nœuds superposés avec Analyser / Réparer ; une boucle Bézier de longueur non nulle reste intacte.");
                }
                if (!c.Rounded)
                    for (var i = 0; i < segments.Length; i++)
                    {
                        token.ThrowIfCancellationRequested(); var start = nodes[i].Position; var end = nodes[(i + 1) % nodes.Length].Position;
                        if (PathRepairGeometry.LengthUpperBound(start, end, segments[i]) <= ShortSegmentMm)
                            Add(o, AgentAnomaly.TinySegment, AgentSeverity.Warning, index, segments[i].Id, start,
                                $"Longueur majorée ≤ {ShortSegmentMm} mm dans le document, contrôles Bézier compris.",
                                "Vérifiez le détail en édition de nœuds ou dans Analyser / Réparer. Aucun retrait implicite ici.",
                                evidence: segments[i] is PathCubicBezierSegment cubic ? new[] { start, cubic.Control1, cubic.Control2, end } : new[] { start, end });
                    }
                var controls = allControls;
                var axis = controls.Skip(1).FirstOrDefault(p => p.DistanceTo(controls[0]) > DegenerateMm);
                var length = controls.Length == 0 ? 0 : controls[0].DistanceTo(axis);
                var collapsed = controls.Length > 0 && controls.All(p => p.DistanceTo(controls[0]) <= DegenerateMm);
                var collinear = !c.Rounded && c.Closed && controls.Length > 0 && length > DegenerateMm &&
                    controls.All(p => Math.Abs((axis.X - controls[0].X) * (p.Y - controls[0].Y) - (axis.Y - controls[0].Y) * (p.X - controls[0].X)) / length <= DegenerateMm);
                if (collapsed || collinear)
                    Add(o, AgentAnomaly.DegenerateContour, AgentSeverity.Error, index, null, controls[0],
                        collapsed ? $"Toute la géométrie du contour est confinée à {DegenerateMm} mm. Aucun contour n’est supprimé." : "Ce contour fermé est colinéaire : sa surface est nulle à la tolérance de 10⁻⁹ mm. Aucun retrait automatique.",
                        "Recréez ce contour ou décidez explicitement de son retrait avec l’édition de nœuds ; les protections de suppression existantes restent actives.");
            }
            // Exact ordered world geometry only. No tolerance hashing, no O(N²),
            // no claim about rotated start nodes, reversed winding or primitives.
            if (o.Contours.Length > 0 && o.Contours.All(c => !c.Rounded))
            {
                var key = Signature(o, token);
                if (duplicates.TryGetValue(key, out var first))
                    Add(o, AgentAnomaly.DuplicateGeometry, AgentSeverity.Warning, null, null, new(b.CenterX, b.CenterY),
                        $"Mêmes contours, ordre, contrôles Bézier et règle de remplissage que « {first.Name} » ({first.Id}). Les styles et usages peuvent différer.",
                        "Comparez les deux objets, leurs calques et leurs dépendances avant d’utiliser Supprimer. Aucune suppression automatique.");
                else duplicates.Add(key, o);
            }
        }
        return new(diagnostics.ToArray(), snapshot.Objects.Length, snapshot.Objects.Count(o => o.Contours.Length > 0), truncated, watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
    private static string Signature(AgentObject o, CancellationToken token)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        void P(Point p) { writer.Write(p.X == 0 ? 0d : p.X); writer.Write(p.Y == 0 ? 0d : p.Y); }
        writer.Write((int)o.FillRule); writer.Write(o.Contours.Length);
        foreach (var c in o.Contours)
        {
            token.ThrowIfCancellationRequested(); writer.Write(c.Closed); writer.Write(c.Nodes.Length);
            foreach (var n in c.Nodes) P(n.Position);
            writer.Write(c.Segments.Length);
            foreach (var s in c.Segments) { writer.Write((int)s.Kind); if (s.Kind == PathSegmentKind.CubicBezier) { P(s.Control1); P(s.Control2); } }
        }
        writer.Flush(); return Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }
}

/// <summary>UI-owned coherence guard; the worker receives Snapshot only.</summary>
internal sealed class AgentAnalysisSession : IDisposable
{
    internal const int MaxNodes = 250000, MaxObjects = 20000;
    private readonly IDocument _document;
    private readonly (IShape Shape, IShapeStateSnapshot State, DocumentAffine Matrix, ILayer Layer, IGroupShape? Parent)[] _guards;
    private readonly Dictionary<Guid, IShape> _sources = new();
    private bool _stale;
    internal AgentSnapshot Snapshot { get; }
    internal bool Stale => _stale;
    internal bool BelongsTo(IDocument document) => ReferenceEquals(_document, document);
    internal double ValidationUiMs { get; private set; }
    internal event Action? Invalidated;
    internal IShape? Find(Guid id) => _sources.GetValueOrDefault(id);
    internal AgentAnalysisSession(IDocument document, IReadOnlyList<IShape>? selection = null, CancellationToken token = default)
    {
        var watch = Stopwatch.StartNew(); _document = document;
        using var hierarchy = new DocumentHierarchyReadScope();
        var requested = selection == null ? document.Layers.SelectMany(l => l.Shapes).ToArray() : selection.Distinct().ToArray();
        var requestedSet = requested.ToHashSet();
        bool CoveredByParent(IShape s)
        {
            for (var parent = AffineGeometry.Parent(s); parent != null; parent = AffineGeometry.Parent(parent))
                if (requestedSet.Contains(parent)) return true;
            return false;
        }
        var roots = requested.Where(s => !CoveredByParent(s)).ToArray();
        var objects = new List<AgentObject>(); var totalNodes = 0; var entities = 0;
        void Capture(IShape s, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > 64 || ++entities > MaxObjects) throw new InvalidOperationException("Analyse trop volumineuse : analysez une sélection plus petite.");
            if (s is IGroupShape group) { foreach (var child in group.Children) Capture(child, depth + 1); return; }
            var matrix = AffineGeometry.EffectiveTransform(s);
            var contours = new List<AgentContour>();
            var path = s as ITypedPathShape;
            if (path == null && s is not VectorMasterShape && ShapeToPathConverter.CanConvert(s)) path = ShapeToPathConverter.Convert(s);
            if (path != null)
                foreach (var c in ContourGeometry.Contours(path))
                {
                    token.ThrowIfCancellationRequested(); totalNodes += c.Nodes.Count;
                    if (totalNodes > MaxNodes) throw new InvalidOperationException("Plus de 250 000 nœuds : analysez une sélection plus petite.");
                    // Compound contour nodes are in their owner's native frame, as in AffineGeometry.PathBounds.
                    contours.Add(new(c.Nodes.Select(n => new PathNodeState(n.Id, matrix.Apply(n.Position), n.CornerRadius, n.CornerProfile, n.NodeType)).ToArray(),
                        c.Segments.Select(x => x is PathCubicBezierSegment b ? new PathSegmentState(x.Id, x.Kind, x.StartNodeId, x.EndNodeId, matrix.Apply(b.Control1), matrix.Apply(b.Control2))
                            : new PathSegmentState(x.Id, x.Kind, x.StartNodeId, x.EndNodeId, default, default)).ToArray(), c.IsClosed, c.Nodes.Any(n => n.CornerRadius > 0)));
                }
            var style = s.VisualStyle;
            var visibleInk = style.FillEnabled && (style.FillGradient is {} gradient ? gradient.Stops.Any(stop => stop.Color.A > 0) : style.FillColor.A > 0) ||
                style.Stroke.IsEnabled && style.Stroke.Width > 0 && style.Stroke.Color.A > 0;
            var editable = s is PathShape && visibleInk && style.Opacity > 0 && !style.Shadow.Enabled &&
                style.Stroke.StartMarker == StrokeMarker.None && style.Stroke.EndMarker == StrokeMarker.None;
            if (editable) { try { ContourGeometry.ValidateSource(document, s); } catch (ContourToolException) { editable = false; } }
            _sources.Add(s.Id, s);
            objects.Add(new(s.Id, s.Name, s.GetWorldBounds(), contours.ToArray(), s is CompoundPathShape compound ? compound.FillRule : PathFillRule.Legacy, editable, s is PathShape));
        }
        foreach (var root in roots) Capture(root, 0);
        _guards = roots.Select(s =>
        {
            var location = DocumentHierarchyLocator.Find(document, s) ?? throw new InvalidOperationException("La sélection n’appartient plus au document.");
            return (s, ShapeStateCapture.Capture(s), AffineGeometry.EffectiveTransform(s), location.Layer, location.ParentGroup);
        }).ToArray();
        Snapshot = new(document.PageBounds, objects.ToArray(), watch.Elapsed.TotalMilliseconds);
        document.StateChanged += Changed;
    }
    private void Changed(object? sender, EventArgs e) { if (_stale) return; _stale = true; Invalidated?.Invoke(); }
    internal bool IsCurrent()
    {
        var clock = Stopwatch.StartNew();
        try
        {
        if (_stale || _document.PageBounds != Snapshot.Page) return false;
        using var hierarchy = new DocumentHierarchyReadScope();
        foreach (var g in _guards)
        {
            var location = DocumentHierarchyLocator.Find(_document, g.Shape);
            if (location == null || location.Layer != g.Layer || location.ParentGroup != g.Parent ||
                AffineGeometry.EffectiveTransform(g.Shape) != g.Matrix || !g.State.StateEquals(ShapeStateCapture.Capture(g.Shape))) return false;
        }
        return true;
        }
        finally { ValidationUiMs = clock.Elapsed.TotalMilliseconds; }
    }
    public void Dispose() { _document.StateChanged -= Changed; _stale = true; }
}

internal sealed class AgentClosurePreview
{
    private readonly AgentAnalysisSession _analysis;
    private readonly ContourPreviewSession _repair;
    private readonly RepairOptions _options = new(LocalGeometryAnalyzer.ShortSegmentMm, RepairClosure.Connect, false);
    internal IShape Before { get; }
    internal IShape After { get; }
    internal string Effects => "Ajouter un segment droit entre les extrémités. Le remplissage et les intersections peuvent changer : examinez l’aperçu avant de confirmer. Aucun nœud ni contour supprimé. Un seul Undo/Redo.";
    internal AgentClosurePreview(IDocument document, AgentAnalysisSession analysis, AgentDiagnostic diagnostic)
    {
        if (!analysis.BelongsTo(document) || !analysis.IsCurrent() || !diagnostic.CanClose || analysis.Find(diagnostic.ObjectId) is not PathShape source)
            throw new InvalidOperationException("Correction indisponible ou analyse périmée. Relancez l’analyse.");
        _analysis = analysis; _repair = new(document, source, true);
        var result = _repair.Repair(_options);
        if (!result.CanApply) throw new InvalidOperationException("Aucune fermeture applicable.");
        ((ShapeBase)result.Shape).RestoreTransformState(source.CaptureTransformState());
        // Display copies use the effective world frame. The history candidate keeps
        // the source's native frame, otherwise a nested parent would be applied twice.
        Before = ContourGeometry.PathCopy(source); After = ContourGeometry.PathCopy((ITypedPathShape)result.Shape);
        Before.DocumentTransform = After.DocumentTransform = AffineGeometry.EffectiveTransform(source);
    }
    internal void Apply(bool confirmed)
    {
        if (!confirmed) return;
        if (!_analysis.IsCurrent()) throw new InvalidOperationException("Analyse périmée : aucune correction appliquée.");
        _repair.ApplyRepair(_options);
    }
}
