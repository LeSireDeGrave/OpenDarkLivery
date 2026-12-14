using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class LiveryGuideNativeTests
{
    [Fact]
    public async Task V1029NativeEditPreviewPreflightAndDelivery()
    {
        var output = Environment.GetEnvironmentVariable("ODL_029_NATIVE");
        var source = Environment.GetEnvironmentVariable("ODL_029_SOURCE");
        if (!OperatingSystem.IsWindows() || output == null || source == null) return;
        Directory.CreateDirectory(output);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "app-state"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Recipe(lifetime.MainWindow as MainWindow ?? throw new IOException("Atelier absent.")); }
                    catch (Exception error) { done.TrySetException(error); }
                    finally { lifetime.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception failure) { done.TrySetException(failure); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(4));

        async Task Recipe(MainWindow window)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
            window.WindowState = WindowState.Normal;
            window.Width = 1440;
            window.Height = 1000;
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            var path = Path.Combine(output, "Recette-029.odl");
            var model = typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!;
            var document = (Document)model.GetType().GetProperty("Document", flags | BindingFlags.Public)!.GetValue(model)!;
            var rally = Path.GetExtension(source).Equals(".png", StringComparison.OrdinalIgnoreCase);
            if (rally)
            {
                var img = LiveryTextures.ReadPng(source);
                const double mm = 25.4 / 96;
                document.Title = "Recette Peugeot 306 II Maxi";
                document.PageBounds = new(0, 0, img.Width * mm, img.Height * mm);
                var guide = new Layer("Guide officiel Peugeot 306 II Maxi") { IsLocked = true };
                guide.AddShape(new ImageShape(img, new(document.PageBounds.CenterX, document.PageBounds.CenterY)) { IsLocked = true });
                document.AddLayer(guide);
                document.Livery = new("acr", "Peugeot306IIMaxi", "Kit Car", "Peugeot306IIMaxi_Body", img.Width, img.Height,
                    guide.Id, null, null, true, [], null, [], img.ContentKey, null, null, BaseColor: "#2139AC");
                await new OdlFileStore().SaveAsync(path, OdlGraphMapper.Capture(document), null, CancellationToken.None);
                document.History.MarkSavePoint();
            }
            else File.Copy(source, path, overwrite: true);
            await (Task)Call("OpenOdlProjectAsync", path)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            await Layout();
            var initial = document.Livery!;
            Assert.Equal(rally ? "acr" : "lmu", initial.Game);
            if (!rally && Path.GetFileName(source).StartsWith("Porsche", StringComparison.OrdinalIgnoreCase))
                Assert.NotNull(document.LayeredSource);
            var bounds = document.PageBounds;
            var art = new Layer("Décoration de recette 029");
            var rectangle = new RectangleShape(At(.42, .48), bounds.Width * .3, bounds.Height * .075);
            rectangle.VisualStyle.FillEnabled = true;
            rectangle.VisualStyle.FillColor = VectorColor.Parse("#FFBA18");
            art.AddShape(rectangle);
            art.AddShape(new TextShape(At(.49, .5), "029", TextShape.DefaultFontFamily, 100));
            var badge = new byte[] { 255, 255, 255, 255, 10, 22, 90, 255, 10, 22, 90, 255, 255, 255, 255, 255 };
            art.AddShape(new ImageShape(ImagePixels.FromRgba(2, 2, badge, 4, 4), At(.53, .59)) { Name = "Logo de recette" });
            document.AddLayer(art);
            document.NotifyModified();
            await Layout();
            // The test renderer and the large imported document must not compete for the save budget.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
            await (Task)Call("OpenOdlProjectAsync", path)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            await Layout();
            Assert.Equal(3, document.Layers.Single(layer => layer.Name == art.Name).Shapes.Count);
            Assert.Equal(initial.Vehicle, document.Livery!.Vehicle);
            Capture(window, "01-creation");
            using (var input = File.OpenRead(path))
                Assert.Equal(document.LayeredSource == null ? 3 : 4, OdlArchive.Read(input).SchemaVersion);
            var profile = LiveryGames.Get(document.Livery);
            var project = document.Livery;
            await Press(window, Button(window, "Préflight"));
            var dialog = Assert.Single(window.OwnedWindows, child => child.IsVisible);
            Assert.Contains("Prêt à exporter", Labels(dialog));
            Capture(dialog, "02-preflight");
            dialog.Close();
            await Layout();
            var arguments = new object?[] { document, project, profile, null, null, null };
            Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", arguments)));
            var paint = Assert.IsType<byte[]>(arguments[4]);
            var regions = (ImagePixels?)arguments[5];
            var files = profile.Encode(project, paint, regions);
            var export = LiveryDelivery.Export(output, files, "Paquet");
            LiveryDelivery.VerifyExport(export, files);
            await Press(window, Button(window, "Texture finale"));
            Capture(window, "03-export-final");
            var preview = Assert.IsType<Bitmap>(typeof(MainWindow).GetField("_finalExportBitmap", flags)!.GetValue(window));
            using var buffer = new MemoryStream();
            preview.Save(buffer, PngBitmapEncoderOptions.Default);
            var visible = LiveryTextures.ReadRenderedPng(buffer.ToArray());
            if (rally)
            {
                using var dds = new ImageMagick.MagickImage(files["body_livery_albedo.dds"], ImageMagick.MagickFormat.Dds);
                var decoded = LiveryTextures.ReadRenderedPng(dds.ToByteArray(ImageMagick.MagickFormat.Png32));
                CompareVisible(visible, decoded);
                var game = Directory.CreateDirectory(Path.Combine(output, "Peugeot306IIMaxiKitCar")).FullName;
                var fresh = RallyDelivery.Inspect(game, document.OdlId, project.Vehicle);
                RallyDelivery.Install(game, fresh, files);
                var previous = RallyDelivery.Inspect(game, document.OdlId, project.Vehicle);
                var updated = profile.Encode(project with { BaseColor = "#861342" }, paint, null);
                var receipt = Assert.IsType<string>(RallyDelivery.Install(game, previous, updated));
                LiveryDelivery.VerifyExport(fresh.Path, updated);
                RallyDelivery.Restore(previous, receipt);
                LiveryDelivery.VerifyExport(fresh.Path, files);
            }
            else
            {
                Assert.True(visible.Rgba.SequenceEqual(LiveryTextures.ReadTga(Path.Combine(export, "customskin.tga")).Rgba));
                Assert.True(regions!.Rgba.SequenceEqual(LiveryTextures.ReadTga(Path.Combine(export, "customskin_region.tga")).Rgba));
                var isolated = Directory.CreateDirectory(Path.Combine(output, "Liveries")).FullName;
                foreach (var name in files.Keys) File.WriteAllBytes(Path.Combine(isolated, name), [7, 8, 9]);
                LiveryGuideTransfer.VerifyIsolated(project, profile, null, isolated, document.OdlId, document.Title, files);
                foreach (var name in files.Keys) Assert.Equal(new byte[] { 7, 8, 9 }, File.ReadAllBytes(Path.Combine(isolated, name)));
            }

            Point At(double x, double y) => new(bounds.MinX + x * bounds.Width, bounds.MinY + y * bounds.Height);
            object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, args);
        }

        void Capture(Window window, string name)
        {
            window.UpdateLayout();
            var scale = window.RenderScaling;
            using var frame = new RenderTargetBitmap(new((int)Math.Ceiling(window.ClientSize.Width * scale),
                (int)Math.Ceiling(window.ClientSize.Height * scale)), new Vector(96 * scale, 96 * scale));
            frame.Render(window);
            frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private static void CompareVisible(ImagePixels display, ImagePixels source)
    {
        Assert.Equal((source.Width, source.Height), (display.Width, display.Height));
        var a = source.Rgba;
        var b = display.Rgba;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (a[i + 3] != b[i + 3]) throw new IOException($"Alpha différent au pixel {i / 4}.");
            for (var channel = 0; channel < 3; channel++)
                if (Math.Abs((a[i + channel] * a[i + 3] + 127) / 255 - (b[i + channel] * b[i + 3] + 127) / 255) > 1)
                    throw new IOException($"Couleur composée différente au pixel {i / 4}.");
        }
    }
}
