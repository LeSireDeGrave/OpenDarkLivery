// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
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

namespace OpenDarkLivery.Candidate.Tests;

public sealed class StudioModelTests
{
    [Fact]
    public void ObjMtlRoundTripKeepsGeometryAndReportsUnaffiliatedUvs()
    {
        var root = TestOutput.WorkDirectory("studio-3d-roundtrip");
        var obj = Path.Combine(root, "scene.obj");
        var texture = LiveryTextures.EncodePng(2, 1, [255, 66, 0, 100, 19, 255, 190, 255]);
        File.WriteAllBytes(Path.Combine(root, "a b.png"), texture);
        File.WriteAllText(Path.Combine(root, "source.mtl"), """
            newmtl Body paint
            Kd 0.6 0.7 0.8
            d 0.8
            Pm 0.4
            Pr 0.3
            map_Kd a b.png
            """);
        File.WriteAllText(obj, """
            mtllib source.mtl
            o Car
            g Bonnet
            v 2 0 0
            v 6 0 0
            v 6 3 0
            v 2 3 0
            vt 0 0
            vt 1 0
            vt 1 1
            vt 0 1
            vn 0 0 1
            usemtl Body paint
            f -4/-4/1 -3/-3/1 -2/-2/1 -1/-1/1
            g WithoutUVs
            f 1//1 2//1 3//1
            """);
        var source = StudioModel.Read(obj);
        var guide = source.Mesh(0, 0);
        Assert.Equal(3, guide.Faces.Length);
        Assert.Equal(new ModelAtlasAnalysis(2, 1, 1, false), StudioModelAtlas.Analyze(guide));
        Assert.Equal(.4f, source.Materials[0].Metallic);
        Assert.Equal("BLEND", source.Materials[0].Alpha);
        Assert.NotEqual(guide.Sha256, source.Mesh(0, 0, false).Sha256);
        Assert.True(source.Mesh(0, null).HasActiveUvs);
        foreach (var name in new[] { "scene-odl.obj", "scene-odl.glb", "scene-odl.gltf" })
        {
            var files = source.Export(name, 0, 0, texture);
            var output = Path.Combine(root, name);
            MainWindow.WriteStudioModelFiles(output, files);
            var reopened = StudioModel.Read(output);
            var mesh = reopened.Mesh(0, null);
            Assert.Equal(3, mesh.Faces.Length);
            Assert.Equal(2, mesh.Faces.Count(face => face.ActiveUv));
            Assert.Contains(reopened.Materials, x => x is { Metallic: .4f, Roughness: .3f, Alpha: "BLEND" });
            Assert.Contains(reopened.Images, image => image.Bytes.SequenceEqual(texture));
            Assert.All(mesh.Faces, face => Assert.True(face.A.Normal >= 0));
            Assert.Contains(mesh.Faces, face => face.Surface == "Bonnet");
            if (name.EndsWith(".glb")) Assert.Single(files);
        }
        File.AppendAllText(Path.Combine(root, "source.mtl"), "\n# update\n");
        Assert.NotEqual(source.Sha256, StudioModel.Read(obj).Sha256);
    }

