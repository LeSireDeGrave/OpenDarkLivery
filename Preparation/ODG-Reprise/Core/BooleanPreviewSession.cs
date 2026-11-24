// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Detached preview with no document/history writes. Calculate is serialized by its UI owner.</summary>
public sealed class BooleanPreviewSession
{
    private readonly IDocument _document;
    private readonly IShape[] _sources;
    private readonly IShape[] _copies;
    private readonly DocumentAffine[] _transforms;
    private readonly SourceState[] _before;
    private readonly DocumentNodeLocation[] _locations;
    private readonly string[] _names;
    internal DetachedCalculation Calculation { get; }
    private bool _finished;
    public BooleanPreviewSession(IDocument document, IReadOnlyList<IShape> sources)
    {
        using var timing = InteractionPerformance.Measure("BooleanPreview.CaptureSources");
        BooleanGeometry.ValidateSelection(document, sources);
        _document = document; _sources = sources.ToArray();
        _before = _sources.Select(s => new SourceState(s)).ToArray();
        _copies = _sources.Select(s => s.Clone()).ToArray();
        Calculation = new DetachedCalculation(_copies);
        _transforms = _sources.Select(AffineGeometry.EffectiveTransform).ToArray();
        _names = _sources.Select(s => s.Name).ToArray();
        for (var i = 0; i < _copies.Length; i++)
        {
            _copies[i].Name = _names[i];
            if (_sources[i] is GroupShape)
                foreach (var pair in GroupHierarchy.Nodes(_sources[i]).Zip(GroupHierarchy.Nodes(_copies[i])))
                    pair.Second.Name = pair.First.Name;
            // Detached snapshots no longer inherit their document parent frame.
            _copies[i].DocumentTransform = _transforms[i];
        }
        _locations = _sources.Select(s => DocumentHierarchyLocator.Find(document, s)!).ToArray();
    }
    public IShape A(bool swapped) => _sources[swapped ? 1 : 0];
    public IShape B(bool swapped) => _sources[swapped ? 0 : 1];
    public ILayer LayerA(bool swapped) => _locations[swapped ? 1 : 0].Layer;
    public ILayer LayerB(bool swapped) => _locations[swapped ? 0 : 1].Layer;
    public IReadOnlyList<ILayer> Destinations => _document.Layers.Where(l => l.IsVisible && !l.IsLocked).ToArray();
    public LayerMergeDiagnostic? LayerDiagnostic(bool swapped, ILayer destination) =>
        LayerMergeDiagnostic.Analyze(LayerA(swapped), LayerB(swapped), destination);
    public string DestinationWarning(bool swapped, ILayer destination) => LayerDiagnostic(swapped, destination)?.PanelMessage ?? "";
    public bool IsCurrent()
    {
        using var timing = InteractionPerformance.Measure("BooleanPreview.IsCurrent");
        if (_finished) return false;
        for (var i = 0; i < 2; i++)
        {
            var location = DocumentHierarchyLocator.Find(_document, _sources[i]);
            if (location == null || !ReferenceEquals(location.Layer, _locations[i].Layer) ||
                !ReferenceEquals(location.ParentGroup, _locations[i].ParentGroup) || location.Index != _locations[i].Index ||
                !_before[i].Matches(_sources[i]) || _sources[i].Name != _names[i] ||
                AffineGeometry.EffectiveTransform(_sources[i]) != _transforms[i]) return false;
        }
        try { BooleanGeometry.ValidateSelection(_document, _sources); return true; }
        catch (BooleanGeometryException) { return false; }
    }
    public BooleanGeometryResult Calculate(BooleanOperation operation, bool swapped,
        Func<ITextShape, IReadOnlyList<IShape>> textConverter, CancellationToken cancellationToken = default)
        => Calculation.Calculate(operation, swapped, textConverter, cancellationToken);

