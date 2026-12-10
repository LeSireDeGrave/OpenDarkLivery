// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OpenDark.DocumentContracts;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal interface IPluginUiHost
{
    Task<T> OnUiAsync<T>(Func<T> action, CancellationToken token = default);
    IDocumentContractSession? OpenDocument(); // UI only
    PluginAvailability Availability(); // UI only
    bool CanWrite(); // UI only; transient input/modal state is not part of the worker cache.
    IDisposable Publish(PluginScope scope); // UI only, rollback partial publication on failure
    void Refresh(PluginScope scope); // UI only
}
internal sealed record PluginDiagnostic(string PluginId, string Code);
internal sealed record PluginTimeouts(TimeSpan Initialize, TimeSpan Command, TimeSpan Availability, TimeSpan Dispose)
{
    internal static PluginTimeouts Default => new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
}

/// <summary>Trusted-plugin lifecycle. No plugin callback runs on the UI thread. No forced termination or unload.</summary>
internal sealed class PluginRuntime(string directory, IPluginUiHost host, PluginTimeouts? timeouts = null,
    Func<ImmutableArray<PluginDiscovery>>? discover = null) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<PluginScope> _scopes = new();
    private readonly Queue<PluginDiagnostic> _diagnostics = new();
    private Task? _start;
    private bool _disposed;
    internal PluginTimeouts Timeouts { get; } = timeouts ?? PluginTimeouts.Default;
    internal ImmutableArray<PluginDiscovery> Discoveries { get; private set; } = ImmutableArray<PluginDiscovery>.Empty;
    internal ImmutableArray<PluginDiagnostic> Diagnostics { get { lock (_gate) return _diagnostics.ToImmutableArray(); } }
    internal PluginScope[] Scopes { get { lock (_gate) return _scopes.ToArray(); } }
    internal void Report(string id, string code)
    {
        lock (_gate) { if (_diagnostics.Count == 128) _diagnostics.Dequeue(); _diagnostics.Enqueue(new(id, code)); }
        // Never include plugin exception messages, paths, arguments or document contents.
        Console.Error.WriteLine($"OpenDark plugin {id}: {code}");
    }
    internal Task StartAsync()
    { lock (_gate) return _disposed ? Task.CompletedTask : _start ??= StartCoreAsync(); }
    private async Task StartCoreAsync()
    {
        try
        {
            Discoveries = await Task.Run(() => discover?.Invoke() ?? PluginCatalog.Discover(directory)).WaitAsync(_stop.Token).ConfigureAwait(false);
            foreach (var item in Discoveries)
            {
                if (_stop.IsCancellationRequested) break;
                if (item.Manifest?.Capabilities.Contains(PluginApi.DesktopSession) == true) continue;
                if (!item.CanLoad) { Report(item.Id, item.Code); continue; }
                PluginScope? scope = null;
                try
                {
                    var session = await host.OnUiAsync(host.OpenDocument, _stop.Token).ConfigureAwait(false);
                    scope = new PluginScope(this, host, item.Manifest!, session, _stop.Token);
                    bool closing;
                    lock (_gate) { closing = _disposed; if (!closing) _scopes.Add(scope); }
                    if (closing) { await scope.StopAsync().ConfigureAwait(false); break; }
                    var initializing = Task.Run(() => scope.InitializeAsync(item.Directory, item.BundleSha256!));
                    await Observe(initializing).WaitAsync(Timeouts.Initialize, _stop.Token).ConfigureAwait(false);
                    await host.OnUiAsync(() => { scope.Activate(); return true; }, _stop.Token).ConfigureAwait(false);
                    await scope.RefreshAsync().ConfigureAwait(false);
                    Report(item.Id, "Activated");
                }
                catch (Exception error)
                {
                    Report(item.Id, error is TimeoutException ? "InitializationTimeout" : error is OperationCanceledException ? "InitializationCancelled" : "InitializationFailed");
                    if (scope != null) await scope.StopAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { Report("host", "DiscoveryFailed"); }
    }
    // Observed tasks may outlive cooperative timeouts; their eventual failures stay observed.
    internal static Task Observe(Task task)
    {
        _ = task.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }
    internal static Task<T> Observe<T>(Task<T> task) { Observe((Task)task); return task; }
    internal Task DisableAsync(string id) => Task.WhenAll(Scopes.Where(s => s.Identity.Id == id).Select(s => s.StopAsync()));
    internal Task RefreshAsync() => Task.WhenAll(Scopes.Where(s => s.Active).Select(s => s.RefreshAsync()));
    internal Task WhenIdle => Task.WhenAll(Scopes.SelectMany(s => s.Entries).Select(e => e.Execution));
    public async ValueTask DisposeAsync()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        _ = Observe(_stop.CancelAsync());
        await Task.WhenAll(Scopes.Select(s => s.StopAsync())).ConfigureAwait(false);
        // StartCore observes cancellation and cannot publish after it. Assemblies remain until process exit.
    }
}

internal sealed class PluginEntry(PluginCommand definition)
{
    internal PluginCommand Definition { get; } = definition;
    internal volatile bool Enabled, Running, AvailabilityFailed;
    internal Task Execution { get; set; } = Task.CompletedTask;
}

internal sealed class PluginScope : IPluginContext
{
    private readonly PluginRuntime _runtime;
    private readonly IPluginUiHost _host;
    private readonly PluginManifest _manifest;
    private IDocumentContractSession? _document;
    private readonly CancellationTokenSource _stop;
    private readonly object _gate = new();
    private readonly List<PluginEntry> _entries = new();
    private readonly List<PluginMenuContribution> _menus = new();
    private IPlugin? _plugin;
    private IDisposable? _ui;
    private bool _accepting = true, _stopped, _refreshing, _refreshQueued;
    private long _generation;
    private Task _refresh = Task.CompletedTask, _stopping = Task.CompletedTask;
    private static readonly AsyncLocal<Invocation?> Current = new();
    private sealed class Invocation(PluginScope owner) { internal readonly PluginScope Owner = owner; internal volatile bool Alive = true; internal bool Inserted; }
    internal volatile bool Active;
    internal PluginEntry[] Entries { get { lock (_gate) return _entries.ToArray(); } }
    internal PluginMenuContribution[] Menus { get { lock (_gate) return _menus.ToArray(); } }
    public PluginIdentity Identity { get; }
    public string ApiVersion => PluginApi.Version;
    public IPluginDocumentGateway Documents { get; }
    public CancellationToken Stopping => _stop.Token;
    internal PluginScope(PluginRuntime runtime, IPluginUiHost host, PluginManifest manifest, IDocumentContractSession? document, CancellationToken stop)
    {
        _runtime = runtime; _host = host; _manifest = manifest; _document = document;
        Identity = new(manifest.Id, manifest.Name, manifest.Version); _stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Documents = new Gateway(this);
    }
    private bool Has(string capability) => _manifest.Capabilities.Contains(capability, StringComparer.Ordinal);
    public void RegisterCommand(PluginCommand command)
    {
        lock (_gate)
        {
            if (!_accepting || _stopped) throw new InvalidOperationException("Registration is closed.");
            if (!Has(PluginApi.Commands) || command == null || command.Id == null || !command.Id.StartsWith(Identity.Id + ".", StringComparison.Ordinal) ||
                !PluginCatalog.ValidId(command.Id) || command.ExecuteAsync == null || !Enum.IsDefined(command.Icon) ||
                command.Label == null || string.IsNullOrWhiteSpace(command.Label.Fallback) || command.Label.Fallback.Length > 128 ||
                command.Label.Translations == null || command.Label.Translations.Count > 16 ||
                command.Label.Translations.Any(p => p.Key.Length is < 2 or > 8 || string.IsNullOrWhiteSpace(p.Value) || p.Value.Length > 128) ||
                _entries.Count >= 16 || _entries.Any(e => e.Definition.Id == command.Id)) throw new ArgumentException("Invalid or duplicate plugin command.");
            // ImmutableDictionary can carry a plugin-defined mutable/slow comparer. Rebuild
            // labels on the worker so localization never invokes plugin code on the UI thread.
            var label = new PluginText(command.Label.Fallback,
                ImmutableDictionary.CreateRange(StringComparer.Ordinal, command.Label.Translations));
            _entries.Add(new(command with { Label = label }));
        }
    }
    public void ContributeMenu(PluginMenuContribution contribution)
    {
        lock (_gate)
        {
            if (!_accepting || _stopped) throw new InvalidOperationException("Registration is closed.");
            if (!Has(PluginApi.MenuCreations) || contribution == null || contribution.Location != PluginMenuLocation.Creations ||
                contribution.Order is < -10000 or > 10000 || _menus.Count >= 16 || _menus.Any(m => m.CommandId == contribution.CommandId))
                throw new ArgumentException("Invalid menu contribution.");
            _menus.Add(contribution);
        }
    }
    internal async Task InitializeAsync(string directory, string approvedHash)
    {
        Stopping.ThrowIfCancellationRequested();
        if (!string.Equals(PluginCatalog.Fingerprint(directory), approvedHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Bundle changed before load.");
        var main = PluginCatalog.LocalFile(directory, System.IO.Path.Combine(directory, _manifest.Assembly));
        var context = new PluginLoadContext(main);
        var type = context.LoadFromAssemblyPath(main).GetType(_manifest.EntryType, throwOnError: true)!;
        if (!typeof(IPlugin).IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters) throw new InvalidOperationException();
        var plugin = (IPlugin)Activator.CreateInstance(type)!;
        bool stopped;
        lock (_gate) { stopped = _stopped; if (!stopped) _plugin = plugin; }
        if (stopped) { await DisposePluginAsync(plugin).ConfigureAwait(false); return; }
        Stopping.ThrowIfCancellationRequested();
        if (plugin.Identity != Identity) throw new InvalidOperationException("Plugin identity mismatch.");
        await plugin.InitializeAsync(this, Stopping).ConfigureAwait(false);
        lock (_gate)
        {
            if (_stopped || Stopping.IsCancellationRequested) throw new OperationCanceledException();
            _accepting = false;
            if (_menus.Any(m => !_entries.Any(e => e.Definition.Id == m.CommandId))) throw new InvalidOperationException("Menu command is not owned by this plugin.");
        }
    }
    internal void Activate()
    {
        lock (_gate)
        {
            if (_stopped || Stopping.IsCancellationRequested) throw new OperationCanceledException();
            _ui = _host.Publish(this); Active = true;
        }
    }
    internal void Invalidate() // UI only; cached availability is invalid immediately.
    {
        foreach (var entry in Entries) entry.Enabled = false;
        _host.Refresh(this); _ = RefreshAsync();
    }
    internal Task RefreshAsync()
    {
        lock (_gate)
        {
            if (_stopped || !Active) return Task.CompletedTask;
            _refreshQueued = true; _generation++;
            if (!_refreshing) { _refreshing = true; _refresh = Task.Run(RefreshLoopAsync); }
            return _refresh;
        }
    }
    private async Task RefreshLoopAsync()
    {
        var normalExit = false;
        try
        {
            while (!Stopping.IsCancellationRequested)
            {
                long generation;
                lock (_gate) { if (!_refreshQueued) { _refreshing = false; normalExit = true; return; } _refreshQueued = false; generation = _generation; }
                var available = await _host.OnUiAsync(_host.Availability, Stopping).ConfigureAwait(false);
                var values = new List<(PluginEntry Entry, bool Enabled)>();
                foreach (var entry in Entries)
                {
                    var enabled = false;
                if (available.HasDocument && available.IsSelectionValid && !entry.AvailabilityFailed)
                    {
                        try { enabled = await PluginRuntime.Observe(Task.Run(() => entry.Definition.CanExecute?.Invoke(available) ?? true))
                            .WaitAsync(_runtime.Timeouts.Availability, Stopping).ConfigureAwait(false); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception) { entry.AvailabilityFailed = true; _runtime.Report(Identity.Id, "AvailabilityFailed"); }
                    }
                    values.Add((entry, enabled));
                }
                await _host.OnUiAsync(() =>
                {
                    lock (_gate) if (Active && !_stopped && generation == _generation)
                    { foreach (var value in values) value.Entry.Enabled = value.Enabled; _host.Refresh(this); }
                    return true;
                }, Stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { _runtime.Report(Identity.Id, "AvailabilityHostFailed"); }
        finally { if (!normalExit) lock (_gate) _refreshing = false; }
    }
    internal void Execute(PluginEntry entry) // UI only
    {
        if (!Active || !entry.Enabled || entry.Running || Stopping.IsCancellationRequested) return;
        entry.Running = true; _host.Refresh(this);
        entry.Execution = ExecuteCoreAsync(entry);
    }
    private async Task ExecuteCoreAsync(PluginEntry entry)
    {
        var invocation = new Invocation(this);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Stopping);
        try
        {
            var available = await _host.OnUiAsync(_host.Availability, cancel.Token).ConfigureAwait(false);
            if (!available.HasDocument || !available.IsSelectionValid) return;
            var execution = Task.Run(async () =>
            {
                Current.Value = invocation;
                try { await entry.Definition.ExecuteAsync(new(Documents, available), cancel.Token).ConfigureAwait(false); }
                finally { Current.Value = null; }
            });
            await PluginRuntime.Observe(execution).WaitAsync(_runtime.Timeouts.Command, cancel.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { _runtime.Report(Identity.Id, "CommandCancelled"); }
        catch (Exception error)
        {
            _runtime.Report(Identity.Id, error is TimeoutException ? "CommandTimeout" : "CommandFailed");
            invocation.Alive = false; _ = PluginRuntime.Observe(cancel.CancelAsync());
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            invocation.Alive = false; _ = PluginRuntime.Observe(cancel.CancelAsync()); entry.Running = false;
            if (Active) await RefreshAsync().ConfigureAwait(false);
        }
    }
    internal Task StopAsync()
    {
        lock (_gate)
        {
            if (_stopped) return _stopping;
            _stopped = true; Active = false; _accepting = false; _ = PluginRuntime.Observe(_stop.CancelAsync());
            return _stopping = StopCoreAsync();
        }
    }
    private async Task StopCoreAsync()
    {
        try { await _host.OnUiAsync(() => { _ui?.Dispose(); _ui = null; _document?.Dispose(); _document = null; return true; }).ConfigureAwait(false); }
        catch (Exception) { _runtime.Report(Identity.Id, "CleanupHostFailed"); }
        IPlugin? plugin; lock (_gate) { plugin = _plugin; _plugin = null; _entries.Clear(); _menus.Clear(); }
        if (plugin != null) await DisposePluginAsync(plugin).ConfigureAwait(false);
    }
    private async Task DisposePluginAsync(IPlugin plugin)
    {
        try { await PluginRuntime.Observe(Task.Run(async () => await plugin.DisposeAsync().ConfigureAwait(false))).WaitAsync(_runtime.Timeouts.Dispose).ConfigureAwait(false); }
        catch (Exception) { _runtime.Report(Identity.Id, "CleanupPluginFailed"); }
    }
    private sealed class Gateway(PluginScope scope) : IPluginDocumentGateway
    {
        public async Task<DocumentSnapshot> CaptureAsync(SnapshotScope snapshotScope, CancellationToken cancellationToken = default)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scope.Stopping, cancellationToken);
            return await scope._host.OnUiAsync(() =>
            {
                cancel.Token.ThrowIfCancellationRequested();
                if (!scope.Has(PluginApi.DocumentRead) || scope._stopped || scope._document == null) throw new InvalidOperationException("Document read unavailable.");
                return scope._document.Capture(snapshotScope, cancel.Token);
            }, cancel.Token).ConfigureAwait(false);
        }
        public async Task<TransactionResult> InsertAsync(InsertVectorGroup operation, CancellationToken cancellationToken = default)
        {
            var invocation = Current.Value;
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(scope.Stopping, cancellationToken);
            return await scope._host.OnUiAsync(() =>
            {
                cancel.Token.ThrowIfCancellationRequested();
                var availability = scope._host.Availability();
                if (!scope.Has(PluginApi.DocumentInsert) || !scope.Active || scope._stopped || scope._document == null || !availability.HasDocument || !availability.IsSelectionValid || !scope._host.CanWrite() ||
                    invocation == null || invocation.Owner != scope || !invocation.Alive || invocation.Inserted)
                    return new TransactionResult(TransactionStatus.Invalid, "Insertion unavailable outside a live authorized command.", null, ImmutableArray<string>.Empty);
                var result = scope._document.Insert(operation, cancel.Token);
                if (result.Applied) invocation.Inserted = true;
                return result;
            }, cancel.Token).ConfigureAwait(false);
        }
    }
}
