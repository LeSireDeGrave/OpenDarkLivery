// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class LiveryGuideNativeTests
{
    [Fact]
    public async Task PorschePaintWorkshopWindows()
    {
        var output = Environment.GetEnvironmentVariable("ODL_PAINT_NATIVE");
        var source = Environment.GetEnvironmentVariable("ODL_PAINT_NATIVE_SOURCE");
        if (!OperatingSystem.IsWindows() || output == null || source == null) return;
        Directory.CreateDirectory(output);
        var file = Path.Combine(output, "Porsche-Peinture.odl");
        File.Copy(source, file, overwrite: true);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "state"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Recipe((MainWindow)lifetime.MainWindow!); }
                    catch (Exception error) { done.TrySetException(error); }
                    finally { lifetime.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(6));

        async Task Recipe(MainWindow window)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
            window.WindowState = WindowState.Normal;
            window.Width = 1440;
            window.Height = 960;
            window.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            var model = typeof(MainWindow).GetField("_viewModel", flags)!.GetValue(window)!;
            var document = (Document)model.GetType().GetProperty("Document", flags | BindingFlags.Public)!.GetValue(model)!;
            await (Task)Call("OpenOdlProjectAsync", file)!;
            await Layout();
            Assert.Equal(Environment.GetEnvironmentVariable("ODL_PAINT_NATIVE_GAME") ?? "lmu", document.Livery!.Game);
            await Press(window, Button(window, "UV seuls"));
            await Layout();
            Capture("01-uv-seul");
            await Press(window, Button(window, "Création"));
            if (document.Livery.Paint is { } existing)
                document.Layers.Single(item => item.Id == existing.Layer).IsLocked = false;
            Call("OpenPaintProperties");
            await Layout();
            Assert.DoesNotContain(window.OwnedWindows, owned => owned.Title == "Peinture de la voiture");
            await SetSwatch("Blanc");
            var maskPanel = window.GetVisualDescendants().OfType<Expander>().Single(panel =>
                Equals(panel.Header, "Masque de carrosserie"));
            maskPanel.IsExpanded = true;
            await Layout();
            await Press(window, Button(window, "Polygone · ajouter"));
            var surface = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single().InteractionSurface;
            var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
            var bounds = document.PageBounds;
            foreach (var (x, y) in new[] { (.25, .27), (.77, .27), (.77, .75), (.25, .75) }) CanvasClick(x, y);
            await Press(window, Button(window, "Ajouter la zone tracée"));
            Capture("02-masque-sur-canvas");
            await Press(window, Button(window, "Valider le masque"));
            var white = Assert.IsType<LiveryBasePaint>(document.Livery.Paint);
            Assert.Equal("#FFFFFF", white.Color);
            await SetSwatch("Rouge");
            Assert.Equal("#E03242", document.Livery!.Paint!.Color);
            Capture("03-peinture-rouge");
            await SetSwatch("Bleu");
            var blue = document.Livery!.Paint!;
            Assert.Equal("#215AE6", blue.Color);
            Assert.Equal(white.Layer, blue.Layer);
            var layer = document.Layers.Single(item => item.Id == white.Layer);
            await Press(window, Button(window, "Masquer"));
            Assert.False(layer.IsVisible);
            await Press(window, Button(window, "Afficher"));
            Assert.True(layer.IsVisible);
            var opacity = window.GetVisualDescendants().OfType<Slider>()
                .Single(input => AutomationProperties.GetName(input) == "Opacité de la peinture" && input.IsEffectivelyVisible);
            opacity.Value = 65;
            Assert.Equal(.65, Assert.IsType<ImageShape>(layer.Shapes.Single()).VisualStyle.Opacity);
            Assert.NotNull(BasePaint.Pixels(document, document.Livery));
            opacity.Value = 100;
            await Press(window, Button(window, "Pinceau de masque"));
            await Press(window, Button(window, "Gomme de masque"));
            CanvasClick(.51, .51);
            Assert.NotNull(typeof(MainWindow).GetField("_paintDraft", flags)!.GetValue(window));
            await Press(window, Button(window, "Valider le masque"));
            var edited = document.Livery!.Paint!;
            document.History.Undo();
            Assert.Equal(blue, document.Livery!.Paint);
            document.History.Redo();
            Assert.Equal(edited, document.Livery!.Paint);
            Assert.IsType<ImageShape>(layer.Shapes.Single());
            Assert.NotNull(BasePaint.Pixels(document, document.Livery));
            await Press(window, Button(window, "Dupliquer"));
            var copy = Assert.Single(document.Livery.PaintCopies!);
            Assert.NotEqual(edited.Layer, copy.Layer);
            var versions = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => AutomationProperties.GetName(box) == "Autres versions de la peinture");
            versions.SelectedIndex = 0;
            await Press(window, Button(window, "Activer"));
            Assert.Equal(copy, document.Livery!.Paint);
            Assert.False(layer.IsVisible);
            document.History.Undo();
            Assert.Equal(edited, document.Livery!.Paint);
            Assert.True(layer.IsVisible);

            var art = new Layer("Décoration recette peinture");
            var rectangle = new RectangleShape(new(bounds.CenterX, bounds.CenterY), bounds.Width / 4, bounds.Height / 20);
            rectangle.VisualStyle.FillEnabled = true;
            rectangle.VisualStyle.FillColor = VectorColor.Parse("#F1CA38");
            art.AddShape(rectangle);
            art.AddShape(new ImageShape(ImagePixels.FromRgba(2, 2, new byte[]
            {
                255,255,255,255, 0,0,255,255, 0,0,255,255, 255,255,255,255
            }, 4, 4), new(bounds.CenterX, bounds.CenterY)) { Name = "Logo de recette" });
            document.AddLayer(art);
            document.NotifyModified();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            Assert.True(await (Task<bool>)Call("SaveDocumentAsync", false)!);
            using (var input = File.OpenRead(file)) Assert.Equal(4, OdlArchive.Read(input).SchemaVersion);
            await (Task)Call("OpenOdlProjectAsync", file)!;
            window = WorkshopRecipe.Active(window);
            document = WorkshopRecipe.DocumentOf(window);
            await Layout();
            Assert.Equal(edited, document.Livery!.Paint);
            Assert.Equal(copy, Assert.Single(document.Livery.PaintCopies!));
            Assert.Equal(2, document.Layers.Single(item => item.Name == art.Name).Shapes.Count);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            await Press(window, Button(window, "Texture finale"));
            await Layout();
            Capture("04-export-final");
            var final = typeof(MainWindow).GetField("_finalExportBitmap", flags)!.GetValue(window) as Bitmap;
            Assert.True(final != null, Labels(window));
            if (document.Livery.Game == "lmu")
            {
                var project = document.Livery;
                var profile = LiveryGames.Get(project);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                object?[] args = [document, project, profile, null, null, null];
                Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Call("PrepareLiveryPaint", args)));
                var files = profile.Encode(project, Assert.IsType<byte[]>(args[4]), (ImagePixels?)args[5]);
                var package = LiveryDelivery.Export(output, files, "Textures-LMU");
                LiveryDelivery.VerifyExport(package, files);
                using var stream = new MemoryStream();
                final!.Save(stream, PngBitmapEncoderOptions.Default);
                var preview = LiveryTextures.ReadRenderedPng(stream.ToArray());
                Assert.True(preview.Rgba.SequenceEqual(LiveryTextures.ReadTga(Path.Combine(package, "customskin.tga")).Rgba));
            }

            async Task SetSwatch(string name) => await Press(window, window.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == name && button.IsEffectivelyVisible));
            void CanvasClick(double x, double y)
            {
                using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
                var pixel = viewport.ViewportState.WorldToScreen(new(bounds.MinX + x * bounds.Width, bounds.MinY + y * bounds.Height));
                var at = surface.TranslatePoint(pixel, window)!.Value;
                surface.RaiseEvent(new PointerPressedEventArgs(surface, mouse, window, at, 1,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, mouse, window, at, 2,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            }
            object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(window, args);
            void Capture(string name)
            {
                window.UpdateLayout();
                var scale = window.RenderScaling;
                using var frame = new RenderTargetBitmap(new((int)Math.Ceiling(window.ClientSize.Width * scale),
                    (int)Math.Ceiling(window.ClientSize.Height * scale)), new Vector(96 * scale, 96 * scale));
                frame.Render(window);
                frame.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
            }
        }
    }
}
