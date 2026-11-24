// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private AgentAnalysisSession? _agentAnalysis;
    private AgentClosurePreview? _agentPreview;
    private CancellationTokenSource? _agentCancellation;
    private ContextualOperationPanel? _agentFloating;
    private bool _agentBusy;
    private long _agentGeneration;
    internal Task AgentCompletion { get; private set; } = Task.CompletedTask;
    internal AgentAnalysisResult? AgentResult { get; private set; }
    internal double AgentCaptureUiMs => _agentAnalysis?.Snapshot.CaptureUiMs ?? 0;
    internal double AgentValidationUiMs => _agentAnalysis?.ValidationUiMs ?? 0;
    internal ILocalDocumentAnalyzer AgentAnalyzer { get; set; } = new LocalGeometryAnalyzer();
    private bool AgentCurrent() => _viewModel != null && _agentAnalysis?.BelongsTo(_viewModel.Document) == true && _agentAnalysis.IsCurrent();
    private bool CanAnalyzeAgent() => _viewModel != null && !HasWorkOperation && !_agentBusy && !_fileOperationActive && !OperationPaletteDecisionPending &&
        !_smartCutActive && !_symmetryActive && !_booleanActive && !_contourActive && _cropImage == null && _pathNodeEditing == null;
    private void InitializeAgent()
    {
        _agentFloating = new() { Name = "AgentPalette", IsVisible = false, PreferredWidth = 440, PreferredHeight = 600 };
        AttachOperationPalette("AgentPalette", "Agent.Title", CloseAgent, _agentFloating);
        UiCommands.Register("agent.open", new UiCommand(OpenAgent), "Agent IA", "Vue");
        UiCommands.Register("agent.analyze.document", new UiCommand(() => AgentCompletion = AnalyzeAgentAsync(false), CanAnalyzeAgent));
        UiCommands.Register("agent.analyze.selection", new UiCommand(() => AgentCompletion = AnalyzeAgentAsync(true), () => CanAnalyzeAgent() && _selectionService.HasSelection));
        UiCommands.Register("agent.cancel", new UiCommand(CancelAgentAnalysis, () => _agentBusy));
        UiCommands.Register("agent.preview", new UiCommand(PreviewAgentCorrection, () => !_agentBusy && _agentAnalysis?.Stale == false && AgentPanel.Selected?.CanClose == true && CanAnalyzeAgent()));
        UiCommands.Register("agent.apply", new UiCommand(ApplyAgentCorrection, () => _agentPreview != null && _agentAnalysis?.Stale == false && CanAnalyzeAgent()));
        UiCommands.Register("agent.discard", new UiCommand(DiscardAgentCorrection));
        UiCommands.Register("agent.locate", new UiCommand(() => { if (AgentCurrent()) CanvasViewport.NavigateToAgentDiagnostic(); else AgentInvalidated(); }, () => AgentPanel.Selected != null && _agentAnalysis?.Stale == false));
        AgentPanel.AnalyzeDocument.Command = UiCommands.FindCommand("agent.analyze.document");
        AgentPanel.AnalyzeSelection.Command = UiCommands.FindCommand("agent.analyze.selection");
        AgentPanel.Cancel.Command = UiCommands.FindCommand("agent.cancel");
        AgentPanel.Preview.Command = UiCommands.FindCommand("agent.preview"); AgentPanel.Apply.Command = UiCommands.FindCommand("agent.apply");
        AgentPanel.Discard.Command = UiCommands.FindCommand("agent.discard"); AgentPanel.Locate.Command = UiCommands.FindCommand("agent.locate");
        AgentPanel.DiagnosticSelected += SelectAgentDiagnostic;
        AgentPanel.Dock.Click += (_, _) => { if (_agentFloating!.IsVisible) DockAgent(); else OpenAgent(); };
        var agentMenu = this.FindControl<MenuItem>("AgentMenu")!;
        agentMenu.Command = UiCommands.FindCommand("agent.open");
        agentMenu.Icon = new OpenDarkIcon { Key = "agent-ai", Width = 16, Height = 16 };
        DockShell.PanelActivated += id => { if (id == "agent" && _agentFloating?.IsVisible == true) DockAgent(); };
        DockShell.LayoutChanged += () => { if (_agentFloating?.IsVisible != true && !DockShell.IsPanelPresented("agent")) CanvasViewport.SetAgentHighlight(null); };
        _selectionService.SelectionChanged += AgentSelectionChanged;
        Closed += (_, _) => { CloseAgent(); AgentPanel.Dispose(); _selectionService.SelectionChanged -= AgentSelectionChanged; };
    }
    private void AgentSelectionChanged(OpenDarkLivery.Candidate.Core.Services.SelectionChangedEventArgs _) => RefreshAgentCommands();
    private void RefreshAgentCommands()
    {
        foreach (var id in new[] { "agent.analyze.document", "agent.analyze.selection", "agent.cancel", "agent.preview", "agent.apply", "agent.locate" })
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
    }
    private void OpenAgent()
    {
        if (_agentFloating == null) return;
        DockShell.ShowPanel("agent", false); AgentDockHost.Content = null;
        _agentFloating.Child = AgentPanel; AgentPanel.Dock.Content = "Ancrer"; _agentFloating.IsVisible = true; RefreshAgentCommands();
    }
    private void DockAgent()
    {
        _agentFloating!.IsVisible = false; _agentFloating.Child = null; AgentDockHost.Content = AgentPanel;
        AgentPanel.Dock.Content = "Détacher"; DockShell.ShowPanel("agent");
    }
    private void CloseAgent()
    {
        CancelAgentAnalysis(); _agentAnalysis?.Dispose(); _agentAnalysis = null; AgentResult = null;
        DiscardAgentCorrection(); AgentPanel.SetResults(Array.Empty<AgentDiagnostic>()); CanvasViewport.SetAgentHighlight(null);
        if (_agentFloating != null) { _agentFloating.IsVisible = false; _agentFloating.Child = null; }
        AgentDockHost.Content = AgentPanel; AgentPanel.Dock.Content = "Détacher"; RefreshAgentCommands();
    }
    private void CancelAgentAnalysis()
    {
        ++_agentGeneration; _agentCancellation?.Cancel(); _agentBusy = false;
        AgentPanel.Status.Text = "Analyse annulée. Le document reste intact."; RefreshAgentCommands();
    }
    private void AgentInvalidated()
    {
        _agentCancellation?.Cancel(); _agentPreview = null; AgentPanel.ClearPreview(); CanvasViewport.SetAgentHighlight(null);
        AgentPanel.SetResults(Array.Empty<AgentDiagnostic>()); AgentResult = null;
        AgentPanel.Status.Text = "Analyse périmée : le document a changé. Relancez l’analyse."; RefreshAgentCommands();
        AgentPanel.Explanation.Text = "Les constats précédents ne sont plus valides pour le document actuel.";
        AgentPanel.Advice.Text = "Relancez l’analyse du document ou de la sélection avant toute correction.";
    }
    private async Task AnalyzeAgentAsync(bool selection)
    {
        if (!CanAnalyzeAgent()) return;
        CancelAgentAnalysis(); _agentAnalysis?.Dispose(); _agentAnalysis = null; DiscardAgentCorrection();
        AgentResult = null; AgentPanel.SetResults(Array.Empty<AgentDiagnostic>()); CanvasViewport.SetAgentHighlight(null);
        var generation = ++_agentGeneration; var cancellation = new CancellationTokenSource();
        _agentCancellation?.Dispose(); _agentCancellation = cancellation; _agentBusy = true;
        AgentPanel.Status.Text = "Analyse locale en cours…"; RefreshAgentCommands();
        try
        {
            var session = new AgentAnalysisSession(_viewModel!.Document, selection ? _selectionService.GetSelectedShapes().ToArray() : null, cancellation.Token);
            _agentAnalysis = session; session.Invalidated += AgentInvalidated;
            var analyzer = AgentAnalyzer;
            var result = await Task.Run(() => analyzer.Analyze(session.Snapshot, cancellation.Token), cancellation.Token);
            if (generation != _agentGeneration) return;
            if (!AgentCurrent()) { AgentInvalidated(); return; }
            AgentResult = result; AgentPanel.SetResults(result.Diagnostics);
            AgentPanel.Status.Text = $"{result.ObjectsInspected} objets dont {result.GeometriesInspected} tracés contrôlés · {result.Diagnostics.Length} constats" +
                (result.Truncated ? " · liste limitée à 2 000 résultats : analysez une sélection plus petite." : " · contrôles V1 terminés.") +
                $" Capture UI {session.Snapshot.CaptureUiMs:0.0} ms · analyse {result.DurationMs:0.0} ms.";
        }
        catch (OperationCanceledException) { if (generation == _agentGeneration && _agentAnalysis?.Stale != true) AgentPanel.Status.Text = "Analyse annulée. Aucun résultat publié."; }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or ContourToolException)
        { AgentPanel.Status.Text = e.Message; }
        finally { if (generation == _agentGeneration) { _agentBusy = false; RefreshAgentCommands(); } }
    }
    private void SelectAgentDiagnostic()
    {
        DiscardAgentCorrection();
        if (AgentPanel.Selected is not {} d) { CanvasViewport.SetAgentHighlight(null); RefreshAgentCommands(); return; }
        if (!AgentCurrent()) { AgentInvalidated(); return; }
        AgentPanel.Explanation.Text = $"{d.SeverityLabel} · {d.Certainty}\n{d.Explanation}\nPosition : {d.Position.X:0.######} ; {d.Position.Y:0.######} mm.";
        AgentPanel.Advice.Text = d.Advice; CanvasViewport.SetAgentHighlight(d); RefreshAgentCommands();
    }
    private static PreviewImage RenderAgentPreview(IShape source)
    {
        var document = new Document(); document.ActiveLayer.AddShape(source);
        return PreviewSceneRenderer.Render(document, 320, 180, CancellationToken.None);
    }
    private void PreviewAgentCorrection()
    {
        DiscardAgentCorrection();
        if (_agentAnalysis == null || AgentPanel.Selected is not {} d || !CanAnalyzeAgent()) return;
        try
        {
            var preview = new AgentClosurePreview(_viewModel!.Document, _agentAnalysis, d);
            var before = RenderAgentPreview(preview.Before); var after = RenderAgentPreview(preview.After);
            AgentPanel.ShowPreview(before, after, preview.Effects); _agentPreview = preview;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or ContourToolException or NotSupportedException)
        { AgentPanel.Status.Text = e.Message; }
        RefreshAgentCommands();
    }
    private void DiscardAgentCorrection() { _agentPreview = null; AgentPanel.ClearPreview(); RefreshAgentCommands(); }
    private void ApplyAgentCorrection()
    {
        if (_agentPreview is not {} preview || !CanAnalyzeAgent()) return;
        if (!AgentCurrent()) { AgentInvalidated(); return; }
        try
        {
            preview.Apply(true); _agentPreview = null;
            AgentPanel.Journal.Text = "Dernière action : fermeture confirmée. Une opération dans l’historique ; Undo disponible.";
            AgentPanel.Journal.IsVisible = true;
            RedrawShapes(); UpdateSelectionUI();
        }
        catch (Exception e) when (e is InvalidOperationException or ContourToolException) { AgentPanel.Status.Text = e.Message; }
        DiscardAgentCorrection(); RefreshAgentCommands();
    }
}
