// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Shared snapshot/transaction plumbing only; offset and repair calculations stay separate.</summary>
public sealed class ContourPreviewSession
{
    private readonly IDocument _document;
    private readonly DocumentNodeLocation _location;
    private readonly IShapeStateSnapshot _before;
    private readonly Point[] _points;
    private readonly double[] _radii;
    private readonly IShape _copy;
    private readonly object _gate = new();
    private bool _finished;
    private OffsetOptions? _offsetOptions;
    private OffsetResult? _offset;
    private RepairOptions? _repairOptions;
    private RepairResult? _repair;
    public IShape Source { get; }
    public bool IsRepair { get; }
    public ContourPreviewSession(IDocument document,IShape source,bool repair)
    {
        _document=document; Source=source; IsRepair=repair; _location=ContourGeometry.ValidateSource(document,source);
        if (repair && source is not ITypedPathShape) throw new ContourToolException("Sélectionnez un Path éditable pour Analyser / Réparer.");
        if (!repair && source is not ITextShape && ShapeTopologyInspector.GetTopology(source)!=ShapeTopology.Closed)
            throw new ContourToolException($"Cette opération nécessite une forme fermée. Objet concerné : {source.Name}.");
        _before=ShapeStateCapture.Capture(source); _points=source.Points.ToArray(); _radii=Radii(source);
        _copy=source is ITypedPathShape path ? ContourGeometry.PathCopy(path) : source.Clone(); _copy.Name=source.Name;
    }
    public bool IsCurrent()
    {
        if (_finished) return false;
        try
        {
            var current=ContourGeometry.ValidateSource(_document,Source);
            return ReferenceEquals(current.Layer,_location.Layer) && ReferenceEquals(current.ParentGroup,_location.ParentGroup) && current.Index==_location.Index &&
                _before.StateEquals(ShapeStateCapture.Capture(Source)) && _points.SequenceEqual(Source.Points) && _radii.SequenceEqual(Radii(Source)) && Source.Name==_copy.Name;
        }
        catch (ContourToolException) { return false; }
    }
    private static double[] Radii(IShape source) => source is IRoundedPolygonShape p ? p.RoundedGeometry.Corners.Select(c=>c.Radius).ToArray() : Array.Empty<double>();
    public OffsetResult Offset(OffsetOptions options,Func<ITextShape,IReadOnlyList<IShape>> converter,CancellationToken token=default)
    {
        if (IsRepair) throw new InvalidOperationException("Session de réparation.");
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (_offset!=null && options==_offsetOptions) return _offset;
            var result=OffsetGeometry.Calculate(_copy,options,converter,token); _offsetOptions=options; return _offset=result;
        }
    }
    public RepairResult Repair(RepairOptions options,CancellationToken token=default)
    {
        if (!IsRepair) throw new InvalidOperationException("Session de décalage.");
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (_repair!=null && options==_repairOptions) return _repair;
            var result=PathRepairGeometry.Calculate((ITypedPathShape)_copy,options); _repairOptions=options; return _repair=result;
        }
    }
    public void Cancel() => _finished=true;
    public void ApplyOffset(OffsetOptions options,Action<IReadOnlyList<IShape>>? select=null)
    {
        if (!IsCurrent() || IsRepair || _offsetOptions!=options || _offset?.CanApply!=true)
            throw new ContourToolException("Prévisualisation périmée ou résultat vide. Relancez le calcul.");
        var result=_offset.Shape!; _finished=true;
        _document.History.Push(new UndoableAction("Décalage de contour",
            () => { DocumentHierarchyLocator.Find(_document,result)!.RemoveAtIndex(); select?.Invoke(new[]{Source}); _document.NotifyModified(); },
            () => { _location.Insert(_location.Index+1,result); select?.Invoke(new[]{result}); _document.NotifyModified(); }));
    }
    public void ApplyRepair(RepairOptions options,Action<IReadOnlyList<IShape>>? select=null)
    {
        if (!IsCurrent() || !IsRepair || _repairOptions!=options || _repair?.CanApply!=true)
            throw new ContourToolException("Prévisualisation périmée ou aucune correction applicable.");
        var path=(ITypedPathShape)Source; var before=PathCanonicalState.Capture(path);
        var after=PathCanonicalState.Capture((ITypedPathShape)_repair.Shape); _finished=true;
        void Set(PathCanonicalState state) { PathCanonicalState.Restore(path,state); select?.Invoke(new[]{Source}); _document.NotifyModified(); }
        _document.History.Push(new UndoableAction("Réparer le chemin",()=>Set(before),()=>Set(after)));
    }
}
