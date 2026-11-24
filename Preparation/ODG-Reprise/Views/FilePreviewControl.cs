// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>Common lazy thumbnail/selected-file pane. Attach in a virtualized item template
/// or a selection pane; detachment and source changes cancel only this consumer.</summary>
public sealed class FilePreviewControl : UserControl
{
    private static readonly Lazy<PreviewService> Shared = new(() => PreviewService.CreateDefault());
    internal static PreviewService SharedService => Shared.Value;
    internal static void ShutdownSharedService()
    {
        if (Shared.IsValueCreated) Shared.Value.RequestShutdown();
    }
    public static readonly StyledProperty<bool> AutoSizeProperty =
        AvaloniaProperty.Register<FilePreviewControl,bool>(nameof(AutoSize));
    public bool AutoSize {get=>GetValue(AutoSizeProperty);set=>SetValue(AutoSizeProperty,value);}
    public static readonly StyledProperty<bool> ShowStatusProperty =
        AvaloniaProperty.Register<FilePreviewControl, bool>(nameof(ShowStatus), true);
    public bool ShowStatus { get => GetValue(ShowStatusProperty); set => SetValue(ShowStatusProperty, value); }
    public static readonly StyledProperty<string?> SourcePathProperty =
        AvaloniaProperty.Register<FilePreviewControl, string?>(nameof(SourcePath));
    public static readonly StyledProperty<int> PreviewWidthProperty =
        AvaloniaProperty.Register<FilePreviewControl, int>(nameof(PreviewWidth), 160);
    public static readonly StyledProperty<int> PreviewHeightProperty =
        AvaloniaProperty.Register<FilePreviewControl, int>(nameof(PreviewHeight), 120);
    public static readonly StyledProperty<PreviewPriority> PriorityProperty =
        AvaloniaProperty.Register<FilePreviewControl, PreviewPriority>(nameof(Priority), PreviewPriority.Visible);
    public string? SourcePath { get => GetValue(SourcePathProperty); set => SetValue(SourcePathProperty, value); }
    public int PreviewWidth { get => GetValue(PreviewWidthProperty); set => SetValue(PreviewWidthProperty, value); }
    public int PreviewHeight { get => GetValue(PreviewHeightProperty); set => SetValue(PreviewHeightProperty, value); }
    public PreviewPriority Priority { get => GetValue(PriorityProperty); set => SetValue(PriorityProperty, value); }
    public PreviewStatus? Status { get; private set; }
    internal Core.ImportDiagnostic? Diagnostic { get; private set; }
    internal event Action<PreviewResult?>? PreviewResultChanged;
    public bool IsLoading { get; private set; }
    public string StatusText => _status.Text ?? "";
    public Task Pending { get; private set; } = Task.CompletedTask;
    private readonly PreviewService _service;
    private readonly Grid _surface = new();
    private double? _dxfFactor;
    private readonly Button _dxfUnits = new() { Name = "PreviewDxfUnits", Content = "Choisir les unités DXF…", IsVisible = false };
    private TopLevel? _topLevel;
    internal PreviewRequest? LastRequest {get;private set;}
    private readonly Image _image = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Expander _remarks = new() { Header = "Informations sur l’aperçu", IsVisible = false };
    private readonly TextBlock _placeholder = new() { Text = "▧", FontSize = 28, IsHitTestVisible = false,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private CancellationTokenSource? _request;
    private Bitmap? _bitmap;
    private bool _attached;
    private long _generation;

    public FilePreviewControl() : this(Shared.Value) { }
    public FilePreviewControl(PreviewService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        _remarks.Content = new ScrollViewer { Content = _details, MaxHeight = 120,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var messages = new StackPanel { Children = { _status, _remarks, _dxfUnits } };
        _dxfUnits.Click += async (_, _) =>
        {
            var path = SourcePath;
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var factor = await DxfUnitsDialog.ChooseAsync(owner);
            if (path == SourcePath && factor.HasValue) { _dxfFactor = factor; Refresh(); }
        };
        _surface.Children.Add(_placeholder);_surface.Children.Add(_image);
        grid.Children.Add(_surface); Grid.SetRow(messages, 1); grid.Children.Add(messages); Content = grid;
        _surface.SizeChanged += (_,_) => RefreshSize();
        _status.Text = "Sélectionnez un fichier.";
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e); _attached = true;
        _topLevel=TopLevel.GetTopLevel(this);if(_topLevel!=null)_topLevel.PropertyChanged+=TopLevelChanged;
        Refresh();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;if(_topLevel!=null)_topLevel.PropertyChanged-=TopLevelChanged;_topLevel=null;
        Cancel(); ClearImage(); base.OnDetachedFromVisualTree(e);
    }
    private void TopLevelChanged(object? sender,AvaloniaPropertyChangedEventArgs e)
    {if(e.Property.Name==nameof(TopLevel.RenderScaling))RefreshSize();}
    private PreviewRequest Request(string path)
    {
        if(!AutoSize || _surface.Bounds.Width<1 || _surface.Bounds.Height<1)return new(path,PreviewWidth,PreviewHeight,Priority,DxfMillimetersPerUnit:_dxfFactor);
        var density=Math.Min(_topLevel?.RenderScaling ?? 1,1024/Math.Max(_surface.Bounds.Width,_surface.Bounds.Height));
        return new(path,Math.Clamp((int)Math.Round(_surface.Bounds.Width*density),1,1024),
            Math.Clamp((int)Math.Round(_surface.Bounds.Height*density),1,1024),Priority,density,_dxfFactor);
    }
    private void RefreshSize()
    {
        if(_attached && AutoSize && !string.IsNullOrWhiteSpace(SourcePath) && Request(SourcePath)!=LastRequest)Refresh(true);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourcePathProperty) { _dxfFactor = null; _dxfUnits.IsVisible = false; }
        if (change.Property == ShowStatusProperty) UpdateStatusVisibility();
        if (change.Property == SourcePathProperty || change.Property == PreviewWidthProperty ||
            change.Property == PreviewHeightProperty || change.Property == PriorityProperty || change.Property==AutoSizeProperty)
            if (_attached) Refresh();
    }
    private void Cancel()
    {
        _generation++; _request?.Cancel(); _request?.Dispose(); _request = null; IsLoading = false;
    }
    private void ClearImage() { _image.Source = null; _bitmap?.Dispose(); _bitmap = null; _placeholder.IsVisible = true; }
    private void UpdateStatusVisibility()
    {
        var hasRemarks = Status == PreviewStatus.Ready && !string.IsNullOrEmpty(_status.Text);
        _status.IsVisible = ShowStatus && !hasRemarks;
        _remarks.IsVisible = ShowStatus && hasRemarks;
        _details.Text = hasRemarks ? _status.Text : null;
        _dxfUnits.IsVisible = ShowStatus && Status == PreviewStatus.Unavailable && _status.Text?.Contains("$INSUNITS", StringComparison.Ordinal) == true;
    }
    private void Refresh(bool resizing=false)
    {
        Cancel();
        if(!resizing){ClearImage(); Status = null; Diagnostic = null; _remarks.IsExpanded = false; UpdateStatusVisibility(); PreviewResultChanged?.Invoke(null);}
        if (string.IsNullOrWhiteSpace(SourcePath)) { _status.Text = "Sélectionnez un fichier."; return; }
        _request = new(); IsLoading = true;if(!resizing)_status.Text = "Chargement de l’aperçu…";
        Pending = Load(_generation, SourcePath, _request.Token);
    }
    private async Task Load(long generation, string path, CancellationToken token)
    {
        PreviewResult result;
        try
        {
            // Coalesce layout/resize bursts; no geometry work on the dispatcher.
            if(AutoSize)await Task.Delay(120,token);
            LastRequest=Request(path);
            result = await _service.GetAsync(LastRequest, token);
        }
        catch(OperationCanceledException){return;}
        catch (Exception e) when (e is ArgumentException or ObjectDisposedException)
        { result = new(PreviewStatus.Unavailable, Core.DocumentFormat.Unknown, Message: "Aperçu indisponible."); }
        if (!_attached || generation != _generation || token.IsCancellationRequested) return;
        IsLoading = false; Status = result.Status; Diagnostic = result.Diagnostic;
        _status.Text = result.Message ?? (result.Status is PreviewStatus.Ready or PreviewStatus.Cancelled ? "" : "Aperçu indisponible.");
        UpdateStatusVisibility();
        PreviewResultChanged?.Invoke(result);
        if (result.Image == null) return;
        try
        {
            using var input = result.Image.OpenRead();var bitmap=new Bitmap(input);ClearImage();_bitmap=bitmap;_image.Source = _bitmap; _placeholder.IsVisible = false;
        }
        catch (Exception e) when (e is ArgumentException or System.IO.IOException)
        { ClearImage(); Status = PreviewStatus.Invalid; _status.Text = "Aperçu endommagé."; UpdateStatusVisibility(); }
    }
}
