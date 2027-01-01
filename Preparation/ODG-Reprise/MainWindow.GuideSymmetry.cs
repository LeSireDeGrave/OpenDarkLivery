// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Canvas? _guideDuplicationPreview;

    internal async Task ShowGuideDuplication(WorkspaceGuide guide)
    {
        if (_viewModel?.Document is not { } document || !document.Guides.Contains(guide) ||
            guide.IsLocked || guide.Symmetry is not { } settings || _guideDuplicationPreview != null) return;
        EndInlineTextEditing();
        var selection = _selectionService.GetSelectedShapes();
        var horizontal = guide.Orientation == GuideOrientation.Horizontal;
        var inclined = guide.Orientation == GuideOrientation.Inclined;
        var side = new ComboBox
        {
            ItemsSource = inclined ? new[] { "Côté négatif", "Côté positif" } : horizontal ? new[] { "Au-dessus de l’axe", "Au-dessous de l’axe" } :
                new[] { "À gauche de l’axe", "À droite de l’axe" },
            SelectedIndex = (int)settings.SourceSide,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var orientation = new ComboBox
        {
            ItemsSource = new[] { "Conserver l’orientation", "Retourner en miroir", "Tourner de 180°", "Lecture conservée", "Orientation identique" },
            SelectedIndex = (int)settings.ContentOrientation,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var live = new CheckBox { Content = inclined ? "Lier les copies" : "Symétrie active · lier les copies et symétriser la peinture", IsChecked = settings.IsLive };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "GuideSymmetryPreviewStatus" };
        var apply = new Button { Content = "Appliquer la duplication", IsDefault = true };
        var save = new Button { Content = "Enregistrer les réglages" };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        var dialog = new Window
        {
            Title = $"Duplication symétrique · {guide.DisplayName}", Width = 455, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 10,
                Children =
                {
                    new TextBlock { Text = $"Axe { (inclined ? "incliné" : horizontal ? "horizontal" : "vertical") } · {guide.PositionMm:0.###} mm" },
                    new TextBlock { Text = "Côté source" }, side,
                    new TextBlock { Text = "Orientation du contenu" }, orientation,
                    live, status,
                    new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { apply, save, cancel } }
                }
            }
        };
        GuideSymmetry ReadSettings() => new((SymmetrySourceSide)side.SelectedIndex,
            (SymmetryContentOrientation)orientation.SelectedIndex, live.IsChecked == true);
        GuideDuplication? operation = null;
        void Refresh()
        {
            if (_guideDuplicationPreview != null) DrawingCanvas.Children.Remove(_guideDuplicationPreview);
            var preview = _guideDuplicationPreview = new Canvas { IsHitTestVisible = false, Opacity = .72, ZIndex = int.MaxValue };
            try
            {
                operation = new GuideDuplication(document, guide, ReadSettings(), selection);
                foreach (var copy in operation.Preview)
                    if (CreateShapeControl(copy) is { } visual) preview.Children.Add(visual);
                DrawingCanvas.Children.Add(preview);
                status.Text = operation.Count > 0
                    ? $"Aperçu sur le canevas · {operation.Count} {(operation.Count == 1 ? "copie" : "copies")}"
                    : "Sélectionnez des objets modifiables du côté source pour obtenir un aperçu.";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                preview.Children.Clear();
                operation = null;
                status.Text = ex.Message;
            }
            apply.IsEnabled = operation?.Count > 0;
        }
        side.SelectionChanged += (_, _) => Refresh();
        orientation.SelectionChanged += (_, _) => Refresh();
        live.IsCheckedChanged += (_, _) => Refresh();
        apply.Click += (_, _) => dialog.Close(1);
        save.Click += (_, _) => dialog.Close(2);
        cancel.Click += (_, _) => dialog.Close(0);
        WindowUx.Prepare(dialog);
        var bounds = Screens.ScreenFromWindow(this)?.WorkingArea;
        var dialogWidth = (int)(dialog.Width * RenderScaling);
        dialog.Position = bounds is { } area
            ? new PixelPoint(Math.Max(area.X, Math.Min(area.Right, Position.X + (int)(ClientSize.Width * RenderScaling)) - dialogWidth),
                Math.Max(area.Y, Math.Min(area.Bottom - (int)(440 * RenderScaling), Position.Y + (int)(125 * RenderScaling))))
            : Position;
        int result;
        try
        {
            Refresh();
            result = await dialog.ShowDialog<int>(this);
        }
        finally
        {
            if (_guideDuplicationPreview != null) DrawingCanvas.Children.Remove(_guideDuplicationPreview);
            _guideDuplicationPreview = null;
        }
        if (!ReferenceEquals(document, _viewModel?.Document) || result == 0) return;
        if (result == 2) operation = new GuideDuplication(document, guide, ReadSettings(), []);
        operation?.Apply(SelectHistoryShapes);
        RefreshAfterHistory();
    }
}
