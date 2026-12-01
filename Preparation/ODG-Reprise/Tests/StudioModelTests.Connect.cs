// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunConnect(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var exchange = Path.Combine(output, "exchange");
        var source = await Task.Run(() => OdlConnect.Open(exchange));
        var body = Assert.Single(source.Bindings, binding => binding.Material.Name == "Paint 1 Carmine" && binding.Uv.Preferred);
        var tires = Assert.Single(source.Bindings, binding => binding.Material.Name == "Tireside" && binding.Uv.Index == 0);
        var (design, mesh) = await Task.Run(() => source.Create([body, tires]));
        var other = Assert.Single(design.StudioAtlases!.Others);
        var tireDocument = other.Open();
        Mark(tireDocument, "#CD603E", .42);
        design.StudioAtlases = new(design.StudioAtlases.ActiveId, [StudioAtlas.Capture(tireDocument, other.Id, null)]);
        window.WindowState = WindowState.Normal;
        window.Width = 1540;
        window.Height = 970;
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        var projectPath = Path.Combine(output, "CarConcept-ODL-Connect.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(projectPath);
        var fixture = Path.Combine(output, "blender-test", "seed.odl");
        using (var file = File.Create(fixture)) OdlArchive.Write(file, OdlGraphMapper.Capture(design));
        await (Task)Call("OpenOdlProjectAsync", fixture)!;
        var document = (Document)((MainWindowViewModel)Member("_viewModel")!).Document;
        Assert.Equal(source.Link, document.BlenderLink);
        Assert.NotNull(document.Livery!.UvCoverage);
        await Until(() => Member("_liveryMesh") as LiveryObjMesh);
        var mixed = window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "Atelier mixte 2D/3D"));
        mixed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Call("SetRasterTool", RasterTool.Brush);
        var preview = await Until(() => Member("_activeWorkshop3d") as LiveryPreviewControl);
        var settings = (Control)((Flyout)window.GetVisualDescendants().OfType<Button>()
            .First(button => Equals(button.Content, "Peinture 3D")).Flyout!).Content!;
        settings.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Peindre sur la carrosserie")).IsChecked = true;
        preview.SetView(MathF.PI, -MathF.PI / 2);
        preview.WarmSurfacePicking();
        await Until(() => preview.SurfaceRayFrame()?.Hit);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var project = document.Livery!;
        var coverage = RasterUvCoverage.Load(document, project, mesh, project.Width, project.Height)!;
        var (_, w, h, at) = preview.SurfaceRayFrame()!.Value;
        var hood = Enumerable.Range(1, 39).SelectMany(y => Enumerable.Range(1, 39)
                .Select(x => new Point(x * w / 40d, y * h / 40d)))
            .First(p => OnHood(p) && OnHood(p + new Vector(8, 2)));
        var count = document.History.UndoCount;
        typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(24, .95, 1, .9, .18, 1, 15, true));
        typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#2DD5EE"));
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
        {
            var start = preview.TranslatePoint(hood, window)!.Value;
            var end = preview.TranslatePoint(hood + new Vector(8, 2), window)!.Value;
            preview.RaiseEvent(new PointerPressedEventArgs(preview, mouse, window, start, 1,
                new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            preview.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, preview, mouse, window, end, 2,
                new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            preview.RaiseEvent(new PointerReleasedEventArgs(preview, mouse, window, end, 3,
                new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        Assert.Equal(count + 1, document.History.UndoCount);
        Assert.Contains(document.Layers, layer => project.IsRasterLayer(layer.Id) || document.Livery!.IsRasterLayer(layer.Id));
        Call("StopRasterTool", false);
        preview.SetView(MathF.PI + .65f, -.32f);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        CaptureNativeClient(window, Path.Combine(output, "ODL-CarConcept-atelier.png"));

        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        Assert.Equal(2, await window.PublishConnectAsync(document, source, decorated: true));
        var result = Path.Combine(exchange, "result.json");
        var first = Path.Combine(exchange, "first-result.json");
        File.Copy(result, first, overwrite: true);
        var firstBytes = File.ReadAllBytes(result);
        Assert.Equal(0, await window.PublishConnectAsync(document, source, decorated: false));
        Assert.Equal(firstBytes, File.ReadAllBytes(result));
        await (Task)Call("OpenOdlProjectAsync", projectPath)!;
        document = (Document)((MainWindowViewModel)Member("_viewModel")!).Document;
        Assert.Equal(source.Link, document.BlenderLink);
        Assert.Single(document.StudioAtlases!.Others);
        Assert.Contains(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
        Mark(document, "#F2C244", .64);
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
        Assert.Equal(1, await window.PublishConnectAsync(document, source, decorated: false));
        Assert.Equal(0, await window.PublishConnectAsync(document, source, decorated: true));
        using var last = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(result));
        foreach (var item in last.RootElement.GetProperty("atlases").EnumerateArray())
        {
            using var png = SKBitmap.Decode(Path.Combine(exchange, item.GetProperty("file").GetString()!));
            Assert.Contains(png.Pixels, pixel => pixel.Alpha == 0);
            Assert.Contains(png.Pixels, pixel => pixel.Alpha > 0);
        }

        bool OnHood(Point point) => at(new((float)point.X, (float)point.Y)) is { Uv: { } uv } hit
            && hit.Surface.StartsWith("BodyHood", StringComparison.Ordinal)
            && !coverage.IsShared((int)(uv.X * project.Width), (int)(uv.Y * project.Height));
        object? Call(string method, params object?[] values) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, values);
        object? Member(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(window);

        static void Mark(Document doc, string color, double u)
        {
            var page = doc.PageBounds;
            var layer = doc.Layers.First(layer => layer.IsVisible && !layer.IsLocked && !doc.Livery!.IsTechnical(layer.Id)
                && !doc.Livery.IsRasterLayer(layer.Id));
            var mark = new RectangleShape(new(page.MinX + page.Width * u, page.CenterY), page.Width * .12, page.Height * .03,
                name: "Motif de la liaison Blender");
            mark.VisualStyle.FillEnabled = true;
            mark.VisualStyle.FillColor = VectorColor.Parse(color);
            mark.VisualStyle.Stroke.IsEnabled = false;
            layer.Shapes.Add(mark);
            doc.NotifyModified();
        }
    }
}
