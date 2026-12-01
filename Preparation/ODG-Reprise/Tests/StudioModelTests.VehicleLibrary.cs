// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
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
using Xunit;
using Point = Avalonia.Point;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunVehicleLibrary(MainWindow window, string output)
    {
        if (Environment.GetEnvironmentVariable("ODL_VEHICLES_DOWNLOAD_RECIPE") == "1")
        {
            const string box = "https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/main/Models/Box/glTF-Binary/Box.glb";
            var fingerprint = WorkshopAsset.Read(Path.Combine(output, "Cesium-Box-reference.glb"), "Cesium, CC BY 4.0").Sha256;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                VehicleModelDownload.GetAsync(box, new string('0', 64), "Cesium, CC BY 4.0", timeout.Token));
            var downloaded = await VehicleModelDownload.GetAsync(box, fingerprint, "Cesium, CC BY 4.0", timeout.Token);
            Assert.True(downloaded.Matches());
            Assert.Single(StudioModel.Read(downloaded.Path).Materials);
        }
        var catalog = new WorkshopCatalog();
        var officialPsd = Path.Combine(output, "Template_GTE_PorscheRSR.psd");
        var porscheGuide = NativeWorkshopPsd.Prepare(WorkshopCatalog.PorscheRsr, officialPsd);
        var actualGuide = LiveryTextures.ReadPng(porscheGuide.Guide);
        Assert.Equal((4096, 4096), (actualGuide.Width, actualGuide.Height));

        var path = Path.Combine(output, "CarConcept-validation.glb");
        StudioModel.VerifySelfContainedGlb(path);
        var source = StudioModel.Read(path);
        var material = source.PreferredBodyMaterial()!.Value;
        var mesh = source.Mesh(2, material);
        var binding = new LiveryModel(Path.GetFileName(path), mesh.Sha256, true, 2, material);
        var design = MainWindow.BuildStudioModelDocument(mesh, binding, 1024, 1024);
        design.Title = "Car Concept · validation du catalogue";
        design.Livery = design.Livery! with { Game = "lmu", Vehicle = "car-concept-qualification", VehicleClass = "Qualification" };
        var fixture = design.Livery;
        var package = source.Package();
        catalog.SavePreparedModel(fixture, package, WorkshopAsset.Read(path, "Khronos Car Concept · CC BY 4.0"));
        var record = Assert.IsType<PreparedVehicleModel>(catalog.FindPreparedModel(fixture));
        Assert.Null(catalog.FindPreparedModel(fixture with { GuideHash = actualGuide.ContentKey, Width = 4096, Height = 4096,
            Vehicle = WorkshopCatalog.PorscheRsr.Id, VehicleClass = WorkshopCatalog.PorscheRsr.Category }));
        Assert.Null(catalog.FindPreparedModel(fixture with { Game = "iracing" }));
        Assert.Null(catalog.FindPreparedModel(fixture with { Width = 4096 }));
        Assert.Null(catalog.FindPreparedModel(fixture with { GuideHash = actualGuide.ContentKey }));
        File.Move(path, path + ".origin");
        try
        {
            design.Livery = fixture with { Model = null };
            var project = Path.Combine(output, "CarConcept-sans-association.odl");
            using (var stream = File.Create(project)) OdlArchive.Write(stream, OdlGraphMapper.Capture(design));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            window.Width = 1540;
            window.Height = 970;
            ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
            await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!.Invoke(window, [project])!;
            var document = (Document)((MainWindowViewModel)typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!).Document;
            var view = await Until(() => typeof(MainWindow).GetField("_activeWorkshop3d", flags)!.GetValue(window) as LiveryPreviewControl);
            Assert.Equal(binding, document.Livery!.Model);
            Assert.NotNull(document.PortableModel);
            window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "Atelier mixte 2D/3D"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            typeof(MainWindow).GetMethod("SetRasterTool", flags)!.Invoke(window, [RasterTool.Brush]);
            var paintMenu = await Until(() => window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => Equals(button.Content, "Peinture 3D")));
            var settings = (Control)((Flyout)paintMenu.Flyout!).Content!;
            settings.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Peindre sur la carrosserie")).IsChecked = true;
            view.SetView(MathF.PI, -MathF.PI / 2);
            view.WarmSurfacePicking();
            await Until(() => view.SurfaceRayFrame()?.Hit);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var (_, width, height, at) = view.SurfaceRayFrame()!.Value;
            var coverage = RasterUvCoverage.Load(document, document.Livery, mesh, 1024, 1024)!;
            var hood = Enumerable.Range(1, 39).SelectMany(y => Enumerable.Range(1, 39)
                    .Select(x => new Point(x * width / 40d, y * height / 40d)))
                .First(p => OnHood(p) && OnHood(p + new Vector(8, 2)));
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#2DD5EE"));
            using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
            {
                var start = view.TranslatePoint(hood, window)!.Value;
                var end = view.TranslatePoint(hood + new Vector(8, 2), window)!.Value;
                view.RaiseEvent(new PointerPressedEventArgs(view, mouse, window, start, 1,
                    new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
                view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, mouse, window, end, 2,
                    new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
                view.RaiseEvent(new PointerReleasedEventArgs(view, mouse, window, end, 3,
                    new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            }
            Assert.Contains(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id) && layer.Shapes.Count > 0);
            view.SetView(MathF.PI + .65f, -.32f);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            CaptureNativeClient(window, Path.Combine(output, "CarConcept-validation-technique.png"));
            using (var stream = File.Create(Path.Combine(output, "CarConcept-reutilise.odl")))
                OdlArchive.Write(stream, OdlGraphMapper.Capture(document));
            var stored = Path.Combine(CandidatePaths.DataDirectory, "vehicle-models", record.PackageHash + ".odx");
            using (var stream = File.Open(stored, FileMode.Open, FileAccess.ReadWrite))
            {
                var previous = stream.ReadByte();
                stream.Position = 0;
                stream.WriteByte((byte)(previous ^ 1));
            }
            Assert.Throws<InvalidDataException>(() => catalog.LoadPreparedModel(record));

            bool OnHood(Point point) => at(new((float)point.X, (float)point.Y)) is { Uv: { } uv } hit
                && hit.Surface.StartsWith("BodyHood", StringComparison.Ordinal)
                && !coverage.IsShared((int)(uv.X * 1024), (int)(uv.Y * 1024));
        }
        finally { File.Move(path + ".origin", path); }
    }
}
