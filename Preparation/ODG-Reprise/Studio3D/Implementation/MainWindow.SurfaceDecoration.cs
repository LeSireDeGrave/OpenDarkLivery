// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _surfaceDecorationEnabled;

    private Action ConnectSurfaceDecoration(Document document, LiveryProject project, LiveryObjMesh mesh,
        LiveryPreviewControl view, Panel actions, TextBlock message)
    {
        if (project.Model is not { UvConfirmed: true } || !mesh.HasActiveUvs) return () => { };
        var placing = new CheckBox { Content = "Placer au clic sur la carrosserie" };
        var orient = new CheckBox { Content = "Orienter selon l’horizontale de la vue" };
        var paired = new CheckBox { Content = "Dupliquer sur la zone opposée confirmée", IsEnabled = project.Symmetries is { Length: > 0 } };
        var angle = new NumericUpDown { Minimum = -180, Maximum = 180, Increment = 5, Value = 0, MinWidth = 100 };
        var scale = new NumericUpDown { Minimum = .01m, Maximum = decimal.MaxValue, Increment = 5, Value = 100, MinWidth = 100 };
        var number = new TextBox { PlaceholderText = "Numéro", Width = 100 };
        var help = LiveryLabel("Sélectionnez un logo, une image ou un objet dans les UV. Pour créer un numéro, saisissez-le ci-dessous.");
        var controls = new StackPanel
        {
            Spacing = 6, Children = { placing, help, orient, paired, LiveryRow(LiveryLabel("Angle °"), angle),
                LiveryRow(LiveryLabel("Échelle %"), scale), number }
        };
        var menu = ShowroomMenu("Décoration 3D", controls);
        controls.Children.Add(LiveryButton("Projeter une bande entre surfaces…", () =>
        {
            menu.Flyout?.Hide();
            OnLiveryContinuity(null, new RoutedEventArgs());
        }));
        actions.Children.Add(menu);
        placing.IsCheckedChanged += (_, _) =>
        {
            _surfaceDecorationEnabled = placing.IsChecked == true;
            if (_surfaceDecorationEnabled)
            {
                _cancelSurfaceStroke?.Invoke();
                view.WarmSurfacePicking();
                menu.Flyout?.Hide();
                message.Text = "Décoration · cliquez sur une surface de l’atlas actif. Bouton du milieu pour tourner.";
            }
            UpdateShellContext();
        };

        void Place(object? sender, PointerPressedEventArgs args)
        {
            var pointer = args.GetCurrentPoint(view);
            if (!_surfaceDecorationEnabled || !view.CanPaintSurface || !pointer.Properties.IsLeftButtonPressed || pointer.Properties.IsRightButtonPressed
                || _workshopDisplay != WorkshopDisplay.Composition || _odlIoBusy || WorkshopOperation.IsVisible
                || document.Livery is not { } current || current.Model != project.Model) return;
            args.Handled = true;
            try
            {
                var at = Screen(pointer.Position);
                if (view.SurfaceRayFrame() is not { } ray || ray.Hit(at) is not { Uv: { } uv, Island: >= 0 } hit)
                    throw new InvalidOperationException("Visez une surface visible dont l’atlas est actif.");
                var dimensions = RasterSize(current);
                var coverage = GetUvCoverage(document, current, dimensions);
                if (coverage?.Resolve($"mesh:{hit.Island}") is not { } island)
                    throw new InvalidOperationException("L’îlot visé n’est pas vérifié.");
                var mask = ProtectRasterScope(document, current, dimensions, island.Mask().Coverage);
                var page = document.PageBounds;
                var target = World(uv);
                var shapes = _selectionService.GetSelectedShapes().ToArray();
                var content = number.Text?.Trim();
                ILayer? newLayer = null;
                var additions = new List<(ILayer Layer, IShape Shape)>();
                var creatingNumber = !string.IsNullOrEmpty(content);
                if (creatingNumber)
                {
                    var text = new TextShape(target, content!, fontSize: Math.Max(1, page.Width * .025), isBold: true, name: "Numéro");
                    text.VisualStyle.FillEnabled = true;
                    text.VisualStyle.FillColor = _rasterInk;
                    text.VisualStyle.Stroke.IsEnabled = false;
                    var layer = document.Layers.LastOrDefault(l => l.IsVisible && !l.IsLocked && !current.IsRasterLayer(l.Id)
                        && !current.IsTechnical(l.Id)) ?? (newLayer = new Layer("Décorations 3D", "#DD805C"));
                    additions.Add((layer, text));
                    shapes = [text];
                }
                else if (shapes.Length == 0 || !CanEditSelection(ShapeEditingLocks.Position
                    | (angle.Value != 0 || orient.IsChecked == true ? ShapeEditingLocks.Rotation : ShapeEditingLocks.None)
                    | (scale.Value != 100 ? ShapeEditingLocks.Dimensions : ShapeEditingLocks.None)))
                    throw new InvalidOperationException("Sélectionnez une décoration dont les transformations sont autorisées.");

                var bounds = Enclose(shapes.Select(shape => shape.GetWorldBounds()));
                var center = new Core.Point(bounds.CenterX, bounds.CenterY);
                var degrees = (double)(angle.Value ?? 0);
                if (orient.IsChecked == true)
                {
                    if (ray.Hit(new SKPoint(at.X + 2, at.Y)) is not { Uv: { } side } next || next.Island != hit.Island)
                        throw new InvalidOperationException("Éloignez le point d’ancrage du bord pour orienter le motif.");
                    degrees += Math.Atan2((side.Y - uv.Y) * page.Height, (side.X - uv.X) * page.Width) * 180 / Math.PI;
                }
                var factor = (double)(scale.Value ?? 100) / 100;
                var delta = DocumentAffine.Translation(target.X - center.X, target.Y - center.Y)
                    * DocumentAffine.Around(center, DocumentAffine.Rotation(degrees) * DocumentAffine.Scale(factor, factor));
                var placed = Transformed(bounds, delta);
                CheckFootprint(placed, mask);
                if (paired.IsChecked == true)
                {
                    var texel = Texel(uv, dimensions);
                    if (Mirror(current, dimensions, texel.X, texel.Y) is not { } other)
                        throw new InvalidOperationException("Aucune correspondance symétrique unique pour ce point.");
                    var (candidates, overlap) = coverage.CandidatesAt(other.X, other.Y, current);
                    if (overlap || candidates is not [var counterpart])
                        throw new InvalidOperationException("L’îlot opposé est absent ou ambigu.");
                    var mirrored = World(new((other.X + .5f) / dimensions.Width, (other.Y + .5f) / dimensions.Height));
                    var copyDelta = DocumentAffine.Translation(mirrored.X - target.X, mirrored.Y - target.Y) * delta;
                    CheckFootprint(Transformed(bounds, copyDelta), ProtectRasterScope(document, current, dimensions, counterpart.Mask().Coverage));
                    foreach (var shape in shapes)
                    {
                        var layer = creatingNumber ? additions[0].Layer : DocumentHierarchyLocator.Find(document, shape)!.Layer;
                        var copy = shape.Clone();
                        copy.DocumentTransform = copyDelta * AffineGeometry.EffectiveTransform(shape);
                        additions.Add((layer, copy));
                    }
                }
                var states = ShapeStateCapture.CaptureMany(shapes);
                foreach (var shape in shapes)
                    (delta * AffineGeometry.EffectiveTransform(shape)).Validate();
                document.History.Push(new LiveryEdit(creatingNumber ? "Numéro sur la carrosserie" : "Décoration sur la carrosserie",
                    () => ApplyPlacement(true), () => ApplyPlacement(false)));
                _selectionService.ReplaceSelection(shapes);
                if (creatingNumber) number.Text = null;
                placing.IsChecked = false;
                RefreshAfterHistory();
                message.Text = "Décoration placée · éditable dans les UV.";

                Core.Point World(Vector2 point) => new(page.MinX + point.X * page.Width, page.MinY + point.Y * page.Height);
                void CheckFootprint(ShapeBounds box, byte[] allowed)
                {
                    var a = current.CanvasToUv(page, box.MinX, box.MinY);
                    var b = current.CanvasToUv(page, box.MaxX, box.MaxY);
                    var x0 = (int)Math.Floor(a.U * dimensions.Width);
                    var y0 = (int)Math.Floor(a.V * dimensions.Height);
                    var x1 = (int)Math.Ceiling(b.U * dimensions.Width);
                    var y1 = (int)Math.Ceiling(b.V * dimensions.Height);
                    if (x0 < 0 || y0 < 0 || x1 > dimensions.Width || y1 > dimensions.Height)
                        throw new InvalidOperationException("La décoration dépasse l’atlas.");
                    for (var y = y0; y < y1; y++)
                    for (var x = x0; x < x1; x++)
                        if (allowed[y * dimensions.Width + x] == 0 || coverage.IsShared(x, y))
                            throw new InvalidOperationException("Le motif dépasse la zone UV sûre. Réduisez son échelle ou déplacez le point d’ancrage.");
                }
                void ApplyPlacement(bool forward)
                {
                    using var batch = document.DeferStateChanges();
                    if (forward)
                    {
                        if (newLayer != null) document.AddLayer(newLayer);
                        AffineGeometry.ApplyWorld(shapes, delta);
                        foreach (var (layer, shape) in additions) layer.Shapes.Add(shape);
                    }
                    else
                    {
                        foreach (var (layer, shape) in additions) layer.Shapes.Remove(shape);
                        foreach (var state in states) state.Restore();
                        if (newLayer != null) document.RemoveLayer(newLayer);
                    }
                    document.NotifyModified();
                }
            }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        }
        view.AddHandler(InputElement.PointerPressedEvent, Place, RoutingStrategies.Tunnel);
        return () =>
        {
            _surfaceDecorationEnabled = false;
            view.RemoveHandler(InputElement.PointerPressedEvent, Place);
        };
    }

    private static ShapeBounds Enclose(IEnumerable<ShapeBounds> bounds)
    {
        var values = bounds.ToArray();
        return new(values.Min(b => b.MinX), values.Min(b => b.MinY), values.Max(b => b.MaxX), values.Max(b => b.MaxY));
    }
    private static ShapeBounds Transformed(ShapeBounds bounds, DocumentAffine delta)
    {
        var points = new[] { delta.Apply(new(bounds.MinX, bounds.MinY)), delta.Apply(new(bounds.MinX, bounds.MaxY)),
            delta.Apply(new(bounds.MaxX, bounds.MinY)), delta.Apply(new(bounds.MaxX, bounds.MaxY)) };
        return new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }
}
