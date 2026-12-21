// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Canvas? _axisGhost;
    private Border? _axisNotice;

    private void ClearAxisPreview()
    {
        if (_axisGhost != null) DrawingCanvas.Children.Remove(_axisGhost);
        if (_axisNotice != null) CanvasViewport.InteractionSurface.Children.Remove(_axisNotice);
        _axisGhost = null;
        _axisNotice = null;
    }

    private void AxisNotice(string text)
    {
        _axisNotice = new Border
        {
            IsHitTestVisible = false, ZIndex = int.MaxValue, Padding = new Thickness(9, 5), Margin = new Thickness(10),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Background = Brush.Parse("#ED202124"), Child = new TextBlock { Text = text, Foreground = Brushes.White,
                MaxWidth = 440, TextWrapping = TextWrapping.Wrap }
        };
        CanvasViewport.InteractionSurface.Children.Add(_axisNotice);
    }

    private void CancelAxisPick()
    {
        CanvasViewport.PickDestination = null;
        ClearAxisPreview();
    }

    private MenuItem SymmetricCopyMenu(IShape[] selection, ContextMenu host)
    {
        var document = _viewModel?.Document;
        bool Eligible() => document != null && document == _viewModel?.Document && !IsFinalArtworkPreview &&
            selection.Length != 0 &&
            selection.All(s => s is not LinkedCloneShape && LinkedCloneService.CanCreate(document, s) &&
                (document is not Document { Livery: { } project } doc ||
                 DocumentHierarchyLocator.Find(doc, s) is { Layer: var layer } &&
                 ArtworkLayerRoles.IsCreationLayer(doc, layer) && !project.IsRasterLayer(layer.Id)));
        var menu = new MenuItem { Header = "Dupliquer symétriquement", Icon = new OpenDarkIcon { Key = "mirror-horizontal" } };
        if (document == null || !Eligible())
        {
            menu.Items.Add(new MenuItem { Header = "Choisissez une source visible, sans clone ni répétition imbriqués.", IsEnabled = false });
            return menu;
        }
        var axis = GuideAxes.Current(document.Guides);
        bool resumed = false, applied = false;
        var mode = SymmetryContentOrientation.Readable;
        var axes = new MenuItem();
        var orientation = new MenuItem();
        var link = new MenuItem { Header = "Liaison" };
        var options = new[] { ("Côté opposé – lecture conservée", SymmetryContentOrientation.Readable),
            ("Miroir intégral", SymmetryContentOrientation.Mirror), ("Orientation identique", SymmetryContentOrientation.SameOrientation) };
        string Label(SymmetryContentOrientation value) => options.First(pair => pair.Item2 == value).Item1;
        void Refresh()
        {
            axes.Header = "Axe de symétrie · " + (axis == null ? "Choisir…" : AxisLabel(axis));
            orientation.Header = "Orientation · " + Label(mode);
            link.IsEnabled = axis != null;
        }
        void Preview(WorkspaceGuide? g, SymmetryContentOrientation chosen, Core.Point? destination = null)
        {
            ClearAxisPreview();
            if (document != _viewModel?.Document || (g == null && destination == null)) return;
            try
            {
                var op = new GuideDuplication(document, g, new(ContentOrientation: chosen), selection, true, destination);
                _axisGhost = new Canvas { IsHitTestVisible = false, Opacity = .56, ZIndex = int.MaxValue };
                var outside = false;
                var page = document.PageBounds;
                foreach (var shape in op.Preview)
                {
                    if (CreateShapeControl(shape) is { } visual) _axisGhost.Children.Add(visual);
                    var b = shape.GetWorldBounds();
                    outside |= b.MinX < page.MinX || b.MinY < page.MinY || b.MaxX > page.MaxX || b.MaxY > page.MaxY;
                }
                DrawingCanvas.Children.Add(_axisGhost);
                AxisNotice((g == null ? "Placement manuel" : AxisLabel(g) + " · " + Label(chosen)) +
                    (outside ? " · Attention, hors du gabarit" : ""));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
            { ClearAxisPreview(); AxisNotice(ex.Message); }
        }
        void Apply(bool linked, Core.Point? destination = null)
        {
            if (applied) return;
            applied = true;
            ClearAxisPreview();
            EndInlineTextEditing();
            if (!Eligible() || destination == null && (axis == null || !document.Guides.Contains(axis))) return;
            try
            {
                var op = new GuideDuplication(document, destination == null ? axis : null,
                    new(ContentOrientation: mode, IsLive: linked), selection, true, destination);
                foreach (var copy in op.Preview) _ = copy.GetWorldBounds();
                op.Apply(SelectHistoryShapes);
                RefreshAfterHistory();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
            { CreationHint(ex.Message); }
        }

        // Let Avalonia finish closing the source menu before resuming the same
        // selection and orientation in the existing copy-choice menu.
        void Resume(WorkspaceGuide? chosen, Core.Point? destination = null)
        {
            if (resumed || !Eligible()) return;
            resumed = true;
            axis = chosen;
            var confirm = new ContextMenu();
            confirm.Items.Add(new MenuItem { Header = destination != null ? "Placement manuel · ajustable après création" :
                AxisLabel(axis!) + " · " + Label(mode), IsEnabled = false });
            confirm.Items.Add(AxisCommand("Créer une copie liée", () => Apply(true, destination)));
            confirm.Items.Add(AxisCommand("Créer une copie indépendante", () => Apply(false, destination)));
            confirm.Closed += (_, _) => ClearAxisPreview();
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!Eligible() || destination == null && (axis?.Symmetry == null || !document.Guides.Contains(axis))) return;
                Preview(destination != null ? null : axis, mode, destination);
                confirm.Open(CanvasViewport.InteractionSurface);
            });
        }

        void Pick(bool manual)
        {
            CancelAxisPick();
            CanvasViewport.InteractionSurface.Focus();
            AxisNotice(manual ? "Cliquez au centre de la zone de destination · Échap pour annuler" :
                "Cliquez sur un axe visible · Échap pour annuler");
            CanvasViewport.PickDestination = screen =>
            {
                if (!Eligible()) { CancelAxisPick(); return true; }
                var world = CanvasViewport.ViewportState.ScreenToWorld(screen);
                Core.Point? destination = manual ? new Core.Point(world.X, world.Y) : null;
                if (!manual)
                {
                    var picked = WorkspaceGuideHitTester.HitTest(document.Guides.Where(g => g.Symmetry != null),
                        screen, CanvasViewport.ViewportState, CanvasViewport.AreGuidesVisible);
                    if (picked == null) return true;
                    axis = picked;
                }
                CancelAxisPick();
                Resume(manual ? null : axis, destination);
                return true;
            };
        }
        foreach (var g in document.Guides.Where(g => g.Symmetry != null))
        {
            var item = AxisCommand(AxisLabel(g) + (g.IsVisible ? "" : " · masqué"), () => Resume(g));
            item.PointerEntered += (_, _) => Preview(g, mode);
            item.PointerExited += (_, _) => { if (menu.IsSubMenuOpen) Preview(axis, mode); };
            axes.Items.Add(item);
        }
        if (axes.Items.Count != 0) axes.Items.Add(AxisCommand("Sélectionner un axe sur le dessin", () => Pick(false)));
        axes.Items.Add(AxisCommand("Créer un axe…", () => _ = EditAxis(null, created: g => Resume(g))));
        foreach (var (title, value) in options)
        {
            var item = AxisCommand(title, () => { mode = value; Refresh(); Preview(axis, mode); });
            item.StaysOpenOnClick = true;
            item.PointerEntered += (_, _) => Preview(axis, value);
            item.PointerExited += (_, _) => { if (menu.IsSubMenuOpen) Preview(axis, mode); };
            orientation.Items.Add(item);
        }
        link.Items.Add(AxisCommand("Créer une copie liée", () => Apply(true)));
        link.Items.Add(AxisCommand("Créer une copie indépendante", () => Apply(false)));
        menu.Items.Add(axes);
        menu.Items.Add(orientation);
        menu.Items.Add(link);
        menu.Items.Add(AxisCommand("Placer dans une autre zone UV…", () => Pick(true)));
        Refresh();
        menu.PropertyChanged += (_, e) =>
        {
            if (e.Property != MenuItem.IsSubMenuOpenProperty) return;
            if (menu.IsSubMenuOpen) Preview(axis, mode);
            else if (CanvasViewport.PickDestination == null) ClearAxisPreview();
        };
        void Escape(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || !menu.IsSubMenuOpen) return;
            e.Handled = true;
            host.Close();
            ClearAxisPreview();
        }
        host.AddHandler(InputElement.KeyDownEvent, Escape, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        void Closed(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            host.RemoveHandler(InputElement.KeyDownEvent, Escape);
            host.Closed -= Closed;
            if (CanvasViewport.PickDestination == null) ClearAxisPreview();
        }
        host.Closed += Closed;
        return menu;
    }
}
