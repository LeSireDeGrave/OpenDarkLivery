// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using OpenDark.DocumentContracts;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using ContractFillRule = OpenDark.DocumentContracts.FillRule;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Host-owned adapter. No loader, mutable document reference, UI framework or arbitrary edit delegate
/// crosses the contracts assembly. Calls are synchronous and bound to the creating (host UI) thread.</summary>
internal sealed class DocumentContractSession : IDocumentContractSession
{
    internal const int MaxObjects = 20_000, MaxNodes = 100_000, MaxDepth = 32;
    private readonly Document _document;
    private readonly SelectionService _selection;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly Guid _session = Guid.NewGuid();
    private readonly ConditionalWeakTable<IShape, Identity> _identities = new();
    private sealed class Identity { internal readonly Guid Id = Guid.NewGuid(); }
    private long _sequence;
    private bool _busy, _disposed;
    // Internal deterministic fault probes only; never part of the public contract or retained by History.
    internal Action<ContractEditStage>? FaultProbe { get; set; }
    internal DocumentContractSession(Document document, SelectionService selection)
    { _document = document; _selection = selection; document.StateChanged += Changed; }
    private void Changed(object? sender, EventArgs e) => _sequence++;
    private void CheckThread()
    { if (Environment.CurrentManagedThreadId != _thread) throw new InvalidOperationException("Use the document owner's thread."); }
    private void CheckRead()
    {
        CheckThread(); ObjectDisposedException.ThrowIf(_disposed, this);
        if (_busy || _document.ContractMutationActive) throw new InvalidOperationException("Document session is busy.");
    }
    public DocumentSnapshot Capture(SnapshotScope scope, CancellationToken cancellationToken = default)
    {
        CheckRead(); if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));
        _busy = true;
        try
        {
            var revision = Revision(cancellationToken);
            var selected = _selection.GetSelectedShapes().ToArray();
            using var read = new DocumentHierarchyReadScope();
            if (selected.Any(s => DocumentHierarchyLocator.Find(_document, s) == null))
                throw new InvalidOperationException("Selection does not belong to this document.");
            var selectedSet = selected.ToHashSet();
            var roots = scope == SnapshotScope.Document ? _document.Layers.SelectMany(l => l.Shapes).ToArray()
                : selected.Where(s => { for (var p = AffineGeometry.Parent(s); p != null; p = AffineGeometry.Parent(p)) if (selectedSet.Contains(p)) return false; return true; }).ToArray();
            var objects = 0; var nodes = 0;
            ShapeSnapshot CaptureShape(IShape s, Guid layer, Guid? parent, bool visible, bool locked, int depth)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++objects > MaxObjects || depth > MaxDepth) throw new InvalidOperationException("Snapshot object/depth budget exceeded.");
                var kind = Kind(s); GeometrySnapshot? geometry = null;
                if (s is ITypedPathShape path)
                {
                    var contours = ImmutableArray.CreateBuilder<ContourSnapshot>();
                    var contourIndex = 0;
                    foreach (var contour in ContourGeometry.Contours(path))
                    {
                        nodes = checked(nodes + contour.Nodes.Count);
                        if (nodes > MaxNodes) throw new InvalidOperationException("Snapshot node budget exceeded.");
                        contours.Add(new(contourIndex++, contour.IsClosed,
                            contour.Nodes.Select(n => new PathNodeSnapshot(n.Id, Point(n.Position), n.CornerRadius, (CornerKind)n.CornerProfile, (NodeKind)n.NodeType)).ToImmutableArray(),
                            contour.Segments.Select(x => x is PathCubicBezierSegment b
                                ? new PathSegmentSnapshot(x.Id, SegmentKind.CubicBezier, x.StartNodeId, x.EndNodeId, Point(b.Control1), Point(b.Control2))
                                : new PathSegmentSnapshot(x.Id, SegmentKind.Line, x.StartNodeId, x.EndNodeId)).ToImmutableArray()));
                    }
                    geometry = new(s is CompoundPathShape cp ? (ContractFillRule)cp.FillRule : ContractFillRule.Legacy, contours.ToImmutable());
                }
                var effectiveVisible = visible && s.IsVisible; var effectiveLocked = locked || s.IsLocked || s.EditingLocks != ShapeEditingLocks.None;
                var children = kind == VectorShapeKind.Group ? ((IGroupShape)s).Children.Select(c => CaptureShape(c, layer, s.Id, effectiveVisible, effectiveLocked, depth + 1)).ToImmutableArray() : ImmutableArray<ShapeSnapshot>.Empty;
                return new(s.Id, s.Name, s.Type.ToString(), kind, layer, parent, effectiveVisible, effectiveLocked, s.IsFlattened,
                    Matrix(AffineGeometry.EffectiveTransform(s)), kind == VectorShapeKind.Group ? StyleSnapshot.Group(s.VisualStyle.Opacity) : Style(s.VisualStyle), geometry, children);
            }
            var snapshots = roots.Select(s =>
            {
                var at = DocumentHierarchyLocator.Find(_document, s)!;
                return CaptureShape(s, at.Layer.Id, at.ParentGroup?.Id,
                    at.Layer.IsVisible && at.Ancestors.All(g => g.IsVisible), at.IsEffectivelyLocked, 0);
            }).ToImmutableArray();
            var layers = _document.Layers.Select(l => new LayerSnapshot(l.Id, l.Name, l.IsVisible, l.IsLocked, l.Shapes.Select(s => s.Id).ToImmutableArray())).ToImmutableArray();
            if (revision != Revision(cancellationToken)) throw new InvalidOperationException("Document changed during capture.");
            var page = _document.PageBounds;
            return new(ContractSchema.Version, revision, new(page.MinX, page.MinY, page.MaxX, page.MaxY), _document.ActiveLayerId, scope,
                layers, snapshots, new(selected.Select(s => s.Id).ToImmutableArray()));
        }
        finally { _busy = false; }
    }
    public TransactionResult Insert(InsertVectorGroup operation, CancellationToken cancellationToken = default)
    {
        if (Environment.CurrentManagedThreadId != _thread) return Result(TransactionStatus.WrongThread, "Use the document owner's thread.");
        if (_disposed) return Result(TransactionStatus.Disposed, "Session disposed.");
        if (_busy || _document.ContractMutationActive) return Result(TransactionStatus.Busy, "A document operation is already in progress.");
        _busy = true;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (operation == null) return Result(TransactionStatus.Invalid, "Operation is required.");
            if (operation.ExpectedRevision != Revision(cancellationToken)) return Result(TransactionStatus.StaleRevision, "Document revision changed. Capture again.");
            var layer = _document.Layers.SingleOrDefault(l => l.Id == operation.LayerId);
            if (layer == null || layer.IsLocked || !layer.IsVisible || operation.Index < 0 || operation.Index > layer.Shapes.Count)
                return Result(TransactionStatus.Invalid, "Destination layer is missing, locked, hidden or has an invalid insertion index.");
            if (string.IsNullOrWhiteSpace(operation.HistoryName) || operation.HistoryName.Length > 128) throw new ArgumentException("Invalid history label.");
            FaultProbe?.Invoke(ContractEditStage.Preparing);
            var existing = ExistingIds(cancellationToken);
            var shapes = 0; var nodes = 0;
            var group = Prepare(operation.Group, existing, ref shapes, ref nodes, 0, cancellationToken) as GroupShape;
            if (group == null) throw new ArgumentException("Insertion root must be a group.");
            foreach (var leaf in GroupHierarchy.Leaves(group))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var transform = AffineGeometry.EffectiveTransform(leaf);
                if (!transform.TryInverse(out _)) throw new ArgumentException("Invalid composed transform.");
                if (leaf is ITypedPathShape path)
                    foreach (var contour in ContourGeometry.Contours(path))
                    {
                        foreach (var node in contour.Nodes) { var at = transform.Apply(node.Position); Coordinate(at.X); Coordinate(at.Y); }
                        foreach (var curve in contour.Segments.OfType<PathCubicBezierSegment>())
                            foreach (var control in new[] { curve.Control1, curve.Control2 }) { var at = transform.Apply(control); Coordinate(at.X); Coordinate(at.Y); }
                    }
            }
            cancellationToken.ThrowIfCancellationRequested();
            // Preparation is detached. Recheck after preparation before reserving native state.
            if (operation.ExpectedRevision != Revision(cancellationToken)) return Result(TransactionStatus.StaleRevision, "Document changed during preparation.");
            var command = new ControlledGroupInsertion(_document, _selection, layer, group, operation.Index, operation.HistoryName, operation.SelectInsertedGroup, _thread);
            var warnings = command.ApplyInitial(FaultProbe, cancellationToken);
            return new(warnings.Count == 0 ? TransactionStatus.Applied : TransactionStatus.AppliedWithWarnings,
                warnings.Count == 0 ? "Group inserted." : "Group inserted; one or more observers failed.", group.Id, warnings.ToImmutableArray());
        }
        catch (OperationCanceledException) { return Result(TransactionStatus.Cancelled, "Cancelled before publication; no insertion applied."); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return Result(TransactionStatus.Invalid, e.Message); }
        catch (Exception e) { return Result(TransactionStatus.Failed, "Insertion rolled back: " + e.GetType().Name); }
        finally { _busy = false; }
    }
    private static TransactionResult Result(TransactionStatus status, string message) => new(status, message, null, ImmutableArray<string>.Empty);
    private DocumentRevision Revision(CancellationToken token)
    {
        using var stream = new FingerprintStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        var page = _document.PageBounds; writer.Write(page.MinX); writer.Write(page.MinY); writer.Write(page.MaxX); writer.Write(page.MaxY);
        writer.Write(_document.ActiveLayerId.ToByteArray()); writer.Write(_document.Title); writer.Write(_document.Author);
        var count = 0; var seen = new HashSet<IShape>(ReferenceEqualityComparer.Instance);
        void Shape(IShape s, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (++count > MaxObjects || depth > MaxDepth || !seen.Add(s)) throw new InvalidOperationException("Invalid or excessive document hierarchy.");
            writer.Write(s.Id.ToByteArray()); writer.Write(_identities.GetValue(s, _ => new Identity()).Id.ToByteArray());
            writer.Write(s.Name); writer.Write(s.Type.ToString()); writer.Write(s.IsVisible); writer.Write(s.IsLocked); writer.Write((int)s.EditingLocks); writer.Write(s.IsFlattened);
            var m = s.DocumentTransform; writer.Write(m.A); writer.Write(m.B); writer.Write(m.C); writer.Write(m.D); writer.Write(m.E); writer.Write(m.F);
            if (s is PathShape path) writer.Write(path.GeometryRevision);
            else if (s is CompoundPathShape cp) { writer.Write(cp.GeometryRevision); writer.Write((int)cp.FillRule); }
            else if (s is not IGroupShape)
            {
                var b = s.GetWorldBounds(); writer.Write(b.MinX); writer.Write(b.MinY); writer.Write(b.MaxX); writer.Write(b.MaxY); writer.Write(s.RotationDegrees);
                if (s is ITextShape text) writer.Write(text.Content);
            }
            using (var json = new Utf8JsonWriter(stream)) JsonSerializer.Serialize(json, s.VisualStyle);
            if (s is IGroupShape group) { writer.Write(group.Children.Count); foreach (var child in group.Children) Shape(child, depth + 1); }
        }
        writer.Write(_document.Layers.Count);
        foreach (var layer in _document.Layers)
        {
            writer.Write(layer.Id.ToByteArray()); writer.Write(layer.Name); writer.Write(layer.IsVisible); writer.Write(layer.IsLocked); writer.Write(layer.Shapes.Count);
            foreach (var shape in layer.Shapes) Shape(shape, 0);
        }
        writer.Flush(); return new(_session, _sequence, stream.Finish());
    }
    private HashSet<Guid> ExistingIds(CancellationToken token)
    {
        var ids = new HashSet<Guid>(); var count = 0;
        foreach (var s in _document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes))
        {
            token.ThrowIfCancellationRequested(); ids.Add(s.Id);
            if (s is not ITypedPathShape p) continue;
            foreach (var c in ContourGeometry.Contours(p))
            {
                ids.Add(c.Id);
                foreach (var n in c.Nodes) { if (++count > 250_000) throw new InvalidOperationException("Existing node identity budget exceeded."); ids.Add(n.Id); }
                foreach (var segment in c.Segments) ids.Add(segment.Id);
            }
        }
        return ids;
    }
    private static IShape Prepare(VectorShapeDefinition data, HashSet<Guid> ids, ref int count, ref int nodes, int depth, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (data == null || ++count > MaxObjects || depth > MaxDepth || data.Id == Guid.Empty || !ids.Add(data.Id) || string.IsNullOrWhiteSpace(data.Name) || data.Name.Length > 256)
            throw new ArgumentException("Invalid, duplicate or excessive shape definition.");
        if (data.Children.IsDefault) throw new ArgumentException("Children must be initialized.");
        var m = data.LocalToParent;
        foreach (var n in new[] { m.A, m.B, m.C, m.D, m.E, m.F }) Coordinate(n);
        var matrix = new DocumentAffine(m.A, m.B, m.C, m.D, m.E, m.F);
        if (!matrix.TryInverse(out _)) throw new ArgumentException("Non-invertible transform.");
        IShape result;
        if (data.Kind == VectorShapeKind.Group)
        {
            if (data.Geometry != null || data.Children.Length == 0) throw new ArgumentException("A group needs children and no geometry.");
            var children = new List<IShape>();
            foreach (var child in data.Children) children.Add(Prepare(child, ids, ref count, ref nodes, depth + 1, token));
            result = new GroupShape(children, data.Id, data.Name);
        }
        else
        {
            if (data.Kind is not (VectorShapeKind.Path or VectorShapeKind.CompoundPath) || data.Children.Length != 0 || data.Geometry == null ||
                data.Geometry.Contours.IsDefaultOrEmpty || !Enum.IsDefined(data.Geometry.FillRule)) throw new ArgumentException("Unsupported geometry definition.");
            if (data.Kind == VectorShapeKind.Path && (data.Geometry.Contours.Length != 1 || data.Geometry.FillRule != ContractFillRule.Legacy))
                throw new ArgumentException("Explicit fill rules require CompoundPath.");
            var contours = new List<ITypedPathShape>();
            var contourIndex = 0;
            foreach (var c in data.Geometry.Contours)
            {
                token.ThrowIfCancellationRequested();
                if (c == null || c.Index != contourIndex++ || c.Nodes.IsDefaultOrEmpty || c.Nodes.Length < 2 || c.Segments.IsDefault ||
                    c.Segments.Length != c.Nodes.Length - (c.IsClosed ? 0 : 1)) throw new ArgumentException("Invalid contour topology.");
                nodes = checked(nodes + c.Nodes.Length); if (nodes > MaxNodes) throw new ArgumentException("Insertion node budget exceeded.");
                var nativeNodes = new List<PathNode>();
                foreach (var n in c.Nodes)
                {
                    if (n == null || n.Id == Guid.Empty || !ids.Add(n.Id) || !Enum.IsDefined(n.Corner) || !Enum.IsDefined(n.Kind) || n.CornerRadiusMm < 0) throw new ArgumentException("Invalid node.");
                    Coordinate(n.Position.X); Coordinate(n.Position.Y); Coordinate(n.CornerRadiusMm);
                    nativeNodes.Add(new(new(n.Position.X, n.Position.Y), n.Id, n.CornerRadiusMm, (CornerProfile)n.Corner, (BezierNodeType)n.Kind));
                }
                var segments = new List<IPathSegment>();
                for (var i = 0; i < c.Segments.Length; i++)
                {
                    var s = c.Segments[i];
                    if (s == null || s.Id == Guid.Empty || !ids.Add(s.Id) || s.StartNodeId != c.Nodes[i].Id || s.EndNodeId != c.Nodes[(i + 1) % c.Nodes.Length].Id)
                        throw new ArgumentException("Segments must follow canonical node order with unique IDs.");
                    if (s.Kind == SegmentKind.Line)
                    {
                        if (s.Control1 != default || s.Control2 != default) throw new ArgumentException("Line control points must be zero.");
                        segments.Add(new PathLineSegment(s.Id, s.StartNodeId, s.EndNodeId));
                    }
                    else if (s.Kind == SegmentKind.CubicBezier)
                    {
                        Coordinate(s.Control1.X); Coordinate(s.Control1.Y); Coordinate(s.Control2.X); Coordinate(s.Control2.Y);
                        segments.Add(new PathCubicBezierSegment(s.Id, s.StartNodeId, s.EndNodeId, new(s.Control1.X, s.Control1.Y), new(s.Control2.X, s.Control2.Y)));
                    }
                    else throw new ArgumentException("Unsupported segment kind.");
                }
                var contourId = data.Id;
                if (data.Kind == VectorShapeKind.CompoundPath) { do { contourId = Guid.NewGuid(); } while (!ids.Add(contourId)); }
                contours.Add(new PathShape(nativeNodes, segments, c.IsClosed, new StrokeStyle(), contourId, data.Name));
            }
            result = data.Kind == VectorShapeKind.Path ? contours[0] : new CompoundPathShape(contours, data.Name, id: data.Id, preserveContourNames: true) { FillRule = (PathFillRule)data.Geometry.FillRule };
        }
        if (result is GroupShape)
        {
            if (data.Style == null || data.Style.Dashes.IsDefault || data.Style.Dashes.Length != 0 ||
                (data.Style with { Dashes = ImmutableArray<double>.Empty }) != StyleSnapshot.Group(data.Style.Opacity))
                throw new ArgumentException("Groups support only canonical opacity style.");
            result.VisualStyle.Opacity = data.Style.Opacity;
        }
        else SetStyle(result.VisualStyle, data.Style);
        result.DocumentTransform = matrix; return result;
    }
    private static void Coordinate(double n)
    { if (!double.IsFinite(n) || Math.Abs(n) > ProjectPersistenceLimits.MaxCoordinateMagnitude) throw new ArgumentException("Coordinate/transform out of range."); }
    private static void SetStyle(ShapeVisualStyle target, StyleSnapshot style)
    {
        if (style == null || style.HasUnsupportedEffects || style.Dashes.IsDefault || style.Dashes.Length > StrokeStyle.MaxDashPatternEntries ||
            !Enum.IsDefined(style.Cap) || !Enum.IsDefined(style.Join) || !double.IsFinite(style.DashOffset)) throw new ArgumentException("Unsupported style.");
        foreach (var dash in style.Dashes) if (!double.IsFinite(dash) || dash <= 0) throw new ArgumentException("Invalid dash pattern.");
        target.FillEnabled = style.FillEnabled; target.FillColor = Color(style.Fill); target.Opacity = style.Opacity;
        target.Stroke = new StrokeStyle { IsEnabled = style.StrokeEnabled, Color = Color(style.Stroke), Width = style.StrokeWidthMm,
            Cap = (StrokeCap)style.Cap, LineJoin = (StrokeJoin)style.Join, MiterLimit = style.MiterLimit,
            DashStyle = style.Dashes.Length == 0 ? StrokeDashStyle.Solid : StrokeDashStyle.Custom, DashOffset = style.DashOffset };
        if (style.Dashes.Length != 0) target.Stroke.DashPattern = style.Dashes;
    }
    private static StyleSnapshot Style(ShapeVisualStyle s) => new(s.FillEnabled, Color(s.FillColor), s.Opacity,
        s.Stroke.IsEnabled, Color(s.Stroke.Color), s.Stroke.Width, (LineCap)s.Stroke.Cap, (OpenDark.DocumentContracts.LineJoin)s.Stroke.LineJoin,
        s.Stroke.MiterLimit, s.Stroke.EffectiveDashPattern.ToImmutableArray(), s.Stroke.DashOffset,
        s.FillGradient != null || s.StainedGlass != null || s.Shadow.Enabled || s.Stroke.StartMarker != StrokeMarker.None || s.Stroke.EndMarker != StrokeMarker.None);
    private static VectorShapeKind Kind(IShape s) => s is CompoundPathShape ? VectorShapeKind.CompoundPath : s is PathShape ? VectorShapeKind.Path : s.GetType() == typeof(GroupShape) ? VectorShapeKind.Group : VectorShapeKind.Unsupported;
    private static Point2 Point(Core.Point p) => new(p.X, p.Y);
    private static Affine2 Matrix(DocumentAffine m) => new(m.A, m.B, m.C, m.D, m.E, m.F);
    private static ColorRgba Color(VectorColor c) => new(c.R, c.G, c.B, c.A);
    private static VectorColor Color(ColorRgba c) => new(c.R, c.G, c.B, c.A);
    public void Dispose()
    {
        CheckThread(); if (_busy || _document.ContractMutationActive) throw new InvalidOperationException("Session is busy.");
        if (_disposed) return; _disposed = true; _document.StateChanged -= Changed;
    }
    private sealed class FingerprintStream : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _bytes;
        internal string Finish() => Convert.ToHexString(_hash.GetHashAndReset());
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes)
        { if ((_bytes += bytes.Length) > 64 * 1024 * 1024) throw new InvalidOperationException("Revision fingerprint budget exceeded."); _hash.AppendData(bytes); }
        protected override void Dispose(bool disposing) { if (disposing) _hash.Dispose(); base.Dispose(disposing); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => _bytes; public override long Position { get => _bytes; set => throw new NotSupportedException(); }
        public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
    }
}
