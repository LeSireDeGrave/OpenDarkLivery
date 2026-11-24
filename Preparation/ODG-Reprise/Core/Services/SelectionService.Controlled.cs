// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Services;

public sealed partial class SelectionService
{
    private bool _contractMutation;
    private void EnsureNoContractMutation()
    { if (_contractMutation) throw new InvalidOperationException("Selection is reserved by a controlled document change."); }
    internal ControlledChange BeginControlledChange()
    { EnsureNoContractMutation(); _contractMutation = true; return new ControlledChange(this); }
    internal sealed class ControlledChange(SelectionService owner) : IDisposable
    {
        private readonly IShape[] _before = owner._selectedShapes.ToArray();
        private bool _committed;
        private void Set(IShape[] next)
        {
            foreach (var s in owner._selectedShapes) s.IsSelected = false;
            owner._selectedShapes.Clear(); owner._selectedShapes.AddRange(next);
            foreach (var s in next) s.IsSelected = true;
        }
        internal void Replace(IEnumerable<IShape> next) => Set(next.Distinct().ToArray());
        internal void Commit() => _committed = true;
        internal void Publish(List<string> warnings)
        {
            var after = owner._selectedShapes.ToArray();
            if (_before.SequenceEqual(after)) return;
            var args = new SelectionChangedEventArgs { Added = after.Except(_before).ToArray(), Removed = _before.Except(after).ToArray(), IsCleared = after.Length == 0 };
            if (owner.SelectionChanged != null) foreach (Action<SelectionChangedEventArgs> h in owner.SelectionChanged.GetInvocationList())
                ContractNotifications.Invoke(() => h(args), warnings);
        }
        public void Dispose()
        {
            if (!_committed) Set(_before);
            owner._contractMutation = false;
        }
    }
}