    // The worker receives only detached operands and their existing result cache.
    // Document membership, live geometry and selection are checked on the UI thread.
    internal sealed class DetachedCalculation(IShape[] copies)
    {
        private readonly ConcurrentDictionary<(BooleanOperation, bool), BooleanGeometryResult> _cache = new();
        private readonly ConcurrentDictionary<(BooleanOperation, bool), ExceptionDispatchInfo> _refusals = new();
        private readonly object _calculationGate = new();
        private ExceptionDispatchInfo? _failure;
        internal void Fail(Exception exception)=>Interlocked.CompareExchange(ref _failure,ExceptionDispatchInfo.Capture(exception),null);
        internal bool TryGet(BooleanOperation operation,bool swapped,out BooleanGeometryResult? result,out bool refused)
        {
            // Readers never wait for a native PathOps call. Published results are immutable.
            if(Volatile.Read(ref _failure)!=null){result=null;refused=true;return true;}
            refused=_refusals.ContainsKey((operation,swapped));return _cache.TryGetValue((operation,swapped),out result)||refused;
        }
        internal BooleanGeometryResult Calculate(BooleanOperation operation,bool swapped,
            Func<ITextShape,IReadOnlyList<IShape>> textConverter,CancellationToken cancellationToken=default)
        {
        // One session can have multiple queued UI requests; cache/native work is serialized.
        lock (_calculationGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Volatile.Read(ref _failure)?.Throw();
            if (_refusals.TryGetValue((operation, swapped), out var refusal))
            {
                InteractionPerformance.Count("BooleanPreview.RefusalCacheHit");
                refusal.Throw();
            }
            if (!_cache.TryGetValue((operation, swapped), out var result))
            {
                using var timing = InteractionPerformance.Measure("BooleanPreview.NativeCalculation");
                try
                {
                    _cache[(operation, swapped)] = result = BooleanGeometry.Calculate(copies[swapped ? 1 : 0],
                        copies[swapped ? 0 : 1], operation, textConverter);
                }
                catch (BooleanGeometryException exception)
                {
                    // The operands are immutable detached copies, exactly as for
                    // successful previews. Repeated CanExecute reads must not
                    // recalculate the same deterministic geometry refusal.
                    _refusals[(operation, swapped)] = ExceptionDispatchInfo.Capture(exception);
                    throw;
                }
            }
            return result;
        }
        }
    }
    public void Cancel() => _finished = true;
    private static double[] GeometrySignature(IShape shape) => shape.Points.SelectMany(p => new[] { p.X, p.Y })
        .Concat(shape is IRoundedPolygonShape rounded ? rounded.RoundedGeometry.Corners.SelectMany(c =>
            new[] { c.Radius, c.StartAngle, c.SweepAngle, c.Center.X, c.Center.Y }) : Array.Empty<double>()).ToArray();

    // Validation belongs to the existing preview cache, never to history. Native
    // revisions replace repeated canonical snapshots; the public mutable Points
    // compatibility view is still compared exactly, without per-point allocation.
    private sealed class SourceState
    {
        private readonly IShape _shape;
        private readonly SourceState[]? _children;
        private readonly IShapeStateSnapshot? _fallback;
        private readonly double[]? _signature;
        private readonly long _revision;
        private readonly Point[]? _points;
        private readonly ShapeTransformState? _transform;
        private readonly DocumentAffine _matrix;
        private readonly ShapeVisualStyle _style;
        private readonly string _name;
        private readonly bool _visible, _locked, _flattened;
        private readonly ShapeEditingLocks _locks;
        private readonly Point? _groupPivot;
        private readonly PathFillRule _fillRule;
        private readonly PathDimensionCalibration? _calibration;
        private readonly ShapeTransformState[]? _contourFrames;
        internal SourceState(IShape shape)
        {
            _shape=shape;_style=shape.VisualStyle.Clone();_name=shape.Name;_visible=shape.IsVisible;
            _locked=shape.IsLocked;_flattened=shape.IsFlattened;_locks=shape.EditingLocks;
            _transform=(shape as ShapeBase)?.CaptureTransformState();_matrix=shape.DocumentTransform;_groupPivot=(shape as GroupShape)?.AffinePivot;
            if(shape is GroupShape group)
                _children=group.Children.Select(child=>new SourceState(child)).ToArray();
            else if(shape is PathShape or CompoundPathShape)
            {
                _revision=Revision(shape);_points=shape.Points.ToArray();
                _fillRule=shape is CompoundPathShape c?c.FillRule:PathFillRule.Legacy;
                _calibration=(shape as PathShape)?.DimensionCalibration;
                if(shape is CompoundPathShape compound)_contourFrames=compound.Contours.Cast<ShapeBase>().Select(c=>c.CaptureTransformState()).ToArray();
            }
            else {_fallback=ShapeStateCapture.Capture(shape);_signature=GeometrySignature(shape);}
        }
        private static long Revision(IShape shape)=>shape switch {PathShape p=>p.GeometryRevision,CompoundPathShape p=>p.GeometryRevision,_=>-1};
        internal bool Matches(IShape shape)
        {
            InteractionPerformance.Count("BooleanPreview.SourcesExamined");
            if(!ReferenceEquals(shape,_shape)||shape.Name!=_name||shape.IsVisible!=_visible||shape.IsLocked!=_locked||
                shape.IsFlattened!=_flattened||shape.EditingLocks!=_locks||!ShapeStateCapture.StyleEquals(_style,shape.VisualStyle)||
                _matrix!=shape.DocumentTransform||_transform!=null&&shape is ShapeBase native&&!native.MatchesTransformState(_transform)||
                !Nullable.Equals(_groupPivot,(shape as GroupShape)?.AffinePivot))return false;
            if(_children!=null)
            {
                var children=((GroupShape)shape).Children;
                if(children.Count!=_children.Length)return false;
                for(int i=0;i<_children.Length;i++)if(!_children[i].Matches(children[i]))return false;
                return true;
            }
            if(_points!=null)
            {
                if(Revision(shape)!=_revision||_fillRule!=(shape is CompoundPathShape c?c.FillRule:PathFillRule.Legacy)||
                    _calibration!=(shape as PathShape)?.DimensionCalibration||shape.Points.Count!=_points.Length)return false;
                if(shape is CompoundPathShape compound)
                {
                    if(compound.Contours.Count!=_contourFrames!.Length)return false;
                    for(int i=0;i<_contourFrames.Length;i++)if(!((ShapeBase)compound.Contours[i]).MatchesTransformState(_contourFrames[i]))return false;
                }
                InteractionPerformance.Count("BooleanPreview.PointsCompared",_points.Length);
                for(int i=0;i<_points.Length;i++)if(!_points[i].X.Equals(shape.Points[i].X)||!_points[i].Y.Equals(shape.Points[i].Y))return false;
                return true;
            }
            return _fallback!.StateEquals(ShapeStateCapture.Capture(shape))&&_signature!.SequenceEqual(GeometrySignature(shape));
        }
    }
    public IShape Apply(BooleanOperation operation, bool swapped, Action<IReadOnlyList<IShape>>? select = null, ILayer? destination = null)
    {
        if (!IsCurrent()) throw new BooleanGeometryException("Les sources ont changé. Relancez la prévisualisation.");
        Calculation.TryGet(operation,swapped,out var result,out _);
        if (result?.CanApply != true) throw new BooleanGeometryException("Aucun résultat applicable n’a été prévisualisé.");
        var command = new BooleanHistoryCommand(_document, A(swapped), B(swapped), result.Shape!, operation, select, destination);
        _finished = true;
        _document.History.Push(command);
        return result.Shape!;
    }
}

