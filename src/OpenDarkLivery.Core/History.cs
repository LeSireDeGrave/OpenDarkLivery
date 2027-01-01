// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
using System;
using System.Collections.Generic;
using System.Linq;
namespace OpenDarkLivery.Core;

public interface IHistory
{
    event EventHandler? Changed;
    bool CanUndo { get; }
    bool CanRedo { get; }
    string? UndoName { get; }
    string? RedoName { get; }
    int UndoCount { get; }
    int RedoCount { get; }
    IReadOnlyList<HistoryStep> Steps { get; }
    bool NavigateTo(long stateId);
    bool IsAtSavePoint { get; }
    void Push(ICommand command);
    void Record(ICommand command);
    void Undo();
    void Redo();
    void Clear();
    void MarkSavePoint();
    void InvalidateSavePoint();
}
public interface ICommand
{
    string Name { get; }
    void Execute();
    void Undo();
}
public sealed record HistoryStep(long StateId, string LabelKey, bool IsCurrent, bool IsFuture);
public sealed class History : IHistory
{
    private readonly List<Entry> _undoStack = new();
    private readonly List<Entry> _redoStack = new();
    private const int MaxHistory = 100;
    private long _nextStateId;
    private long _currentStateId;
    private long _saveStateId;

    public event EventHandler? Changed;

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? UndoName => CanUndo ? _undoStack[^1].Command.Name : null;
    public string? RedoName => CanRedo ? _redoStack[^1].Command.Name : null;
    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;
    public bool IsAtSavePoint => _currentStateId == _saveStateId;
    public long CurrentStateId => _currentStateId;

    // A read-only projection of the existing stacks, with no commands or document snapshots.
    public IReadOnlyList<HistoryStep> Steps
    {
        get
        {
            var entries = _undoStack.Concat(_redoStack.AsEnumerable().Reverse()).ToArray();
            var start = entries.Length == 0 ? _currentStateId : entries[0].BeforeStateId;
            return new[] { new HistoryStep(start, entries.Length == 0 ? "History.Empty" : "History.Before", start == _currentStateId, false) }
                .Concat(entries.Select((entry, index) => new HistoryStep(entry.AfterStateId, entry.Command.Name,
                    entry.AfterStateId == _currentStateId, index >= _undoStack.Count))).ToArray();
        }
    }

    public bool NavigateTo(long stateId)
    {
        var target = Steps.ToList().FindIndex(step => step.StateId == stateId);
        if (target < 0) return false; // Cleared or discarded branch: a stale UI item must do nothing.
        while (UndoCount > target) Undo();
        while (UndoCount < target) Redo();
        return true;
    }

    public void Push(ICommand command)
    {
        command.Execute();
        Record(command);
    }

    public void Record(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var entry = new Entry(command, _currentStateId, ++_nextStateId);
        _undoStack.Add(entry);
        _currentStateId = entry.AfterStateId;
        _redoStack.Clear();
        if (_undoStack.Count > MaxHistory)
            _undoStack.RemoveAt(0);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (!CanUndo)
            throw new InvalidOperationException("Rien à annuler");
        
        var entry = _undoStack[^1];
        entry.Command.Undo();
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(entry);
        _currentStateId = entry.BeforeStateId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (!CanRedo)
            throw new InvalidOperationException("Rien à rétablir");
        
        var entry = _redoStack[^1];
        entry.Command.Execute();
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(entry);
        _currentStateId = entry.AfterStateId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _currentStateId = _saveStateId = ++_nextStateId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSavePoint() { _saveStateId = _currentStateId; Changed?.Invoke(this, EventArgs.Empty); }
    // A background save marks the captured state, never a newer unsaved edit.
    public void MarkSavePoint(long stateId)
    {
        _saveStateId = Steps.Any(step => step.StateId == stateId) ? stateId : -1;
        Changed?.Invoke(this, EventArgs.Empty);
    }
    public void InvalidateSavePoint() { _saveStateId = -1; Changed?.Invoke(this, EventArgs.Empty); }
    private sealed record Entry(ICommand Command, long BeforeStateId, long AfterStateId);
}
