// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ShapePropertiesViewModel
{
    private SurfaceWorker? _surfaceWorker;
    private ITypedPathShape? _surfacePath;
    private long _surfaceRevision, _surfaceTicket;
    private DocumentAffine _surfaceMatrix;
    private PathFillRule _surfaceFillRule;
    private SurfaceStroke _surfaceStroke;
    private bool _surfaceReady, _surfaceDisposed;
    private bool _surfaceGesture;
    private double? _surfaceValue;
    private double? _pathLength;
    private bool _pathLengthReady;
    internal double? DeferredPathLength => _pathLengthReady?_pathLength:null;
    internal double LastPathLengthWorkerMilliseconds {get;private set;}
    internal double LastSurfaceWorkerMilliseconds { get; private set; }
    private readonly record struct SurfaceStroke(bool Enabled,double Width,StrokeCap Cap,StrokeJoin Join,double Miter)
    {
        internal static SurfaceStroke Capture(ITypedPathShape path) => new(path.Stroke.IsEnabled,path.Stroke.Width,path.Stroke.Cap,path.Stroke.LineJoin,path.Stroke.MiterLimit);
        internal StrokeStyle Create() => new(){IsEnabled=Enabled,Width=Width,Cap=Cap,LineJoin=Join,MiterLimit=Miter};
    }

    private static long SurfaceRevision(ITypedPathShape path) => path switch
    { PathShape p => p.GeometryRevision, CompoundPathShape p => p.GeometryRevision, _ => -1 };
    private static PathFillRule SurfaceFillRule(ITypedPathShape path) =>
        path is CompoundPathShape compound ? compound.FillRule : PathFillRule.Legacy;
    private string FormatSurface(double? value) => value is { } area ? area.ToString("F2", _culture) + " mm²" : "—";
    internal string ReadPathLength(ITypedPathShape path,CultureInfo culture)
    {
        if(path.Nodes.Count<256 || SurfaceRevision(path)<0 || !ReferenceEquals(GetSelectedShape(),path))
            return PathRoundedGeometry.Length(path,AffineGeometry.EffectiveTransform(path)).ToString("F3",culture)+" mm";
        _=ReadSurface();
        return !_pathLengthReady?"Calcul…":_pathLength is { } length&&double.IsFinite(length)?length.ToString("F3",culture)+" mm":"—";
    }

    private string ReadSurface()
    {
        var shape = GetSelectedShape();
        if (_surfaceDisposed) return "—";
        if (shape is not ITypedPathShape path || path.Nodes.Count < 256 || SurfaceRevision(path) < 0)
        {
            if (_surfacePath != null) { _surfaceTicket++; _surfaceWorker?.CancelPending(); _surfacePath = null; }
            return FormatSurface(ShapeArea.Calculate(shape));
        }
        var revision = SurfaceRevision(path);
        var matrix = AffineGeometry.EffectiveTransform(path);
        var rule = SurfaceFillRule(path);
        var stroke = SurfaceStroke.Capture(path);
        if (!ReferenceEquals(_surfacePath, path) || revision != _surfaceRevision || matrix != _surfaceMatrix || rule != _surfaceFillRule || stroke != _surfaceStroke)
        {
            using var timing = InteractionPerformance.Measure("Properties.Surface.Snapshot");
            _surfacePath = path; _surfaceRevision = revision; _surfaceMatrix = matrix; _surfaceFillRule = rule; _surfaceStroke = stroke; _surfaceReady = false;
            _pathLengthReady=false;_pathLength=null;
            var work = new SurfaceWork(++_surfaceTicket, PathCanonicalState.Capture(path), matrix, path is CompoundPathShape,stroke);
            (_surfaceWorker ??= new SurfaceWorker(this)).Enqueue(work);
            InteractionPerformance.Count("Properties.Surface.Requested");
        }
        else InteractionPerformance.Count("Properties.Surface.CacheHit");
        return _surfaceReady ? FormatSurface(_surfaceValue) : "Calcul…";
    }

    private bool IsCurrentSurface(long ticket) => !_surfaceDisposed && ticket==_surfaceTicket && _surfacePath is { } path &&
        ReferenceEquals(GetSelectedShape(),path) && SurfaceRevision(path)==_surfaceRevision &&
        AffineGeometry.EffectiveTransform(path)==_surfaceMatrix && SurfaceFillRule(path)==_surfaceFillRule && SurfaceStroke.Capture(path)==_surfaceStroke;
    private void ReceivePathLength(long ticket,double? value,double milliseconds)
    {
        if(!IsCurrentSurface(ticket))return;
        _pathLength=value;_pathLengthReady=true;LastPathLengthWorkerMilliseconds=milliseconds;
        if(!_surfaceGesture)RaisePropertyChanged(nameof(DeferredPathLength));
    }
    private void ReceiveSurface(long ticket, double? value, double milliseconds)
    {
        // Dispatcher callback. A finished computation cannot publish a value for
        // a different selection, geometry revision, fill rule or parent frame.
        if(!IsCurrentSurface(ticket))return;
        _surfaceValue = value; _surfaceReady = true; LastSurfaceWorkerMilliseconds = milliseconds;
        if (!_surfaceGesture) RaisePropertyChanged(nameof(Surface));
    }
    private void DisposeSurface()
    { _surfaceDisposed = true; _surfaceTicket++; _surfacePath = null; _surfaceWorker?.Dispose(); _surfaceWorker = null; }
    private void InvalidateSurfaceSelection()
    {
        if (_surfacePath == null || ReferenceEquals(_surfacePath,GetSelectedShape())) return;
        _surfaceTicket++;_surfacePath=null;_surfaceReady=false;_surfaceWorker?.CancelPending();
    }

    // Values only: never includes the live document, selection or an Avalonia control.
    private sealed record SurfaceWork(long Ticket, PathCanonicalState State, DocumentAffine Matrix, bool Compound,SurfaceStroke Stroke)
    {
        internal ITypedPathShape Materialize()
        {
            var contours = State.Contours.Select(state =>
            {
                var path = new PathShape(state.Nodes.Select(n => new PathNode(n.Position)),null,state.IsClosed,new StrokeStyle(),name:"Surface snapshot");
                path.RestoreCanonical(state);
                return path;
            }).ToArray();
            ITypedPathShape source = Compound ? new CompoundPathShape(contours,name:"Surface snapshot",preserveContourNames:true) { FillRule = State.FillRule } : contours[0];
            // Compound constructor historically clones native contours. Restore
            // their exact canonical frames as the UI path conversion does.
            if (source is CompoundPathShape compound) compound.RestoreCanonical(State);
            source.VisualStyle.Stroke=Stroke.Create();
            source.DocumentTransform = Matrix;
            return source;
        }
    }

    private sealed class SurfaceWorker : IDisposable
    {
        private readonly object _gate = new();
        private readonly WeakReference<ShapePropertiesViewModel> _receiver;
        private SurfaceWork? _pending;
        private bool _running, _disposed;
        private long _latestTicket;
        internal SurfaceWorker(ShapePropertiesViewModel receiver) => _receiver = new(receiver);
        internal void Enqueue(SurfaceWork work)
        {
            lock (_gate)
            {
                if (_disposed) return;
                _pending = work; // bounded: current computation plus latest request
                _latestTicket=work.Ticket;
                if (_running) return;
                _running = true;
                _ = Task.Run(Process);
            }
        }
        internal void CancelPending() { lock (_gate) { _pending = null;_latestTicket=-1; } }
        public void Dispose() { lock (_gate) { _disposed = true; _pending = null; } }
        private void Process()
        {
            while (true)
            {
                SurfaceWork work;
                lock (_gate)
                {
                    if (_disposed || _pending == null) { _running = false; return; }
                    work = _pending; _pending = null;
                }
                var watch = Stopwatch.StartNew();
                double? value;
                var lengthPublished=false;
                try
                {
                    var source=work.Materialize();
                    var length=PathRoundedGeometry.Length(source,work.Matrix);
                    var lengthElapsed=watch.Elapsed.TotalMilliseconds;
                    lock(_gate)
                    {
                        if(_disposed){_running=false;return;}
                        if(_latestTicket!=work.Ticket)continue;
                        var receiver=_receiver;var ticket=work.Ticket;
                        Dispatcher.UIThread.Post(()=>{if(receiver.TryGetTarget(out var target))target.ReceivePathLength(ticket,length,lengthElapsed);},DispatcherPriority.Background);
                        lengthPublished=true;
                    }
                    watch.Restart();value=ShapeArea.Calculate(source);
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
                {
                    value = null;
                    if(!lengthPublished)
                    {
                        var receiver=_receiver;var ticket=work.Ticket;var elapsed=watch.Elapsed.TotalMilliseconds;
                        Dispatcher.UIThread.Post(()=>{if(receiver.TryGetTarget(out var target))target.ReceivePathLength(ticket,null,elapsed);},DispatcherPriority.Background);
                    }
                }
                watch.Stop();
                lock (_gate)
                {
                    if (_disposed) { _running = false; return; }
                    if(_latestTicket!=work.Ticket)continue;
                    var receiver = _receiver;
                    var ticket = work.Ticket; var elapsed = watch.Elapsed.TotalMilliseconds;
                    Dispatcher.UIThread.Post(() => { if (receiver.TryGetTarget(out var target)) target.ReceiveSurface(ticket, value, elapsed); }, DispatcherPriority.Background);
                }
            }
        }
    }
}
