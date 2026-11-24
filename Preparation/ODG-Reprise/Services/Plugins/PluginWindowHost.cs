// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenDark.DocumentContracts;
using OpenDark.PluginSdk;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal sealed class PluginWindowHost : IPluginUiHost, IAsyncDisposable
{
    private readonly MainWindow _window;
    private readonly Document? _document;
    private readonly SelectionService _selection;
    private readonly MenuItem _menu;
    private readonly Dictionary<PluginScope, Lease> _leases = new();
    private bool _closed;
    internal PluginRuntime Runtime { get; }
    internal PluginWindowHost(MainWindow window, Document? document, SelectionService selection, string directory, PluginTimeouts? timeouts = null,
        Func<System.Collections.Immutable.ImmutableArray<PluginDiscovery>>? discover = null)
    {
        _window = window; _document = document; _selection = selection;
        _menu = window.FindControl<MenuItem>("CreationsMenu")!;
        Runtime = new(directory, this, timeouts, discover);
        if (document != null) document.StateChanged += OnDocumentChanged;
        selection.SelectionChanged += OnSelectionChanged;
        App.LanguageChanged += OnLanguageChanged;
        window.Closed += OnClosed;
        window.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        window.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Bubble, handledEventsToo: true);
    }
    public Task<T> OnUiAsync<T>(Func<T> action, CancellationToken token = default)
    {
        if (token.IsCancellationRequested) return Task.FromCanceled<T>(token);
        if (Dispatcher.UIThread.CheckAccess())
        { try { return Task.FromResult(action()); } catch (Exception error) { return Task.FromException<T>(error); } }
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = 0; // queued=0, executing=1, cancelled before dispatch=2
        var registration = token.Register(() =>
        {
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0) result.TrySetCanceled(token);
        });
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                token.ThrowIfCancellationRequested();
                // The native action owns its cancellation/commit point once it starts.
                // Preserve an Applied result if cancellation arrives after the native commit.
                result.TrySetResult(action());
            }
            catch (OperationCanceledException) { result.TrySetCanceled(token); }
            catch (Exception error) { result.TrySetException(error); }
            finally { registration.Dispose(); }
        });
        return result.Task;
    }
    public IDocumentContractSession? OpenDocument() => !_closed && _document != null ? new DocumentContractSession(_document, _selection) : null;
    public PluginAvailability Availability()
    {
        if (_closed || _document == null) return default;
        using var read = new DocumentHierarchyReadScope();
        var selected = _selection.GetSelectedShapes();
        // Locator covers the layer and ancestors; the selected node's own flags are separate.
        return new(true, selected.Count, selected.All(s => !s.IsLocked && s.EditingLocks == ShapeEditingLocks.None &&
            DocumentHierarchyLocator.Find(_document, s) is { IsEffectivelyLocked: false }));
    }
    public bool CanWrite() => !_closed && _window.ArePluginCommandsAvailable;
    public IDisposable Publish(PluginScope scope)
    {
        if (_closed) throw new ObjectDisposedException(nameof(PluginWindowHost));
        var lease = new Lease(this, scope);
        try { lease.Publish(); _leases.Add(scope, lease); return lease; }
        catch { lease.Dispose(); throw; }
    }
    public void Refresh(PluginScope scope)
    { if (_leases.TryGetValue(scope, out var lease)) lease.Refresh(); }
    private void OnDocumentChanged(object? sender, EventArgs e) => Invalidate();
    private void OnSelectionChanged(Core.Services.SelectionChangedEventArgs args) => Invalidate();
    private void Invalidate() { foreach (var scope in Runtime.Scopes) if (scope.Active) scope.Invalidate(); }
    private void OnLanguageChanged() { foreach (var lease in _leases.Values) lease.Localize(); }
    private void RefreshInputState()
    {
        // Run after native input cleanup. Only refresh native bindings; no plugin callback on UI.
        Dispatcher.UIThread.Post(() => { if (!_closed) foreach (var lease in _leases.Values) lease.Refresh(); }, DispatcherPriority.Background);
    }
    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e) => RefreshInputState();
    private void OnKeyUp(object? sender, KeyEventArgs e) => RefreshInputState();
    private async void OnClosed(object? sender, EventArgs e) { await DisposeAsync(); }
    public async ValueTask DisposeAsync()
    {
        // Called on UI: revoke synchronously before waiting for cooperative worker cleanup.
        if (_closed) return; _closed = true;
        if (_document != null) _document.StateChanged -= OnDocumentChanged;
        _selection.SelectionChanged -= OnSelectionChanged;
        App.LanguageChanged -= OnLanguageChanged; _window.Closed -= OnClosed;
        _window.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
        _window.RemoveHandler(InputElement.KeyUpEvent, OnKeyUp);
        await Runtime.DisposeAsync();
    }
    private sealed class Lease(PluginWindowHost host, PluginScope scope) : IDisposable
    {
        private readonly List<(PluginEntry Entry, UiCommand Command)> _commands = new();
        private readonly List<(PluginEntry Entry, MenuItem Item)> _menus = new();
        private bool _disposed;
        internal void Publish()
        {
            foreach (var entry in scope.Entries)
            {
                var command = new UiCommand(() => scope.Execute(entry), () => !host._closed && host._window.ArePluginCommandsAvailable && scope.Active && entry.Enabled && !entry.Running);
                command.SetContext(host._window.PreparePluginCommand, null);
                host._window.UiCommands.Register(entry.Definition.Id, command, entry.Definition.Label.Resolve(App.CurrentLanguage), "Plugins");
                _commands.Add((entry, command));
            }
            foreach (var menu in scope.Menus.OrderBy(m => m.Order).ThenBy(m => m.CommandId, StringComparer.Ordinal))
            {
                var pair = _commands.Single(c => c.Entry.Definition.Id == menu.CommandId);
                var item = new MenuItem { Tag = menu.CommandId, Command = pair.Command };
                if (pair.Entry.Definition.Icon != PluginIcon.None)
                    item.Icon = new OpenDarkIcon { Key = pair.Entry.Definition.Icon == PluginIcon.Path ? "path" : "group" };
                _menus.Add((pair.Entry, item)); host._menu.Items.Add(item);
            }
            Localize();
        }
        internal void Localize()
        { foreach (var pair in _menus) pair.Item.Header = pair.Entry.Definition.Label.Resolve(App.CurrentLanguage); }
        internal void Refresh() { foreach (var pair in _commands) pair.Command.RaiseCanExecuteChanged(); }
        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            foreach (var pair in _menus) { host._menu.Items.Remove(pair.Item); pair.Item.Command = null; }
            foreach (var pair in _commands) host._window.UiCommands.Unregister(pair.Entry.Definition.Id, pair.Command);
            _menus.Clear(); _commands.Clear(); host._leases.Remove(scope);
        }
    }
}
