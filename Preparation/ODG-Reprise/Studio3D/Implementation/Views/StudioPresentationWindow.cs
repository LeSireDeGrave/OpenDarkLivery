// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class StudioPresentationWindow : Window
{
    private readonly LiveryObjMesh _vehicle;
    private readonly LiveryZone[] _zones;
    private readonly StudioAtlasTexture? _active;
    private readonly StudioAtlasTexture[] _others;
    private readonly Navigation3dPreferences _navigation;
    private readonly bool _software;
    private readonly Func<StudioPresentation, bool> _persist;
    private readonly Grid _display = new();
    private readonly TextBlock _status = Label("");
    private readonly TextBlock _engine = Label("");
    private readonly ProgressBar _progress = new() { Minimum = 0, IsVisible = false };
    private readonly Button _abort = new() { Content = "Annuler le rendu", IsEnabled = false };
    private readonly NumericUpDown _width = Numeric(1, int.MaxValue, 1920);
    private readonly NumericUpDown _height = Numeric(1, int.MaxValue, 1080);
    private readonly ComboBox _shots = new();
    private readonly TabControl _options;
    private readonly Dictionary<Guid, object> _decoded = [];
    private LiveryPreviewControl? _preview;
    private StudioMediaRenderer? _renderer;
    private (StudioBackdrop Type, Guid? Asset)? _scenery;
    private StudioPresentation _data;
    private StudioShot _shot;
    private CancellationTokenSource? _job;
    private string? _ffmpeg = StudioVideoEncoder.FindExecutable();
    private bool _refreshing;
    private Action? _loadPhoto;
    private Action? _loadKeys;

    internal StudioPresentationWindow(LiveryObjMesh vehicle, LiveryProject project, StudioAtlasTexture? active,
        StudioAtlasTexture[] others, LiveryCamera camera, StudioPresentation? existing, Navigation3dPreferences navigation,
        bool software, Func<StudioPresentation, bool> persist)
    {
        (_vehicle, _zones, _active, _others, _navigation, _software, _persist) = (vehicle, project.Zones, active, others, navigation, software, persist);
        _data = existing ?? StudioPresentation.New(StudioShot.From(camera) with { Name = "Trois-quarts" });
        if (existing == null) _data = _data with { Board = StudioBoard.Default with { Vehicle = project.Vehicle } };
        _shot = _data.Shots[0];
        Title = "Studio Photo & Vidéo";
        Width = 1280; Height = 820; MinWidth = 740; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowUx.Prepare(this, constrainChoices: false);
        var top = new StackPanel
        {
            Spacing = 6, Children = { Row(Label("Configuration"), _shots, Label("Largeur px"), _width, Label("Hauteur px"), _height, _abort),
                _progress, _status, _engine }
        };
        var photo = PhotoPanel();
        _options = new TabControl
        {
            ItemsSource = new[] { Tab("Photo", photo), Tab("Vidéo", TimelinePanel()), Tab("Planche", BoardPanel()) }
        };
        var view = new Grid { ColumnDefinitions = new("*,8,370"), Children = { _display } };
        var handle = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(handle, 1); view.Children.Add(handle);
        Grid.SetColumn(_options, 2); view.Children.Add(_options);
        Content = new Grid { Margin = new Thickness(12), RowDefinitions = new("Auto,*"), Children = { top, view } };
        Grid.SetRow(view, 1);
        _shots.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _shots.SelectedIndex >= 0) Select(_data.Shots[_shots.SelectedIndex]);
        };
        _abort.Click += (_, _) => _job?.Cancel();
        Closing += (_, args) =>
        {
            if (_job == null) return;
            args.Cancel = true;
            _job.Cancel();
        };
        Closed += (_, _) => { StopPlayback(); _preview?.Dispose(); };
        RefreshShots();
        Select(_shot);
    }

    internal LiveryPreviewControl? Preview => _preview;
    internal StudioPresentation Presentation => _data;
    internal StudioShot Shot => _shot;

    private void Select(StudioShot shot)
    {
        _shot = shot;
        _refreshing = true;
        _shots.SelectedIndex = Array.FindIndex(_data.Shots, s => s.Id == shot.Id);
        _loadPhoto?.Invoke();
        _refreshing = false;
        ShowShot();
    }

    private void RefreshShots()
    {
        _refreshing = true;
        _shots.ItemsSource = _data.Shots.Select(s => s.Name).ToArray();
        _shots.SelectedIndex = Array.FindIndex(_data.Shots, s => s.Id == _shot.Id);
        _refreshing = false;
        _loadKeys?.Invoke();
    }

    private bool Save(StudioPresentation next)
    {
        next = next with { Keys = next.Keys.OrderBy(key => key.Time).ToArray() };
        if (!next.IsValid) { _status.Text = "Configuration invalide. Vérifiez le nom, les images clés et les ressources."; return false; }
        if (!_persist(next)) { _status.Text = "Le projet a changé. Rouvrez son studio pour enregistrer."; return false; }
        _data = next;
        RefreshShots();
        _status.Text = "Configuration enregistrée dans le projet.";
        return true;
    }

    private bool SaveShot(bool duplicate = false)
    {
        var next = duplicate ? _shot with { Id = Guid.NewGuid(), Name = _shot.Name + " (copie)" } : _shot;
        var shots = _data.Shots.Any(s => s.Id == next.Id) ? _data.Shots.Select(s => s.Id == next.Id ? next : s).ToArray()
            : [.. _data.Shots, next];
        if (!Save(_data with { Shots = shots })) return false;
        Select(next);
        return true;
    }

    private T? Resource<T>(Guid? id, StudioAssetKind kind) where T : class
    {
        if (id == null) return null;
        var asset = _data.Assets.Single(a => a.Id == id && a.Kind == kind);
        if (_decoded.TryGetValue(asset.Id, out var cached)) return (T)cached;
        using var buffer = new MemoryStream(asset.Content.Bytes, writable: false);
        object resource = kind switch
        {
            StudioAssetKind.Hdri => ShowroomHdri.Read(buffer),
            StudioAssetKind.Environment => StudioModel.ReadBundle(asset.Content),
            _ => OdlArchive.DecodeImage(asset.Content.Bytes)
        };
        _decoded.Add(asset.Id, resource);
        return (T)resource;
    }

    internal void Present(StudioShot shot)
    {
        var scene = Scene(shot);
        Ready(shot);
        _preview!.UseStudioCamera(shot.Camera, scene);
    }

    private void ShowShot()
    {
        try { Present(_shot); }
        catch (Exception error) { _status.Text = error.GetBaseException().Message; }
    }

    private ShowroomScene Scene(StudioShot shot)
    {
        if (shot.Backdrop == StudioBackdrop.Photo && shot.Background == null)
            throw new InvalidOperationException("Importez une photographie pour ce fond.");
        return StudioMediaRenderer.Light(shot,
            shot.Backdrop == StudioBackdrop.Photo ? Resource<ImagePixels>(shot.Background, StudioAssetKind.Photo) : null,
            Resource<ShowroomHdri>(shot.Hdri, StudioAssetKind.Hdri)) with
        {
            Floor = shot.Backdrop is not (StudioBackdrop.Garage or StudioBackdrop.Outdoor or StudioBackdrop.Circuit or StudioBackdrop.Model)
        };
    }

    private void Ready(StudioShot shot)
    {
        var key = shot.Backdrop is StudioBackdrop.Garage or StudioBackdrop.Outdoor or StudioBackdrop.Circuit or StudioBackdrop.Model
            ? (shot.Backdrop, shot.Environment) : (StudioBackdrop.Dark, (Guid?)null);
        if (_scenery == key && _preview != null) return;
        var mesh = StudioScenery.For(_vehicle, shot.Backdrop,
            shot.Backdrop == StudioBackdrop.Model ? Resource<StudioModel>(shot.Environment, StudioAssetKind.Environment) : null);
        _preview?.Dispose();
        _display.Children.Clear();
        _preview = new LiveryPreviewControl(mesh, _zones, showroom: true);
        var gpu = _preview.AttachGpu();
        _preview.SetForceSoftware(_software);
        _preview.SetNavigation(_navigation);
        _preview.SetOtherAtlases(_others);
        if (_active != null) _preview.SetTexture(_active.Pixels, _active.Width, _active.Height);
        _preview.GraphicsChanged += message => _engine.Text = message;
        _preview.RenderError += message => _status.Text = message;
        _display.Children.Add(gpu);
        _display.Children.Add(_preview);
        _scenery = key;
        _renderer = new(_preview, _active, _others);
    }

    internal async Task<byte[]> Capture(StudioShot shot, int width, int height, bool jpeg, bool transparent, CancellationToken token)
    {
        Present(shot);
        // Give the native surface a layout/present pass when a key activates a new environment.
        await Dispatcher.UIThread.InvokeAsync(UpdateLayout, DispatcherPriority.Background);
        var view = _preview!;
        while (!view.HasRenderingDecision && IsVisible)
            await Task.Delay(25, token);
        token.ThrowIfCancellationRequested();
        return await _renderer!.Capture(shot, Scene(shot), width, height, jpeg, transparent, token);
    }

    internal Task ExportVideo(string path, StudioVideoSettings settings, double speed, string? ffmpeg, CancellationToken token) =>
        StudioVideoEncoder.Export(path, settings, _data.Duration / speed, ffmpeg,
            (time, cancellation) => Capture(_data.At(time * speed, _shot), settings.Width, settings.Height, false, false, cancellation),
            Progress, token);

    internal Task<byte[]> CaptureBoard(StudioBoard board, int width, int height, CancellationToken token) =>
        StudioBoardRenderer.Capture(board, _shot, _vehicle.Source?.IsGltf == true, width, height,
            board.Logo is { } id ? _data.Assets.Single(a => a.Id == id).Content.Bytes : null,
            (shot, w, h, cancellation) => Capture(shot, w, h, false, false, cancellation), Progress, token);

    private async Task Run(Func<CancellationToken, Task> work)
    {
        if (_job != null) return;
        StopPlayback();
        using var cancellation = new CancellationTokenSource();
        _job = cancellation;
        _options.IsEnabled = _shots.IsEnabled = _width.IsEnabled = _height.IsEnabled = false;
        _display.IsHitTestVisible = false;
        _abort.IsEnabled = true;
        Progress(0, 1);
        try
        {
            await work(cancellation.Token);
            _status.Text = "Export terminé.";
        }
        catch (OperationCanceledException) { _status.Text = "Rendu annulé."; }
        catch (Exception error) { _status.Text = error.GetBaseException().Message; }
        finally
        {
            _job = null;
            _options.IsEnabled = _shots.IsEnabled = _width.IsEnabled = _height.IsEnabled = true;
            _display.IsHitTestVisible = true;
            _abort.IsEnabled = _progress.IsVisible = false;
            if (IsVisible) ShowShot();
        }
    }

    private void Progress(long current, long total)
    {
        _progress.IsVisible = true;
        _progress.Maximum = total;
        _progress.Value = current;
        _status.Text = $"Rendu · {current:N0} / {total:N0}";
    }

    private async Task<string?> FileFor(string title, string name, string extension)
    {
        var result = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = title, DefaultExtension = extension, SuggestedFileName = name,
            ShowOverwritePrompt = true, FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }]
        });
        return result?.TryGetLocalPath();
    }

    private async Task<StudioAsset?> Import(StudioAssetKind kind, string title, params string[] patterns)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            { Title = title, AllowMultiple = false, FileTypeFilter = [new FilePickerFileType(title) { Patterns = patterns }] });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return null;
            var data = await Task.Run(() =>
            {
                if (kind == StudioAssetKind.Environment) return StudioModel.Read(path).Package().Bytes;
                var length = new FileInfo(path).Length;
                if (length > Array.MaxLength) throw new InvalidOperationException("La ressource dépasse la capacité du tampon contigu.");
                using var memory = RasterMemoryBudget.Reserve(checked(length * 2));
                var bytes = File.ReadAllBytes(path);
                if (kind == StudioAssetKind.Hdri) _ = ShowroomHdri.Read(new MemoryStream(bytes, false));
                else _ = OdlArchive.DecodeImage(bytes);
                return bytes;
            });
            var asset = new StudioAsset(Guid.NewGuid(), Path.GetFileName(path), kind, new(data));
            _data = _data with { Assets = [.. _data.Assets, asset] };
            return asset;
        }
        catch (Exception error) { _status.Text = error.GetBaseException().Message; return null; }
    }

    private static TabItem Tab(string title, Control content) => new()
    {
        Header = title, Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
    };
    private static StackPanel Panel() => new() { Spacing = 7, Margin = new Thickness(8) };
    private static WrapPanel Row(params Control[] values)
    {
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 5 };
        row.Children.AddRange(values);
        return row;
    }
    private static TextBlock Label(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private static Button Button(string value, Action action)
    {
        var result = new Button { Content = value };
        result.Click += (_, _) => action();
        return result;
    }
    private static NumericUpDown Numeric(decimal min, decimal max, decimal value, decimal step = 1) =>
        new() { Minimum = min, Maximum = max, Value = value, Increment = step, MinWidth = 92, FormatString = "0.####" };
    private static void Field(Panel panel, string title, Control control)
    {
        AutomationProperties.SetName(control, title);
        panel.Children.Add(Row(Label(title), control));
    }

    private (int Width, int Height) Dimensions() => ((int)(_width.Value ?? 1920), (int)(_height.Value ?? 1080));
}
