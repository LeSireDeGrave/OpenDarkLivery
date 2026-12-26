// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record RasterGesture(Document Document, LiveryProject Project, ILayer Layer, bool IsNew,
        LiveryLayerSettings Settings, Dictionary<PaintTile, ImageShape> Original, RasterPaintStroke Stroke, RasterPaintLayerControl Visual)
    {
        internal Dictionary<PaintTile, ImagePixels> Draft { get; } = [];
        internal ShapeBounds? DraftBounds { get; set; }
        internal RasterDraft RasterDraft => new(Layer, Settings, IsNew, Draft);
    }

    private RasterTool _rasterTool;
    private RasterPaintScope _rasterScope;
    private PixelSelectionOperation _pixelSelectionOperation;
    private PixelSelection? _pixelSelection;
    private (int Width,int Height,string Atlas,Dictionary<PaintTile,ImagePixels> Tiles)? _pixelClipboard;
    private bool _stampEnabled, _stampAligned=true;
    private SKPoint? _stampSource, _stampOffset;
    private StreamGeometry? _pixelOutline;
    private (Guid Document, string Guide, ImagePixels? Source, string? Model, int Width, int Height, RasterUvCoverage? Result)? _uvPaintCache;
    private RasterGesture? _rasterGesture;
    private IPointer? _rasterPointer;
    private SKPoint? _rasterPosition;
    private double _rasterPressure = 1;
    private readonly List<SKPoint> _rasterPoints = [];
    private readonly DispatcherTimer _sprayClock = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private ILayer? _rasterTarget;
    private WrapPanel? _rasterContext;
    private ComboBox? _rasterScopeChoice;
    private TextBlock? _rasterStatus;
    private Button? _rasterUvHelp;
    private TextBlock? _rasterLimitLabel;
    private readonly List<Control> _rasterVerticalHeadings = [];
    private CompactColorPickerControl? _horizontalInk;
    private readonly List<Control> _paintZone = [];
    private readonly List<Grid> _rasterInputRows = [];
    private RasterGesture? _queuedRasterPreview;
    private int _rasterTolerance = 24, _rasterEdgeRadius = 5;
    private VectorColor _rasterInk = VectorColor.Parse("#E85D3D");
    private VectorColor _rasterOtherInk = VectorColor.Parse("#233F71");
    private RasterBrush _rasterBrush = new(96, .75, 1, .8, .17, 1, 28, true);
    private OpacityControl? _rasterOpacity;
    private Border? _rasterOpacitySample;

    private bool RasterSelectionTool => _rasterTool >= RasterTool.Rectangle;
    private bool RasterDabTool => _rasterTool is RasterTool.Brush or RasterTool.Spray or RasterTool.Smudge or RasterTool.Eraser;
#if ODL_STUDIO_3D
    private bool RasterActive => RasterToolsAvailable && _workshopLayout != 1 && _workshopMaximizedPane != 1;
#else
    private bool RasterActive => RasterToolsAvailable;