internal sealed class BooleanHistoryCommand : ICommand
{
    private readonly IDocument _document;
    private readonly IShape _a, _b, _result;
    private readonly DocumentNodeLocation _la, _lb;
    private readonly DocumentNodeLocation _destination;
    private readonly Action<IReadOnlyList<IShape>>? _select;
    private readonly int _resultIndex;
    public BooleanHistoryCommand(IDocument document, IShape a, IShape b, IShape result, BooleanOperation operation,
        Action<IReadOnlyList<IShape>>? select, ILayer? destination = null)
    {
        BooleanGeometry.ValidateSelection(document, new[] { a, b });
        _document = document; _a = a; _b = b; _result = result; _select = select;
        _la = DocumentHierarchyLocator.Find(document, a)!; _lb = DocumentHierarchyLocator.Find(document, b)!;
        destination ??= _la.Layer;
        if (!document.Layers.Contains(destination) || !destination.IsVisible || destination.IsLocked)
            throw new BooleanGeometryException("Le calque destination doit être présent, visible et déverrouillé.");
        // Replace the source in its original parent; an unrelated layer receives a root at the end.
        _destination = ReferenceEquals(destination, _la.Layer) ? _la : ReferenceEquals(destination, _lb.Layer) ? _lb
            : new DocumentNodeLocation(destination, null, destination.Shapes.Count, Array.Empty<IGroupShape>());
        // The preview result already has a document frame (native for groups). Compensate only
        // the destination parent frame so inserting it cannot transform it again.
        _result.DocumentTransform = (_destination.ParentGroup is { } parent
            ? AffineGeometry.EffectiveTransform(parent).Inverse() : DocumentAffine.Identity) * _result.DocumentTransform;
        _resultIndex = _destination.Index - new[] { _la, _lb }.Count(l =>
            ReferenceEquals(l.Layer, _destination.Layer) && ReferenceEquals(l.ParentGroup, _destination.ParentGroup) && l.Index < _destination.Index);
        Name = BooleanGeometry.Name(operation);
    }
    public string Name { get; }
    public void Execute()
    {
        foreach (var location in new[] { _la, _lb }.OrderByDescending(l => l.Index)) location.RemoveAtIndex();
        _destination.Insert(_resultIndex, _result);
        _select?.Invoke(new[] { _result }); _document.NotifyModified();
    }
    public void Undo()
    {
        DocumentHierarchyLocator.Find(_document, _result)!.RemoveAtIndex();
        foreach (var item in new[] { (Shape: _a, Location: _la), (Shape: _b, Location: _lb) }.OrderBy(i => i.Location.Index))
            item.Location.Insert(item.Location.Index, item.Shape);
        _select?.Invoke(new[] { _a, _b }); _document.NotifyModified();
    }
}
