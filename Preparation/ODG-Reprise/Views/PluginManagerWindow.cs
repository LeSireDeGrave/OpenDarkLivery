// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services.Plugins;

namespace OpenDarkLivery.Candidate.Views;

internal sealed class PluginManagerWindow : Window
{
    private readonly PluginManagerStore _store;
    private readonly Func<ImmutableArray<PluginRunningState>> _running;
    private readonly Func<Task<string?>>? _picker;
    private readonly StackPanel _entries = new() { Name = "PluginEntries", Spacing = 10 };
    private readonly StackPanel _review = new() { Name = "PluginReview", Spacing = 8, IsVisible = false };
    private readonly TextBlock _notice = new() { Name = "PluginStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _pick = WindowUx.Action("Extensions.InstallFromFile", "PluginChoose");
    private readonly Button _refresh = WindowUx.Action("Extensions.Refresh", "PluginRefresh");
    private readonly CancellationTokenSource _lifetime = new();
    private bool _busy, _closed, _installRequested;
    private PluginPackageReview? _package;
    internal Task Work { get; private set; } = Task.CompletedTask;
    private void RequestInstall()
    {
        // Reserve before awaiting the opening refresh: repeated requests must not queue pickers.
        if (_closed || _installRequested || !_pick.IsEnabled) return;
        _installRequested = true; Busy(_busy);
        var pending = Work; Work = AfterRefresh(pending);
    }
    private async Task AfterRefresh(Task pending)
    {
        try { await pending; await PickAsync(); }
        finally { _installRequested = false; if (!_closed) Busy(_busy); }
    }
    internal PluginManagerWindow(PluginManagerStore store, Func<ImmutableArray<PluginRunningState>> running,
        Func<Task<string?>>? picker = null)
    {
        _store = store; _running = running; _picker = picker;
        _notice.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) _notice.IsVisible = !string.IsNullOrEmpty(_notice.Text); };
        Name = "PluginManager"; Width = 760; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(TitleProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Extensions.Manage"));
        var tools = new WrapPanel { Orientation = Orientation.Horizontal }; tools.Children.Add(_pick); tools.Children.Add(_refresh);
        var close = WindowUx.Action("Action.Close", "PluginClose"); close.Click += (_, _) => Close();
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        body.Children.Add(tools); body.Children.Add(WindowUx.Label("Extensions.Storage")); body.Children.Add(_notice);
        body.Children.Add(_entries); body.Children.Add(_review); body.Children.Add(new WrapPanel { Children = { close } });
        Content = body; WindowUx.Prepare(this);
        _pick.Click += (_, _) => RequestInstall(); _refresh.Click += (_, _) => Work = RefreshAsync();
        Opened += (_, _) => Work = RefreshAsync();
        App.LanguageChanged += OnLanguage;
        Closed += async (_, _) =>
        {
            _closed = true; App.LanguageChanged -= OnLanguage; _lifetime.Cancel();
            try { await Work; _package?.Dispose(); } catch { /* Leave changed staging intact rather than deleting foreign data. */ }
            _lifetime.Dispose();
        };
    }
    private void OnLanguage() { if (!_closed && !_busy && _package == null) Work = RefreshAsync(); }
    private static TextBlock Value(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private static void Field(StackPanel panel, string key, string value)
    {
        // One wrapping text flow: long paths/hashes cannot force a star column outside the viewport.
        var row = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var label = new Run { FontWeight = FontWeight.SemiBold };
        label.Bind(Run.TextProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key));
        row.Inlines!.Add(label); row.Inlines.Add(new Run(" : " + value)); panel.Children.Add(row);
    }
    private void Busy(bool value)
    {
        _busy = value; var enabled = !value && !_installRequested;
        _pick.IsEnabled = enabled && (_picker != null || StorageProvider.CanOpen); _refresh.IsEnabled = enabled;
        _entries.IsEnabled = enabled; _review.IsEnabled = enabled;
    }
    private void Error(Exception error)
    {
        var code = error is PluginManagerException managed ? managed.Code : error is UnauthorizedAccessException ? "Access" : error is System.Text.Json.JsonException or BadImageFormatException ? "InvalidManifest" : "Generic";
        _notice.Text = WindowUx.Text("Extensions.Error." + code);
    }
    internal async Task RefreshAsync()
    {
        if (_busy || _closed) return; Busy(true);
        try
        {
            var running = _running(); var entries = await Task.Run(() => _store.List(running), _lifetime.Token);
            if (_closed) return; _entries.Children.Clear();
            if (entries.IsEmpty) _entries.Children.Add(WindowUx.Label("Extensions.Empty"));
            foreach (var entry in entries) _entries.Children.Add(Card(entry));
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closed) Error(error); }
        finally { if (!_closed) Busy(false); }
    }
    private Control Card(PluginManagerEntry entry)
    {
        var d = entry.Discovery; var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = d.Manifest?.Name ?? d.Id, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Value(d.Id));
        Field(panel, "Extensions.Version", d.Manifest?.Version ?? "—");
        Field(panel, "Extensions.Publisher", entry.Publisher.Length > 0 ? entry.Publisher : WindowUx.Text("Extensions.UnknownPublisher"));
        Field(panel, "Extensions.Api", "Plugin API " + (d.Manifest?.ApiVersion ?? "—") + " / " + (entry.Compatible ? "1.0 ✓" : WindowUx.Text("Extensions.Incompatible")));
        if (!string.IsNullOrWhiteSpace(d.Manifest?.Description)) panel.Children.Add(Value(d.Manifest.Description));
        Field(panel, "Extensions.Location", d.Directory);
        var current = entry.Active ? "Active" : entry.Error != null ? "LoadError" : entry.Approved && !entry.EnabledNextStart && !entry.RestartRequired ? "Disabled" : "NotLoaded";
        var next = entry.PendingRemoval ? "Removal" : !entry.Compatible ? "Incompatible" : !entry.Approved ? "ApprovalRequired" : entry.EnabledNextStart ? "Active" : "Disabled";
        Field(panel, "Extensions.Now", WindowUx.Text("Extensions." + current)); Field(panel, "Extensions.Next", WindowUx.Text("Extensions." + next));
        if (entry.RestartRequired) panel.Children.Add(WindowUx.Label("Extensions.Restart"));
        if (entry.Error != null) panel.Children.Add(Value(entry.PendingRemoval ? WindowUx.Text("Extensions.Error.Generic") : WindowUx.Text("Extensions.LoadError") + " : " + entry.Error));
        if (d.Code is not ("Approved" or "Disabled" or "NotApproved" or "BundleChanged" or "PendingRemoval"))
            panel.Children.Add(Value(d.Code == "DuplicateId" ? WindowUx.Text("Extensions.Error.DuplicateId") : WindowUx.Text("Extensions.LoadError") + " : " + d.Code));
        if (!entry.Owned) panel.Children.Add(WindowUx.Label("Extensions.Legacy"));
        var enable = WindowUx.Action("Extensions.Enable", "PluginEnable_" + d.Id);
        var disable = WindowUx.Action("Extensions.Disable", "PluginDisable_" + d.Id);
        var uninstall = WindowUx.Action("Extensions.Uninstall", "PluginUninstall_" + d.Id);
        enable.IsEnabled = entry.Compatible && !entry.EnabledNextStart && !entry.PendingRemoval;
        disable.IsEnabled = entry.EnabledNextStart && !entry.PendingRemoval;
        uninstall.IsEnabled = entry.Owned && !entry.PendingRemoval;
        enable.Click += (_, _) => { if (!enable.IsEnabled) return; if (entry.Approved) Work = MutateAsync(() => _store.SetEnabled(d.Id, true)); else ShowApproval(entry); };
        disable.Click += (_, _) => { if (disable.IsEnabled) Work = MutateAsync(() => _store.SetEnabled(d.Id, false)); };
        uninstall.Click += (_, _) => { if (uninstall.IsEnabled) ShowUninstall(entry); };
        panel.Children.Add(new WrapPanel { Children = { enable, disable, uninstall } });
        var border = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = panel };
        border.Bind(Border.BorderBrushProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("BorderBrush"));
        return border;
    }
    private async Task MutateAsync(Action action)
    {
        if (_busy || _closed) return; Busy(true); _notice.Text = WindowUx.Text("Extensions.Busy");
        try { await Task.Run(action, _lifetime.Token); if (!_closed) { _notice.Text = WindowUx.Text("Extensions.Restart"); ClearReview(); } }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closed) Error(error); }
        finally { if (!_closed) { Busy(false); await RefreshAsync(); } }
    }
    private async Task PickAsync()
    {
        if (_busy || _closed) return;
        try
        {
            string? path;
            if (_picker != null) path = await _picker();
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new() { Title = WindowUx.Text("Extensions.Picker"), AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("ODG extension") { Patterns = new[] { "*.odgplugin" } } } });
                path = files.FirstOrDefault()?.TryGetLocalPath();
            }
            if (path != null) await ReviewAsync(path);
        }
        catch (Exception error) { if (!_closed) Error(error); }
    }
    internal async Task ReviewAsync(string file)
    {
        if (_busy || _closed) return; ClearReview(); Busy(true); _notice.Text = WindowUx.Text("Extensions.Busy");
        try
        {
            var package = await Task.Run(() => _store.Inspect(file, _lifetime.Token));
            if (_closed) { package.Dispose(); return; }
            _package = package; _notice.Text = "";
            ReviewFields(package.Manifest.Name, package.Manifest.Id, package.Manifest.Version, package.Manifest.ApiVersion, package.Publisher, package.Source, package.Hash);
            AddApproval(() => _store.Install(package, true, _lifetime.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_closed) Error(error); }
        finally { if (!_closed) Busy(false); }
    }
    private void ReviewFields(string name, string id, string version, string api, string publisher, string source, string hash)
    {
        _entries.IsVisible = false; _review.Children.Clear(); _review.IsVisible = true; _review.Children.Add(WindowUx.Label("Extensions.Review"));
        _review.Children.Add(Value(name + " (" + id + ")"));
        Field(_review, "Extensions.Version", version); Field(_review, "Extensions.Publisher", publisher.Length > 0 ? publisher : WindowUx.Text("Extensions.UnknownPublisher"));
        Field(_review, "Extensions.Api", "Plugin API " + api); Field(_review, "Extensions.Source", source); Field(_review, "Extensions.Hash", hash);
    }
    private void AddApproval(Action approved)
    {
        _review.Children.Add(WindowUx.Label("Extensions.Trust"));
        var agree = new CheckBox { Name = "PluginApproval", Content = WindowUx.Label("Extensions.Approve"), IsChecked = false };
        var install = WindowUx.Action(_package != null ? "Extensions.Install" : "Extensions.Enable", "PluginConfirm", isDefault: false); install.IsEnabled = false;
        agree.IsCheckedChanged += (_, _) => install.IsEnabled = agree.IsChecked == true;
        install.Click += (_, _) => { if (agree.IsChecked == true && !_busy) Work = MutateAsync(approved); };
        var cancel = WindowUx.Action("Action.Cancel", "PluginCancelReview"); cancel.Click += (_, _) => { if (!_busy) ClearReview(); };
        _review.Children.Add(agree); _review.Children.Add(new WrapPanel { Children = { install, cancel } }); agree.Focus();
    }
    private void ShowApproval(PluginManagerEntry entry)
    {
        ClearReview(); var m = entry.Discovery.Manifest!;
        ReviewFields(m.Name, m.Id, m.Version, m.ApiVersion, entry.Publisher, entry.Discovery.Directory, entry.Hash);
        AddApproval(() => _store.SetEnabled(m.Id, true, true, entry.Hash));
    }
    private void ShowUninstall(PluginManagerEntry entry)
    {
        ClearReview(); _entries.IsVisible = false; _review.IsVisible = true; _review.Children.Add(Value(entry.Discovery.Manifest?.Name + " (" + entry.Discovery.Id + ")"));
        _review.Children.Add(WindowUx.Label("Extensions.UninstallNotice"));
        var confirm = WindowUx.Action("Extensions.ConfirmUninstall", "PluginConfirmUninstall");
        var cancel = WindowUx.Action("Action.Cancel", "PluginCancelReview"); cancel.Click += (_, _) => ClearReview();
        confirm.Click += (_, _) => { if (!_busy) Work = MutateAsync(() => _store.QueueUninstall(entry.Discovery.Id, true)); };
        _review.Children.Add(new WrapPanel { Children = { confirm, cancel } }); cancel.Focus();
    }
    private void ClearReview()
    {
        try { _package?.Dispose(); } catch (Exception error) { if (!_closed) Error(error); }
        _package = null; _review.Children.Clear(); _review.IsVisible = false; _entries.IsVisible = true;
    }
}
