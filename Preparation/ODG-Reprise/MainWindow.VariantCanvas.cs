// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Button? _teamContext;
    private const string PilotEdit = "Transformation pilote";
    private static LiveryVariant? ActivePilot(Document d) =>
        d.Livery?.Variants.FirstOrDefault(v => v.Owns(d.ActiveLayerId));

    private void UpdateTeamContext()
    {
        if (_teamContext == null || _viewModel?.Document is not Document d) return;
        var pilot = ActivePilot(d);
        _teamContext.Content = pilot == null ? "Variantes d’équipe" : $"Pilote · {pilot.Number} {pilot.Name}";
        _teamContext.Classes.Set("accent", pilot != null);
    }

    private void PilotHistory(bool redo)
    {
        if (_viewModel?.Document is not Document d || _artworkView != ArtworkView.Variant) return;
        var history = d.History;
        if ((redo ? history.RedoName : history.UndoName) != PilotEdit) return;
        if (redo) history.Redo(); else history.Undo();
        RefreshAfterHistory();
        ShowPilotCanvas();
    }

    private static IShape? PilotHit(Document d, LiveryVariant pilot, Point at, double tolerance, out ShapeBounds bounds)
    {
        bounds=default;
        var p = d.Livery!;
        var projection = new VariantProjection(pilot.Changes ?? [],pilot.Composition);
        using var scope = new DocumentHierarchyReadScope();
        foreach (var layer in d.Layers.Reverse())
        {
            if (p.IsRasterLayer(layer.Id) || !ArtworkLayerRoles.IncludesPaintLayer(d,p,layer,pilot)) continue;
            foreach (var root in layer.Shapes.Reverse())
            {
                if (ArtworkLayerRoles.ForShape(d,layer,root) != ArtworkLayerRole.Decoration) continue;
                ShapeBounds? textBounds=null;
                bool Hit(IShape node)
                {
                    if (!projection.Visible(node)) return false;
                    if (node is IGroupShape group and not DynamicArrayShape) return group.Children.Any(Hit);
                    var transform=projection.Transform(node);
                    if(node is ITextShape)
                    {
                        var copy=(ITextShape)node.Clone();
                        projection.Style(node,copy);
                        copy.DocumentTransform=transform*AffineGeometry.EffectiveTransform(node);
                        var text=ResolveVariantText(copy,pilot);
                        MeasureTextRenderBounds(text);
                        if(!ShapeHitTester.HitTest(text,at,tolerance))return false;
                        if(node==root)textBounds=text.GetWorldBounds();
                        return true;
                    }
                    var inverse=transform.Inverse();
                    return ShapeHitTester.HitTest(node,inverse.Apply(at),tolerance*inverse.MaxScale);
                }
                if (!Hit(root)) continue;
                bounds=textBounds??AffineGeometry.TransformBounds(root.GetWorldBounds(),projection.Transform(root));
                return root;
            }
        }
        return null;
    }

    private static void TransformPilotObject(Document d, LiveryVariant pilot, IShape shape, VariantChange delta)
    {
        var p = d.Livery!;
        var index = Array.IndexOf(p.Variants, pilot);
        var layer = DocumentHierarchyLocator.Find(d, shape)?.Layer;
        if (index < 0 || !ReferenceEquals(ActivePilot(d),pilot) || layer == null || delta.Shape != shape.Id ||
            p.IsRasterLayer(layer.Id) || !ArtworkLayerRoles.IncludesPaintLayer(d,p,layer,pilot) ||
            ArtworkLayerRoles.ForShape(d,layer,shape) != ArtworkLayerRole.Decoration || !delta.Valid)
            throw new InvalidOperationException("Objet indisponible pour ce pilote.");
        var operation = ShapeEditingLocks.None;
        if (delta.X != null || delta.Y != null) operation |= ShapeEditingLocks.Position;
        if (delta.Width != null || delta.Height != null) operation |= ShapeEditingLocks.Dimensions;
        if (delta.Angle != null) operation |= ShapeEditingLocks.Rotation;
        if (!ShapeEditPolicy.CanEdit(d,shape,operation)) throw new InvalidOperationException("Objet ou propriété verrouillé.");
        if (pilot.Owns(layer.Id))
        {
            var before = shape.DocumentTransform;
            var parent = AffineGeometry.ParentTransform(shape);
            var after = parent.Inverse() * delta.Matrix(shape) * parent * before;
            after.Validate();
            d.History.Push(new LiveryEdit(PilotEdit, () => shape.DocumentTransform = after, () => shape.DocumentTransform = before));
        }
        else
        {
            var old = pilot.Changes?.FirstOrDefault(c => c.Shape == shape.Id) ?? new VariantChange(shape.Id);
            var updated = old with
            {
                X = delta.X == null ? old.X : (old.X ?? 0) + delta.X,
                Y = delta.Y == null ? old.Y : (old.Y ?? 0) + delta.Y,
                Width = delta.Width == null ? old.Width : (old.Width ?? 100)*delta.Width/100,
                Height = delta.Height == null ? old.Height : (old.Height ?? 100)*delta.Height/100,
                Angle = delta.Angle == null ? old.Angle : (old.Angle ?? 0) + delta.Angle
            };
            updated.Matrix(shape);
            var entries = p.Variants.ToArray();
            entries[index] = pilot.Set(updated);
            UpdateLiveryMetadata(d, p with { Variants = entries }, PilotEdit);
        }
    }

    private void ShowPilotCanvas()
    {
        if (_viewModel?.Document is not Document { Livery: { } p } d || ActivePilot(d) is not { } pilot)
        {
            SetArtworkView(ArtworkView.Creation);
            return;
        }
        _finalExportRefresh?.Stop();
        ClearFinalExport();
        UpdateTeamContext();
        var host = _finalExportHost!;
        host.IsVisible = true;
        var page = d.PageBounds;
        var grid = new Grid { RowDefinitions = new("Auto,*"), Margin = new Thickness(8) };
        host.Child = grid;
        var mode = new ComboBox { Name = "PilotTool", ItemsSource = new[] { "Déplacer", "Dimensions", "Rotation" }, SelectedIndex = _pilotTool };
        mode.SelectionChanged += (_,_) => _pilotTool = mode.SelectedIndex;
        var undo = LiveryButton("Annuler", () => PilotHistory(false));
        var redo = LiveryButton("Rétablir", () => PilotHistory(true));
        undo.IsEnabled = d.History.UndoName == PilotEdit;
        redo.IsEnabled = d.History.RedoName == PilotEdit;
        var info = LiveryLabel($"{pilot.Number} · {pilot.Driver} · {pilot.Name}");
        grid.Children.Add(LiveryRow(info, mode, undo, redo));
        CreationHint("Édition locale · Glissez un objet. Les changements restent propres au pilote.");
        var surface = new Canvas { Width = page.Width, Height = page.Height, Background = Brushes.Transparent,
            Name = "PilotCanvas", ClipToBounds = true };
        var frame = new Viewbox { Child = surface, Stretch = Stretch.Uniform };
        Grid.SetRow(frame, 1);
        grid.Children.Add(frame);
        try
        {
            // Preview sampling follows the viewport. Export still uses the native profile dimensions.
            var density = Math.Min(Math.Max(1,Bounds.Width)*RenderScaling/page.Width,
                Math.Max(1,Bounds.Height)*RenderScaling/page.Height);
            int w = Math.Max(1,(int)Math.Ceiling(page.Width*density)), h = Math.Max(1,(int)Math.Ceiling(page.Height*density));
            var overlay = LiveryTextures.TechnicalImage(d,p.ProtectedLayer,p.ProtectedHash);
            var rgba = CaptureLiveryPaint(d,p,overlay,w,h,pilot,applyUvPadding:false);
            using var png = new MemoryStream(LiveryTextures.EncodePng(w,h,rgba),false);
            _finalExportBitmap = new Bitmap(png);
            surface.Children.Add(new Image { Width = page.Width, Height = page.Height,
                Source = _finalExportBitmap, Stretch = Stretch.Fill, IsHitTestVisible = false });
        }
        catch (Exception ex) { CreationHint(ex.Message); return; }

        var outline = new Border { BorderBrush = ResolveBrush("AccentBrush", Brushes.DodgerBlue), BorderThickness = new Thickness(2/densityForLine()),
            IsVisible = false, IsHitTestVisible = false };
        double densityForLine() => Math.Max(.01, Math.Max(1,Bounds.Height)/page.Height);
        surface.Children.Add(outline);
        IShape? target = null;
        Point start = default;
        ShapeBounds bounds = default;
        Point At(PointerEventArgs e)
        {
            var pos = e.GetPosition(surface);
            return new Point(page.MinX+pos.X,page.MinY+pos.Y);
        }
        VariantChange Draft(Point pt)
        {
            double dx = pt.X-start.X, dy = pt.Y-start.Y;
            if (mode.SelectedIndex == 1) return new(target!.Id, Width:100*Math.Exp(dx/Math.Max(1,bounds.Width)),
                Height:100*Math.Exp(dy/Math.Max(1,bounds.Height)));
            if (mode.SelectedIndex == 2) return new(target!.Id, Angle:180/Math.PI*
                (Math.Atan2(pt.Y-bounds.CenterY,pt.X-bounds.CenterX)-Math.Atan2(start.Y-bounds.CenterY,start.X-bounds.CenterX)));
            return new(target!.Id,X:dx,Y:dy);
        }
        surface.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) return;
            start = At(e);
            var scale=Math.Min(frame.Bounds.Width/page.Width,frame.Bounds.Height/page.Height);
            if(scale<=0)return;
            target = PilotHit(d,pilot,start,EditingInteractionMetrics.ScreenHitTolerancePx/scale,out bounds);
            if (target == null) return;
            var operation=mode.SelectedIndex switch{1=>ShapeEditingLocks.Dimensions,2=>ShapeEditingLocks.Rotation,_=>ShapeEditingLocks.Position};
            if(!ShapeEditPolicy.CanEdit(d,target,operation)){target=null;return;}
            Canvas.SetLeft(outline,bounds.MinX-page.MinX);
            Canvas.SetTop(outline,bounds.MinY-page.MinY);
            outline.Width = bounds.Width;
            outline.Height = bounds.Height;
            outline.RenderTransform = null;
            outline.IsVisible = true;
            info.Text = pilot.Name+" · "+target.Name;
            e.Pointer.Capture(surface);
            e.Handled = true;
        };
        surface.PointerMoved += (_,e) =>
        {
            if (target == null) return;
            var c = Draft(At(e));
            outline.RenderTransform = c.Angle.HasValue ? new RotateTransform(c.Angle.Value) :
                c.Width.HasValue ? new ScaleTransform(c.Width.Value/100,c.Height!.Value/100) :
                new TranslateTransform(c.X ?? 0,c.Y ?? 0);
        };
        surface.PointerCaptureLost += (_,_) => { target = null; outline.IsVisible = false; };
        surface.PointerReleased += (_,e) =>
        {
            if (target == null) return;
            var shape = target;
            var at = At(e);
            var change = Draft(at);
            e.Pointer.Capture(null);
            e.Handled = true;
            if (at.Equals(start) || !ReferenceEquals(d.Livery,p)) return;
            try
            {
                TransformPilotObject(d,pilot,shape,change);
                RefreshAfterHistory();
                ShowPilotCanvas();
            }
            catch (Exception error) { CreationHint(error.Message); }
        };
    }

    private int _pilotTool;
}