#endif
    private bool RasterToolsAvailable => _rasterTool != RasterTool.None && !IsFinalArtworkPreview && _artworkView == ArtworkView.Creation
        && _workshopDisplay == WorkshopDisplay.Composition
        && !WorkshopStart.IsVisible && !WorkshopOperation.IsVisible;

    private static (int Width, int Height) RasterSize(LiveryProject project)
    {
        var output = LiveryGames.Get(project).OutputSize(project);
        return output.Width > 4096 || output.Height > 4096 ? output : (project.Width, project.Height);
    }

    private void InitializeRasterPainting()
    {
        _rasterContext = new WrapPanel { IsVisible = false, Margin = new Thickness(6, 2, 2, 0) };
        ContextExtras.Children.Add(_rasterContext);
        CanvasViewport.PaintOverlayRequested += DrawRasterPaintingOverlay;
        _uvHoverTimer.Tick += (_, _) => RefreshUvHover();
        _sprayClock.Tick += (_, _) =>
        {
            if (_rasterGesture is not { } current) { _sprayClock.Stop(); return; }
            current.Stroke.Air();
            RequestRasterPreview(current);
        };
        Closed += (_, _) => { _sprayClock.Stop(); _uvHoverTimer.Stop(); };
    }

    private static string RasterToolName(RasterTool tool) => tool switch
    {
        RasterTool.Brush => "Pinceau",
        RasterTool.Spray => "Aérographe",
        RasterTool.Smudge => "Estompe",
        RasterTool.Eraser => "Gomme",
        RasterTool.Bucket => "Pot de peinture",
        RasterTool.Gradient => "Dégradé",
        RasterTool.Rectangle => "Sélection rectangulaire",
        RasterTool.Ellipse => "Sélection elliptique",
        RasterTool.Lasso => "Lasso libre",
        RasterTool.Polygon => "Lasso polygonal",
        RasterTool.Wand => "Baguette magique",
        RasterTool.Color => "Sélection par couleur",
        RasterTool.Island => "Sélection par îlot UV",
        RasterTool.UvAssist => "Contour assisté",
        _ => ""
    };

    private Button CreateRasterSelectionMenu()
    {
        var button = OpenDarkIcons.Button("raster-selection", "Sélections de pixels");
        button.Width = 36;
        button.Height = 33;
        var menu = new MenuFlyout();
        foreach (var tool in Enum.GetValues<RasterTool>().Where(tool => tool >= RasterTool.Rectangle))
        {
            var entry = new MenuItem { Header = RasterToolName(tool) };
            entry.Click += (_, _) => SetRasterTool(tool);
            menu.Items.Add(entry);
        }
        button.Flyout = menu;
        return button;
    }

    private void SetRasterTool(RasterTool tool)
    {
        if (_viewModel?.Document is not Document { Livery: not null } || IsFinalArtworkPreview) return;
        SelectCreationTool();
        ResetPaintMaskEdit();
        EndColorTool();
        EndMeasurement();
        if (_symmetryActive) CancelSymmetry();
#if ODL_STUDIO_3D
        ShowStudioCreation(_surfacePaintEnabled && _activeWorkshop3d is { CanPaintSurface: true, IsEffectivelyVisible: true }
            && tool is >= RasterTool.Brush and <= RasterTool.Gradient);
#else
        ShowStudioCreation();
#endif
        if (tool == RasterTool.None) return;
        _rasterTool = tool;
        _selectionService.DeselectAll();
        _selectedShapes.Clear();
        UpdateSelectionUI();
        BuildRasterContext();
        UpdateShellContext();
        CanvasViewport.InteractionSurface.Cursor = new(RasterDabTool ? StandardCursorType.None : StandardCursorType.Cross);
        CanvasViewport.InteractionSurface.Focus();
        CanvasViewport.RefreshPaintOverlay();
    }

    private void StopRasterTool(bool resetSelection = false)
    {
        var wasActive = _rasterTool != RasterTool.None;
#if ODL_STUDIO_3D
        _cancelSurfaceStroke?.Invoke();
#endif
        CancelRasterGesture();
        _rasterTool = RasterTool.None;
        _rasterPosition = null;
        ClearUvHover();
        _uvIslandMenu?.Close();
        _uvIslandMenu = null;
        if (resetSelection)
        {
            _rasterScope = RasterPaintScope.Free;
            _pixelSelection = null;
            _lastPixels = null;
            _pixelClipboard = null;
            _stampEnabled = false;
            _stampSource = _stampOffset = null;
            _hidePixelOutline = _lockPaintAlpha = false;
            _chosenUvIslands = [];
            _chosenUvAtlas = null;
            _pixelOutline = null;
            _rasterTarget = null;
            _uvPaintCache = null;
            _uvAssistInk = null;
            _wireCoverage = null;
            _uvSelectionOrigin = UvEntryOrigin.UserSelection;
            _limitToPaintable = false;
            SetLoadedUvProfile(null, null);
        }
        if (!wasActive) return;
        if (_rasterContext != null) _rasterContext.IsVisible = false;
        if (!_shellReady) return;
        CanvasViewport.InteractionSurface.Cursor = new(StandardCursorType.Arrow);
        UpdateShellContext();
        CanvasViewport.RefreshPaintOverlay();
    }

    private void RequestRasterPreview(RasterGesture gesture)
    {
        if (ReferenceEquals(_queuedRasterPreview, gesture)) return;
        _queuedRasterPreview = gesture;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_queuedRasterPreview, gesture)) return;
            _queuedRasterPreview = null;
            if (ReferenceEquals(_rasterGesture, gesture)) PublishRasterPreview(gesture);
        }, DispatcherPriority.Render);
    }

    private ShapeBounds? PublishRasterPreview(RasterGesture gesture)
    {
        var changed = gesture.Stroke.Preview().ToArray();
        if (changed.Length == 0) return null;
        gesture.Visual.UpdateTiles(changed);
        var page = gesture.Document.PageBounds;
        var raster = gesture.Settings.Raster!;
        ShapeBounds? dirty = null;
        foreach (var (tile, pixels) in changed)
        {
            gesture.Draft[tile] = pixels;
            var bounds = new ShapeBounds(page.MinX + tile.X * page.Width / raster.Width,
                page.MinY + tile.Y * page.Height / raster.Height,
                page.MinX + (tile.X + pixels.Width) * page.Width / raster.Width,
                page.MinY + (tile.Y + pixels.Height) * page.Height / raster.Height);
            dirty = MergeRasterBounds(dirty, bounds);
        }
        gesture.DraftBounds = MergeRasterBounds(gesture.DraftBounds, dirty!.Value);
#if ODL_STUDIO_3D
        if (ReferenceEquals(gesture.Document, _viewModel?.Document)) _refreshRasterWorkshop?.Invoke(dirty.Value);
#endif
        return dirty;
    }

    private static ShapeBounds MergeRasterBounds(ShapeBounds? old, ShapeBounds region) => old is { } bounds
        ? new(Math.Min(bounds.MinX, region.MinX), Math.Min(bounds.MinY, region.MinY),
            Math.Max(bounds.MaxX, region.MaxX), Math.Max(bounds.MaxY, region.MaxY)) : region;

    private void BuildRasterContext()
    {
        var panel = _rasterContext!;
        panel.Children.Clear();
        _rasterOpacity = null;
        _rasterOpacitySample = null;
        _rasterVerticalHeadings.Clear();
        _paintZone.Clear();
        _horizontalInk = null;
        _rasterInputRows.Clear();
        _rasterLimitLabel = null;
        var title = WorkshopHeading(RasterToolName(_rasterTool), 13);
        title.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 9, 4);
        panel.Children.Add(title);

        var edit = new MenuFlyout();
        if (!RasterSelectionTool) AddVerticalHeading("Zone de peinture");
        panel.Children.Add(new Button { Content = "Sélection de pixels", Flyout = edit, Margin = new Thickness(0, 0, 6, 4) });
        panel.Children.Add(CreateUvProfileButton());
        if (_rasterTool == RasterTool.Island)
            ToolTip.SetTip(title, "Clic pour sélectionner · Maj pour ajouter · Alt pour retirer.");
        if (RasterSelectionTool)
        {
            var combine = new ComboBox { ItemsSource = new[] { "Remplacer", "Ajouter", "Soustraire", "Intersection" },
                SelectedIndex = (int)_pixelSelectionOperation };
            AutomationProperties.SetName(combine, "Combinaison de sélection");
            combine.SelectionChanged += (_, _) => { if (combine.SelectedIndex >= 0) _pixelSelectionOperation = (PixelSelectionOperation)combine.SelectedIndex; };
            panel.Children.Add(combine);
        }
        else
        {
            _rasterScopeChoice = new ComboBox { ItemsSource = new[] { "Libre", "UV uniquement", "Sélection uniquement" }, SelectedIndex = (int)_rasterScope };
            AutomationProperties.SetName(_rasterScopeChoice, "Zone de peinture");
            _rasterScopeChoice.SelectionChanged += (_, _) =>
            {
                if (_rasterScopeChoice.SelectedIndex < 0) return;
                _rasterScope = (RasterPaintScope)_rasterScopeChoice.SelectedIndex;
                RefreshRasterScopeStatus();
            };
            panel.Children.Add(_rasterScopeChoice);
            const string limitLabel = "Limiter aux surfaces peinturables";
            _rasterLimitLabel = new TextBlock { Text = limitLabel, TextWrapping = TextWrapping.Wrap };
            var limit = new CheckBox { Content = _rasterLimitLabel, IsChecked = _limitToPaintable, Margin = new Thickness(0, 0, 8, 4) };
            AutomationProperties.SetName(limit, limitLabel);
            ToolTip.SetTip(limit, "Intersecte le mode actuel avec les surfaces peinturables vérifiées.");
            limit.IsCheckedChanged += (_, _) =>
            {
                _limitToPaintable = limit.IsChecked == true;
                if (!_limitToPaintable) return;
                if (_viewModel?.Document is Document { Livery: { } project } document && KnownPaintableSurfaces(document, project) is { IsEmpty: false })
                    RasterStatus("");
                else
                {
                    limit.IsChecked = false;
                    RasterStatus("Identifiez les surfaces peinturables avant d’appliquer cette limite.");
                }
            };
            panel.Children.Add(limit);
            _paintZone.AddRange(panel.Children.Skip(1));
            if (_rasterTool is not (RasterTool.Eraser or RasterTool.Smudge))
            {
                AddVerticalHeading("Couleur active");
                AddColor("Couleur active", false);
            }
            if (_rasterTool == RasterTool.Gradient) AddColor("Couleur de fin", true);
            AddVerticalHeading("Réglages du pinceau");
            if (RasterDabTool) AddInput("Taille (px)", _rasterBrush.Diameter, 1, 1024, value => _rasterBrush = _rasterBrush with { Diameter = value });
            _rasterOpacity = new OpacityControl { BeginEdit = BeginRasterOpacity };
            _rasterOpacity.SetCaption("Opacité de l’outil de peinture");
            _rasterOpacity.SetValue(_rasterBrush.Opacity);
            _rasterOpacitySample = new Border { Width = 14, Height = 14, CornerRadius = new(7), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            RefreshRasterOpacitySample();
            var opacityRow = new StackPanel { Width = 160, Spacing = 2,
                Children = { LiveryRow(WorkshopSecondary("Opacité"), _rasterOpacitySample), _rasterOpacity } };
            panel.Children.Add(opacityRow);
            if (RasterDabTool)
            {
                AddInput("Dureté (%)", _rasterBrush.Hardness * 100, 0, 100, value => _rasterBrush = _rasterBrush with { Hardness = value / 100 });
                AddInput("Débit (%)", _rasterBrush.Flow * 100, 1, 100, value => _rasterBrush = _rasterBrush with { Flow = value / 100 });
                AddInput("Espacement (%)", _rasterBrush.Spacing * 100, 5, 150, value => _rasterBrush = _rasterBrush with { Spacing = value / 100 });
                AddVerticalHeading("Tablette graphique");
                var pressure = new CheckBox { Content = "Pression du stylet", IsChecked = _rasterBrush.Pressure };
                pressure.IsCheckedChanged += (_, _) => _rasterBrush = _rasterBrush with { Pressure = pressure.IsChecked == true };
                panel.Children.Add(pressure);
            }
            if (_rasterTool == RasterTool.Spray)
            {
                AddVerticalHeading("Pulvérisation");
                AddInput("Diffusion (%)", _rasterBrush.Scatter * 100, 1, 100, value => _rasterBrush = _rasterBrush with { Scatter = value / 100 });
                AddInput("Densité", _rasterBrush.Density, 1, 96, value => _rasterBrush = _rasterBrush with { Density = (int)value });
            }
        }
        if (_rasterTool is RasterTool.Rectangle or RasterTool.Ellipse)
        {
            var constraint = new CheckBox { Content = _rasterTool == RasterTool.Rectangle ? "Carré" : "Cercle", IsChecked = _equalSides };
            constraint.IsCheckedChanged += (_, _) => _equalSides = constraint.IsChecked == true;
            panel.Children.Add(constraint);
        }
        if (_rasterTool == RasterTool.UvAssist)
            AddInput("Accrochage (px écran)", _snapDistance, 1, 16, value => _snapDistance = (int)value);
        if (_rasterTool==RasterTool.Brush)
        {
            var stamp=new CheckBox{Content="Tampon · Alt + clic pour prélever",IsChecked=_stampEnabled};
            var align=new CheckBox{Content="Aligné",IsChecked=_stampAligned,IsVisible=_stampEnabled};
            stamp.IsCheckedChanged+=(_,_)=>{_stampEnabled=align.IsVisible=stamp.IsChecked==true;_stampOffset=null;};
            align.IsCheckedChanged+=(_,_)=>{_stampAligned=align.IsChecked==true;_stampOffset=null;};
            panel.Children.Add(stamp);panel.Children.Add(align);
            panel.Children.Add(PresetShelf(true));
        }
        if (_rasterTool is RasterTool.Wand or RasterTool.Color or RasterTool.Brush)
        {
            var source = new ComboBox { ItemsSource = new[] { "Composite visible", "Calque actif", "Guide UV" }, SelectedIndex = _sampleSource };
            source.SelectionChanged += (_, _) => _sampleSource = Math.Max(0, source.SelectedIndex);
            panel.Children.Add(source);
            var smooth = new CheckBox { Content = "Lissage", IsChecked = _smoothSample };
            smooth.IsCheckedChanged += (_, _) => _smoothSample = smooth.IsChecked == true;
            if(_rasterTool!=RasterTool.Brush)panel.Children.Add(smooth);
        }
        if (!RasterSelectionTool)
        {
            var protect = new CheckBox { Content = "Protéger les pixels transparents", IsChecked = _lockPaintAlpha };
            protect.IsCheckedChanged += (_, _) => _lockPaintAlpha = protect.IsChecked == true;
            panel.Children.Add(protect);
        }
        if (_rasterTool is RasterTool.Bucket or RasterTool.Wand or RasterTool.Color)
            AddInput("Tolérance", _rasterTolerance, 0, 255, value => _rasterTolerance = (int)value);
        AddInput("Rayon du contour (px)", _rasterEdgeRadius, 1, 64, value => _rasterEdgeRadius = (int)value, menu: edit);
        AddSelectionCommand("Tout sélectionner", () =>
        {
            if (_viewModel?.Document is Document { Livery: { } project })
            {
                var (w, h) = RasterSize(project);
                SetPixelSelection(PixelSelection.All(w, h));
            }
        });
        AddSelectionCommand("Désélectionner", () => SetPixelSelection(null));
        AddSelectionCommand("Copier la zone visible",()=>CopyPixelArea(false));
        AddSelectionCommand("Coller la zone sur un calque",()=>PastePixelArea());
        AddSelectionCommand("Calque depuis la sélection",()=>CopyPixelArea(true));
        AddSelectionCommand("Restaurer la sélection précédente", () =>
        {
            if (_lastPixels is {} last && _viewModel?.Document is Document {Livery:{} p} doc
                && (last.Width,last.Height)==RasterSize(p)&&_lastPixelAtlas==CurrentIslandAtlas(doc,p))
            {
                var atlas = _lastPixelAtlas;
                SetPixelSelection(last);
                _chosenUvAtlas = atlas;
            }
            else RasterStatus("Aucune sélection précédente sur cet atlas.");
        });
        AddSelectionCommand(_hidePixelOutline ? "Afficher le contour" : "Masquer le contour", () =>
        {
            _hidePixelOutline = !_hidePixelOutline;
            CanvasViewport.RefreshPaintOverlay();
            BuildRasterContext();
        });
        AddSelectionCommand("Inverser dans le document", () => ChangePixelSelection(selection => selection.Invert()));
        AddSelectionCommand("Lisser", () => ChangePixelSelection(selection => selection.Smooth(_rasterEdgeRadius)));
        AddSelectionCommand("Inverser dans les surfaces UV", InvertOnUvSurfaces);
        AddSelectionCommand("Sélectionner les surfaces peinturables", SelectPaintableSurfaces);
        AddSelectionCommand("Dilater", () => ChangePixelSelection(selection => selection.Filter(_rasterEdgeRadius, SelectionFilter.Grow)));
        AddSelectionCommand("Contracter", () => ChangePixelSelection(selection => selection.Filter(_rasterEdgeRadius, SelectionFilter.Shrink)));
        AddSelectionCommand("Adoucir", () => ChangePixelSelection(selection => selection.Filter(_rasterEdgeRadius, SelectionFilter.Feather)));
        _rasterStatus = WorkshopSecondary("");
        _rasterStatus.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        _rasterStatus.Margin = new Thickness(7, 4, 8, 5);
        _rasterStatus.IsVisible = false;
        var assistance = new MenuFlyout();
        _rasterUvHelp = new Button { Content = "Configurer la couverture UV…", Flyout = assistance, IsVisible = false,
            Margin = new Thickness(0, 2, 0, 4) };
        var import = new MenuItem { Header = "Importer un profil UV…" };
        import.Click += async (_, _) => await TransferUvProfile(false, _rasterStatus, RefreshRasterScopeStatus);
        var mask = new MenuItem { Header = "Associer un masque UV vérifié…" };
        mask.Click += async (_, _) => await ImportRasterUvCoverage();
        var trace = new MenuItem { Header = "Tracer puis confirmer une zone…" };
        trace.Click += (_, _) => SetRasterTool(RasterTool.UvAssist);
        assistance.Items.Add(import);
        assistance.Items.Add(mask);
        assistance.Items.Add(trace);
#if ODL_STUDIO_3D
        if (Studio3dEnabled)
        {
            var model = new MenuItem { Header = "Associer un modèle 3D…" };
            model.Click += (_, _) => OnLiveryPreview(null, new Avalonia.Interactivity.RoutedEventArgs());
            assistance.Items.Add(model);
        }
#endif
        panel.Children.Add(_rasterStatus);
        panel.Children.Add(_rasterUvHelp);
        panel.IsVisible = true;
        if (_rasterTool == RasterTool.Island)
            panel.Children.Add(WorkshopButton("Contour assisté…", () => SetRasterTool(RasterTool.UvAssist)));
        if (_rasterTool == RasterTool.UvAssist)
        {
            var snap = new CheckBox { Content = "Accroche au filaire", IsChecked = _snapUvWireframe };
            snap.IsCheckedChanged += (_, _) => _snapUvWireframe = snap.IsChecked == true;
            panel.Children.Add(snap);
            RasterStatus("Cliquez autour de la surface. Entrée ferme le contour, Retour arrière retire le dernier sommet.");
        }
        else if (_rasterTool == RasterTool.Polygon) RasterStatus("Cliquez pour poser les sommets, puis Entrée pour fermer.");
        else if (!RasterSelectionTool) RefreshRasterScopeStatus();
        ArrangeRasterContext(_contextFrame?.IsVertical == true);

        void AddVerticalHeading(string text)
        {
            var heading = WorkshopHeading(text, 13);
            heading.Margin = new Thickness(0, 7, 0, 3);
            _rasterVerticalHeadings.Add(heading);
            panel.Children.Add(heading);
        }

        void AddSelectionCommand(string text, Action action)
        {
            var entry = new MenuItem { Header = text };
            entry.Click += (_, _) => action();
            edit.Items.Add(entry);
        }

        void AddColor(string label, bool secondary)
        {
            var picker = new CompactColorPickerControl { ColorHex = (secondary ? _rasterOtherInk : _rasterInk).ToHex() };
            AutomationProperties.SetName(picker, label);
            ToolTip.SetTip(picker, label);
            picker.PropertyChanged += (_, change) =>
            {
                if (change.Property != CompactColorPickerControl.ColorHexProperty || !VectorColor.TryParse(picker.ColorHex, out var color)) return;
                if (secondary) _rasterOtherInk = color;
                else { _rasterInk = color; RefreshRasterOpacitySample(); }
            };
            if (secondary) { panel.Children.Add(picker); return; }
            var dropper = OpenDarkIcons.Button("eyedropper", "Pipette");
            dropper.Click += async (_, _) =>
            {
                var tool = _rasterTool;
                var document = _viewModel?.Document;
                StartColorTool(ColorTool.Eyedropper);
                if (_colorTool != ColorTool.Eyedropper) return;
                _sampleFill = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var sample = await _sampleFill.Task;
                if (document != _viewModel?.Document || _rasterTool != RasterTool.None || !IsVisible) return;
                if (sample is { } color) KeepSample(color);
                SetRasterTool(tool);
            };
            var swatch = new Border { Width = 62, Height = 28, CornerRadius = new(4), Background = new SolidColorBrush(Color.Parse(picker.ColorHex!)) };
            picker.PropertyChanged += (_, e) =>
            {
                if (e.Property == CompactColorPickerControl.ColorHexProperty && Color.TryParse(picker.ColorHex, out var color))
                    swatch.Background = new SolidColorBrush(color);
            };
            var premium = new Button { Content = swatch, Padding = new Thickness(3), Name = "BrushColor" };
            AutomationProperties.SetName(premium, label);
            ToolTip.SetTip(premium, "Choisir la couleur du pinceau");
            premium.Click += async (_, _) =>
            {
                if (_colorEditor != null) return;
                var tool = _rasterTool;
                var document = _viewModel?.Document;
                var initial = _rasterInk;
                var selected = await ChooseColor(label, initial, c => picker.ColorHex = c.ToHex());
                if (document != _viewModel?.Document) return;
                picker.ColorHex = (selected ?? initial).ToHex();
                if (_rasterTool == RasterTool.None && IsVisible) SetRasterTool(tool);
            };
            _horizontalInk = picker;
            _rasterVerticalHeadings.Add(premium);
            _rasterVerticalHeadings.Add(dropper);
            panel.Children.Add(LiveryRow(premium, picker, dropper));
        }

        void AddInput(string label, double value, int min, int max, Action<double> changed, MenuFlyout? menu = null)
        {
            var entry = new NumericStepperControl { Minimum = min, Maximum = max, Step = 1, Width = 114,
                FormatString = "0", Text = value.ToString("0", System.Globalization.CultureInfo.CurrentCulture) };
            AutomationProperties.SetName(entry, label);
            ToolTip.SetTip(entry, label);
            entry.SetFieldAccessibility(label);
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1,
                SmallChange = 1, IsSnapToTickEnabled = true };
            AutomationProperties.SetName(slider, label);
            var syncing = false;
            slider.ValueChanged += (_, _) =>
            {
                if (!syncing) entry.Text = slider.Value.ToString("0", entry.Culture);
            };
            entry.PropertyChanged += (_, change) =>
            {
                if (change.Property != NumericStepperControl.TextProperty
                    || !double.TryParse(entry.Text, System.Globalization.NumberStyles.Integer, entry.Culture, out var next))
                    return;
                syncing = true;
                slider.Value = Math.Clamp(next, min, max);
                syncing = false;
                changed(slider.Value);
                CanvasViewport.RefreshPaintOverlay();
            };
            var caption = WorkshopSecondary(label);
            caption.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            if (menu != null)
            {
                menu.Items.Add(LiveryRow(caption, entry));
                return;
            }
            var row = new Grid { ColumnDefinitions = new("Auto,114"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 6,
                Margin = new Thickness(0, 0, 8, 4), Children = { caption, entry } };
            Grid.SetColumn(entry, 1);
            Grid.SetRow(slider, 1);
            Grid.SetColumnSpan(slider, 2);
            row.Children.Add(slider);
            _rasterVerticalHeadings.Add(slider);
            _rasterInputRows.Add(row);
            panel.Children.Add(row);
        }
    }

    private OpacityControl.Edit? BeginRasterOpacity()
    {
        if (_viewModel?.Document is not Document document) return null;
        var before = _rasterBrush.Opacity;
        return new(Set, cancel =>
        {
            if (cancel) Set(before);
            else if (_rasterBrush.Opacity is var after && after != before)
                document.History.Record(new LiveryEdit("Opacité de l’outil de peinture", () => Set(after), () => Set(before)));
        });

        void Set(double opacity)
        {
            _rasterBrush = _rasterBrush with { Opacity = opacity };
            _rasterOpacity?.SetValue(opacity);
            RefreshRasterOpacitySample();
        }
    }

    private void RefreshRasterOpacitySample()
    {
        if (_rasterOpacitySample == null) return;
        var ink = _rasterInk;
        _rasterOpacitySample.Background = new SolidColorBrush(Color.FromArgb(ink.A, ink.R, ink.G, ink.B));
        _rasterOpacitySample.Opacity = _rasterBrush.Opacity;
    }

    private void ArrangeRasterContext(bool vertical)
    {
        if (_rasterContext == null) return;
        _rasterContext.Orientation = vertical ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
        _rasterContext.Margin = vertical ? new Thickness(12, 8, 8, 12) : new Thickness(6, 2, 2, 0);
        if (vertical) _rasterContext.Bind(Panel.BackgroundProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelBackground"));
        else _rasterContext.ClearValue(Panel.BackgroundProperty);
        var children = _rasterContext.Children;
        if (_paintZone.Count > 0)
        {
            foreach (var control in _paintZone) children.Remove(control);
            var index = vertical ? children.IndexOf(_rasterStatus!) : 1;
            var tablet = children.OfType<CheckBox>().FirstOrDefault();
            if (vertical && tablet != null) index = children.IndexOf(tablet) - 1;
            foreach (var control in _paintZone) children.Insert(index++, control);
        }
        if (_rasterOpacity?.Parent is StackPanel opacity) opacity.Width = vertical ? 268 : 160;
        if (_horizontalInk != null) _horizontalInk.IsVisible = !vertical;
        foreach (var heading in _rasterVerticalHeadings) heading.IsVisible = vertical;
        foreach (var row in _rasterInputRows)
        {
            row.Width = vertical ? 268 : double.NaN;
            row.ColumnDefinitions[0].Width = vertical ? GridLength.Star : GridLength.Auto;
        }
        if (_rasterStatus != null) _rasterStatus.MaxWidth = vertical ? 268 : 450;
        if (_rasterLimitLabel != null) _rasterLimitLabel.MaxWidth = vertical ? 230 : double.PositiveInfinity;
    }

    private void RasterStatus(string text, bool resolveUv = false)
    {
        if (_rasterStatus == null) return;
        _rasterStatus.Text = text;
        _rasterStatus.IsVisible = text.Length != 0;
        if (_rasterUvHelp != null) _rasterUvHelp.IsVisible = resolveUv;
    }

    private void RefreshRasterScopeStatus()
    {
        if (RasterSelectionTool || _viewModel?.Document is not Document { Livery: { } project } document) return;
        if (_rasterScope == RasterPaintScope.Uv)
        {
            if (RasterUvPaintCoverage(document, project, RasterSize(project)) == null)
                ShowMissingRasterUvCoverage(document, project);
            else RasterStatus("");
        }
        else if (_rasterScope == RasterPaintScope.Selection && _pixelSelection is not { IsEmpty: false })
            RasterStatus("Créez une sélection de pixels avant de peindre dans ce mode.");
        else RasterStatus(_pixelSelection!=null?"La sélection active limite la peinture.":"");
    }

    private byte[]? RasterUvPaintCoverage(Document document, LiveryProject project, (int Width, int Height) size) =>
        GetUvCoverage(document, project, size) is { HasPixels: true } coverage ? coverage.Pixels
        : UvProfileCoverage(document, project).Islands is { IsEmpty: false } selection ? selection.Coverage
        : WireCoverage(document,project,size) is { HasPixels:true } wire ? wire.Pixels : null;

    private void ShowMissingRasterUvCoverage(Document document, LiveryProject project)
    {
        var detail = LiveryTextures.ArtworkGuide(document, project) == null ? "Guide UV absent ou désaligné."
            : _uvProfileError ?? (CurrentUvProfile(document, project) is { Entries.Length: > 0 }
                ? "Le profil UV ne contient aucune zone utilisable confirmée."
                : project.UvCoverage != null ? "Le masque enregistré est vide, introuvable ou ne correspond plus au guide."
                : "Le guide est chargé. Associez un masque vérifié ou confirmez une zone UV.");
        RasterStatus("Couverture UV indisponible. " + detail, resolveUv: true);
    }

    private string? _catalogUvError;
    private RasterUvCoverage? GetUvCoverage(Document document, LiveryProject project, (int Width, int Height) size)
    {
        var model = project.Model is { UvConfirmed: true } verified && _liveryMesh?.Sha256 == verified.Sha256 ? _liveryMesh : null;
        var source = model == null ? RasterUvCoverage.CoverageResource(document, project).Resource : null;
        // A linked mesh can supply UV coverage to 2D tools without creating a preview or a renderer.
        var readForUv = !Studio3dEnabled && project.Model is { UvConfirmed: true };
        var modelKey = model?.Sha256 ?? (readForUv ? project.Model!.Sha256 : null);
#if ODL_STUDIO_PRODUCT
        var car=_studio007?.Car;
        var catalog=car is {Personal:null} && _studio007?.Doc==document && project.Vehicle==car.Key &&
            project.Model is {UvConfirmed:true,UvSet:0} verifiedModel && verifiedModel.Sha256==car.Sha &&
            project.GuideHash==car.Guide.ContentKey;
        if(catalog)modelKey=car!.Sha+"/"+car.Material;
#endif
        if (_uvPaintCache is { } cached && cached.Document == document.OdlId && cached.Guide == project.GuideHash
            && ReferenceEquals(cached.Source, source) && cached.Model == modelKey && (cached.Width, cached.Height) == size)
            return cached.Result;
#if ODL_STUDIO_PRODUCT
        if(catalog)
        {
            try
            {
                var scene=StudioModel.Read(Path.Combine(Studio007Start.Pack,car!.Mesh));
                var materials=Enumerable.Range(0,scene.Materials.Count).Where(i=>scene.Materials[i].Name==car.Material).ToArray();
                if(materials.Length==1 && scene.UvSets.Contains(0) && string.Equals(scene.FileSha256,car.Sha,StringComparison.OrdinalIgnoreCase))
                    model=scene.CatalogMesh(materials[0],car.Tile) with {Sha256=car.Sha};
            }
            catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException
                or FormatException or ArgumentException or System.Text.Json.JsonException)
            { _catalogUvError=error.Message; }
        }
        else
#endif
        if (readForUv)
        {
            try { model = ReadWorkshopMesh(project, document.PortableModel, document.FilePath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or FormatException or System.Text.Json.JsonException) { }
        }
        var result = RasterUvCoverage.Load(document, project, model, size.Width, size.Height);
        _uvPaintCache = (document.OdlId, project.GuideHash, source, modelKey, size.Width, size.Height, result);
        return result;
    }

    private void SetRasterLayerSelection(Document? document, ILayer? selected)
    {
        if (selected != null)
            _rasterTarget = document?.Livery?.IsRasterLayer(selected.Id) == true ? selected : null;
    }

    private void SelectRasterLayer(ILayer layer)
    {
        if (_objectBrowser == null) return;
        var row = _objectBrowser.Rows.OfType<ObjectBrowserLayerRowViewModel>().FirstOrDefault(row => row.Layer == layer);
        if (row != null) ObjectBrowserView.RestoreSelection([row]);
        _rasterTarget = layer;
    }

    private static Layer NewRasterLayer(Document document)
    {
        var count = 1;
        while (document.Layers.Any(layer => layer.Name == $"Peinture {count}")) count++;
        return new($"Peinture {count}", "#DD805C");
    }

    private static LiveryProject WithRasterSettings(LiveryProject project, LiveryLayerSettings settings) =>
        project with { LayerSettings = [.. (project.LayerSettings ?? []).Where(entry => entry.Layer != settings.Layer), settings] };

    private void AddRasterLayer(StudioPaintChannel? channel = null)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview) return;
        var layer = NewRasterLayer(document);
