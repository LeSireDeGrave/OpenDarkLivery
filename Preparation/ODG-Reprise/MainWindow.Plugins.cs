// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services.Plugins;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private PluginWindowHost? _plugins;
    private PluginManagerStore? _pluginManager;
    private PluginManagerWindow? _pluginManagerWindow;
    internal Task PluginWork => _plugins?.Runtime.WhenIdle ?? Task.CompletedTask;
    private Func<Task<string?>>? _pluginPicker;
    private void InitializePlugins()
    {
        if (_selectionService is not SelectionService selection) return;
        // Headless consumers get a process-local isolated location, never real user installs.
        var desktop = App.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;
        var locations = desktop ? PluginLocations.Default : new PluginLocations(
            Path.Combine(AppContext.BaseDirectory, "artifacts", "plugin-manager-003", "headless-" + Environment.ProcessId, "Plugins"),
            Path.Combine(AppContext.BaseDirectory, "artifacts", "plugin-manager-003", "headless-legacy"));
        _pluginManager = new(locations);
        _plugins = new(this, _viewModel?.Document as Document, selection, locations.UserRoot, discover: _pluginManager.Discover);
        var manage = new UiCommand(() => OpenPluginManager());
        UiCommands.Register("extensions.manage", manage, WindowUx.Text("Extensions.Manage"), "Extensions");
        this.FindControl<MenuItem>("ManageExtensionsMenuItem")!.Command = manage;
        Opened += OnPluginsOpened;
        Closed += (_, _) => { Opened -= OnPluginsOpened; _pluginManagerWindow?.Close(); };
    }
    internal bool ArePluginCommandsAvailable => IsLocalCommandAvailable("plugins.document") && _dragPointer == null && _resizePointer == null &&
        _selectionPointer == null && _pathCreationPointer == null && _bezierControlPointer == null && _pathNodePointer == null;
    internal void PreparePluginCommand() { EndMeasurement(); EndColorTool(); }
    private async void OnPluginsOpened(object? sender, EventArgs e)
    {
        Opened -= OnPluginsOpened;
        if (App.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime) await StartPluginsAsync();
    }
    internal async Task StartPluginsAsync()
    {
        if (_plugins == null || _pluginManager == null) return;
        try
        {
            foreach (var error in await PluginManagerStartup.Prepare(_pluginManager))
            { var parts = error.Split(": ", 2); _plugins.Runtime.Report(parts.Length == 2 ? parts[0] : "host", "PendingRemovalFailed"); }
        }
        catch { _plugins.Runtime.Report("host", "ManagerPreparationFailed"); }
        await _plugins.Runtime.StartAsync();
    }
    internal PluginManagerWindow? OpenPluginManager()
    {
        if (_pluginManager == null) return null;
        if (_pluginManagerWindow != null) { _pluginManagerWindow.Activate(); return _pluginManagerWindow; }
        var window = new PluginManagerWindow(_pluginManager, PluginStates, _pluginPicker);
        _pluginManagerWindow = window; window.Closed += (_, _) => _pluginManagerWindow = null;
        window.Show(this); return window;
    }
    private ImmutableArray<PluginRunningState> PluginStates()
    {
        if (_plugins == null) return ImmutableArray<PluginRunningState>.Empty;
        var runtime = _plugins.Runtime;
        var running = runtime.Discoveries.Where(d => d.Id != DesktopExtensionStartup.Active?.Id)
            .Select(d => new PluginRunningState(d.Id, d.BundleSha256,
            runtime.Scopes.Any(s => s.Identity.Id == d.Id && s.Active),
            runtime.Diagnostics.LastOrDefault(e => e.PluginId == d.Id &&
                (e.Code.EndsWith("Failed", StringComparison.Ordinal) || e.Code.EndsWith("Timeout", StringComparison.Ordinal) || e.Code == "InitializationCancelled"))?.Code)).ToImmutableArray();
        return DesktopExtensionStartup.Active is { } desktop ? running.Add(desktop) : running;
    }
    internal async Task ConfigurePluginManager(PluginLocations locations, Func<Task<string?>>? picker = null)
    {
        if (_pluginManagerWindow != null) _pluginManagerWindow.Close();
        if (_plugins != null) await _plugins.DisposeAsync();
        _pluginPicker = picker; _pluginManager = new(locations);
        _plugins = new(this, _viewModel?.Document as Document, (SelectionService)_selectionService!, locations.UserRoot, discover: _pluginManager.Discover);
    }
}
