// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Ordinary ObservableCollection outside a reserved native edit. A reserved edit changes one
/// root silently and publishes only after the history/selection commit. No user callbacks during staging.</summary>
internal sealed class ControlledCollection<T> : ObservableCollection<T>
{
    private bool _reserved;
    private int _notificationDepth;
    private NotifyCollectionChangedEventHandler? _changed;
    private PropertyChangedEventHandler? _properties;
    private List<string>? _warnings;
    public override event NotifyCollectionChangedEventHandler? CollectionChanged { add => _changed += value; remove => _changed -= value; }
    protected override event PropertyChangedEventHandler? PropertyChanged { add => _properties += value; remove => _properties -= value; }
    private void Check()
    {
        if (_reserved || _notificationDepth > 0 && _changed?.GetInvocationList().Length > 1)
            throw new InvalidOperationException("A controlled document change is already in progress.");
    }
    protected override void InsertItem(int index, T item) { Check(); base.InsertItem(index, item); }
    protected override void RemoveItem(int index) { Check(); base.RemoveItem(index); }
    protected override void SetItem(int index, T item) { Check(); base.SetItem(index, item); }
    protected override void MoveItem(int oldIndex, int newIndex) { Check(); base.MoveItem(oldIndex, newIndex); }
    protected override void ClearItems() { Check(); base.ClearItems(); }
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        _notificationDepth++;
        try
        {
            if (_warnings == null) _changed?.Invoke(this, e);
            else if (_changed != null) foreach (NotifyCollectionChangedEventHandler h in _changed.GetInvocationList())
                ContractNotifications.Invoke(() => h(this, e), _warnings);
        }
        finally { _notificationDepth--; }
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        // Registrations use the overridden event above; retain the base override contract as well.
        base.OnPropertyChanged(e);
        if (_warnings == null) _properties?.Invoke(this, e);
        else if (_properties != null) foreach (PropertyChangedEventHandler h in _properties.GetInvocationList())
            ContractNotifications.Invoke(() => h(this, e), _warnings);
    }
    internal Reservation Reserve()
    {
        Check(); _reserved = true; return new Reservation(this);
    }
    internal sealed class Reservation(ControlledCollection<T> owner) : IDisposable
    {
        private NotifyCollectionChangedEventArgs? _event;
        private int _index;
        private T? _item;
        private bool _insert, _committed;
        internal void Insert(int index, T item)
        {
            if (_event != null) throw new InvalidOperationException();
            owner.Items.Insert(index, item); _index = index; _item = item; _insert = true;
            _event = new(NotifyCollectionChangedAction.Add, item, index);
        }
        internal void Remove(int index)
        {
            if (_event != null) throw new InvalidOperationException();
            _item = owner.Items[index]; _index = index; owner.Items.RemoveAt(index);
            _event = new(NotifyCollectionChangedAction.Remove, _item, index);
        }
        internal void Commit() => _committed = true;
        internal void Publish(List<string> warnings)
        {
            if (!_committed || _event == null) return;
            owner._warnings = warnings;
            try
            {
                owner.OnPropertyChanged(new("Count")); owner.OnPropertyChanged(new("Item[]"));
                owner.OnCollectionChanged(_event);
            }
            finally { owner._warnings = null; }
        }
        public void Dispose()
        {
            if (!_committed && _event != null)
            {
                if (_insert) owner.Items.RemoveAt(_index); else owner.Items.Insert(_index, _item!);
            }
            owner._reserved = false;
        }
    }
}

internal static class ContractNotifications
{
    internal static void Invoke(Action action, List<string> warnings)
    {
        try { action(); }
        catch (Exception error) { if (warnings.Count < 32) warnings.Add("Observer failed: " + error.GetType().Name); }
    }
}
