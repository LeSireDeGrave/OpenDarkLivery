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
        bool resumed = false, applied = false, draft = false;
        var view = CanvasViewport.ViewportState;
        string Caption(WorkspaceGuide guide)
        {
            if (document.Guides.Contains(guide)) return AxisLabel(guide);
            var angle = (guide.Line.AngleDegrees + 90 * view.QuarterTurns + 360) % 180;
            return $"{guide.DisplayName} · {angle:0.##}°";
        }
        var mode = SymmetryContentOrientation.Readable;
        var axes = new MenuItem();
        var link = new MenuItem { Header = "Liaison" };
        var options = new[] { ("Côté opposé – lecture conservée", SymmetryContentOrientation.Readable),
            ("Miroir intégral", SymmetryContentOrientation.Mirror), ("Orientation identique", SymmetryContentOrientation.SameOrientation) };
        string Label(SymmetryContentOrientation value) => options.First(pair => pair.Item2 == value).Item1;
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
                AxisNotice((g == null ? "Placement manuel" : Caption(g) + " · " + Label(chosen)) +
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
            if (!Eligible() || destination == null && (axis?.Symmetry == null || !draft && !document.Guides.Contains(axis))) return;
            try
            {
                if (draft && axis != null) axis.Symmetry = new(ContentOrientation:mode);
                var op = new GuideDuplication(document, destination == null ? axis : null,
                    new(ContentOrientation: mode, IsLive: linked), selection, true, destination);
                foreach (var copy in op.Preview) _ = copy.GetWorldBounds();
                op.Apply(SelectHistoryShapes, draft);
                RefreshAfterHistory();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
            { CreationHint(ex.Message); }
        }

        MenuItem Orientations()
        {
            var choices = new MenuItem { Header = "Orientation · " + Label(mode) };
            foreach (var (title, value) in options)
            {
                var item = AxisCommand(title, () =>
                {
                    mode = value;
                    choices.Header = "Orientation · " + Label(mode);
                    Preview(axis, mode);
                });
                item.StaysOpenOnClick = true;
                item.PointerEntered += (_, _) => Preview(axis, value);
                item.PointerExited += (_, _) => { if (choices.IsSubMenuOpen) Preview(axis, mode); };
                choices.Items.Add(item);
            }
            return choices;
        }

        // Let Avalonia finish closing the source menu before resuming the same
        // selection and orientation in the existing copy-choice menu.
        void Resume(WorkspaceGuide? chosen, Core.Point? destination = null, bool temporary = false)
        {
            if (resumed || !Eligible()) return;
            resumed = true;
            draft = temporary;
            axis = chosen;
            var confirm = new ContextMenu();
            confirm.Items.Add(new MenuItem { Header = destination != null ? "Placement manuel · ajustable après création" :
                Caption(axis!), IsEnabled = false });
            if (axis != null) confirm.Items.Add(Orientations());
            confirm.Items.Add(new Separator());
            confirm.Items.Add(AxisCommand("Créer une copie liée", () => Apply(true, destination)));
            confirm.Items.Add(AxisCommand("Créer une copie indépendante", () => Apply(false, destination)));
            confirm.Closed += (_, _) => ClearAxisPreview();
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!Eligible() || destination == null && (axis?.Symmetry == null || !draft && !document.Guides.Contains(axis))) return;
                Preview(destination != null ? null : axis, mode, destination);
                confirm.Open(CanvasViewport.InteractionSurface);
            });
        }

        void DrawAxis()
        {
            CancelAxisPick();
            CanvasViewport.InteractionSurface.Focus();
            Core.Point? first = null;
            AxisNotice("Cliquez sur le premier point de l’axe · Échap pour annuler");
            CanvasViewport.PickDestination = screen =>
            {
                if (!Eligible()) { CancelAxisPick(); return true; }
                var world = view.ScreenToWorld(screen);
                var point = new Core.Point(world.X,world.Y);
                if (first is not {} start)
                {
                    first = point;
                    ClearAxisPreview();
                    AxisNotice("Cliquez sur le second point de l’axe · Échap pour annuler");
                    return true;
                }
                if (start.DistanceTo(point) * view.EffectivePixelsPerMillimeter < 2) return true;
                var line = new ReflectionAxis(start,new(point.X-start.X,point.Y-start.Y));
                CancelAxisPick();
                try { Resume(AxisThrough(start,line.AngleDegrees,GuideAxes.NextName(document.Guides),new()),temporary:true); }
                catch (ArgumentOutOfRangeException) { CreationHint("Axe hors limites."); }
                return true;
            };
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
        MenuItem ActionItem(string title, string icon, Action run)
        {
            var item = AxisCommand(title, run);
            item.Icon = new OpenDarkIcon { Key = icon };
            return item;
        }
        void Custom() => _ = EditAxis(null, preview: g => Resume(g, temporary:true));
        if (axes.Items.Count == 0)
        {
            void Centre(bool vertical)
            {
                var page = document.PageBounds;
                var nativeVertical = vertical != view.SwapsAxes;
                var proposed = AxisThrough(new(page.CenterX,page.CenterY),nativeVertical ? 90 : 0,
                    GuideAxes.NextName(document.Guides),new());
                var item = ActionItem((vertical ? "Axe vertical" : "Axe horizontal") + " — centre du gabarit UV",
                    vertical ? "mirror-vertical" : "mirror-horizontal", () => Resume(proposed,temporary:true));
                item.PointerEntered += (_, _) => Preview(proposed,mode);
                item.PointerExited += (_, _) => { if (!resumed) ClearAxisPreview(); };
                menu.Items.Add(item);
            }
            Centre(true);
            Centre(false);
            menu.Items.Add(new Separator());
            menu.Items.Add(ActionItem("Définir un axe sur le dessin", "select", DrawAxis));
            menu.Items.Add(ActionItem("Créer un axe personnalisé…", "plus", Custom));
            menu.Items.Add(new Separator());
        }
        else
        {
            axes.Items.Add(AxisCommand("Sélectionner un axe sur le dessin", () => Pick(false)));
            axes.Items.Add(AxisCommand("Créer un axe…", Custom));
            axes.Header = "Axe de symétrie · " + (axis == null ? "Choisir…" : AxisLabel(axis));
            link.IsEnabled = axis != null;
            link.Items.Add(AxisCommand("Créer une copie liée", () => Apply(true)));
            link.Items.Add(AxisCommand("Créer une copie indépendante", () => Apply(false)));
            menu.Items.Add(axes);
            menu.Items.Add(Orientations());
            menu.Items.Add(link);
        }
        menu.Items.Add(ActionItem("Placer dans une autre zone UV…", "move", () => Pick(true)));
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
