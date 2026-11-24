// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core.Services;

namespace OpenDarkLivery.Candidate.Core;

internal enum ContractEditStage { Preparing, BeforeMutation, AfterMutation, AfterHistory }

/// <summary>Native history owns the group and inverse. No plugin callback survives the initial call.</summary>
internal sealed class ControlledGroupInsertion : IControlledHistoryCommand
{
    private readonly Document _document;
    private readonly SelectionService _selection;
    private readonly ILayer _layer;
    private readonly GroupShape _group;
    private readonly int _index, _thread;
    private readonly IShape[] _beforeSelection;
    private readonly IShapeStateSnapshot _initial;
    private readonly bool _select;
    internal ControlledGroupInsertion(Document document, SelectionService selection, ILayer layer, GroupShape group,
        int index, string name, bool select, int thread)
    {
        _document = document; _selection = selection; _layer = layer; _group = group;
        _index = index; Name = name; _select = select; _thread = thread;
        _beforeSelection = selection.GetSelectedShapes().ToArray(); _initial = ShapeStateCapture.Capture(group);
    }
    public string Name { get; }
    public void Execute() => throw new InvalidOperationException("Use the native controlled history transition.");
    public void Undo() => throw new InvalidOperationException("Use the native controlled history transition.");
    internal List<string> ApplyInitial(Action<ContractEditStage>? fault, CancellationToken token) => Transition(false, true, fault, token);
    public void Replay(bool undo) => Transition(undo, false, null, default);
    private List<string> Transition(bool undo, bool initial, Action<ContractEditStage>? fault, CancellationToken token)
    {
        if (Environment.CurrentManagedThreadId != _thread) throw new InvalidOperationException("Use the document owner's thread.");
        if (!_document.Layers.Contains(_layer) || _layer.Shapes is not ControlledCollection<IShape> shapes || _document.History is not History history)
            throw new InvalidOperationException("Native destination is unavailable.");
        if (undo ? _index >= shapes.Count || !ReferenceEquals(shapes[_index], _group) : _index > shapes.Count || shapes.Contains(_group))
            throw new InvalidOperationException("Insertion location changed outside history.");
        if (!_initial.StateEquals(ShapeStateCapture.Capture(_group))) throw new InvalidOperationException("Inserted geometry changed outside history.");
        var warnings = new List<string>();
        using var documentEdit = _document.BeginControlledChange();
        using var historyEdit = history.BeginControlledChange();
        using var selectionEdit = _selection.BeginControlledChange();
        using var shapeEdit = shapes.Reserve();
        using var otherLayers = new OtherLayerReservations(_document, shapes);
        token.ThrowIfCancellationRequested(); fault?.Invoke(ContractEditStage.BeforeMutation);
        if (undo) shapeEdit.Remove(_index); else shapeEdit.Insert(_index, _group);
        // Undo always restores the original selection, including when the caller initially
        // kept it unchanged but subsequently selected the inserted group or one of its children.
        selectionEdit.Replace(undo || !_select
            ? _beforeSelection.Where(s => DocumentHierarchyLocator.Find(_document, s) != null)
            : new IShape[] { _group });
        token.ThrowIfCancellationRequested(); fault?.Invoke(ContractEditStage.AfterMutation);
        if (initial) historyEdit.Record(this); else historyEdit.Replay(this, undo);
        token.ThrowIfCancellationRequested(); fault?.Invoke(ContractEditStage.AfterHistory);
        token.ThrowIfCancellationRequested();
        _document.SettleControlledChange();
        // Linearization point: from here observer errors are warnings, never a false "rolled back" result.
        shapeEdit.Commit(); historyEdit.Commit(); selectionEdit.Commit(); documentEdit.Commit();
        shapeEdit.Publish(warnings); historyEdit.Publish(warnings); selectionEdit.Publish(warnings); documentEdit.Publish(warnings);
        return warnings;
    }
    private sealed class OtherLayerReservations : IDisposable
    {
        private readonly List<IDisposable> _locks = new();
        internal OtherLayerReservations(Document document, ControlledCollection<IShape> target)
        {
            try
            {
                foreach (var layer in document.Layers)
                    if (!ReferenceEquals(layer.Shapes, target) && layer.Shapes is ControlledCollection<IShape> collection) _locks.Add(collection.Reserve());
            }
            catch { Dispose(); throw; }
        }
        public void Dispose() { foreach (var lease in _locks) lease.Dispose(); }
    }
}
