// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private readonly Dictionary<PathSplitOperation, UiCommand> _pathSplitCommands = new();
    private readonly Dictionary<PathSplitOperation, (PathSplitRequest Request, DateTime Modified)> _pathSplitRefusals = new();
    private CancellationTokenSource? _pathSplitCancellation;
    private PathSplitRequest? _pathSplitPending;
    private IShape[] _pathSplitStatusSelection = Array.Empty<IShape>();
    private UiCommand? _separateHereCommand;
    internal Task? PathSplitTask { get; private set; }
    internal bool PathSplitBusy => _pathSplitPending != null;

    private void InitializePathSplitCommands()
    {
        foreach (var operation in new[]{PathSplitOperation.Close,PathSplitOperation.SeparateClosed})
        {
            var command = new UiCommand(() => PathSplitTask = RunPathSplit(operation), () => CanExecutePathSplit(operation));
            _pathSplitCommands.Add(operation, command);
            UiCommands.Register(PathSplitEditing.CommandId(operation), command, PathSplitLabel(operation), "Chemin");
            var prefix = operation switch
            {
                PathSplitOperation.Close => "SeparateIntersections", _ => "SeparateForms"
            };
            BindTextPathMenus(command, this.FindControl<MenuItem>(prefix + "MenuItem")!,
                CanvasViewport.FindControl<MenuItem>(prefix + "ContextMenuItem")!);
        }
        _separateHereCommand=new UiCommand(()=>PathSplitTask=RunPathSplit(PathSplitOperation.Here),CanExecuteSeparateHere);
        UiCommands.Register(PathSplitEditing.CommandId(PathSplitOperation.Here),_separateHereCommand,PathSplitLabel(PathSplitOperation.Here),"Chemin");
        BindTextPathMenus(_separateHereCommand,this.FindControl<MenuItem>("SeparateHereMenuItem")!,CanvasViewport.FindControl<MenuItem>("SeparateHereContextMenuItem")!);
        App.LanguageChanged += RefreshPathSplitLanguage;
        Closed += (_, _) => { _pathSplitCancellation?.Cancel(); App.LanguageChanged -= RefreshPathSplitLanguage; };
    }

    private string PathSplitLabel(PathSplitOperation operation) =>
        this.TryFindResource(PathSplitEditing.ResourceKey(operation), out var value) && value is string text
            ? text : PathSplitEditing.Label(operation);
    private string PathSplitMessage(string key, string fallback) =>
        this.TryFindResource("PathSplit." + key, out var value) && value is string text ? text : fallback;
    private void RefreshPathSplitLanguage()
    {
        RefreshPathSplitCommands();
    }
    private bool CanExecuteSeparateHere()=>!PathSplitBusy&&EditingCommandContext()&&CanChangePathTopology&&
        _pathNodeEditing is {IsDragging:false} editing&&_pathSegmentEditing?.IsDragging!=true&&_viewModel!=null&&
        PathSeparateHere.CanApply(_viewModel.Document,editing.Path,editing.SelectedNodeIds);
    private void RefreshSeparateHereCommand()
    {
        _separateHereCommand?.RaiseCanExecuteChanged();
        var visible=_pathNodeEditing!=null;
        this.FindControl<MenuItem>("SeparateHereMenuItem")!.IsVisible=visible;
        CanvasViewport.FindControl<MenuItem>("SeparateHereContextMenuItem")!.IsVisible=visible;
    }
    private bool CanExecutePathSplit(PathSplitOperation operation)
    {
        if (PathSplitBusy || !EditingCommandContext() || _pathNodeEditing != null || _viewModel == null) return false;
        var selection = _selectionService.GetSelectedShapes();
        if (selection.Any(IsFinalizedVectorComposition)) return false;
        if (!PathSplitEditing.CanApply(_viewModel.Document, selection, operation)) return false;
        if (!_pathSplitRefusals.TryGetValue(operation, out var refusal)) return true;
        // Known topology refusals are reused only for precisely the same state.
        return refusal.Request.Document != _viewModel.Document || refusal.Modified != _viewModel.Document.Modified ||
               !selection.ToHashSet().SetEquals(refusal.Request.Selection) ||
               !ShapeStateCapture.Equivalent(refusal.Request.Before, ShapeStateCapture.CaptureMany(refusal.Request.Selection));
    }
    private void RefreshPathSplitCommands()
    {
        if (!_selectionService.GetSelectedShapes().ToHashSet().SetEquals(_pathSplitStatusSelection)) SetPathSplitStatus("");
        if (_pathSplitRefusals.Values.Any(r => r.Request.Document != _viewModel?.Document)) _pathSplitRefusals.Clear();
        if (_pathSplitPending is { } pending && (_viewModel?.Document != pending.Document ||
            !_selectionService.GetSelectedShapes().ToHashSet().SetEquals(pending.Selection))) _pathSplitCancellation?.Cancel();
        foreach (var command in _pathSplitCommands.Values) command.RaiseCanExecuteChanged();
        RefreshSeparateHereCommand();
    }
    private void SetPathSplitStatus(string message)
    {
        _pathSplitStatusSelection = _selectionService.GetSelectedShapes().ToArray();
        CanvasViewport.FindControl<TextBlock>("PathSplitStatus")!.Text = message;
        CanvasViewport.FindControl<Border>("PathSplitStatusPanel")!.IsVisible = message.Length != 0;
    }
    private async Task RunPathSplit(PathSplitOperation operation)
    {
        if (_viewModel == null) return;
        var cancellation = new CancellationTokenSource(); _pathSplitCancellation = cancellation;
        PathSplitRequest? request = null;
        PathSeparateHereRequest? here = null;
        PathSeparateGroupingScene? grouping = null;
        try
        {
            if(operation==PathSplitOperation.Here)
            {
                if(!CanExecuteSeparateHere())return;
                here=PathSeparateHere.Capture(_viewModel.Document,_pathNodeEditing!.Path,_pathNodeEditing.SelectedNodeIds);
                request=here.Request;
                grouping=PathSeparateHereGrouping.Capture(request);
            }
            else request = PathSplitEditing.Capture(_viewModel.Document, _selectionService.GetSelectedShapes(), operation, cancellation.Token);
            _pathSplitPending = request; SetPathSplitStatus(""); RefreshPathSplitCommands();
            var plan = await Task.Run(() => here!=null
                ?PathSeparateHereGrouping.Calculate(PathSeparateHere.Calculate(here,cancellation.Token),grouping!,cancellation.Token)
                :PathSplitEditing.Calculate(request, cancellation.Token), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_viewModel.Document != request.Document || !_selectionService.GetSelectedShapes().ToHashSet().SetEquals(request.Selection)) return;
            _pathSplitPending = null;
            if(here!=null)
            {
                if(_pathNodeEditing==null||_pathNodeEditing.Path!=request.Sources[0].Original||
                    !_pathNodeEditing.SelectedNodeIds.SetEquals(here.Nodes))return;
                ExitPathEditing();
            }
            PathSplitEditing.Apply(plan, SelectHistoryShapes);
            if (plan.Replacements.Count == 0) _pathSplitRefusals[operation] = (request, request.Document.Modified);
            else RefreshAfterHistory();
            SetPathSplitStatus(string.Join("\n", plan.Diagnostics.Select(d => PathSplitMessage(d.Code, d.Message)).Distinct()));
        }
        catch (OperationCanceledException) { SetPathSplitStatus(""); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or NotSupportedException or BooleanGeometryException or ContourToolException)
        {
            if (request != null && !cancellation.IsCancellationRequested)
                _pathSplitRefusals[operation] = (request, request.Document.Modified);
            SetPathSplitStatus(exception is PathSplitRefusal refusal?PathSplitMessage(refusal.Code,exception.Message):exception.Message);
        }
        finally
        {
            _pathSplitPending = null; _pathSplitCancellation = null; cancellation.Dispose(); RefreshPathSplitCommands();
        }
    }
}
