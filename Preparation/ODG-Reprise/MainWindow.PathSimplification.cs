// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private PathSimplificationSession? _simplifySession;
    private PathSimplificationResult? _simplifyResult;
    private PathSimplificationPanel? _simplifyPanel;
    private CancellationTokenSource? _simplifyCancellation;
    private UiCommand? _simplifyApply;
    private UiCommand? _simplifyOpen;
    private int _simplifyGeneration;
    private bool _simplifyApplying;
    internal Task PathSimplificationCompletion { get; private set; } = Task.CompletedTask;

    private bool CanSimplifyPath() => _simplifySession == null && EditingCommandContext() && ShellCanTransform() && !OperationPaletteDecisionPending &&
        !_smartCutActive && !_clipboardBusy && _pathExtension == null && _pathNodeEditing?.IsDragging != true &&
        _dragPointer == null && _resizePointer == null && _vectorSession == null && _cropImage == null &&
        _selectionService.GetSelectedShapes() is [var source] &&
        !IsFinalizedVectorComposition(source) && _viewModel != null && PathSimplificationSession.UnavailableReason(_viewModel.Document, source) == null;

    private void InitializePathSimplification(UiCommand open)
    {
        _simplifyOpen = open;
        this.FindControl<MenuItem>("SimplifyPathMenuItem")!.Command = open;
        _simplifyApply = new UiCommand(ApplyPathSimplification, () => _simplifyResult?.CanApply == true && _simplifySession?.IsCurrent() == true && !OperationPaletteDecisionPending);
        UiCommands.Register("path.simplify.apply", _simplifyApply, "Appliquer la simplification", "path");
        UiCommands.Register("path.simplify.cancel", new UiCommand(CancelPathSimplification), "Annuler la simplification", "path");
        _viewModel!.Document.StateChanged += SimplificationDocumentChanged;
        _selectionService.SelectionChanged += args =>
        {
            // The detached session still belongs to its source when the user browses another
            // selection. Actual document edits retain the existing stale-session cancellation.
            open.RaiseCanExecuteChanged();
            UpdateSimplificationHint();
        };
        Closed += (_, _) => { _viewModel.Document.StateChanged -= SimplificationDocumentChanged; CancelPathSimplification(); };
    }
    private void SimplificationDocumentChanged(object? sender, EventArgs e)
    {
        if (!_simplifyApplying && _simplifySession != null) CancelPathSimplification();
        _simplifyOpen?.RaiseCanExecuteChanged();
        UpdateSimplificationHint();
    }
    private void UpdateSimplificationHint()
    {
        var reason = _selectionService.GetSelectedShapes() is [var source] && _viewModel != null
            ? PathSimplificationSession.UnavailableReason(_viewModel.Document, source) : "Sélectionnez un seul chemin natif, éventuellement dans un groupe.";
        ToolTip.SetTip(this.FindControl<MenuItem>("SimplifyPathMenuItem")!, reason ?? "Simplifier avec aperçu ; les nœuds sélectionnés restent protégés.");
    }
    private void BeginPathSimplification()
    {
        if (!CanSimplifyPath()) return;
        var source = _selectionService.GetSelectedShapes().Single();
        var protectedNodes = _pathNodeEditing?.SelectedNodeIds.ToArray();
        EndColorTool(); EndMeasurement();
        // Keep the existing editor/selected node identities during preview and cancellation.
        try
        {
            _simplifySession = new(_viewModel!.Document, source, protectedNodes);
            _simplifyPanel = new(_simplifyApply!, UiCommands.FindCommand("path.simplify.cancel")!, QueuePathSimplification);
            ShowWorkPanel(_simplifyPanel, "Simplifier", "PathSimplificationWindow", CancelPathSimplification);
            QueuePathSimplification();
            _simplifyOpen?.RaiseCanExecuteChanged();
        }
        catch (Exception e) when (e is PathSimplificationException or ArgumentException)
        { CancelPathSimplification(); _ = ShowMessage("Simplification refusée", e.Message); }
    }
    private void QueuePathSimplification()
    {
        _simplifyCancellation?.Cancel(); _simplifyCancellation?.Dispose(); _simplifyCancellation = new();
        var generation = ++_simplifyGeneration; _simplifyResult = null; _simplifyApply?.RaiseCanExecuteChanged();
        var session = _simplifySession; var panel = _simplifyPanel;
        if (session == null || panel == null) return;
        panel.SetBusy();
        PathSimplificationCompletion = CalculatePathSimplificationAsync(session, panel, generation, _simplifyCancellation.Token);
    }
    private async Task CalculatePathSimplificationAsync(PathSimplificationSession session, PathSimplificationPanel panel, int generation, CancellationToken token)
    {
        try
        {
            var options = panel.Options;
            await Task.Delay(60, token);
            var result = await Task.Run(() => session.Calculate(options, token), token);
            if (generation != _simplifyGeneration || !ReferenceEquals(session, _simplifySession) || !session.IsCurrent()) return;
            _simplifyResult = result; panel.Status.Text = result.Message;
            var before = session.Preview(result, false); var after = session.Preview(result, true);
            var x = before.GetWorldBounds(); var y = after.GetWorldBounds();
            var bounds = new ShapeBounds(Math.Min(x.MinX, y.MinX), Math.Min(x.MinY, y.MinY), Math.Max(x.MaxX, y.MaxX), Math.Max(x.MaxY, y.MaxY));
            panel.SetPreviews(SimplificationPreview(before, bounds), SimplificationPreview(after, bounds));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is PathSimplificationException or ArgumentException or NotSupportedException)
        { if (generation == _simplifyGeneration) { _simplifyResult = null; panel.Busy.IsVisible = false; panel.Status.Text = "Refus : " + e.Message; } }
        finally { if (generation == _simplifyGeneration) _simplifyApply?.RaiseCanExecuteChanged(); }
    }
    private Control SimplificationPreview(IShape shape, ShapeBounds bounds)
    {
        var scale = 160 / Math.Max(.001, Math.Max(bounds.Width, bounds.Height));
        var canvas = new Canvas { Width = Math.Max(12, bounds.Width * scale + 12), Height = Math.Max(12, bounds.Height * scale + 12), ClipToBounds = true };
        if (CreateShapeControl(shape) is { } visual)
        {
            var host = new Canvas { IsHitTestVisible = false, RenderTransform = new MatrixTransform(new Matrix(scale, 0, 0, scale, 6 - bounds.MinX * scale, 6 - bounds.MinY * scale)) };
            host.Children.Add(visual); canvas.Children.Add(host);
        }
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 180 };
    }
    private void ApplyPathSimplification()
    {
        if (_simplifySession == null || _simplifyResult?.CanApply != true || OperationPaletteDecisionPending) return;
        try
        {
            _simplifyApplying = true; _simplifySession.Apply(_simplifyResult, SelectHistoryShapes);
            CancelPathSimplification(); RefreshAfterHistory();
        }
        catch (PathSimplificationException e) { if (_simplifyPanel != null) _simplifyPanel.Status.Text = "Refus : " + e.Message; }
        finally { _simplifyApplying = false; }
    }
    private void CancelPathSimplification()
    {
        ++_simplifyGeneration; _simplifyCancellation?.Cancel(); _simplifyCancellation?.Dispose(); _simplifyCancellation = null;
        _simplifySession?.Cancel(); _simplifySession = null; _simplifyResult = null; _simplifyPanel = null;
        CloseWorkPanel();
        _simplifyApply?.RaiseCanExecuteChanged();
        _simplifyOpen?.RaiseCanExecuteChanged();
    }
}
