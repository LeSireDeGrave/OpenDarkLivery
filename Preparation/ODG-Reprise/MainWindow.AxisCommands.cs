// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void InitializeAxes()
    {
        CanvasViewport.ObjectUnderGuide = p => IsFinalArtworkPreview || RasterActive || GetShapeAtPosition(p) is { } hit && !ShapeEditPolicy.IsGloballyLocked(_viewModel?.Document, hit);
        CanvasViewport.AxisCommands = AxisCommands;
        CanvasViewport.ActivateAxis = ActivateAxis;
        CanvasViewport.CancelDestination = CancelAxisPick;
        CanvasViewport.GuideMoved = (g, position) => _ = MoveAxis(g, g.Orientation, position, g.Angle);
        AxesMenu.Items.Add(new MenuItem { Header = "Créer un axe…" });
        AxesMenu.SubmenuOpened += (_, e) =>
        {
            if (e.Source != AxesMenu || _viewModel == null) return;
            AxesMenu.Items.Clear();
            AxesMenu.Items.Add(AxisCommand("Créer un axe…", () => _ = EditAxis(null)));
            foreach (var guide in _viewModel.Document.Guides.Where(g => g.Symmetry != null || !g.IsVisible))
            {
                var menu = new MenuItem { Header = AxisLabel(guide) + (guide.IsVisible ? "" : " · masqué") };
                foreach (var item in AxisCommands(guide)) menu.Items.Add(item);
                AxesMenu.Items.Add(menu);
            }
        };
    }

    private static string AxisLabel(WorkspaceGuide g) =>
        $"{g.DisplayName} · {g.Line.AngleDegrees:0.##}° · {g.PositionMm:0.###} mm";

    private static MenuItem AxisCommand(string label, Action run, bool enabled = true)
    {
        var item = new MenuItem { Header = label, IsEnabled = enabled };
        item.Click += (_, _) => run();
        return item;
    }

    private void ActivateAxis(WorkspaceGuide guide)
    {
        if (_viewModel?.Document is not { } doc || !doc.Guides.Contains(guide) || guide.Symmetry == null || guide.IsActive) return;
        var old = doc.Guides.FirstOrDefault(g => g.IsActive);
        doc.History.Push(new UndoableAction("Activer un axe", () => GuideAxes.Activate(doc.Guides, old),
            () => GuideAxes.Activate(doc.Guides, guide)));
    }

    private IEnumerable<MenuItem> AxisCommands(WorkspaceGuide g)
    {
        if (_viewModel?.Document is not { } doc || IsFinalArtworkPreview) yield break;
        var guides = doc.Guides;
        var locked = g.IsLocked;
        var visible = g.IsVisible;
        void Record(string label, Action before, Action after)
        {
            if (doc == _viewModel?.Document && guides.Contains(g))
                doc.History.Push(new UndoableAction(label, before, after));
        }
        if (g.Symmetry is { } settings)
        {
            yield return AxisCommand("Activer cet axe", () => ActivateAxis(g), !g.IsActive);
            yield return AxisCommand("Duplication symétrique…", () => _ = ShowGuideDuplication(g), !locked);
            if (g.Orientation != GuideOrientation.Inclined)
                yield return AxisCommand(settings.IsLive ? "Désactiver la peinture symétrique" : "Activer la peinture symétrique",
                    () => Record("Peinture symétrique", () => g.Symmetry = settings,
                        () => g.Symmetry = settings with { IsLive = !settings.IsLive }), !locked);
            yield return AxisCommand("Revenir au mode alignement", () => _ = RemoveAxes(doc, [g], true), !locked);
        }
        else
        {
            var name = g.Name;
            yield return AxisCommand("Utiliser comme axe de symétrie", () =>
            {
                var next = name ?? GuideAxes.NextName(guides);
                Record("Axe de symétrie", () => { g.Symmetry = null; g.Name = name; },
                    () => { g.Name = next; g.Symmetry = new(); });
            }, !locked);
        }
        yield return AxisCommand("Renommer…", () => _ = CanvasViewport.RenameGuide(g), !locked);
        yield return AxisCommand("Position et orientation…", () => _ = EditAxis(g), !locked);
        if (g.Symmetry != null)
            yield return AxisCommand("Dupliquer l’axe…", () => _ = EditAxis(g, true));
        yield return AxisCommand(locked ? "Déverrouiller" : "Verrouiller", () =>
            Record("Verrouillage du guide", () => g.IsLocked = locked, () => g.IsLocked = !locked));
        yield return AxisCommand(visible ? "Masquer" : "Afficher", () =>
            Record("Visibilité du guide", () => g.IsVisible = visible, () => g.IsVisible = !visible));
        yield return AxisCommand("Supprimer", () => _ = RemoveAxes(doc, [g], false), !locked);
    }

    private static WorkspaceGuide AxisThrough(Core.Point point, double angle, string name, GuideSymmetry settings)
    {
        var degrees = (angle % 180 + 180) % 180;
        var direction = degrees == 0 ? GuideOrientation.Horizontal : degrees == 90 ? GuideOrientation.Vertical : GuideOrientation.Inclined;
        var position = direction == GuideOrientation.Vertical ? point.X :
            WorkspaceGuide.Geometry(direction, 0, degrees).SignedDistance(point);
        var axis = new WorkspaceGuide(direction, position) { Name = name, Symmetry = settings };
        axis.SetGeometry(direction, position, degrees);
        return axis;
    }

    private async Task EditAxis(WorkspaceGuide? guide, bool duplicate = false, Action<WorkspaceGuide>? preview = null)
    {
        if (_viewModel?.Document is not { } doc || IsFinalArtworkPreview) return;
        var page = doc.PageBounds;
        var point = guide?.Line.Project(new(page.CenterX, page.CenterY)) ?? new Core.Point(page.CenterX, page.CenterY);
        var view = CanvasViewport.ViewportState;
        var visual = preview != null && view.UsePageDisplayOrigin;
        var display = visual ? view.DisplayCoordinates(new(point.X,point.Y)) : new Avalonia.Point(point.X,point.Y);
        NumericUpDown Number(double value, double limit) => new()
        {
            Minimum = -(decimal)limit, Maximum = (decimal)limit, Value = (decimal)value,
            FormatString = "0.###", Increment = 1, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var x = Number(display.X, GeometryConstants.MaxCoordinate);
        var y = Number(display.Y, GeometryConstants.MaxCoordinate);
        var angle = Number(guide?.Line.AngleDegrees ?? 90, 360);
        var apply = new Button { Content = preview != null ? "Aperçu" : guide == null || duplicate ? "Créer" : "Appliquer", IsDefault = true };
        var cancel = new Button { Content = "Annuler", IsCancel = true };
        var dialog = new Window
        {
            Title = guide == null ? "Créer un axe de symétrie" : guide.DisplayName, Width = 340,
            CanResize = false, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 6, Children =
            {
                new TextBlock { Text = "Point de passage X (mm)" }, x, new TextBlock { Text = "Y (mm)" }, y,
                new TextBlock { Text = "Angle (°) · 0 horizontal, 90 vertical" }, angle,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { apply, cancel } }
            }}
        };
        apply.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        WindowUx.Prepare(dialog);
        if (!await dialog.ShowDialog<bool>(this) || doc != _viewModel?.Document ||
            x.Value == null || y.Value == null || angle.Value == null) return;
        var native = new Avalonia.Point((double)x.Value,(double)y.Value);
        var degrees = (double)angle.Value;
        if (visual)
        {
            native = view.ScreenToWorld(view.DisplayOrigin + new Vector(native.X,native.Y) * view.EffectivePixelsPerMillimeter);
            degrees -= 90 * view.QuarterTurns;
        }
        WorkspaceGuide axis;
        try { axis = AxisThrough(new(native.X,native.Y), degrees, GuideAxes.NextName(doc.Guides), guide?.Symmetry ?? new()); }
        catch (ArgumentOutOfRangeException) { CreationHint("Axe hors limites."); return; }
        if (guide != null && !duplicate) { await MoveAxis(guide, axis.Orientation, axis.PositionMm, axis.Angle); return; }
        if (preview != null) { preview(axis); return; }
        doc.History.Push(new UndoableAction("Créer un axe", () => doc.Guides.Remove(axis), () => doc.Guides.Add(axis)));
        CanvasViewport.AreGuidesVisible = ShowGuidesMenuItem.IsChecked = true;
    }

    private async Task<AxisChange?> AxisDecision(IDocument doc, WorkspaceGuide[] axes, bool remove)
    {
        var count = GuideAxes.References(doc, axes).Length;
        if (count == 0) return remove ? AxisChange.Freeze : AxisChange.Update;
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        var dialog = new Window { Title = $"Copies liées à cet axe · {count}", Content = panel,
            Width = 430, CanResize = false, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        void Option(string title, AxisChange? result)
        {
            var button = new Button { Content = title, IsCancel = result == null, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => dialog.Close(result);
            panel.Children.Add(button);
        }
        if (remove)
        {
            Option("Conserver une référence géométrique figée", AxisChange.Freeze);
            Option("Dissocier les copies puis retirer l’axe", AxisChange.Unlink);
        }
        else
        {
            Option("Modifier l’axe et actualiser les symétries liées", AxisChange.Update);
            Option("Conserver les placements existants", AxisChange.Keep);
        }
        Option("Annuler", null);
        WindowUx.Prepare(dialog);
        return await dialog.ShowDialog<AxisChange?>(this);
    }

    private async Task MoveAxis(WorkspaceGuide g, GuideOrientation direction, double position, double angle)
    {
        if (_viewModel?.Document is not { } doc || g.IsLocked || !doc.Guides.Contains(g)) return;
        var old = (g.Orientation, g.PositionMm, g.Angle);
        if (old.Orientation == direction && old.PositionMm == position && (direction != GuideOrientation.Inclined || old.Angle == angle)) return;
        if (await AxisDecision(doc, [g], false) is not { } policy || _viewModel?.Document != doc) return;
        try
        {
            GuideAxes.Change(doc, [g], policy, () => g.SetGeometry(old.Orientation, old.PositionMm, old.Angle),
                () => g.SetGeometry(direction, position, angle), "Modifier le guide");
            RefreshAfterHistory();
        }
        catch (InvalidOperationException ex) { CreationHint(ex.Message); }
    }

    private async Task RemoveAxes(IDocument doc, WorkspaceGuide[] guides, bool alignment)
    {
        if (guides.Length == 0 || await AxisDecision(doc, guides, true) is not { } policy || _viewModel?.Document != doc) return;
        var before = guides.Select(g => (Guide: g, Index: doc.Guides.IndexOf(g), g.Symmetry, g.IsActive)).OrderBy(t => t.Index).ToArray();
        void Restore()
        {
            foreach (var t in before)
            {
                if (!alignment) doc.Guides.Insert(t.Index, t.Guide);
                t.Guide.Symmetry = t.Symmetry;
                t.Guide.IsActive = t.IsActive;
            }
        }
        void Remove()
        {
            foreach (var g in guides)
            {
                g.IsActive = false;
                if (alignment) g.Symmetry = null;
                else doc.Guides.Remove(g);
            }
        }
        try
        {
            GuideAxes.Change(doc, guides, policy, Restore, Remove, alignment ? "Guide d’alignement" : "Supprimer les guides");
            RefreshAfterHistory();
        }
        catch (InvalidOperationException ex) { CreationHint(ex.Message); }
    }
}