    [Fact]
    public void MissingUvsAreViewableAndOverlapIsReported()
    {
        var root = TestOutput.WorkDirectory("studio-3d-coverage");
        var path = Path.Combine(root, "coverage.obj");
        File.WriteAllText(path, """
            v 0 0 0
            v 1 0 0
            v 0 1 0
            f 1 2 3
            """);
        var mesh = StudioModel.Read(path).Mesh(0, null);
        Assert.False(mesh.HasActiveUvs);
        Assert.Contains(mesh.Source!.Warnings, word => word.Contains("dépliez", StringComparison.OrdinalIgnoreCase));
        var frame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [], new(0, 0, 3.1f, Vector2.Zero),
            LiveryPreviewMode.Paint, 128, 128, default);
        Assert.Contains(0, frame.FaceIndices);
        File.AppendAllText(path, """

            vt .12 .12
            vt .7 .12
            vt .12 .78
            o test one
            f 1/1 2/2 3/3
            o test two
            f 1/1 2/2 3/3
            """);
        mesh = StudioModel.Read(path).Mesh(0, null);
        Assert.True(StudioModelAtlas.Analyze(mesh).Overlapping);
        Assert.Contains(StudioModelAtlas.Guide(mesh, 128, 128).Rgba.ToArray(), b => b != 0);
    }

    [Fact]
    public async Task BlenderCarInNativeWindowsStudio()
    {
        var output = Environment.GetEnvironmentVariable("ODL_3D_RECIPE");
        if (!OperatingSystem.IsWindows() || output == null) return;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Run((MainWindow)lifetime.MainWindow!, output); }
                    catch (Exception error) { finished.TrySetException(error); }
                    finally { lifetime.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromMinutes(5));
    }

    private static async Task Run(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1540;
        window.Height = 970;
        var rawPath = Path.Combine(output, "CarConcept-Blender.glb");
        var projectPath = Path.Combine(output, "CarConcept-47.odl");
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(projectPath);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        await Layout();
        Assert.Contains(window.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, "Créer depuis un modèle 3D"));
        Assert.False(window.FindControl<Control>("MainMenu")!.IsVisible);

        var source = StudioModel.Read(rawPath);
        var other = StudioModel.Read(Path.Combine(output, "CarConcept-Blender.gltf"));
        Assert.Equal(source.Mesh(2, null).Faces.Length, other.Mesh(2, null).Faces.Length);
        Assert.Contains(2, source.UvSets);
        await (Task)Call("ShowStudioModel", rawPath, null, null)!;
        await Layout();
        Assert.True(window.FindControl<Control>("MainMenu")!.IsVisible);
        var combos = window.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ToArray();
        var byMaterial = combos.Single(c => c.Items.Any(i => i?.ToString() == "Paint 1 Carmine"));
        byMaterial.SelectedItem = byMaterial.Items.Single(i => i?.ToString() == "Paint 1 Carmine");
        combos.Single(c => c.Items.Contains("TEXCOORD_2")).SelectedItem = "TEXCOORD_2";
        window.GetLogicalDescendants().OfType<CheckBox>().Single(box => box.Content?.ToString()?.StartsWith("Je suis autorisé") == true).IsChecked = true;
        var create = window.GetLogicalDescendants().OfType<Button>().Single(b =>
            Equals(b.Content, "Générer le template et ouvrir le Studio"));
        await Until(() => create.IsEnabled);
        Capture("01-import-et-analyse");
        Click(create);
        var document = (Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        await Until(() => document.Livery?.Game == "studio3d");
        await Layout();
        var initial = document.Livery!;
        var mesh = Assert.IsType<LiveryObjMesh>(Field("_liveryMesh"));
        var analysis = StudioModelAtlas.Analyze(mesh);
        Assert.True(analysis.Triangles > 1_000);
        Assert.True(analysis.Islands > 4);
        Assert.True(analysis.Overlapping);
        Assert.Contains("Mirror", analysis.FirstOverlap);
        var key = UvProfileKey.For(initial, (1024, 1024));
        var profile = WorkshopUvProfile.Read(WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, key), key);
        Assert.Contains(profile.Entries, x => x.Name.Contains("BodyHood"));
        Assert.DoesNotContain(profile.Entries, x => x.Role == UvEntryRole.Paintable);
        profile.Write(Path.Combine(output, "CarConcept-47.odluv"));

        Call("SetWorkshopLayout", 0);
        await Layout();
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        viewport.FitWorldBounds(document.PageBounds);
        await Layout();
        Capture("02-guide-uv");
        Call("ApplyBasePaint", document, initial, PaintMask.Free(initial), VectorColor.Parse("#2DB2B1"));
        var project = document.Livery!;
        var area = profile.Entries.First(entry => entry.Name.Contains("BodyHood"));
        var mask = area.Mask.Decode();
        var hoodLookup = RasterUvCoverage.Load(document, initial, mesh, 1024, 1024)!;
        var position = Enumerable.Range(0, mask.Length)
            .Where(i => i % area.Mask.Width > 7 && (i % area.Mask.Width) < area.Mask.Width - 8
                && i / area.Mask.Width > 7 && (i / area.Mask.Width) < area.Mask.Height - 8
                && mask[i] != 0 && mask[i - 7] != 0 && mask[i + 7] != 0
                && mask[i - 7 * area.Mask.Width] != 0 && mask[i + 7 * area.Mask.Width] != 0)
            .OrderBy(i => Math.Abs(i % area.Mask.Width - area.Mask.Width / 2)
                + Math.Abs(i / area.Mask.Width - area.Mask.Height / 2)).First(i =>
                hoodLookup.At(area.Mask.X + i % area.Mask.Width, area.Mask.Y + i / area.Mask.Width, initial).Selection != null);
        var u = (area.Mask.X + position % area.Mask.Width + .5) / 1024d;
        var v = (area.Mask.Y + position / area.Mask.Width + .5) / 1024d;
        var stage = viewport.InteractionSurface;
        var page = document.PageBounds;
        Core.Point At(double x, double y) => new(page.Width * x, page.Height * y);
        Call("SetRasterTool", RasterTool.Island);
        Gesture((u, v), (u, v));
        Assert.IsType<PixelSelection>(Field("_pixelSelection"));
        ClickVisible("Pinceau");
        SetBrush(32, "#ED9B36");
        Gesture((u - .023, v + .021), (u + .025, v + .021));
        var brush = Assert.Single(document.Layers, layer => document.Livery!.IsRasterLayer(layer.Id));
        Assert.NotEmpty(brush.Shapes);
        ClickVisible("+ Raster");
        ClickVisible("Aérographe");
        SetBrush(40, "#173454");
        Gesture((u - .024, v - .019), (u + .023, v - .019));
        Assert.Equal(2, document.Layers.Count(layer => document.Livery!.IsRasterLayer(layer.Id) && layer.Shapes.Count > 0));
        Call("SetRasterTool", RasterTool.None);
        var decoration = document.Layers.Single(layer => layer.Name == "Décoration");
        var topFrame = LiveryPreviewRenderer.Render(mesh, null, 0, 0, [],
            new(MathF.PI, -MathF.PI / 2, 2.05f, Vector2.Zero), LiveryPreviewMode.Islands, 420, 420, default);
        var hoodPixels = Enumerable.Range(0, topFrame.FaceIndices.Length).Where(i =>
            topFrame.FaceIndices[i] >= 0 && mesh.Faces[topFrame.FaceIndices[i]] is { Surface: "BodyHood", ActiveUv: true }).ToArray();
        var middle = hoodPixels.Average(i => i / topFrame.Width);
        var badgeIndex = hoodPixels.OrderBy(i => Math.Abs(i % topFrame.Width - topFrame.Width / 2)
            + Math.Abs(i / topFrame.Width - middle) * .65).First(i =>
        {
            var loc = topFrame.Uvs[i] * 1024;
            var dx = topFrame.Uvs[i + 2] - topFrame.Uvs[i - 2];
            return dx.Length() is > .0001f and < .03f
                && new[] { -24, 0, 24 }.All(x => new[] { -24, 0, 24 }.All(y =>
                    InHood((int)loc.X + x, (int)loc.Y + y)));
        });
        var badge = topFrame.Uvs[badgeIndex];
        var axis = topFrame.Uvs[badgeIndex + 2] - topFrame.Uvs[badgeIndex - 2];
        var spin = Math.Atan2(axis.Y, axis.X) * 180 / Math.PI;
        var motif = new RectangleShape(At(badge.X, badge.Y), page.Width * .043, page.Height * .032) { CornerRadius = page.Width * .005 };
        motif.RotationDegrees = spin;
        motif.VisualStyle.FillEnabled = true;
        motif.VisualStyle.FillColor = VectorColor.Parse("#F5EDCE");
        motif.VisualStyle.Stroke.IsEnabled = false;
        decoration.AddShape(motif);
        var number = new TextShape(At(badge.X, badge.Y), "47", TextShape.DefaultFontFamily, 36);
        number.RotationDegrees = spin;
        number.VisualStyle.FillEnabled = true;
        number.VisualStyle.FillColor = VectorColor.Parse("#122840");
        decoration.AddShape(number);
        Call("RedrawShapes");
        await Layout();
        Capture("03-livree-2d");
        Call("SetWorkshopLayout", 1);
        await Layout();
        ClickVisible("Trois-quarts");
        await Until(() => Preview()?.RouteFrame is { } frame && Painted(frame));
        ZoomPreview();
        await Until(() => Preview()?.RouteFrame is { } frame && Painted(frame) && frame.Camera.Distance < 2);
        var firstCamera = Preview()!.RouteFrame!.Camera;
        Capture("04-apercu-3d");
        ClickVisible("Droite");
        await Until(() => Preview()?.RouteFrame is { } frame && frame.Camera != firstCamera && Painted(frame));
        Capture("05-inspection-cote");
        Assert.True(await (Task<bool>)Call("SaveDocumentAsync", true)!);

        // Force an actual source-file reload and check the atlas binding survives the .odl round trip.
        typeof(MainWindow).GetField("_liveryMesh", flags)!.SetValue(window, null);
        await (Task)Call("OpenOdlProjectAsync", projectPath)!;
        await Until(() => Field("_liveryMesh") is LiveryObjMesh restored && ReferenceEquals(restored.Source, mesh.Source) == false);
        project = document.Livery!;
        Assert.Equal(initial.Model, project.Model);
        Assert.Contains(document.Layers.SelectMany(layer => layer.Shapes), shape => shape is TextShape { Content: "47" });
        Assert.NotNull(BasePaint.Pixels(document, project));
        var rgba = window.CaptureLiveryPaint(document, project, null, 1024, 1024, applyUvPadding: false);
        var png = LiveryTextures.EncodePng(1024, 1024, rgba);
        File.WriteAllBytes(Path.Combine(output, "CarConcept-47-texture.png"), png);
        var exportDirectory = Path.Combine(output, "Exports");
        Directory.CreateDirectory(exportDirectory);
        foreach (var name in new[] { "CarConcept-47.obj", "CarConcept-47.glb", "CarConcept-47.gltf" })
        {
            var dir = Path.Combine(exportDirectory, Path.GetExtension(name)[1..].ToUpperInvariant());
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            await window.ExportStudioModelToPath(document, project, (LiveryObjMesh)Field("_liveryMesh")!, null, path);
            var check = StudioModel.Read(path);
            Assert.Contains(check.Images, image => image.Bytes.SequenceEqual(png));
            Assert.Equal(mesh.Faces.Length, check.Mesh(0, null).Faces.Length);
        }
        File.WriteAllText(Path.Combine(output, "mesures-odl.txt"),
            $"Faces 3D {mesh.Faces.Length}\nTriangles UV {analysis.Triangles}\nÎlots UV {analysis.Islands}\nSurfaces UV {analysis.Surfaces}\n"
            + $"Cartes UV {string.Join(", ", source.UvSets)}\nSélections .odluv {profile.Entries.Length}\nMatériaux source {source.Materials.Count}\n"
            + $"Premier chevauchement détecté {analysis.FirstOverlap}");
        await (Task)Call("ShowStudioModel", rawPath, document, project)!;
        await Layout();
        var bindingOptions = window.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ToArray();
        var bindingMaterial = bindingOptions.Single(c => c.Items.Any(item => item?.ToString() == "Paint 1 Carmine"));
        bindingMaterial.SelectedItem = bindingMaterial.Items.Single(item => item?.ToString() == "Paint 1 Carmine");
        bindingOptions.Single(c => c.Items.Contains("TEXCOORD_2")).SelectedItem = "TEXCOORD_2";
        var permissions = window.GetLogicalDescendants().OfType<CheckBox>().ToArray();
        permissions.Single(box => box.Content?.ToString()?.StartsWith("Je suis autorisé") == true).IsChecked = true;
        var associate = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Associer et ouvrir en 3D"));
        await Until(() => associate.IsEnabled);
        Capture("07-association-sur-livree");
        Click(associate);
        await Until(() => document.Livery?.Model is { UvConfirmed: false });
        Assert.False(((LiveryObjMesh)Field("_liveryMesh")!).HasActiveUvs);
        Assert.Equal(project.Paint, document.Livery!.Paint);

        bool InHood(int x, int y)
        {
            x -= area.Mask.X;
            y -= area.Mask.Y;
            return (uint)x < area.Mask.Width && (uint)y < area.Mask.Height && mask[y * area.Mask.Width + x] != 0;
        }
        bool Painted(LiveryFrame frame) => frame.Pixels.Count(pixel =>
            ((pixel >> 8) & 255) > 85 && ((pixel >> 8) & 255) > ((pixel >> 16) & 255) * 1.65) > 1800;
        void ZoomPreview()
        {
            var preview = Preview()!;
            var center = preview.TranslatePoint(preview.Bounds.Center, window)!.Value;
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            preview.RaiseEvent(new PointerWheelEventArgs(preview, mouse, window, center, 5,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None, new Avalonia.Vector(0, 2)));
        }
        LiveryPreviewControl? Preview() => window.GetVisualDescendants().OfType<LiveryPreviewControl>().FirstOrDefault(c => c.IsEffectivelyVisible);
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        object? Call(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        void Click(Button b) => typeof(Button).GetMethod("OnClick", flags)!.Invoke(b, null);
        void ClickVisible(string name)
        {
            window.UpdateLayout();
            Click(window.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible
                && (Equals(b.Content, name) || AutomationProperties.GetName(b) == name)));
        }
        async Task Until(Func<bool> ready)
        {
            for (var i = 0; i < 250; i++)
            {
                if (ready()) return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException(string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>()
                .Where(item => item.IsEffectivelyVisible).Select(item => item.Text)));
        }
        void SetBrush(double size, string ink)
        {
            typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(size, .68, 1, .72, .12, 1, 42, true));
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, VectorColor.Parse(ink));
            Call("BuildRasterContext");
            window.UpdateLayout();
        }
        void Gesture((double X, double Y) from, (double X, double Y) to)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            Avalonia.Point Position((double X, double Y) p)
            {
                var world = At(p.X, p.Y);
                return stage.TranslatePoint(viewport.ViewportState.WorldToScreen(new(world.X, world.Y)), window)!.Value;
            }
            stage.RaiseEvent(new PointerPressedEventArgs(stage, mouse, window, Position(from), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            if (from != to) stage.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, stage, mouse, window, Position(to), 2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            stage.RaiseEvent(new PointerReleasedEventArgs(stage, mouse, window, Position(to), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        void Capture(string name)
        {
            window.UpdateLayout();
            var scaling = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scaling),
                (int)(window.ClientSize.Height * scaling)), new Avalonia.Vector(96 * scaling, 96 * scaling));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