#if ODL_STUDIO_3D
        if (channel is { } material) layer.Name = "PBR · " + StudioMaterialBaking.Name(material);
#endif
        var size = RasterSize(project);
        var settings = new LiveryLayerSettings(layer.Id, Raster: new(size.Width, size.Height), StudioChannel: channel);
        var updated = WithRasterSettings(project, settings);
        document.History.Push(new LiveryEdit("Créer un calque de peinture", () =>
        {
            using var rows = _objectBrowser?.DeferRefresh();
            using var batch = document.DeferStateChanges();
            document.AddLayer(layer);
            document.Livery = updated;
        }, () =>
        {
            using var rows = _objectBrowser?.DeferRefresh();
            using var batch = document.DeferStateChanges();
            document.Livery = project;
            document.RemoveLayer(layer);
        }));
        SelectRasterLayer(layer);
    }

    private void CopyPixelArea(bool paste)
    {
        if(_viewModel?.Document is not Document {Livery:{} p} doc || _pixelSelection is not {} selection ||
           (selection.Width,selection.Height)!=RasterSize(p)||!ActiveUvIslandsMatch(doc,p)||selection.IsEmpty)
        {RasterStatus("Une sélection sur l’atlas actif est nécessaire.");return;}
        var (w,h)=RasterSize(p);
        var cover=ProtectRasterScope(doc,p,(w,h),selection.Coverage);
        var scene=CapturePaintScene(doc,p,null,null,true);
        var tiles=new Dictionary<PaintTile,ImagePixels>();
        for(int y=0;y<h;y+=PaintTile.Size)
        for(int x=0;x<w;x+=PaintTile.Size)
        {
            int tw=Math.Min(w-x,PaintTile.Size),th=Math.Min(h-y,PaintTile.Size);
            int row=0;
            while(row<th&&cover.AsSpan((y+row)*w+x,tw).IndexOfAnyExcept((byte)0)<0)row++;
            if(row==th)continue;
            var rgba=scene.ReadTextureBytes(w,h,new PixelRect(x,y,tw,th));
            bool visible=false;
            for(int j=0;j<th;j++)
            for(int i=0;i<tw;i++)
            {
                int a=(j*tw+i)*4+3;
                rgba[a]=(byte)((rgba[a]*cover[(y+j)*w+x+i]+127)/255);
                visible|=rgba[a]!=0;
            }
            if(visible)tiles[new(x,y)]=ImagePixels.CompressRgba(tw,th,rgba);
        }
        if(tiles.Count==0){RasterStatus("Aucun pixel visible à copier.");return;}
        _pixelClipboard=(w,h,CurrentIslandAtlas(doc,p),tiles);
        if(paste)PastePixelArea();else RasterStatus("Zone copiée dans l’atelier.");
    }

    private void PastePixelArea()
    {
        if(_pixelClipboard is not {} data||_viewModel?.Document is not Document {Livery:{} p} doc||
            (data.Width,data.Height)!=RasterSize(p)||IsFinalArtworkPreview||data.Atlas!=CurrentIslandAtlas(doc,p)
            ||_pixelSelection is {IsEmpty:true}||!ActiveUvIslandsMatch(doc,p))
        {RasterStatus("Aucune zone compatible à coller.");return;}
        var layer=NewRasterLayer(doc);
        foreach(var (tile,pixels) in data.Tiles)
        {
            var paste=pixels;
            if(_pixelSelection is {} selected)
            {
                if((selected.Width,selected.Height)!=(data.Width,data.Height))return;
                var rgba=pixels.CopyRgba();
                bool nonempty=false;
                for(int y=0;y<pixels.Height;y++)
                for(int x=0;x<pixels.Width;x++)
                {
                    int i=(y*pixels.Width+x)*4+3;
                    rgba[i]=Math.Min(rgba[i],selected.Coverage[(tile.Y+y)*data.Width+tile.X+x]);
                    nonempty|=rgba[i]>0;
                }
                if(!nonempty)continue;
                paste=ImagePixels.CompressRgba(pixels.Width,pixels.Height,rgba);
            }
            layer.AddShape(RasterPaintLayers.MakeTile(doc,data.Width,data.Height,tile,paste,null));
        }
        if(layer.Shapes.Count==0){RasterStatus("Les zones ne se recouvrent pas.");return;}
        EditRasterLayerPresence(doc,p,layer,doc.Layers.Count,
            WithRasterSettings(p,new(layer.Id,Raster:new(data.Width,data.Height))),true);
        SelectRasterLayer(layer);
    }

    private void DuplicateRasterLayer(Document document, LiveryProject project, ILayer source)
    {
        var layer = new Layer(source.Name + " copie", source.Color) { IsVisible = source.IsVisible, IsLocked = false,
            ExportVisibility = source.ExportVisibility, BrowserFolder = source.BrowserFolder };
        foreach (var shape in source.Shapes) layer.AddShape(shape.Clone());
        EditRasterLayerPresence(document, project, layer, document.Layers.IndexOf(source) + 1,
            project.CopyLayerSettings(source, layer), create: true);
        SelectRasterLayer(layer);
    }

    private void DeleteRasterLayer(Document document, LiveryProject project, ILayer layer)
    {
        var index = document.Layers.IndexOf(layer);
        if (index < 0) return;
        var kept = (project.LayerSettings ?? []).Where(entry => entry.Layer != layer.Id).ToArray();
        EditRasterLayerPresence(document, project, layer, index,
            project with { LayerSettings = kept.Length == 0 ? null : kept }, create: false);
        if (_rasterTarget == layer) _rasterTarget = null;
    }

    private void EditRasterLayerPresence(Document document, LiveryProject project, ILayer layer, int index,
        LiveryProject updated, bool create)
    {
        document.History.Push(new LiveryEdit(create ? "Dupliquer un calque de peinture" : "Supprimer un calque de peinture",
            () => Apply(create, updated), () => Apply(!create, project)));

        void Apply(bool present, LiveryProject metadata)
        {
            using var rows = _objectBrowser?.DeferRefresh();
            using var batch = document.DeferStateChanges();
            if (present)
            {
                document.AddLayer(layer);
                document.MoveLayer(layer, Math.Min(index, document.Layers.Count - 1));
            }
            document.Livery = metadata;
            if (!present) document.RemoveLayer(layer);
        }
    }

    private void ApplyRasterLayerMask(Document document, ILayer layer, bool remove, string mode = "selection")
    {
        if (layer.IsLocked || document.Livery?.Settings(layer).Raster is not { } raster || IsFinalArtworkPreview) return;
        var prior = RasterPaintLayers.Mask(layer);
        ImageShape? mask = null;
        if (!remove)
        {
            byte[] coverage;
            if (mode == "white" || mode == "black")
            {
                coverage = new byte[checked(raster.Width * raster.Height)];
                if (mode == "white") Array.Fill(coverage, (byte)255);
            }
            else if (mode is "add" or "subtract" or "intersect")
            {
                if (prior?.AvailablePixels is not {} oldMask || _pixelSelection is not {} selection ||
                    (oldMask.Width, oldMask.Height) != (raster.Width, raster.Height) ||
                    (selection.Width, selection.Height) != (raster.Width, raster.Height))
                {
                    CreationHint("Un masque et une sélection de même taille sont nécessaires.");
                    return;
                }
                var existing = oldMask.CopyRgba();
                coverage = new byte[checked(raster.Width * raster.Height)];
                for (int i = 0; i < coverage.Length; i++)
                {
                    int a = existing[i * 4 + 3], b = selection.Coverage[i];
                    coverage[i] = (byte)(mode switch {
                        "add" => a + b - (a * b + 127) / 255,
                        "subtract" => (a * (255 - b) + 127) / 255,
                        _ => (a * b + 127) / 255
                    });
                }
            }
            else if (mode == "alpha")
            {
                coverage = new byte[checked(raster.Width * raster.Height)];
                foreach (var (position, tile) in RasterPaintLayers.Read(document, layer.Shapes, raster.Width, raster.Height))
                {
                    if (!tile.IsVisible || tile.AvailablePixels is not {} tileImage) continue;
                    var rgba = tileImage.CopyRgba();
                    for (int y = 0; y < tileImage.Height; y++)
                        for (int x = 0; x < tileImage.Width; x++)
                            coverage[(position.Y + y) * raster.Width + position.X + x] = rgba[(y * tileImage.Width + x) * 4 + 3];
                }
            }
            else if (mode == "uv")
            {
#if ODL_STUDIO_PRODUCT
                if (_studio007 is not { Car.Islands: {} islands } studio || studio.Doc != document
                    || studio.Settings.Selection is not { Length: > 0 })
                {
                    CreationHint("Sélectionnez d’abord un ou plusieurs îlots UV dans le Studio.");
                    return;
                }
                coverage = islands.Mask(studio.Settings with { Clip=true }) ?? [];
                if (coverage.Length != checked(raster.Width * raster.Height))
                    throw new InvalidDataException("Le masque UV ne correspond pas au calque.");
#else
                CreationHint("La sélection d’îlots UV est disponible dans le Studio.");
                return;
#endif
            }
            else if (mode == "invert")
            {
                if (prior == null) { CreationHint("Créez d’abord un masque."); return; }
                var existing = prior.AvailablePixels ?? throw new InvalidDataException("Données du masque indisponibles.");
                if ((existing.Width, existing.Height) != (raster.Width, raster.Height))
                    throw new InvalidDataException("Dimensions du masque incorrectes.");
                var data = existing.CopyRgba();
                coverage = new byte[checked(raster.Width * raster.Height)];
                for (int i = 0; i < coverage.Length; i++) coverage[i] = (byte)(255 - data[4 * i + 3]);
            }
            else
            {
                if (_pixelSelection is not { } selection || (selection.Width, selection.Height) != (raster.Width, raster.Height))
                {
                    CreationHint("Créez une sélection de pixels pour définir le masque du calque.");
                    return;
                }
                coverage = selection.Coverage;
            }
            var page = document.PageBounds;
            var image = ImagePixels.CompressRgba(raster.Width, raster.Height, MaskRgba(coverage));
            mask = new ImageShape(image, new(page.CenterX, page.CenterY), prior?.Id, RasterPaintLayers.MaskName)
                { IsVisible = false, IsLocked = true };
            mask.SetSourceMetadata(RasterPaintLayers.MaskName, null);
            mask.Resize(page.Width, page.Height);
        }
        if (mask == null && prior == null) return;
        var beforeProject=document.Livery!;
        var beforeSettings=beforeProject.Settings(layer);
        var afterProject=beforeProject;
        if(beforeSettings.Composition is {} effect)
        {
            var next=beforeSettings with {Composition=effect with {Mask=mask?.Id,Disabled=false,
                Anchor=mask==null?null:effect.Anchor,AnchorFrame=mask==null?null:effect.AnchorFrame},MaskDisabled=false};
            afterProject=beforeProject with {LayerSettings=(beforeProject.LayerSettings??[]).Where(s=>s.Layer!=layer.Id).Append(next).ToArray()};
        }
        document.History.Push(new LiveryEdit(remove ? "Retirer le masque de pixels" : "Masquer la peinture par la sélection",
            () => Apply(prior, mask), () => Apply(mask, prior)));
        RedrawShapes();
        void Apply(ImageShape? before, ImageShape? after)
        {
            using var rows = _objectBrowser?.DeferRefresh();
            using var batch = document.DeferStateChanges();
            if (before != null) layer.Shapes.Remove(before);
            if (after != null) layer.Shapes.Add(after);
            if(afterProject!=beforeProject) document.Livery=ReferenceEquals(after,mask)?afterProject:beforeProject;
        }
    }

    private static byte[] MaskRgba(byte[] coverage)
    {
        var rgba = new byte[checked(coverage.Length * 4)];
        for (var i = 0; i < coverage.Length; i++) rgba[i * 4 + 3] = coverage[i];
        return rgba;
    }

    private async Task ImportRasterUvCoverage()
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview) return;
        var file = (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Associer un masque de couverture UV vérifié",
            FileTypeFilter = [new FilePickerFileType("Masque PNG aligné") { Patterns = ["*.png"] }]
        })).SingleOrDefault()?.TryGetLocalPath();
        if (file == null || document.Livery != project) return;
        try
        {
            var pixels = await Task.Run(() =>
            {
                var mask = PaintMask.FromPng(file, project);
                if (!BasePaint.IsLimited(mask)) throw new InvalidDataException("Le masque doit distinguer l’intérieur et l’extérieur des UV.");
                return ImagePixels.CompressRgba(project.Width, project.Height, MaskRgba(mask.Coverage));
            });
            if (document.Livery != project) return;
            AssociateRasterUvCoverage(document, project, pixels);
            RasterStatus("Couverture UV associée au guide.");
            CreationHint("Couverture UV associée au guide.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { CreationHint(error.Message); }
    }

    private void AssociateRasterUvCoverage(Document document, LiveryProject project, ImagePixels pixels)
    {
            if (document.Livery != project) throw new InvalidOperationException("La livrée a changé pendant la vérification du masque.");
            var previous = document.Layers.FirstOrDefault(layer => layer.Id == project.UvCoverage?.Layer);
            var layer = new Layer("Couverture UV vérifiée", id: previous?.Id) { IsLocked = true, IsVisible = false };
            var page = document.PageBounds;
            var image = new ImageShape(pixels, new(page.CenterX, page.CenterY), name: layer.Name) { IsLocked = true };
            image.Resize(page.Width, page.Height);
            layer.AddShape(image);
            var next = project with { UvCoverage = new(layer.Id, project.GuideHash, pixels.ContentKey) };
            next.Validate();
            document.History.Push(new LiveryEdit("Associer la couverture UV", () => Apply(previous, layer, next), () => Apply(layer, previous, project)));
            void Apply(ILayer? before, ILayer? after, LiveryProject metadata)
            {
                using var rows = _objectBrowser?.DeferRefresh();
                using var batch = document.DeferStateChanges();
                if (before != null && document.Layers.Contains(before)) document.RemoveLayer(before);
                if (after != null) document.AddLayer(after);
                _uvPaintCache = null;
                document.Livery = metadata;
            }
    }
}
