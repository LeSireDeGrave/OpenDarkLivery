// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

public sealed class AgentPaletteControl : UserControl, IDisposable
{
    internal readonly Button AnalyzeDocument = new() { Name = "AgentAnalyzeDocument", Content = "Analyser le document" };
    internal readonly Button AnalyzeSelection = new() { Name = "AgentAnalyzeSelection", Content = "Analyser la sélection" };
    internal readonly Button Cancel = new() { Name = "AgentCancelAnalysis", Content = "Annuler l’analyse" };
    internal readonly Button Dock = new() { Name = "AgentDock", Content = "Ancrer" };
    internal readonly Button Locate = new() { Name = "AgentLocate", Content = "Centrer la vue sur ce problème" };
    internal readonly Button Preview = new() { Name = "AgentPreview", Content = "Prévisualiser la fermeture" };
    internal readonly Button Apply = new() { Name = "AgentApply", Content = "Confirmer la fermeture", IsEnabled = false };
    internal readonly Button Discard = new() { Name = "AgentDiscard", Content = "Annuler la proposition" };
    internal readonly ListBox Results = new() { Name = "AgentResults", IsVisible = false, MaxHeight = 260, HorizontalAlignment = HorizontalAlignment.Stretch };
    internal readonly TextBlock Status = Text("Analyse locale à la demande. Aucune modification automatique.", "AgentStatus");
    internal readonly TextBlock Explanation = Text("Choisissez un diagnostic pour afficher sa position et ses conséquences.", "AgentExplanation");
    internal readonly TextBlock Advice = Text("Les chemins ouverts peuvent être intentionnels. Les contrôles V1 ne garantissent pas l’absence de toute anomalie.", "AgentAdvice");
    internal readonly TextBlock Effects = Text("", "AgentEffects");
    internal readonly StackPanel PreviewBody = new() { Name = "AgentPreviewBody", IsVisible = false, Spacing = 6 };
    internal readonly Expander AnalyzeSection = Section("Analyser", true);
    internal readonly Expander CorrectionSection = Section("Corrections", true);
    internal readonly Expander HelpSection = Section("Aide", true);
    private readonly Image _before = new() { Name = "AgentBefore", Height = 130, Stretch = Stretch.Uniform };
    private readonly Image _after = new() { Name = "AgentAfter", Height = 130, Stretch = Stretch.Uniform };
    private Bitmap? _beforeBitmap, _afterBitmap;
    internal readonly TextBlock Journal = new() { Name = "AgentJournal", IsVisible = false, TextWrapping = TextWrapping.Wrap };
    internal event Action? DiagnosticSelected;
    internal AgentDiagnostic? Selected => Results.SelectedItem as AgentDiagnostic;
    public AgentPaletteControl()
    {
        var analyze = new StackPanel { Spacing = 6 };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { AnalyzeDocument, AnalyzeSelection, Cancel }) { b.Margin = new Thickness(0, 0, 6, 6); buttons.Children.Add(b); }
        analyze.Children.Add(buttons); analyze.Children.Add(Status); analyze.Children.Add(Results);
        AnalyzeSection.Content = analyze;
        var correction = new StackPanel { Spacing = 6 };
        correction.Children.Add(Explanation); correction.Children.Add(Locate); correction.Children.Add(Preview);
        PreviewBody.Children.Add(Effects);
        var pictures = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var first = new StackPanel { Spacing = 4 }; first.Children.Add(Text("Avant")); first.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(3), Child = _before });
        var last = new StackPanel { Spacing = 4 }; last.Children.Add(Text("Après")); last.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(3), Child = _after });
        Grid.SetColumn(last, 1); pictures.Children.Add(first); pictures.Children.Add(last);
        PreviewBody.Children.Add(pictures);
        var decisions = new WrapPanel(); decisions.Children.Add(Apply); decisions.Children.Add(Discard); PreviewBody.Children.Add(decisions);
        correction.Children.Add(PreviewBody); correction.Children.Add(Journal); CorrectionSection.Content = correction;
        HelpSection.Content = Advice;
        var content = new StackPanel { Spacing = 6, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Top };
        var header = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(Dock, Avalonia.Controls.Dock.Right); header.Children.Add(Dock);
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new OpenDarkIcon { Name = "AgentPaletteIcon", Key = "agent-ai", Width = 20, Height = 20 });
        var label = WindowUx.Label("Agent.Title"); label.VerticalAlignment = VerticalAlignment.Center; title.Children.Add(label);
        header.Children.Add(title);
        content.Children.Add(header); content.Children.Add(AnalyzeSection); content.Children.Add(CorrectionSection); content.Children.Add(HelpSection);
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Classes.Add("od-panel-scroll"); Content = scroll;
        Results.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<AgentDiagnostic>((d, _) => Text(d?.ToString() ?? ""));
        Results.SelectionChanged += (_, _) => DiagnosticSelected?.Invoke();
    }
    private static TextBlock Text(string text, string? name = null) => new() { Name = name, Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
    private static Expander Section(string header, bool expanded)
    {
        var e = new Expander { Header = header, IsExpanded = expanded, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        e.Classes.Add("od-panel-section"); return e;
    }
    internal void SetResults(IReadOnlyList<AgentDiagnostic> results) { Results.ItemsSource = results; Results.IsVisible = results.Count > 0; }
    internal void ClearPreview()
    {
        Apply.IsEnabled = false; PreviewBody.IsVisible = false;
        _before.Source = _after.Source = null; _beforeBitmap?.Dispose(); _afterBitmap?.Dispose(); _beforeBitmap = _afterBitmap = null;
    }
    internal void ShowPreview(PreviewImage before, PreviewImage after, string effects)
    {
        ClearPreview(); using var a = before.OpenRead(); using var b = after.OpenRead();
        _before.Source = _beforeBitmap = new Bitmap(a); _after.Source = _afterBitmap = new Bitmap(b);
        Effects.Text = effects; PreviewBody.IsVisible = true; Apply.IsEnabled = true;
    }
    public void Dispose() => ClearPreview();
}
