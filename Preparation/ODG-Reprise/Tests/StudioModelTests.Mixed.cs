// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunMixed(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1540;
        window.Height = 970;
        var target = Path.Combine(output, "CarConcept-mixte.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(target);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        await (Task)Call("OpenOdlProjectAsync", Path.Combine(output, "Showroom-source.odl"))!;
        await Until(() => Field("_liveryMesh") is LiveryObjMesh { Source: { SourcePath: null } } loaded
            && loaded.Source!.Material(document.Livery!.Model!.Material!.Value).Name == "Paint 1 Carmine" && !(bool)Field("_odlIoBusy")!);
        Assert.False(document.IsModified);
        var mesh = (LiveryObjMesh)Field("_liveryMesh")!;
        var project = document.Livery!;
        var atlas = Assert.Single(document.StudioAtlases!.Others);
        Assert.Equal("Paint 1 Carmine", mesh.Source!.Material(project.Model!.Material!.Value).Name);
        Click("Atelier UV");
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        await Layout();
        CheckUvFit();
        Capture("01-atelier-uv");
        Click("Atelier mixte 2D/3D");
        await Layout();
        Assert.Equal("Automatique", Choice("Automatique").SelectedItem);
        Assert.Equal(2, Grid.GetColumn(viewport));
        CheckUvFit();
        Assert.True(((Control)Field("_studioInspector")!).IsVisible);
        Click("Inverser les vues");
        await Layout();
        Assert.Equal(0, Grid.GetColumn(viewport));
        CheckUvFit();
        await Until(() => Preview().RouteFrame is { } current && current.FaceIndices.Any(face => face >= 0));
        Capture("06-mixte-inverse");
        Click("Inverser les vues");
        await Layout();
        window.Width = 1080;
        await Until(() => Grid.GetRow(viewport) == 2);
        await Layout();
        CheckUvFit();
        window.Width = 1540;
        await Until(() => Grid.GetColumn(viewport) == 2);
        await Layout();
        var divider = (GridSplitter)Field("_workshopSplitter")!;
        var splitGrid = (Grid)Field("_workshopViews")!;
        var startWidth = splitGrid.ColumnDefinitions[0].ActualWidth;
        var handle = divider.TranslatePoint(divider.Bounds.Center, window)!.Value;
        PointerDrag(divider, handle, new(handle.X + 75, handle.Y));
        await Until(() => splitGrid.ColumnDefinitions[0].ActualWidth > startWidth + 40);
        await Layout();
        CheckUvFit();
        Click("Dessus");
        await Until(() => Preview().RouteFrame is { } rendered && Math.Abs(rendered.Camera.Pitch + MathF.PI / 2) < .001f);
        var preview = Preview();
        var frame = preview.RouteFrame!;
        var hood = Enumerable.Range(0, frame.FaceIndices.Length).Where(i => frame.FaceIndices[i] >= 0
                && mesh.Faces[frame.FaceIndices[i]] is { ActiveUv: true, Surface: "BodyHood" })
            .OrderBy(i => Math.Abs(i % frame.Width - frame.Width / 2) + Math.Abs(i / frame.Width - frame.Height * .65)).ToArray();
        Assert.NotEmpty(hood);
        var coverage = RasterUvCoverage.Load(document, project, mesh, 1024, 1024)!;
        var pixel = hood.First(i =>
        {
            var uv = frame.Uvs[i] * 1024;
            return coverage.CandidatesAt((int)uv.X, (int)uv.Y, project) is { Candidates.Length: 1, SelfOverlap: false };
        });
        var hit = WorkshopSurfacePicking.At(mesh, frame, pixel % frame.Width, pixel / frame.Width);
        Assert.NotNull(hit);
        Assert.Equal("BodyHood", hit.Value.Surface);
        Assert.InRange(Vector2.Distance(hit.Value.Uv!.Value, frame.Uvs[pixel]), 0, .0005f);
        var onModel = preview.TranslatePoint(new((pixel % frame.Width + .5) / frame.Width * preview.Bounds.Width,
            (pixel / frame.Width + .5) / frame.Height * preview.Bounds.Height), window)!.Value;
        PointerDrag(preview, onModel, onModel);
        var modelSelection = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Assert.True(modelSelection.Coverage[(int)(hit.Value.Uv.Value.Y * 1024) * 1024 + (int)(hit.Value.Uv.Value.X * 1024)] > 0);
        await Layout();
        Capture("02-mixte-capot-depuis-3d");
        PointerDrag(preview, onModel, onModel, KeyModifiers.Alt);
        Assert.Null(Field("_pixelSelection"));
        PointerDrag(preview, onModel, onModel, KeyModifiers.Shift);
        modelSelection = Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        Click("Agrandir les UV");
        await Layout();
        Assert.False(preview.IsEffectivelyVisible);
        Assert.Same(modelSelection, Field("_pixelSelection"));
        Click("Rétablir la vue mixte");
        Choice("Superposées").SelectedItem = "Superposées";
        await Layout();
        CheckUvFit();
        var undoSelection = document.History.UndoCount;
        Call("SetRasterTool", RasterTool.Island);
        var uvHit = hit.Value.Uv.Value;
        PointerDrag(viewport.InteractionSurface, At(uvHit), At(uvHit));
        Assert.NotNull(Field("_pixelSelection"));
        Assert.Equal(undoSelection, document.History.UndoCount);
        Capture("03-mixte-ilot-depuis-uv");

        var metrics = new List<string> { "Action;Composition_ms;Latence_visible_ms;Largeur_zone;Hauteur_zone" };
        await Stroke("Pinceau", RasterTool.Brush, "#FEF339");
        await Stroke("Aérographe", RasterTool.Spray, "#B753EC");
        var history = document.History.UndoCount;
        var selection = (PixelSelection)Field("_pixelSelection")!;
        var number = document.Layers.SelectMany(layer => layer.Shapes).OfType<TextShape>().Single(shape => shape.Content == "47");
        var badge = document.Layers.SelectMany(layer => layer.Shapes).OfType<RectangleShape>().First();
        var oldPosition = new Core.Point(badge.PositionX, badge.PositionY);
        var started = Stopwatch.GetTimestamp();
        var before = Preview().RouteFrame;
        document.History.Push(new MixedEdit("Déplacer le motif", () => badge.MoveTo(oldPosition.X + 2, oldPosition.Y),
            () => badge.MoveTo(oldPosition.X, oldPosition.Y)));
        await Measure("Déplacer motif", before, started);
        started = Stopwatch.GetTimestamp();
        before = Preview().RouteFrame;
        document.History.Push(new MixedEdit("Modifier le numéro", () => number.Content = "73", () => number.Content = "47"));
        await Measure("Modifier numéro", before, started);
        document.History.Undo();
        Assert.Equal("47", number.Content);
        document.History.Redo();
        Assert.Equal("73", number.Content);
        Assert.Equal(history + 2, document.History.UndoCount);
        Click("Agrandir la 3D");
        Click("Gauche");
        await Layout();
        await Until(() => Preview().RouteFrame is { } rendered && Math.Abs(rendered.Camera.Yaw - MathF.PI / 2) < .001f);
        var wheel = Preview().RouteFrame!;
        var wheelIndex = Enumerable.Range(0, wheel.FaceIndices.Length).First(i => wheel.FaceIndices[i] >= 0
            && mesh.Faces[wheel.FaceIndices[i]].Material == atlas.Model.Material
            && mesh.Source.PaintTriangleUvs(mesh.Faces[wheel.FaceIndices[i]].SourceTriangle, atlas.Model.UvSet!.Value) != null
            && WorkshopSurfacePicking.At(mesh, wheel, i % wheel.Width, i / wheel.Width) != null);
        var onWheel = Preview().TranslatePoint(new((wheelIndex % wheel.Width + .5) / wheel.Width * Preview().Bounds.Width,
            (wheelIndex / wheel.Width + .5) / wheel.Height * Preview().Bounds.Height), window)!.Value;
        PointerDrag(Preview(), onWheel, onWheel);
        Click("Ouvrir l’atlas · Flancs de pneus — Tireside");
        await Until(() => document.Livery?.Model == atlas.Model && !(bool)Field("_odlIoBusy")!);
        Assert.NotNull(Field("_pixelSelection"));
        var tireHistory = document.History.UndoCount;
        var tireProject = document.Livery!;
        Call("ApplyBasePaint", document, tireProject, PaintMask.Free(tireProject), VectorColor.Parse("#6C426F"));
        Assert.Equal(tireHistory + 1, document.History.UndoCount);
        Choice("Carrosserie — Paint 1 Carmine · TEXCOORD_2").SelectedIndex = 1;
        await Until(() => document.Livery?.Model == project.Model && !(bool)Field("_odlIoBusy")!);
        Assert.Equal(history + 2, document.History.UndoCount);
        Assert.Same(selection, Field("_pixelSelection"));
        Assert.Contains(document.Layers.SelectMany(layer => layer.Shapes), shape => ReferenceEquals(shape, number));
        document.History.Undo();
        Assert.Equal("47", number.Content);
        document.History.Redo();
        Assert.Equal("73", number.Content);
        Click("Rétablir la vue mixte");
        Click("Showroom 3D");
        Click("Trois-quarts");
        await Until(() => Preview().RouteFrame is { } settled && settled.Camera.FramingScale > 1
            && settled.Width >= Preview().Bounds.Width * window.RenderScaling);
        await Layout();
        var showroom = Preview().RouteFrame!;
        var visible = Enumerable.Range(0, showroom.FaceIndices.Length).Where(i => showroom.FaceIndices[i] >= 0).ToArray();
        var ratioX = (visible.Max(i => i % showroom.Width) - visible.Min(i => i % showroom.Width) + 1d) / showroom.Width;
        var ratioY = (visible.Max(i => i / showroom.Width) - visible.Min(i => i / showroom.Width) + 1d) / showroom.Height;
        Assert.InRange(Math.Max(ratioX, ratioY), .79, .91);
        File.WriteAllText(Path.Combine(output, "rendu-showroom.txt"), FormattableString.Invariant(
            $"Panneau : {Preview().Bounds.Width:F0} × {Preview().Bounds.Height:F0} unités\nTampon : {showroom.Width} × {showroom.Height} pixels\nOccupation : {ratioX:P1} largeur / {ratioY:P1} hauteur\nÉchelle écran : {window.RenderScaling:F2}\n"));
        Capture("04-showroom");
        File.WriteAllBytes(Path.Combine(output, "showroom-photo.png"), await Preview().CaptureShowroom(1920, 1080, false, false));
        if (Environment.GetEnvironmentVariable("ODL_RESOURCE_RECIPE") == "1")
        {
            var cameraButton = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Caméra"));
            var settings = (Flyout)cameraButton.Flyout!;
            settings.ShowAt(cameraButton);
            var controls = ((Control)settings.Content!).GetLogicalDescendants().ToArray();
            controls.OfType<ComboBox>().Single(combo => combo.Items.Contains("Qualité manuelle")).SelectedItem = "Qualité manuelle";
            controls.OfType<CheckBox>().Single(check => Equals(check.Content, "Textures à leur résolution native")).IsChecked = true;
            await Until(() => !Preview().Quality.Automatic && Preview().Quality.NativeTextures);
            var graphics = controls.OfType<TextBlock>().Single(label => label.Text?.Contains("géométrie 3D", StringComparison.Ordinal) == true);
            File.WriteAllText(Path.Combine(output, "contexte-graphique.txt"), graphics.Text!);
            settings.Hide();
            var wide = await (Task<byte[]>)Call("CaptureWorkshopPhoto", document, Field("_liveryMesh"), Preview(), null,
                8000, 2100, false, false)!;
            using (var photo = SkiaSharp.SKBitmap.Decode(wide)) Assert.Equal((8000, 2100), (photo.Width, photo.Height));
            File.WriteAllBytes(Path.Combine(output, "showroom-8000x2100.png"), wide);
        }
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        typeof(MainWindow).GetField("_liveryMesh", flags)!.SetValue(window, null);
        await (Task)Call("OpenOdlProjectAsync", target)!;
        await Until(() => Field("_liveryMesh") is LiveryObjMesh { Source: { SourcePath: null } });
        Assert.Contains(document.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "73" });
        await window.ExportStudioModelToPath(document, document.Livery!, (LiveryObjMesh)Field("_liveryMesh")!, null,
            Path.Combine(output, "CarConcept-mixte.glb"));
        var highResolution = await Task.Run(() => MainWindow.BuildStudioModelDocument(mesh, project.Model!, 4096, 4096));
        var large = highResolution.Livery!;
        var sampleLogo = (RectangleShape)badge.Clone();
        sampleLogo.MoveTo(highResolution.PageBounds.Width / 2, highResolution.PageBounds.Height / 2);
        highResolution.ActiveLayer.AddShape(sampleLogo);
        foreach (var area in new[] { new PixelRect(0, 0, 1024, 1024), new PixelRect(496, 496, 32, 32) })
        {
            var start = Stopwatch.GetTimestamp();
            var pixels = window.CaptureLiveryPaint(highResolution, large, null, 1024, 1024, previewArea: area);
            Assert.Equal(area.Width * area.Height * 4, pixels.Length);
            var time = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            metrics.Add(FormattableString.Invariant($"Atlas natif 4096 · tampon 1024;{time:F1};;{area.Width};{area.Height}"));
        }
        File.WriteAllLines(Path.Combine(output, "mesures.csv"), metrics);

        await (Task)Call("OpenOdlProjectAsync", Path.Combine(output, "Porsche-sans-modele.odl"))!;
        Assert.Equal("lmu", document.Livery!.Game);
        Assert.Null(document.Livery.Model);
        Assert.Null(Field("_liveryMesh"));
        Assert.True(viewport.IsEffectivelyVisible);
        Call("SetRasterTool", RasterTool.Brush);
        Capture("05-uv-simulateur-sans-modele");

        async Task Stroke(string label, RasterTool tool, string ink)
        {
            Call("SetRasterTool", tool);
            typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(32, .8, 1, .75, .12, 1, 42, true));
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse(ink));
            await Layout();
            var previous = Preview().RouteFrame;
            var started = Stopwatch.GetTimestamp();
            PointerDrag(viewport.InteractionSurface, At(uvHit), At(uvHit + new Vector2(.014f, .006f)));
            await Measure(label, previous, started);
        }

        async Task Measure(string label, LiveryFrame? previous, long started)
        {
            await Until(() => Preview().LastTextureUpdate.Timestamp >= started
                && Preview().RouteFrame is { } frame && !ReferenceEquals(frame, previous));
            var update = Preview().LastTextureUpdate;
            Assert.True(update.Area.Width > 0);
            if (label is "Pinceau" or "Aérographe") Assert.True(update.Area.Width < 1024 || update.Area.Height < 1024);
            metrics.Add(FormattableString.Invariant($"{label};{update.Duration.TotalMilliseconds:F1};{Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1};{update.Area.Width};{update.Area.Height}"));
        }
        Point At(Vector2 uv)
        {
            var page = document.PageBounds;
            var point = viewport.ViewportState.WorldToScreen(new(page.MinX + uv.X * page.Width, page.MinY + uv.Y * page.Height));
            return viewport.InteractionSurface.TranslatePoint(point, window)!.Value;
        }
        void PointerDrag(Control control, Point from, Point to, KeyModifiers modifiers = KeyModifiers.None)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            control.RaiseEvent(new PointerPressedEventArgs(control, mouse, window, from, 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), modifiers));
            if (from != to)
                control.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, control, mouse, window, to, 2,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
            if (control is GridSplitter) window.UpdateLayout();
            control.RaiseEvent(new PointerReleasedEventArgs(control, mouse, window, to, 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), modifiers, MouseButton.Left));
        }
        void Click(string text)
        {
            window.UpdateLayout();
            var button = window.GetVisualDescendants().OfType<Button>().LastOrDefault(candidate => candidate.IsEffectivelyVisible && Equals(candidate.Content, text));
            if (button == null)
            {
                var views = window.GetVisualDescendants().OfType<Button>().Single(candidate => Equals(candidate.Content, "Vues"));
                var menu = (Flyout)views.Flyout!;
                menu.ShowAt(views);
                button = ((Control)menu.Content!).GetLogicalDescendants().OfType<Button>().Single(candidate => Equals(candidate.Content, text));
            }
            typeof(Button).GetMethod("OnClick", flags)!.Invoke(button, null);
        }
        void CheckUvFit()
        {
            var page = document.PageBounds;
            var start = viewport.ViewportState.WorldToScreen(new(page.MinX, page.MinY));
            var end = viewport.ViewportState.WorldToScreen(new(page.MaxX, page.MaxY));
            Assert.True(start.X >= -1 && start.Y >= -1 && end.X <= viewport.InteractionSurface.Bounds.Width + 1
                && end.Y <= viewport.InteractionSurface.Bounds.Height + 1, $"{start} — {end} / {viewport.InteractionSurface.Bounds}");
        }
        ComboBox Choice(string item) => window.GetVisualDescendants().OfType<ComboBox>()
            .First(combo => combo.Items.Any(value => value?.ToString() == item));
        LiveryPreviewControl Preview() => window.GetVisualDescendants().OfType<LiveryPreviewControl>().Single(control => control.IsEffectivelyVisible);
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        async Task Until(Func<bool> ready)
        {
            for (var i = 0; i < 400; i++)
            {
                if (ready()) return;
                await Task.Delay(50);
            }
            throw new InvalidOperationException(string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(item => item.IsEffectivelyVisible).Select(item => item.Text)));
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height), new Avalonia.Vector(96, 96));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private sealed class MixedEdit(string name, Action apply, Action undo) : Core.ICommand
    {
        public string Name => name;
        public void Execute() => apply();
        public void Undo() => undo();
    }
}
