// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunDirectSurfacePaint(MainWindow window, Document document, LiveryObjMesh mesh, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var target = Path.Combine(output, "CarConcept-Peinture3D.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(target);
        ButtonOf(window, "Atelier mixte 2D/3D").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Call("SetRasterTool", RasterTool.Brush);
        var preview = await Until(() => Field("_activeWorkshop3d") as LiveryPreviewControl);
        var menu = ButtonOf(window, "Peinture 3D");
        var controls = (Control)((Flyout)menu.Flyout!).Content!;
        controls.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Peindre sur la carrosserie")).IsChecked = true;
        preview.SetView(MathF.PI, -MathF.PI / 2);
        await Until(() => preview.GpuMetrics);
        preview.WarmSurfacePicking();
        await Until(() => preview.SurfaceRayFrame()?.Hit);
        var project = document.Livery!;
        var coverage = RasterUvCoverage.Load(document, project, mesh, project.Width, project.Height)!;
        var hood = await Pick("BodyHood", 14);
        var before = document.History.UndoCount;
        var oldLayers = document.Layers.ToHashSet();
        typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(24, .85, 1, .9, .18, 1, 15, true));

        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
        {
            Press(preview, mouse, hood);
            Move(preview, mouse, hood + new Vector(8, 2));
            await Until(() => Field("_rasterGesture"));
            await Until(() => preview.SurfaceEditing && preview.GpuMetrics?.PartialUploads > 0 ? preview.GpuMetrics : null);
            Assert.Equal(before, document.History.UndoCount);
            CaptureNativeClient(window, Path.Combine(output, "01-atelier-peinture.png"));
            Release(preview, mouse, hood + new Vector(8, 2));
        }
        Assert.Equal(before + 1, document.History.UndoCount);
        var paint = Assert.Single(document.Layers, layer => !oldLayers.Contains(layer) && document.Livery!.IsRasterLayer(layer.Id));
        Assert.NotEmpty(paint.Shapes.OfType<ImageShape>());
        document.History.Undo();
        Assert.DoesNotContain(paint, document.Layers);
        document.History.Redo();
        Assert.Contains(paint, document.Layers);

        var choices = controls.GetLogicalDescendants().OfType<ComboBox>().ToArray();
        choices[0].SelectedIndex = 1;
        Call("SetRasterTool", RasterTool.Spray);
        hood = await Pick("BodyHood", 14);
        Call("SelectRasterLayer", paint);
        typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(34, .85, 1, .9, .18, 1, 38, true));
        typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#FBD241"));
        await Stroke(hood + new Vector(1, 3), hood - new Vector(7, 4));
        CheckHistory(before + 2, "Aérographe");
        Call("SetRasterTool", RasterTool.Gradient);
        preview.SetView(MathF.PI / 2, -.15f);
        var wing = await Pick("BodyRearPanelsColor1", 6);
        Call("SelectRasterLayer", paint);
        await Stroke(wing - new Vector(5, 0), wing + new Vector(5, 0));
        CheckHistory(before + 3, "Dégradé");
        Call("SetRasterTool", RasterTool.Eraser);
        preview.SetView(MathF.PI, -MathF.PI / 2);
        hood = await Pick("BodyHood", 14);
        Call("SelectRasterLayer", paint);
        await Stroke(hood, hood + new Vector(2, 1));
        CheckHistory(before + 4, "Gomme");

        Call("StopRasterTool", false);
        hood = await Pick("BodyHood", 14);
        var decoration = (Control)((Flyout)ButtonOf(window, "Décoration 3D").Flyout!).Content!;
        decoration.GetLogicalDescendants().OfType<NumericUpDown>().Last().Value = 15;
        decoration.GetLogicalDescendants().OfType<TextBox>().Single().Text = "005";
        decoration.GetLogicalDescendants().OfType<CheckBox>().First().IsChecked = true;
        await Stroke(hood + new Vector(9, -6), hood + new Vector(9, -6));
        CheckHistory(before + 5, "Numéro");
        Assert.Contains(document.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "005" });
        var page = document.PageBounds;
        var inkLayer = document.Layers.First(layer => layer.IsVisible && !layer.IsLocked
            && !document.Livery!.IsTechnical(layer.Id) && !document.Livery.IsRasterLayer(layer.Id));
        var logo = new TextShape(new(page.CenterX, page.CenterY), "ODL", fontSize: page.Width * .025, isBold: true, name: "Logo ODL");
        logo.VisualStyle.FillEnabled = true;
        logo.VisualStyle.FillColor = VectorColor.Parse("#F8DD7E");
        logo.VisualStyle.Stroke.IsEnabled = false;
        inkLayer.Shapes.Add(logo);
        document.NotifyModified();
        ((ISelectionService)Field("_selectionService")!).ReplaceSelection([logo]);
        preview.SetView(MathF.PI / 2, -.15f);
        var door = await Pick("BodyDoor", 8);
        decoration.GetLogicalDescendants().OfType<NumericUpDown>().Last().Value = 30;
        decoration.GetLogicalDescendants().OfType<CheckBox>().First().IsChecked = true;
        await Stroke(door, door);
        CheckHistory(before + 6, "Logo sur la porte");
        CaptureNativeClient(window, Path.Combine(output, "02-atelier-decoration.png"));

        Call("SetRasterTool", RasterTool.Brush);
        Call("SelectRasterLayer", paint);
        preview.SetView(MathF.PI, -MathF.PI / 2);
        hood = await Pick("BodyHood", 14);
        var ray = preview.SurfaceRayFrame()!.Value.Hit;
        var uv = ray(new((float)hood.X, (float)hood.Y))!.Value.Uv!.Value;
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var onUv = viewport.ViewportState.WorldToScreen(new(page.MinX + uv.X * page.Width, page.MinY + uv.Y * page.Height));
        typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#4BDBE2"));
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
        {
            Press(viewport.InteractionSurface, mouse, onUv);
            Move(viewport.InteractionSurface, mouse, onUv + new Vector(5, 2));
            Release(viewport.InteractionSurface, mouse, onUv + new Vector(5, 2));
        }
        CheckHistory(before + 7, "Retouche UV");
        preview.SetView(MathF.PI + .9f, -.34f);
        hood = await Pick("BodyHood", 4);
        door = await Pick("BodyDoor", 4);
        choices[0].SelectedIndex = 0;
        var beforeStripe = document.Layers.ToHashSet();
        typeof(MainWindow).GetField("_rasterTarget", flags)!.SetValue(window, null);
        typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(14, .9, 1, .95, .15, 1, 15, true));
        typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#F8DD7E"));
        await Stroke(hood, door);
        CheckHistory(before + 8, "Bande multipièce");
        var stripe = Assert.Single(document.Layers, layer => !beforeStripe.Contains(layer) && document.Livery!.IsRasterLayer(layer.Id));
        var touched = RasterPaintLayers.Read(document, stripe.Shapes, project.Width, project.Height)
            .SelectMany(entry => VisiblePaintedPieces(entry.Key, entry.Value.Pixels)).ToHashSet();
        Assert.Contains("BodyHood", touched);
        Assert.Contains(touched, surface => surface.StartsWith("BodyDoor", StringComparison.Ordinal));
        CaptureNativeClient(window, Path.Combine(output, "03-atelier-bande.png"));
        Call("StopRasterTool", false);
        preview.SetView(MathF.PI + .65f, -.32f);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-carrosserie.png"),
            await (Task<byte[]>)Call("CaptureWorkshopPhoto", document, mesh, preview, null, 1920, 1080, false, false)!);
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        using (var file = File.OpenRead(target))
        {
            var reopened = OdlArchive.Read(file).Document;
            Assert.Contains(reopened.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "005" });
            Assert.Contains(reopened.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "ODL" });
            Assert.Contains(reopened.Layers, layer => reopened.Livery!.IsRasterLayer(layer.Id) && layer.Shapes.Count > 0);
            Assert.NotEmpty(reopened.StudioAtlases!.Others);
        }
        var current = document.Livery!;
        var overlay = LiveryTextures.TechnicalImage(document, current.ProtectedLayer, current.ProtectedHash);
        var artwork = window.CaptureLiveryPaint(document, current, overlay, current.Width, current.Height);
        var png = LiveryTextures.EncodePng(current.Width, current.Height, artwork);
        File.WriteAllText(Path.Combine(output, "texture-carrosserie.sha256"), Convert.ToHexString(SHA256.HashData(png)));
        await window.ExportStudioModelToPath(document, document.Livery!, mesh, null, Path.Combine(output, "CarConcept-Peinture3D.glb"));
        File.WriteAllText(Path.Combine(output, "recette.txt"), preview.GpuMetrics + Environment.NewLine
            + "Pinceau, aérographe, dégradé sur une aile et gomme depuis la carrosserie. Logo ODL sur une porte, numéro 005 et retouche UV. Bande multipièce, annulation/rétablissement et réouverture ODL validés.");

        System.Collections.Generic.IEnumerable<string> VisiblePaintedPieces(PaintTile tile, ImagePixels pixels)
        {
            var rgba = pixels.CopyRgba();
            for (var y = 0; y < pixels.Height; y++)
            for (var x = 0; x < pixels.Width; x++)
                if (rgba[(y * pixels.Width + x) * 4 + 3] != 0)
                    foreach (var piece in coverage.SurfaceNamesAt(tile.X + x, tile.Y + y)) yield return piece;
        }

        async Task<Point> Pick(string piece, int margin)
        {
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var (camera, width, height, hitAt) = preview.SurfaceRayFrame()!.Value;
            var candidates = Enumerable.Range(1, 19).SelectMany(y => Enumerable.Range(1, 19)
                .Select(x => new Point(x * width / 20d, y * height / 20d)))
                .OrderBy(p => Math.Abs(p.X - width / 2d) + Math.Abs(p.Y - height * .64));
            foreach (var point in candidates)
            {
                if (!Try(point) || !Try(point + new Vector(margin, 0)) || !Try(point - new Vector(margin, 0))) continue;
                return point;
            }
            throw new InvalidOperationException("Pas de point éditable sur " + piece + " à l’angle " + camera);
            bool Try(Point p) => hitAt(new((float)p.X, (float)p.Y)) is { Uv: { } uv } hit && hit.Surface.StartsWith(piece, StringComparison.Ordinal)
                && !coverage.IsShared((int)(uv.X * project.Width), (int)(uv.Y * project.Height));
        }
        async Task Stroke(Point from, Point to)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            Press(preview, mouse, from);
            if (from != to) Move(preview, mouse, to);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Release(preview, mouse, to);
        }
        Point Translate(Control control, Point point) => control.TranslatePoint(point, window)!.Value;
        void Press(Control control, Pointer mouse, Point point) => control.RaiseEvent(new PointerPressedEventArgs(control,
            mouse, window, Translate(control, point), 1, new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        void Move(Control control, Pointer mouse, Point point) => control.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
            control, mouse, window, Translate(control, point), 2, new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        void Release(Control control, Pointer mouse, Point point) => control.RaiseEvent(new PointerReleasedEventArgs(control,
            mouse, window, Translate(control, point), 3, new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        void CheckHistory(int expected, string step) => Assert.True(document.History.UndoCount == expected,
            $"{step} · historique {document.History.UndoCount}/{expected} · " +
            string.Join(" / ", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text)).Select(text => text.Text)));
        object? Call(string method, params object?[] values) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, values);
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        static Button ButtonOf(Control root, string caption) => root.GetVisualDescendants().OfType<Button>()
            .First(button => Equals(button.Content, caption));
        async Task<T> Until<T>(Func<T?> find) where T : class
        {
            for (var i = 0; i < 400; i++)
            {
                if (find() is { } result) return result;
                await Task.Delay(50);
            }
            throw new InvalidOperationException(string.Join(" · ", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text)).Select(text => text.Text)));
        }
    }
}
