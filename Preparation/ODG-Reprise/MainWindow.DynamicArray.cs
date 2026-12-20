// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private DynamicArrayPanelControl? _arrayPanel;
    private bool _renderingArrayOccurrences;
    private DynamicArrayShape? _repeatCentrePlacement;
    private IShapeStateSnapshot? _repeatWarningState;
    private ShapeBounds? _repeatWarningPage;
    private DynamicRepeatOccupancy.Result? _repeatWarningResult;
    private bool CanAdjustRepeat => SelectedDynamicArray is { Parameters.Mode: DynamicRepeatMode.Circular } a &&
        !IsEffectivelyLocked(a) && DynamicRepeatOccupancy.CanAdjustRadius(a);
    private bool CanPlaceRepeatCentre => SelectedDynamicArray is { Parameters.Mode: DynamicRepeatMode.Circular } a && !IsEffectivelyLocked(a);
    private bool RepeatCentrePress(Avalonia.Input.PointerPressedEventArgs e)
    {
        if(!_point9&&SelectedDynamicArray is {Parameters.Layout.Mode:"Ligne"} line&&
           !IsEffectivelyLocked(line)&&e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed){
            var b=line.SourceBounds;var layout=line.Parameters.Layout;
            var step=DocumentAffine.Rotation(layout.Angle).Apply(new Core.Point(layout.Step,0));
            var handle=AffineGeometry.ToWorld(line,new(b.CenterX+step.X,b.CenterY+step.Y));
            var world=GetWorldPointerPosition(e);
            if(double.Hypot(world.X-handle.X,world.Y-handle.Y)*CanvasViewport.ViewportState.EffectivePixelsPerMillimeter<10){
                _drag9=line;_prior9=line.Parameters;e.Pointer.Capture(CanvasViewport.InteractionSurface);e.Handled=true;return true;
            }
        }
        if(_point9&&e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed){
            var where=GetWorldPointerPosition(e);Run9(()=>Pick9(new(where.X,where.Y)));e.Handled=true;return true;
        }
        if(_repeatCentrePlacement is not { } repeat)return false;
        if(!e.GetCurrentPoint(CanvasViewport.InteractionSurface).Properties.IsLeftButtonPressed)return false;
        _repeatCentrePlacement=null;
        if(ReferenceEquals(repeat,SelectedDynamicArray)&&CanPlaceRepeatCentre)
        {
            var w=GetWorldPointerPosition(e);var p=AffineGeometry.ToNative(repeat,new(w.X,w.Y));
            ChangeDynamicArrayParameters(repeat.Parameters with{CentreX=p.X,CentreY=p.Y},"PlaceCentre");
        }
        _arrayPanel?.SetPlacementPending(false);e.Handled=true;return true;
    }
    private void RefreshRepeatWarnings()
    {
        if(_arrayPanel==null || _viewModel==null)return;
        var a=SelectedDynamicArray;
        foreach(var key in new[]{"array.placeCentre","array.centreSource","array.adjustRadius"})
            (UiCommands.FindCommand(key) as UiCommand)?.RaiseCanExecuteChanged();
        if(a==null){_repeatWarningState=null;_repeatWarningResult=null;_arrayPanel.SetWarnings(null);return;}
        var state=ShapeStateCapture.Capture(a);var page=_viewModel.Document.PageBounds;
        if(_repeatWarningState==null || !_repeatWarningState.StateEquals(state) || page!=_repeatWarningPage)
        {
            _repeatWarningResult=DynamicRepeatOccupancy.Analyse(a,page);_repeatWarningState=state;_repeatWarningPage=page;
        }
        _arrayPanel.SetWarnings(_repeatWarningResult);
    }
    private bool TryBeginDynamicArrayHandle(Avalonia.Input.PointerPressedEventArgs e, OpenDarkLivery.Candidate.Viewport.TransformationHandleKind handle, Core.Point pointer)
    {
        if (_selectionService.GetSelectedShapes() is not [DynamicArrayShape array] || _advancedTransformMode ||
            handle == OpenDarkLivery.Candidate.Viewport.TransformationHandleKind.None) return false;
        if (!CanEditSelection(ShapeEditingLocks.Geometry | ShapeEditingLocks.Dimensions | ShapeEditingLocks.Position | ShapeEditingLocks.Rotation))
        { e.Handled = true; return true; }
        _resizeInteraction = new OpenDarkLivery.Candidate.Viewport.DynamicArrayDragInteraction(array, handle, pointer, _shapeProperties?.IsAspectRatioLocked ?? true);
        BeginInteractionHistory(WindowUx.Text("DynamicArray.Change"), new[] { (IShape)array });
        BeginGroupTransformationCapture(e, handle);
        return true;
    }
    private bool CanCreateDynamicArray()
    {
        if (_viewModel == null || _selectionService.GetSelectedShapes() is not [IShape source] || !CanEditShape(source, ShapeEditingLocks.Geometry)) return false;
        return DocumentHierarchyLocator.Find(_viewModel.Document, source) is { } location && !location.Ancestors.Any(g => g is DynamicArrayShape) &&
            !GroupHierarchy.Nodes(source).Any(s => s is DynamicArrayShape or LinkedCloneShape) && GroupHierarchy.Leaves(source).Any();
    }
    private DynamicArrayShape? SelectedDynamicArray => _selectionService.GetSelectedShapes() is [DynamicArrayShape array] ? array : _groupEditPath.OfType<DynamicArrayShape>().LastOrDefault();
    private void InitializeDynamicArray()
    {
        var create = new UiCommand(CreateDynamicArray, CanCreateDynamicArray);
        var independent = new UiCommand(ConvertDynamicArray, () => SelectedDynamicArray is { } array && !IsEffectivelyLocked(array));
        UiCommands.Register("array.create", create, WindowUx.Text("DynamicArray.Title"), WindowUx.Text("DynamicArray.Title"));
        UiCommands.Register("array.independent", independent, WindowUx.Text("DynamicArray.Independent"), WindowUx.Text("DynamicArray.Title"));
        DynamicArrayMenu.Command = create;
        IndependentArrayMenu.Command = independent;
        var place=new UiCommand(()=>{ _repeatCentrePlacement=SelectedDynamicArray;_arrayPanel?.SetPlacementPending(true); },()=>CanPlaceRepeatCentre);
        var centre=new UiCommand(()=>{var a=SelectedDynamicArray!;var b=a.SourceBounds;ChangeDynamicArrayParameters(a.Parameters with{CentreX=b.CenterX,CentreY=b.CenterY},"CentreSource");},()=>CanPlaceRepeatCentre);
        var adjust=new UiCommand(()=>{var a=SelectedDynamicArray!;ChangeDynamicArrayParameters(a.Parameters with{Radius=DynamicRepeatOccupancy.MinimumRadius(a)},"AdjustRadius");},()=>CanAdjustRepeat);
        UiCommands.Register("array.placeCentre",place,WindowUx.Text("DynamicArray.PlaceCentre"),WindowUx.Text("DynamicArray.Title"));
        UiCommands.Register("array.centreSource",centre,WindowUx.Text("DynamicArray.CentreSource"),WindowUx.Text("DynamicArray.Title"));
        UiCommands.Register("array.adjustRadius",adjust,WindowUx.Text("DynamicArray.AdjustRadius"),WindowUx.Text("DynamicArray.Title"));
        _arrayPanel = new DynamicArrayPanelControl(ChangeDynamicArrayParameters, create, independent,place,centre,adjust);
        DockShell.AddPanel("array",PatternTitle,BuildPatterns());

        App.LanguageChanged += RefreshDynamicArrayLanguage;
        Closed += (_, _) => App.LanguageChanged -= RefreshDynamicArrayLanguage;
        _selectionService.SelectionChanged += RefreshDynamicArraySelection;
        Closed += (_, _) => _selectionService.SelectionChanged -= RefreshDynamicArraySelection;
        RefreshDynamicArraySelection();
    }
    private void RefreshDynamicArrayLanguage()
    {
         UpdatePanelMenu();
        RefreshRepeatWarnings();
    }
    private void RefreshDynamicArraySelection()
    {
        _point9=false;
        _arrayPanel?.SetArray(SelectedDynamicArray);
        LoadPatternSelection();
        _repeatCentrePlacement=null;_arrayPanel?.SetPlacementPending(false);RefreshRepeatWarnings();
        (UiCommands.FindCommand("array.create") as UiCommand)?.RaiseCanExecuteChanged();
        (UiCommands.FindCommand("array.independent") as UiCommand)?.RaiseCanExecuteChanged();
        if (SelectedDynamicArray != null && _arrayPanel != null) DockShell.ShowPanel("array");
    }
    private void RefreshDynamicArraySelection(Core.Services.SelectionChangedEventArgs args) => RefreshDynamicArraySelection();
    private void ArrayRefusal()
    {
        if (_arrayPanel != null)
        {
            _arrayPanel.SetError(WindowUx.Text("DynamicArray.TooComplex"));
            DockShell.ShowPanel("array");
        }
    }
    private bool PreflightArrayDuplication()
    {
        var selected = _selectionService.GetSelectedShapes();
        if (selected.Any(s => AffineGeometry.Parent(s) is DynamicArrayShape)) return false;
        var owners = new HashSet<DynamicArrayShape>();
        foreach (var shape in selected)
            for (var p = AffineGeometry.Parent(shape); p != null; p = AffineGeometry.Parent(p)) if (p is DynamicArrayShape array) owners.Add(array);
        try
        {
            foreach (var array in owners)
            {
                var copy = array.Source.Clone();
                var mapping = GroupHierarchy.Nodes(array.Source).Zip(GroupHierarchy.Nodes(copy)).ToDictionary(pair => pair.First,pair => pair.Second);
                foreach (var shape in selected.Where(s => GroupHierarchy.Contains(array,s)))
                    ((GroupShape)AffineGeometry.Parent(mapping[shape])!).AddChild(shape.Clone());
                _ = new DynamicArrayShape(copy,array.Parameters);
            }
            return true;
        }
        catch (DynamicArrayComplexityException) { ArrayRefusal(); return false; }
    }
    private void ValidateDynamicArraySourceEdit(IReadOnlyList<IShape> shapes)
    {
        var owners = new HashSet<DynamicArrayShape>();
        foreach (var shape in shapes)
            for (IGroupShape? owner = AffineGeometry.Parent(shape); owner != null; owner = AffineGeometry.Parent(owner))
                if (owner is DynamicArrayShape array) owners.Add(array);
        try { foreach (var array in owners) array.ValidateSource(); }
        catch (DynamicArrayComplexityException) { throw new InvalidOperationException(WindowUx.Text("DynamicArray.TooComplex")); }
    }
    private void CreateDynamicArray()
    {
        if (!CanCreateDynamicArray() || _viewModel == null) return;
        var source = _selectionService.GetSelectedShapes().Single();
        var location = DocumentHierarchyLocator.Find(_viewModel.Document, source)!;
        DynamicArrayShape array;
        try
        {
            DynamicArrayPolicy.Require(source, new());
            // Temporarily attaching to the new owner is completed by one hierarchy transaction.
            array = new DynamicArrayShape(source, name: WindowUx.Text("DynamicArray.Title"));
        }
        catch (DynamicArrayComplexityException) { ArrayRefusal(); return; }
        _viewModel.Document.History.Push(new UndoableAction(WindowUx.Text("DynamicArray.Create"),
            () => { DocumentHierarchyLocator.Find(_viewModel.Document, array)?.RemoveAtIndex(); AffineGeometry.SetParent(source, location.ParentGroup); location.Insert(location.Index, source); SelectHistoryShapes(new[] { source }); },
            () => { DocumentHierarchyLocator.Find(_viewModel.Document, source)?.RemoveAtIndex(); location.Insert(location.Index, array); AffineGeometry.SetParent(source, array); SelectHistoryShapes(new[] { array }); }));
        RedrawShapes(); UpdateSelectionUI();
    }
    private void ChangeDynamicArrayParameters(DynamicArrayParameters parameters, string property)
    {
        if (_viewModel == null || SelectedDynamicArray is not { } array || IsEffectivelyLocked(array)) return;
        var before = ShapeStateCapture.Capture(array);
        try { array.SetParameters(parameters); }
        catch (DynamicArrayComplexityException) { ArrayRefusal(); _arrayPanel?.SetArray(array, preserveError: true); return; }
        catch (ArgumentException) { _arrayPanel?.SetArray(array); return; }
        var after = ShapeStateCapture.Capture(array);
        if (before.StateEquals(after)) return;
        _viewModel.Document.History.Record(ShapeStateCapture.Command(WindowUx.Text("DynamicArray.Change"), new[] { before }, new[] { after },
                coalesceKey: "array:" + array.Id + ":" + property, select: SelectHistoryShapes));
        _viewModel.Document.NotifyModified(); _arrayPanel?.SetArray(array); RedrawShapes(); UpdateSelectionUI();
    }
    private void ConvertDynamicArray()
    {
        if (_viewModel == null || SelectedDynamicArray is not { } array) return;
        var location = DocumentHierarchyLocator.Find(_viewModel.Document, array)!;
        // Conversion has its own native expansion/storage cost, checked before allocating copies.
        var sourceLeaves = GroupHierarchy.Leaves(array.Source).LongCount();
        var leaves = sourceLeaves * array.Parameters.Occurrences;
        var remaining = _viewModel.Document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes)
            .Where(s => !ReferenceEquals(s,array) && !GroupHierarchy.Contains(array,s)).ToArray();
        if (leaves + location.Layer.Shapes.SelectMany(GroupHierarchy.Leaves).LongCount() - sourceLeaves > Core.Persistence.ProjectPersistenceLimits.MaxShapesPerLayer ||
            remaining.LongLength + GroupHierarchy.Nodes(array.Source).LongCount() * array.Parameters.Occurrences > Core.Persistence.ProjectPersistenceLimits.MaxTotalNodes ||
            remaining.Where(s => s is not IGroupShape).Sum(s => (long)s.Points.Count) + GroupHierarchy.Leaves(array.Source).Sum(s => (long)s.Points.Count) * array.Parameters.Occurrences > Core.Persistence.ProjectPersistenceLimits.MaxTotalPoints)
        { ArrayRefusal(); return; }
        GroupShape group;
        try { group = array.Materialize(); } catch (DynamicArrayComplexityException) { ArrayRefusal(); return; }
        var objects = group.Children.ToArray();
        foreach (var copy in objects) { group.RemoveChild(copy); copy.DocumentTransform = array.DocumentTransform * copy.DocumentTransform; }
        _viewModel.Document.History.Push(new UndoableAction(WindowUx.Text("DynamicArray.Independent"),
            () => { foreach (var copy in objects.Reverse()) DocumentHierarchyLocator.Find(_viewModel.Document, copy)?.RemoveAtIndex(); location.Insert(location.Index, array); SelectHistoryShapes(new[] { array }); },
            () => { DocumentHierarchyLocator.Find(_viewModel.Document, array)?.RemoveAtIndex(); for (var i = 0; i < objects.Length; i++) location.Insert(location.Index + i, objects[i]); SelectHistoryShapes(objects); }));
        RedrawShapes(); UpdateSelectionUI();
    }
    private Control? CreateDynamicArrayControl(DynamicArrayShape array, Func<ITextShape, ITextShape>? renderText)
    {
        if (array.Children.Count != 1) return null;
        DynamicArrayPolicy.Require(array.Source, array.Parameters);
        Control[] sources;
        _renderingArrayOccurrences = true;
        try { sources = GroupHierarchy.VisibleLeaves(array.Source).Select(shape => CreateShapeControl(shape, renderText))
                .Where(c => c != null).Cast<Control>().ToArray(); }
        finally { _renderingArrayOccurrences = false; }
        var bounds = array.GetWorldBounds();
        var matrix = AffineGeometry.EffectiveTransform(array);
        var padding = GroupHierarchy.Leaves(array.Source).Select(s =>
            (s.VisualStyle.Stroke.Width + s.VisualStyle.Shadow.Blur * 3 + Math.Abs(s.VisualStyle.Shadow.OffsetX) + Math.Abs(s.VisualStyle.Shadow.OffsetY) + 2) * AffineGeometry.EffectiveTransform(s).MaxScale).DefaultIfEmpty(2).Max();
        var origin = new Vector(bounds.MinX - padding, bounds.MinY - padding);
        var placement = array.CreatePlacementProvider(); var inverse = matrix.Inverse();
        Avalonia.Matrix WorldPlacement(long index)
        {
            var world = matrix * placement(index) * inverse;
            return new(world.A,world.B,world.C,world.D,world.E,world.F);
        }
        var control = new RepeatedSourceControl(array.Parameters.Occurrences, WorldPlacement,
            new Size(bounds.Width + 2 * padding, bounds.Height + 2 * padding), origin, _groupEditPath.Contains(array)) { Tag = array };
        Canvas.SetLeft(control, origin.X); Canvas.SetTop(control, origin.Y);
        control.SetSources(sources);
        control.Recipe=array.Parameters;
        if (renderText == null && _inlineEditedText is IShape edited && _inlineTextEditor != null && GroupHierarchy.Contains(array, edited))
        {
            var source = sources.FirstOrDefault(c => ReferenceEquals(c.Tag, edited));
            if (source != null && CreateShapeControl(edited) is { } editing) control.SetFirstCellSource(source, editing);
        }
        return control;
    }
}
