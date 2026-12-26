/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 * 
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 * 
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.VisualTree;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Viewport;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow : Window
{
    public MainWindowCommands UiCommands { get; }
    private Canvas DrawingCanvas => CanvasViewport.DrawingCanvas;
    private MainWindowViewModel? _viewModel;
    private List<IShape> _selectedShapes = new();
    private readonly List<IGroupShape> _groupEditPath = new();
    private readonly ISelectionService _selectionService = new SelectionService();
    private readonly IThemeService? _themeService;
    private readonly UserFontLibraryService? _userFontLibrary;
    private ObjectBrowserViewModel? _objectBrowser;
    private ShapePropertiesViewModel? _shapeProperties;
    private bool _allowWindowClose;
    private bool _closeConfirmationActive;
    private bool _isSynchronizingObjectBrowserSelection;
    private bool _isApplyingObjectBrowserSelection;
    private bool _isCtrlPressed = false;
    private bool _isSelecting = false;
    private Avalonia.Point _selectionStart;
    private Avalonia.Point _selectionStartScreen;
    private Rectangle? _selectionRect;
    private readonly SelectionRectanglePreview _selectionPreview = new();
    private bool _isSelectionAdditive;
    private IPointer? _selectionPointer;

    private readonly GroupDragController _groupDrag = new();
    private readonly ObjectArrangementService _objectArrangementService = new();
    private readonly WorkspaceCenteringService _workspaceCenteringService = new();
    private readonly ShapeSnapService _shapeSnapService = new();
    private readonly UserEditingPreferences _editingPreferences = new();
    private readonly SmartGuideService _smartGuideService = new();
    private readonly GroupingService _groupingService = new();
    private bool _isSnapEnabled = true;
    private bool _areSmartGuidesEnabled = true;
    private readonly GraphicsWorkspaceBounds _graphicsWorkspace = new();
    private IPointer? _dragPointer;
    private ShapeBounds[] _snapTargetBounds = Array.Empty<ShapeBounds>();
    private ShapeBounds[] _smartGuideTargetBounds = Array.Empty<ShapeBounds>();
    private SnapAnchor[] _snapTargetAnchors = Array.Empty<SnapAnchor>();
    private ITransformationDragInteraction? _resizeInteraction;
    private GroupResizeInteraction? _groupResizeInteraction;
    private readonly GroupTransformationState _groupTransformationState = new();
    private GroupRotationInteraction? _groupRotationInteraction;
    private GroupPivotDragInteraction? _groupPivotDragInteraction;
    private IPointer? _resizePointer;
    private OpenDarkLivery.Candidate.Core.Point? _lastTransformationPointerWorld;
    private bool _activeTransformationChanged;
    private PathCreationInteraction? _pathCreation;
    private IPointer? _pathCreationPointer;
    private PathNodeEditingInteraction? _pathNodeEditing;
    private PathSegmentEditingInteraction? _pathSegmentEditing;
    private (Guid SegmentId, BezierControlKind Kind)? _hoveredBezierControl;
    private IPointer? _bezierControlPointer;
    private bool _bezierControlDragChanged;
    private IPointer? _pathNodePointer;
    private Guid? _hoveredPathNodeId;
    private bool _pathNodeDragChanged;
    private bool _pathClosureTargetActive;
    private PathExtensionInteraction? _pathExtension;
    private Guid? _pathContextNodeId;
    private Point? _pathContextSegmentPoint;
    private Point? _pathInsertionPreviewPoint;
    private readonly TextToolInteraction _textTool = new();
    private TextBox? _inlineTextEditor;
    private ITextShape? _inlineEditedText;
    private VectorTextControl? _inlineTextVisual;
    private Avalonia.Controls.Shapes.Polyline? _inlineTextEditingOverlay;
    private bool _endingInlineTextEditing;
    private int _cornerRadiusFeedbackGeneration;
    private readonly WheelInputNormalizer _pathWheelInput = new();
    private readonly WheelInputNormalizer _resizeWheelInput = new();
    private IReadOnlyList<IShapeStateSnapshot>? _interactionHistoryBefore;
    private IShape[]? _interactionHistorySelection;
    private string? _interactionHistoryName;
    private IShapeStateSnapshot? _inlineTextHistoryBefore;
    private readonly ActiveLayerIndicatorState _activeLayerIndicator = new();

    public MainWindow() : this(new WorkshopGroup()) { }

    private MainWindow(WorkshopGroup group)
    {
        _workshops = group;
        UiCommands = new MainWindowCommands(
            CreateShape,
            DeleteSelected,
            DuplicateSelected,
            CenterSelectedShape,
            SelectAll,
            ClearSelectionFromUi,
            ZoomIn,
            ZoomOut,
            ResetSelectedShape,
            ArrangeSelectedShapes,
            CanArrangeSelectedShapes,
            GroupSelected,
            CanGroupSelected,
            UngroupSelected,
            CanUngroupSelected,
            ApplyMirror, BeginSymmetry, ApplySymmetry, CancelSymmetry);
        InitializeComponent();
        WorkshopTiming.Startup?.Mark("controls");
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        App.LanguageChanged += OnHistoryLanguageChanged;
        App.LanguageChanged += RefreshThemeLabels;
        InitializeFileCommands();
        InitializeCrashReports();
        InitializeFileDrop();
        InitializeBooleans();
        InitializePathDivision();
        InitializePathSplitCommands();
        InitializeContourTools();
        InitializeSmartCut();
        InitializeSymmetry();
        InitializeAxes();

        CanvasViewport.ZoomChanged += OnViewportZoomChanged;
        UpdateZoomText();

        _themeService = (Avalonia.Application.Current as App)?.ThemeService;
        _userFontLibrary = (Avalonia.Application.Current as App)?.UserFontLibrary;
        if (_userFontLibrary != null) _userFontLibrary.Changed += OnUserFontLibraryChanged;
        if (_themeService != null)
        {
            _themeService.ThemeChanged += OnThemeChanged;
            UpdateThemeMenuChecks(_themeService.CurrentMode);
        }

        _viewModel = DataContext as MainWindowViewModel;
        InitializeImportExportCommands();
        InitializeDocumentBackground();

        if (_viewModel != null)
        {
            _viewModel.GraphicsWorkspace = _graphicsWorkspace;
            CanvasViewport.SetDocumentSize(
                _viewModel.Document.WidthMm,
                _viewModel.Document.HeightMm, _viewModel.Document.PageBounds.MinX, _viewModel.Document.PageBounds.MinY);
            CanvasViewport.SetGraphicsWorkspace(_graphicsWorkspace);
            CanvasViewport.SetGuides(_viewModel.Document.Guides, _viewModel.Document.History);
        }

        if (_viewModel != null && CreationToolPalette != null)
        {
            CreationToolPalette.RecentShapesItemsSource = _viewModel.RecentShapes;
            _objectBrowser = new ObjectBrowserViewModel(_viewModel.Document, _selectionService) {ThumbnailFactory=LayerThumbnail};
            if (ObjectBrowserView != null)
                ObjectBrowserView.DataContext = _objectBrowser;
            _shapeProperties = new ShapePropertiesViewModel(
                _selectionService,
                OnShapePropertyChanged,
                _userFontLibrary,
                isEffectivelyLocked: IsEffectivelyLocked,
                recordHistory: (name, before, after) => RecordShapeHistory(name, before, after),
                canEditPaint: shape => _viewModel != null && ColorEditing.CanEdit(_viewModel.Document, shape), canEditOperation: CanEditShape, beginUpdate: BeginPropertyUpdate,
                groupTransformationState: _groupTransformationState, validateEdit: ValidateDynamicArraySourceEdit);
            ConfigureTransformLinkProperties();
            if (ShapePropertiesView != null)
                ShapePropertiesView.DataContext = _shapeProperties;
            ConfigureLockProperties();
        }

        _selectionService.SelectionChanged += OnSelectionServiceChanged;
        CanvasViewport.PathLengthText=(path,culture)=>_shapeProperties is { } properties?properties.ReadPathLength(path,culture):
            PathRoundedGeometry.Length(path,AffineGeometry.EffectiveTransform(path)).ToString("F3",culture)+" mm";
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
        if (_viewModel != null)
            _viewModel.Document.StateChanged += OnDocumentStateChanged;

        WorkspaceStatusBar.CoordinatesText = FormatWorldCoordinates(default);
        UpdateShapeCount();
        UpdateSelectionUI();
        UpdateRecentShapes();
        UpdateWindowTitle();
        UpdateHistoryUi();
        UpdateActiveLayerIndicator();

        CanvasViewport.InteractionSurface.PointerPressed += OnPointerPressed;
        CanvasViewport.InteractionSurface.AddHandler(PointerPressedEvent,(_,e)=>
        {
            if(_inlineTextEditor!=null && !CanvasViewport.IsPanning &&
                e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)SelectInlineAtPointer(e);
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        CanvasViewport.InteractionSurface.PointerReleased += OnPointerReleased;
        CanvasViewport.InteractionSurface.PointerMoved += OnPointerMovedHandler;
        CanvasViewport.InteractionSurface.PointerExited += OnMouseLeave;
        CanvasViewport.InteractionSurface.PointerEntered += OnPointerEntered;
        CanvasViewport.InteractionSurface.PointerCaptureLost += OnPointerCaptureLost;
        CanvasViewport.InteractionSurface.PointerWheelChanged += OnPathNodePointerWheelChanged;
        CanvasViewport.InteractionSurface.PointerWheelChanged += OnProportionalResizePointerWheelChanged;
        CanvasViewport.TogglePathClosedRequested = ToggleEditedPathClosed;
        CanvasViewport.ContinuePathRequested = BeginPathExtensionFromContext;
        CanvasViewport.RoundPathCornersRequested = ShowPathCornerRadiusDialog;
        CanvasViewport.SetPathNodeTypeRequested = SetSelectedPathNodeType;
        CanvasViewport.ConvertPathSegmentToBezierRequested = ConvertSelectedPathSegmentToBezier;
        CanvasViewport.ConvertPathSegmentToLineRequested = ConvertSelectedPathSegmentToLine;
        CanvasViewport.InsertPathNodeRequested = InsertNodeOnSelectedPathSegment;
        CanvasViewport.ConvertSelectionToPathRequested = async () => await ConvertSelectionToPathAsync();
        CanvasViewport.CheckPathTopologyRequested = CheckSelectedPathTopology;
        CanvasViewport.EnterGroupRequested = EnterSelectedGroup;
        CanvasViewport.ExitGroupRequested = ExitGroup;
        _creationCatalog = CreatePersonalLibraryCatalog();
        WorkshopTiming.Startup?.Mark("libraryCatalog");
        InitializeShell();
        WorkshopTiming.Startup?.Mark("shell");
        InitializeCreations();
        InitializePersonalLibrary();
        WorkshopTiming.Startup?.Mark("library");
        InitializeDynamicArray();
        InitializeOperationPalettes();
        InitializeVectorization();
        InitializeImageTools();
        InitializeAgent();
        InitializeCanvasNavigation();
        WorkshopTiming.Startup?.Mark("tools");
        InitializeWorkshopTabs();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        RemoveWorkshopTab();
        _snapAnchorTargets=null;
        ClearTranslationVisuals();
        ClearDenseDragVisuals();
        ClearResizePreview();
        ClearDragGuideReferences();
        DisposeBooleanEligibility();
        CanvasViewport.PathLengthText=null;
        if (_pathNodeEditing?.Path is { } path) PathInteractionTargetResolver.Release(path);
        CanvasViewport.ClearImportFeedback();
        _localCommandBridge?.Dispose();
        CancelBooleanPreview();
        CancelContourTool();
        CancelSmartCut();
        EndInlineTextEditing();
        Opened -= OnWindowOpened;
        CanvasViewport.ZoomChanged -= OnViewportZoomChanged;
        _selectionService.SelectionChanged -= OnSelectionServiceChanged;
        if (_themeService != null)
            _themeService.ThemeChanged -= OnThemeChanged;
        if (_userFontLibrary != null)
            _userFontLibrary.Changed -= OnUserFontLibraryChanged;
        _objectBrowser?.Dispose();
        _cloneVisuals.Clear();
        _shapeProperties?.Dispose();
        if (_viewModel != null)
        {
            _viewModel.Document.StateChanged -= OnDocumentStateChanged;
            LinkedCloneShape.ReleaseProjections(_viewModel.Document.Layers.SelectMany(layer => layer.Shapes));
        }
        RetireProjectRecovery();
        Closing -= OnWindowClosing;
        App.LanguageChanged -= OnHistoryLanguageChanged;
        App.LanguageChanged -= RefreshThemeLabels;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_workshopShown) return;
        _workshopShown = true;
        // Candidate isolation: do not occupy ODG's existing Stream Deck endpoint.
        if (!_skipWorkshopHome) ShowWorkshopHome();
        WorkshopTiming.Startup?.Mark("home");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && IsEnabled) WorkshopTiming.Startup?.Complete();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void ZoomIn() => CanvasViewport.ZoomIn();

    private void ZoomOut() => CanvasViewport.ZoomOut();

    private void OnViewportZoomChanged(object? sender, EventArgs e)
    {
        RefreshDenseDragViewportTransform();
        _resizePreview?.RefreshViewport();
        RefreshResizePreviewOverlay();
        UpdateZoomText();
        UpdateScreenSpaceVisualMetrics();
        RefreshPathInteractionVisuals();
        DrawTextPathHandle();
        if (_compositionPreview is {} cached && cached.Doc == _viewModel?.Document &&
            Math.Min(CanvasPixelDemand(cached.Doc.PageBounds),cached.Project is {} p ? Math.Max(p.Width,p.Height) : int.MaxValue) > _previewLongEdge)
        {
            if (_refinementScene is {} scene && cached.Project is {} project &&
                cached.Revision==cached.Doc.VisualRevision && cached.Project==cached.Doc.Livery)
            {
                _previewLongEdge=Math.Min(CanvasPixelDemand(cached.Doc.PageBounds),Math.Max(project.Width,project.Height));
                var scale=(double)_previewLongEdge/Math.Max(project.Width,project.Height);
                RefineComposition(cached.Doc,scene,cached.Visual,Math.Max(1,(int)Math.Round(project.Width*scale)),
                    Math.Max(1,(int)Math.Round(project.Height*scale)));
            }
            else { _compositionPreview=null; RedrawShapes(); }
        }
        else if (_booleanResult != null || _contourActive || _symmetryActive) RedrawShapes();
    }

    private void UpdateScreenSpaceVisualMetrics()
    {
        UpdatePreviewVisuals();
        if (_inlineTextEditingOverlay != null)
            _inlineTextEditingOverlay.StrokeThickness = EditingInteractionMetrics.ToWorldUnits(
                TextEditingOverlayLayout.StrokeThicknessScreenPx,
                CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        if (_selectionRect != null)
        {
            _selectionRect.StrokeThickness = EditingInteractionMetrics.ToWorldUnits(
                EditingInteractionMetrics.SelectionRectangleStrokeScreenPx,
                CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        }
    }

    private void UpdateZoomText()
    {
        _zoomPalette?.Refresh();
        if (WorkspaceStatusBar != null) WorkspaceStatusBar.ZoomText = $"{CanvasViewport.ViewportState.ZoomPercentage} %";
    }

    private void OnThemeSystemClick(object? sender, RoutedEventArgs e) =>
        _themeService?.SetMode(ThemeMode.System);

    private void OnThemeLightClick(object? sender, RoutedEventArgs e) =>
        _themeService?.SetMode(ThemeMode.Light);

    private void OnThemeSportClick(object? sender, RoutedEventArgs e) =>
        _themeService?.SetMode(ThemeMode.Sport);

    private void OnShowGuidesClick(object? sender, RoutedEventArgs e) =>
        CanvasViewport.AreGuidesVisible = ShowGuidesMenuItem.IsChecked;

    private void OnContextualInformationClick(object? sender, RoutedEventArgs e)
    {
        _editingPreferences.ShowContextualInformation = ContextualInformationMenuItem.IsChecked;
        CanvasViewport.ShowsContextualInformation = _editingPreferences.ShowContextualInformation;
    }

    private void OnResetGroupRotationPivotClick(object? sender, RoutedEventArgs e)
    {
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Count == 1 && selected[0] is GroupShape { AffinePivot: not null } group && CanEditSelection(ShapeEditingLocks.Pivot))
        {
            var before = ShapeStateCapture.Capture(group); group.AffinePivot = null;
            RecordShapeHistory("Réinitialiser le pivot", new[] { before }, new[] { ShapeStateCapture.Capture(group) }, coalesce: false);
            _viewModel?.Document.NotifyModified();
        }
        _groupTransformationState.ResetPivot(EffectiveTransformShapes(selected));
        RedrawShapes();
    }

    private void OnLockAllGuidesClick(object? sender, RoutedEventArgs e)
    {
        if (IsFinalArtworkPreview || _viewModel == null) return;
        var guides = _viewModel.Document.Guides.Where(g => !g.IsLocked).ToArray();
        if (guides.Length != 0) _viewModel.Document.History.Push(new UndoableAction("Verrouiller les guides",
            () => Array.ForEach(guides, g => g.IsLocked = false), () => Array.ForEach(guides, g => g.IsLocked = true)));
        CanvasViewport.RefreshViewportDecorations();
    }

    private void OnDeleteAllGuidesClick(object? sender, RoutedEventArgs e)
    {
        if (IsFinalArtworkPreview || _viewModel == null) return;
        _ = RemoveAxes(_viewModel.Document, _viewModel.Document.Guides.Where(g => !g.IsLocked).ToArray(), false);
    }

    private void OnSnapEnabledClick(object? sender, RoutedEventArgs e)
    {
        _isSnapEnabled = SnapEnabledMenuItem.IsChecked;
        if (!_isSnapEnabled) CanvasViewport.SetSnapFeedback(null);
    }

    private void OnSmartGuidesEnabledClick(object? sender, RoutedEventArgs e)
    {
        _areSmartGuidesEnabled = SmartGuidesEnabledMenuItem.IsChecked;
        if (!_areSmartGuidesEnabled) CanvasViewport.SetSmartGuideFeedback(null);
    }

    private void OnQuickThemeClick(object? sender, RoutedEventArgs e) =>
        _themeService?.ToggleLightSport();

    private void OnThemeChanged(ThemeMode mode) => UpdateThemeMenuChecks(mode);

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        // Refresh custom drawing after the concrete variant has reached the viewport.
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => { CanvasViewport.RefreshViewportDecorations(); RedrawShapes(); },
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateThemeMenuChecks(ThemeMode mode)
    {
        if (ThemeSystemMenuItem != null)
            ThemeSystemMenuItem.IsChecked = mode == ThemeMode.System;
        if (ThemeLightMenuItem != null)
            ThemeLightMenuItem.IsChecked = mode == ThemeMode.Light;
        if (ThemeSportMenuItem != null)
            ThemeSportMenuItem.IsChecked = mode == ThemeMode.Sport;
        if (QuickThemeSystemMenuItem != null)
            QuickThemeSystemMenuItem.IsChecked = mode == ThemeMode.System;
        if (QuickThemeLightMenuItem != null)
            QuickThemeLightMenuItem.IsChecked = mode == ThemeMode.Light;
        if (QuickThemeSportMenuItem != null)
            QuickThemeSportMenuItem.IsChecked = mode == ThemeMode.Sport;
        if (QuickThemeButton != null)
            ToolTip.SetTip(QuickThemeButton, $"{WindowUx.Text("Theme.Title")} · {WindowUx.Text($"Theme.{mode}")}");
    }

    private void RefreshThemeLabels()
    {
        if (_themeService != null) UpdateThemeMenuChecks(_themeService.CurrentMode);
    }

    private void OnShapePropertyChanged(IShape shape)
    {
        if (_propertyUpdateDepth > 0)
        {
            _propertyUpdatedShapes.Add(shape);
            return;
        }
        _viewModel?.Document.NotifyModified();
        _objectBrowser?.RefreshShape(shape);
        UpdateSelectionUI();
        RedrawShapes();
        // Le rendu vient de résoudre la police réellement disponible. Rafraîchir
        // ensuite expose immédiatement l'état de fallback sans modifier le nom canonique.
        _shapeProperties?.Refresh();
    }

    private void RecordShapeHistory(string name, IReadOnlyList<IShapeStateSnapshot> before, IReadOnlyList<IShapeStateSnapshot> after, bool coalesce = true)
    {
        if (_viewModel == null || ShapeStateCapture.Equivalent(before, after)) return;
        if (name is nameof(ShapePropertiesViewModel.InclinationX) or nameof(ShapePropertiesViewModel.InclinationY)) coalesce = false;
        if (name == nameof(ShapePropertiesViewModel.ResetShape)) coalesce = false;
        if (name is "Opacité de l’objet" or "Opacité de l’ombre") coalesce = false;
        if (name == nameof(ShapePropertiesViewModel.RotationDegrees) && before.Any(snapshot => snapshot.Shape is IGroupShape)) coalesce = false;
        _viewModel.Document.History.Record(ShapeStateCapture.Command(name, before, after,
            () => _viewModel.Document.NotifyModified(), coalesce && name != "Dégradé" ? $"property:{name}" : null,
            SelectHistoryShapes, _selectionService.GetSelectedShapes(), _selectionService.GetSelectedShapes()));
    }

    private void OnUserFontLibraryChanged(object? sender, EventArgs e)
    {
        _shapeProperties?.RefreshAvailableFonts();
        RedrawShapes();
    }

    private async void OnAddUserFontRequested(object? sender, RoutedEventArgs e)
    {
        if (_userFontLibrary == null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ajouter une police à OpenDarkLivery.Candidate",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Polices TrueType/OpenType")
                    { Patterns = new[] { "*.ttf", "*.otf", "*.TTF", "*.OTF" } }
            }
        });
        if (files.Count == 0) return;
        var result = _userFontLibrary.Add(files[0].Path.LocalPath);
        if (result.Status == UserFontOperationStatus.Added && result.Entry != null)
        {
            if (_selectionService.GetSelectedShapes().SingleOrDefault() is ITextShape text)
            {
                text.FontFamilyName = result.Entry.FamilyName;
                OnShapePropertyChanged((IShape)text);
            }
            return;
        }
        var message = result.Status switch
        {
            UserFontOperationStatus.DuplicateFile => "Cette police existe déjà dans la bibliothèque ODG.",
            UserFontOperationStatus.DuplicateFamily => $"La famille « {result.Entry?.FamilyName} » existe déjà. Remplacement refusé.",
            UserFontOperationStatus.InvalidExtension => "Seuls les fichiers .ttf et .otf sont acceptés.",
            UserFontOperationStatus.MissingFile => "Le fichier sélectionné n’existe plus.",
            UserFontOperationStatus.EmptyFile => "Le fichier sélectionné est vide.",
            UserFontOperationStatus.TooLarge => "Le fichier dépasse la limite de 64 Mio.",
            UserFontOperationStatus.InvalidFont => "Le moteur de rendu ne reconnaît aucune face utilisable.",
            _ => result.Diagnostic ?? "La police ne peut pas être ajoutée."
        };
        await ShowMessage("Ajout impossible", message);
    }

    private async void OnRemoveUserFontRequested(object? sender, RoutedEventArgs e)
    {
        if (_userFontLibrary == null || _selectionService.GetSelectedShapes().SingleOrDefault() is not ITextShape selected ||
            !TextFontResolver.IsUserFont(selected.FontFamilyName)) return;
        var family = selected.FontFamilyName;
        var usageCount = _viewModel?.GetAllShapes().OfType<ITextShape>().Count(text =>
            string.Equals(text.FontFamilyName, family, StringComparison.OrdinalIgnoreCase)) ?? 0;
        if (!await ConfirmAsync("Supprimer la police ODG",
            usageCount == 0 ? $"Supprimer « {family} » de la bibliothèque ODG ?" :
            $"{usageCount} texte(s) du document utilisent « {family} ». Leur nom sera conservé et le rendu utilisera une police de remplacement. Supprimer quand même ?")) return;
        var result = _userFontLibrary.Remove(family);
        if (!result.Succeeded)
            await ShowMessage("Suppression impossible", result.Diagnostic ?? "La police ne peut pas être supprimée.");
    }

    private async Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Supprimer", double height = 190)
    {
        var confirmed = false;
        var dialog = new Window { Title = title, Width = 520, Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Spacing = 8 };
        var confirm = new Button { Content = confirmLabel, MinWidth = 100 };
        var cancel = new Button { Content = "Annuler", MinWidth = 100 };
        confirm.Click += (_, _) => { confirmed = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        buttons.Children.Add(confirm); buttons.Children.Add(cancel);
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 20,
            Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, buttons } };
        dialog.Opened += (_, _) => cancel.Focus();
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this);
        return confirmed;
    }

    private void OnSelectionServiceChanged(OpenDarkLivery.Candidate.Core.Services.SelectionChangedEventArgs args)
    {
        RefreshStatusBarPremium();
        InvalidateBooleanEligibilitySelection();
        CanvasViewport.ClearImportFeedback();
        ImageSelectionChanged();
        if (_smartCutActive) RefreshSmartCutSelection();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.OnSelectionServiceChanged");
        using var hierarchy = new DocumentHierarchyReadScope();
        MatchGroupEditContextToSelection();
        if (_pathNodeEditing is { } editing &&
            !_selectionService.GetSelectedShapes().Contains(PathEditOwner(editing.Path)))
        {
            CancelPathEditingGesture(); ExitPathEditing();
        }
        RefreshPathDivision();
        RefreshPathSplitCommands();
        RefreshLockCommands(refreshProperties: false);
        RefreshGlass();
        if (_contourSession != null && !_selectionService.GetSelectedShapes().SequenceEqual(new[] { _contourSession.Source }))
            CancelContourTool();
        if (_booleanSession != null && !_selectionService.GetSelectedShapes().ToHashSet().SetEquals(new[] { _booleanSession.A(false), _booleanSession.B(false) }))
            CancelBooleanPreview();
        UiCommands.ArrangeSelection.RaiseCanExecuteChanged();
        UiCommands.GroupSelection.RaiseCanExecuteChanged();
        UiCommands.UngroupSelection.RaiseCanExecuteChanged();
        if (!_isApplyingObjectBrowserSelection)
            SynchronizeObjectBrowserSelection();
    }

    private bool CanArrangeSelectedShapes(ShapeArrangementOperation operation)
    {
        return ShellCanTransform() && CanEditSelection(ShapeEditingLocks.Position) && _viewModel != null &&
            _objectArrangementService.CanArrange(_viewModel.Document, _selectionService.GetSelectedShapes(), operation);
    }

    private bool CanGroupSelected()
    {
        using var performance = InteractionPerformance.Measure("Commands.CanGroup");
        using var hierarchy = new DocumentHierarchyReadScope();
        if (_viewModel == null || !CanEditSelection(ShapeEditingLocks.None)) return false;
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Count < 2) return false;
        var locations = selected.Select(shape => DocumentHierarchyLocator.Find(_viewModel.Document, shape)).ToArray();
        var first = locations[0];
        return first != null && locations.All(location => location != null &&
            ReferenceEquals(location.Layer, first.Layer) && ReferenceEquals(location.ParentGroup, first.ParentGroup));
    }

    private bool CanUngroupSelected()
    {
        if (_viewModel == null || !CanEditSelection(ShapeEditingLocks.All)) return false;
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Count != 1 || selected[0] is not IGroupShape { IsLocked: false }) return false;
        if (selected[0] is DynamicArrayShape || AffineGeometry.Parent(selected[0]) is DynamicArrayShape) return false;
        return _groupingService.FindLayer(_viewModel.Document, selected[0]) is { IsLocked: false };
    }

    private void GroupSelected()
    {
        if (_viewModel == null || !CanGroupSelected()) return;
        using var update = BeginPropertyUpdate(PropertyUpdateKind.Geometry);
        using var browser = _objectBrowser?.DeferRefresh();
        using var documentUpdate = (_viewModel.Document as Document)?.DeferStateChanges();
        var selected = _selectionService.GetSelectedShapes().ToArray();
        var layer = _groupingService.FindLayer(_viewModel.Document, selected[0])!;
        (IShape Shape, DocumentNodeLocation Location)[] locations;
        // Resolve once against the pre-mutation hierarchy. Never retain this
        // read scope while removing/inserting nodes.
        using (var hierarchy = new DocumentHierarchyReadScope())
            locations = selected.Select(shape => (Shape: shape, Location: DocumentHierarchyLocator.Find(_viewModel.Document, shape)!))
                .OrderBy(item => item.Location.Index).ToArray();
        var group = _groupingService.Group(layer, selected);
        var groupLocation = DocumentHierarchyLocator.Find(_viewModel.Document, group)!;
        _viewModel.Document.History.Record(new GroupingHistoryCommand(_viewModel.Document, group, locations, groupLocation, true, SelectHistoryShapes));
        _selectionService.ReplaceSelection(new[] { group });
        _selectedShapes = new List<IShape> { group };
        _objectBrowser?.RefreshTree();
    }

    private void UngroupSelected()
    {
        if (_viewModel == null || !CanUngroupSelected()) return;
        using var update = BeginPropertyUpdate(PropertyUpdateKind.Geometry);
        using var browser = _objectBrowser?.DeferRefresh();
        using var documentUpdate = (_viewModel.Document as Document)?.DeferStateChanges();
        var group = (IGroupShape)_selectionService.GetSelectedShapes()[0];
        var layer = _groupingService.FindLayer(_viewModel.Document, group)!;
        var groupLocation = DocumentHierarchyLocator.Find(_viewModel.Document, (IShape)group)!;
        var previousContext=_groupEditPath.ToArray();
        void SelectUngroupState(IReadOnlyList<IShape> shapes)
        {
            var grouped=shapes.Count==1&&ReferenceEquals(shapes[0],group);
            _groupEditPath.Clear();
            _groupEditPath.AddRange(grouped?previousContext:groupLocation.Ancestors);
            TrimGroupEditPathToDocument();
            SelectHistoryShapes(shapes);
        }
        var groupedTransforms=group.Children.ToDictionary(child=>child,child=>child.DocumentTransform);
        var children = _groupingService.Ungroup(layer, group);
        var childLocations = children.Select((child, index) => (Shape: child,
            Location: groupLocation with { Index = groupLocation.Index + index })).ToArray();
        _viewModel.Document.History.Record(new GroupingHistoryCommand(_viewModel.Document, group, childLocations, groupLocation, false, SelectUngroupState,groupedTransforms));
        SelectUngroupState(children);
        _selectedShapes = children.ToList();
        _objectBrowser?.RefreshTree();
    }

    private void ArrangeSelectedShapes(ShapeArrangementOperation operation)
    {
        if (!CanArrangeSelectedShapes(operation)) return;
        EndColorTool();
        if (_objectArrangementService.Arrange(_viewModel!.Document, _selectionService.GetSelectedShapes(), operation, SelectHistoryShapes))
            RefreshAfterHistory();
    }

    private bool CanOrderSelectedShapes(ObjectZOrder operation) => ShellCanTransform() && _viewModel != null &&
        _objectArrangementService.CanOrder(_viewModel.Document, _selectionService.GetSelectedShapes(), operation);

    private void OrderSelectedShapes(ObjectZOrder operation)
    {
        if (!CanOrderSelectedShapes(operation)) return;
        EndColorTool();
        _isSynchronizingObjectBrowserSelection = true;
        try { _objectArrangementService.Order(_viewModel!.Document, _selectionService.GetSelectedShapes(), operation, SelectHistoryShapes); }
        finally { _isSynchronizingObjectBrowserSelection = false; }
        RefreshAfterHistory();
    }

    private void OnObjectBrowserSelectionChanged(
        object? sender,
        Avalonia.Controls.SelectionChangedEventArgs e)
    {
        if (_isSynchronizingObjectBrowserSelection || _objectBrowser == null || ObjectBrowserView == null)
            return;

        var objectRows = (ObjectBrowserView.SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserShapeRowViewModel>().ToArray();
        var selectedShapes = objectRows.Where(row => !row.IsVehicleResource)
            .Select(row => ResolveGroupSelectionTarget(row.Shape))
            .Distinct()
            .ToList();
        var selectedLayer = (ObjectBrowserView.SelectedItems ?? Array.Empty<object>())
            .OfType<ObjectBrowserLayerRowViewModel>().LastOrDefault()?.Layer;
        _shellLayerContext = selectedLayer != null && selectedShapes.Count == 0;
        SetRasterLayerSelection(_viewModel?.Document as Document, selectedLayer);
        ShowStudioLayerProperties(_viewModel?.Document as Document, _shellLayerContext ? selectedLayer : null);
        if (selectedLayer == null && selectedShapes.Count == 0 &&
            (ObjectBrowserView.SelectedItems ?? Array.Empty<object>()).OfType<ObjectBrowserLayerGroup>().LastOrDefault() is { } folder)
            ShowStudioGroupProperties(folder);
        else if (selectedLayer == null && selectedShapes.Count == 0 &&
            objectRows.LastOrDefault(row => row.IsVehicleResource) is { } reference &&
            _viewModel?.Document is Document vehicle)
            ShowStudioVehicleResourceProperties(vehicle, reference);
        if (selectedLayer != null && (_viewModel?.Document as Document)?.Livery is { } paintProject
            && paintProject.IsPaintLayer(selectedLayer.Id))
        {
            OpenPaintProperties();
            if (_paintCopies != null && paintProject.PaintCopies is { } copies)
                _paintCopies.SelectedIndex = Array.FindIndex(copies, paint => paint.Layer == selectedLayer.Id);
        }
        else if (_paintPropertiesDocument != null)
        {
            var editingMask = _paintDraft != null || _paintMaskTool != PaintMaskTool.None;
            ClosePaintProperties();
            if (editingMask) ShowStudioCreation();
        }
        if (selectedLayer != null) { _objectBrowser.SetActiveLayer(selectedLayer); UpdateShellContext(); }
        if (selectedShapes.Count == 0)
            return;

        _isApplyingObjectBrowserSelection = true;
        try
        {
            if (selectedShapes.Count == 1)
            {
                _selectionService.Select(selectedShapes[0]);
            }
            else
            {
                _selectionService.DeselectAll();
                foreach (var shape in selectedShapes)
                    _selectionService.AddToSelection(shape);
            }
        }
        finally
        {
            _isApplyingObjectBrowserSelection = false;
        }

        _selectedShapes.Clear();
        _selectedShapes.AddRange(_selectionService.GetSelectedShapes());
        SynchronizeObjectBrowserSelection();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private async void OnDeleteLayerRequested(object? sender, LayerRequestedEventArgs e)
    {
        if (_objectBrowser == null || _viewModel == null) return;
        if (e.Layer.IsLocked || e.Layer.Shapes.SelectMany(GroupHierarchy.Nodes).Any(node => node.IsLocked && ShapeEditPolicy.CanCopy(_viewModel.Document, node))) return;
        if(_viewModel.Document is Document {Livery:{} livery}&&livery.LayerSettings?.Any(s=>s.Composition?.ClipLayer==e.Layer.Id)==true)
        {await ShowMessage("Calque de référence","Retirez les écrêtages liés avant de supprimer ce calque.");return;}
        if (_viewModel.Document.Layers.Count <= 1)
        {
            await ShowMessage("Suppression impossible", "Le document doit conserver au moins un calque."); return;
        }
        if (_viewModel.Document is Document { Livery: { } team } && (team.IsVariantLayer(e.Layer.Id)
            || HasTeamChanges(team, e.Layer.Shapes)))
        {
            await ShowMessage("Calque lié", "Gérez ce calque dans Variantes d’équipe. Dissociez les pilotes concernés avant de supprimer la source.");
            return;
        }
        if (LinkedCloneService.ExternalDependents(_viewModel.Document, e.Layer.Shapes).Count > 0)
        {
            await ShowMessage("Sources liées dans ce calque", "Supprimez d’abord les sources avec la commande Supprimer : elle permet de supprimer ou de délier leurs clones. Supprimez ensuite le calque vide."); return;
        }
        var raster = (_viewModel.Document as Document)?.Livery?.IsRasterLayer(e.Layer.Id) == true;
        if (e.Layer.Shapes.Count > 0 && !await ConfirmAsync("Supprimer le calque",
            raster ? $"Supprimer la peinture de « {e.Layer.Name} » ?" : $"Supprimer « {e.Layer.Name} » et ses {e.Layer.Shapes.Count} objet(s) ?", "Supprimer")) return;
        if (_selectionService.GetSelectedShapes().Any(shape => DocumentHierarchyLocator.Find(_viewModel.Document, shape)?.Layer == e.Layer))
        {
            _selectionService.DeselectAll(); _selectedShapes.Clear();
        }
        if (_viewModel.Document is Document { Livery: { } project } document && raster)
            DeleteRasterLayer(document, project, e.Layer);
        else if (_viewModel.Document is Document { Livery: { } paintProject } paintDocument && paintProject.IsPaintLayer(e.Layer.Id))
            DeletePaintLayer(paintDocument, paintProject, e.Layer);
        else
            _objectBrowser.RemoveLayer(e.Layer);
        TrimGroupEditPathToDocument();
        UpdateSelectionUI(); RedrawShapes();
    }

    private void OnDuplicateLayerRequested(object? sender, LayerRequestedEventArgs e)
    {
        if (_viewModel?.Document is Document { Livery: { } project } document)
        {
            if (project.IsTechnical(e.Layer.Id)) return;
            if (project.IsRasterLayer(e.Layer.Id))
            {
                DuplicateRasterLayer(document, project, e.Layer);
                return;
            }
            if (project.IsPaintLayer(e.Layer.Id))
            {
                OpenPaintProperties();
                DuplicatePaintLayer(e.Layer.Id);
                return;
            }
        }
        _objectBrowser?.DuplicateLayer(e.Layer);
    }

    private void SynchronizeObjectBrowserSelection()
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.SynchronizeObjectBrowserSelection");
        if (ObjectBrowserView == null)
            return;

        _isSynchronizingObjectBrowserSelection = true;
        try
        {
            var selectedItems = ObjectBrowserView.SelectedItems;
            if (selectedItems == null)
                return;
            ObjectBrowserView.RestoreSelection(selectedItems.OfType<ObjectBrowserLayerRowViewModel>().Cast<object>()
                .Concat(selectedItems.OfType<ObjectBrowserLayerGroup>())
                .Concat(ObjectBrowserView.Items.OfType<ObjectBrowserShapeRowViewModel>()
                    .Where(row => _selectionService.IsSelected(row.Shape))));
        }
        finally
        {
            _isSynchronizingObjectBrowserSelection = false;
        }
    }

    private void OnHideObjectBrowserClick(object? sender, RoutedEventArgs e)
    {
        if (_studioPanelsMounted) SetStudioInspectorVisibility("objects", false);
        else DockShell.ShowPanel("objects", false);
    }
    private void OnShowObjectBrowserClick(object? sender, RoutedEventArgs e) => DockShell.ShowPanel("objects");
    private void OnHidePropertiesPanelClick(object? sender, RoutedEventArgs e)
    {
        if (_studioPanelsMounted) SetStudioInspectorVisibility("properties", false);
        else DockShell.ShowPanel("properties", false);
    }
    private void OnShowPropertiesPanelClick(object? sender, RoutedEventArgs e) => DockShell.ShowPanel("properties");
    // ============================================
    // UPDATE FORMES RECENTES AVEC COMPTEUR
    // ============================================

    private void UpdateRecentShapes()
    {
        if (_viewModel == null || CreationToolPalette == null) return;

        var counts = _viewModel.GetShapeCounts();
        var items = new List<string>();

        foreach (var shapeName in _viewModel.RecentShapes)
        {
            string displayName = shapeName;
            
            // Verifier si on a un compteur pour ce type
            string typeKey = shapeName switch
            {
                "Ligne" => "Line",
                "Rectangle" => "Rectangle",
                "Cercle" => "Circle",
                "Polygone" => "Polygon",
                _ => shapeName
            };

            if (counts.TryGetValue(typeKey, out int count) && count > 1)
            {
                string plural = shapeName switch
                {
                    "Ligne" => "Lignes",
                    "Rectangle" => "Rectangles",
                    "Cercle" => "Cercles",
                    "Polygone" => "Polygones",
                    _ => shapeName + "s"
                };
                displayName = $"{plural} ({count})";
            }
            items.Add(displayName);
        }

        CreationToolPalette.RecentShapesItemsSource = items;
    }

    // ============================================
    // GESTION DU DRAG & DROP - FLUIDE
    // ============================================

    private void OnPointerEntered(object? sender, PointerEventArgs e)
    {
        if (_measurement.IsActive) return;
        if (DrawingCanvas == null) return;
        var position = GetWorldPointerPosition(e);
        var shape = GetShapeAtPosition(position);
        
        if (shape != null)
        {
            CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Hand);
        }
        else
        {
            CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        }
    }

    private void OnPointerMovedHandler(object? sender, PointerEventArgs e)
    {
        if(_drag9!=null){Move9(e,false);return;}
        using var pointerTiming=InteractionPerformance.Measure("Pointer.Moved");
        if (MoveRasterPointer(e)) return;
        if(_cropImage!=null){ImageCropMove(e);return;}
        if (_smartCutActive) { SmartCutMove(e); return; }
        using var overlayUpdate = CanvasViewport.DeferTransformationOverlay();
        if (TextPathPointerMove(e)) return;
        if (MeasurementMove(e)) return;
        if (MovePaintMaskPointer(e) || MoveColorPointer(e)) return;
        if (_symmetryActive) { MoveSymmetryPointer(e); return; }
        if (DrawingCanvas == null) return;

        var worldPosition = GetWorldPointerPosition(e);
        if (_creationPointer == e.Pointer)
        {
            UpdateDragCreation(worldPosition);
            e.Handled = true;
            return;
        }
        if (HasAffineGesture) { MoveAffineHandle(new(worldPosition.X, worldPosition.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift)); e.Handled = true; return; }

        if (WorkspaceStatusBar != null)
        {
            WorkspaceStatusBar.CoordinatesText = FormatWorldCoordinates(CanvasViewport.ViewportState.DisplayCoordinates(worldPosition));
        }

        _pathAlignmentPointerInside = true;
        if (CanvasViewport.IsPanning) return;
        if (MoveResizePreview(new(worldPosition.X, worldPosition.Y))) { e.Handled = true; return; }

        if (_pathCreation != null)
        {
            var candidate = SnapPathCreationPoint(new Point(worldPosition.X, worldPosition.Y));
            var preview = _pathCreation.UpdatePreview(candidate,
                e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            var closing = !_pathCreation.IsGestureActive && _pathCreation.Points.Count >= 2 && IsNearScreenPoint(
                e.GetPosition(CanvasViewport.InteractionSurface), _pathCreation.Points[0],
                EditingInteractionMetrics.ScreenHitTolerancePx);
            _pathClosureTargetActive = closing;
            if (closing)
                CanvasViewport.SetTransformationFeedback(TransformationFeedback.ClosePath(_pathCreation.Points[0]));
            else CanvasViewport.SetTransformationFeedback(_pathCreation.AngleFeedback);
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_pathExtension != null)
        {
            var candidate = new Point(worldPosition.X, worldPosition.Y);
            var preview = _pathExtension.UpdatePreview(candidate, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            _pathClosureTargetActive = IsNearScreenPoint(e.GetPosition(CanvasViewport.InteractionSurface),
                _pathExtension.OppositeEndpoint, EditingInteractionMetrics.ScreenHitTolerancePx);
            if (_pathClosureTargetActive)
                CanvasViewport.SetTransformationFeedback(TransformationFeedback.ClosePath(_pathExtension.OppositeEndpoint));
            else CanvasViewport.SetTransformationFeedback(_pathExtension.AngleFeedback);
            RedrawShapes(); e.Handled = true; return;
        }

        if (_nodeSelectionPointer != null) { UpdateNodeSelection(e); return; }
        if (_pathSegmentEditing?.IsDragging == true)
        {
            _bezierControlDragChanged = _pathSegmentEditing.ApplyControlDrag(
                new Point(worldPosition.X, worldPosition.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            RefreshGlassPathPreview();
            CanvasViewport.SetTransformationFeedback(_pathSegmentEditing.AngleFeedback);
            _shapeProperties?.RefreshPathGesture(); RefreshEditedPathVisual(); e.Handled = true; return;
        }

        if (_pathNodeEditing?.IsDragging == true && _viewModel != null)
        {
            var tolerance = PathNodeSmartGuides.ToleranceScreenPixels /
                CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
            UpdatePathDragReferences(new Point(worldPosition.X, worldPosition.Y), tolerance);
            var snapReferenceOwner = PathEditOwner(_pathNodeEditing.Path).Id;
            var movingNodeIds = MovingPathNodeIds(_pathNodeEditing);
            var snapNodes = _pathNodeEditing.StationaryAnchors(snapReferenceOwner,movingNodeIds);
            _pathNodeDragChanged = _pathNodeEditing.ApplyDrag(
                new Point(worldPosition.X, worldPosition.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                _isSnapEnabled ? _viewModel.Document.Guides : null, null, tolerance,
                snapSmartGuides: _isSnapEnabled && _areSmartGuidesEnabled,
                nodeReferences: _isSnapEnabled ? snapNodes : null);
            _pathNodeEditing.RefreshLocalGuideFeedback(tolerance);
            RefreshGlassPathPreview();
            CanvasViewport.SetTransformationFeedback(_pathNodeEditing.AngleFeedback);
            _shapeProperties?.RefreshPathGesture();
            RefreshEditedPathVisual();
            e.Handled = true;
            return;
        }

        if (_pathNodeEditing != null)
        {
            var screen = e.GetPosition(CanvasViewport.InteractionSurface);
            var target = ResolvePathTarget(screen);
            _hoveredPathNodeId = target.NodeId;
            _hoveredBezierControl = target.Control is { } control ? (target.Segment!.Id, control) : null;
            var hoverSegment = CanInsertPathNodes && target.CanInsert ? target.Segment!.Id : (Guid?)null;
            ClearPathInsertionPreview();
            if (hoverSegment is { } segmentId)
            {
                var candidate=ResolvePathInsertion(segmentId,new Point(worldPosition.X,worldPosition.Y));
                _pathInsertionPreviewPoint=candidate.NativePosition;
                CanvasViewport.SetPathInsertionMidpoint(candidate.Reference.HasValue ? candidate : null);
            }
            RefreshEditedPathVisual();
        }

        if (_groupPivotDragInteraction != null)
        {
            _groupPivotDragInteraction.Apply(new OpenDarkLivery.Candidate.Core.Point(worldPosition.X, worldPosition.Y));
            _activeTransformationChanged = true;
            CanvasViewport.SetContextualInteraction(new ContextualInteraction(ContextualInteractionKind.Pivot,
                Position: _groupTransformationState.RotationPivot));
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_groupRotationInteraction != null)
        {
            ApplyActiveRotation(new OpenDarkLivery.Candidate.Core.Point(worldPosition.X, worldPosition.Y),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            foreach (var rotatedShape in _selectionService.GetSelectedShapes())
                _objectBrowser?.RefreshShape(rotatedShape);
            _shapeProperties?.RefreshInteractiveTransform();
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_groupResizeInteraction != null)
        {
            var pointer = new OpenDarkLivery.Candidate.Core.Point(worldPosition.X, worldPosition.Y);
            _lastTransformationPointerWorld = pointer;
            _groupResizeInteraction.Apply(pointer);
            _activeTransformationChanged = _groupResizeInteraction.HasChanged;
            CanvasViewport.SetTransformationFeedback(TransformationFeedback.Resize(
                pointer, _groupResizeInteraction.CurrentBounds.Width, _groupResizeInteraction.CurrentBounds.Height));
            CanvasViewport.SetContextualInteraction(new ContextualInteraction(
                ContextualInteractionKind.GroupResize, _groupResizeInteraction.CurrentBounds));
            foreach (var resizedShape in _selectionService.GetSelectedShapes())
                _objectBrowser?.RefreshShape(resizedShape);
            _shapeProperties?.RefreshInteractiveTransform();
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_resizeInteraction != null)
        {
            var pointer = TransformationPointer(_resizeInteraction.Shape, new(worldPosition.X, worldPosition.Y));
            _lastTransformationPointerWorld = pointer;
            if (_resizeInteraction is ShapeRotationInteraction)
                ApplyActiveRotation(pointer, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            else if (_resizeInteraction is LineEndpointDragInteraction lineEndpoint)
            {
                SnapPointResult? pointSnap = null;
                if (_isSnapEnabled && _viewModel != null)
                {
                    var tolerance = EditingInteractionMetrics.ScreenHitTolerancePx /
                        CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
                    pointSnap = _shapeSnapService.FindClosestAnchor(pointer,
                        _viewModel.GetAllShapes().Where(shape => shape.Id != lineEndpoint.Shape.Id)
                            .SelectMany(ShapeSnapAnchorProvider.GetAnchors), tolerance);
                }
                lineEndpoint.Apply(pointer, e.KeyModifiers.HasFlag(KeyModifiers.Shift), pointSnap?.Position);
                CanvasViewport.SetTransformationFeedback(lineEndpoint.AngleFeedback);
                CanvasViewport.SetSnapFeedback(pointSnap is { } target
                    ? new ShapeSnapResult(
                        new SnapAxisResult(target.Position.X - pointer.X, target.Position.X, SnapTargetType.ObjectAnchor) { ReferenceAnchor = target.Anchor },
                        new SnapAxisResult(target.Position.Y - pointer.Y, target.Position.Y, SnapTargetType.ObjectAnchor) { ReferenceAnchor = target.Anchor })
                    : null);
                _activeTransformationChanged = true;
                CanvasViewport.SetContextualInteraction(new ContextualInteraction(ContextualInteractionKind.LineEndpoint));
            }
            else
            {
                try { _resizeInteraction.Apply(pointer); }
                catch (DynamicArrayComplexityException) { RestoreAndCancelInteractionHistory(); EndResizeInteraction(); e.Pointer.Capture(null); ArrayRefusal(); RedrawShapes(); e.Handled = true; return; }
                if (_resizeInteraction is DynamicArrayDragInteraction arrayDrag)
                {
                    _activeTransformationChanged = arrayDrag.HasChanged;
                    var array = (DynamicArrayShape)arrayDrag.Shape;
                    _arrayPanel?.SetArray(array);
                    var detail = array.Parameters.Mode == DynamicRepeatMode.Circular
                        ? $"{WindowUx.Text("DynamicArray.Radius")} : {array.Parameters.Radius:0.###} mm · {WindowUx.Text("DynamicArray.StartAngle")} : {array.Parameters.StartAngle:0.###}° · {WindowUx.Text("DynamicArray.TotalAngle")} : {array.Parameters.TotalAngle:0.###}°\n{WindowUx.Text("DynamicArray.InstanceCount")} : {array.Parameters.InstanceCount} · {WindowUx.Text("DynamicArray.CentreX")} : {array.CircleCentre.X:0.###} mm · {WindowUx.Text("DynamicArray.CentreY")} : {array.CircleCentre.Y:0.###} mm"
                        : $"{WindowUx.Text("DynamicArray.Columns")} : {array.Parameters.Columns} · {WindowUx.Text("DynamicArray.Rows")} : {array.Parameters.Rows}\n{WindowUx.Text("DynamicArray.GapX")} : {array.Parameters.GapX:0.###} mm · {WindowUx.Text("DynamicArray.GapY")} : {array.Parameters.GapY:0.###} mm";
                    CanvasViewport.SetTransformationFeedback(TransformationFeedback.Resize(pointer, array.Width, array.Height) with { Detail = detail });
                }
                else if (_resizeInteraction is ShapeResizeInteraction resize)
                {
                    _activeTransformationChanged = resize.HasChanged;
                    CanvasViewport.SetTransformationFeedback(TransformationFeedback.Resize(
                        new(worldPosition.X, worldPosition.Y), resize.Shape.Width, resize.Shape.Height));
                    CanvasViewport.SetContextualInteraction(new ContextualInteraction(ContextualInteractionKind.Resize));
                }
                else if (_resizeInteraction is SpiralRadiusDragInteraction spiralRadius)
                {
                    _activeTransformationChanged = spiralRadius.HasChanged;
                    CanvasViewport.SetContextualInteraction(new ContextualInteraction(
                        spiralRadius.HandleKind == TransformationHandleKind.SpiralStartRadius
                            ? ContextualInteractionKind.SpiralStartRadius
                            : ContextualInteractionKind.SpiralEndRadius));
                }
                else if (_resizeInteraction is RotationPivotDragInteraction)
                {
                    _activeTransformationChanged = true;
                    CanvasViewport.SetContextualInteraction(new ContextualInteraction(ContextualInteractionKind.Pivot));
                }
                else
                    _activeTransformationChanged = true;
            }
            var resizedShape = _selectionService.GetSelectedShapes().Single();
            _objectBrowser?.RefreshShape(resizedShape);
            _shapeProperties?.RefreshInteractiveTransform();
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_isSelecting)
        {
            UpdateSelectionGesture(
                e.GetPosition(CanvasViewport.InteractionSurface),
                worldPosition);
            return;
        }

        if (_pendingDragShape != null && !TryBeginPendingShapeDrag(e))
        {
            e.Handled = true;
            return;
        }
        if (!_groupDrag.IsActive)
        {
            var shape = GetShapeAtPosition(worldPosition);
            CanvasViewport.InteractionSurface.Cursor = new Cursor(shape != null
                ? StandardCursorType.Hand : StandardCursorType.Arrow);
        }

        ShapeSnapResult? snap = null;
        SmartGuideResult? smartGuides = null;
        var correctionX = 0.0;
        var correctionY = 0.0;
        if (_groupDrag.IsActive && _viewModel != null)
        {
            using var geometryReads = new PathGeometryCache.ReadScope();
            var candidate = _groupDrag.CandidateBounds(worldPosition.X, worldPosition.Y);
            var toleranceMm = 8 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
            if (_isSnapEnabled)
            {
                if(DenseDragActive&&_denseDragSources is { } sources)
                    snap=_shapeSnapService.CalculateTranslation(candidate,_snapTargetBounds,_viewModel.Document.Guides,toleranceMm,
                        new ShapeSnapOptions(),sources,_snapAnchorTargets?.NearBounds(sources.ProjectedBounds(candidate),toleranceMm)??_snapTargetAnchors);
                else
                {
                    var currentBounds = SelectionBounds(_groupDrag.DragShapes);
                    var candidateAnchors = ShapeSnapAnchorProvider.GetAnchors(_groupDrag.DragShapes)
                        .Select(anchor => anchor with { Position = new Point(
                            anchor.Position.X + candidate.MinX - currentBounds.MinX,
                            anchor.Position.Y + candidate.MinY - currentBounds.MinY) })
                        .ToArray();
                    snap = _shapeSnapService.Calculate(
                        candidate,
                        _snapTargetBounds,
                        _viewModel.Document.Guides,
                        toleranceMm,
                        new ShapeSnapOptions(), candidateAnchors, _snapAnchorTargets?.Near(candidate,candidateAnchors,toleranceMm)??_snapTargetAnchors);
                }
                correctionX = snap.Value.X.Correction;
                correctionY = snap.Value.Y.Correction;
            }
            smartGuides = _smartGuideService.CalculatePrepared(
                TranslateBounds(candidate, correctionX, correctionY), _dragGuideReferences!,
                toleranceMm,
                // This pass consumes spacing corrections only. Alignment
                // feedback is calculated separately by ShapeMoveSmartGuides.
                new SmartGuideOptions { IsEnabled = _areSmartGuidesEnabled, DetectAlignments = false });
            if (_isSnapEnabled && (snap is null || snap.Value.X.Type == SnapTargetType.None))
                correctionX += smartGuides.Value.SuggestedCorrectionX ?? 0;
            if (_isSnapEnabled && (snap is null || snap.Value.Y.Type == SnapTargetType.None))
                correctionY += smartGuides.Value.SuggestedCorrectionY ?? 0;
            if (_isSnapEnabled && _measurementGrid)
            {
                var viewport = CanvasViewport.ViewportState;
                var grid = GridScaleCalculator.Calculate(CanvasViewport.InteractionSurface.Bounds.Width,
                    viewport.EffectivePixelsPerMillimeter, viewport.ScreenOrigin.X);
                var center = new Point(candidate.CenterX + correctionX, candidate.CenterY + correctionY);
                var gridSnap = _shapeSnapService.FindPoint(center, Array.Empty<IShape>(), Array.Empty<WorkspaceGuide>(),
                    viewport.EffectivePixelsPerMillimeter, gridStepMm: grid.ShowsMinorLines ? grid.MinorStep : grid.MajorStep);
                if (gridSnap.Kind == PointSnapKind.Grid)
                {
                    if ((snap is null || snap.Value.X.Type == SnapTargetType.None) && smartGuides.Value.SuggestedCorrectionX is null)
                        correctionX += gridSnap.Position.X - center.X;
                    if ((snap is null || snap.Value.Y.Type == SnapTargetType.None) && smartGuides.Value.SuggestedCorrectionY is null)
                        correctionY += gridSnap.Position.Y - center.Y;
                }
            }
            if(_isSnapEnabled && PositioningAxis() is { } axis &&
                OppositeCenter(axis,candidate,_smartGuideTargetBounds) is { } delta)
            {
                if(Math.Abs(delta.dx)<=toleranceMm)correctionX=delta.dx;
                if(Math.Abs(delta.dy)<=toleranceMm)correctionY=delta.dy;
            }
        }
        CanvasViewport.SetSnapFeedback(snap);
        if (_groupDrag.MoveTo(worldPosition.X, worldPosition.Y, correctionX, correctionY))
        {
            if(DenseDragActive){RefreshShapeMoveSmartGuideFeedback();UpdateDenseDrag();return;}
            using var geometryReads = new PathGeometryCache.ReadScope();
            var movedShapes = _groupDrag.DragShapes;
            var movedBounds = movedShapes.Count == 0 ? (ShapeBounds?)null : new ShapeBounds(
                movedShapes.Min(item => item.GetWorldBounds().MinX), movedShapes.Min(item => item.GetWorldBounds().MinY),
                movedShapes.Max(item => item.GetWorldBounds().MaxX), movedShapes.Max(item => item.GetWorldBounds().MaxY));
            CanvasViewport.SetContextualInteraction(new ContextualInteraction(
                movedShapes.Count > 1 ? ContextualInteractionKind.GroupMove : ContextualInteractionKind.Move,
                movedBounds));
            foreach (var draggedShape in _groupDrag.DragShapes)
                _objectBrowser?.RefreshShape(draggedShape);
            _shapeProperties?.RefreshTranslation();
            if(!RefreshTranslationVisuals())RedrawShapes();
        }
        RefreshShapeMoveSmartGuideFeedback();
    }

    private void RefreshShapeMoveSmartGuideFeedback()
    {
        if (!_groupDrag.IsActive) return;
        DrawAxisDistance(DenseDragActive?_groupDrag.CurrentBounds:SelectionBounds(_groupDrag.DragShapes));
        CanvasViewport.SetSmartGuideFeedback(ShapeMoveSmartGuides.Calculate(_smartGuideService,
            DenseDragActive?_groupDrag.CurrentBounds:SelectionBounds(_groupDrag.DragShapes), _dragDisplayGuideReferences!,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter, _areSmartGuidesEnabled));
    }

    private void OnPathNodePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_measurement.IsActive) return;
        if (_pathNodeEditing == null) return;
        var screen = e.GetPosition(CanvasViewport.InteractionSurface);
        var nodeId = HitTestPathNode(screen);
        if (nodeId is not { } id) return;
        if (!IsSelectedRoundablePathNodeAt(screen)) return;
        // The node interaction owns the wheel even at a geometric clamp; neither
        // selection scaling nor viewport zoom may leak through in that state.
        e.Handled = true;
        var intent = _pathWheelInput.Normalize(e.Delta.X, e.Delta.Y);
        if (intent == WheelIntent.None) return;
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var result = PathCornerRadiusPolicy.ApplyWheel(_pathNodeEditing, id, WheelInputNormalizer.Direction(intent),
            e.KeyModifiers.HasFlag(KeyModifiers.Shift), command);
        if (!result.Applied) return;
        var node = _pathNodeEditing.Path.Nodes.First(item => item.Id == id);
        _viewModel?.Document.NotifyModified(); _objectBrowser?.RefreshShape((IShape)_pathNodeEditing.Path);
        _shapeProperties?.Refresh(); RedrawShapes();
        CanvasViewport.SetTransformationFeedback(TransformationFeedback.Corner(node.Position, result.Profile, result.Radius));
        var generation = ++_cornerRadiusFeedbackGeneration;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (generation == _cornerRadiusFeedbackGeneration)
                CanvasViewport.SetTransformationFeedback(null);
        }, TimeSpan.FromSeconds(1.2));
    }

    private void OnProportionalResizePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_measurement.IsActive) return;
        if (e.Handled || !e.KeyModifiers.HasFlag(KeyModifiers.Shift) ||
            CanvasViewport.IsTransformationInteractionActive)
            return;

        var screen = e.GetPosition(CanvasViewport.InteractionSurface);
        // A selected, roundable Path node owns Shift+wheel even when its radius is
        // already clamped and the radius policy consequently reports no change.
        if (IsSelectedRoundablePathNodeAt(screen))
            return;

        var selected = _selectionService.GetSelectedShapes();
        if (HasLinkedCompanions(selected))
        {
            var linked = LinkedTransformRoots(selected);
            var position = CanvasViewport.ViewportState.ScreenToWorld(screen);
            var toleranceLinked = EditingInteractionMetrics.ToWorldUnits(EditingInteractionMetrics.ScreenHitTolerancePx,
                CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
            if (!linked.Any(shape => ShapeHitTester.HitTest(shape, new Point(position.X, position.Y), toleranceLinked))) return;
            if (!CanTransformLinked(selected, ShapeEditingLocks.Position | ShapeEditingLocks.Dimensions, explain: true)) { e.Handled = true; return; }
            var wheel = _resizeWheelInput.Normalize(e.Delta.X, e.Delta.Y);
            if (wheel != WheelIntent.None)
            {
                var factor = WheelInputNormalizer.Direction(wheel) > 0 ? ProportionalWheelResize.StepFactor : 1 / ProportionalWheelResize.StepFactor;
                var bounds = SelectionBounds(linked);
                var pivot = _groupTransformationState.RotationPivot ?? new Point(bounds.CenterX, bounds.CenterY);
                ApplyLinkedDelta(linked, DocumentAffine.Around(pivot, DocumentAffine.Scale(factor, factor)), "Redimensionner les éléments liés");
            }
            e.Handled = true;
            return;
        }
        var targets = EffectiveTransformShapes(selected).Where(ProportionalWheelResize.CanResize).ToArray();
        if (targets.Length == 0)
            return;

        var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
        var tolerance = EditingInteractionMetrics.ToWorldUnits(
            EditingInteractionMetrics.ScreenHitTolerancePx,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        if (!targets.Any(shape => ShapeHitTester.HitTest(shape, new Point(world.X, world.Y), tolerance)))
            return;

        var collectivePivot = targets.Length > 1 ? _groupTransformationState.RotationPivot : null;
        var intent = _resizeWheelInput.Normalize(e.Delta.X, e.Delta.Y);
        if (intent == WheelIntent.None)
        {
            e.Handled = true;
            return;
        }
        var result = ProportionalWheelResize.Apply(targets, WheelInputNormalizer.Direction(intent), collectivePivot);
        if (!result.Applied)
            return;

        _viewModel?.Document.NotifyModified();
        foreach (var shape in targets) _objectBrowser?.RefreshShape(shape);
        _shapeProperties?.Refresh();
        UpdateSelectionUI();
        RedrawShapes();
        CanvasViewport.SetTransformationFeedback(TransformationFeedback.Scale(
            new Point(result.Bounds.MaxX, result.Bounds.MinY), result.Factor));
        var generation = ++_cornerRadiusFeedbackGeneration;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (generation == _cornerRadiusFeedbackGeneration)
                CanvasViewport.SetTransformationFeedback(null);
        }, TimeSpan.FromSeconds(1.2));
        e.Handled = true;
    }

    private bool IsSelectedRoundablePathNodeAt(Avalonia.Point screen)
    {
        if (!CanChangePathTopology) return false;
        if (_pathNodeEditing == null) return false;
        var nodeId = HitTestPathNode(screen);
        if (nodeId is not { } id || !_pathNodeEditing.SelectedNodeIds.Contains(id)) return false;
        var index = _pathNodeEditing.Path.Nodes.ToList().FindIndex(node => node.Id == id);
        return index >= 0 && PathCornerRadiusPolicy.IsRoundable(_pathNodeEditing.Path, index);
    }

    private void OnMouseLeave(object? sender, PointerEventArgs e)
    {
        ClearUvHover();
        if (_rasterPointer == null && _rasterPosition.HasValue)
        {
            _rasterPosition = null;
            CanvasViewport.RefreshPaintOverlay();
        }
        if (_smartCutActive) { _smartCutPointerInside = false; _smartCutTargetHover = null; }
        ClearPathInsertionPreview();
        _pathAlignmentPointerInside = false;
        _glassPaint.HoveredRegionId = null;
        RedrawShapes();
        if (WorkspaceStatusBar != null)
        {
            WorkspaceStatusBar.CoordinatesText = FormatWorldCoordinates(default);
        }
        if (DrawingCanvas != null)
        {
            CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        }
    }

    private static string FormatWorldCoordinates(Avalonia.Point worldPosition) =>
        $"X: {worldPosition.X:F1} mm · Y: {worldPosition.Y:F1} mm";

    private static ShapeBounds TranslateBounds(ShapeBounds bounds, double x, double y) =>
        new(bounds.MinX + x, bounds.MinY + y, bounds.MaxX + x, bounds.MaxY + y);

    private static ShapeBounds SelectionBounds(IEnumerable<IShape> shapes)
    {
        var items = shapes.ToArray();
        return new ShapeBounds(items.Min(shape => shape.GetWorldBounds().MinX),
            items.Min(shape => shape.GetWorldBounds().MinY),
            items.Max(shape => shape.GetWorldBounds().MaxX),
            items.Max(shape => shape.GetWorldBounds().MaxY));
    }

    private Avalonia.Point GetWorldPointerPosition(PointerEventArgs e) =>
        CanvasViewport.ViewportState.ScreenToWorld(e.GetPosition(CanvasViewport.InteractionSurface));

    // ============================================
    // GESTION DE LA SELECTION
    // ============================================

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsFinalArtworkPreview) return;
        if (PressRasterPointer(e)) return;
        CanvasViewport.ClearImportFeedback();
        if(_cropImage!=null){ImageCropPress(e);return;}
        if (_smartCutActive) { SmartCutPress(e); return; }
        using var overlayUpdate = _pathNodeEditing != null ? CanvasViewport.DeferTransformationOverlay() : null;
        using var timing = InteractionPerformance.Measure("Pointer.Pressed");
        if (RepeatCentrePress(e)) return;
        if (TextPathPointerPress(e)) return;
        if (MeasurementPress(e)) return;
        if (PressPaintMaskPointer(e) || PressColorPointer(e)) return;
        if (_symmetryActive) { PressSymmetryPointer(e); return; }
        if (DrawingCanvas == null) return;
        if (_booleanActive || _contourActive) { e.Handled = true; return; }
        if (_inlineTextEditor?.IsPointerOver == true)
        {
            e.Handled = true;
            return;
        }
        var pointerProperties = e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties;
        if (CanvasViewport.IsPanning || pointerProperties.IsMiddleButtonPressed)
            return;
        if (pointerProperties.IsLeftButtonPressed && _shellLayerContext)
        {
            _shellLayerContext = false;
            UpdateShellContext();
        }
        if (pointerProperties.IsRightButtonPressed && _pathNodeEditing == null)
        {
            CanvasViewport.SetTextContextMode(null);
            CanvasViewport.SetBooleanContext(0);
            CanvasViewport.SetContourToolContext(_selectedShapes.Count == 1 ? _selectedShapes[0] : null);
            CanvasViewport.SetPathConversionContext(false, false);
            CanvasViewport.SetGroupContextMode(false, _groupEditPath.Count > 0);
            var screen = e.GetPosition(CanvasViewport.InteractionSurface);
            var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
            var contextShape=GetShapeAtPosition(world);
            // The existing primary-click contract already accepts the empty
            // frame of a selected group. Use that same target for its menu,
            // after precise ink hit-testing so another object keeps priority.
            if(contextShape==null&&_selectionService.GetSelectedShapes() is [IGroupShape selectedGroup]&&
                CanvasViewport.IsInsideTransformationFrame(screen))contextShape=selectedGroup;
            if (contextShape is { } clicked)
            {
                EndInlineTextEditing();
                if (!_selectionService.GetSelectedShapes().Contains(clicked))
                    _selectionService.Select(clicked);
                _selectedShapes = _selectionService.GetSelectedShapes().ToList();
                CanvasViewport.SetBooleanContext(_selectedShapes.Count);
                CanvasViewport.SetContourToolContext(_selectedShapes.Count == 1 && !IsFinalizedVectorComposition(_selectedShapes[0]) ? _selectedShapes[0] : null);
                UpdateSelectionUI();
                RefreshPointerSelectionVisuals();
                if (_selectedShapes.Count == 1 && clicked is ITextShape text)
                    ConfigureTextContextMenu(text);
                CanvasViewport.SetGroupContextMode(CanEnterSelectedGroup(), CanExitSelectedGroup());
                var canConvert = UiCommands.FindCommand("path.convert")?.CanExecute(null)==true;
                CanvasViewport.SetPathConversionContext(canConvert,
                    _selectedShapes.Any(shape => !IsFinalizedVectorComposition(shape) && (shape is ITypedPathShape || ShapeTopologyInspector.GetTopology(shape) != ShapeTopology.NotAPath)));
                CanvasViewport.OpenViewportContextMenu(CanvasViewport.InteractionSurface);
                e.Handled = true;
                return;
            }
        }
        if (pointerProperties.IsRightButtonPressed && _pathNodeEditing != null)
        {
            var screen = e.GetPosition(CanvasViewport.InteractionSurface);
            ActivateVectorGroupPathAt(screen);
            CanvasViewport.SetContourToolContext((IShape)_pathNodeEditing.Path);
            var target = ResolvePathTarget(screen);
            var rightClickNode = target.NodeId;
            if (rightClickNode is { } nodeId && !_pathNodeEditing.SelectedNodeIds.Contains(nodeId))
                _pathNodeEditing.Select(nodeId, additive: false);
            var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
            var segmentId = target.CanInsert ? target.Segment!.Id : (Guid?)null;
            if (segmentId.HasValue) _pathNodeEditing.ClearSelection();
            _pathSegmentEditing?.Select(segmentId);
            _pathContextSegmentPoint = segmentId.HasValue ? new Point(world.X, world.Y) : null;
            _pathContextNodeId = rightClickNode;
            UpdatePathNodeContextMode();
            RedrawShapes();
            return;
        }
        if (!pointerProperties.IsLeftButtonPressed)
            return;

        CanvasViewport.InteractionSurface.Focus();

        var screenPoint = e.GetPosition(CanvasViewport.InteractionSurface);
        var position = CanvasViewport.ViewportState.ScreenToWorld(screenPoint);
        if (PlaceCreationImage(new Point(position.X, position.Y))) { e.Handled = true; return; }
        if (PressDragCreation(e, screenPoint, position)) return;
        if (_textTool.IsCreationActive)
        {
            CreateTextAt(new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y));
            e.Handled = true;
            return;
        }
        var exitedPathEditing = false;
        if (_pathExtension != null)
        {
            if (IsNearScreenPoint(screenPoint, _pathExtension.OppositeEndpoint,
                    EditingInteractionMetrics.ScreenHitTolerancePx))
            {
                _pathExtension.CloseToOppositeEndpoint();
                _viewModel?.Document.NotifyModified();
                FinishPathExtension();
            }
            else if (ResolvePathTarget(screenPoint).NodeId == null)
            {
                _pathExtension.AddNode(new Point(position.X, position.Y), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                _viewModel?.Document.NotifyModified();
                _objectBrowser?.RefreshShape((IShape)_pathExtension.Path);
                _shapeProperties?.Refresh();
                _pathClosureTargetActive = false;
                RedrawShapes();
            }
            e.Handled = true; return;
        }
        if (_pathCreation != null)
        {
            var close = _pathCreation.Points.Count >= 2 && IsNearScreenPoint(
                screenPoint, _pathCreation.Points[0], EditingInteractionMetrics.ScreenHitTolerancePx);
            if (close)
                FinishPathCreation(close: true);
            else
            {
                var candidate = SnapPathCreationPoint(new Point(position.X, position.Y));
                _pathCreation.BeginGesture(candidate, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                _pathCreationPointer = e.Pointer;
                e.Pointer.Capture(CanvasViewport.InteractionSurface);
                _pathClosureTargetActive = false;
                RedrawShapes();
            }
            e.Handled = true;
            return;
        }

        if (_pathNodeEditing != null)
        {
            ActivateVectorGroupPathAt(screenPoint);
            var target = ResolvePathTarget(screenPoint);
            ClearPathInsertionPreview();
            (Guid SegmentId, BezierControlKind Kind)? control = target.Control is { } kind ? (target.Segment!.Id, kind) : null;
            if (control is { } controlHit && _pathSegmentEditing != null)
            {
                _pathSegmentEditing.BeginControlDrag(controlHit.Kind, new Point(position.X, position.Y));
                BeginInteractionHistory("Modifier une poignée Bézier", new[] { (IShape)_pathNodeEditing.Path });
                _hoveredBezierControl = controlHit; _bezierControlPointer = e.Pointer; _bezierControlDragChanged = false;
                e.Pointer.Capture(CanvasViewport.InteractionSurface); RefreshEditedPathVisual(); e.Handled = true; return;
            }
            var nodeId = target.NodeId;
            if (nodeId is { } id)
            {
                _pathSegmentEditing?.Select(null);
                var additive = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
                _pathNodeEditing.Select(id, additive);
                if (e.ClickCount >= 2 && IsFreePathEndpoint(id))
                {
                    BeginPathExtension(id);
                    e.Handled = true;
                    return;
                }
                if (_pathNodeEditing.SelectedNodeIds.Contains(id))
                {
                    _pathNodeEditing.BeginDrag(new Point(position.X, position.Y),
                        null);
                    BeginInteractionHistory("Déplacer un nœud", new[] { (IShape)_pathNodeEditing.Path });
                    _pathNodePointer = e.Pointer;
                    _pathNodeDragChanged = false;
                    e.Pointer.Capture(CanvasViewport.InteractionSurface);
                }
                RefreshEditedPathVisual(); e.Handled = true; return;
            }
            if (target.Segment is { } activeSegment && target.Control == null)
            {
                var segmentId = activeSegment.Id;
                _pathNodeEditing.ClearSelection();
                _pathSegmentEditing?.Select(segmentId); UpdatePathNodeContextMode();
                if (CanInsertPathNodes && target.ShouldInsert(e.ClickCount))
                {
                    if (!RecordPathMutation("Ajouter un nœud", _pathNodeEditing.Path,
                        () => InsertPathNodeAtPointer(segmentId, new Point(position.X, position.Y)))) { e.Handled = true; return; }
                    _viewModel?.Document.NotifyModified(); _objectBrowser?.RefreshShape((IShape)_pathNodeEditing.Path); _shapeProperties?.Refresh();
                }
                RefreshEditedPathVisual(); e.Handled = true; return;
            }
            BeginNodeSelection(e, position, GetShapeAtPosition(position));
            return;
        }
        var selectedShapes = _selectionService.GetSelectedShapes();
        var transformShapes = EffectiveTransformShapes(selectedShapes);
        var linkedTransforms = HasLinkedCompanions(selectedShapes);
        var handle = exitedPathEditing
            ? TransformationHandleKind.None
            : CanvasViewport.HitTestTransformationHandle(screenPoint);
        if (!linkedTransforms && TryBeginDynamicArrayHandle(e, handle, new(position.X, position.Y))) return;
        if (TryBeginAffineHandle(e, handle, new(position.X, position.Y))) return;
        if (handle != TransformationHandleKind.None && !CanTransformLinked(selectedShapes, HandleOperation(handle) | (transformShapes.Count >= 2 && handle != TransformationHandleKind.GroupRotationPivot ? ShapeEditingLocks.Position : ShapeEditingLocks.None), explain: true)) { e.Handled = true; return; }
        if (transformShapes.Count >= 2 && handle == TransformationHandleKind.GroupRotationPivot)
        {
            _groupPivotDragInteraction = new GroupPivotDragInteraction(_groupTransformationState);
            BeginInteractionHistory("Déplacer le pivot", transformShapes);
            BeginGroupTransformationCapture(e, handle);
            return;
        }
        if (transformShapes.Count >= 2 && handle == TransformationHandleKind.Rotation &&
            _groupTransformationState.RotationPivot is { } groupPivot)
        {
            _groupRotationInteraction = GroupRotationInteraction.Begin(transformShapes, groupPivot,
                new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y), linkedTransforms);
            BeginInteractionHistory("Pivoter", transformShapes);
            BeginGroupTransformationCapture(e, handle);
            _lastTransformationPointerWorld = new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y);
            return;
        }
        if (GroupResizeInteraction.CanResize(transformShapes, handle))
        {
            _groupResizeInteraction = GroupResizeInteraction.Begin(
                transformShapes, handle, new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y),
                _shapeProperties?.IsAspectRatioLocked ?? true, linkedTransforms);
            BeginInteractionHistory("Redimensionner", transformShapes);
            _resizePointer = e.Pointer;
            _activeTransformationChanged = false;
            _lastTransformationPointerWorld = new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y);
            CanvasViewport.SetTransformationFeedback(null);
            CanvasViewport.IsTransformationInteractionActive = true;
            CanvasViewport.ActiveTransformationHandle = handle;
            CanvasViewport.SetSnapFeedback(null);
            CanvasViewport.SetSmartGuideFeedback(null);
            BeginResizePreview();
            e.Pointer.Capture(CanvasViewport.InteractionSurface);
            e.Handled = true;
            return;
        }
        var singleTransformShape = linkedTransforms ? (transformShapes.Count == 1 ? transformShapes[0] : null)
            : selectedShapes.Count == 1 ? selectedShapes[0] : null;
        if (singleTransformShape != null && TransformationDragInteraction.CanBegin(singleTransformShape, handle))
        {
            _resizeInteraction = TransformationDragInteraction.Begin(
                singleTransformShape,
                handle,
                TransformationPointer(singleTransformShape, new(position.X, position.Y)),
                _editingPreferences.LineAngularConstraint,
                _shapeProperties?.IsAspectRatioLocked ?? true,
                MeasureTextRenderBounds);
            var preservePosition = (ShapeEditPolicy.EffectiveLocks(_viewModel?.Document, singleTransformShape) & ShapeEditingLocks.Position) != 0;
            if (_resizeInteraction is ShapeResizeInteraction resize) resize.PreservePosition = preservePosition;
            if (_resizeInteraction is ShapeRotationInteraction rotate) rotate.PreservePosition = preservePosition;
            BeginInteractionHistory(handle == TransformationHandleKind.Rotation ? "Pivoter" : "Redimensionner", [singleTransformShape]);
            _resizePointer = e.Pointer;
            _activeTransformationChanged = false;
            _lastTransformationPointerWorld = new OpenDarkLivery.Candidate.Core.Point(position.X, position.Y);
            CanvasViewport.SetTransformationFeedback(null);
            CanvasViewport.IsTransformationInteractionActive = true;
            CanvasViewport.ActiveTransformationHandle = handle;
            if (_resizeInteraction is ShapeResizeInteraction) BeginResizePreview();
            e.Pointer.Capture(CanvasViewport.InteractionSurface);
            e.Handled = true;
            return;
        }
        if (handle != TransformationHandleKind.None)
        {
            e.Handled = true;
            return;
        }
        var clickedShape = GetShapeAtPosition(position);
        if (clickedShape == null && !_isCtrlPressed && e.ClickCount == 1 && selectedShapes.Count == 1 &&
            (selectedShapes[0] is IGroupShape || selectedShapes[0] is not ITextShape && _viewModel?.Document is Document { Livery: not null }) &&
            IsArtworkNodeInteractive(selectedShapes[0]) && CanEditSelection(ShapeEditingLocks.Position) &&
            CanvasViewport.IsInsideTransformationFrame(screenPoint))clickedShape=selectedShapes[0];
        if (clickedShape != null)clickedShape=ResolveGroupSelectionTarget(clickedShape);

        if (e.ClickCount >= 2 && clickedShape is DynamicArrayShape array && !IsEffectivelyLocked(array))
        {
            EnterGroup(array); _selectionService.Select(array.Source); _selectedShapes = _selectionService.GetSelectedShapes().ToList();
            UpdateSelectionUI(); RedrawShapes(); e.Handled = true; return;
        }
        if (clickedShape == null && _groupEditPath.LastOrDefault() is DynamicArrayShape)
        {
            ExitGroup(); e.Handled = true; return;
        }

        if (clickedShape != null)
        {
            _textTool.ExitForCanvasTarget(clickedShape);
            if(e.ClickCount>=2&&clickedShape is ImageShape clickedImage)
            {
                _selectionService.Select(clickedImage);_selectedShapes=new(){clickedImage};UpdateSelectionUI();
                if (_viewModel?.Document is Document { LayeredSource: not null })
                    CreationHint("Cet élément est rasterisé. Son contenu ne peut pas être modifié avec l’outil Texte.");
                if(CanImageProperties()){_ =EditSelectedImageAsync();e.Handled=true;return;}
            }
            if (e.ClickCount >= 2 && clickedShape is ITextShape editableText && CanEditShape(editableText, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions))
            {
                _selectionService.Select((IShape)editableText);
                _selectedShapes = new List<IShape> { (IShape)editableText };
                UpdateSelectionUI();
                RedrawShapes();
                BeginInlineTextEditing(editableText, selectAll: false);
                UpdateLayout();
                SelectInlineAtPointer(e);
                e.Handled = true;
                return;
            }
            if (e.ClickCount >= 2 && clickedShape is not IGroupShape && HasEditablePath(clickedShape) && CanEditShape(clickedShape, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position))
            {
                BeginObjectPathEditing(clickedShape);
                e.Handled = true; return;
            }
            // Both fills and graphic effects replace individual canvas controls.
            if ((_showingCanvasComposite && IsArtworkNodeInteractive(clickedShape)) ||
                _pointerVisuals.ContainsKey(clickedShape) || clickedShape is IGroupShape group &&
                GroupHierarchy.RenderLeaves(group).Any(_pointerVisuals.ContainsKey))
            {
                var sameSelection = !_isCtrlPressed && _selectionService.IsSelected(clickedShape) && !exitedPathEditing;
                var toggleTransformMode = !_isCtrlPressed && ReferenceEquals(_lastTransformBodyClick, clickedShape) && _selectionService.IsSelected(clickedShape);
                if (_isCtrlPressed)
                {
                    _selectionService.Toggle(clickedShape);
                }
                else if (!_selectionService.IsSelected(clickedShape))
                {
                    _selectionService.ReplaceSelection(new[] { clickedShape });
                }
                _pendingSingleSelection = clickedShape is ITypedPathShape && !_isCtrlPressed && _selectionService.GetSelectionCount() > 1
                    && _selectionService.IsSelected(clickedShape);

                _selectedShapes.Clear();
                _selectedShapes.AddRange(_selectionService.GetSelectedShapes());
                if (_selectionService.IsSelected(clickedShape) && CanEditSelection(ShapeEditingLocks.Position))
                {
                    _pendingTransformToggle = toggleTransformMode;
                    _pendingDragShape = clickedShape;
                    _pendingDragWorld = position;
                    _pendingDragScreen = screenPoint;
                    _dragPointer = e.Pointer;
                    e.Pointer.Capture(CanvasViewport.InteractionSurface);
                }

                if (!_pendingSingleSelection)
                {
                    if(!sameSelection)UpdateSelectionUI();
                    RefreshPointerSelectionVisuals();
                }
                e.Handled = true;
            }
        }
        else
        {
            _textTool.ExitForCanvasTarget(null);
            if (_groupEditPath.Count > 0)
            {
                ExitGroup(); e.Handled = true; return;
            }
            _isSelecting = true;
            _isSelectionAdditive = _isCtrlPressed;
            _selectionStart = position;
            _selectionStartScreen = screenPoint;
            _selectionPreview.Clear();
            _selectionPointer = e.Pointer;
            e.Pointer.Capture(CanvasViewport.InteractionSurface);
        }
    }

    private void BeginGroupTransformationCapture(PointerPressedEventArgs e, TransformationHandleKind handle)
    {
        _activeTransformationChanged = false;
        _lastTransformationPointerWorld = null;
        CanvasViewport.SetTransformationFeedback(null);
        _resizePointer = e.Pointer;
        CanvasViewport.IsTransformationInteractionActive = true;
        CanvasViewport.ActiveTransformationHandle = handle;
        CanvasViewport.SetSnapFeedback(null);
        CanvasViewport.SetSmartGuideFeedback(null);
        e.Pointer.Capture(CanvasViewport.InteractionSurface);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if(_drag9!=null){Move9(e,true);return;}
        if (ReleaseRasterPointer(e)) return;
        if(_cropImage!=null){ImageCropRelease(e);return;}
        if (_smartCutActive) { SmartCutRelease(e); return; }
        ClearPathInsertionPreview();
        using var overlayUpdate = _pathNodeEditing != null ? CanvasViewport.DeferTransformationOverlay() : null;
        using var pathUpdate = _pathNodeEditing != null ? BeginPropertyUpdate(PropertyUpdateKind.Geometry) : null;
        if (_pathNodeEditing != null && (_pathNodeDragChanged || _bezierControlDragChanged))
            _propertyUpdatedShapes.Add(PathEditOwner(_pathNodeEditing.Path));
        using var timing = InteractionPerformance.Measure("Pointer.Released");
        CompletePointerRelease(sender, e);
        // Selection notifications occur while capture is still active. Refresh tool availability
        // after the gesture ends, so Mesure is immediately usable on the retained selection.
        UpdateShellContext();
    }

    private void CompletePointerRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (ReleaseDragCreation(e)) return;
        if (_nodeSelectionPointer != null) { UpdateNodeSelection(e); EndNodeSelection(false); e.Handled = true; return; }
        if (FinishTextPathPointer(e, false)) return;
        if (_measurement.IsActive) { e.Handled=true;return; }
        if (ReleasePaintMaskPointer(e) || ReleaseColorPointer(e)) return;
        if (_symmetryActive) { ReleaseSymmetryPointer(e); return; }
        if (_pathCreation?.IsGestureActive == true && e.Pointer == _pathCreationPointer)
        {
            var threshold = 4 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
            _pathCreation.CommitGesture(threshold);
            _pathCreationPointer = null;
            e.Pointer.Capture(null);
            CanvasViewport.SetTransformationFeedback(null);
            CanvasViewport.SetSnapFeedback(null);
            RedrawShapes();
            e.Handled = true;
            return;
        }
        if (_pathSegmentEditing?.IsDragging == true)
        {
            _pathSegmentEditing.EndControlDrag();
            if (_bezierControlDragChanged) _viewModel?.Document.NotifyModified();
            if (_bezierControlDragChanged) CommitInteractionHistory(); else CancelInteractionHistory();
            _bezierControlDragChanged = false; _bezierControlPointer = null;
            CanvasViewport.SetTransformationFeedback(null); e.Pointer.Capture(null);
            RefreshEditedPathVisual(); e.Handled = true; return;
        }
        if (_pathNodeEditing?.IsDragging == true)
        {
            CanvasViewport.SetSmartGuideFeedback(null);
            _pathNodeEditing.EndDrag();
            if (_pathNodeDragChanged) _viewModel?.Document.NotifyModified();
            if (_pathNodeDragChanged) CommitInteractionHistory(); else CancelInteractionHistory();
            _pathNodeDragChanged = false;
            _pathNodePointer = null;
            CanvasViewport.SetTransformationFeedback(null);
            e.Pointer.Capture(null);
            RefreshEditedPathVisual(); e.Handled = true; return;
        }
        if (FinishResizePreview(_resizePointer)) { e.Handled = true; return; }
        if (HasAffineGesture || _resizeInteraction != null || _groupResizeInteraction != null ||
            _groupRotationInteraction != null || _groupPivotDragInteraction != null)
        {
            var resizePointer = _resizePointer;
            CommitResizePreview();
            var changed = _activeTransformationChanged;
            EndResizeInteraction();
            if (changed) _viewModel?.Document.NotifyModified();
            if (changed) CommitInteractionHistory(); else CancelInteractionHistory();
            resizePointer?.Capture(null);
            RedrawShapes();
            e.Handled = true;
            return;
        }

        if (_pendingDragShape != null)
        {
            if (_pendingSingleSelection)
            {
                _selectionService.ReplaceSelection(new[] { _pendingDragShape });
                _selectedShapes = _selectionService.GetSelectedShapes().ToList();
                UpdateSelectionUI();
                RefreshPointerSelectionVisuals();
            }
            else CompleteTransformModeClick();
            _pendingSingleSelection = false;
            _pendingDragShape = null;
            _dragPointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_groupDrag.IsActive)
        {
            using var update = BeginPropertyUpdate(CanFinishDenseTranslation?PropertyUpdateKind.Translation:PropertyUpdateKind.Geometry);
            using var browser = _objectBrowser?.DeferRefresh();
            using var geometryReads = new PathGeometryCache.ReadScope();
            _groupDrag.CommitTranslation();
            var changed = _groupDrag.HasChanged;
            _groupDrag.End();
            ClearTranslationVisuals();
            EndDenseDrag(redraw:!changed);
            if (changed) _viewModel?.Document.NotifyModified();
            if (changed) CommitInteractionHistory(); else CancelInteractionHistory();
            _snapTargetBounds = Array.Empty<ShapeBounds>();
            ClearDragGuideReferences();
            _smartGuideTargetBounds = Array.Empty<ShapeBounds>();
            _snapTargetAnchors = Array.Empty<SnapAnchor>();
            _snapAnchorTargets=null;
            CanvasViewport.SetSnapFeedback(null);
            CanvasViewport.SetSmartGuideFeedback(null);
            _dragPointer = null;
            CanvasViewport.SetContextualInteraction(ContextualInteraction.Selection);
            e.Pointer.Capture(null);
            if (!changed) RefreshPointerSelectionVisuals();
            UpdateShapeCount();
            return;
        }

        if (!_isSelecting || DrawingCanvas == null)
            return;

        var screenPosition = e.GetPosition(CanvasViewport.InteractionSurface);
        var position = GetWorldPointerPosition(e);
        UpdateSelectionGesture(screenPosition, position);
        if (_selectionRect == null)
        {
            if (EditingInteractionMetrics.ShouldClearSelectionOnEmptyRelease(
                    isSelectionDrag: false,
                    additive: _isSelectionAdditive))
                _selectionService.DeselectAll();
        }
        else
        {
            _selectionPreview.Apply(_selectionService, _isSelectionAdditive);
        }

        _selectedShapes.Clear();
        _selectedShapes.AddRange(_selectionService.GetSelectedShapes());

        if (_selectionRect != null)
        {
            DrawingCanvas.Children.Remove(_selectionRect);
        }
        _selectionRect = null;
        _isSelecting = false;
        _isSelectionAdditive = false;
        _selectionPointer = null;
        e.Pointer.Capture(null);

        UpdateSelectionUI();
        RefreshPointerSelectionVisuals();
    }

    private void UpdateSelectionGesture(Avalonia.Point screenPosition, Avalonia.Point worldPosition)
    {
        if (_selectionRect == null && !EditingInteractionMetrics.IsSelectionDrag(
                screenPosition.X - _selectionStartScreen.X,
                screenPosition.Y - _selectionStartScreen.Y))
        {
            return;
        }

        if (_selectionRect == null)
            CreateSelectionRectangle();

        UpdateSelectionPreview(screenPosition);
    }

    private void CreateSelectionRectangle()
    {
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        _selectionRect = new Rectangle
        {
            Opacity = _editingPreferences.EditingGuides.ShowSelectionFrame ? 1 : 0,
            Stroke = Brushes.DodgerBlue,
            StrokeThickness = EditingInteractionMetrics.ToWorldUnits(
                EditingInteractionMetrics.SelectionRectangleStrokeScreenPx,
                scale),
            Fill = new SolidColorBrush(Color.FromArgb(60, 30, 144, 255)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(_selectionRect, _selectionStart.X);
        Canvas.SetTop(_selectionRect, _selectionStart.Y);
        DrawingCanvas.Children.Add(_selectionRect);
    }

    private void UpdateSelectionPreview(Avalonia.Point screenPosition)
    {
        if (_selectionRect == null || DrawingCanvas == null || _viewModel == null)
            return;

        var coordinates = SelectionDragCoordinates.Calculate(
            CanvasViewport.ViewportState,
            _selectionStartScreen,
            screenPosition);
        var x = coordinates.WorldBounds.X;
        var y = coordinates.WorldBounds.Y;
        var width = coordinates.WorldBounds.Width;
        var height = coordinates.WorldBounds.Height;
        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = width;
        _selectionRect.Height = height;
        var worldMargin = EditingInteractionMetrics.ToWorldUnits(
            EditingInteractionMetrics.SelectionPreviewToleranceScreenPx,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        _selectionPreview.SetCandidates(_pointerRoots.Query(new ShapeBounds(
            x-worldMargin, y-worldMargin, x+width+worldMargin, y+height+worldMargin))
            .OrderBy(entry => entry.Order).Select(entry => entry.Shape));
        UpdatePreviewVisuals();
    }

    private void UpdatePreviewVisuals()
    {
        using var timing = InteractionPerformance.Measure("Selection.VisualState");
        if (DrawingCanvas == null)
            return;
        foreach (var control in DrawingCanvas.Children.SelectMany(c => c.GetVisualDescendants().OfType<Control>().Prepend(c)))
        {
            if (control.Tag is IShape shape)
                ApplyPreviewVisualState(control, shape);
        }
    }

    private void ApplyPreviewVisualState(Control control, IShape shape)
    {
        if(control is ProjectedCanvas)return; // The painted child already carries the object's opacity.
        var isPreview = _selectionPreview.Contains(shape);
        if (control is ShadowPresenter { Child: Control shadowSource } shadowPresenter)
        {
            ApplyPreviewVisualState(shadowSource, shape);
            shadowSource.Opacity = 0;
            shadowPresenter.SetVisualOpacity(ShapeVisualOpacity(shape, isPreview));
            shadowPresenter.InvalidateMeasure();
            return;
        }
        var opacity = ShapeVisualOpacity(shape, isPreview);
        if (control is DocumentImageControl image && shape is ImageShape { ArtworkBlend: not null })
        {
            // Apply source opacity before blending with the backdrop. A visual opacity
            // may isolate the image in a surface that has no access to lower layers.
            control.Opacity = 1;
            image.SetPaintOpacity(opacity);
        }
        else control.Opacity = opacity;
        if (control is Avalonia.Controls.Shapes.Shape visualShape)
        {
            // Document ink stays in world millimetres. The canvas transform applies
            // zoom; screen-space selection metrics belong to the overlays only.
            visualShape.StrokeThickness = shape.VisualStyle.Stroke.Width;
        }
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if(_drag9!=null){_drag9.RestoreParameters(_prior9!);_drag9=null;RedrawShapes();}
        if (_rasterPointer == e.Pointer) { CancelRasterGesture(); CanvasViewport.RefreshPaintOverlay(); return; }
        if (_paintMaskPointer == e.Pointer)
        {
            _paintMaskPointer = null;
            _paintPoints.Clear();
            CanvasViewport.RefreshPaintOverlay();
            return;
        }
        if (_creationPointer == e.Pointer) { CancelDragCreation(); return; }
        if (_nodeSelectionPointer != null) { EndNodeSelection(true); return; }
        if(_cropImage!=null){_cropPointer=null;_cropHandle=-1;_cropStart=null;return;}
        if (_smartCutDrawPointer != null)
        { CancelSmartCutDraft(); }
        _pendingDragShape = null;
        _pendingSingleSelection = false;
        _pendingTransformToggle = false;
        if (!_groupDrag.IsActive) _dragPointer = null;
        CancelTextPathPointer();
        if(_glassPointer!=null){CancelGlassInteraction();RedrawShapes();}
        if (_gradientDrag != null) { _gradientDrag.Cancel(); _gradientDrag = null; _gradientPointer = null; _shapeProperties?.Refresh(); RedrawShapes(); }
        if (_pathCreation?.IsGestureActive == true)
        {
            _pathCreation.CancelGesture();
            _pathCreationPointer = null;
            CanvasViewport.SetTransformationFeedback(null);
            CanvasViewport.SetSnapFeedback(null);
            RedrawShapes();
        }
        if (FinishResizePreview(null)) return;
        var transformed = HasAffineGesture || _resizeInteraction != null || _groupResizeInteraction != null ||
            _groupRotationInteraction != null || _groupPivotDragInteraction != null;
        CommitResizePreview();
        var changed = _activeTransformationChanged;
        EndResizeInteraction();
        if (transformed && changed) { _viewModel?.Document.NotifyModified(); CommitInteractionHistory(); }
        else if (transformed) CancelInteractionHistory();
        if (_isSelecting)
            CancelSelectionPreview();
        if (_groupDrag.IsActive)
        {
            using var update = BeginPropertyUpdate(CanFinishDenseTranslation?PropertyUpdateKind.Translation:PropertyUpdateKind.Geometry);
            using var browser = _objectBrowser?.DeferRefresh();
            _groupDrag.CommitTranslation();
            var dragChanged = _groupDrag.HasChanged;
            _groupDrag.Cancel();
            ClearTranslationVisuals();
            EndDenseDrag(redraw:!dragChanged);
            if (dragChanged) { _viewModel?.Document.NotifyModified(); CommitInteractionHistory(); }
            else CancelInteractionHistory();
            _snapTargetBounds = Array.Empty<ShapeBounds>();
            ClearDragGuideReferences();
            _smartGuideTargetBounds = Array.Empty<ShapeBounds>();
            _snapTargetAnchors = Array.Empty<SnapAnchor>();
            _snapAnchorTargets=null;
            CanvasViewport.SetSnapFeedback(null);
            CanvasViewport.SetSmartGuideFeedback(null);
            _dragPointer = null;
        }
        if (_pathNodeEditing?.IsDragging == true)
        {
            _pathNodeEditing.EndDrag();
            CanvasViewport.SetTransformationFeedback(null);
            CanvasViewport.SetSmartGuideFeedback(null);
            if (_pathNodeDragChanged) _viewModel?.Document.NotifyModified();
            if (_pathNodeDragChanged) CommitInteractionHistory(); else CancelInteractionHistory();
            _pathNodePointer = null;
            _pathNodeDragChanged = false;
            RedrawShapes();
        }
        if (_pathSegmentEditing?.IsDragging == true)
        {
            _pathSegmentEditing.EndControlDrag();
            if (_bezierControlDragChanged) _viewModel?.Document.NotifyModified();
            if (_bezierControlDragChanged) CommitInteractionHistory(); else CancelInteractionHistory();
            _bezierControlPointer = null; _bezierControlDragChanged = false;
            CanvasViewport.SetTransformationFeedback(null); RedrawShapes();
        }
    }

    private void CancelSelectionPreview()
    {
        var pointer = _selectionPointer;
        _selectionPointer = null;
        if (DrawingCanvas != null && _selectionRect != null)
            DrawingCanvas.Children.Remove(_selectionRect);
        _selectionRect = null;
        _isSelecting = false;
        _isSelectionAdditive = false;
        _selectionPreview.Clear();
        UpdatePreviewVisuals();
        pointer?.Capture(null);
    }

    // ============================================
    // GET SHAPE AT POSITION
    // ============================================

    private IShape? GetShapeAtPosition(Avalonia.Point position)
    {
        if(_pointerIndexDeferred)PublishPointerIndex(force:true);
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.GetShapeAtPosition");
        if (_viewModel == null)
            return null;

        var worldTolerance = EditingInteractionMetrics.ToWorldUnits(
            EditingInteractionMetrics.ScreenHitTolerancePx, CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        var world = new Point(position.X, position.Y);
        var area = new ShapeBounds(world.X-worldTolerance, world.Y-worldTolerance,
            world.X+worldTolerance, world.Y+worldTolerance);
        IShape? protectedHit = null;
        foreach (var candidate in _pointerLeaves.Query(area).OrderByDescending(entry => entry.Order))
        {
            if (!HitPointerCandidate(candidate.Shape, world, worldTolerance)) continue;
            var target = ResolveGroupSelectionTarget(candidate.Shape);
            if (_viewModel.Document is not Document { Livery: not null } || !IsEffectivelyLocked(target)) return target;
            // A click on a locked letter must not start a drag on the artwork below.
            if (candidate.Shape is ITextShape && ShapeHitTester.HitTest(candidate.Shape, world, 0)) return target;
            protectedHit ??= target;
        }
        return protectedHit;
    }

    private IReadOnlyList<IShape> CurrentLevelShapes()
    {
        TrimGroupEditPathToDocument();
        if (_viewModel == null) return Array.Empty<IShape>();
        if (_groupEditPath.Any(group => !group.IsVisible)) return Array.Empty<IShape>();
        return (_groupEditPath.Count == 0 ? _viewModel.GetTopLevelShapes() : _groupEditPath[^1].Children)
            .Where(IsArtworkNodeInteractive).ToArray();
    }

    private bool IsEffectivelyLocked(IShape shape)
    {
        if (shape.IsLocked || _groupEditPath.Any(group => group.IsLocked)) return true;
        return _viewModel != null && DocumentHierarchyLocator.Find(_viewModel.Document, shape)?.IsEffectivelyLocked == true;
    }

    private void EnterGroup(IGroupShape group)
    {
        if(_viewModel==null||IsEffectivelyLocked(group)||IsFinalizedVectorComposition(group)||DocumentHierarchyLocator.Find(_viewModel.Document,group)==null)return;
        // A nearest nested group can be entered directly. Keep its ancestry
        // only as the existing context path, without selecting the root.
        var path=new Stack<IGroupShape>();
        for(IGroupShape? current=group;current!=null;current=AffineGeometry.Parent(current))path.Push(current);
        _groupEditPath.Clear();
        _groupEditPath.AddRange(path);
        _selectionService.DeselectAll();
        _selectedShapes.Clear();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private void ExitGroup()
    {
        if (_groupEditPath.Count == 0) return;
        var group = _groupEditPath[^1];
        _groupEditPath.RemoveAt(_groupEditPath.Count - 1);
        _selectionService.Select(group);
        _selectedShapes = _selectionService.GetSelectedShapes().ToList();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private IShape? GetShapeFromControl(Control control)
    {
        return control.Tag as IShape;
    }

    private Avalonia.Rect GetShapeBounds(IShape shape, double margin = 5)
    {
        if (shape == null)
            return new Avalonia.Rect();
        if (shape is IGroupShape or ImageShape)
        {
            var groupBounds = shape.GetWorldBounds();
            return new Avalonia.Rect(groupBounds.MinX - margin, groupBounds.MinY - margin,
                groupBounds.Width + margin * 2, groupBounds.Height + margin * 2);
        }
        if (shape.Points.Count == 0) return new Avalonia.Rect();

        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

        foreach (var p in shape.Points)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        if (minX == double.MaxValue)
            return new Avalonia.Rect();

        return new Avalonia.Rect(
            minX - margin,
            minY - margin,
            (maxX - minX) + margin * 2,
            (maxY - minY) + margin * 2
        );
    }

    private void DeselectAll()
    {
        foreach (var shape in _selectedShapes)
        {
            shape.IsSelected = false;
        }
        _selectedShapes.Clear();
    }

    private void SelectAll()
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.SelectAll");
        using var hierarchy = new DocumentHierarchyReadScope();
        if (_viewModel == null) return;

        _selectionService.ReplaceSelection(_selectedShapes.Concat(CurrentLevelShapes()));

        _selectedShapes.Clear();
        _selectedShapes.AddRange(_selectionService.GetSelectedShapes());

        UpdateSelectionUI();
        RefreshPointerSelectionVisuals();
    }

    private async void DeleteSelected()
    {
        if (_pathNodeEditing != null)
        {
            DeleteSelectedPathNodes();
            return;
        }
        var selectedShapes = _selectionService.GetSelectedShapes().ToList();
        selectedShapes = selectedShapes.Select(s => AffineGeometry.Parent(s) is DynamicArrayShape array ? (IShape)array : s).Distinct().ToList();
        if (DrawingCanvas == null || _viewModel == null || selectedShapes.Count == 0) return;
        selectedShapes = selectedShapes.Where(shape => CanEditShape(shape, ShapeEditingLocks.None)).ToList();
        if (selectedShapes.Count == 0) return;

        if (_viewModel.Document is Document { Livery: { } team } && HasTeamChanges(team, selectedShapes))
        {
            await ShowMessage("Objet personnalisé", "Suppression annulée. Dissociez les variantes concernées pour garder leur décoration ou réinitialisez les écarts de cet objet.");
            return;
        }
        if (selectedShapes.SelectMany(GroupHierarchy.Nodes).Any(s => s is LinkedCloneShape || LinkedCloneService.HasClones(_viewModel.Document, s)))
        {
            var choice = selectedShapes.SelectMany(GroupHierarchy.Nodes).Any(s => s is not LinkedCloneShape && LinkedCloneService.HasClones(_viewModel.Document, s))
                ? await ChooseCloneDeletionAsync() : CloneSourceDeletion.DeleteClones;
            if (!LinkedCloneService.Delete(_viewModel.Document, selectedShapes, choice, SelectHistoryShapes)) return;
        }
        else _viewModel.DeleteShapes(selectedShapes, SelectHistoryShapes);
        _objectBrowser?.RefreshTree();
        _selectionService.DeselectAll();
        _selectedShapes.Clear();
        TrimGroupEditPathToDocument();
        UpdateSelectionUI();
        UpdateShapeCount();
        UpdateRecentShapes();
        RedrawShapes();
    }

    private async void DeleteSelectedPathNodes()
    {
        if (!CanDeletePathNodes) return;
        if (_pathNodeEditing == null) return;
        var plan=_compositePathEditing==null?PathNodeDeletionPlan.Prepare(_pathNodeEditing.Path,_pathNodeEditing.SelectedNodeIds):null;
        if(plan?.RequiresConfirmation==true)
        {
            plan=await ReviewNodeDeletion(plan,_pathNodeEditing);
            if(plan==null)return;
        }
        if(plan?.DeletesObject==true)
        {
            var owner=PathEditOwner(_pathNodeEditing.Path);
            ExitPathEditing();_selectionService.ReplaceSelection(new[]{owner});
            DeleteSelected();return;
        }
        PathNodeRemovalResult result = plan?.Result??default;
        if(plan==null||result.Removed)
        {
            if (!RecordPathMutation(_pathNodeEditing.SelectedNodeIds.Count > 1 ? "Supprimer les nœuds" : "Supprimer un nœud", _pathNodeEditing.Path, () =>
                {if(plan!=null)plan.Apply!();else result=_compositePathEditing!.RemoveNodes(_pathNodeEditing.SelectedNodeIds);})) return;
        }
        if(result.Removed)_pathNodeEditing.ClearSelection();
        if (!result.Removed)
        {
            var contour=result.ContourIndex is {} index?$"Contour {index} : ":"";
            if(result.Detail!=null){_ = ShowMessage("Suppression impossible",contour+result.Detail);return;}
            if (result.Failure == PathNodeRemovalFailure.ReconstructionErrorExceeded && result.MaximumErrorMm is { } error)
                _ = ShowMessage("Suppression impossible",
                    $"{contour}la reconstruction déformerait le tracé de {error:0.00} mm.");
            else if (result.Failure == PathNodeRemovalFailure.InvalidSelection)
                _ = ShowMessage("Suppression impossible",
                    contour+"La suppression partielle ne conserve pas un contour valide. Conservez au moins trois nœuds par contour fermé et deux par tracé ouvert, ou sélectionnez tout le contour.");
            else
                _ = ShowMessage("Suppression impossible", "Les segments sélectionnés ne peuvent pas être reconstruits sans déformer le tracé.");
            return;
        }
        _pathSegmentEditing?.Select(null);
        _hoveredBezierControl = null;
        _hoveredPathNodeId = null;
        ClearPathInsertionPreview();
        CanvasViewport.SetTransformationFeedback(null);
        CanvasViewport.SetSnapFeedback(null);
        _viewModel?.Document.NotifyModified();
        _objectBrowser?.RefreshShape((IShape)_pathNodeEditing.Path);
        _shapeProperties?.Refresh();
        UpdatePathNodeContextMode();
        RedrawShapes();
    }

    private void ToggleEditedPathClosed()
    {
        if (!CanChangePathTopology) return;
        if (_pathNodeEditing == null) return;
        if (!RecordPathMutation("Ouvrir ou fermer le tracé", _pathNodeEditing.Path, _pathNodeEditing.ToggleClosed)) return;
        _viewModel?.Document.NotifyModified();
        _objectBrowser?.RefreshShape((IShape)_pathNodeEditing.Path);
        _shapeProperties?.Refresh();
        UpdatePathNodeContextMode();
        RedrawShapes();
    }

    private void BeginPathExtensionFromContext()
    {
        if (_pathContextNodeId is { } nodeId) BeginPathExtension(nodeId);
    }

    private async void ShowPathCornerRadiusDialog()
    {
        if (!CanChangePathTopology) return;
        if (_pathNodeEditing == null || _pathNodeEditing.SelectedNodeIds.Count == 0) return;
        var input = new NumericUpDown { Minimum = 0, Maximum = 10000, Increment = 0.5m,
            Value = (decimal)_pathNodeEditing.Path.Nodes.First(n => _pathNodeEditing.SelectedNodeIds.Contains(n.Id)).CornerRadius,
            Width = 140, FormatString = "0.###" };
        var dialog = new Window { Title = "Arrondir l'angle", Width = 320, Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
        var ok = new Button { Content = "Appliquer", IsDefault = true, Margin = new Avalonia.Thickness(4) };
        var cancel = new Button { Content = "Annuler", IsCancel = true, Margin = new Avalonia.Thickness(4) };
        ok.Click += (_, _) => dialog.Close(true); cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 10, Children =
        { WindowUx.Heading("Round.Radius", "Help.Round"), input,
          new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal,
              HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Children = { cancel, ok } } } };
        WindowUx.Prepare(dialog);
        if (await dialog.ShowDialog<bool>(this))
        {
            if (!RecordPathMutation("Arrondir les angles", _pathNodeEditing.Path,
                () => _pathNodeEditing.Path.SetCornerRadius(_pathNodeEditing.SelectedNodeIds, (double)(input.Value ?? 0)))) return;
            _viewModel?.Document.NotifyModified(); _shapeProperties?.Refresh(); RedrawShapes();
        }
    }

    private bool IsFreePathEndpoint(Guid nodeId) => _pathNodeEditing != null && !_pathNodeEditing.Path.IsClosed &&
        (_pathNodeEditing.Path.Nodes[0].Id == nodeId || _pathNodeEditing.Path.Nodes[^1].Id == nodeId);

    private void BeginPathExtension(Guid endpointNodeId)
    {
        if (_pathNodeEditing == null || !IsFreePathEndpoint(endpointNodeId)) return;
        _pathExtension = new PathExtensionInteraction(_pathNodeEditing.Path, endpointNodeId,
            _editingPreferences.LineAngularConstraint);
        _pathContextNodeId = endpointNodeId;
        CanvasViewport.SetTransformationFeedback(null);
        RedrawShapes();
    }

    private void FinishPathExtension()
    {
        if (_pathExtension != null)
        {
            _objectBrowser?.RefreshShape((IShape)_pathExtension.Path);
            _shapeProperties?.Refresh();
        }
        _pathExtension = null;
        _pathClosureTargetActive = false;
        CanvasViewport.SetTransformationFeedback(null);
        UpdatePathNodeContextMode();
        RedrawShapes();
    }

    private void UpdatePathNodeContextMode()
    {
        RefreshSeparateHereCommand();
        if (_pathNodeEditing == null)
        {
            CanvasViewport.SetPathNodeContextMode(false);
            CanvasViewport.SetPathSegmentContextMode(null);
            return;
        }
        var actions = PathNodeContextActions.For(_pathNodeEditing.Path, _pathNodeEditing.SelectedNodeIds.Count, _pathContextNodeId);
        if (!CanChangePathTopology) actions = actions with { CanDeleteNodes=CanDeletePathNodes, CanRoundCorners=false, CanContinuePath=false };
        CanvasViewport.SetPathNodeContextMode(true, actions);
        CanvasViewport.SetPathSegmentContextMode(_pathSegmentEditing?.SelectedSegment?.Kind);
        RefreshCompositePathCommands();
    }

    private void ConvertSelectedPathSegmentToBezier()
    {
        if (!CanConvertPathSegment(PathSegmentKind.Line)) return;
        if (_pathSegmentEditing == null || _pathNodeEditing == null) return;
        if (!RecordPathMutation("Convertir le segment en Bézier", _pathNodeEditing.Path, _pathSegmentEditing.ConvertSelectedToBezier)) return; _viewModel?.Document.NotifyModified();
        _shapeProperties?.Refresh(); UpdatePathNodeContextMode(); RedrawShapes();
    }
    private void ConvertSelectedPathSegmentToLine()
    {
        if (!CanConvertPathSegment(PathSegmentKind.CubicBezier)) return;
        if (_pathSegmentEditing == null || _pathNodeEditing == null) return;
        if (!RecordPathMutation("Convertir le segment en ligne", _pathNodeEditing.Path, _pathSegmentEditing.ConvertSelectedToLine)) return; _viewModel?.Document.NotifyModified();
        _shapeProperties?.Refresh(); UpdatePathNodeContextMode(); RedrawShapes();
    }
    private void InsertNodeOnSelectedPathSegment()
    {
        if (!CanInsertNodeOnSelectedPathSegment()) return;
        if (_pathNodeEditing == null || _pathSegmentEditing?.SelectedSegmentId is not { } segmentId ||
            _pathContextSegmentPoint is not { } point) return;
        var target = ResolvePathTarget(CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(point.X, point.Y)));
        if (!target.CanInsert || target.Segment!.Id != segmentId) return;
        try
        {
            PathNode? node = null;
            if (!RecordPathMutation("Ajouter un nœud", _pathNodeEditing.Path, () => node = InsertPathNodeAtPointer(segmentId, point))) return;
            _pathSegmentEditing.Select(null);
            _pathContextNodeId = node!.Id;
            _pathContextSegmentPoint = null;
            _viewModel?.Document.NotifyModified();
            _objectBrowser?.RefreshShape((IShape)_pathNodeEditing.Path);
            _shapeProperties?.Refresh();
            UpdatePathNodeContextMode();
            RedrawShapes();
        }
        catch (ArgumentOutOfRangeException)
        {
            // A click practically coincident with an endpoint must not create a duplicate node.
        }
    }
    private void SetSelectedPathNodeType(BezierNodeType nodeType)
    {
        if (_pathNodeEditing == null || _pathSegmentEditing == null) return;
        if (!RecordPathMutation("Changer le type de nœud", _pathNodeEditing.Path, () =>
        { foreach (var nodeId in _pathNodeEditing.SelectedNodeIds.ToArray()) _pathSegmentEditing.SetNodeType(nodeId, nodeType); })) return;
        _viewModel?.Document.NotifyModified();
        _shapeProperties?.Refresh();
        UpdatePathNodeContextMode();
        RedrawShapes();
    }

    private void EndResizeInteraction()
    {
        ClearResizePreview();
        if (HasAffineGesture) EndAffineHandle();
        _resizeInteraction = null;
        _groupResizeInteraction = null;
        _groupRotationInteraction = null;
        _groupPivotDragInteraction = null;
        _resizePointer = null;
        CanvasViewport.IsTransformationInteractionActive = false;
        CanvasViewport.ActiveTransformationHandle = TransformationHandleKind.None;
        CanvasViewport.SetTransformationFeedback(null);
        CanvasViewport.SetContextualInteraction(ContextualInteraction.Selection);
        _lastTransformationPointerWorld = null;
        _activeTransformationChanged = false;
    }

    private void BeginInteractionHistory(string name, IEnumerable<IShape> shapes)
    {
        SuspendBooleanEligibility();
        _interactionHistoryName = name;
        _interactionHistoryBefore = ShapeStateCapture.CaptureMany(shapes.Select(PathEditOwner).Distinct());
        _interactionHistorySelection = _selectionService.GetSelectedShapes().ToArray();
    }

    private bool RecordPathMutation(string name, ITypedPathShape path, Action mutation)
    {
        if (!CanEditShape(path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) return false;
        var before = ShapeStateCapture.Capture(PathEditOwner(path));
        try{mutation();_compositePathEditing?.Synchronize();StainedGlassEditing.RefreshOutline(path);}
        catch(Exception exception) when(exception is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {before.Restore();_glassDiagnostic=exception.Message;RefreshGlass();return false;}
        var after = ShapeStateCapture.Capture(PathEditOwner(path));
        try { ValidateDynamicArraySourceEdit(new[] { (IShape)path }); }
        catch (InvalidOperationException) { before.Restore(); ArrayRefusal(); return false; }
        RecordShapeHistory(name, new[] { before }, new[] { after }, coalesce: false);
        return true;
    }

    private void CommitInteractionHistory()
    {
        if (_viewModel == null || _interactionHistoryBefore == null) return;
        try{foreach(var state in _interactionHistoryBefore)StainedGlassEditing.RefreshOutline(state.Shape);}
        catch(Exception exception) when(exception is InvalidOperationException or ArgumentException or BooleanGeometryException)
        {RestoreAndCancelInteractionHistory();_glassDiagnostic=exception.Message;RefreshGlass();return;}
        var after = ShapeStateCapture.CaptureMany(_interactionHistoryBefore.Select(state => state.Shape));
        if (!ShapeStateCapture.Equivalent(_interactionHistoryBefore, after))
            _viewModel.Document.History.Record(ShapeStateCapture.Command(_interactionHistoryName ?? "Modifier",
                _interactionHistoryBefore, after, () => _viewModel.Document.NotifyModified(), select: SelectHistoryShapes,
                selectionBefore: _interactionHistorySelection, selectionAfter: _selectionService.GetSelectedShapes()));
        CancelInteractionHistory();
    }

    private void CancelInteractionHistory()
    {
        _interactionHistoryBefore = null;
        _interactionHistorySelection = null;
        _interactionHistoryName = null;
    }

    private void RestoreAndCancelInteractionHistory()
    {
        if (_interactionHistoryBefore != null)
            foreach (var state in _interactionHistoryBefore) state.Restore();
        CancelInteractionHistory();
    }

    private void DuplicateSelected()
    {
        if (_viewModel == null)
            return;
#if ODL_INTEGRATION_007C
        if (_studio007?.DuplicateSelection()==true)return;
        if (!PreflightArrayDuplication()) return;
#else
        if (!PreflightArrayDuplication()) return;
#endif
        var duplicates = _viewModel.DuplicateShapes(_selectionService.GetSelectedShapes(), SelectHistoryShapes);
        if (duplicates.Count == 0)
            return;
        _selectionService.DeselectAll();
        foreach (var duplicate in duplicates)
            _selectionService.AddToSelection(duplicate);
        _selectedShapes = duplicates.ToList();
        _objectBrowser?.RefreshTree();
        UpdateSelectionUI();
        UpdateShapeCount();
        RedrawShapes();
    }

    private void ResetSelectedShape()
    {
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Count != 1) return;
        if (selected[0] is LinkedCloneShape || !CanEditSelection(ShapeEditingLocks.All)) return;
        _shapeProperties?.EndShearPropertyEdit();
        var before = ShapeStateCapture.Capture(selected[0]);
        ShapeResetService.Reset(selected[0], ShapeResetOperation.Shape);
        RecordShapeHistory(nameof(ShapePropertiesViewModel.ResetShape), new[] { before },
            new[] { ShapeStateCapture.Capture(selected[0]) }, coalesce: false);
        OnShapePropertyChanged(selected[0]);
    }

    private void UpdateSelectionUI()=>UpdateSelectionInformation(refreshCommands:true);

    private void UpdateSelectionInformation(bool refreshCommands)
    {
        if(refreshCommands)RefreshCrewFields();
        using var geometryReads = new PathGeometryCache.ReadScope();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.UpdateSelectionUI");
        using var hierarchy = new DocumentHierarchyReadScope();
        if(refreshCommands)
        {
            RefreshPathDivision();
            RefreshPathSplitCommands();
            UpdateShellContext();
        }
        if (ShapePropertiesView == null) return;

        if (_selectedShapes.Count == 0)
        {
            ShapePropertiesView.SelectionInfoText = "Aucun objet selectionne";
        }
        else if (_selectedShapes.Count == 1)
        {
            var shape = _selectedShapes[0];
            var typeName = shape.Type.ToString();
            var bounds = GetShapeBounds(shape);
            ShapePropertiesView.SelectionInfoText = $"{typeName} - X: {bounds.X:F1}, Y: {bounds.Y:F1}";
        }
        else
        {
            ShapePropertiesView.SelectionInfoText = $"{_selectedShapes.Count} objets selectionnes";
        }
    }

    // ============================================
    // RACCOURCIS CLAVIER
    // ============================================

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CanvasViewport.PickDestination != null) { CancelAxisPick(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _libraryPlacementDrag != null)
        {
            CancelLibraryPlacementDrag();
            e.Handled = true;
            return;
        }
        if (_artworkView == ArtworkView.Variant && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is Key.Z or Key.Y)
        {
            PilotHistory(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            return;
        }
        if (IsFinalArtworkPreview) return;
        if (WorkshopOperation.IsVisible)
        {
#if ODL_STUDIO_3D
            if (e.Key == Key.Escape) { _cancelWorkshopOperation?.Invoke(); e.Handled = true; }
#else
            if (e.Key == Key.Escape) e.Handled = true;
#endif
            return;
        }
        if (WorkshopStart.IsVisible)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.O)
            { OdlLastOperation = OpenProjectAsync(); e.Handled = true; }
            return;
        }
        if (RasterKey(e)) return;
        if (HasWorkOperation && e.Key == Key.Escape && !OperationPaletteDecisionPending)
        { _workCancel?.Invoke(); e.Handled = true; return; }
        if(_vectorSession!=null && e.Key==Key.Escape && e.Source is not TextBox and not NumericUpDown)
        {CancelVectorization();e.Handled=true;return;}
        if(_cropImage!=null&&e.Source is not TextBox and not NumericUpDown)
        {
            if(e.Key==Key.Enter)ApplyImageCrop();
            else if(e.Key==Key.Escape)CancelImageCrop();
            e.Handled=true;return;
        }
        if(_imagePreviewBefore!=null&&e.Key==Key.Escape){EndImagePreview(false);e.Handled=true;return;}
        if (_smartCutActive)
        {
            if (CutUse == CutUsage.Direct && e.Source is not TextBox &&
                (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) && e.Key is Key.Z or Key.Y)
            {
                var historyCommand = e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? "edit.redo" : "edit.undo";
                CancelSmartCut(); UiCommands.TryExecute(historyCommand); e.Handled = true; return;
            }
            if (e.Key == Key.Escape) { EscapeSmartCut(); e.Handled = true; }
            if (e.Key is Key.LeftCtrl or Key.RightCtrl) { SmartCutControl(true); e.Handled = true; }
            if(e.Source is not TextBox&&e.Key is Key.Back or Key.Delete&&_rasterCutSession!=null)
            {RemoveLastRasterCutGesture();e.Handled=true;return;}
            if (e.Key == Key.Enter && e.Source is not TextBox)
            { ApplySmartCut(); e.Handled = true; }
            return;
        }
        if (_repeatCentrePlacement!=null && e.Key==Key.Escape) { _repeatCentrePlacement=null;_arrayPanel?.SetPlacementPending(false);e.Handled=true;return; }
        if (_textPathDrag != null && e.Key == Key.Escape) { CancelTextPathPointer(); e.Handled = true; return; }
        if (MeasurementKey(e, true)) return;
        if(GlassKey(e))return;
        if (e.Key == Key.Escape && (_paintMaskTool != PaintMaskTool.None || _paintDraft != null))
        {
            ResetPaintMaskEdit();
            CreationHint("");
            RedrawShapes();
            e.Handled = true;
            return;
        }
        if (_colorTool != ColorTool.None && e.Key == Key.Escape) { EndColorTool(); _shapeProperties?.Refresh(); RedrawShapes(); e.Handled = true; return; }
        if (_symmetryActive)
        {
            if (e.Key == Key.Escape) { CancelSymmetry(); e.Handled = true; }
            if (e.Key == Key.Enter && e.Source is not TextBox) { ApplySymmetry(); e.Handled = true; }
            return;
        }
        if (_contourActive)
        {
            if (e.Key == Key.Escape) { CancelContourTool(); e.Handled = true; }
            // Let editors and combo boxes process text/navigation, while skipping
            // document keyboard commands for the duration of this preview.
            return;
        }
        if (_booleanActive)
        {
            if (e.Key == Key.Escape) CancelBooleanPreview();
            e.Handled = true;
            return;
        }
        if (_inlineTextEditor?.IsFocused == true)
        {
            if (e.Key == Key.Escape)
            {
                EndInlineTextEditing();
                CanvasViewport.InteractionSurface.Focus();
                e.Handled = true;
            }
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift && HasAffineGesture && _lastTransformationPointerWorld is { } affinePointer)
        { MoveAffineHandle(affinePointer, true); e.Handled = true; return; }
        if (e.Key is Key.LeftShift or Key.RightShift && _lastTransformationPointerWorld is { } shiftPointer &&
            (_groupRotationInteraction != null || _resizeInteraction is ShapeRotationInteraction))
        {
            ApplyActiveRotation(shiftPointer, snap: true);
            RedrawShapes();
        }
        if (e.Key is Key.LeftShift or Key.RightShift && _lastTransformationPointerWorld is { } lineShiftPointer &&
            _resizeInteraction is LineEndpointDragInteraction lineEndpoint)
        {
            lineEndpoint.Apply(lineShiftPointer, constrainToFifteenDegrees: true);
            CanvasViewport.SetTransformationFeedback(lineEndpoint.AngleFeedback);
            _shapeProperties?.Refresh();
            RedrawShapes();
        }
        if (e.Source is TextBox || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (CommandShortcuts.TryGetEditCommand(e.Key, e.KeyModifiers, out var editId))
        { UiCommands.TryExecute(editId); e.Handled = true; return; }
        var commandModifier = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (commandModifier && e.Key == Key.Z)
        {
            UiCommands.TryExecute(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? "edit.redo" : "edit.undo");
            e.Handled = true; return;
        }
        if (commandModifier && e.Key == Key.Y)
        {
            UiCommands.TryExecute("edit.redo"); e.Handled = true; return;
        }
        if (_viewModel != null && LayerShortcutPolicy.TryGetDirection(e.Key, e.KeyModifiers, out var layerDirection))
        {
            _viewModel.MoveActiveLayer(layerDirection);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.G && commandModifier)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) UiCommands.UngroupSelection.Execute(null);
            else UiCommands.GroupSelection.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
        {
            _isCtrlPressed = true;
        }
        else if (e.Key == Key.A && commandModifier)
        {
            UiCommands.SelectAll.Execute(null);
        }
        else if (e.Key == Key.Escape)
        {
            if (CancelImagePlacement()) { e.Handled = true; return; }
            if (_dragCreationTool != null) { CancelDragCreation(); e.Handled = true; return; }
            if (_textTool.Escape())
            {
                CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
                CanvasViewport.InteractionSurface.Focus();
                CreationHint("");
                RefreshTransformationSelection();
                e.Handled = true;
                return;
            }
            if (_pathCreation != null)
            {
                if (_pathCreation.IsGestureActive)
                {
                    _pathCreation.CancelGesture();
                    _pathCreationPointer?.Capture(null);
                    _pathCreationPointer = null;
                    RedrawShapes();
                }
                else { CancelPathCreation(); RedrawShapes(); }
                CanvasViewport.SetTransformationFeedback(null);
                e.Handled = true;
                return;
            }
            if (_pathExtension != null)
            {
                FinishPathExtension();
                e.Handled = true;
                return;
            }
            if (_pathNodeEditing != null)
            {
                if (_nodeSelectionPointer != null) { EndNodeSelection(true); e.Handled = true; return; }
                RestoreAndCancelInteractionHistory();
                ExitPathEditing();
                e.Handled = true;
                return;
            }
            if (HasAffineGesture || _resizeInteraction != null || _groupResizeInteraction != null ||
                _groupRotationInteraction != null || _groupPivotDragInteraction != null)
            {
                var changed = _activeTransformationChanged;
                var pointer = _resizePointer;
                if (_affineCollectivePivotBefore is { } previousPivot) _groupTransformationState.MovePivot(previousPivot);
                var cancelledTextResize = _resizeInteraction is ShapeResizeInteraction { Shape: ITextShape };
                var cancelledGroupResize = _groupResizeInteraction != null;
                if (_resizeInteraction is ShapeResizeInteraction { Shape: ITextShape } textResize)
                {
                    textResize.Cancel();
                    _shapeProperties?.Refresh();
                }
                else if (_groupResizeInteraction is { } groupResize)
                {
                    groupResize.Cancel();
                    _shapeProperties?.Refresh();
                }
                EndResizeInteraction();
                RestoreAndCancelInteractionHistory();
                pointer?.Capture(null);
                RedrawShapes();
                e.Handled = true;
                return;
            }
            if (_pendingDragShape != null)
            {
                var pointer = _dragPointer;
                _pendingTransformToggle = false;
                _pendingDragShape = null;
                _dragPointer = null;
                pointer?.Capture(null);
                e.Handled = true;
                return;
            }
            if (_isSelecting)
            {
                CancelSelectionPreview();
                return;
            }
            if (_groupEditPath.Count > 0)
            {
                ExitGroup(); e.Handled = true; return;
            }
            if (_groupDrag.IsActive)
            {
                var pointer = _dragPointer;
                _dragPointer = null;
                _groupDrag.Cancel();
                ClearDragGuideReferences();
                RestoreAndCancelInteractionHistory();
                EndDenseDrag();
                pointer?.Capture(null);
                return;
            }
            foreach (var selectedShape in _selectedShapes)
                _selectionService.AddToSelection(selectedShape);
            UiCommands.ClearSelection.Execute(null);
        }
        else if (e.Key == Key.Delete)
        {
            if (_pathNodeEditing != null && _pathNodeEditing.SelectedNodeIds.Count > 0)
            {
                DeleteSelectedPathNodes();
                e.Handled = true;
                return;
            }
            UiCommands.DeleteSelection.Execute(null);
        }
        else if (e.Key == Key.Enter && (_pathCreation != null || _pathExtension != null))
        {
            if (_pathCreation != null)
            {
                FinishPathCreation(close: false);
            }
            else FinishPathExtension();
            e.Handled = true;
        }
    }

    private void ExitPathEditing()
    {
        if (_nodeSelectionPointer != null) EndNodeSelection(true);
        if (_pathNodeEditing?.Path is { } path) PathInteractionTargetResolver.Release(path);
        if (_pathNodeEditing?.Path is CompoundPathShape compound) _compoundRenderGeometry.Remove(compound);
        _nodeEditingGroup = null;
        _compositePathEditing = null;
        RefreshCompositePathCommands();
        using var timing = InteractionPerformance.Measure("PathEditing.Exit");
        var editedPath = _pathNodeEditing?.Path as PathShape;
        _pathNodeEditing?.EndDrag();
        _pathSegmentEditing?.EndControlDrag();
        _pathNodePointer?.Capture(null);
        _bezierControlPointer?.Capture(null);
        _nodeEditingGroup = null;
        _pathNodeEditing = null;
        _pathSegmentEditing = null;
        _pathNodePointer = null;
        _bezierControlPointer = null;
        _pathNodeDragChanged = false;
        _bezierControlDragChanged = false;
        _hoveredPathNodeId = null;
        _hoveredBezierControl = null;
        _pathContextNodeId = null;
        _pathContextSegmentPoint = null;
        ClearPathInsertionPreview();
        _pathClosureTargetActive = false;
        CanvasViewport.SetTransformationFeedback(null);
        CanvasViewport.SetSnapFeedback(null);
        CanvasViewport.SetSmartGuideFeedback(null);
        CanvasViewport.SetContextualInteraction(ContextualInteraction.Selection);
        CanvasViewport.SetPathNodeContextMode(false);
        if (editedPath != null && _pathVisuals.TryGetValue(editedPath, out var visual))
        {
            SetPathContextMenu(visual);
            _shapeProperties?.SetPathNodeSelection(null, null);
            RefreshPathInteractionVisuals();
            RefreshTransformationSelection();
        }
        else RedrawShapes();
        UpdateShellContext();
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_smartCutActive && e.Key is Key.LeftCtrl or Key.RightCtrl)
        { _isCtrlPressed = false; SmartCutControl(false); e.Handled = true; return; }
        if (MeasurementKey(e, false)) return;
        if (e.Key is Key.LeftShift or Key.RightShift && HasAffineGesture && _lastTransformationPointerWorld is { } affinePointer)
        { MoveAffineHandle(affinePointer, false); e.Handled = true; return; }
        if (e.Key is Key.LeftShift or Key.RightShift && _lastTransformationPointerWorld is { } shiftPointer &&
            (_groupRotationInteraction != null || _resizeInteraction is ShapeRotationInteraction))
        {
            ApplyActiveRotation(shiftPointer, snap: false);
            RedrawShapes();
        }
        if (e.Key is Key.LeftShift or Key.RightShift && _lastTransformationPointerWorld is { } lineShiftPointer &&
            _resizeInteraction is LineEndpointDragInteraction lineEndpoint)
        {
            lineEndpoint.Apply(lineShiftPointer, constrainToFifteenDegrees: false);
            CanvasViewport.SetTransformationFeedback(lineEndpoint.AngleFeedback);
            _shapeProperties?.Refresh();
            RedrawShapes();
        }
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
        {
            _isCtrlPressed = false;
        }
    }

    private void ApplyActiveRotation(OpenDarkLivery.Candidate.Core.Point pointer, bool snap)
    {
        _lastTransformationPointerWorld = pointer;
        if (_groupRotationInteraction != null)
        {
            _groupRotationInteraction.Apply(pointer, snap, _editingPreferences.LineAngularConstraint);
            _activeTransformationChanged = _groupRotationInteraction.HasChanged;
            CanvasViewport.SetTransformationFeedback(TransformationFeedback.Angle(
                _groupRotationInteraction.Pivot, pointer, _groupRotationInteraction.AppliedDeltaDegrees,
                _groupRotationInteraction.IsAngleSnapped) with { AnchorWorld = _groupRotationInteraction.Pivot });
            CanvasViewport.SetContextualInteraction(new ContextualInteraction(
                ContextualInteractionKind.GroupRotate,
                SelectionBounds(_groupRotationInteraction.Shapes),
                _groupRotationInteraction.AppliedDeltaDegrees));
            return;
        }
        if (_resizeInteraction is ShapeRotationInteraction rotation)
        {
            rotation.Apply(pointer, snap, _editingPreferences.LineAngularConstraint);
            _activeTransformationChanged = rotation.HasChanged;
            var feedback = TransformationFeedback.Angle(
                rotation.RotationPivot, pointer, rotation.Shape.RotationDegrees, rotation.IsAngleSnapped);
            // The gesture works in native coordinates; every feedback point is
            // consumed in document coordinates, as with node/Bezier feedback.
            var matrix = rotation.Shape is LinkedCloneShape { IsGuideClone: true }
                ? DocumentAffine.Identity : AffineGeometry.EffectiveTransform(rotation.Shape);
            var pivotWorld = matrix.Apply(rotation.RotationPivot);
            CanvasViewport.SetTransformationFeedback(feedback with
            {
                AnchorWorld = pivotWorld, ReferenceWorld = pivotWorld,
                TargetWorld = matrix.Apply(feedback.TargetWorld!.Value)
            });
            CanvasViewport.SetContextualInteraction(new ContextualInteraction(ContextualInteractionKind.Rotate));
        }
    }

    // ============================================
    // MENU
    // ============================================

    private void ClearSelectionFromUi()
    {
        if (_smartCutActive) CancelSmartCut();
        if (_symmetryActive) CancelSymmetry();
        _selectionService.DeselectAll();
        DeselectAll();
        UpdateSelectionUI();
        RefreshPointerSelectionVisuals();
    }

    // ============================================
    // METTRE A JOUR LE COMPTEUR DE FORMES
    // ============================================

    private void UpdateShapeCount()
    {
        var count = _viewModel?.GetAllShapes().Count() ?? 0;
        
        if (WorkspaceStatusBar != null)
        {
            WorkspaceStatusBar.ShapeCountText = $"Formes: {count}";
        }
    }

    // ============================================
    // NOUVEAU PROJET
    // ============================================

    private async void OnNewClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        await (_workshopEditorOpened ? NewWorkshopTab() : this).NewProjectAsync();
    private async Task NewProjectAsync()
    {
        if (_odlIoBusy || !await ConfirmDiscardChangesAsync()) return;
        ResetTransientEditorState();
        _viewModel?.Document.New();
        _odlSession?.Reset();
        RefreshDocumentBackground();
        if (DrawingCanvas != null)
        {
            DrawingCanvas.Children.Clear();
        }
        
        if (_viewModel != null)
        {
            _viewModel.RecentShapes.Clear();
            CanvasViewport.SetGuides(_viewModel.Document.Guides, _viewModel.Document.History);
        }
        _objectBrowser?.RefreshTree();
        _shapeProperties?.Refresh();
        UpdateSelectionUI();
        UpdateShapeCount();
        UpdateRecentShapes();
        CanvasViewport.FitWorkspace();
        EnterWorkshopEditor();
    }

    /// <summary>Clears all editor state whose lifetime must not outlive the current document.</summary>
    private void ResetTransientEditorState()
    {
        CancelImagePlacement();
        CancelDragCreation();
        ClearTranslationVisuals();
        ClearDenseDragVisuals();
        SuspendBooleanEligibility();
        CanvasViewport.ClearImportFeedback();
        EndMeasurement();
        EndColorTool();
        var resizePointer = _resizePointer;
        var dragPointer = _dragPointer;
        _pendingDragShape = null;
        EndResizeInteraction();
        _groupDrag.Cancel();
        _dragPointer = null;
        _snapTargetBounds = Array.Empty<ShapeBounds>();
        ClearDragGuideReferences();
        _smartGuideTargetBounds = Array.Empty<ShapeBounds>();
        _snapTargetAnchors = Array.Empty<SnapAnchor>();
        _snapAnchorTargets=null;
        if (_isSelecting || _selectionRect != null)
            CancelSelectionPreview();
        else
            _selectionPreview.Clear();
        _selectionPointer = null;
        _isSelecting = false;
        _isSelectionAdditive = false;
        _selectionService.DeselectAll();
        _selectedShapes.Clear();
        _groupEditPath.Clear();
        _pathCreation = null;
        _pathClosureTargetActive = false;
        _nodeEditingGroup = null;
        _pathNodeEditing = null;
        _pathSegmentEditing = null;
        _pathExtension = null;
        _pathContextNodeId = null;
        _pathNodePointer = null;
        _hoveredPathNodeId = null;
        _bezierControlPointer = null;
        _bezierControlDragChanged = false;
        _pathNodeDragChanged = false;
        _hoveredBezierControl = null;
        CanvasViewport.SetPathNodeContextMode(false);
        _groupTransformationState.UpdateSelection(Array.Empty<IShape>());
        CanvasViewport.ResetTransientEditorState();
        resizePointer?.Capture(null);
        dragPointer?.Capture(null);
    }

    // ============================================
    // FORMAT DE PAGE
    // ============================================

    private async void OnPageSetupClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var dialog = new PageSetupDialog();
        WindowUx.Prepare(dialog);
        var result = await dialog.ShowDialog<bool>(this);
        
        if (result)
        {
            Console.WriteLine($"Format: {dialog.PageWidth}x{dialog.PageHeight} {dialog.Unit}");
        }
    }

    // ============================================
    // IMPORT FICHIER SVG
    // ============================================

    private void OnSaveProjectAsClick(object? sender, RoutedEventArgs e) => RunOdlSave(true);

    private async Task<bool> SaveDocumentAsync(bool saveAs)
    {
        if (_viewModel == null || _odlIoBusy) return false;
        EndInlineTextEditing();
        try
        {
#if ODL_STUDIO_PRODUCT
            if(_studio007 is {Car.Islands:not null} studio)CaptureMaterials(studio);
#endif
            saveAs |= OdlSession.CurrentPath == null || OdlSession.SourceV1 != null || OdlSession.RecoverySource != null;
            string? path;
            OpenDarkLivery.Candidate.Core.Persistence.OdlFingerprint? expected;
            do
            {
                path = saveAs ? await PickOdlPathAsync(true, OdlSession.CurrentPath) : OdlSession.CurrentPath;
                if (string.IsNullOrWhiteSpace(path)) return false;
                if (!string.Equals(System.IO.Path.GetExtension(path), ".odl", StringComparison.OrdinalIgnoreCase))
                    throw new System.IO.IOException("L'extension du projet doit être .odl.");
                if (OdlSession.SourceV1 != null && OpenDarkLivery.Candidate.Core.Persistence.OdlProjectSession.SamePath(path, OdlSession.SourceV1))
                    throw new System.IO.IOException("Choisissez un fichier V2 distinct pour conserver le V1 d'origine.");
                expected = saveAs ? await OdlSession.FingerprintAsync(path) : null;
            } while (expected != null && !await ConfirmOdlOverwrite(path));
            if (_workshops.Pages.Any(page => page != this &&
                ((page._odlSession?.CurrentPath is string open && OpenDarkLivery.Candidate.Core.Persistence.OdlProjectSession.SamePath(path, open)) ||
                 (page._pendingSavePath is string pending && OpenDarkLivery.Candidate.Core.Persistence.OdlProjectSession.SamePath(path, pending)))))
                throw new System.IO.IOException("Ce fichier est ouvert dans un autre atelier. Utilisez Enregistrer sous et choisissez un autre nom.");
            _pendingSavePath = path;
            SetOdlBusy(true);
            try
            {
                await _recoveryWrite;
                await OdlSession.SaveAsync(path, expected);
                if(_fleetPending!=null)await LinkCreatedEntry(path,(Document)_viewModel!.Document);
            }
            finally { SetOdlBusy(false); }
            UpdateWindowTitle();
            _recentFiles.RecordUsed(path,opened:false);
            if (OdlSession.Warning is { } warning) await OdlMessage("Enregistrement ODL", warning);
#if ODL_STUDIO_3D
            await PublishConnectOnSaveAsync();
#endif
            return true;
        }
        catch (RasterImportException ex) when (ex.Kind == RasterImportFailure.Limit &&
            _viewModel.Document is Document { IsModified: true } pending)
        {
            TrimRasterCaches();
            TrackProjectRecovery(pending);
            await OdlMessage("Enregistrement ODL non confirmé", ex.Message +
                "\nGardez le document ouvert. Une copie de récupération sera tentée en arrière-plan. Libérez de la mémoire, puis réessayez l’enregistrement.");
            return false;
        }
        catch (Exception ex) { await OdlMessage("Enregistrement ODL non confirmé", ex.Message); return false; }
        finally { _pendingSavePath = null; }
    }

    private async void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        var pages = _workshops.Pages.ToArray();
        if (pages.Length == 1) { Close(); return; }
        if (_workshops.ClosingAll || pages.Any(page => page._odlIoBusy || !page.IsEnabled)) return;
        _workshops.ClosingAll = true;
        try
        {
            foreach (var page in pages)
            {
                if (page._viewModel?.Document.IsModified != true) continue;
                SelectTab(page);
                if (!await page.ConfirmDiscardChangesAsync()) return;
            }
            foreach (var page in pages) { page._allowWindowClose = true; page.Close(); }
        }
        finally { _workshops.ClosingAll = false; }
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_odlIoBusy) { e.Cancel = true; return; }
        EndInlineTextEditing();
        if (_allowWindowClose || _viewModel?.Document.IsModified != true) return;
        e.Cancel = true;
        if (_closeConfirmationActive) return;
        _closeConfirmationActive = true;
        try
        {
            var choice = await ShowSaveChangesDialogAsync();
            if (choice == SaveChangesChoice.Cancel) return;
            if (choice == SaveChangesChoice.Save && !await SaveDocumentAsync(saveAs: false)) return;
            _allowWindowClose = true;
            Close();
        }
        finally { _closeConfirmationActive = false; }
    }

    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (_viewModel?.Document.IsModified != true) return true;
        var choice = await ShowSaveChangesDialogAsync();
        if (choice == SaveChangesChoice.Cancel) return false;
        return choice != SaveChangesChoice.Save || await SaveDocumentAsync(saveAs: false);
    }

    private enum SaveChangesChoice { Save, DontSave, Cancel }

    private async Task<SaveChangesChoice> ShowSaveChangesDialogAsync()
    {
        var result = SaveChangesChoice.Cancel;
        var dialog = new Window
        {
            Name = "SaveChangesDialog",
            Title = WindowUx.Text("Window.Unsaved"),
            Width = 520,
            Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };
        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        Button AddButton(string label, SaveChangesChoice choice)
        {
            var button = new Button { Name = "SaveChanges"+choice, Content = label, MinWidth = 110 };
            button.Click += (_, _) => { result = choice; dialog.Close(); };
            buttons.Children.Add(button);
            return button;
        }
        var save = AddButton(WindowUx.Text("Action.Save"), SaveChangesChoice.Save);
        save.IsEnabled = !_odlIoBusy && _viewModel != null;
        if (!save.IsEnabled) ToolTip.SetTip(save, "Enregistrement indisponible dans cette candidate de préparation.");
        AddButton(WindowUx.Text("Action.DontSave"), SaveChangesChoice.DontSave);
        var cancel = AddButton(WindowUx.Text("Action.Cancel"), SaveChangesChoice.Cancel);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 22,
            Children =
            {
                new TextBlock
                {
                    Text = TabName + Environment.NewLine + WindowUx.Text("Window.UnsavedMessage"),
                    TextWrapping = TextWrapping.Wrap
                },
                buttons
            }
        };
        dialog.Opened += (_, _) => (save.IsEnabled ? save : cancel).Focus();
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(_workshops.Active ?? this);
        return result;
    }

    private void OnOpenProjectClick(object? sender, RoutedEventArgs e) =>
        OdlLastOperation = OpenProjectAsync(sender as RecentFileOpenRequest);

    private async Task OpenProjectAsync(RecentFileOpenRequest? recent = null, string? suppliedPath = null)
    {
        if (_viewModel == null || _odlIoBusy) return;
        var path = suppliedPath ?? recent?.Path;
        if (path == null)
        {
            path = await PickOdlPathAsync(false, null, includeArtwork: true);
            if (path == null) return;
        }

        if (string.Equals(System.IO.Path.GetExtension(path), ".odl", StringComparison.OrdinalIgnoreCase))
        { await OpenOdlProjectAsync(path); return; }
        if (OpenDarkLivery.Candidate.Services.LayeredArtwork.Supports(path))
        { await OpenLayeredArtworkAsync(path); return; }
        if (DdsPath(path))
        {
            if (_workshopEditorOpened) { await NewWorkshopTab().OpenProjectAsync(suppliedPath:path); return; }
            try
            {
                SetOdlBusy(true);
                var texture = await Task.Run(() => ReadDdsDocument(path));
                _viewModel.Document.NewFromImport(texture);
                OdlSession.Reset();
                RefreshOpenedDocument();
                RefreshDocumentBackground();
                FitWorkshopPage((Document)_viewModel.Document);
                SelectHistoryShapes([_viewModel.Document.ActiveLayer.Shapes.Single()]);
                _recentFiles.RecordUsed(path);
            }
            catch(Exception error) { await OdlMessage("Ouverture DDS", error.Message); }
            finally { SetOdlBusy(false); }
            return;
        }
        if (!await ConfirmDiscardChangesAsync()) return;
        var openingFormat = DocumentFormat.Unknown;
        var openingService = ImportExportService.CreateDefault();
        try
        {
            openingFormat = DocumentFormatDetector.Detect(path).Format;
            if (PdfImporter.Supports(openingFormat))
            {
                var pdf = await PreparePdfImportAsync(path, openingFormat == DocumentFormat.AiPdf);
                if (pdf == null) return;
                if (pdf.Layers.Any(layer => layer.Shapes.Count > 0))
                    ImportedDrawingPlacement.Apply(pdf, pdf.PageBounds);
                _viewModel.Document.NewFromImport(pdf);
            }
            else if (openingFormat is DocumentFormat.Dxf or DocumentFormat.Cdr)
            {
                var drawing = openingFormat == DocumentFormat.Cdr
                    ? await PrepareCdrImportAsync(path, openingService) : await PrepareDxfImportAsync(path, openingService);
                if (drawing == null) return;
                var initialPage = openingFormat == DocumentFormat.Cdr ? drawing.PageBounds : _viewModel.Document.PageBounds;
                if (drawing.Layers.Any(layer => layer.Shapes.Count > 0))
                    ImportedDrawingPlacement.Apply(drawing, initialPage);
                var page = await ChooseDxfPageAsync(drawing, openingFormat == DocumentFormat.Cdr ? "CDR" : "DXF",
                    initialPage);
                if (page == null) return;
                drawing.PageBounds = page.Value;
                _viewModel.Document.NewFromImport(drawing);
            }
            else if(RasterImporter.Supports(openingFormat))
            {
                var raster=openingService.Import(path);
                ImportedDrawingPlacement.Apply(raster,raster.PageBounds);
                _viewModel.Document.NewFromImport(raster);
            }
            else openingService.Open(path, _viewModel.Document, out openingFormat);
            _odlSession?.Reset();
            RefreshOpenedDocument();
            var fitDrawing = openingFormat is DocumentFormat.Dxf or DocumentFormat.Cdr or DocumentFormat.LightBurn ||
                openingFormat == DocumentFormat.Odg && _viewModel.Document.Layers.SelectMany(l => l.Shapes)
                    .SelectMany(GroupHierarchy.Leaves).Any(s => LightBurnGraphicMetadata.Get(s).HasValue);
            if (fitDrawing && _viewModel.Document.Layers.SelectMany(l => l.Shapes).Any())
            {
                var bounds = _viewModel.Document.Layers.SelectMany(l => l.Shapes).Select(s => s.GetWorldBounds()).ToArray();
                CanvasViewport.FitImportedDrawingAfterLayout(new ShapeBounds(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY)));
            }
            else CanvasViewport.CancelPendingImportedFit();
            RefreshDocumentBackground();
            _recentFiles.RecordUsed(path);
            if (openingService.ImportWarnings.Count > 0) await ShowMessage("Import — remarques", string.Join("\n", openingService.ImportWarnings));
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (recent != null && ex is System.IO.FileNotFoundException or System.IO.DirectoryNotFoundException)
        {
            _recentFiles.Remove(path);
            await ShowMessage("Fichier récent introuvable", $"Ce fichier est introuvable :\n{path}\nIl a été retiré de l’historique.");
        }
        catch (Exception ex)
        {
            if (ImportDiagnostics.Read(ex).Kind == ImportDiagnosticKind.Cancelled) return;
            Console.Error.WriteLine($"Échec d'ouverture ({ex.GetType().Name}): {ex}");
            await ShowMessage(openingFormat == DocumentFormat.Odg ? "Erreur d'ouverture ODG" : "Erreur d'ouverture",
                ex is DynamicArrayComplexityException ? WindowUx.Text("DynamicArray.TooComplex") :
                openingFormat == DocumentFormat.Odg ? $"{ex.GetType().Name}: {ex.Message}" : ImportDiagnostics.Read(ex).Message!);
        }
    }

    private void RefreshOpenedDocument()
    {
        if (_viewModel == null) return;
        ConfigureArtworkViews(_viewModel.Document as Document);
            ResetTransientEditorState();
            _objectBrowser?.Dispose();
            _shapeProperties?.Dispose();
            _objectBrowser = new ObjectBrowserViewModel(_viewModel.Document, _selectionService) {ThumbnailFactory=LayerThumbnail};
            _shapeProperties = new ShapePropertiesViewModel(_selectionService, OnShapePropertyChanged, _userFontLibrary,
                isEffectivelyLocked: IsEffectivelyLocked, recordHistory: (name, before, after) => RecordShapeHistory(name, before, after),
                canEditPaint: shape => _viewModel != null && ColorEditing.CanEdit(_viewModel.Document, shape), canEditOperation: CanEditShape, beginUpdate: BeginPropertyUpdate,
                groupTransformationState: _groupTransformationState, validateEdit: ValidateDynamicArraySourceEdit);
            ConfigureTransformLinkProperties();
            ObjectBrowserView.DataContext = _objectBrowser;
            ShapePropertiesView.DataContext = _shapeProperties;
            ObjectBrowserView.ConfigureCreationPanel(false, _shapeProperties);
            ConfigureLockProperties();
            CanvasViewport.SetDocumentSize(_viewModel.Document.WidthMm, _viewModel.Document.HeightMm,
                _viewModel.Document.PageBounds.MinX, _viewModel.Document.PageBounds.MinY);
            CanvasViewport.SetGuides(_viewModel.Document.Guides, _viewModel.Document.History);
            UpdateSelectionUI();
            UpdateShapeCount();
            RedrawShapes();
            UpdateWindowTitle();
        EnterWorkshopEditor();
    }

    private async void OnImportClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var filePath = await ChooseDocumentFileAsync(FileBrowserPurpose.Import);
        if (filePath == null) return;

        await ImportFilesAsync(new[] { filePath });
    }


    private Control? CreateShapeControl(IShape shape) => CreateShapeControl(shape, null);

    private Control? CreateShapeControl(IShape shape, Func<IShape, IShape>? renderText)
        => CreateShapeControl(shape, renderText, null);

    private Control? CreateShapeControl(IShape shape, Func<IShape, IShape>? renderText,
        Func<IShape, bool>? includeChild)
    {
        if (renderText != null && shape is ITextShape or ImageShape {CrewFlag:>0}) shape = renderText(shape);
        if (shape is DynamicArrayShape array) return CreateDynamicArrayControl(array, renderText);
        if (shape is IGroupShape group)
        {
            var canvas = new Canvas { Tag = shape, IsHitTestVisible = false,
                Opacity = ShapeVisualOpacity(shape, _selectionPreview.Contains(shape)) };
            RenderOptions.SetRequiresFullOpacityHandling(canvas, true);
            foreach (var child in group.Children.Where(c => c.IsVisible && (includeChild?.Invoke(c) ?? true)))
                if (CreateShapeControl(child, renderText, includeChild) is { } visual) canvas.Children.Add(visual);
            DocumentImageControl.Compose(canvas.Children.ToArray());
            return canvas;
        }
        if (shape is VectorMasterShape master)
        {
            if (master.IsComposed && master.VisualStyle.StainedGlass == null)
                return DocumentAffineRendering.Apply(CreateComposedMasterControl(master), master);
            var masterControl = CreateShapeControl(master.WorldProjection(), renderText);
            if (masterControl != null) masterControl.Tag = master;
            return masterControl;
        }
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.CreateShapeControl");
        // Populate bounds with the render geometry, never on a later selection-only change.
        if (shape is CompoundPathShape compoundBounds)
        {
            // Bounds() describes one contour. A compound exposes aggregate
            // Segments by materializing an array: calling it per outer edge
            // caused quadratic allocations. Warm the existing contour caches.
            foreach(var contour in compoundBounds.Contours)_=PathRoundedGeometry.Bounds(contour);
        }
        else if (shape is ITypedPathShape pathBounds) _ = PathRoundedGeometry.Bounds(pathBounds);
        if(shape is ImageShape image)
        {
            var visual=new DocumentImageControl(image, previewResolution: renderText == null);
            ApplyPreviewVisualState(visual,shape);
            return DocumentAffineRendering.Apply(visual, shape);
        }
        if (shape is LinkedCloneShape clone)
        {
            var cloneControl = CreateShapeControl(clone.Materialize(), renderText);
            if (cloneControl != null) cloneControl.Tag = clone;
            return cloneControl;
        }
        if(shape.VisualStyle.FillEnabled && shape.VisualStyle.StainedGlass is { } glass)return DocumentAffineRendering.Apply(CreateGlassControl(shape,glass),shape);
        if (shape.Points.Count < 2)
            return null;

        Control? control = null;

        if (shape is ITextShape textShape)
        {
            var pass = renderText == null ? _drawingTextPass : null;
            var resolved = pass?.Resolve(textShape.FontFamilyName) ?? TextFontResolver.Resolve(textShape.FontFamilyName);
            // DrawingCanvas est exprimé en millimètres monde avant sa transformation
            // pixels/mm. Avalonia mesure en DIP : on lui fournit donc ici la valeur
            // numérique équivalente en mm, et DesiredSize reste dans ce même repère.
            var fontSizeMm = TypographyUnits.PointsToMillimeters(textShape.FontSize);
            var isEditing = !_renderingArrayOccurrences && ReferenceEquals(textShape, _inlineEditedText) && _inlineTextEditor != null;
            var text = new VectorTextControl(textShape, resolved.Family,
                isEditing ? _inlineTextEditor : null,
                isEditing ? SemanticThemeResource.GetBrush(this, "InlineEditorTextBrush") : null,
                isEditing ? SemanticThemeResource.GetBrush(this, "SelectionBackground") : null)
            {
                Opacity = isEditing ? 1 : textShape.VisualStyle.Opacity
            };
            if (isEditing) _inlineTextVisual = text;
            if (pass == null) text.Measure(Avalonia.Size.Infinity);
            else pass.Measure(text);
            var measured = text.DesiredSize;
            text.Width = Math.Max(measured.Width, fontSizeMm * .25);
            text.Height = Math.Max(measured.Height, fontSizeMm);
            text.UpdateDocumentRenderMetrics(resolved.RenderedFamilyName, resolved.IsRequestedFamilyAvailable);
            Canvas.SetLeft(text, textShape.PositionX - text.Width / 2);
            Canvas.SetTop(text, textShape.PositionY - text.Height / 2);
            text.RenderTransformOrigin = new Avalonia.RelativePoint(.5, .5, Avalonia.RelativeUnit.Relative);
            text.RenderTransform = CreateTextTransform(textShape);
            ApplyPreviewVisualState(text, shape);
            return ShadowPresenter.Wrap(DocumentAffineRendering.Apply(text, shape), shape);
        }

        switch (ShapeCatalog.Get(shape.Type).GeometryKind)
        {
            case ShapeGeometryKind.Line:
                if (shape is not ILineShape lineShape) return null;
                var geometryGroup = new GeometryGroup();
                foreach (var segment in StrokeGeometry.VisibleSegments(lineShape))
                    geometryGroup.Children.Add(new LineGeometry
                    {
                        StartPoint = new Avalonia.Point(segment.Start.X, segment.Start.Y),
                        EndPoint = new Avalonia.Point(segment.End.X, segment.End.Y)
                    });
                AddStrokeMarkerGeometry(geometryGroup, StrokeGeometry.Marker(lineShape, true));
                AddStrokeMarkerGeometry(geometryGroup, StrokeGeometry.Marker(lineShape, false));
                control = new Avalonia.Controls.Shapes.Path
                {
                    Data = geometryGroup,
                    Stroke = ShapeStrokeBrush(shape),
                    Fill = ShapeStrokeBrush(shape),
                    Opacity = shape.VisualStyle.Opacity,
                    StrokeLineCap = lineShape.Stroke.Cap switch
                    {
                        StrokeCap.Butt => PenLineCap.Flat,
                        StrokeCap.Round => PenLineCap.Round,
                        StrokeCap.Square => PenLineCap.Square,
                        _ => PenLineCap.Flat
                    }
                };
                break;

            case ShapeGeometryKind.ClosedPolygon:
                if (shape is IRoundedPolygonShape rounded &&
                    rounded.RoundedGeometry.Corners.Any(corner => corner.Radius > GeometryConstants.Tolerance))
                {
                    var geometry = rounded.RoundedGeometry;
                    var figure = new PathFigure
                    {
                        StartPoint = new Avalonia.Point(geometry.Corners[^1].TangentOut.X, geometry.Corners[^1].TangentOut.Y),
                        IsClosed = true
                    };
                    foreach (var corner in geometry.Corners)
                    {
                        figure.Segments!.Add(new LineSegment
                        {
                            Point = new Avalonia.Point(corner.TangentIn.X, corner.TangentIn.Y)
                        });
                        figure.Segments.Add(new ArcSegment
                        {
                            Point = new Avalonia.Point(corner.TangentOut.X, corner.TangentOut.Y),
                            Size = new Avalonia.Size(corner.Radius, corner.Radius),
                            IsLargeArc = Math.Abs(corner.SweepAngle) > Math.PI,
                            SweepDirection = corner.SweepAngle >= 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise
                        });
                    }
                    var pathGeometry = new PathGeometry();
                    pathGeometry.Figures!.Add(figure);
                    control = new Avalonia.Controls.Shapes.Path
                    {
                        Data = pathGeometry,
                        Stroke = ShapeStrokeBrush(shape),
                        Fill = ShapeFillBrush(shape, true),
                        Opacity = shape.VisualStyle.Opacity
                    };
                    break;
                }
                var rectangle = new Polygon
                {
                    Points = new Avalonia.Collections.AvaloniaList<Avalonia.Point>(shape.Points.Select(point =>
                        new Avalonia.Point(point.X, point.Y))),
                    Stroke = ShapeStrokeBrush(shape),
                    Fill = ShapeFillBrush(shape, true),
                    Opacity = shape.VisualStyle.Opacity
                };
                control = rectangle;
                break;

            case ShapeGeometryKind.Circle:
            case ShapeGeometryKind.Ellipse:
                var cx = (shape.Points[0].X + shape.Points[1].X) / 2;
                var cy = (shape.Points[0].Y + shape.Points[1].Y) / 2;
                var ellipseWidth = shape.Points[0].DistanceTo(shape.Points[1]);
                var ellipseHeight = shape.Points[2].DistanceTo(shape.Points[3]);
                var ellipse = new Ellipse
                {
                    Width = ellipseWidth,
                    Height = ellipseHeight,
                    Stroke = ShapeStrokeBrush(shape),
                    Fill = ShapeFillBrush(shape, true),
                    Opacity = shape.VisualStyle.Opacity
                };
                Canvas.SetLeft(ellipse, cx - ellipseWidth / 2);
                Canvas.SetTop(ellipse, cy - ellipseHeight / 2);
                ellipse.RenderTransformOrigin = new Avalonia.RelativePoint(0.5, 0.5, Avalonia.RelativeUnit.Relative);
                ellipse.RenderTransform = new Avalonia.Media.RotateTransform(ReflectionGeometry.VisualRotation(shape));
                control = ellipse;
                break;

            case ShapeGeometryKind.OpenPath:
                if (shape is ITypedPathShape typedPath)
                {
                    if (typedPath is CompoundPathShape compound)
                    {
                        var compoundGeometry = CreateCompoundRenderGeometry(compound);
                        control = new Avalonia.Controls.Shapes.Path
                        {
                            Data = compoundGeometry,
                            Stroke = ShapeStrokeBrush(shape),
                            Fill = ShapeFillBrush(shape, true),
                            Opacity = shape.VisualStyle.Opacity
                        };
                        break;
                    }
                    var pathGeometry = GetPathRenderGeometry(typedPath);
                    control = new Avalonia.Controls.Shapes.Path
                    {
                        Data = pathGeometry,
                        Stroke = ShapeStrokeBrush(shape),
                        Fill = ShapeFillBrush(shape, typedPath.IsClosed),
                        Opacity = shape.VisualStyle.Opacity
                    };
                    var toggleClosed = new MenuItem { Header = typedPath.IsClosed ? "Ouvrir le tracé" : "Fermer le tracé" };
                    toggleClosed.Click += (_, _) =>
                    {
                        if (!RecordPathMutation("Ouvrir ou fermer le tracé",typedPath,()=>{if (typedPath.IsClosed) typedPath.OpenPath(); else typedPath.ClosePath();})) return;
                        _viewModel?.Document.NotifyModified();
                        _shapeProperties?.Refresh();
                        RedrawShapes();
                    };
                    // En mode édition, le menu commun du viewport porte le contexte
                    // nœud/segment déterminé au PointerPressed. Un menu attaché à la
                    // forme intercepterait le clic droit et masquerait ces actions.
                    control.ContextMenu = new ContextMenu { ItemsSource = new[] { toggleClosed } };
                    break;
                }
                control = new Avalonia.Controls.Shapes.Polyline
                {
                    Points = new Avalonia.Collections.AvaloniaList<Avalonia.Point>(shape.Points.Select(point =>
                        new Avalonia.Point(point.X, point.Y))),
                    Stroke = ShapeStrokeBrush(shape),
                    Opacity = shape.VisualStyle.Opacity
                };
                break;

            default:
                return null;
        }

        if (control != null)
        {
            ApplyPreviewVisualState(control, shape);
            if (shape is ITypedPathShape && control is Avalonia.Controls.Shapes.Shape strokeShape)
            {
                strokeShape.StrokeJoin = shape.VisualStyle.Stroke.LineJoin switch
                { StrokeJoin.Round => PenLineJoin.Round, StrokeJoin.Bevel => PenLineJoin.Bevel, _ => PenLineJoin.Miter };
                strokeShape.StrokeMiterLimit = shape.VisualStyle.Stroke.MiterLimit;
                var stroke = shape.VisualStyle.Stroke;
                strokeShape.StrokeLineCap = stroke.Cap switch
                { StrokeCap.Round => PenLineCap.Round, StrokeCap.Square => PenLineCap.Square, _ => PenLineCap.Flat };
                var pattern = stroke.EffectiveDashPattern;
                strokeShape.StrokeDashArray = pattern.Count == 0 ? null : new Avalonia.Collections.AvaloniaList<double>(
                    (pattern.Count % 2 == 0 ? pattern : pattern.Concat(pattern)).Select(length => length / stroke.Width));
                strokeShape.StrokeDashOffset = stroke.DashOffset / stroke.Width;
            }
            if(shape.VisualStyle is {FillEnabled:true,Pattern:{} motif} && control is Avalonia.Controls.Shapes.Shape surface)
                surface.Fill=PatternBrush.Create(motif,shape.VisualStyle.FillColor);
            else if (shape.VisualStyle.FillEnabled && shape.VisualStyle.FillGradient is { } paint && control is Avalonia.Controls.Shapes.Shape painted)
            {
                if (painted is Ellipse)
                    painted.Fill = GradientBrushFactory.Create(paint, new Avalonia.Rect(0,0,painted.Width,painted.Height), p =>
                    {
                        var v=ReflectionGeometry.RotateVector(new Core.Point(p.X-shape.PositionX,p.Y-shape.PositionY),-ReflectionGeometry.VisualRotation(shape));
                        return new Core.Point(v.X+painted.Width/2,v.Y+painted.Height/2);
                    });
                else painted.Fill = GradientBrushFactory.Create(paint, painted.RenderedGeometry?.Bounds ?? default);
            }
            control.Tag = shape;
        }

        return control == null ? null : ShadowPresenter.Wrap(DocumentAffineRendering.Apply(control, shape), shape);
    }

    private static PathFigure CreatePathFigure(ITypedPathShape path)
    {
        var corners = path.RoundedGeometry.Corners;
        var figure = new PathFigure
        {
            StartPoint = new Avalonia.Point(corners[0].TangentOut.X, corners[0].TangentOut.Y),
            IsClosed = path.IsClosed
        };
        var edgeCount = path.IsClosed ? corners.Count : corners.Count - 1;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % corners.Count;
            if (path.Segments[edge] is PathCubicBezierSegment cubic)
                figure.Segments!.Add(new BezierSegment
                {
                    Point1 = new Avalonia.Point(cubic.Control1.X, cubic.Control1.Y),
                    Point2 = new Avalonia.Point(cubic.Control2.X, cubic.Control2.Y),
                    Point3 = new Avalonia.Point(corners[next].TangentIn.X, corners[next].TangentIn.Y)
                });
            else figure.Segments!.Add(new LineSegment
                { Point = new Avalonia.Point(corners[next].TangentIn.X, corners[next].TangentIn.Y) });
        }
        return figure;
    }

    internal static double ShapeVisualOpacity(IShape shape, bool isPreview) =>
        shape.VisualStyle.Opacity * (isPreview ? 0.65 : 1);

    internal static IBrush? ShapeStrokeBrush(IShape shape) => !shape.VisualStyle.Stroke.IsEnabled
        ? null : ToBrush(shape.VisualStyle.Stroke.Color);

    private static IBrush? ShapeFillBrush(IShape shape, bool canFill) => canFill && shape.VisualStyle.FillEnabled
        ? ToBrush(shape.VisualStyle.FillColor) : null;

    private static SolidColorBrush ToBrush(VectorColor color) =>
        new(Color.FromArgb(color.A, color.R, color.G, color.B));

    internal static TextDecorationCollection? CreateTextDecorations(ITextShape text)
    {
        if (!text.IsUnderline && !text.IsOverlineEnabled && !text.IsStrikethrough) return null;
        var result = new TextDecorationCollection();
        if (text.IsUnderline)
            foreach (var decoration in TextDecorations.Underline) result.Add(decoration);
        if (text.IsOverlineEnabled)
            foreach (var decoration in TextDecorations.Overline) result.Add(decoration);
        if (text.IsStrikethrough)
            foreach (var decoration in TextDecorations.Strikethrough) result.Add(decoration);
        return result;
    }

    private static void MeasureTextRenderBounds(ITextShape text)
    {
        var resolved=TextFontResolver.Resolve(text.FontFamilyName);
        var visual=new VectorTextControl(text,resolved.Family);
        visual.Measure(Avalonia.Size.Infinity);
        visual.UpdateDocumentRenderMetrics(resolved.RenderedFamilyName,resolved.IsRequestedFamilyAvailable);
    }

    internal static Transform CreateTextTransform(ITextShape text)
    {
        var transforms = new TransformGroup();
        transforms.Children.Add(new ScaleTransform(text.ScaleX, text.ScaleY * (text.Reflection.FlipY ? -1 : 1)));
        transforms.Children.Add(new RotateTransform(ReflectionGeometry.VisualRotation(text)));
        return transforms;
    }

    private void ConfigureTextContextMenu(ITextShape text)
    {
        void RunAfterMenuRouting(Action action) =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _selectionService.Select((IShape)text);
                _selectedShapes = new List<IShape> { (IShape)text };
                UpdateSelectionUI();
                action();
            }, Avalonia.Threading.DispatcherPriority.Input);

        var locked = _shapeProperties?.IsAspectRatioLocked ?? true;
        CanvasViewport.SetTextContextMode(new TextContextMenuState(
            AspectRatioMenuHeader(locked), locked, text.IsBold, text.IsItalic,
            text.IsUnderline, text.IsOverlineEnabled, text.IsStrikethrough,
            text.IsHighlightEnabled, text.TextAlignment));
        CanvasViewport.TextContextActions = new TextContextActions(
            () => RunAfterMenuRouting(() => BeginInlineTextEditing(text, selectAll: false)),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.IsAspectRatioLocked = !_shapeProperties.IsAspectRatioLocked; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextBold = !text.IsBold; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextItalic = !text.IsItalic; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextUnderline = !text.IsUnderline; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextOverline = !text.IsOverlineEnabled; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextStrikethrough = !text.IsStrikethrough; }),
            () => RunAfterMenuRouting(() => { if (_shapeProperties != null) _shapeProperties.TextHighlightEnabled = !text.IsHighlightEnabled; }),
            () => RunAfterMenuRouting(() => _shapeProperties?.SetTextAlignment(TextHorizontalAlignment.Left)),
            () => RunAfterMenuRouting(() => _shapeProperties?.SetTextAlignment(TextHorizontalAlignment.Center)),
            () => RunAfterMenuRouting(() => _shapeProperties?.SetTextAlignment(TextHorizontalAlignment.Right)));
    }

    private async Task ConvertSelectionToPathAsync()
    {
        if (_viewModel == null || !CanConvertSelectionToPath()) return;
        var selected = _selectionService.GetSelectedShapes();
        // Replacement notifications can change the live selection for any source,
        // including a primitive in a mixed selection. Keep the transaction's input stable.
        selected = selected.ToArray();
        if (selected.Count == 0 || selected.All(shape => shape is ITypedPathShape) || !CanEditSelection(ShapeEditingLocks.All)) return;
        try
        {
            var converter = new TextToPathConverter(_userFontLibrary);
            var result = ShapeConversionService.ConvertSelection(_viewModel.Document, selected.Where(s=>s is not VectorMasterShape).ToArray(), converter.Convert);
            if (!result.Mutated) return;
            _selectionService.DeselectAll();
            var unchanged=selected.Where(s=>!result.Mutations!.Any(m=>ReferenceEquals(m.Source,s))).ToArray();
            var results=selected.SelectMany(s=>result.Mutations!.FirstOrDefault(m=>ReferenceEquals(m.Source,s))?.Replacements??new[]{s}).ToArray();
            foreach (var shape in results) _selectionService.AddToSelection(shape);
            _selectedShapes = results.ToList();
            _viewModel.Document.History.Record(new ShapeConversionHistoryCommand(_viewModel.Document, result.Mutations!,
                shapes=>SelectHistoryShapes(shapes.Concat(unchanged).ToArray())));
            _viewModel.Document.NotifyModified();
            _objectBrowser?.RefreshTree(); _shapeProperties?.Refresh(); UpdateSelectionUI(); RedrawShapes();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            if (exception is DynamicArrayComplexityException) { ArrayRefusal(); return; }
            await ShowMessage("Conversion impossible", exception.Message);
        }
    }

    private void SelectHistoryShapes(IReadOnlyList<IShape> shapes)
    {
        if (_compositePathEditing != null) ExitPathEditing();
        if (_viewModel == null) return;
        new DocumentSelectionSnapshot(shapes).Restore(_viewModel.Document, _selectionService);
        _selectedShapes = _selectionService.GetSelectedShapes().ToList();
    }

    private async void CheckSelectedPathTopology()
    {
        var selected = _selectionService.GetSelectedShapes();
        var open = selected.Where(shape => ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Open).ToArray();
        var closed = selected.Where(shape => ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed).ToArray();
        var message = open.Length == 0 ? $"{closed.Length} objet(s) fermé(s)."
            : closed.Length == 0 ? $"{open.Length} objet(s) ouvert(s) : {string.Join(", ", open.Select(shape => shape.Name))}."
            : $"Sélection mixte : {closed.Length} fermé(s), {open.Length} ouvert(s) : {string.Join(", ", open.Select(shape => shape.Name))}.";
        await ShowMessage("Vérifier la fermeture", message);
    }

    internal static string AspectRatioMenuHeader(bool isLocked) => isLocked
        ? "🔒 Conserver les proportions"
        : "🔓 Proportions libres";

    private static void AddStrokeMarkerGeometry(GeometryGroup group, StrokeMarkerGeometry? marker)
    {
        if (marker == null) return;
        if (marker.Radius > 0)
        {
            group.Children.Add(new EllipseGeometry
            {
                Center = new Avalonia.Point(marker.Center.X, marker.Center.Y),
                RadiusX = marker.Radius,
                RadiusY = marker.Radius
            });
            return;
        }
        if (marker.Points.Count < 2) return;
        var figure = new PathFigure
        {
            StartPoint = new Avalonia.Point(marker.Points[0].X, marker.Points[0].Y),
            IsClosed = marker.IsClosed,
            IsFilled = marker.IsFilled
        };
        foreach (var point in marker.Points.Skip(1))
            figure.Segments!.Add(new LineSegment { Point = new Avalonia.Point(point.X, point.Y) });
        var path = new PathGeometry();
        path.Figures!.Add(figure);
        group.Children.Add(path);
    }

    private VectorTextControl.LayoutPass? _drawingTextPass;

    private void RedrawShapes()
    {
        if (_resizePreview != null) { RefreshResizePreviewOverlay(); return; }
        ClearTranslationVisuals();
        if(DenseDragActive){UpdateDenseDrag();return;}
        if(_denseDragFrame!=null||_denseDragOffset!=null)ClearDenseDragVisuals();
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.RedrawShapes");
        using var hierarchy = new DocumentHierarchyReadScope();
        _shapeProperties?.SetPathNodeSelection(_compositePathEditing == null ? _pathNodeEditing?.Path : null, _pathNodeEditing?.SelectedNodeIds);
        if (DrawingCanvas == null || _viewModel == null)
            return;

        var selectionRect = _selectionRect;

        using (new LinkedCloneReadScope())
        {
            var previous = _drawingTextPass;
            _drawingTextPass = new();
            try { SynchronizeDrawingVisuals(selectionRect); }
            finally { _drawingTextPass = previous; }
            PublishPointerIndex();
        }
        DrawActiveGroupIndicator();

        RefreshPathInteractionVisuals();
        DrawInlineTextEditingOverlay();
        DrawBooleanPreview();
        DrawSmartCutPreview();
        DrawContourToolPreview();
        DrawSymmetryPreview();
        if (_guideDuplicationPreview != null && !DrawingCanvas.Children.Contains(_guideDuplicationPreview))
            DrawingCanvas.Children.Add(_guideDuplicationPreview);

        if (selectionRect != null && !DrawingCanvas.Children.Contains(selectionRect))
        {
            DrawingCanvas.Children.Add(selectionRect);
        }

        RefreshTransformationSelection();
        DrawTextPathHandle();
        _shapeProperties?.NotifyTextPathProperties();
        RefreshRepeatWarnings();
        UpdateShapeCount();
    }

    private void RefreshTransformationSelection()
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("MainWindow.axaml.RefreshTransformationSelection");
        using var geometryReads = new PathGeometryCache.ReadScope();
        var selectedShapes = _selectionService.GetSelectedShapes();
        IReadOnlyList<IShape> transformShapes = !IsFinalArtworkPreview && _dragCreationTool == null && !_textTool.IsCreationActive &&
            _pathCreation == null && _cropImage==null && _colorTool == ColorTool.None && !_symmetryActive && !_booleanActive && !_contourActive && !_smartCutActive && TransformationOverlayModePolicy.ShowGlobalHandles(_pathNodeEditing != null) && _inlineTextEditor == null
            ? EffectiveTransformShapes(selectedShapes).Where(IsArtworkNodeInteractive).ToArray()
            : Array.Empty<IShape>();
        var aggregateBounds = transformShapes.Count > 1 ? CanvasViewportControl.SelectionBounds(transformShapes) : (ShapeBounds?)null;
        var linkSelection = HasLinkedCompanions(selectedShapes) ? LinkedTransformRoots(selectedShapes) : selectedShapes;
        _groupTransformationState.UpdateSelection(linkSelection, transformShapes, aggregateBounds);
        RefreshAdvancedSelection(linkSelection);
        ShapeBounds? selectionVisualBounds = null;
        if (transformShapes.Count > 0 && selectedShapes.Any(shape => shape is IGroupShape))
        {
            var visuals = DrawingCanvas.Children.Where(c => c.Tag is IShape).GroupBy(c => (IShape)c.Tag!)
                .ToDictionary(g => g.Key, g => g.First());
            selectionVisualBounds = GroupVisualBounds.Measure(selectedShapes, shape => visuals.GetValueOrDefault(shape), useExistingLayout: true);
        }
        CanvasViewport.SetTransformationSelection(transformShapes, _groupTransformationState.RotationPivot, selectionVisualBounds, aggregateBounds);
    }


    private readonly PathInteractionVisuals _pathInteractionVisuals = new();

    private void RefreshPathInteractionVisuals()
    {
        if (DrawingCanvas == null) return;
        RefreshPathNodeSmartGuideFeedback();
        RefreshShapeMoveSmartGuideFeedback();
        _pathInteractionVisuals.Refresh(DrawingCanvas, () =>
        {
            if (_measurement.IsActive) return;
            DrawPathCreationPreview();
            DrawPathExtensionPreview();
            DrawSelectedPathSegment();
            DrawPathInsertionPreview();
            DrawNodeDeletionPreview();
            DrawPathNodeHandles();
            DrawPathAlignmentGuides();
            DrawBezierControls();
        });
    }

    private Rectangle? _activeGroupIndicator;

    private void DrawActiveGroupIndicator()
    {
        var previousIndex = _activeGroupIndicator == null ? -1 : DrawingCanvas.Children.IndexOf(_activeGroupIndicator);
        if (_activeGroupIndicator != null) DrawingCanvas.Children.Remove(_activeGroupIndicator);
        _activeGroupIndicator = null;
        if (!_editingPreferences.EditingGuides.ShowSelectionFrame) return;
        if (_groupEditPath.Count == 0 || DrawingCanvas == null) return;
        var visualBounds = GroupVisualBounds.Measure(new[] { _groupEditPath[^1] },
            shape => _pointerVisuals.GetValueOrDefault(shape), useExistingLayout: true);
        if (visualBounds == null) return;
        var bounds = visualBounds.Value;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var frame = new Rectangle
        {
            Width = bounds.Width,
            Height = bounds.Height,
            Stroke = new SolidColorBrush(Color.FromArgb(180, 80, 160, 255)),
            StrokeThickness = 0.45,
            StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(frame, bounds.MinX);
        Canvas.SetTop(frame, bounds.MinY);
        _activeGroupIndicator = frame;
        if (previousIndex >= 0 && previousIndex <= DrawingCanvas.Children.Count)
            DrawingCanvas.Children.Insert(previousIndex,frame);
        else DrawingCanvas.Children.Add(frame);
    }

    private void FinishPathCreation(bool close)
    {
        if (_pathCreation == null) return;
        var path = _pathCreation.Build(close);
        ResetPathCreationTransientState();
        if (path is IShape shape) CommitDrawnShape(shape);
        else CreationHint("Placez au moins deux nœuds pour terminer un tracé.");
        RedrawShapes();
    }

    private void CancelPathCreation() => ResetPathCreationTransientState();

    private void ResetPathCreationTransientState()
    {
        var pointer = _pathCreationPointer;
        _pathCreation = null;
        _pathCreationPointer = null;
        _pathClosureTargetActive = false;
        CreationHint("");
        CanvasViewport.SetTransformationFeedback(null);
        CanvasViewport.SetSnapFeedback(null);
        CanvasViewport.SetSmartGuideFeedback(null);
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        pointer?.Capture(null);
    }


    private void DrawPathCreationPreview()
    {
        if (_pathCreation == null || DrawingCanvas == null || _pathCreation.Points.Count == 0) return;
        var points = new List<Point>();
        foreach (var segment in _pathCreation.Segments)
        {
            var start = _pathCreation.Nodes.First(node => node.Id == segment.StartNodeId).Position;
            var end = _pathCreation.Nodes.First(node => node.Id == segment.EndNodeId).Position;
            var segmentPoints = segment is PathCubicBezierSegment cubic
                ? CubicBezierGeometry.Tessellate(start, cubic.Control1, cubic.Control2, end)
                : new[] { start, end };
            if (points.Count > 0) points.AddRange(segmentPoints.Skip(1)); else points.AddRange(segmentPoints);
        }
        if (points.Count == 0) points.AddRange(_pathCreation.Points);
        var gesturePreview = _pathCreation.PreviewSegmentPoints();
        if (gesturePreview.Count > 0) points.AddRange(gesturePreview.Skip(1));
        else if (_pathCreation.PreviewPoint is { } preview && points[^1].DistanceTo(preview) > GeometryConstants.Tolerance)
            points.Add(preview);
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        if (LayoutGeometrySafety.CanMeasurePolyline(points))
            _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Polyline
        {
            Points = new Avalonia.Collections.AvaloniaList<Avalonia.Point>(points.Select(p => new Avalonia.Point(p.X, p.Y))),
            Stroke = ResolveBrush("AccentBrush", Brushes.DodgerBlue),
            StrokeThickness = EditingInteractionMetrics.ToWorldUnits(1.5, scale),
            StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
            IsHitTestVisible = false
        });
        if (_editingPreferences.EditingGuides.ShowBezierLines && _pathCreation.ActiveTangent is { } tangent &&
            LayoutGeometrySafety.CanMeasureLine(tangent.Anchor, tangent.Control))
        {
            _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Line
            {
                StartPoint = new Avalonia.Point(tangent.Anchor.X, tangent.Anchor.Y),
                EndPoint = new Avalonia.Point(tangent.Control.X, tangent.Control.Y),
                Stroke = ResolveBrush("SecondaryTextBrush", Brushes.Gray),
                StrokeThickness = EditingInteractionMetrics.ToWorldUnits(1, scale),
                IsHitTestVisible = false
            });
        }
        for (var index = 0; index < _pathCreation.Points.Count; index++)
            DrawPathNode(_pathCreation.Points[index], selected: false, active: false,
                hovered: false, endpoint: index == 0 || index == _pathCreation.Points.Count - 1,
                closureTarget: index == 0 && _pathClosureTargetActive);
    }

    private void DrawInlineTextEditingOverlay()
    {
        if (!_editingPreferences.EditingGuides.ShowSelectionFrame) return;
        if (DrawingCanvas == null || _inlineEditedText is not { } text) return;
        var layout = TextEditingOverlayLayout.Create(text, _inlineTextEditor != null,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        if (layout == null) return;
        var points = new Avalonia.Collections.AvaloniaList<Avalonia.Point>(
            layout.WorldPoints.Select(point => AffineGeometry.ToWorld(text,point)).Select(point => new Avalonia.Point(point.X, point.Y)));
        points.Add(points[0]);
        _inlineTextEditingOverlay = CreateTextEditingOverlayControl(layout, points,
            ResolveBrush("AccentBrush", Brushes.DodgerBlue));
        DrawingCanvas.Children.Add(_inlineTextEditingOverlay);
    }

    internal static Avalonia.Controls.Shapes.Polyline CreateTextEditingOverlayControl(
        TextEditingOverlayLayout layout,
        Avalonia.Collections.AvaloniaList<Avalonia.Point> closedPoints,
        IBrush accentBrush) => new()
        {
            Points = closedPoints,
            Stroke = accentBrush,
            StrokeThickness = layout.StrokeThicknessWorld,
            Opacity = layout.Opacity,
            Fill = null,
            IsHitTestVisible = false
        };

    private void DrawPathExtensionPreview()
    {
        if (_pathExtension?.PreviewPoint is not { } preview || DrawingCanvas == null) return;
        var anchor = _pathExtension.Anchor;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Line
        {
            StartPoint = new Avalonia.Point(anchor.X, anchor.Y), EndPoint = new Avalonia.Point(preview.X, preview.Y),
            Stroke = ResolveBrush("AccentBrush", Brushes.DodgerBlue),
            StrokeThickness = EditingInteractionMetrics.ToWorldUnits(1.5, scale),
            StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
            IsHitTestVisible = false
        });
    }

    private void DrawPathNodeHandles()
    {
        if (_pathNodeEditing == null) return;
        using var timing=InteractionPerformance.Measure("PathEditing.NodeHandles");
        var paths = _nodeEditingGroup == null ? new[] { _pathNodeEditing.Path }
            : GroupHierarchy.VisibleLeaves(_nodeEditingGroup).OfType<ITypedPathShape>().ToArray();
        var dense = paths.Sum(p=>p.Nodes.Count) > 128;
        var individualPlaced = false;
        foreach (var path in paths)
        {
        var matrix = AffineGeometry.EffectiveTransform(path);
        var palette = new PathNodePalette(ResolveBrush("AccentBrush",Brushes.DodgerBlue),ResolveBrush("PanelBackground",Brushes.White),ResolveBrush("PrimaryTextBrush",Brushes.Black));
        foreach (var contour in ContourGeometry.Contours(path))
        for (var index = 0; index < contour.Nodes.Count; index++)
        {
            // Compound.Nodes materializes every contour. Traverse native
            // contours once while retaining the real editing owner and frame.
            var node = contour.Nodes[index];
            var active = ReferenceEquals(path, _pathNodeEditing.Path);
            var selected = active && _pathNodeEditing.SelectedNodeIds.Contains(node.Id);
            var visible = DrawPathNode(node.Position, PathNodeVisualStateResolver.Resolve(contour, index,
                selected, active && _pathNodeEditing.IsDragging && selected, active && _hoveredPathNodeId == node.Id,
                active && _pathClosureTargetActive && _pathExtension?.OppositeEndpointNodeId == node.Id), node.NodeType, node.Id, path, dense && individualPlaced, palette, matrix);
            if (visible) individualPlaced = true;
        }
        }
    }

    private void DrawSelectedPathSegment()
    {
        if (!_editingPreferences.EditingGuides.ShowSelectionFrame) return;
        if (DrawingCanvas == null || _pathSegmentEditing?.SelectedSegment is not { } segment || _pathNodeEditing == null) return;
        var p0 = _pathNodeEditing.Path.Nodes.First(n => n.Id == segment.StartNodeId).Position;
        var p1 = _pathNodeEditing.Path.Nodes.First(n => n.Id == segment.EndNodeId).Position;
        IReadOnlyList<Point> points = segment is PathCubicBezierSegment cubic
            ? CubicBezierGeometry.Tessellate(p0, cubic.Control1, cubic.Control2, p1)
            : new[] { p0, p1 };
        _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Polyline
        {
            Points = new Avalonia.Collections.AvaloniaList<Avalonia.Point>(points.Select(p=>AffineGeometry.ToWorld(_pathNodeEditing.Path,p)).Select(p => new Avalonia.Point(p.X, p.Y))),
            Stroke = ResolveBrush("AccentBrush", Brushes.DodgerBlue),
            StrokeThickness = EditingInteractionMetrics.ToWorldUnits(2, CanvasViewport.ViewportState.EffectivePixelsPerMillimeter),
            Opacity = .75, IsHitTestVisible = false
        });
    }

    private void DrawPathInsertionPreview()
    {
        if (!_editingPreferences.EditingGuides.ShowNodes) return;
        if (DrawingCanvas == null || _pathInsertionPreviewPoint is not { } point) return;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var diameter = EditingInteractionMetrics.ToWorldUnits(7, scale);
        var marker = new Ellipse { Width = diameter, Height = diameter,
            Fill = ResolveBrush("AccentBrush", Brushes.DodgerBlue),
            Stroke = ResolveBrush("PanelBackground", Brushes.White),
            StrokeThickness = EditingInteractionMetrics.ToWorldUnits(1, scale), IsHitTestVisible = false };
        PathInteractionVisuals.PlaceMarker(marker, AffineGeometry.ToWorld(_pathNodeEditing!.Path,point), 7, scale);
        _pathInteractionVisuals.Add(marker);
    }

    private void DrawBezierControls()
    {
        if (DrawingCanvas == null || _pathSegmentEditing?.SelectedSegment is not PathCubicBezierSegment cubic || _pathNodeEditing == null) return;
        var path = _pathNodeEditing.Path;
        var p0 = path.Nodes.First(n => n.Id == cubic.StartNodeId).Position;
        var p1 = path.Nodes.First(n => n.Id == cubic.EndNodeId).Position;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var guideBrush = ResolveBrush("SecondaryTextBrush", Brushes.Gray);
        if (_editingPreferences.EditingGuides.ShowBezierLines)
        foreach (var pair in new[] { (AffineGeometry.ToWorld(path,p0), AffineGeometry.ToWorld(path,cubic.Control1)), (AffineGeometry.ToWorld(path,p1), AffineGeometry.ToWorld(path,cubic.Control2)) })
            _pathInteractionVisuals.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Avalonia.Point(pair.Item1.X, pair.Item1.Y),
                EndPoint = new Avalonia.Point(pair.Item2.X, pair.Item2.Y), Stroke = guideBrush,
                StrokeThickness = EditingInteractionMetrics.ToWorldUnits(1, scale), IsHitTestVisible = false });
        if (!_editingPreferences.EditingGuides.ShowBezierHandles) return;
        foreach (var item in new[] { (BezierControlKind.Control1, cubic.Control1), (BezierControlKind.Control2, cubic.Control2) })
        {
            var active = _pathSegmentEditing.IsDragging && _hoveredBezierControl?.Kind == item.Item1;
            var hovered = _hoveredBezierControl is { } hover && hover.SegmentId == cubic.Id && hover.Kind == item.Item1;
            var state = active ? BezierControlVisualState.Active : hovered ? BezierControlVisualState.Hover : BezierControlVisualState.Normal;
            var diameter = EditingInteractionMetrics.ToWorldUnits(BezierControlVisualMetrics.ScreenDiameter(state), scale);
            var handle = _pathInteractionVisuals.Marker((cubic.Id, item.Item1));
            handle.Width = handle.Height = diameter;
            handle.Fill = active ? ResolveBrush("AccentBrush", Brushes.DodgerBlue) : ResolveBrush("PanelBackground", Brushes.White);
            handle.Stroke = ResolveBrush("AccentBrush", Brushes.DodgerBlue);
            handle.StrokeThickness = EditingInteractionMetrics.ToWorldUnits(active ? 2 : 1, scale);
            PathInteractionVisuals.PlaceMarker(handle, AffineGeometry.ToWorld(path,item.Item2), BezierControlVisualMetrics.ScreenDiameter(state), scale);
            _pathInteractionVisuals.Add(handle);
        }
    }

    private void DrawPathNode(Point position, bool selected, bool active, bool hovered,
        bool endpoint = false, bool closureTarget = false)
    {
        if (DrawingCanvas == null) return;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var state = active ? PathNodeVisualState.Active : selected ? PathNodeVisualState.Selected
            : closureTarget ? PathNodeVisualState.ClosureTarget : hovered ? PathNodeVisualState.Hover
            : endpoint ? PathNodeVisualState.FreeEndpoint : PathNodeVisualState.Normal;
        DrawPathNode(position, state);
    }

    private readonly record struct PathNodePalette(IBrush Accent, IBrush Background, IBrush Text);
    private bool DrawPathNode(Point position, PathNodeVisualState state, BezierNodeType nodeType = BezierNodeType.Angle, Guid? nodeId = null, ITypedPathShape? owner = null, bool batched = false, PathNodePalette? palette = null, DocumentAffine? matrix = null)
    {
        if (matrix is { } frame) position = frame.Apply(position);
        else if(owner != null || _pathNodeEditing != null)position=AffineGeometry.ToWorld(owner ?? _pathNodeEditing!.Path,position);
        if (!_editingPreferences.EditingGuides.ShowNodes) return false;
        if (DrawingCanvas == null) return false;
        if (!LayoutGeometrySafety.IsFinite(position)) return false;
        var scale = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var diameter = EditingInteractionMetrics.ToWorldUnits(PathNodeVisualMetrics.ScreenDiameter(state), scale);
        if (!LayoutGeometrySafety.IsValidSize(diameter, diameter)) return false;
        var screen = CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(position.X, position.Y));
        var viewport = CanvasViewport.InteractionSurface.Bounds;
        if (screen.X < -16 || screen.Y < -16 || screen.X > viewport.Width + 16 || screen.Y > viewport.Height + 16) return false;
        var colors = palette ?? new PathNodePalette(ResolveBrush("AccentBrush",Brushes.DodgerBlue),ResolveBrush("PanelBackground",Brushes.White),ResolveBrush("PrimaryTextBrush",Brushes.Black));
        var fill = state is PathNodeVisualState.Selected or PathNodeVisualState.Active or PathNodeVisualState.ClosureTarget
                ? colors.Accent : colors.Background;
        var stroke = state is PathNodeVisualState.FreeEndpoint or PathNodeVisualState.ClosureTarget
                ? colors.Accent : colors.Text;
        var thickness = EditingInteractionMetrics.ToWorldUnits(state == PathNodeVisualState.Active ? 2 : 1, scale);
        if (batched) _pathInteractionVisuals.AddMarker(new(position,diameter,fill,stroke,thickness));
        else
        {
        var node = nodeId is { } key ? _pathInteractionVisuals.Marker(_nodeEditingGroup != null && owner != null ? (owner, key) : (object)key) : new Ellipse();
        node.Width = node.Height = diameter;
        node.Fill = fill; node.Stroke = stroke; node.StrokeThickness = thickness;
        node.IsHitTestVisible = false;
        PathInteractionVisuals.PlaceMarker(node, position, PathNodeVisualMetrics.ScreenDiameter(state), scale);
        _pathInteractionVisuals.Add(node);
        }
        if (state is PathNodeVisualState.Selected or PathNodeVisualState.Active && nodeType != BezierNodeType.Angle)
        {
            var label = new TextBlock
            {
                Text = nodeType == BezierNodeType.Smooth ? "L" : "S",
                FontSize = EditingInteractionMetrics.ToWorldUnits(9, scale),
                Foreground = colors.Accent,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, position.X + diameter * .7);
            Canvas.SetTop(label, position.Y - diameter * .9);
            _pathInteractionVisuals.Add(label);
        }
        return true;
    }

    private IBrush ResolveBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, out var value) && value is IBrush brush ? brush : fallback;

    private PathInteractionTarget ResolvePathTarget(Avalonia.Point screenPoint) =>
        _pathNodeEditing == null ? default : PathInteractionTargetResolver.Resolve(
            _pathNodeEditing.Path, _pathSegmentEditing?.SelectedSegment, CanvasViewport.ViewportState, screenPoint);

    private Guid? HitTestPathNode(Avalonia.Point screenPoint) => ResolvePathTarget(screenPoint).NodeId;

    private Point ClosestPointOnPathSegment(IPathSegment segment, Point point)
    {
        var p0 = _pathNodeEditing!.Path.Nodes.First(node => node.Id == segment.StartNodeId).Position;
        var p1 = _pathNodeEditing.Path.Nodes.First(node => node.Id == segment.EndNodeId).Position;
        return PathSegmentInteractionGeometry.ClosestPoint(segment, p0, p1, point);
    }

    private bool IsNearScreenPoint(Avalonia.Point screen, Point world, double tolerance) =>
        ScreenDistance(CanvasViewport.ViewportState.WorldToScreen(new Avalonia.Point(world.X, world.Y)), screen) <= tolerance;

    private static double ScreenDistance(Avalonia.Point first, Avalonia.Point second)
    {
        var dx = first.X - second.X; var dy = first.Y - second.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private IReadOnlyList<IShape> EffectiveTransformShapes(IReadOnlyList<IShape> selected)
    {
        using var hierarchy = new DocumentHierarchyReadScope();
        if (HasLinkedCompanions(selected))
        {
            if (!CanTransformLinked(selected, ShapeEditingLocks.None)) return [];
            var roots = LinkedTransformRoots(selected);
            if (roots.Length > 1) return roots;
            selected = roots;
        }
        return selected.SelectMany(shape => shape is DynamicArrayShape ? new[] { shape } : shape is IGroupShape group
            ? IsEffectivelyLocked(group) ? Array.Empty<IShape>() : GroupHierarchy.LogicalLeaves(group).Where(leaf => !IsEffectivelyLocked(leaf))
            : IsEffectivelyLocked(shape) ? Array.Empty<IShape>() : new[] { shape }).Distinct().ToArray();
    }

    // Errors, important remarks and explicitly requested diagnostics only.
    // Normal successful operations return directly to the workflow.
    private async Task ShowMessage(string title, string message)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 400,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true
        };

        var panel = new StackPanel
        {
            Margin = new Avalonia.Thickness(20)
        };

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 0, 0, 20)
        });

        var btnOk = new Button
        {
            Content = "OK",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            MinWidth = 80,
            IsDefault = true,
            IsCancel = true
        };
        btnOk.Click += (s, ev) => dialog.Close();
        panel.Children.Add(btnOk);

        dialog.Content = panel;
        WindowUx.Prepare(dialog);
        await dialog.ShowDialog(this);
    }

    // ============================================
    // CHANGEMENT DE LANGUE
    // ============================================

    private void OnLanguageFrench(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("fr");
        UpdateWindowTitle();
    }

    private void OnLanguageEnglish(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("en");
        UpdateWindowTitle();
    }

    private void OnLanguageGerman(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("de");
        UpdateWindowTitle();
    }

    private void OnLanguageSpanish(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("es");
        UpdateWindowTitle();
    }

    private void OnLanguageItalian(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("it");
        UpdateWindowTitle();
    }

    private void OnLanguagePortuguese(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("pt");
        UpdateWindowTitle();
    }

    private void OnLanguageDutch(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("nl");
        UpdateWindowTitle();
    }

    private void OnLanguagePolish(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("pl");
        UpdateWindowTitle();
    }

    private void OnLanguageJapanese(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("ja");
        UpdateWindowTitle();
    }

    private void OnLanguageChinese(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        App.SetLanguage("zh");
        UpdateWindowTitle();
    }

    private void UpdateWindowTitle()
    {
        RefreshStatusBarPremium();
        Title = DocumentWindowTitle.Format(_workshopEditorOpened ? _viewModel?.Document : null);
        RefreshTabLabel();
        WorkspaceStatusBar.SetSaveState(SaveProjectMenu.Command!, _viewModel?.Document.IsModified == true);
    }

    private void OnDocumentStateChanged(object? sender, EventArgs e)
    {
        ScheduleTabThumbnail();
        using var performance=InteractionPerformance.Measure("Document.UIStateChanged");
        if (sender is Document changedDocument) TrackProjectRecovery(changedDocument);
        QueueFinalExportRefresh();
        if (sender is Document workshopDocument)
        {
            RefreshWorkshopFooter(workshopDocument);
            RefreshBasePaintPanel(workshopDocument);
            RefreshStudioLayerProperties(workshopDocument);
        }
        CanvasViewport.ClearImportFeedback();
        ImageDocumentChanged();
        if (_smartCutActive) CancelSmartCut();
        if (_viewModel != null) CanvasViewport.SetDocumentSize(_viewModel.Document.WidthMm, _viewModel.Document.HeightMm,
            _viewModel.Document.PageBounds.MinX, _viewModel.Document.PageBounds.MinY);
        if (_propertyUpdateDepth > 0)
        {
            _propertyDocumentChanged = true;
            return;
        }
        // A retained rigid translation changes positions and history, not the
        // selection's types, styles, locks or command eligibility. Publish the
        // canonical render/index once without rebuilding those unchanged panels.
        if(_finishingPropertyUpdate&&_propertyUpdateKind==PropertyUpdateKind.Translation)
        {
            UpdateWindowTitle();
            UpdateHistoryUi();
            _shapeProperties?.RefreshTranslation();
            UpdateSelectionInformation(refreshCommands:false);
            RedrawShapes();
            return;
        }
        RefreshLockCommands();
        RefreshRepeatWarnings();
        if (_pathNodeEditing != null && !CanEditShape(_pathNodeEditing.Path, ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position)) ExitPathEditing();
        _colorsPanel?.RefreshDocumentColors();RefreshGlass();
        if(_mode9==4&&_demo9.IsEffectivelyVisible)Preview9();
        if (_symmetryActive && _symmetrySession?.IsCurrent() != true) CancelSymmetry();
        RefreshBooleanPreviewSources();
        RefreshContourSources();
        UpdateWindowTitle();
        UpdateHistoryUi();
        UpdateActiveLayerIndicator();
        if (_viewModel == null) return;
        foreach (var shape in _selectionService.GetSelectedShapes().Where(shape => !IsShapeEffectivelyVisible(shape)).ToArray())
            _selectionService.RemoveFromSelection(shape);
        _selectedShapes = _selectionService.GetSelectedShapes().ToList();
        if (!TryRefreshPropertyPaint() && !TryRefreshEditedPathChange())
        {
            UpdateSelectionUI();
            RedrawShapes();
        }
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => Undo();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => Redo();
    private void Undo()
    {
        using var performance=InteractionPerformance.Measure("Command.Undo");
        if (IsFinalArtworkPreview || _viewModel?.Document.History.CanUndo != true) return;
        CancelPathEditingGesture();
        var localState = _viewModel.Document.History is History { UndoRestoresShapeState: true };
        var grouping = _viewModel.Document.History.UndoName is "Grouper" or "Dégrouper";
        using var update = grouping || localState ? BeginPropertyUpdate(PropertyUpdateKind.Geometry) : null;
        using var browser = grouping ? _objectBrowser?.DeferRefresh() : null;
        _viewModel.Document.History.Undo();
        if (localState) { _propertyDocumentChanged = true; UpdateHistoryUi(); }
        else RefreshAfterHistory();
    }
    private void Redo()
    {
        using var performance=InteractionPerformance.Measure("Command.Redo");
        if (IsFinalArtworkPreview || _viewModel?.Document.History.CanRedo != true) return;
        CancelPathEditingGesture();
        var localState = _viewModel.Document.History is History { RedoRestoresShapeState: true };
        var grouping = _viewModel.Document.History.RedoName is "Grouper" or "Dégrouper";
        using var update = grouping || localState ? BeginPropertyUpdate(PropertyUpdateKind.Geometry) : null;
        using var browser = grouping ? _objectBrowser?.DeferRefresh() : null;
        _viewModel.Document.History.Redo();
        if (localState) { _propertyDocumentChanged = true; UpdateHistoryUi(); }
        else RefreshAfterHistory();
    }
    private void RefreshAfterHistory()
    {
        using var performance=InteractionPerformance.Measure("History.RefreshUI");
        UpdateTeamContext();
        SelectHistoryShapes(_selectionService.GetSelectedShapes());
        _isSynchronizingObjectBrowserSelection = true;
        try { _objectBrowser?.RefreshTree(); }
        finally { _isSynchronizingObjectBrowserSelection = false; }
        SynchronizeObjectBrowserSelection();
        _shapeProperties?.Refresh();
        UpdateSelectionUI(); UpdateShapeCount(); RedrawShapes(); UpdateHistoryUi();
    }
    private void UpdateHistoryUi()
    {
        if (_viewModel == null) return;
        (UiCommands.FindCommand("edit.undo") as UiCommand)?.RaiseCanExecuteChanged();
        (UiCommands.FindCommand("edit.redo") as UiCommand)?.RaiseCanExecuteChanged();
        UndoMenuItem.IsEnabled = _viewModel.Document.History.CanUndo;
        RedoMenuItem.IsEnabled = _viewModel.Document.History.CanRedo;
        UndoMenuItem.Header = _viewModel.Document.History.UndoName is { } undo ? $"{HistoryText("History.Undo")} {HistoryText(HistoryLabels.ResourceKey(undo))}" : HistoryText("History.Undo");
        RedoMenuItem.Header = _viewModel.Document.History.RedoName is { } redo ? $"{HistoryText("History.Redo")} {HistoryText(HistoryLabels.ResourceKey(redo))}" : HistoryText("History.Redo");
        RefreshHistoryMenu();
    }

    private void UpdateActiveLayerIndicator()
    {
        if (_viewModel?.GetActiveLayer() is { } layer)
        {
            _activeLayerIndicator.Refresh(layer);
            CanvasViewport.SetActiveLayerIndicator(_activeLayerIndicator.Name, _activeLayerIndicator.Color);
        }
    }

    private bool IsShapeEffectivelyVisible(IShape shape)
    {
        if (!shape.IsVisible || _viewModel == null) return false;
        var location = DocumentHierarchyLocator.Find(_viewModel.Document, shape);
        return location != null && location.Layer.IsVisible && location.Ancestors.All(group => group.IsVisible);
    }

    // ============================================
    // CENTRER L'OBJET
    // ============================================

    private void CenterSelectedShape()
    {
        if (DrawingCanvas == null || _selectedShapes.Count == 0 || _viewModel == null)
            return;
        if (!CanEditSelection(ShapeEditingLocks.Position)) return;
        if (HasLinkedCompanions(_selectedShapes))
        {
            if (!CanTransformLinked(_selectedShapes, ShapeEditingLocks.Position, explain: true)) return;
            var roots = LinkedTransformRoots(_selectedShapes);
            var bounds = SelectionBounds(roots);
            ApplyLinkedDelta(roots, DocumentAffine.Translation(_graphicsWorkspace.WidthMm / 2 - bounds.CenterX,
                _graphicsWorkspace.HeightMm / 2 - bounds.CenterY), "Centrer les éléments liés");
            return;
        }

        if (!_workspaceCenteringService.Apply(_selectedShapes, _graphicsWorkspace)) return;
        _viewModel.Document.NotifyModified();
        RedrawShapes();
    }

    private void TrimGroupEditPathToDocument()
    {
        if (_viewModel == null) { _groupEditPath.Clear(); return; }
        for(var i=0;i<_groupEditPath.Count;i++)
        {
            var group=_groupEditPath[i];
            var valid=i==0?_viewModel.Document.Layers.Any(layer=>layer.Shapes.Contains(group)):
                AffineGeometry.Parent(group)==_groupEditPath[i-1]&&_groupEditPath[i-1].Children.Contains(group);
            if(valid)continue;
            _groupEditPath.RemoveRange(i,_groupEditPath.Count-i);break;
        }
    }

    // ============================================
    // MENU CONTEXTUEL (UTILISE LE VIEWMODEL)
    // ============================================

    private void CreateShape(ShapeType type)
    {
        if (IsFinalArtworkPreview) return;
        StopRasterTool();
        if (_viewModel?.Document is Document { Livery: not null }
            && (_artworkView == ArtworkView.TemplateUv || _workshopDisplay != WorkshopDisplay.Composition || _workshopLayout == 1))
            ShowStudioCreation();
        if (_paintDraft != null || _paintMaskTool != PaintMaskTool.None) ResetPaintMaskEdit();
        EndInlineTextEditing();
        CancelImagePlacement();
        CancelDragCreation();
        if (_smartCutActive) CancelSmartCut();
        EndMeasurement();
        if (DrawingCanvas == null || _viewModel == null)
            return;
        CancelPathEditingGesture();
        if (_pathNodeEditing != null) ExitPathEditing();
        // A creation command transfers pointer ownership away from the symmetry preview.
        if (_symmetryActive) CancelSymmetry();
        if (type == ShapeType.Path)
        {
            _textTool.Reset();
            if (_pathCreation != null) CancelPathCreation();
            _pathNodeEditing = null;
            _pathSegmentEditing = null;
            _pathExtension = null;
            CanvasViewport.SetPathNodeContextMode(false);
            _pathCreation = new PathCreationInteraction(_editingPreferences.LineAngularConstraint);
            _pathClosureTargetActive = false;
            CreationHint("Cliquez ou glissez pour placer les nœuds. Entrée termine le tracé.");
            CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross);
            CanvasViewport.InteractionSurface.Focus();
            RedrawShapes();
            return;
        }
        if (type == ShapeType.Text)
        {
            if (_pathCreation != null) CancelPathCreation();
            _pathNodeEditing = null;
            _pathSegmentEditing = null;
            _pathExtension = null;
            _textTool.Reset();
            CanvasViewport.SetPathNodeContextMode(false);
            _textTool.ActivateCreation();
            CreationHint("Cliquez sur le dessin, saisissez votre texte puis validez avec Entrée.");
            CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Ibeam);
            CanvasViewport.InteractionSurface.Focus();
            RedrawShapes();
            return;
        }
        _textTool.Reset();
        if (_pathCreation != null) CancelPathCreation();
        _nodeEditingGroup = null;
        _pathNodeEditing = null;
        _pathSegmentEditing = null;
        _pathExtension = null;
        CanvasViewport.SetPathNodeContextMode(false);
        if ((type is ShapeType.Rectangle or ShapeType.Ellipse &&
                _viewModel.Document is Document { Livery: not null } or Document { LayeredSource: not null })
            || (type is ShapeType.Line or ShapeType.RegularPolygon && _viewModel.Document is Document { Livery: not null }))
        {
            BeginDragCreation(type);
            return;
        }
        CommitDrawnShape(ShapeCatalog.CreateDefault(type, _viewModel.GetDefaultCreationCenter()));
    }

    private void CreateTextAt(OpenDarkLivery.Candidate.Core.Point position)
    {
        if (ShapeCatalog.CreateDefault(ShapeType.Text, position) is not ITextShape text) return;
        if (_viewModel?.Document is Document { Livery: not null })
        {
            var heightInMillimeters = 24 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
            text.FontSize = Math.Clamp(TypographyUnits.MillimetersToPoints(heightInMillimeters),
                TextShape.DefaultFontSize, TextShape.MaxFontSize);
        }
        var fill = SemanticThemeResource.GetBrush(this, "InlineEditorTextBrush");
        if (_viewModel?.Document is Document { Livery: not null } &&
            CanvasViewport.BoundsOverlay.DocumentBackgroundBrush is ISolidColorBrush background)
            fill = WorkspaceBoundsOverlay.IsDarkPaint(background.Color) ? Brushes.White : Brushes.Black;
        ApplyInitialTextFill(text, fill);
        if (!CommitDrawnShape((IShape)text)) return;
        _textTool.CompleteCreation(text);
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
        CreationHint("Entrée valide le texte. Maj + Entrée insère une ligne.");
        BeginInlineTextEditing(text, selectAll: true);
    }

    internal static void ApplyInitialTextFill(ITextShape text, IBrush themeTextBrush)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (themeTextBrush is not ISolidColorBrush solid)
            throw new ArgumentException("La couleur initiale du texte doit être un pinceau uni.", nameof(themeTextBrush));
        var color = solid.Color;
        text.VisualStyle.FillEnabled = true;
        text.VisualStyle.FillColor = new VectorColor(color.R, color.G, color.B, color.A);
    }

    private void BeginInlineTextEditing(ITextShape text, bool selectAll)
    {
        EndInlineTextEditing();
        _textTool.BeginEditing(text);
        _inlineTextHistoryBefore = ShapeStateCapture.Capture((IShape)text);
        _inlineEditedText = text;
        var resolved = TextFontResolver.Resolve(text.FontFamilyName);
        var editorFontSize = InlineEditorFontSize(text.FontSize);
        var editor = new TextBox
        {
            Text = text.Content,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = resolved.Family,
            FontSize = editorFontSize,
            FontWeight = text.IsBold ? FontWeight.Bold : FontWeight.Normal,
            FontStyle = text.IsItalic ? FontStyle.Italic : FontStyle.Normal,
            TextAlignment = text.TextAlignment switch
            {
                TextHorizontalAlignment.Center => TextAlignment.Center,
                TextHorizontalAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left
            },
            // UI-only contrast comes from the dynamic inline editor theme style.
            // Native input, IME, clipboard and caret navigation backend only.
            // VectorTextControl owns every visible editing pixel.
            Opacity = 0,
            RenderTransformOrigin = new Avalonia.RelativePoint(.5, .5, Avalonia.RelativeUnit.Relative),
            RenderTransform = CreateTextTransform(text),
            Tag = text
        };
        editor.Classes.Add("inline-text-editor");
        // Curved caret and character selection are routed through the path layout.
        editor.IsHitTestVisible = false;
        _inlineTextEditor = editor;
        // DrawingSurface normally ignores input so the viewport owns canvas gestures.
        // During text editing it has no background: only the TextPresenter subtree is
        // hit-testable, while clicks in empty space still reach InteractionSurface.
        DrawingCanvas.Background = null;
        DrawingCanvas.IsHitTestVisible = true;
        UpdateInlineTextEditorMetrics(editor, text, updateDocumentMetrics: false);
        editor.TextChanged += OnInlineTextChanged;
        editor.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
            EndInlineTextEditing();
            CanvasViewport.InteractionSurface.Focus();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        editor.PropertyChanged += OnInlineTextEditorPropertyChanged;
        editor.LostFocus += OnInlineTextLostFocus;
        DrawingCanvas.Children.Add(editor);
        CanvasViewport.SetTransformationSelection(Array.Empty<IShape>(), null);
        RedrawShapes();
        editor.Focus();
        if (selectAll) editor.SelectAll();
        else editor.CaretIndex = editor.Text?.Length ?? 0;
    }

    private void OnInlineTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox editor || !ReferenceEquals(editor, _inlineTextEditor) || _inlineEditedText is not { } text)
            return;
        ApplyInlineTextContent(editor, text);
    }

    private void ApplyInlineTextContent(TextBox editor, ITextShape text)
    {
        var content = editor.Text ?? "";
        var before = ShapeStateCapture.Capture((IShape)text);
        if (_textTool.ApplyContent(content))
        {
            try { ValidateDynamicArraySourceEdit(new[] { (IShape)text }); }
            catch (InvalidOperationException) { before.Restore(); editor.Text = text.Content; ArrayRefusal(); return; }
            UpdateInlineTextEditorMetrics(editor, text, updateDocumentMetrics: true);
            _viewModel?.Document.NotifyModified();
            _objectBrowser?.RefreshShape((IShape)text);
            _shapeProperties?.Refresh();
            RedrawShapes();
        }
    }

    private void OnInlineTextEditorPropertyChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _inlineTextEditor) ||
            (e.Property != TextBox.CaretIndexProperty && e.Property != TextBox.SelectionStartProperty &&
             e.Property != TextBox.SelectionEndProperty)) return;
        _inlineTextVisual?.InvalidateVisual();
        if (_inlineTextVisual?.Parent is ShadowPresenter shadow) { shadow.InvalidateMeasure(); shadow.InvalidateVisual(); }
    }

    internal static double InlineEditorFontSize(double canonicalFontSizePoints) =>
        TypographyUnits.PointsToMillimeters(canonicalFontSizePoints);

    private static void UpdateInlineTextEditorMetrics(
        TextBox editor,
        ITextShape text,
        bool updateDocumentMetrics)
    {
        if (updateDocumentMetrics)
        {
            var resolved = TextFontResolver.Resolve(text.FontFamilyName);
            var canonical = new VectorTextControl(text, resolved.Family);
            canonical.Measure(Avalonia.Size.Infinity);
            canonical.UpdateDocumentRenderMetrics(resolved.RenderedFamilyName, resolved.IsRequestedFamilyAvailable);
        }
        var resolvedMetrics = TextFontResolver.Resolve(text.FontFamilyName);
        var visual = new VectorTextControl(text, resolvedMetrics.Family);
        visual.Measure(Avalonia.Size.Infinity);
        TextSpacingLayout.ConfigureEditor(editor,text,resolvedMetrics.Family);
        editor.Width = visual.DesiredSize.Width;
        editor.Height = visual.DesiredSize.Height;
        // Move the invisible input surface by the same local baseline offset as ink.
        // Its natural layout and transform centre stay intact; no document position changes.
        var shift=ReflectionGeometry.RotateVector(new OpenDarkLivery.Candidate.Core.Point(0,
            TextSpacingLayout.BaselineOffset(text)*text.ScaleY*(text.Reflection.FlipY?-1:1)),ReflectionGeometry.VisualRotation(text));
        Canvas.SetLeft(editor, text.PositionX - editor.Width / 2 + shift.X);
        Canvas.SetTop(editor, text.PositionY - editor.Height / 2 + shift.Y);
        editor.RenderTransformOrigin=new Avalonia.RelativePoint(.5,.5,Avalonia.RelativeUnit.Relative);
        editor.RenderTransform=CreateTextTransform(text);
        DocumentAffineRendering.Apply(editor,text);
    }

    private void OnInlineTextLostFocus(object? sender, RoutedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (sender is TextBox editor && ReferenceEquals(editor, _inlineTextEditor) && !editor.IsKeyboardFocusWithin)
                EndInlineTextEditing();
        }, Avalonia.Threading.DispatcherPriority.Input);

    private void EndInlineTextEditing()
    {
        if (_endingInlineTextEditing || _inlineTextEditor == null) return;
        _endingInlineTextEditing = true;
        try
        {
            var editor = _inlineTextEditor;
            editor.TextChanged -= OnInlineTextChanged;
            if (_inlineEditedText is { } text) ApplyInlineTextContent(editor, text);
            editor.PropertyChanged -= OnInlineTextEditorPropertyChanged;
            editor.LostFocus -= OnInlineTextLostFocus;
            DrawingCanvas.Children.Remove(editor);
            DrawingCanvas.IsHitTestVisible = false;
            DrawingCanvas.Background = Brushes.Transparent;
            _inlineTextEditor = null;
            if (_viewModel != null && _inlineEditedText is IShape edited && _inlineTextHistoryBefore != null)
            {
                var after = ShapeStateCapture.Capture(edited);
                RecordShapeHistory("Modifier le texte", new[] { _inlineTextHistoryBefore }, new[] { after }, coalesce: false);
            }
            _inlineTextHistoryBefore = null;
            _inlineEditedText = null;
            _inlineTextVisual = null;
            _inlineTextEditingOverlay = null;
            _textTool.Reset();
            CreationHint("");
            RedrawShapes();
        }
        finally { _endingInlineTextEditing = false; }
    }


    private Point SnapPathCreationPoint(Point candidate)
    {
        if (!_isSnapEnabled || _viewModel == null) return candidate;
        var tolerance = EditingInteractionMetrics.ScreenHitTolerancePx /
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        var anchors = _viewModel.GetAllShapes().SelectMany(ShapeSnapAnchorProvider.GetAnchors).ToArray();
        var pointSnap = _shapeSnapService.FindClosestAnchor(candidate, anchors, tolerance);
        if (pointSnap is { } exact)
        {
            CanvasViewport.SetSnapFeedback(new ShapeSnapResult(
                new SnapAxisResult(exact.Position.X - candidate.X, exact.Position.X, SnapTargetType.ObjectAnchor) { ReferenceAnchor = exact.Anchor },
                new SnapAxisResult(exact.Position.Y - candidate.Y, exact.Position.Y, SnapTargetType.ObjectAnchor) { ReferenceAnchor = exact.Anchor }));
            return exact.Position;
        }
        var pointBounds = new ShapeBounds(candidate.X, candidate.Y, candidate.X, candidate.Y);
        var snap = _shapeSnapService.Calculate(pointBounds, Array.Empty<ShapeBounds>(), _viewModel.Document.Guides,
            tolerance, new ShapeSnapOptions(true, true, false));
        CanvasViewport.SetSnapFeedback(snap.X.Type != SnapTargetType.None || snap.Y.Type != SnapTargetType.None ? snap : null);
        return new Point(candidate.X + snap.X.Correction, candidate.Y + snap.Y.Correction);
    }
}
