// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    private static async Task RunAutoMesh(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var sourcePath = Path.Combine(output, "Porsche-livree-originale.odl");
        var original = WorkshopAsset.Read(sourcePath, "Livrée de départ Porsche LMU");
        var official = WorkshopAsset.Read(Path.Combine(output, "Template_GTE_PorscheRSR.psd"), "Studio 397");
        var delivery = Path.Combine(output, "Porsche-911-RSR-19-AutoMesh.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(delivery);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.Width = 1540;
        window.Height = 970;
        window.WindowState = WindowState.Normal;
        await (Task)Call("OpenOdlProjectAsync", sourcePath)!;
        var document = (Document)((MainWindowViewModel)Member("_viewModel")!).Document;
        var project = document.Livery!;
        Assert.Null(project.Model);
        Assert.True(AutoMesh.Supports(project));
        var guide = LiveryTextures.ArtworkGuide(document, project)!;
        Assert.Equal((4096, 4096), (guide.Width, guide.Height));
        var layers = document.Layers.Select(layer => layer.Id).ToArray();
        var multiView = File.Exists(Path.Combine(output, "references.json"));
        var expectedFidelity = multiView ? AutoMeshFidelity.MultiView : AutoMeshFidelity.Parametric;
        if (multiView)
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            options.Converters.Add(new JsonStringEnumConverter());
            var input = JsonSerializer.Deserialize<AutoMeshMultiViewInput>(File.ReadAllText(Path.Combine(output, "references.json")), options)!;
            var result = Assert.IsType<AutoMeshBuild>(await window.GenerateAutoMeshAsync(document, project, AutoMesh.Porsche, input, output));
            Assert.Contains(result.MultiView!.Views, view => view.Holdout);
            Assert.Contains(result.MultiView.Views, view => !view.Holdout && view.RefinedIoU > view.InitialIoU);
            await File.WriteAllTextAsync(Path.Combine(output, "comparaison.json"), JsonSerializer.Serialize(result.MultiView,
                new JsonSerializerOptions { WriteIndented = true }));
            if (result.Envelope is { } envelope)
            {
                var envelopePath = Path.Combine(output,"Porsche-Enveloppe-Multivue.glb");
                await File.WriteAllBytesAsync(envelopePath,envelope);
                Assert.False(StudioModel.Read(envelopePath).Mesh(0,null).HasActiveUvs);
            }
        }
        else
        {
            var button = await Until(() => window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(item => Equals(item.Content, "Générer la Porsche 3D")));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var preview = await Until(() => Member("_activeWorkshop3d") as LiveryPreviewControl);
        var mesh = Assert.IsType<LiveryObjMesh>(Member("_liveryMesh"));
        Assert.True(mesh.HasActiveUvs);
        Assert.True(mesh.Faces.Length > 10_000);
        Assert.Contains(mesh.Faces, face => face.ActiveUv && face.Surface == "Capot");
        Assert.Contains(mesh.Faces, face => face.ActiveUv && face.Surface == "Aileron");
        Assert.Contains(mesh.Faces, face => !face.ActiveUv && face.Surface == "Bande de roulement");
        Assert.Equal(layers, document.Layers.Select(layer => layer.Id));
        Assert.Equal(project.GuideHash, document.Livery!.GuideHash);
        Assert.Equal(expectedFidelity, document.Livery.Model!.AutoMesh!.Fidelity);
        Assert.NotNull(document.PortableModel);
        Assert.True(original.Matches());
        Assert.True(official.Matches());
        await Until(() => preview.GpuMetrics is { FullUploads: > 0 } ? preview : null);
        preview.SetView(MathF.PI + .60f, -.26f);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var photo = (Task<byte[]>)Call("CaptureWorkshopPhoto", document, mesh, preview, null, 1600, 1000, false, false)!;
        await File.WriteAllBytesAsync(Path.Combine(output, "Porsche-AutoMesh-avant.png"), await photo);
        preview.SetView(MathF.PI + .6f + MathF.PI, -.24f);
        var rear = (Task<byte[]>)Call("CaptureWorkshopPhoto", document, mesh, preview, null, 1600, 1000, false, false)!;
        await File.WriteAllBytesAsync(Path.Combine(output, "Porsche-AutoMesh-arriere.png"), await rear);
        if (multiView)
        {
            foreach (var (name, yaw, pitch) in new (string, float, float)[] {
                ("face", MathF.PI, 0), ("dos", 0, 0), ("gauche", MathF.PI/2, 0),
                ("droite", -MathF.PI/2, 0), ("dessus", MathF.PI, -MathF.PI/2) })
            {
                preview.SetView(yaw, pitch);
                var view = (Task<byte[]>)Call("CaptureWorkshopPhoto", document, mesh, preview, null, 1600, 1000, false, false)!;
                await File.WriteAllBytesAsync(Path.Combine(output, $"Porsche-AutoMesh-{name}.png"), await view);
            }
        }
        preview.SetView(MathF.PI + .60f, -.26f);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        CaptureNativeClient(window, Path.Combine(output, "Porsche-AutoMesh-atelier.png"));

        Call("SetRasterTool", RasterTool.Brush);
        var paintMenu = (Control)((Flyout)window.GetVisualDescendants().OfType<Button>()
            .First(item => Equals(item.Content, "Peinture 3D")).Flyout!).Content!;
        paintMenu.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Content, "Peindre sur la carrosserie")).IsChecked = true;
        preview.SetView(MathF.PI, -MathF.PI / 2);
        preview.WarmSurfacePicking();
        await Until(() => preview.SurfaceRayFrame()?.Hit);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var (_, w, h, at) = preview.SurfaceRayFrame()!.Value;
        var coverage = RasterUvCoverage.Load(document, document.Livery, mesh, 4096, 4096)!;
        var hood = Enumerable.Range(1, 39).SelectMany(y => Enumerable.Range(1, 39).Select(x => new Point(x*w/40d,y*h/40d)))
            .First(p => Hood(p) && Hood(p+new Vector(5,2)));
        var before = document.History.UndoCount;
        typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse("#2DD5EE"));
        using (var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true))
        {
            var start = preview.TranslatePoint(hood, window)!.Value;
            var end = preview.TranslatePoint(hood + new Vector(5, 2), window)!.Value;
            preview.RaiseEvent(new PointerPressedEventArgs(preview, mouse, window, start, 1,
                new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            preview.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, preview, mouse, window, end, 2,
                new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            preview.RaiseEvent(new PointerReleasedEventArgs(preview, mouse, window, end, 3,
                new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        Assert.Equal(before + 1, document.History.UndoCount);
        document.History.Undo();
        Assert.Equal(layers, document.Layers.Select(layer => layer.Id));
        Call("StopRasterTool", false);
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);
        await window.ExportStudioModelToPath(document, document.Livery!, mesh, null, Path.Combine(output, "Porsche-AutoMesh.glb"));
        await window.ExportStudioModelToPath(document, document.Livery!, mesh, null, Path.Combine(output, "Porsche-AutoMesh.obj"));
        Assert.True(StudioModel.Read(Path.Combine(output, "Porsche-AutoMesh.glb")).Mesh(0, null).HasActiveUvs);
        Assert.True(StudioModel.Read(Path.Combine(output, "Porsche-AutoMesh.obj")).Mesh(0, null).HasActiveUvs);
        var calibration = Path.Combine(output, "calibration");
        Directory.CreateDirectory(calibration);
        var files = await Task.Run(() => AutoMeshCalibration.Target(document.Livery!));
        LiveryDelivery.VerifyExport(LiveryDelivery.Export(calibration, files), files);
        await (Task)Call("OpenOdlProjectAsync", delivery)!;
        Assert.Equal(expectedFidelity, document.Livery!.Model!.AutoMesh!.Fidelity);
        if (multiView)
        {
            var adapted = await Until(() => window.GetLogicalDescendants().OfType<Button>()
                .FirstOrDefault(item => Equals(item.Content,"Ajuster les raccords UV…")));
            Assert.NotNull(adapted);
            byte[]? extracted = null;
            var source = StudioModel.ReadBundle(document.PortableModel!,bytes => extracted = bytes);
            Assert.Equal(source.FileSha256,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(extracted!)));
        }
        await (Task)Call("OpenOdlProjectAsync", sourcePath)!;
        var reused = await Until(() => document.Livery?.Model);
        Assert.Equal(expectedFidelity, reused.AutoMesh!.Fidelity);
        Assert.Equal(layers, document.Layers.Select(layer => layer.Id));
        Assert.True(original.Matches());
        Assert.True(official.Matches());
        var evidence = new
        {
            Atlas = new { Width = guide.Width, Height = guide.Height },
            Triangles = mesh.Faces.Length,
            PaintedSurfaces = mesh.Faces.Where(face => face.ActiveUv).Select(face => face.Surface).Distinct().Order().ToArray(),
            PaintStrokeUndone = true,
            PreparedModelReused = true
        };
        await File.WriteAllTextAsync(Path.Combine(output, "recette.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        return;

        bool Hood(Point p) => at(new((float)p.X,(float)p.Y)) is { Uv: { } uv, Surface: "Capot" }
            && !coverage.IsShared((int)(uv.X * 4096), (int)(uv.Y * 4096));
        object? Call(string method, params object?[] parameters) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, parameters);
        object? Member(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(window);
    }
}
