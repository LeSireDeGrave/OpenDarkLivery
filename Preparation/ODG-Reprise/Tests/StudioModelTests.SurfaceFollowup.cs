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
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunSurfaceFollowup(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        window.WindowState = WindowState.Normal;
        window.Width = 1540;
        window.Height = 970;
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        var path = Path.Combine(output, "Panneaux-controles.obj");
        File.WriteAllText(Path.ChangeExtension(path, ".mtl"), """
            newmtl body
            Kd 0.25 0.44 0.52
            newmtl lower
            Kd 0.4 0.44 0.32
            """);
        File.WriteAllText(path, """
            mtllib Panneaux-controles.mtl
            v -2 0 0
            v 0 0 0
            v 2 0 0
            v -2 2 0
            v 0 2 0
            v 2 2 0
            v -2 -2 0
            v 2 -2 0
            vt .05 .10
            vt .45 .10
            vt .45 .90
            vt .05 .90
            vt .95 .10
            vt .55 .10
            vt .55 .90
            vt .95 .90
            vt 0 0
            vt 1 0
            vt 1 1
            vt 0 1
            o Gauche
            usemtl body
            f 1/1 2/2 5/3
            f 1/1 5/3 4/4
            o Droite
            f 2/5 3/6 6/7
            f 2/5 6/7 5/8
            o Bas
            usemtl lower
            f 7/9 8/10 3/11
            f 7/9 3/11 1/12
            """);
        var source = StudioModel.Read(path);
        var body = source.Materials.Select((material, i) => (material, i)).Single(x => x.material.Name == "body").i;
        var lower = source.Materials.Select((material, i) => (material, i)).Single(x => x.material.Name == "lower").i;
        var mesh = source.Mesh(0, body);
        var lowerMesh = source.Mesh(0, lower);
        var design = MainWindow.BuildStudioModelDocument(mesh, new(Path.GetFileName(path), mesh.Sha256, true, 0, body), 256, 256);
        var second = MainWindow.BuildStudioModelDocument(lowerMesh, new(Path.GetFileName(path), lowerMesh.Sha256, true, 0, lower), 192, 192);
        design.PortableModel = source.Package();
        design.StudioAtlases = new(Guid.NewGuid(), [StudioAtlas.Capture(second, Guid.NewGuid(), null)]);
        design.Livery = design.Livery! with
        {
            Zones = [new("Gauche", .05, .10, .40, .80, false), new("Droite", .55, .10, .40, .80, false)],
            Symmetries = [new("Gauche", "Droite", true, false)]
        };
        var decoration = new RectangleShape(new(design.PageBounds.Width * .24, design.PageBounds.Height * .44), 3, 3, name: "Motif de preuve");
        decoration.VisualStyle.FillEnabled = true;
        decoration.VisualStyle.FillColor = VectorColor.Parse("#F8DD7E");
        decoration.VisualStyle.Stroke.IsEnabled = false;
        design.ActiveLayer.Shapes.Add(decoration);
        var fixture = Path.Combine(output, "Panneaux-controles.odl");
        using (var file = File.Create(fixture)) OdlArchive.Write(file, OdlGraphMapper.Capture(design));
        await (Task)Call("OpenOdlProjectAsync", fixture)!;
        var doc = (Document)((MainWindowViewModel)Member("_viewModel")!).Document;
        await Until(() => Member("_liveryMesh") as LiveryObjMesh);
        window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Atelier mixte 2D/3D"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var view = await Until(() => Member("_activeWorkshop3d") as LiveryPreviewControl);
        view.SetView(0, 0);
        view.SetProjection(true);
        view.WarmSurfacePicking();
        await Until(() => view.SurfaceRayFrame()?.Hit);
        await Until(() => view.GpuMetrics, () => view.GpuFailure);

        var shape = doc.Layers.SelectMany(layer => layer.Shapes).OfType<RectangleShape>().Single();
        ((ISelectionService)Member("_selectionService")!).ReplaceSelection([shape]);
        var menu = Items("Décoration 3D");
        menu.GetLogicalDescendants().OfType<CheckBox>().Single(b => b.Content?.ToString()?.StartsWith("Dupliquer", StringComparison.Ordinal) == true).IsChecked = true;
        menu.GetLogicalDescendants().OfType<CheckBox>().First().IsChecked = true;
        var left = await Pick("Gauche", .38, .36);
        await Drag(left, left);
        var pair = doc.Layers.SelectMany(layer => layer.Shapes).OfType<RectangleShape>().ToArray();
        Assert.Equal(2, pair.Length);
        var page = doc.PageBounds;
        var normalized = pair.Select(p => (p.GetWorldBounds().CenterX / page.Width, p.GetWorldBounds().CenterY / page.Height)).OrderBy(p => p.Item1).ToArray();
        Assert.InRange(Math.Abs(normalized[0].Item1 + normalized[1].Item1 - 1), 0, .009);
        Assert.InRange(Math.Abs(normalized[0].Item2 - normalized[1].Item2), 0, .009);
        Assert.All(pair, p => Assert.True(p.DocumentTransform.Determinant > 0));

        Call("SetRasterTool", RasterTool.Brush);
        Items("Peinture 3D").GetLogicalDescendants().OfType<CheckBox>().First().IsChecked = true;
        SetBrush(new(30, .8, 1, .9, .18, 1, 16, false), "#D443AA");
        left = await Pick("Gauche", .38, .36);
        var down = await Pick("Bas", .38, .64);
        var before = doc.History.UndoCount;
        var originalAtlases = doc.StudioAtlases!;
        var upload = view.GpuMetrics!.PartialUploads;
        using (var mouse = Mouse())
        {
            Press(mouse, left);
            Move(mouse, new(left.X, (left.Y + down.Y) * .5));
            await Until(() => view.GpuMetrics?.PartialUploads > upload ? view.GpuMetrics : null);
            Assert.Equal(before, doc.History.UndoCount);
            Assert.Contains(window.GetVisualDescendants().OfType<RasterPaintLayerControl>(), control => control.IsEffectivelyVisible);
            Move(mouse, down);
            Release(mouse, down);
        }
        Assert.Equal(before + 1, doc.History.UndoCount);
        var after = doc.StudioAtlases!;
        Assert.NotSame(originalAtlases.Others.Single().Content, after.Others.Single().Content);
        var changedAtlas = after.Others.Single().Open();
        Assert.Contains(changedAtlas.Layers, layer => changedAtlas.Livery!.IsRasterLayer(layer.Id));
        var raster = Assert.Single(doc.Layers, layer => doc.Livery!.IsRasterLayer(layer.Id));
        doc.History.Undo();
        Assert.DoesNotContain(raster, doc.Layers);
        Assert.Same(originalAtlases, doc.StudioAtlases);
        doc.History.Redo();
        Assert.Contains(raster, doc.Layers);
        Assert.Same(after, doc.StudioAtlases);

        Call("SetRasterTool", RasterTool.Smudge);
        Call("SelectRasterLayer", raster);
        var at = await Pick("Gauche", .38, .36);
        SetBrush(new(44, .75, .9, .85, .11, 1, 16, false), "#D443AA");
        await Drag(at, at + new Vector(22, 0));
        Assert.Equal(before + 2, doc.History.UndoCount);
        Call("SetRasterTool", RasterTool.Bucket);
        Call("SelectRasterLayer", raster);
        at = await Pick("Droite", .63, .37);
        SetBrush(new(32, .8, 1, 1, .15, 1, 16, false), "#25A6D8");
        await Drag(at, at);
        Assert.Equal(before + 3, doc.History.UndoCount);
        File.WriteAllText(Path.Combine(output, "validation-005.txt"),
            "Panneaux synthétiques aux UV vérifiés. Duplication éditable, sans miroir du motif. Un geste sur deux atlas annulé puis rétabli. Estompe et pot en 3D. Synchronisation UV/GPU avant relâchement.");
        CaptureNativeClient(window, Path.Combine(output, "Panneaux-Windows.png"));

        async Task<Point> Pick(string piece, double favoredX, double favoredY)
        {
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var ray = view.SurfaceRayFrame()!.Value;
            return Enumerable.Range(1, 19).SelectMany(y => Enumerable.Range(1, 19).Select(x => new Point(x * ray.Width / 20d, y * ray.Height / 20d)))
                .OrderBy(p => Math.Abs(p.X - ray.Width * favoredX) + Math.Abs(p.Y - ray.Height * favoredY))
                .First(p => ray.Hit(new((float)p.X, (float)p.Y)) is { } hit && hit.Object == piece);
        }
        async Task Drag(Point from, Point to)
        {
            using var mouse = Mouse();
            Press(mouse, from);
            if (from != to) Move(mouse, to);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Release(mouse, to);
        }
        static Pointer Mouse() => new(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        Point Local(Point p) => view.TranslatePoint(p, window)!.Value;
        void Press(Pointer m, Point p) => view.RaiseEvent(new PointerPressedEventArgs(view, m, window, Local(p), 1,
            new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        void Move(Pointer m, Point p) => view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, m, window, Local(p), 2,
            new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        void Release(Pointer m, Point p) => view.RaiseEvent(new PointerReleasedEventArgs(view, m, window, Local(p), 3,
            new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        object? Call(string name, params object?[] values) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, values);
        object? Member(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(window);
        Control Items(string name) => (Control)((Flyout)window.GetVisualDescendants().OfType<Button>()
            .First(b => Equals(b.Content, name)).Flyout!).Content!;
        void SetBrush(RasterBrush brush, string color)
        {
            typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, brush);
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse(color));
        }
    }
}
