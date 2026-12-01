using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Avalonia.VisualTree;
using Avalonia.Threading;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using WorkspaceGuide = OpenDarkLivery.Candidate.Core.WorkspaceGuide;
using GuideOrientation = OpenDarkLivery.Candidate.Core.GuideOrientation;
using ShapeSnapResult = OpenDarkLivery.Candidate.Core.ShapeSnapResult;
using SmartGuideResult = OpenDarkLivery.Candidate.Core.SmartGuideResult;
using SmartGuideAxis = OpenDarkLivery.Candidate.Core.SmartGuideAxis;
using OpenDarkLivery.Candidate.Viewport;
using WorkspaceBounds = OpenDarkLivery.Candidate.Core.GraphicsWorkspaceBounds;
using Shape = OpenDarkLivery.Candidate.Core.IShape;
using ShapeBounds = OpenDarkLivery.Candidate.Core.ShapeBounds;
using PathSegmentKind = OpenDarkLivery.Candidate.Core.PathSegmentKind;
using BezierNodeType = OpenDarkLivery.Candidate.Core.BezierNodeType;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl : UserControl
{
    private const double WheelZoomFactor = 1.1;
    private const double RotationHandleVisualSizeScreenPx = 18;
    private const double HandleVisualSizeScreenPx = 10;
    private const double HoveredHandleVisualSizeScreenPx = 12;
    private const double HandleHaloSizeScreenPx = 18;
    public const double WorkspaceFitMarginScreenPx = 40.0;
    private Point _previousPanPosition;
    private readonly WheelInputNormalizer _zoomWheelInput = new();
    private WorkspaceBounds? _graphicsWorkspace;
    private bool _initialWorkspaceFitScheduled;
    private bool _initialWorkspaceFitCompleted;
    private Shape? _transformationSelection;
    private IReadOnlyList<Shape> _transformationGroup = Array.Empty<Shape>();
    private ShapeBounds? _selectionVisualBounds;
    private OpenDarkLivery.Candidate.Core.Point? _groupRotationPivot;
    private readonly TransformationHandleStateTracker _transformationHandleStates = new();
    private ObservableCollection<WorkspaceGuide>? _guides;
    private WorkspaceGuide? _hoveredGuide;
    private WorkspaceGuide? _activeGuide;
    private WorkspaceGuide? _draftGuide;
    private IPointer? _guidePointer;
    private bool _areGuidesVisible = true;
    private ShapeSnapResult? _snapFeedback;
    private SmartGuideResult? _smartGuideFeedback;
    private readonly TransformationFeedbackState _transformationFeedback = new();
    private readonly PathContextualInformationProvider _pathInformation = new();
    private readonly ContextualInformationService _contextualInformation;
    internal Func<OpenDarkLivery.Candidate.Core.ITypedPathShape,CultureInfo,string>? PathLengthText {get=>_pathInformation.LengthText;set=>_pathInformation.LengthText=value;}
    internal void RefreshContextualInformation()=>RedrawTransformationOverlay();
    private ContextualInteraction _contextualInteraction = ContextualInteraction.Selection;
    private bool _showsContextualInformation = true;
    public static readonly StyledProperty<ICommand?> CreateShapeCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(CreateShapeCommand));
    public static readonly StyledProperty<ICommand?> DeleteSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(DeleteSelectionCommand));
    public static readonly StyledProperty<ICommand?> DuplicateSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(DuplicateSelectionCommand));
    public static readonly StyledProperty<ICommand?> CenterSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(CenterSelectionCommand));
    public static readonly StyledProperty<ICommand?> SelectAllCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(SelectAllCommand));
    public static readonly StyledProperty<ICommand?> ResetSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(ResetSelectionCommand));
    public static readonly StyledProperty<ICommand?> GroupSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(GroupSelectionCommand));
    public static readonly StyledProperty<ICommand?> UngroupSelectionCommandProperty =
        AvaloniaProperty.Register<CanvasViewportControl, ICommand?>(nameof(UngroupSelectionCommand));

    public CanvasViewportControl()
    {
        _contextualInformation=new(new LineContextualInformationProvider(),new SpiralContextualInformationProvider(),_pathInformation,new ShapeContextualInformationProvider());
        InitializeComponent();
        ViewportState = new ViewportState();
        GridOverlay = this.FindControl<AdaptiveGridControl>("AdaptiveGrid")
            ?? throw new InvalidOperationException("AdaptiveGrid est introuvable dans le viewport.");
        GridOverlay.ViewportState = ViewportState;
        BoundsOverlay = this.FindControl<WorkspaceBoundsOverlay>("WorkspaceBoundsVisual")
            ?? throw new InvalidOperationException("WorkspaceBounds est introuvable dans le viewport.");
        BoundsOverlay.SetViewportState(ViewportState);
        InteractionSurface = this.FindControl<Grid>("ViewportSurface")
            ?? throw new InvalidOperationException("ViewportSurface est introuvable dans le viewport.");
        DrawingCanvas = this.FindControl<Canvas>("DrawingSurface")
            ?? throw new InvalidOperationException("DrawingSurface est introuvable dans le viewport.");
        InteractionOverlayCanvas = this.FindControl<Canvas>("InteractionOverlay")
            ?? throw new InvalidOperationException("InteractionOverlay est introuvable dans le viewport.");
        ActiveLayerIndicatorVisual = this.FindControl<Border>("ActiveLayerIndicator")
            ?? throw new InvalidOperationException("L'indicateur de calque actif est introuvable dans le viewport.");
        ActiveLayerColorMarkerVisual = this.FindControl<Ellipse>("ActiveLayerColorMarker")
            ?? throw new InvalidOperationException("La pastille du calque actif est introuvable dans le viewport.");
        ActiveLayerNameVisual = this.FindControl<TextBlock>("ActiveLayerNameText")
            ?? throw new InvalidOperationException("Le nom du calque actif est introuvable dans le viewport.");
        TopRuler = this.FindControl<Canvas>("TopRulerCanvas")
            ?? throw new InvalidOperationException("TopRulerCanvas est introuvable dans le viewport.");
        LeftRuler = this.FindControl<Canvas>("LeftRulerCanvas")
            ?? throw new InvalidOperationException("LeftRulerCanvas est introuvable dans le viewport.");
        PointerWheelChanged += OnPointerWheelChanged;
        TopRuler.PointerPressed += OnTopRulerPointerPressed;
        LeftRuler.PointerPressed += OnLeftRulerPointerPressed;
        InteractionSurface.PointerPressed += OnGuidePointerPressed;
        InteractionSurface.PointerMoved += OnGuidePointerMoved;
        InteractionSurface.PointerReleased += OnGuidePointerReleased;
        InteractionSurface.PointerCaptureLost += OnGuidePointerCaptureLost;
        InteractionSurface.PointerPressed += OnPanPointerPressed;
        InteractionSurface.PointerMoved += OnPanPointerMoved;
        if (this.FindControl<MenuItem>("TogglePathClosedContextMenuItem") is { } togglePath)
            togglePath.Click += (_, _) => TogglePathClosedRequested?.Invoke();
        if (this.FindControl<MenuItem>("ContinuePathContextMenuItem") is { } continuePath)
            continuePath.Click += (_, _) => ContinuePathRequested?.Invoke();
        if (this.FindControl<MenuItem>("RoundPathCornerContextMenuItem") is { } roundPath)
            roundPath.Click += (_, _) => RoundPathCornersRequested?.Invoke();
        if (this.FindControl<MenuItem>("PathNodeAngleContextMenuItem") is { } angleNode)
            angleNode.Click += (_, _) => SetPathNodeTypeRequested?.Invoke(BezierNodeType.Angle);
        if (this.FindControl<MenuItem>("PathNodeSmoothContextMenuItem") is { } smoothNode)
            smoothNode.Click += (_, _) => SetPathNodeTypeRequested?.Invoke(BezierNodeType.Smooth);
        if (this.FindControl<MenuItem>("PathNodeSymmetricContextMenuItem") is { } symmetricNode)
            symmetricNode.Click += (_, _) => SetPathNodeTypeRequested?.Invoke(BezierNodeType.Symmetric);
        if (this.FindControl<MenuItem>("ConvertPathSegmentToBezierContextMenuItem") is { } toBezier)
            toBezier.Click += (_, _) => { if (toBezier.Command == null) ConvertPathSegmentToBezierRequested?.Invoke(); };
        if (this.FindControl<MenuItem>("ConvertPathSegmentToLineContextMenuItem") is { } toLine)
            toLine.Click += (_, _) => { if (toLine.Command == null) ConvertPathSegmentToLineRequested?.Invoke(); };
        if (this.FindControl<MenuItem>("InsertPathNodeContextMenuItem") is { } insertNode)
            insertNode.Click += (_, _) => {if(insertNode.Command==null)InsertPathNodeRequested?.Invoke();};
        if (this.FindControl<MenuItem>("ConvertSelectionToPathContextMenuItem") is { } convertSelection)
            convertSelection.Click += (_, _) => {if(convertSelection.Command==null)ConvertSelectionToPathRequested?.Invoke();};
        if (this.FindControl<MenuItem>("CheckPathTopologyContextMenuItem") is { } checkTopology)
            checkTopology.Click += (_, _) => CheckPathTopologyRequested?.Invoke();
        if (this.FindControl<MenuItem>("EnterGroupContextMenuItem") is { } enterGroup)
            enterGroup.Click += (_, _) => {if(enterGroup.Command==null)EnterGroupRequested?.Invoke();};
        if (this.FindControl<MenuItem>("ExitGroupContextMenuItem") is { } exitGroup)
            exitGroup.Click += (_, _) => {if(exitGroup.Command==null)ExitGroupRequested?.Invoke();};
        WireTextContextMenuActions();
        InteractionSurface.PointerMoved += OnTransformationHandlePointerMoved;
        InteractionSurface.PointerExited += OnTransformationHandlePointerExited;
        InteractionSurface.PointerReleased += OnPanPointerReleased;
        InteractionSurface.PointerCaptureLost += OnPanPointerCaptureLost;
        InteractionSurface.SizeChanged += OnViewportSizeChanged;
        InitializeNavigation();
        ApplyViewportTransform();
    }

    public TransformationFeedback? TransformationFeedback => _transformationFeedback.Current;
    public bool ShowsAngles { get; set; } = true;
    public OpenDarkLivery.Candidate.Core.EditingGuidePreferences EditingGuides { get; set; } = new();
    public bool ShowsContextualInformation
    {
        get => _showsContextualInformation;
        set { if (_showsContextualInformation == value) return; _showsContextualInformation = value; RedrawTransformationOverlay(); }
    }

    public void SetContextualInteraction(ContextualInteraction interaction)
    {
        if (_contextualInteraction == interaction) return;
        _contextualInteraction = interaction;
        RedrawTransformationOverlay();
    }

    public void SetTransformationFeedback(TransformationFeedback? feedback)
    {
        if (_transformationFeedback.Current == feedback) return;
        if (feedback is { } value) _transformationFeedback.Update(value);
        else _transformationFeedback.Clear();
        RedrawTransformationOverlay();
    }

    /// <summary>Releases every temporary viewport reference owned by the previous document.</summary>
    public void ResetTransientEditorState()
    {
        var guidePointer = _guidePointer;
        _guidePointer = null;
        _hoveredGuide = null;
        _activeGuide = null;
        _draftGuide = null;
        _transformationSelection = null;
        _transformationGroup = Array.Empty<Shape>();
        _groupRotationPivot = null;
        _transformationHandleStates.Reset();
        _resizePreviewLayout = null;
        _transformationFeedback.Clear();
        _snapFeedback = null;
        _smartGuideFeedback = null;
        _contextualInteraction = ContextualInteraction.Selection;
        SetTextContextMode(null);
        IsTransformationInteractionActive = false;
        guidePointer?.Capture(null);
        ToolTip.SetTip(InteractionSurface, null);
        InteractionOverlayCanvas.Children.Clear();
        RedrawTransformationOverlay();
    }

    public Grid InteractionSurface { get; }
    public AdaptiveGridControl GridOverlay { get; }
    public WorkspaceBoundsOverlay BoundsOverlay { get; }
    public Canvas DrawingCanvas { get; }
    public Canvas InteractionOverlayCanvas { get; }
    public Canvas TopRuler { get; }
    public Canvas LeftRuler { get; }
    public Border ActiveLayerIndicatorVisual { get; }
    public Ellipse ActiveLayerColorMarkerVisual { get; }
    public TextBlock ActiveLayerNameVisual { get; }
    public ViewportState ViewportState { get; }
    public string ActiveLayerIndicatorName => ActiveLayerNameVisual.Text ?? string.Empty;
    public Color ActiveLayerIndicatorColor =>
        (ActiveLayerColorMarkerVisual.Fill as ISolidColorBrush)?.Color ?? Colors.Transparent;
    public bool IsPanning { get; private set; }
    public bool IsMeasuring { get; set; }
    public bool AreGuidesVisible
    {
        get => _areGuidesVisible;
        set { if (_areGuidesVisible == value) return; _areGuidesVisible = value; RedrawTransformationOverlay(); }
    }
    public bool IsTransformationInteractionActive { get; set; }
    public TransformationHandleKind ActiveTransformationHandle
    {
        get => _transformationHandleStates.ActiveHandle;
        set
        {
            var changed = value == TransformationHandleKind.None
                ? _transformationHandleStates.EndDrag()
                : _transformationHandleStates.BeginDrag(value);
            if (changed)
                RedrawTransformationOverlay();
        }
    }
    public event EventHandler? ZoomChanged;

    public void SetActiveLayerIndicator(string name, string color)
    {
        ActiveLayerNameVisual.Text = name ?? string.Empty;
        ActiveLayerColorMarkerVisual.Fill = Brush.Parse(color);
        ActiveLayerIndicatorVisual.IsVisible = !string.IsNullOrWhiteSpace(name);
    }

    public void SetGuides(ObservableCollection<WorkspaceGuide> guides)
    {
        ArgumentNullException.ThrowIfNull(guides);
        if (_guides != null) _guides.CollectionChanged -= OnGuidesChanged;
        _guides = guides;
        _guides.CollectionChanged += OnGuidesChanged;
        RedrawTransformationOverlay();
    }

    public void SetSnapFeedback(ShapeSnapResult? feedback)
    {
        if (_snapFeedback == feedback) return;
        _snapFeedback = feedback;
        RedrawTransformationOverlay();
    }

    public void SetSmartGuideFeedback(SmartGuideResult? feedback, bool emphasize = false,
        PathNodeEditingInteraction? pathEditing = null)
    {
        if (pathEditing?.IsDragging != true) { _smartGuideProjectionSource=null;_smartGuideProjection=null; }
        if (Equals(_smartGuideFeedback, feedback) && _emphasizeSmartGuides == emphasize &&
            ReferenceEquals(_smartGuideEditing, pathEditing)) return;
        _smartGuideFeedback = feedback;
        _emphasizeSmartGuides = emphasize;
        _smartGuideEditing = pathEditing;
        RedrawTransformationOverlay();
    }

    private PathInsertionSnap? _pathInsertionMidpoint;
    public void SetPathInsertionMidpoint(PathInsertionSnap? candidate)
    {
        if(_pathInsertionMidpoint==candidate) return;
        _pathInsertionMidpoint=candidate;
        RedrawTransformationOverlay();
    }

    private bool _emphasizeSmartGuides;
    private PathNodeEditingInteraction? _smartGuideEditing;
    private IReadOnlyList<OpenDarkLivery.Candidate.Core.Point>? _smartGuideProjectionSource;
    private SmartGuideProjectionIndex? _smartGuideProjection;

    private void OnGuidesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        RedrawTransformationOverlay();

    private void OnTopRulerPointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginGuideFromRuler(e, GuideOrientation.Horizontal);

    private void OnLeftRulerPointerPressed(object? sender, PointerPressedEventArgs e) =>
        BeginGuideFromRuler(e, GuideOrientation.Vertical);

    private void BeginGuideFromRuler(PointerPressedEventArgs e, GuideOrientation orientation)
    {
        if (IsMeasuring) return;
        var ruler = orientation == GuideOrientation.Horizontal ? TopRuler : LeftRuler;
        if (!e.GetCurrentPoint(ruler).Properties.IsLeftButtonPressed) return;
        _draftGuide = WorkspaceGuideEditor.Create(orientation, e.GetPosition(InteractionSurface), ViewportState);
        _guidePointer = e.Pointer;
        _areGuidesVisible = true;
        e.Pointer.Capture(InteractionSurface);
        RedrawTransformationOverlay();
        e.Handled = true;
    }

    private void OnGuidePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsAdvancedTransformMode && e.GetCurrentPoint(InteractionSurface).Properties.IsLeftButtonPressed &&
            HitTestTransformationHandle(e.GetPosition(InteractionSurface)) != TransformationHandleKind.None) return;
        if (IsMeasuring || _guides == null || !_areGuidesVisible) return;
        var point = e.GetCurrentPoint(InteractionSurface);
        var guide = WorkspaceGuideHitTester.HitTest(_guides, point.Position, ViewportState);
        if (point.Properties.IsRightButtonPressed && guide != null)
        {
            ShowGuideContextMenu(guide);
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed || guide == null || guide.IsLocked) return;
        _activeGuide = guide;
        _guidePointer = e.Pointer;
        e.Pointer.Capture(InteractionSurface);
        RedrawTransformationOverlay();
        e.Handled = true;
    }

    private void OnGuidePointerMoved(object? sender, PointerEventArgs e)
    {
        if (IsMeasuring) return;
        var screen = e.GetPosition(InteractionSurface);
        var moving = _draftGuide ?? _activeGuide;
        if (moving != null)
        {
            WorkspaceGuideEditor.Move(moving, screen, ViewportState);
            RedrawTransformationOverlay();
            e.Handled = true;
            return;
        }
        var hovered = _guides == null ? null : WorkspaceGuideHitTester.HitTest(
            _guides, screen, ViewportState, _areGuidesVisible);
        if (ReferenceEquals(hovered, _hoveredGuide)) return;
        _hoveredGuide = hovered;
        RedrawTransformationOverlay();
    }

    private void OnGuidePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draftGuide != null)
        {
            if (InteractionSurface.Bounds.Contains(e.GetPosition(InteractionSurface)))
                _guides?.Add(_draftGuide);
            _draftGuide = null;
        }
        else if (_activeGuide == null) return;
        _activeGuide = null;
        var pointer = _guidePointer;
        _guidePointer = null;
        pointer?.Capture(null);
        RedrawTransformationOverlay();
        e.Handled = true;
    }

    private void OnGuidePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_guidePointer == null && _activeGuide == null && _draftGuide == null) return;
        _draftGuide = null;
        _activeGuide = null;
        _guidePointer = null;
        RedrawTransformationOverlay();
    }

    private void ShowGuideContextMenu(WorkspaceGuide guide)
    {
        var lockItem = new MenuItem { Header = guide.IsLocked ? "Déverrouiller le guide" : "Verrouiller le guide" };
        lockItem.Click += (_, _) => { guide.IsLocked = !guide.IsLocked; RedrawTransformationOverlay(); };
        var deleteItem = new MenuItem { Header = "Supprimer le guide" };
        deleteItem.Click += (_, _) => _guides?.Remove(guide);
        var menu = new ContextMenu { ItemsSource = new object[] { lockItem, deleteItem } };
        menu.Open(InteractionSurface);
    }

    public void ZoomIn() => ZoomAtViewportCenter(WheelZoomFactor);

    public void ZoomOut() => ZoomAtViewportCenter(1 / WheelZoomFactor);

    public void RefreshViewportDecorations()
    {
        RedrawRulers();
        OpenDarkLivery.Candidate.Core.InteractionPerformance.Count("ODG.InvalidateVisual", 2);
        GridOverlay.InvalidateVisual();
        BoundsOverlay.InvalidateVisual();
        RedrawTransformationOverlay();
    }

    public void SetTransformationSelection(Shape? shape)
    {
        _selectionVisualBounds = null;
        _transformationSelection = shape;
        _transformationGroup = Array.Empty<Shape>();
        _groupRotationPivot = null;
        RedrawTransformationOverlay();
    }

    public void SetTransformationSelection(IReadOnlyList<Shape> shapes, OpenDarkLivery.Candidate.Core.Point? groupRotationPivot = null,
        ShapeBounds? selectionVisualBounds = null, ShapeBounds? aggregateBounds = null)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        _selectionVisualBounds = selectionVisualBounds;
        _transformationSelection = shapes.Count == 1 ? shapes[0] : null;
        _transformationGroup = shapes.Count > 1 ? shapes.ToArray() : Array.Empty<Shape>();
        _groupRotationPivot = shapes.Count > 1 ? groupRotationPivot : null;
        _boundsForOverlayPass = aggregateBounds;
        try { RedrawTransformationOverlay(); }
        finally { _boundsForOverlayPass = null; }
    }

    public TransformationHandleKind HitTestTransformationHandle(Point screenPoint)
    {
        if (_transformationSelection == null && _transformationGroup.Count < 2)
            return TransformationHandleKind.None;
        var layout = CurrentTransformationLayout();
        return layout.HitTestHandle(screenPoint);
    }

    internal bool IsInsideTransformationFrame(Point screenPoint)
    {
        if(_transformationSelection==null&&_transformationGroup.Count==0)return false;
        if (_selectionVisualBounds is { } bounds)
        {
            var world = ViewportState.ScreenToWorld(screenPoint);
            return world.X >= bounds.MinX && world.X <= bounds.MaxX && world.Y >= bounds.MinY && world.Y <= bounds.MaxY;
        }
        return CurrentTransformationLayout().Frame is { } frame && frame.Contains(screenPoint);
    }

    private void OnTransformationHandlePointerMoved(object? sender, PointerEventArgs e)
    {
        var hovered = HitTestTransformationHandle(e.GetPosition(InteractionSurface));
        if (!_transformationHandleStates.UpdateHover(hovered))
            return;
        if (IsAdvancedTransformMode)
            InteractionSurface.Cursor = new Cursor(hovered is TransformationHandleKind.ShearNorth or TransformationHandleKind.ShearSouth
                ? StandardCursorType.SizeWestEast : hovered is TransformationHandleKind.ShearWest or TransformationHandleKind.ShearEast
                ? StandardCursorType.SizeNorthSouth : AffineHandleInteraction.IsRotationHandle(hovered) ? StandardCursorType.SizeAll : StandardCursorType.Arrow);
        ToolTip.SetTip(InteractionSurface,
            hovered == TransformationHandleKind.Rotation || AffineHandleInteraction.IsRotationHandle(hovered) ? "Faire pivoter" :
            AffineHandleInteraction.IsShearHandle(hovered) ? "Incliner " + (hovered is TransformationHandleKind.ShearNorth or TransformationHandleKind.ShearSouth ? "X" : "Y") :
            hovered is TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot
                ? "Déplacer le pivot" : null);
        RedrawTransformationOverlay();
    }

    private void OnTransformationHandlePointerExited(object? sender, PointerEventArgs e)
    {
        if (!_transformationHandleStates.UpdateHover(TransformationHandleKind.None))
            return;
        ToolTip.SetTip(InteractionSurface, null);
        RedrawTransformationOverlay();
    }

    public void SetDocumentSize(double widthMm, double heightMm, double originXmm = 0, double originYmm = 0)
    {
        BoundsOverlay.SetDocumentSize(widthMm, heightMm, originXmm, originYmm);
        SetNavigationPage(widthMm,heightMm,originXmm,originYmm);
    }

    public void SetGraphicsWorkspace(WorkspaceBounds graphicsWorkspace)
    {
        _graphicsWorkspace = graphicsWorkspace ?? throw new ArgumentNullException(nameof(graphicsWorkspace));
        BoundsOverlay.SetGraphicsWorkspace(graphicsWorkspace);
    }

    public void ScheduleInitialWorkspaceFitAfterLayout()
    {
        if (_initialWorkspaceFitCompleted || _initialWorkspaceFitScheduled)
            return;

        _initialWorkspaceFitScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _initialWorkspaceFitScheduled = false;
            if (_initialWorkspaceFitCompleted)
                return;

            // This callback runs after the window's opening layout pass and
            // deliberately reads only the final local central-surface bounds.
            _initialWorkspaceFitCompleted = FitWorkspace();
        }, DispatcherPriority.Loaded);
    }

    public bool FitWorkspace(double screenMargin = WorkspaceFitMarginScreenPx)
    {
        if (_graphicsWorkspace == null ||
            InteractionSurface.Bounds.Width <= 0 || InteractionSurface.Bounds.Height <= 0)
            return false;

        WorkspaceViewportFitter.Fit(
            ViewportState,
            _graphicsWorkspace,
            InteractionSurface.Bounds.Size,
            screenMargin);
        ApplyViewportTransform();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RedrawRulers();
    }

    private void OnPanPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsTransformationInteractionActive)
            return;
        if (!e.GetCurrentPoint(InteractionSurface).Properties.IsMiddleButtonPressed)
            return;

        IsPanning = true;
        _previousPanPosition = e.GetPosition(InteractionSurface);
        InteractionSurface.Cursor = new Cursor(StandardCursorType.SizeAll);
        e.Pointer.Capture(InteractionSurface);
        e.Handled = true;
    }

    private void OnPanPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!IsPanning)
            return;

        var position = e.GetPosition(InteractionSurface);
        PanViewport(new Point(
            position.X - _previousPanPosition.X,
            position.Y - _previousPanPosition.Y));
        _previousPanPosition = position;
        e.Handled = true;
    }

    private void OnPanPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!IsPanning)
            return;

        EndPan();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnPanPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndPan();

    private void EndPan()
    {
        IsPanning = false;
        _previousPanPosition = default;
        InteractionSurface.Cursor = new Cursor(StandardCursorType.Arrow);
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (IsTransformationInteractionActive)
            return;
        var intent = _zoomWheelInput.Normalize(e.Delta.X, e.Delta.Y);
        if (intent == WheelIntent.None)
            return;

        ApplyZoom(e.GetPosition(InteractionSurface), intent == WheelIntent.Increment ? WheelZoomFactor : 1 / WheelZoomFactor);
        e.Handled = true;
    }

    private void ZoomAtViewportCenter(double factor) =>
        ApplyZoom(
            new Point(InteractionSurface.Bounds.Width / 2, InteractionSurface.Bounds.Height / 2),
            factor);

    private void ApplyZoom(Point screenAnchor, double factor)
    {
        var previousZoom = ViewportState.Zoom;
        ViewportState.ZoomAt(screenAnchor, factor);
        if (ViewportState.Zoom == previousZoom)
            return;

        ApplyViewportTransform();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyViewportTransform()
    {
        var scale = ViewportState.EffectivePixelsPerMillimeter;
        var origin = ViewportState.ScreenOrigin;
        DrawingCanvas.RenderTransform = new MatrixTransform(
            new Matrix(scale, 0, 0, scale, origin.X, origin.Y));
        RefreshNavigation();
        if (VisualRoot != null)
            RefreshViewportDecorations();
    }

    internal bool PreserveCenterOnResize { get; set; }

    private void OnViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (PreserveCenterOnResize && e.PreviousSize.Width > 0 && e.PreviousSize.Height > 0
            && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            ViewportState.PanBy(new((e.NewSize.Width - e.PreviousSize.Width) / 2,
                (e.NewSize.Height - e.PreviousSize.Height) / 2));
            ApplyViewportTransform();
        }
        RefreshNavigation();
        RefreshViewportDecorations();
    }

    private void RedrawRulers()
    {
        if (VisualRoot == null)
            return;
        DrawHorizontalRuler(RulerScaleCalculator.Calculate(
            InteractionSurface.Bounds.Width,
            ViewportState.EffectivePixelsPerMillimeter,
            ViewportState.ScreenOrigin.X));
        DrawVerticalRuler(RulerScaleCalculator.Calculate(
            InteractionSurface.Bounds.Height,
            ViewportState.EffectivePixelsPerMillimeter,
            ViewportState.ScreenOrigin.Y));
    }

    private void DrawHorizontalRuler(RulerLayout layout)
    {
        TopRuler.Children.Clear();
        var (minor, major, origin, textBrush) = RulerBrushes();
        foreach (var tick in layout.Ticks)
        {
            var line = new Line
            {
                StartPoint = new Point(tick.ScreenPosition, 0),
                EndPoint = new Point(tick.ScreenPosition, tick.IsMajor ? 15 : 8),
                StrokeThickness = tick.WorldValue == 0 ? 2 : 1,
                Stroke = tick.WorldValue == 0 ? origin : tick.IsMajor ? major : minor
            };
            TopRuler.Children.Add(line);

            if (!tick.IsMajor)
                continue;
            var label = CreateRulerLabel(tick.WorldValue, textBrush);
            Canvas.SetLeft(label, tick.ScreenPosition + 2);
            Canvas.SetTop(label, 13);
            TopRuler.Children.Add(label);
        }
    }

    private void DrawVerticalRuler(RulerLayout layout)
    {
        LeftRuler.Children.Clear();
        var (minor, major, origin, textBrush) = RulerBrushes();
        foreach (var tick in layout.Ticks)
        {
            var line = new Line
            {
                StartPoint = new Point(0, tick.ScreenPosition),
                EndPoint = new Point(tick.IsMajor ? 15 : 8, tick.ScreenPosition),
                StrokeThickness = tick.WorldValue == 0 ? 2 : 1,
                Stroke = tick.WorldValue == 0 ? origin : tick.IsMajor ? major : minor
            };
            LeftRuler.Children.Add(line);

            if (!tick.IsMajor)
                continue;
            var label = CreateRulerLabel(tick.WorldValue, textBrush);
            Canvas.SetLeft(label, 1);
            Canvas.SetTop(label, tick.ScreenPosition + 1);
            LeftRuler.Children.Add(label);
        }
    }

    private (IBrush Minor, IBrush Major, IBrush Origin, IBrush Label) RulerBrushes() =>
        (SemanticThemeResource.GetBrush(this, "CanvasRulerMinorBrush", "SeparatorBrush"),
            SemanticThemeResource.GetBrush(this, "CanvasRulerMajorBrush", "SeparatorBrush"),
            SemanticThemeResource.GetBrush(this, "CanvasOriginBrush", "AccentBrush"),
            SemanticThemeResource.GetBrush(this, "CanvasRulerLabelBrush", "SecondaryTextBrush"));

    private static TextBlock CreateRulerLabel(double value, IBrush foreground)
    {
        var label = new TextBlock
        {
            Text = value.ToString("0.###", CultureInfo.InvariantCulture),
            FontSize = 8,
            Foreground = foreground
        };
        return label;
    }

    private IBrush GetSemanticBrush(string resourceKey) =>
        SemanticThemeResource.GetBrush(this, resourceKey);

    private IBrush GetCanvasSelectionBrush() =>
        SemanticThemeResource.GetBrush(this, "CanvasSelectionBrush", "AccentBrush");

    private ShapeBounds? _boundsForOverlayPass;
    internal static ShapeBounds SelectionBounds(IEnumerable<Shape> shapes)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("Selection.AggregateBounds");
        var bounds = shapes.Select(shape => shape.GetWorldBounds()).ToArray();
        return new(bounds.Min(b => b.MinX), bounds.Min(b => b.MinY), bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
    }


    public ICommand? CreateShapeCommand
    {
        get => GetValue(CreateShapeCommandProperty);
        set => SetValue(CreateShapeCommandProperty, value);
    }

    public event Action? PaintOverlayRequested;
    public void RefreshPaintOverlay()=>RedrawTransformationOverlay();
    private int _overlayUpdateDepth;
    private bool _overlayUpdatePending;
    internal IDisposable DeferTransformationOverlay()
    {
        _overlayUpdateDepth++;
        return new OverlayUpdate(this);
    }
    private sealed class OverlayUpdate(CanvasViewportControl owner) : IDisposable
    {
        private CanvasViewportControl? _owner = owner;
        public void Dispose()
        {
            var owner = _owner; _owner = null;
            if (owner == null || --owner._overlayUpdateDepth != 0 || !owner._overlayUpdatePending) return;
            owner._overlayUpdatePending = false;
            owner.RedrawTransformationOverlay();
        }
    }
    private void RedrawTransformationOverlay([System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        if (_overlayUpdateDepth > 0) { _overlayUpdatePending = true; return; }
        if (OpenDarkLivery.Candidate.Core.InteractionPerformance.Enabled) OpenDarkLivery.Candidate.Core.InteractionPerformance.Count("TransformationOverlay.Source." + caller);
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("TransformationOverlay.Redraw");
        using var geometryReads = new OpenDarkLivery.Candidate.Core.PathGeometryCache.ReadScope();
        InteractionOverlayCanvas.Children.Clear();
        if (VisualRoot == null)
            return;

        DrawGuides();
        DrawImportFeedback();
        DrawAgentHighlight();
        if (IsMeasuring) { PaintOverlayRequested?.Invoke(); return; }
        DrawSnapFeedback();
        DrawSmartGuideFeedback();
        DrawPathInsertionMidpoint();
        DrawTransformationFeedback();
        DrawContextualInformation();
        PaintOverlayRequested?.Invoke();
        if (_transformationSelection == null && _transformationGroup.Count < 2)
            return;

        var isGroup = _transformationGroup.Count > 1;
        var layout = CurrentTransformationLayout();
        var selectedShape = _transformationSelection;
        if (selectedShape is OpenDarkLivery.Candidate.Core.DynamicArrayShape repeat) DrawRepeatGuide(repeat);
        var accentBrush = GetCanvasSelectionBrush();
        var backgroundBrush = GetSemanticBrush("PanelBackground");
        var hoverBrush = GetSemanticBrush("SelectionBackground");
        var contrastingBrush = SemanticThemeResource.GetBrush(this, "CanvasSelectionInkBrush", "PrimaryTextBrush");

        if (EditingGuides.ShowSelectionFrame && layout.Frame is { } frame)
        {
            // Only the painted frame follows visual ink. Handles and hit testing
            // continue to use the documentary layout calculated above.
            if (_resizePreviewLayout == null && _selectionVisualBounds is { } visualBounds)
            {
                var topLeft = ViewportState.WorldToScreen(new Point(visualBounds.MinX, visualBounds.MinY));
                var bottomRight = ViewportState.WorldToScreen(new Point(visualBounds.MaxX, visualBounds.MaxY));
                frame = new Rect(topLeft, bottomRight);
            }
            if (_selectionVisualBounds == null && layout.FrameCorners is { Count: 4 } corners)
            {
                InteractionOverlayCanvas.Children.Add(new Polygon
                {
                    Points = new Avalonia.Collections.AvaloniaList<Point>(corners),
                    Stroke = accentBrush,
                    StrokeThickness = 1,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false
                });
            }
            else
            {
                var frameVisual = new Rectangle
                {
                    Name = "SelectionFrame",
                    Width = frame.Width,
                    Height = frame.Height,
                    Stroke = accentBrush,
                    StrokeThickness = 1,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(frameVisual, frame.X);
                Canvas.SetTop(frameVisual, frame.Y);
                InteractionOverlayCanvas.Children.Add(frameVisual);
            }
        }

        if (EditingGuides.ShowHandles && layout.RotationConnectorStart is { } connectorStart &&
            layout.RotationConnectorEnd is { } connectorEnd)
        {
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = connectorStart,
                EndPoint = connectorEnd,
                Stroke = accentBrush,
                StrokeThickness = 1,
                IsHitTestVisible = false
            });
        }

        foreach (var handle in layout.Handles)
        {
            var pivotHandle = handle.Kind is TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot;
            if (pivotHandle ? !EditingGuides.ShowPivot : !EditingGuides.ShowHandles) continue;
            var isInteractive = IsAdvancedTransformMode || (isGroup
                ? GroupResizeInteraction.IsResizeHandle(handle.Kind) || handle.Kind is
                    TransformationHandleKind.Rotation or TransformationHandleKind.GroupRotationPivot
                : TransformationDragInteraction.CanBegin(selectedShape!, handle.Kind));
            var visualState = _transformationHandleStates.GetVisualState(handle.Kind, isInteractive);
            var isHovered = visualState == TransformationHandleVisualState.Hover;
            var isActive = visualState == TransformationHandleVisualState.Active;
            var isDisabled = visualState == TransformationHandleVisualState.Disabled;

            if (handle.Kind is TransformationHandleKind.RotationPivot or TransformationHandleKind.GroupRotationPivot)
            {
                var isGroupPivot = handle.Kind == TransformationHandleKind.GroupRotationPivot;
                var isCustom = _transformationSelection?.RotationPivotMode == OpenDarkLivery.Candidate.Core.RotationPivotMode.Custom;
                var pivotVisual = new Grid
                {
                    Width = 18,
                    Height = 18,
                    IsHitTestVisible = false
                };
                if (isActive)
                {
                    pivotVisual.Children.Add(new Border
                    {
                        Width = 18,
                        Height = 18,
                        Background = accentBrush,
                        Opacity = 0.25,
                        CornerRadius = new CornerRadius(9)
                    });
                }
                var marker = new Border
                {
                    Width = isHovered || isActive ? 14 : 12,
                    Height = isHovered || isActive ? 14 : 12,
                    Background = isActive ? accentBrush : backgroundBrush,
                    BorderBrush = isActive ? contrastingBrush : accentBrush,
                    BorderThickness = new Thickness(isCustom ? 2 : 1.5),
                    CornerRadius = new CornerRadius(isGroupPivot ? 2 : 7),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                pivotVisual.Children.Add(marker);
                pivotVisual.Children.Add(new Border
                {
                    Width = isGroupPivot ? 7 : isCustom ? 6 : 4,
                    Height = isGroupPivot ? 7 : isCustom ? 6 : 4,
                    Background = isCustom && !isActive ? backgroundBrush : accentBrush,
                    BorderBrush = accentBrush,
                    BorderThickness = isCustom && !isActive ? new Thickness(1.5) : new Thickness(0),
                    CornerRadius = new CornerRadius(3),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
                Canvas.SetLeft(pivotVisual, handle.Center.X - 9);
                Canvas.SetTop(pivotVisual, handle.Center.Y - 9);
                InteractionOverlayCanvas.Children.Add(pivotVisual);
                continue;
            }
            if (handle.Kind == TransformationHandleKind.Rotation || AffineHandleInteraction.IsRotationHandle(handle.Kind))
            {
                var visualSize = isHovered || isActive
                    ? RotationHandleVisualSizeScreenPx + 2
                    : RotationHandleVisualSizeScreenPx;
                var rotationContainer = CreateHandleContainer(handle.Center, visualSize, isActive, accentBrush);
                var rotationVisual = new Border
                {
                    Width = visualSize,
                    Height = visualSize,
                    Background = isActive ? accentBrush : isHovered ? hoverBrush : backgroundBrush,
                    BorderBrush = isActive ? contrastingBrush : accentBrush,
                    BorderThickness = new Thickness(isHovered || isActive ? 2 : 1.5),
                    CornerRadius = new CornerRadius(visualSize / 2),
                    Opacity = isDisabled ? 0.45 : 1,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = "↻",
                        FontSize = 13,
                        FontWeight = Avalonia.Media.FontWeight.Bold,
                        Foreground = isActive ? contrastingBrush : accentBrush,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        TextAlignment = Avalonia.Media.TextAlignment.Center,
                        IsHitTestVisible = false
                    }
                };
                rotationContainer.Children.Add(rotationVisual);
                InteractionOverlayCanvas.Children.Add(rotationContainer);
                continue;
            }

            var size = isHovered || isActive
                ? HoveredHandleVisualSizeScreenPx
                : HandleVisualSizeScreenPx;
            var container = CreateHandleContainer(handle.Center, size, isActive, accentBrush);
            var visual = new Border
            {
                Width = size,
                Height = size,
                Background = isActive ? accentBrush : isHovered ? hoverBrush : backgroundBrush,
                BorderBrush = isActive ? contrastingBrush : accentBrush,
                BorderThickness = new Thickness(isHovered || isActive ? 2 : 1),
                CornerRadius = new CornerRadius(handle.Kind is
                    TransformationHandleKind.LineStart or TransformationHandleKind.LineEnd or
                    TransformationHandleKind.SpiralStartRadius or TransformationHandleKind.SpiralEndRadius
                        ? size / 2 : 1),
                Opacity = isDisabled ? 0.45 : 1,
                IsHitTestVisible = false
            };
            if (AffineHandleInteraction.IsShearHandle(handle.Kind))
                visual.Child = new TextBlock { Text = handle.Kind is TransformationHandleKind.ShearNorth or TransformationHandleKind.ShearSouth ? "↔" : "↕",
                    FontSize = 10, Foreground = isActive ? contrastingBrush : accentBrush, IsHitTestVisible = false };
            container.Children.Add(visual);
            InteractionOverlayCanvas.Children.Add(container);
        }
    }

    private void DrawTransformationFeedback()
    {
        if (_transformationFeedback.Current is not { } feedback) return;
        var hasLength = feedback.Kind == TransformationFeedbackKind.Segment ||
            feedback.Kind == TransformationFeedbackKind.Angle && feedback.ShowLength;
        if (feedback.IsAngular && !ShowsAngles && !(hasLength && EditingGuides.ShowDistances)) return;
        if (!feedback.IsAngular && feedback.Kind != TransformationFeedbackKind.Shear && !EditingGuides.ShowDistances) return;
        var text = feedback.Text;
        if (feedback.Kind == TransformationFeedbackKind.Angle)
            text = !ShowsAngles ? $"{feedback.SecondaryValue:0.0} mm"
                : (feedback with { ShowLength = feedback.ShowLength && EditingGuides.ShowDistances }).Text;
        else if (feedback.Kind == TransformationFeedbackKind.Segment)
            text = !ShowsAngles ? $"{feedback.PrimaryValue:0.0} mm"
                : !EditingGuides.ShowDistances ? $"{feedback.SecondaryValue:0.0}°" : text;
        var anchor = TransformationFeedbackLayout.ScreenAnchor(feedback, ViewportState);
        if ((!feedback.IsAngular || ShowsAngles) && feedback.IsSnapped && feedback.ReferenceWorld is { } reference && feedback.TargetWorld is { } target)
        {
            var start = ViewportState.WorldToScreen(new Avalonia.Point(reference.X, reference.Y));
            var end = ViewportState.WorldToScreen(new Avalonia.Point(target.X, target.Y));
            InteractionOverlayCanvas.Children.Add(new Avalonia.Controls.Shapes.Line
            {
                StartPoint = start, EndPoint = end, Stroke = SemanticThemeResource.GetBrush(this, "CanvasGuideBrush", "GuideBrush"),
                StrokeThickness = 1, Opacity = .8, IsHitTestVisible = false,
                StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 3 }
            });
        }
        var visual = new Border
        {
            Background = GetSemanticBrush("PanelBackground"),
            BorderBrush = GetSemanticBrush(feedback.IsSnapped ? "AccentBrush" : "BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 3),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = text,
                Foreground = GetSemanticBrush("PrimaryTextBrush"),
                FontSize = 12,
                IsHitTestVisible = false
            }
        };
        Canvas.SetLeft(visual, anchor.X + 16);
        Canvas.SetTop(visual, anchor.Y - 34);
        InteractionOverlayCanvas.Children.Add(visual);
    }

    private void DrawContextualInformation()
    {
        if (!ShowsContextualInformation || !EditingGuides.ShowDistances) return;
        if (_transformationFeedback.Current?.IsAngular == true ||
            _contextualInteraction.Kind is ContextualInteractionKind.Rotate or ContextualInteractionKind.GroupRotate) return;
        var selection = _transformationSelection == null
            ? _transformationGroup
            : new[] { _transformationSelection };
        var interaction = _contextualInteraction;
        if (selection.Count > 1 && interaction.Bounds == null)
            interaction = interaction with { Bounds = _boundsForOverlayPass ?? SelectionBounds(selection) };
        var information = _resizePreviewLayout != null
            ? ContextualInformationService.CreateGroup(interaction with { Kind = ContextualInteractionKind.GroupResize }, CultureInfo.CurrentCulture)
            : _contextualInformation.CreateForSelection(selection, interaction, CultureInfo.CurrentCulture);
        if (information == null) return;
        // Direction is now transient interaction feedback. Keep the existing
        // length/position information without a second persistent angle label.
        var lines = information.Lines.Where(line => !line.StartsWith("Angle :", StringComparison.Ordinal)).ToArray();
        if (lines.Length == 0) return;
        var anchor = ContextualInformationLayout.ScreenAnchor(information, ViewportState,
            InteractionSurface.Bounds.Size);
        var visual = new Border
        {
            Background = GetSemanticBrush("PanelBackground"),
            BorderBrush = GetSemanticBrush("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 3),
            Opacity = 0.92,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = string.Join(Environment.NewLine, lines),
                Foreground = GetSemanticBrush("SecondaryTextBrush"),
                FontSize = 11,
                LineHeight = 14,
                IsHitTestVisible = false
            }
        };
        Canvas.SetLeft(visual, anchor.X + 6);
        Canvas.SetTop(visual, anchor.Y - 18);
        InteractionOverlayCanvas.Children.Add(visual);
    }

    private void DrawGuides()
    {
        if (!_areGuidesVisible || !EditingGuides.ShowAlignment) return;
        var normalBrush = SemanticThemeResource.GetBrush(this, "CanvasGuideBrush", "GuideBrush");
        var lockedBrush = GetSemanticBrush("SecondaryTextBrush");
        var accentBrush = GetCanvasSelectionBrush();
        IEnumerable<WorkspaceGuide> guides = _guides is null
            ? Array.Empty<WorkspaceGuide>() : _guides;
        if (_draftGuide != null) guides = guides.Append(_draftGuide);
        foreach (var guide in guides)
        {
            if (!guide.IsVisible) continue;
            var active = ReferenceEquals(guide, _activeGuide) || ReferenceEquals(guide, _draftGuide);
            var hovered = ReferenceEquals(guide, _hoveredGuide);
            var coordinate = ViewportState.WorldToScreen(guide.Orientation == GuideOrientation.Horizontal
                ? new Point(0, guide.PositionMm) : new Point(guide.PositionMm, 0));
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = guide.Orientation == GuideOrientation.Horizontal ? new Point(0, coordinate.Y) : new Point(coordinate.X, 0),
                EndPoint = guide.Orientation == GuideOrientation.Horizontal
                    ? new Point(InteractionSurface.Bounds.Width, coordinate.Y)
                    : new Point(coordinate.X, InteractionSurface.Bounds.Height),
                Stroke = active || hovered ? accentBrush : guide.IsLocked ? lockedBrush : normalBrush,
                StrokeThickness = active || hovered ? 2 : 1,
                StrokeDashArray = guide.IsLocked ? new Avalonia.Collections.AvaloniaList<double> { 4, 3 } : null,
                IsHitTestVisible = false
            });
        }
    }

    private void DrawSnapFeedback()
    {
        if (!EditingGuides.ShowAlignment) return;
        if (_snapFeedback is not { } feedback) return;
        var accent = GetCanvasSelectionBrush();
        if (feedback.X.TargetPosition is { } x)
        {
            var screenX = ViewportState.WorldToScreen(new Point(x, 0)).X;
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = new Point(screenX, 0), EndPoint = new Point(screenX, InteractionSurface.Bounds.Height),
                Stroke = accent, StrokeThickness = 1, Opacity = 0.8, IsHitTestVisible = false
            });
        }
        if (feedback.Y.TargetPosition is { } y)
        {
            var screenY = ViewportState.WorldToScreen(new Point(0, y)).Y;
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = new Point(0, screenY), EndPoint = new Point(InteractionSurface.Bounds.Width, screenY),
                Stroke = accent, StrokeThickness = 1, Opacity = 0.8, IsHitTestVisible = false
            });
        }
        foreach (var anchor in new[] { feedback.X.ReferenceAnchor, feedback.Y.ReferenceAnchor }
            .Where(a=>a.HasValue).Select(a=>a!.Value).Distinct()) DrawSnapReferenceMarker(anchor);
    }

    private void DrawSnapReferenceMarker(OpenDarkLivery.Candidate.Core.SnapAnchor anchor)
    {
        var screen = ViewportState.WorldToScreen(new Point(anchor.Position.X,anchor.Position.Y));
        // Same orange/background ring as the existing virtual-centre marker.
        var marker = new Ellipse { Width = 9, Height = 9, Stroke = GetCanvasSelectionBrush(),
            StrokeThickness = 1.5, Fill = GetSemanticBrush("PanelBackground"), IsHitTestVisible = false,
            Tag = anchor };
        Canvas.SetLeft(marker,screen.X-4.5); Canvas.SetTop(marker,screen.Y-4.5);
        InteractionOverlayCanvas.Children.Add(marker);
    }

    private void DrawPathInsertionMidpoint()
    {
        if(_pathInsertionMidpoint is not { Reference: { } reference } candidate) return;
        var center=ViewportState.WorldToScreen(new Point(reference.Position.X,reference.Position.Y));
        var length=Math.Sqrt(candidate.Direction.X*candidate.Direction.X+candidate.Direction.Y*candidate.Direction.Y);
        if(length==0) return;
        var nx=-candidate.Direction.Y/length*11; var ny=candidate.Direction.X/length*11;
        var accent=GetCanvasSelectionBrush();
        InteractionOverlayCanvas.Children.Add(new Line { StartPoint=new Point(center.X-nx,center.Y-ny),
            EndPoint=new Point(center.X+nx,center.Y+ny),Stroke=accent,StrokeThickness=1.5,IsHitTestVisible=false,Tag=candidate });
        var ring=new Ellipse { Width=14,Height=14,Stroke=accent,StrokeThickness=1.5,
            IsHitTestVisible=false,Tag=candidate };
        Canvas.SetLeft(ring,center.X-7); Canvas.SetTop(ring,center.Y-7);
        InteractionOverlayCanvas.Children.Add(ring);
    }

    private readonly SmartGuideBatch _smartGuideBatch = new();

    private void DrawSmartGuideFeedback()
    {
        if (_smartGuideFeedback is not { } feedback) return;
        using var timing=OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("SmartGuides.Feedback.Render");
        if (EditingGuides.ShowAlignment)
            foreach (var target in feedback.ReferenceTargets.Distinct()) DrawSnapReferenceMarker(target);
        var accent = GetCanvasSelectionBrush();
        var background = GetSemanticBrush("PanelBackground");
        var editing = _smartGuideEditing is { IsDragging: true } active ? active : null;
        var matrix = editing == null ? OpenDarkLivery.Candidate.Core.DocumentAffine.Identity : OpenDarkLivery.Candidate.Core.AffineGeometry.EffectiveTransform(editing.Path);
        var moving = editing?.DragNodes.Select(node=>matrix.Apply(node.Position)).ToArray();
        var projectionMoving=editing?.HasAdditionalProjectionNodes==true?editing.ProjectionMovingNodes.Select(node=>matrix.Apply(node.Position)).ToArray():moving;
        if (editing != null && !ReferenceEquals(_smartGuideProjectionSource,editing.FrozenProjectionPoints))
        {
            using var projectionTiming=OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("PathGuides.Projection.Build");
            _smartGuideProjectionSource=editing.FrozenProjectionPoints;
            _smartGuideProjection=new SmartGuideProjectionIndex(SmartGuideBatch.ProjectionHull(editing.FrozenProjectionPoints).Select(p=>new Point(p.X,p.Y)).ToArray());
        }
        var batch = feedback.Lines.Count > 128 ? new List<SmartGuideBatch.Segment>() : null;
        // Visual emphasis only: the closest of the already detected axes is primary.
        var primary = moving is { Length: > 0 }
            // Treat sub-micropixel differences as visual ties, without changing any axis or detection.
            ? feedback.Lines.OrderBy(line => Math.Max(0,
                moving.Min(line.DistanceTo) * ViewportState.EffectivePixelsPerMillimeter - 1e-6))
                .ThenBy(line => line.Axis == SmartGuideAxis.Oblique ? 0 : 1).FirstOrDefault()
            : (OpenDarkLivery.Candidate.Core.SmartGuideLine?)null;
        foreach (var line in feedback.Lines)
        {
            if (line.Axis == SmartGuideAxis.Oblique ? !ShowsAngles : !EditingGuides.ShowAlignment) continue;
            OpenDarkLivery.Candidate.Core.InteractionPerformance.Count(line.Axis==SmartGuideAxis.Oblique?
                "SmartGuides.Render.Obliques":"SmartGuides.Render.HV");
            Point start, end;
            if (line.Axis == SmartGuideAxis.Oblique)
            {
                var anchor = ViewportState.WorldToScreen(new Point(line.Anchor.X, line.Anchor.Y));
                // Uniform viewport scale preserves direction. Clip the infinite axis
                // in screen space, without rounding or very large offscreen visuals.
                var x0 = -anchor.X / line.Direction.X;
                var x1 = (InteractionSurface.Bounds.Width - anchor.X) / line.Direction.X;
                var y0 = -anchor.Y / line.Direction.Y;
                var y1 = (InteractionSurface.Bounds.Height - anchor.Y) / line.Direction.Y;
                var from = Math.Max(Math.Min(x0, x1), Math.Min(y0, y1));
                var to = Math.Min(Math.Max(x0, x1), Math.Max(y0, y1));
                if (editing != null)
                {
                    var (minimum,maximum) = _smartGuideProjection!.Range(line.Direction.X,line.Direction.Y,new Point(line.Anchor.X,line.Anchor.Y));
                    foreach (var point in projectionMoving!)
                    {
                        var projection=(point.X-line.Anchor.X)*line.Direction.X+(point.Y-line.Anchor.Y)*line.Direction.Y;
                        minimum=Math.Min(minimum,projection);maximum=Math.Max(maximum,projection);
                    }
                    from = Math.Max(from, minimum*ViewportState.EffectivePixelsPerMillimeter - 24);
                    to = Math.Min(to, maximum*ViewportState.EffectivePixelsPerMillimeter + 24);
                }
                if (from > to) continue;
                start = new Point(anchor.X + from * line.Direction.X, anchor.Y + from * line.Direction.Y);
                end = new Point(anchor.X + to * line.Direction.X, anchor.Y + to * line.Direction.Y);
            }
            else
            {
                var coordinate = line.Axis == SmartGuideAxis.Vertical
                    ? ViewportState.WorldToScreen(new Point(line.PositionMm, 0)).X
                    : ViewportState.WorldToScreen(new Point(0, line.PositionMm)).Y;
                start = line.Axis == SmartGuideAxis.Vertical ? new Point(coordinate, 0) : new Point(0, coordinate);
                end = line.Axis == SmartGuideAxis.Vertical ? new Point(coordinate, InteractionSurface.Bounds.Height) : new Point(InteractionSurface.Bounds.Width, coordinate);
            }
            if (batch != null)
            {
                batch.Add(new(start, end, editing != null ? (line == primary ? 2 : 1) : (_emphasizeSmartGuides ? 2 : 1),
                    editing != null ? (line == primary ? 1 : .4) : (_emphasizeSmartGuides ? 1 : .65)));
                continue;
            }
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = start, EndPoint = end,
                Stroke = accent, StrokeThickness = editing != null ? (line == primary ? 2 : 1) : (_emphasizeSmartGuides ? 2 : 1),
                StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 3 },
                Opacity = editing != null ? (line == primary ? 1 : 0.4) : (_emphasizeSmartGuides ? 1 : 0.65), IsHitTestVisible = false
            });
        }
        if (batch is { Count: > 0 })
        {
            _smartGuideBatch.Update(batch, accent, InteractionSurface.Bounds.Size);
            InteractionOverlayCanvas.Children.Add(_smartGuideBatch);
            OpenDarkLivery.Candidate.Core.InteractionPerformance.Count("PathGuides.BatchedLines", batch.Count);
        }
        if (EditingGuides.ShowAlignment && editing?.DragAlignmentCenter is { } virtualCenter &&
            feedback.Lines.Any(line => editing.IsDragAlignmentLine(line) &&
                line.DistanceTo(virtualCenter) <= 1e-10))
        {
            var screen = ViewportState.WorldToScreen(new Point(virtualCenter.X, virtualCenter.Y));
            var marker = new Ellipse
            {
                Width = 5, Height = 5, Stroke = accent, StrokeThickness = 1,
                Fill = background, Opacity = 0.65, IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, screen.X - 2.5);
            Canvas.SetTop(marker, screen.Y - 2.5);
            InteractionOverlayCanvas.Children.Add(marker);
        }
        foreach (var marker in feedback.SpacingMarkers)
        {
            if (!EditingGuides.ShowDistances) continue;
            var start = marker.Axis == SmartGuideAxis.Horizontal
                ? ViewportState.WorldToScreen(new Point(marker.StartMm, marker.CrossPositionMm))
                : ViewportState.WorldToScreen(new Point(marker.CrossPositionMm, marker.StartMm));
            var end = marker.Axis == SmartGuideAxis.Horizontal
                ? ViewportState.WorldToScreen(new Point(marker.EndMm, marker.CrossPositionMm))
                : ViewportState.WorldToScreen(new Point(marker.CrossPositionMm, marker.EndMm));
            InteractionOverlayCanvas.Children.Add(new Line
            {
                StartPoint = start, EndPoint = end, Stroke = accent, StrokeThickness = 2, IsHitTestVisible = false
            });
            var label = new Border
            {
                Background = background, Padding = new Thickness(3, 1), CornerRadius = new CornerRadius(2), IsHitTestVisible = false,
                Child = new TextBlock { Text = $"{marker.DistanceMm:0.00} mm", Foreground = accent, FontSize = 10 }
            };
            Canvas.SetLeft(label, (start.X + end.X) / 2 - 20);
            Canvas.SetTop(label, (start.Y + end.Y) / 2 - 10);
            InteractionOverlayCanvas.Children.Add(label);
        }
    }

    private static Grid CreateHandleContainer(Point center, double visualSize, bool hasHalo, IBrush accentBrush)
    {
        var containerSize = Math.Max(HandleHaloSizeScreenPx, visualSize);
        var container = new Grid
        {
            Width = containerSize,
            Height = containerSize,
            IsHitTestVisible = false
        };
        if (hasHalo)
        {
            container.Children.Add(new Border
            {
                Width = HandleHaloSizeScreenPx,
                Height = HandleHaloSizeScreenPx,
                Background = accentBrush,
                Opacity = 0.22,
                CornerRadius = new CornerRadius(HandleHaloSizeScreenPx / 2),
                IsHitTestVisible = false
            });
        }
        Canvas.SetLeft(container, center.X - containerSize / 2);
        Canvas.SetTop(container, center.Y - containerSize / 2);
        return container;
    }

    public ICommand? DeleteSelectionCommand
    {
        get => GetValue(DeleteSelectionCommandProperty);
        set => SetValue(DeleteSelectionCommandProperty, value);
    }

    public ICommand? DuplicateSelectionCommand
    {
        get => GetValue(DuplicateSelectionCommandProperty);
        set => SetValue(DuplicateSelectionCommandProperty, value);
    }

    public TextContextActions? TextContextActions { get; set; }

    private void WireTextContextMenuActions()
    {
        Click("EditTextContextMenuItem", () => TextContextActions?.Edit());
        Click("TextRatioContextMenuItem", () => TextContextActions?.ToggleRatio());
        Click("TextBoldContextMenuItem", () => TextContextActions?.ToggleBold());
        Click("TextItalicContextMenuItem", () => TextContextActions?.ToggleItalic());
        Click("TextUnderlineContextMenuItem", () => TextContextActions?.ToggleUnderline());
        Click("TextOverlineContextMenuItem", () => TextContextActions?.ToggleOverline());
        Click("TextStrikethroughContextMenuItem", () => TextContextActions?.ToggleStrikethrough());
        Click("TextHighlightContextMenuItem", () => TextContextActions?.ToggleHighlight());
        Click("TextAlignLeftContextMenuItem", () => TextContextActions?.AlignLeft());
        Click("TextAlignCenterContextMenuItem", () => TextContextActions?.AlignCenter());
        Click("TextAlignRightContextMenuItem", () => TextContextActions?.AlignRight());
    }

    private void Click(string name, Action action)
    {
        if (this.FindControl<MenuItem>(name) is { } item)
            item.Click += (_, _) => action();
    }

    public void SetTextContextMode(TextContextMenuState? state)
    {
        var active = state.HasValue;
        foreach (var name in TextContextItemNames)
            if (this.FindControl<Control>(name) is { } item) item.IsVisible = active;
        if (!active)
        {
            TextContextActions = null;
            return;
        }

        var value = state!.Value;
        SetChecked("TextRatioContextMenuItem", value.IsAspectRatioLocked);
        if (this.FindControl<MenuItem>("TextRatioContextMenuItem") is { } ratio)
            ratio.Header = value.AspectRatioHeader;
        SetChecked("TextBoldContextMenuItem", value.IsBold);
        SetChecked("TextItalicContextMenuItem", value.IsItalic);
        SetChecked("TextUnderlineContextMenuItem", value.IsUnderline);
        SetChecked("TextOverlineContextMenuItem", value.IsOverlineEnabled);
        SetChecked("TextStrikethroughContextMenuItem", value.IsStrikethrough);
        SetChecked("TextHighlightContextMenuItem", value.IsHighlightEnabled);
        SetChecked("TextAlignLeftContextMenuItem", value.Alignment == OpenDarkLivery.Candidate.Core.TextHorizontalAlignment.Left);
        SetChecked("TextAlignCenterContextMenuItem", value.Alignment == OpenDarkLivery.Candidate.Core.TextHorizontalAlignment.Center);
        SetChecked("TextAlignRightContextMenuItem", value.Alignment == OpenDarkLivery.Candidate.Core.TextHorizontalAlignment.Right);
    }

    public void OpenViewportContextMenu(Control placementTarget)
    {
        var menu = this.FindControl<ContextMenu>("ViewportContextMenu")
            ?? throw new InvalidOperationException("Le menu contextuel du viewport est introuvable.");
        menu.Open(placementTarget);
    }

    private void SetChecked(string name, bool value)
    {
        if (this.FindControl<MenuItem>(name) is { } item) item.IsChecked = value;
    }

    private static readonly string[] TextContextItemNames =
    {
        "TextContextHeader", "EditTextContextMenuItem", "TextRatioContextMenuItem",
        "TextStyleContextMenuItem", "TextAlignmentContextMenuItem"
    };

    public Action? TogglePathClosedRequested { get; set; }
    public Action? ContinuePathRequested { get; set; }
    public Action? RoundPathCornersRequested { get; set; }
    public Action<BezierNodeType>? SetPathNodeTypeRequested { get; set; }
    public Action? ConvertPathSegmentToBezierRequested { get; set; }
    public Action? ConvertPathSegmentToLineRequested { get; set; }
    public Action? InsertPathNodeRequested { get; set; }
    public Action? ConvertSelectionToPathRequested { get; set; }
    public Action? CheckPathTopologyRequested { get; set; }
    public Action? EnterGroupRequested { get; set; }
    public Action? ExitGroupRequested { get; set; }

    public void SetGroupContextMode(bool canEnter, bool canExit)
    {
        foreach (var name in new[] { "GroupContextHeader", "GroupContextSeparator" })
            if (this.FindControl<Control>(name) is { } item) item.IsVisible = canEnter || canExit;
        if (this.FindControl<MenuItem>("EnterGroupContextMenuItem") is { } enter) enter.IsVisible = canEnter;
        if (this.FindControl<MenuItem>("ExitGroupContextMenuItem") is { } exit) exit.IsVisible = canExit;
    }

    public void SetPathConversionContext(bool canConvert, bool canCheckTopology)
    {
        if (this.FindControl<MenuItem>("ConvertSelectionToPathContextMenuItem") is { } convert)
        {convert.IsVisible = canConvert || canCheckTopology;convert.IsEnabled=canConvert;}
        if (this.FindControl<MenuItem>("CheckPathTopologyContextMenuItem") is { } topology)
            topology.IsVisible = canCheckTopology;
    }

    public void SetPathNodeContextMode(bool active, PathNodeContextActions? actions = null)
    {
        if (!active) SetPathSegmentContextMode(null);
        if (this.FindControl<MenuItem>("DeleteContextMenuItem") is { } item)
        {
            item.Header = active ? "Supprimer le nœud" : "Supprimer";
            item.IsEnabled = !active || actions?.CanDeleteNodes == true;
        }
        if (this.FindControl<MenuItem>("TogglePathClosedContextMenuItem") is { } toggle)
        {
            toggle.IsVisible = active;
            if (actions is { } pathActions) toggle.Header = pathActions.ToggleClosedLabel;
        }
        if (this.FindControl<MenuItem>("ContinuePathContextMenuItem") is { } continuation)
            continuation.IsVisible = active && actions?.CanContinuePath == true;
        if (this.FindControl<MenuItem>("RoundPathCornerContextMenuItem") is { } rounding)
            rounding.IsVisible = active && actions?.CanRoundCorners == true;
        if (this.FindControl<MenuItem>("PathNodeTypeContextMenuItem") is { } nodeType)
            nodeType.IsVisible = active && actions?.CanSetNodeType == true;
    }

    public void SetPathSegmentContextMode(PathSegmentKind? kind)
    {
        if (this.FindControl<MenuItem>("ConvertPathSegmentToBezierContextMenuItem") is { } toBezier)
            toBezier.IsVisible = kind == PathSegmentKind.Line;
        if (this.FindControl<MenuItem>("ConvertPathSegmentToLineContextMenuItem") is { } toLine)
            toLine.IsVisible = kind == PathSegmentKind.CubicBezier;
        if (this.FindControl<MenuItem>("InsertPathNodeContextMenuItem") is { } insertNode)
            insertNode.IsVisible = kind.HasValue;
    }

    public ICommand? CenterSelectionCommand
    {
        get => GetValue(CenterSelectionCommandProperty);
        set => SetValue(CenterSelectionCommandProperty, value);
    }

    public ICommand? SelectAllCommand
    {
        get => GetValue(SelectAllCommandProperty);
        set => SetValue(SelectAllCommandProperty, value);
    }

    public ICommand? ResetSelectionCommand
    {
        get => GetValue(ResetSelectionCommandProperty);
        set => SetValue(ResetSelectionCommandProperty, value);
    }

    public ICommand? GroupSelectionCommand
    {
        get => GetValue(GroupSelectionCommandProperty);
        set => SetValue(GroupSelectionCommandProperty, value);
    }

    public ICommand? UngroupSelectionCommand
    {
        get => GetValue(UngroupSelectionCommandProperty);
        set => SetValue(UngroupSelectionCommandProperty, value);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}

public readonly record struct TextContextMenuState(
    string AspectRatioHeader,
    bool IsAspectRatioLocked,
    bool IsBold,
    bool IsItalic,
    bool IsUnderline,
    bool IsOverlineEnabled,
    bool IsStrikethrough,
    bool IsHighlightEnabled,
    OpenDarkLivery.Candidate.Core.TextHorizontalAlignment Alignment);

public sealed record TextContextActions(
    Action Edit,
    Action ToggleRatio,
    Action ToggleBold,
    Action ToggleItalic,
    Action ToggleUnderline,
    Action ToggleOverline,
    Action ToggleStrikethrough,
    Action ToggleHighlight,
    Action AlignLeft,
    Action AlignCenter,
    Action AlignRight);
