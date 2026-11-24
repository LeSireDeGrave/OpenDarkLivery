// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.Viewport;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _smartCutActive, _smartCutChanging, _smartCutSwapped;
    private SmartCutSession? _smartCutSession;
    private SmartCutPlan? _smartCutPlan;
    private IReadOnlyList<SmartCutPortion> _smartCutPortions = Array.Empty<SmartCutPortion>();
    private IReadOnlyList<Point> _smartCutIntersections = Array.Empty<Point>();
    private SmartCutPortion? _smartCutHover;
    private readonly List<Control> _smartCutVisuals = new();
    private Control? _smartCutHoverVisual;
    private int? _smartCutAccessMode;
    private readonly List<Point> _smartCutStroke = new();
    private bool _smartCutCtrl, _smartCutPointerInside;
    private Point? _smartCutPointerAt;
    private Control? _smartCutPointerVisual;
    private enum CutUsage { Direct, Path, Shape, Segment }
    private CutUsage CutUse => (CutUsage)CanvasViewport.FindControl<ComboBox>("SmartCutMode")!.SelectedIndex;
    private enum CutInteraction { None, Target, Blade, Draw }
    private CutInteraction _smartCutInteraction;
    private IShape[] _smartCutTargets = Array.Empty<IShape>();
    private IShape? _smartCutBlade;
    private PathShape? _smartCutDrawingBlade;
    private Point? _smartCutDrawStart;
    private IPointer? _smartCutDrawPointer;
    private IShape? _smartCutTargetHover, _smartCutDirectCandidate;
    private enum RasterCutState { Idle, SessionArmed, Drawing, SessionPreview }
    private RasterCutState _rasterCutState;
    private RasterCutSession? _rasterCutSession;
    private readonly List<Control> _smartCutTargetVisuals = new();
    private readonly Dictionary<IShape,IShape> _smartCutTargetHitPaths = new();
    private SmartCutMode CutMode => CutUse switch
    { CutUsage.Shape => SmartCutMode.Shape, CutUsage.Segment => SmartCutMode.Segment, _ => SmartCutMode.Path };
    private static bool CutIsTarget(IShape shape) => shape is not GroupShape &&
        !IsFinalizedVectorComposition(shape) && CutCompatible(shape, false);
    private static bool CutIsBlade(IShape shape) => CutCompatible(shape, true);
    private static bool CutCompatible(IShape shape, bool open)
    {
        var leaves = GroupHierarchy.LogicalLeaves(shape).ToArray();
        if (leaves.Length == 0 || open && leaves.Length != 1) return false;
        try { return leaves.All(s => s is ImageShape image ? !open && image.PixelPlacement.TryInverse(out _) : SmartCutSession.Supported(s) && (open ?
            PathDivision.IsBlade(ShapeAreaGeometry.NativePath(s)) : PathDivision.IsTarget(ShapeAreaGeometry.NativePath(s)))); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException)
        { return false; }
    }
    private bool CanSmartCutShape()
    {
        if (_viewModel == null) return false;
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Count != 2 || !selected.All(CutIsTarget)) return false;
        var leaves = selected.SelectMany(GroupHierarchy.LogicalLeaves).Distinct().ToArray();
        if (leaves.Length != 2) return false; // Standard is two shapes, never one target plus N blades.
        if (leaves.Count(s => s is ImageShape) > 1) return false;
        try
        {
            foreach (var shape in leaves) ContourGeometry.ValidateSource(_viewModel.Document, shape);
            return true;
        }
        catch (ContourToolException) { return false; }
    }
    private string CutText(string key) => this.TryFindResource(key, out var value) && value is string text ? text : key;
    private void CutStatus(string key) => CanvasViewport.FindControl<TextBlock>("SmartCutStatus")!.Text = CutText(key == "SmartCut.ShapeSelection" ? "SmartCut.ShapeHint" : key);

    private bool CanStartSmartCut()
    {
        if (_viewModel == null || HasWorkOperation || _clipboardBusy || OperationPaletteDecisionPending ||
            _colorTool == ColorTool.StainedGlass) return false;
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Any(shape => shape is GroupShape || IsFinalizedVectorComposition(shape))) return false;
        bool UsableSource(IShape shape)
        {
            try { ContourGeometry.ValidateSource(_viewModel.Document, shape); return true; }
            catch (ContourToolException) { return false; }
        }
        if (selected.Count != 0)
            return selected.All(shape => (CutIsTarget(shape) || CutIsBlade(shape)) && UsableSource(shape)) &&
                selected.Any(CutIsTarget);
        // Without a selection, the direct tool must still have a real target to pick.
        var candidates = _groupEditPath.Count == 0 ? _viewModel.GetTopLevelShapes() : _groupEditPath[^1].Children;
        return candidates.Any(shape => CutIsTarget(shape) && UsableSource(shape));
    }

    private void RefreshSmartCutAvailability()
    {
        foreach (var id in new[] { SmartCutSession.CommandId, "path.smartCut.Path", "path.smartCut.Shape",
            "path.smartCut.Segment", "path.smartCut.advanced" })
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
    }

    private void InitializeSmartCut()
    {
        var modes = CanvasViewport.FindControl<ComboBox>("SmartCutMode")!;
        foreach (var use in Enum.GetValues<CutUsage>())
            ((ComboBoxItem)modes.Items[(int)use]!).Bind(ContentControl.ContentProperty,
                this.GetResourceObservable("SmartCut." + use));
        var command = new UiCommand(BeginSmartCut, CanStartSmartCut);
        UiCommands.Register(SmartCutSession.CommandId, command, CutText("SmartCut.Title"), "path");
        // Menu commands choose only the UI usage. All share the same activation,
        // geometry/history pipeline. Shape adds the Standard two-closed-shapes rule.
        foreach (var use in new[] { CutUsage.Path, CutUsage.Shape, CutUsage.Segment })
        {
            var advanced = new UiCommand(() => { _smartCutAccessMode = (int)use; BeginSmartCut(); },
                () => command.CanExecute(null) && (use != CutUsage.Shape || CanSmartCutShape()));
            UiCommands.Register("path.smartCut." + use, advanced, CutText("SmartCut." + use), "path");
            if (use == CutUsage.Shape)
            {
                BindFlattenMenus(advanced, this.FindControl<MenuItem>("SmartCutShapeMenu")!,
                    CanvasViewport.FindControl<MenuItem>("SmartCutShapeContextMenu")!);
            }
        }
        var paletteCommand = new UiCommand(() => { _smartCutAccessMode = (int)CutUsage.Path; BeginSmartCut(); },
            () => command.CanExecute(null));
        UiCommands.Register("path.smartCut.advanced",paletteCommand,CutText("SmartCut.Advanced"),"path");
        // Keep advanced command IDs available internally without exposing duplicate accesses.
        BindFlattenMenus(command, this.FindControl<MenuItem>("SmartCutDirectMenu")!,
            CanvasViewport.FindControl<MenuItem>("SmartCutDirectContextMenu")!);
        CanvasViewport.FindControl<ComboBox>("SmartCutMode")!.SelectionChanged += (_, _) =>
        {
            if (_smartCutChanging || !_smartCutActive) return;
            if(_rasterCutSession!=null&&CutUse!=CutUsage.Direct){CancelSmartCut();return;}
            ResetSmartCutDrag(); _smartCutInteraction = CutInteraction.None;
            CanvasViewport.FindControl<ContextualOperationPanel>("SmartCutBar")!.IsVisible = CutUse != CutUsage.Direct;
            CanvasViewport.InteractionSurface.Cursor = new Cursor(CutUse == CutUsage.Direct ? StandardCursorType.Cross : StandardCursorType.Arrow);
            ClearSmartCutTargetHover(); NormalizeSmartCutRoles();
            var selected = _selectionService.GetSelectedShapes();
            if (CutUse == CutUsage.Path && selected.Count >= 2 && selected.Count(CutIsBlade) == 1 &&
                selected.Count(CutIsTarget) == selected.Count-1 ||
                CutUse == CutUsage.Shape && selected.Count == 2 && selected.All(CutIsTarget))
                CaptureSmartCutSelection();
            if (_smartCutTargets.Length != 0 && CutUse == CutUsage.Path && !CutIsExistingPathBlade()) _smartCutInteraction = CutInteraction.Blade;
            PrepareSmartCutPreview();
        };
        CanvasViewport.FindControl<Button>("SmartCutChooseTarget")!.Click += (_, _) => ChooseSmartCutRole(CutInteraction.Target);
        CanvasViewport.FindControl<Button>("SmartCutChooseBlade")!.Click += (_, _) => ChooseSmartCutRole(CutInteraction.Blade);
        CanvasViewport.FindControl<Button>("SmartCutSwap")!.Click += (_, _) =>
        { _smartCutSwapped = !_smartCutSwapped; PrepareSmartCutPreview(); };
        CanvasViewport.FindControl<Button>("SmartCutApply")!.Click += (_, _) => ApplySmartCut();
        CanvasViewport.FindControl<Button>("SmartCutCancel")!.Click += (_, _) => CancelSmartCut();
        void LanguageChanged() { if (_smartCutActive) PrepareSmartCutPreview(); }
        App.LanguageChanged += LanguageChanged;
        Closed += (_, _) => App.LanguageChanged -= LanguageChanged;
    }

    private bool CutIsExistingPathBlade() => _smartCutBlade != null && CutIsBlade(_smartCutBlade);
    private void ChooseSmartCutRole(CutInteraction interaction)
    {
        ResetSmartCutDrag();
        _smartCutInteraction = interaction; PrepareSmartCutPreview(); CanvasViewport.InteractionSurface.Focus();
    }
    private void NormalizeSmartCutRoles()
    {
        _smartCutSwapped = false;
        if (CutUse == CutUsage.Direct || _smartCutBlade != null &&
            (CutUse == CutUsage.Path ? !CutIsBlade(_smartCutBlade) : CutUse == CutUsage.Shape && !CutIsTarget(_smartCutBlade)))
            _smartCutBlade = null;
    }
    private void CaptureSmartCutSelection()
    {
        var selection = _selectionService.GetSelectedShapes();
        _smartCutTargets = selection.Where(CutIsTarget).ToArray(); _smartCutBlade = null;
        var open = selection.Where(CutIsBlade).ToArray();
        if (open.Length == 1 && _smartCutTargets.Length != 0 && selection.Count == _smartCutTargets.Length + 1)
            _smartCutBlade = open[0];
        else if (_smartCutTargets.Length == 2 && selection.Count == 2)
        {
            var image = _smartCutTargets.OfType<ImageShape>().FirstOrDefault();
            _smartCutBlade = image == null ? _smartCutTargets[1] : _smartCutTargets.Single(s => s != image);
            _smartCutTargets = new[] { image ?? _smartCutTargets[0] };
        }
        if (selection.Any(s => !CutIsTarget(s) && !CutIsBlade(s))) _smartCutTargets = Array.Empty<IShape>();
        NormalizeSmartCutRoles();
        if (CutUse == CutUsage.Direct && selection.Count != 1) _smartCutTargets = Array.Empty<IShape>();
    }
    private void RefreshSmartCutSelection()
    {
        if (_smartCutChanging) return;
        if(_rasterCutSession!=null){CancelSmartCut();return;}
        ResetSmartCutDrag(); _smartCutInteraction = CutInteraction.None; _smartCutSwapped = false;
        ClearSmartCutTargetHover();
        CaptureSmartCutSelection(); PrepareSmartCutPreview();
    }

    private void BeginSmartCut()
    {
        if (!CanStartSmartCut()) return;
        EndImagePreview(true);SetImageBeforeAfter(false);CancelImageCrop();RefreshImageTools();
        if (_viewModel == null) return;
        if (_smartCutActive)
        {
            var requested = _smartCutAccessMode ?? (int)CutUsage.Direct;
            if(_rasterCutSession!=null&&requested!=(int)CutUsage.Direct)CancelSmartCut();
            if(!_smartCutActive){_smartCutAccessMode=requested;BeginSmartCut();return;}
            CanvasViewport.FindControl<ComboBox>("SmartCutMode")!.SelectedIndex = requested;
            _smartCutAccessMode = null;
            CanvasViewport.FindControl<ContextualOperationPanel>("SmartCutBar")!.IsVisible = requested != (int)CutUsage.Direct;
            CanvasViewport.InteractionSurface.Focus(); return;
        }
        if (_clipboardBusy || OperationPaletteDecisionPending) return;
        EndColorTool(); EndInlineTextEditing(); ExitPathEditing(); CancelPathCreation(); _textTool.Reset();
        if (_measurement.IsActive) EndMeasurement();
        if (_symmetryActive) CancelSymmetry();
        if (_booleanActive) CancelBooleanPreview();
        if (_contourActive) CancelContourTool();
        _smartCutActive = true; _smartCutSwapped = false; _smartCutInteraction = CutInteraction.None;
        _rasterCutState=RasterCutState.SessionArmed;
        CanvasViewport.FindControl<Button>("SmartCutApply")!.IsEnabled = false;
        CanvasViewport.FindControl<ContextualOperationPanel>("SmartCutBar")!.IsVisible = _smartCutAccessMode is > 0;
        try
        {
            _smartCutChanging = true;
            CanvasViewport.FindControl<ComboBox>("SmartCutMode")!.SelectedIndex = _smartCutAccessMode ?? (int)CutUsage.Direct;
            _smartCutAccessMode = null;
            _smartCutChanging = false;
            CaptureSmartCutSelection();
            if (_smartCutTargets.Length != 0 && CutUse == CutUsage.Path && !CutIsExistingPathBlade()) _smartCutInteraction = CutInteraction.Blade;
            PrepareSmartCutPreview();
        }
        catch (SmartCutRefusal e) { CutStatus(e.Key); RedrawShapes(); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException)
        { CutStatus("SmartCut.Ambiguous"); RedrawShapes(); }
        _smartCutAccessMode = null;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(CutUse == CutUsage.Direct ? StandardCursorType.Cross : StandardCursorType.Arrow);
        CanvasViewport.InteractionSurface.Focus(); RefreshLockCommands();RefreshImageTools();
    }

    private void PrepareSmartCutPreview()
    {
        _smartCutSession = _rasterCutSession?.Transaction; _smartCutPlan = _rasterCutSession?.Preview; _smartCutHover = null;
        _smartCutPortions = Array.Empty<SmartCutPortion>(); _smartCutIntersections = Array.Empty<Point>();
        var apply = CanvasViewport.FindControl<Button>("SmartCutApply")!;
        var mode = CutMode;
        var direct = CutUse == CutUsage.Direct;
        apply.IsEnabled = false; apply.IsVisible = mode != SmartCutMode.Segment;
        var swap = CanvasViewport.FindControl<Button>("SmartCutSwap")!;
        swap.IsVisible = !direct && mode != SmartCutMode.Segment;
        swap.IsEnabled = mode == SmartCutMode.Shape && _smartCutTargets.Length == 1 && _smartCutTargets[0] is not ImageShape && _smartCutBlade is not ImageShape && _smartCutBlade != null && CutIsTarget(_smartCutBlade);
        ToolTip.SetTip(swap,mode == SmartCutMode.Path ? CutText("SmartCut.SwapUnavailable") : null);
        CanvasViewport.FindControl<Button>("SmartCutChooseTarget")!.IsVisible = !direct && mode != SmartCutMode.Segment;
        CanvasViewport.FindControl<Button>("SmartCutChooseBlade")!.IsVisible = !direct && mode != SmartCutMode.Segment;
        CanvasViewport.FindControl<Button>("SmartCutChooseBlade")!.IsEnabled = _smartCutTargets.Length != 0 && mode != SmartCutMode.Segment;
        CanvasViewport.FindControl<Button>("SmartCutChooseBlade")!.Content = CutText(_smartCutBlade == null ? "SmartCut.ChooseBlade" : "SmartCut.ChangeBlade");
        CanvasViewport.FindControl<TextBlock>("SmartCutResolvedMode")!.Text = CutText(CutUse == CutUsage.Shape ? "SmartCut.ShapeHint" : "SmartCut.Help" + CutUse);
        CanvasViewport.FindControl<ContextHelpButton>("SmartCutHelp")!.HelpKey = CutUse == CutUsage.Shape ? "SmartCut.ShapeHint" : "SmartCut.Help";
        var targetNames = _smartCutSwapped ? _smartCutBlade?.Name : string.Join(", ",_smartCutTargets.Select(s=>s.Name));
        var bladeName = _smartCutSwapped ? _smartCutTargets.FirstOrDefault()?.Name : _smartCutBlade?.Name;
        CanvasViewport.FindControl<TextBlock>("SmartCutRoles")!.Text = string.Format(CutText("SmartCut.TargetRole"),
            string.IsNullOrEmpty(targetNames) ? CutText("SmartCut.NotChosen") : targetNames);
        var bladeRole = CanvasViewport.FindControl<TextBlock>("SmartCutBladeRole")!;
        bladeRole.IsVisible = !direct && mode != SmartCutMode.Segment;
        bladeRole.Text = string.Format(CutText(mode == SmartCutMode.Shape ? "SmartCut.ShapeRole" : "SmartCut.BladeRole"),
            string.IsNullOrEmpty(bladeName) ? CutText("SmartCut.NotChosen") : bladeName);
        if(direct&&_rasterCutSession!=null)
        {
            if(!_rasterCutSession.IsCurrent()){CancelSmartCut();return;}
            apply.IsEnabled=_smartCutInteraction==CutInteraction.None&&_smartCutPlan!=null;
            CanvasViewport.FindControl<TextBlock>("SmartCutStatus")!.Text=string.Format(CutText("SmartCut.RasterSessionReady"),_rasterCutSession.Gestures.Count);
            RedrawShapes();return;
        }
        if (_smartCutInteraction != CutInteraction.None)
        {
            CutStatus(_smartCutInteraction == CutInteraction.Target ? "SmartCut.WaitTarget" :
                _smartCutInteraction == CutInteraction.Draw ? "SmartCut.DrawGuide" : mode == SmartCutMode.Path ? "SmartCut.PickPath" : "SmartCut.PickBlade");
            RedrawShapes(); return;
        }
        if (direct && (_smartCutTargets.Length == 0 || _smartCutBlade == null))
        { CutStatus("SmartCut.HelpDirect"); RedrawShapes(); return; }
        if (mode != SmartCutMode.Segment && _smartCutTargets.Length == 0)
        { CutStatus("SmartCut.WaitTarget"); RedrawShapes(); return; }
        if (mode != SmartCutMode.Segment && _smartCutBlade == null)
        { CutStatus(mode == SmartCutMode.Path ? "SmartCut.HelpPath" : "SmartCut.ShapeHint"); RedrawShapes(); return; }
        using var timing = InteractionPerformance.Measure("SmartCut.Prepare");
        try
        {
            if (mode == SmartCutMode.Segment)
            {
                _smartCutSession = new SmartCutSession(_viewModel!.Document, _selectionService.GetSelectedShapes());
                // One subdivision per context, never per pointer movement.
                _smartCutPortions = _smartCutSession.Portions();
                CutStatus(_smartCutPortions.Count == 0 ? "SmartCut.NoPortion" : "SmartCut.Hover");
            }
            else
            {
                var detached = DocumentHierarchyLocator.Find(_viewModel!.Document, _smartCutBlade!) == null;
                var inputs = detached ? _smartCutTargets : _smartCutTargets.Append(_smartCutBlade!).ToArray();
                _smartCutSession = new SmartCutSession(_viewModel.Document, inputs, detached ? _smartCutBlade : null,
                    _selectionService.GetSelectedShapes());
                _smartCutPlan = _smartCutSession.Calculate(mode, _smartCutSwapped);
                apply.IsEnabled = true; CutStatus("SmartCut.Ready");
            }
            _smartCutIntersections = _smartCutSession.IntersectionPoints();
        }
        catch (SmartCutRefusal e) { _smartCutPlan = null; apply.IsEnabled = false; CutStatus(e.Key); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException)
        { _smartCutPlan = null; apply.IsEnabled = false; CutStatus("SmartCut.Ambiguous"); }
        RedrawShapes();
    }

    private void CancelSmartCut()
    {
        _smartCutActive=false;_rasterCutSession=null;_rasterCutState=RasterCutState.Idle;
        ResetSmartCutDrag(); _smartCutInteraction = CutInteraction.None;
        ClearSmartCutTargetHover();
        _smartCutTargets = Array.Empty<IShape>(); _smartCutBlade = null;
        _smartCutPointerInside = false; _smartCutPointerAt = null; _smartCutCtrl = false;
        _smartCutSwapped=false;_smartCutAccessMode=null;
        CanvasViewport.InteractionSurface.Cursor = Cursor.Default;
        CanvasViewport.SetContextualInteraction(ContextualInteraction.Selection);
        _smartCutActive = false; _smartCutSession = null; _smartCutPlan = null; _smartCutHover = null;
        _smartCutPortions = Array.Empty<SmartCutPortion>(); _smartCutIntersections = Array.Empty<Point>();
        CanvasViewport.FindControl<ContextualOperationPanel>("SmartCutBar")!.IsVisible = false;
        CanvasViewport.FindControl<Button>("SmartCutApply")!.IsEnabled=false;
        RedrawShapes(); RefreshLockCommands();RefreshImageTools();
    }
    private void ApplySmartCut()
    {
        var rasterDirect=CutUse==CutUsage.Direct&&(_rasterCutSession!=null||_smartCutTargets.Any(t=>GroupHierarchy.LogicalLeaves(t).Any(s=>s is ImageShape)));
        if(rasterDirect&&_rasterCutState==RasterCutState.Drawing)
        {ResetSmartCutDrag();_smartCutInteraction=CutInteraction.None;PrepareSmartCutPreview();}
        var session = _smartCutSession; var mode = CutMode;
        if(OperationPaletteDecisionPending)return;
        if (session == null || _smartCutInteraction != CutInteraction.None)
        {if(rasterDirect)CancelSmartCut();return;}
        var plan = mode == SmartCutMode.Segment && _smartCutHover != null ? session.Remove(_smartCutHover) : _smartCutPlan;
        if (plan == null){if(rasterDirect)CancelSmartCut();return;}
        try
        {
            // Stop input before history notifications update the selection/document.
            _smartCutActive = false;
            session.Apply(plan, SelectHistoryShapes, mode);
            CancelSmartCut(); RefreshAfterHistory();
        }
        catch (SmartCutRefusal e) { if(rasterDirect)CancelSmartCut();else _smartCutActive = true; CutStatus(e.Key); }
    }

    private void SmartCutMove(PointerEventArgs e)
    {
        if (CanvasViewport.IsPanning) return;
        e.Handled = true;
        if (CutUse == CutUsage.Direct)
        {
            var pointerPosition = GetWorldPointerPosition(e); _smartCutPointerAt = new Point(pointerPosition.X, pointerPosition.Y);
            _smartCutPointerInside = true; DrawSmartCutPointer();
            if (_smartCutDrawPointer == e.Pointer && _smartCutDrawStart != null &&
                (_rasterCutSession==null||_rasterCutState==RasterCutState.Drawing))
            {
                if(_smartCutTargets.Length==0)AcquireSmartCutStrokeTarget(_smartCutStroke[^1],_smartCutPointerAt.Value);
                SampleSmartCutStroke(_smartCutPointerAt.Value);
                UpdateSmartCutStroke(); return;
            }
        }
        if (CutUse == CutUsage.Direct && !OperationPaletteDecisionPending)
        {
            if(_rasterCutSession!=null)return;
            if (_smartCutBlade != null) return; // The completed gesture keeps its target until validation/cancellation.
            var candidate = SmartCutShapeAtPosition(GetWorldPointerPosition(e),CutIsTarget);
            if (candidate != null) _smartCutDirectCandidate = candidate;
            if (_smartCutPlan == null)
                CanvasViewport.FindControl<TextBlock>("SmartCutRoles")!.Text = string.Format(CutText("SmartCut.TargetRole"),
                    (_smartCutDirectCandidate ?? _smartCutTargets.FirstOrDefault())?.Name ?? CutText("SmartCut.NotChosen"));
            if (ReferenceEquals(candidate,_smartCutTargetHover)) return;
            _smartCutTargetHover = candidate; DrawSmartCutTargetHover(); return;
        }
        if (CutMode != SmartCutMode.Segment || OperationPaletteDecisionPending) return;
        var at = GetWorldPointerPosition(e); var p = new Point(at.X,at.Y);
        var tolerance = 7 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        SmartCutPortion? best = null; var distance = tolerance;
        using var timing = InteractionPerformance.Measure("SmartCut.Hover");
        // Cached pieces + bounds prefilter. No scene intersection search on hover.
        foreach (var portion in _smartCutPortions)
        {
            var b = portion.WorldPiece.GetWorldBounds();
            if (p.X < b.MinX-tolerance || p.X > b.MaxX+tolerance || p.Y < b.MinY-tolerance || p.Y > b.MaxY+tolerance) continue;
            var d = ShapeHitTester.DistanceTo(portion.WorldPiece,p);
            if (d >= distance) continue;
            best = portion; distance = d;
        }
        if (ReferenceEquals(best,_smartCutHover)) return;
        _smartCutHover = best; DrawSmartCutHover();
    }
    private void SmartCutPress(PointerPressedEventArgs e)
    {
        if (CanvasViewport.IsPanning || !e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        if (OperationPaletteDecisionPending) return;
        if (CutMode == SmartCutMode.Segment && _smartCutInteraction == CutInteraction.None)
        { SmartCutMove(e); ApplySmartCut(); return; }
        var at = GetWorldPointerPosition(e);
        if (CutUse == CutUsage.Direct)
        {
            var target = _rasterCutSession?.Target ?? SmartCutShapeAtPosition(at, CutIsTarget) ?? _smartCutDirectCandidate ??
                (_smartCutTargets.Length == 1 ? _smartCutTargets[0] : null);
            if(_rasterCutSession!=null)
            {
                if(!_rasterCutSession.IsCurrent()){CancelSmartCut();return;}
                var point=new Point(at.X,at.Y);
                var tolerance=EditingInteractionMetrics.ToWorldUnits(EditingInteractionMetrics.ScreenHitTolerancePx,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
                if(!ShapeHitTester.HitTest(_rasterCutSession.Target,point,tolerance)&&
                    SmartCutShapeAtPosition(at,CutIsTarget) is { } other&& !ReferenceEquals(other,target))
                {CutStatus("SmartCut.RasterSessionTarget");RedrawShapes();return;}
            }
            if (target != null && (!CutIsTarget(target) || IsEffectivelyLocked(target)||DocumentHierarchyLocator.Find(_viewModel!.Document,target)==null))
            { CutStatus("SmartCut.HelpDirect"); return; }
            ResetSmartCutDrag();
            _smartCutTargets = target==null?Array.Empty<IShape>():new[] { target };
            if(_rasterCutSession==null)_smartCutBlade = null;
            _smartCutTargetHover = target;
            _smartCutSwapped = false; _smartCutInteraction = CutInteraction.Draw;
            _rasterCutState=RasterCutState.Drawing;
            _smartCutPointerAt = new Point(at.X, at.Y); _smartCutPointerInside = true;
            _smartCutCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || _smartCutCtrl;
            _smartCutDrawStart = _smartCutPointerAt; _smartCutStroke.Add(_smartCutPointerAt.Value);
            _smartCutDrawPointer = e.Pointer;
            e.Pointer.Capture(CanvasViewport.InteractionSurface);
            PrepareSmartCutPreview(); return;
        }
        var pickingTarget = _smartCutInteraction == CutInteraction.Target || _smartCutTargets.Length == 0;
        var mode = CutUse;
        bool Compatible(IShape shape) => pickingTarget ? CutIsTarget(shape) :
            (mode == CutUsage.Path ? CutIsBlade(shape) : mode == CutUsage.Shape ? CutIsTarget(shape) :
             CutIsBlade(shape) || CutIsTarget(shape)) && !_smartCutTargets.Any(t =>
                ReferenceEquals(t,shape) || GroupHierarchy.LogicalLeaves(t).Intersect(GroupHierarchy.LogicalLeaves(shape)).Any());
        var shape = SmartCutShapeAtPosition(at,Compatible);
        if (shape == null) { CutStatus(pickingTarget ? "SmartCut.WaitTarget" : "SmartCut.PickBlade"); return; }
        if (pickingTarget)
        {
            if (!CutIsTarget(shape) || IsEffectivelyLocked(shape)) { CutStatus("SmartCut.WaitTarget"); return; }
            _smartCutTargets = new[] { shape }; _smartCutSwapped = false;
            if (ReferenceEquals(shape,_smartCutBlade)) _smartCutBlade = null;
            _smartCutInteraction = CutInteraction.None;
            _smartCutChanging = true;
            try { _selectionService.ReplaceSelection(_smartCutTargets); }
            finally { _smartCutChanging = false; }
            PrepareSmartCutPreview(); return;
        }
        _smartCutBlade = shape; _smartCutSwapped = false; _smartCutInteraction = CutInteraction.None;
        PrepareSmartCutPreview();
    }
    private IShape? SmartCutShapeAtPosition(Avalonia.Point at, Func<IShape,bool> compatible)
    {
        // Use the normal spatial candidates and exact hit test, filtering only the role.
        // A filled target must not hide a compatible blade underneath it.
        var tolerance = EditingInteractionMetrics.ToWorldUnits(EditingInteractionMetrics.ScreenHitTolerancePx,
            CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        var point = new Point(at.X,at.Y);
        var bounds = new ShapeBounds(point.X-tolerance,point.Y-tolerance,point.X+tolerance,point.Y+tolerance);
        foreach (var candidate in _pointerLeaves.Query(bounds).OrderByDescending(c => c.Order))
        {
            var shape = ResolveGroupSelectionTarget(candidate.Shape);
            if (!compatible(shape) || IsEffectivelyLocked(shape)) continue;
            if (HitPointerCandidate(candidate.Shape,point,tolerance)) return shape;
            if (CutUse == CutUsage.Direct && candidate.Shape is not ImageShape)
            {
                if (!_smartCutTargetHitPaths.TryGetValue(candidate.Shape,out var area))
                {
                    var native = ShapeAreaGeometry.NativePath(candidate.Shape);
                    area = ContourGeometry.PathCopy(native);
                    if (area is CompoundPathShape compound && native is CompoundPathShape original)
                        compound.FillRule = original.FillRule;
                    area.DocumentTransform = AffineGeometry.EffectiveTransform(candidate.Shape);
                    area.VisualStyle.FillEnabled = true;
                    _smartCutTargetHitPaths[candidate.Shape] = area;
                }
                if (ShapeHitTester.HitTest(area,point,tolerance)) return shape;
            }
        }
        return null;
    }
    private void SmartCutRelease(PointerReleasedEventArgs e)
    {
        if (CanvasViewport.IsPanning) return;
        e.Handled = true;
        if (_smartCutDrawStart == null || e.Pointer != _smartCutDrawPointer || e.InitialPressMouseButton != MouseButton.Left) return;
        var at = GetWorldPointerPosition(e); _smartCutPointerAt = new Point(at.X, at.Y);
        if(_smartCutTargets.Length==0)AcquireSmartCutStrokeTarget(_smartCutStroke[^1],_smartCutPointerAt.Value);
        SampleSmartCutStroke(_smartCutPointerAt.Value, endpoint: true);
        var blade = BuildSmartCutStroke(final: true);
        // Null capture fields first: capture-lost must not cancel a completed gesture.
        ResetSmartCutDrag(); _smartCutBlade = blade;
        _smartCutInteraction = CutInteraction.None;
        var image=_smartCutTargets.SelectMany(GroupHierarchy.LogicalLeaves).OfType<ImageShape>().FirstOrDefault();
        if(image!=null&&CutUse==CutUsage.Direct)
        {
            string? refusal=null;
            try
            {
                if(blade!=null)
                {
                    var pending=_rasterCutSession??new RasterCutSession(_viewModel!.Document,image,blade,_selectionService.GetSelectedShapes());
                    pending.Append(blade);_rasterCutSession=pending;
                }
            }
            catch(SmartCutRefusal ex){refusal=ex.Key;}
            catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or NotSupportedException or BooleanGeometryException){refusal="SmartCut.Ambiguous";}
            _smartCutBlade=null;
            _rasterCutState=_rasterCutSession?.Preview!=null?RasterCutState.SessionPreview:RasterCutState.SessionArmed;
            if(_rasterCutSession!=null)_smartCutTargets=new IShape[]{_rasterCutSession.Target};
            PrepareSmartCutPreview();if(refusal!=null){CutStatus(refusal);RedrawShapes();}return;
        }
        PrepareSmartCutPreview();
        if (blade == null) { CutStatus("SmartCut.NoEffect"); RedrawShapes(); }
    }
    private void SampleSmartCutStroke(Point point, bool endpoint = false)
    {
        // Subpixel jitter is input sampling, not geometric simplification. Preserve
        // the actual release endpoint and every visible turn, including under Ctrl.
        if (_smartCutStroke.Count == 0 || _smartCutStroke[^1].DistanceTo(point) >
            (endpoint ? GeometryConstants.Tolerance : .5 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter))
            _smartCutStroke.Add(point);
    }
    private PathShape? BuildSmartCutStroke(bool final = false)
    {
        if (_smartCutDrawStart is not { } start || _smartCutPointerAt is not { } end) return null;
        var points = _smartCutCtrl ? new[] { start, end } : _smartCutStroke.ToArray();
        if (points.Length < 2) return null;
        var length = Enumerable.Range(1,points.Length-1).Sum(i => points[i-1].DistanceTo(points[i]));
        if(length <= (final ? 4 / CanvasViewport.ViewportState.EffectivePixelsPerMillimeter : GeometryConstants.Tolerance))return null;
        var raster=_smartCutTargets.SelectMany(GroupHierarchy.LogicalLeaves).Any(s=>s is ImageShape);
        var closed=final&&raster&&points.Length>=4&&start.DistanceTo(end)<=EditingInteractionMetrics.ToWorldUnits(
            EditingInteractionMetrics.ScreenHitTolerancePx,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        if(closed)points=points.Take(points.Length-1).ToArray();
        return new PathShape(points,closed);
    }
    private void UpdateSmartCutStroke()
    {
        _smartCutDrawingBlade = BuildSmartCutStroke();
        // Draw the temporary ink only. Calculate Smart Cut exactly once at release.
        DrawSmartCutPreview();
    }
    private void SmartCutControl(bool pressed)
    {
        _smartCutCtrl = pressed;
        if (CutUse == CutUsage.Direct && _smartCutDrawStart != null) UpdateSmartCutStroke();
    }
    private void ResetSmartCutDrag()
    {
        _smartCutStroke.Clear();
        var pointer = _smartCutDrawPointer; _smartCutDrawPointer = null; _smartCutDrawStart = null; _smartCutDrawingBlade = null;
        pointer?.Capture(null);
    }
    private void AcquireSmartCutStrokeTarget(Point from,Point to)
    {
        var tolerance=EditingInteractionMetrics.ToWorldUnits(EditingInteractionMetrics.ScreenHitTolerancePx,CanvasViewport.ViewportState.EffectivePixelsPerMillimeter);
        var steps=Math.Max(1,(int)Math.Ceiling(from.DistanceTo(to)/tolerance));
        for(var i=0;i<=steps;i++)
        {
            var fraction=(double)i/steps;
            var target=SmartCutShapeAtPosition(new Avalonia.Point(from.X+(to.X-from.X)*fraction,from.Y+(to.Y-from.Y)*fraction),
                s=>GroupHierarchy.LogicalLeaves(s).ToArray() is [ImageShape]&&CutIsTarget(s));
            if(target==null)continue;
            _smartCutTargets=new[]{target};_smartCutTargetHover=target;return;
        }
    }
    private void RemoveLastRasterCutGesture()
    {
        if(_rasterCutSession==null||_rasterCutState!=RasterCutState.SessionPreview)return;
        try
        {
            _rasterCutSession.RemoveLast();
            if(_rasterCutSession.Gestures.Count==0){_rasterCutSession=null;_smartCutTargets=Array.Empty<IShape>();ClearSmartCutTargetHover();}
            _rasterCutState=_rasterCutSession==null?RasterCutState.SessionArmed:RasterCutState.SessionPreview;
            PrepareSmartCutPreview();
        }
        catch(SmartCutRefusal){CancelSmartCut();}
    }
    private void CancelSmartCutDraft()
    {
        if (CutUse == CutUsage.Direct) { CancelSmartCut(); return; }
        ResetSmartCutDrag();
        _smartCutInteraction = CutInteraction.None; ClearSmartCutTargetHover();
        if (_smartCutActive) PrepareSmartCutPreview();
    }
    private void EscapeSmartCut()
    {
        if (CutUse == CutUsage.Direct) { CancelSmartCut(); CanvasViewport.InteractionSurface.Focus(); return; }
        if (_smartCutInteraction == CutInteraction.None) { CancelSmartCut(); return; }
        CancelSmartCutDraft();
        CanvasViewport.InteractionSurface.Focus();
    }

    private void DrawSmartCutPreview()
    {
        foreach (var control in _smartCutVisuals) DrawingCanvas.Children.Remove(control);
        _smartCutVisuals.Clear(); _smartCutHoverVisual = null; _smartCutTargetVisuals.Clear(); _smartCutPointerVisual = null;
        if (!_smartCutActive) return;
        var zoom = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        void Add(IShape shape, DocumentAffine world, string brush, double width, bool fill)
        {
            var visual = CutVisual(shape,world,brush,width,fill);
            if (visual == null) return;
            DrawingCanvas.Children.Add(visual); _smartCutVisuals.Add(visual);
        }
        if (_smartCutPlan != null)
            foreach (var replacement in _smartCutPlan.Replacements)
                foreach (var piece in replacement.Pieces)
                { var world = AffineGeometry.ParentTransform(replacement.Source.Original) * piece.DocumentTransform;
                    Add(piece,world,"AccentBrush",3,false); Add(piece,world,"AccentBrush",1,true); }
        if(_rasterCutSession!=null)
            foreach(var gesture in _rasterCutSession.Gestures)Add(gesture,DocumentAffine.Identity,"GuideBrush",2,false);
        if (_smartCutDrawingBlade != null) Add(_smartCutDrawingBlade,DocumentAffine.Identity,"GuideBrush",2,false);
        else if (_smartCutBlade is PathShape blade && DocumentHierarchyLocator.Find(_viewModel!.Document,blade) == null)
            Add(blade,DocumentAffine.Identity,"GuideBrush",2,false);
        foreach (var p in _smartCutIntersections)
        {
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 7/zoom, Height = 7/zoom, IsHitTestVisible = false };
            dot.Bind(Shape.FillProperty,new DynamicResourceExtension("GuideBrush"));
            Canvas.SetLeft(dot,p.X-3.5/zoom); Canvas.SetTop(dot,p.Y-3.5/zoom);
            DrawingCanvas.Children.Add(dot); _smartCutVisuals.Add(dot);
        }
        DrawSmartCutHover();
        DrawSmartCutTargetHover();
        if (CutUse == CutUsage.Direct)
        {
            // Screen-sized guidance and refusal/preview state, without an operation palette.
            var origin = CanvasViewport.ViewportState.ScreenToWorld(new Avalonia.Point(16,52));
            var text = new TextBlock { Name = "SmartCutCanvasStatus", Text = CanvasViewport.FindControl<TextBlock>("SmartCutStatus")!.Text,
                FontSize = 13/zoom, MaxWidth = Math.Max(120,Math.Min(600,CanvasViewport.InteractionSurface.Bounds.Width-48))/zoom,
                TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
            text.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("PrimaryTextBrush"));
            var hint = new Border { Child = text, Padding = new Avalonia.Thickness(6/zoom), IsHitTestVisible = false };
            hint.Bind(Border.BackgroundProperty,new DynamicResourceExtension("PanelBackgroundAlt"));
            Canvas.SetLeft(hint, origin.X); Canvas.SetTop(hint, origin.Y);
            DrawingCanvas.Children.Add(hint); _smartCutVisuals.Add(hint);
        }
        DrawSmartCutPointer();
    }
    private void DrawSmartCutPointer()
    {
        if (_smartCutPointerVisual != null)
        { DrawingCanvas.Children.Remove(_smartCutPointerVisual); _smartCutVisuals.Remove(_smartCutPointerVisual); _smartCutPointerVisual = null; }
        if (!_smartCutActive || CutUse != CutUsage.Direct || !_smartCutPointerInside || _smartCutPointerAt is not { } at) return;
        var zoom = CanvasViewport.ViewportState.EffectivePixelsPerMillimeter;
        // Same vector icon on all OS; its blade tip (4,2) is the world hotspot.
        var ink = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(OpenDarkIcons.Paths["scissors"]), IsHitTestVisible = false };
        ink.Bind(Shape.FillProperty,new DynamicResourceExtension("GuideBrush"));
        var square = new Canvas { Width = 24, Height = 24, IsHitTestVisible = false }; square.Children.Add(ink);
        var icon = new Viewbox { Child = square, Name = "SmartCutPointer", Width = 24/zoom, Height = 24/zoom, IsHitTestVisible = false };
        Canvas.SetLeft(icon, at.X-4/zoom); Canvas.SetTop(icon, at.Y-2/zoom);
        DrawingCanvas.Children.Add(icon); _smartCutVisuals.Add(icon); _smartCutPointerVisual = icon;
        CanvasViewport.InteractionSurface.Cursor = new Cursor(StandardCursorType.Cross);
    }
    private void ClearSmartCutTargetHover()
    {
        _smartCutTargetHover = null; _smartCutDirectCandidate = null; DrawSmartCutTargetHover();
        _smartCutTargetHitPaths.Clear();
    }
    private void DrawSmartCutTargetHover()
    {
        foreach (var control in _smartCutTargetVisuals)
        { DrawingCanvas.Children.Remove(control); _smartCutVisuals.Remove(control); }
        _smartCutTargetVisuals.Clear();
        if (!_smartCutActive || CutUse != CutUsage.Direct || _smartCutTargetHover == null) return;
        foreach (var leaf in GroupHierarchy.LogicalLeaves(_smartCutTargetHover))
        {
            var visual = CutVisual(leaf is ImageShape image ? RasterSmartCut.NativeRegion(image) : (IShape)ShapeAreaGeometry.NativePath(leaf),AffineGeometry.EffectiveTransform(leaf),"GuideBrush",3,false);
            if (visual == null) continue;
            visual.Name = "SmartCutTargetHighlight";
            DrawingCanvas.Children.Add(visual); _smartCutVisuals.Add(visual); _smartCutTargetVisuals.Add(visual);
        }
    }
    private Control? CutVisual(IShape shape, DocumentAffine world, string brush, double width, bool fill)
    {
        if (shape is VectorMasterShape master) shape = master.Geometry;
        if (shape is not ITypedPathShape path) return null;
        var copy = (ITypedPathShape)ContourGeometry.PathCopy(path);
        ReflectionGeometry.TransformPath(copy,world.Apply);
        var geometry = new PathGeometry { FillRule = path is CompoundPathShape { FillRule: PathFillRule.EvenOdd } ? FillRule.EvenOdd : FillRule.NonZero };
        foreach (var contour in ContourGeometry.Contours(copy)) geometry.Figures!.Add(CreatePathFigure(contour));
        var visual = new Avalonia.Controls.Shapes.Path { Data = geometry, StrokeThickness = width/CanvasViewport.ViewportState.EffectivePixelsPerMillimeter,
            IsHitTestVisible = false, Opacity = fill ? .25 : .95 };
        visual.Bind(Shape.StrokeProperty,new DynamicResourceExtension(brush));
        if (fill) visual.Bind(Shape.FillProperty,new DynamicResourceExtension(brush));
        return visual;
    }
    private void DrawSmartCutHover()
    {
        if (_smartCutHoverVisual != null)
        { DrawingCanvas.Children.Remove(_smartCutHoverVisual); _smartCutVisuals.Remove(_smartCutHoverVisual); _smartCutHoverVisual = null; }
        if (_smartCutHover == null || !_smartCutActive) return;
        _smartCutHoverVisual = CutVisual(_smartCutHover.WorldPiece,_smartCutHover.Source.World,"DangerBrush",5,false);
        if (_smartCutHoverVisual == null) return;
        DrawingCanvas.Children.Add(_smartCutHoverVisual); _smartCutVisuals.Add(_smartCutHoverVisual);
    }
}
