// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

internal interface IControlledHistoryCommand : ICommand { void Replay(bool undo); }

public sealed partial class Document
{
    internal bool ContractMutationActive { get; private set; }
    private void EnsureNoContractMutation()
    { if (ContractMutationActive) throw new InvalidOperationException("A controlled document change is in progress."); }
    internal ControlledChange BeginControlledChange()
    {
        EnsureNoContractMutation(); return new ControlledChange(this);
    }
    internal void SettleControlledChange()
    {
        if (!ContractMutationActive) throw new InvalidOperationException();
        IsModified = !History.IsAtSavePoint;
        if (IsModified) _modified = DateTime.Now;
        _stateChangePending = true;
    }
    internal sealed class ControlledChange : IDisposable
    {
        private readonly Document _owner;
        private readonly bool _dirty, _pending;
        private readonly DateTime _modified;
        private bool _committed, _published;
        internal ControlledChange(Document owner)
        {
            _owner = owner; _dirty = owner.IsModified; _modified = owner._modified; _pending = owner._stateChangePending;
            owner.ContractMutationActive = true; owner._stateChangeSuppressionDepth++;
        }
        internal void Commit() => _committed = true;
        internal void Publish(List<string> warnings)
        {
            if (!_committed || _published) throw new InvalidOperationException();
            _published = true;
            if (--_owner._stateChangeSuppressionDepth == 0 && _owner._stateChangePending)
            {
                _owner._stateChangePending = false;
                if (_owner.StateChanged != null) foreach (EventHandler handler in _owner.StateChanged.GetInvocationList())
                    ContractNotifications.Invoke(() => handler(_owner, EventArgs.Empty), warnings);
            }
        }
        public void Dispose()
        {
            if (!_published) _owner._stateChangeSuppressionDepth--;
            if (!_committed)
            {
                _owner.IsModified = _dirty; _owner._modified = _modified; _owner._stateChangePending = _pending;
            }
            _owner.ContractMutationActive = false;
        }
    }
}

public sealed partial class History
{
    private bool _contractMutation;
    private void EnsureNoContractMutation()
    { if (_contractMutation) throw new InvalidOperationException("History is reserved by a controlled document change."); }
    internal ControlledChange BeginControlledChange()
    { EnsureNoContractMutation(); _contractMutation = true; return new ControlledChange(this); }
    internal sealed class ControlledChange(History owner) : IDisposable
    {
        private readonly Entry[] _undo = owner._undoStack.ToArray(), _redo = owner._redoStack.ToArray();
        private readonly long _next = owner._nextStateId, _current = owner._currentStateId, _save = owner._saveStateId;
        private bool _committed;
        internal void Record(ICommand command)
        {
            owner._undoStack.Add(new Entry(command, owner._currentStateId, ++owner._nextStateId));
            owner._currentStateId = owner._nextStateId; owner._redoStack.Clear();
            if (owner._undoStack.Count > MaxHistory) owner._undoStack.RemoveAt(0);
        }
        internal void Replay(ICommand command, bool undo)
        {
            var from = undo ? owner._undoStack : owner._redoStack;
            var to = undo ? owner._redoStack : owner._undoStack;
            if (from.Count == 0 || !ReferenceEquals(from[^1].Command, command)) throw new InvalidOperationException("History changed.");
            var entry = from[^1]; from.RemoveAt(from.Count - 1); to.Add(entry);
            owner._currentStateId = undo ? entry.BeforeStateId : entry.AfterStateId;
        }
        internal void Commit() => _committed = true;
        internal void Publish(List<string> warnings)
        {
            if (owner.Changed != null) foreach (EventHandler handler in owner.Changed.GetInvocationList())
                ContractNotifications.Invoke(() => handler(owner, EventArgs.Empty), warnings);
        }
        public void Dispose()
        {
            if (!_committed)
            {
                owner._undoStack.Clear(); owner._undoStack.AddRange(_undo); owner._redoStack.Clear(); owner._redoStack.AddRange(_redo);
                owner._nextStateId = _next; owner._currentStateId = _current; owner._saveStateId = _save;
            }
            owner._contractMutation = false;
        }
    }
}
