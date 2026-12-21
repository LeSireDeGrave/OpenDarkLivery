// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Point = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class WorkshopLayersTests
{
    [Fact]
    public async Task CloneRedrawSharesOutlinesAndInvalidatesOnlyChangedGroups()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var window = fixture.Window;
            var document = (Document)fixture.Model.Document;
            var canvas = window.FindControl<CanvasViewportControl>("CanvasViewport")!.DrawingCanvas;
            var redraw = typeof(MainWindow).GetMethod("RedrawShapes", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action>(window);
            var text = new TextShape(new Point(18, 19), "PX");
            var master = new GroupShape([text, new TriangleShape(new Point(14, 14), 3, 5)]);
            document.ActiveLayer.AddShape(master);
            var axis = new WorkspaceGuide(GuideOrientation.Vertical, 100) { Symmetry = new(IsLive: true) };
            document.Guides.Add(axis);
            for (int i = 0; i < 2; i++)
                new GuideDuplication(document, axis, axis.Symmetry!, [master]).Apply(_ => { });
            var clones = LinkedCloneService.ClonesOf(document, master);
            Canvas Visual(int index) => Assert.IsType<Canvas>(Assert.Single(canvas.Children,
                control => ReferenceEquals(control.Tag, clones[index])));
            VectorTextControl Label(int index) => Assert.Single(Visual(index).Children.OfType<VectorTextControl>());
            // Creation redraws once per insertion. Invalidate both projections in
            // one pass before checking the lifetime of the shared geometry.
            text.Content = "PX 07";
            redraw();
            var first = Visual(0);
            var second = Visual(1);
            Assert.NotNull(Label(0).GlyphGeometry);
            Assert.Same(Label(0).GlyphGeometry, Label(1).GlyphGeometry);
            redraw();
            Assert.Same(first, Visual(0));
            Assert.Same(second, Visual(1));
            clones[0].Translate(4, 9);
            redraw();
            Assert.NotSame(first, Visual(0));
            Assert.Same(second, Visual(1));
            text.Content = "Équipe 47";
            redraw();
            Assert.NotSame(second, Visual(1));
            Assert.Equal(text.Content, Assert.IsType<TextShape>(Label(1).Tag).Content);
            Assert.True(LinkedCloneService.Delete(document, clones, CloneSourceDeletion.DeleteClones));
            redraw();
            Assert.DoesNotContain(canvas.Children, control => control.Tag is LinkedCloneShape);
            return true;
        }, timeout.Token);
    }

    [Fact]
    public async Task WorkspaceVisibilityAndFoldersRoundTripWithoutChangingExport()
    {
        var session = new LiveryRecipeTestSession();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await session.Session.Dispatch(() =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var document = new Document();
            document.WidthMm = document.HeightMm = 32 * 25.4 / 96;
            var decoration = document.ActiveLayer;
            decoration.Name = "Numéros";
            var raster = new Layer("Peinture raster");
            var guide = new Layer("Guide UV") { IsLocked = true };
            var material = new Layer("Régions de matériaux") { IsLocked = true, IsVisible = false };
            var mask = new Layer("BODY PAINT MASK") { IsLocked = true, IsVisible = false };
            foreach (var layer in new[] { raster, guide, material, mask }) document.AddLayer(layer);
            var vector = new RectangleShape(new Point(2, 3), 2, 3);
            vector.VisualStyle.FillEnabled = true;
            vector.VisualStyle.FillColor = VectorColor.Parse("#E20032");
            decoration.AddShape(vector);
            var pixels = ImagePixels.TakeRgba(32, 32, Enumerable.Repeat((byte)255, 32 * 32 * 4).ToArray(),
                96, 96, ImageDpiOrigin.Fallback, ImageDpiOrigin.Fallback, ImageOrientation.Normal);
            guide.AddShape(new ImageShape(pixels, new Point(document.WidthMm / 2, document.HeightMm / 2)));
            raster.AddShape(RasterPaintLayers.MakeTile(document, 32, 32, new PaintTile(0, 0), pixels, null));
            document.Livery = new LiveryProject("acr", "Peugeot306IIMaxi", "Kit Car", "Peugeot306IIMaxi_Body",
                32, 32, guide.Id, null, null, true, [], null, [], pixels.ContentKey, null, null,
                TemplateLayers: [material.Id, mask.Id], LayerSettings: [new(raster.Id, Raster: new(32, 32))]);
            using var browser = new ObjectBrowserViewModel(document, new SelectionService());
            browser.CreateFolder([decoration, raster]);
            browser.CreateFolder([]);
            var group = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => !row.IsSystem && row.Members.Length == 2);
            browser.RenameFolder(group, "Décoration");
            Assert.Equal("Décoration", decoration.BrowserFolder);
            var baseline = Export(false);
            var workspace = Export(true);

            browser.SetAllVisible(false);
            Assert.All(document.Layers, layer => Assert.False(layer.IsVisible));
            Assert.True(guide.IsLocked);
            Assert.Equal(baseline, Export(false));
            Assert.False(workspace.SequenceEqual(Export(true)));
            browser.RestoreVisibility();
            Assert.False(material.IsVisible);
            Assert.False(mask.IsVisible);
            Assert.True(guide.IsVisible);
            browser.InvertVisibility();
            Assert.True(material.IsVisible);
            Assert.True(mask.IsVisible);
            Assert.False(guide.IsVisible);
            browser.RestoreVisibility();
            browser.IsolateLayers([decoration, raster]);
            Assert.Equal(new ILayer[] { decoration, raster }, document.Layers.Where(layer => layer.IsVisible));
            browser.RestoreVisibility();
            Assert.False(material.IsVisible);
            Assert.False(mask.IsVisible);
            Assert.True(guide.IsVisible);
            Assert.Equal(baseline, Export(false));

            browser.ToggleLayerVisibility(guide);
            browser.ToggleLayerVisibility(raster);
            var mixed = browser.Rows.OfType<ObjectBrowserLayerGroup>().Single(row => row.Name == "Décoration");
            Assert.Equal("partly-visible", mixed.VisibilityIcon);
            browser.ToggleGroupVisibility(mixed);
            Assert.True(raster.IsVisible);
            document.History.Undo();
            Assert.False(raster.IsVisible);
            document.History.Redo();
            Assert.True(raster.IsVisible);
            browser.SetTreeExpanded(false);
            Assert.DoesNotContain(browser.Rows, row => row is ObjectBrowserLayerRowViewModel);
            browser.SetTreeExpanded(true);
            Assert.Equal(new ILayer[] { raster, decoration }, Rows());
            browser.SetTechnicalOnly(true);
            Assert.Equal(new ILayer[] { mask, material, guide }, Rows());
            browser.SetTabVisibility(true);
            Assert.All(Rows(), layer => Assert.True(layer.IsVisible));
            Assert.True(decoration.IsVisible);
            Assert.Equal(baseline, Export(false));
            browser.RestoreVisibility();
            browser.SetTechnicalOnly(false);
            Assert.Equal(new ILayer[] { raster, decoration }, Rows());
            browser.ReorderLayer(decoration, raster, insertAfter: true);
            Assert.True(document.Layers.IndexOf(decoration) > document.Layers.IndexOf(raster));
            Assert.Equal(new ILayer[] { decoration, raster }, Rows());
            Assert.False(baseline.SequenceEqual(Export(false)));
            document.History.Undo();
            Assert.True(document.Layers.IndexOf(decoration) < document.Layers.IndexOf(raster));
            Assert.Equal(baseline, Export(false));

            using var archive = new MemoryStream();
            OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
            var reopened = OdlArchive.Read(archive);
            Assert.Equal(6, reopened.SchemaVersion);
            var saved = reopened.Document;
            Assert.False(saved.Layers.Single(layer => layer.Id == guide.Id).IsVisible);
            Assert.True(saved.Layers.Single(layer => layer.Id == guide.Id).IsLocked);
            Assert.Equal("Décoration", saved.Layers.Single(layer => layer.Id == raster.Id).BrowserFolder);
            Assert.Contains("Groupe 2", saved.BrowserFolders);
            Assert.Equal(baseline, fixture.Window.CaptureLiveryPaint(saved, saved.Livery!, null, 32, 32, preserveAlpha: true));

            byte[] Export(bool working) => fixture.Window.CaptureLiveryPaint(document, document.Livery!, null, 32, 32,
                preserveAlpha: true, matchWorkingVisibility: working);
            ILayer[] Rows() => browser.Rows.OfType<ObjectBrowserLayerRowViewModel>().Select(row => row.Layer).ToArray();
        }, timeout.Token);
    }

    [Fact]
    public async Task WindowsNativeLayerAndPropertiesPanels()
    {
        var output = Environment.GetEnvironmentVariable("ODL_LAYERS_NATIVE_OUTPUT");
        var project = Environment.GetEnvironmentVariable("ODL_LAYERS_NATIVE_PROJECT");
        if (!OperatingSystem.IsWindows() || output == null || project == null) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var previous = CandidatePaths.DataDirectory;
                CandidatePaths.UseDataDirectory(Path.Combine(output, "etat-isole"));
                try
                {
                    Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var app = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                        try { await CaptureNative((MainWindow)app.MainWindow!, project, output); }
                        catch (Exception error) { completion.TrySetException(error); }
                        finally { app.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                    completion.TrySetResult();
                }
                finally { CandidatePaths.UseDataDirectory(previous); }
            }
            catch (Exception error) { completion.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    private static async Task CaptureNative(MainWindow window, string path, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var app = (App)Application.Current!;
        window.WindowState = WindowState.Normal;
        var scale = window.RenderScaling;
        window.Width = 3440 / scale;
        window.Height = 1440 / scale;
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, error) => throw new InvalidOperationException(title + " — " + error);
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        app.ThemeService.SetMode(ThemeMode.Sport);
        typeof(MainWindow).GetMethod("ShowWorkshopHome", flags)!.Invoke(window, null);
        await Layout();
        File.WriteAllText(Path.Combine(output, "format-captures.txt"),
            $"Écran principal Windows : {window.Screens.Primary?.Bounds}.\nClient natif rendu : {CaptureSize()} pixels.\n");
        Assert.False(window.FindControl<Menu>("MainMenu")!.IsVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), label => label.IsEffectivelyVisible && label.Text == "OpenDarkLivery");
        Capture("accueil-complet.png");
        Assert.True(window.ClientSize.Width > 0 && window.ClientSize.Height > 0);
        await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!.Invoke(window, [path])!;
        typeof(MainWindow).GetMethod("ShowStudioCreation", flags, null, Type.EmptyTypes, null)!.Invoke(window, null);
        var browser = window.FindControl<ObjectBrowserControl>("ObjectBrowserView")!;
        var list = browser.FindControl<ListBox>("ObjectBrowserList")!;
        var tabs = browser.FindControl<TabStrip>("LayerTabs")!;
        Assert.Equal(new[] { "Mes calques", "Calques du véhicule" }, tabs.Items.OfType<TabStripItem>().Select(item => item.Content));
        tabs.SelectedIndex = 0;
        var viewModel = Assert.IsType<ObjectBrowserViewModel>(browser.DataContext);
        viewModel.SetTreeExpanded(true);
        var document = (Document)viewModel.Document;
        var raster = list.Items.OfType<ObjectBrowserLayerRowViewModel>().First(row => document.Livery?.IsRasterLayer(row.Layer.Id) == true);
        foreach (var row in list.Items.OfType<ObjectBrowserLayerRowViewModel>().Where(row => row.CanExpand).ToArray())
            viewModel.ToggleLayerContents(row.Layer);
        raster = list.Items.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == raster.Layer);
        list.SelectedItem = raster;
        list.ScrollIntoView(raster);
        await Layout();
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F2 });
        var rename = list.GetVisualDescendants().OfType<TextBox>().Single(editor => editor.IsEffectivelyVisible);
        var previousName = raster.Layer.Name;
        rename.Text = "Peinture raster";
        rename.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal("Peinture raster", raster.Layer.Name);
        document.History.Undo();
        Assert.Equal(previousName, raster.Layer.Name);
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Apps });
        var actions = Assert.IsType<ContextMenu>(browser.LayerContextMenu);
        Assert.Contains(actions.Items.OfType<MenuItem>(), item => Equals(item.Header, "Créer un masque depuis la sélection"));
        Assert.Contains(actions.Items.OfType<MenuItem>(), item => Equals(item.Header, "Isoler les calques sélectionnés"));
        actions.Close();
        foreach (var mode in new[] { ThemeMode.Sport, ThemeMode.Light, ThemeMode.System })
        {
            app.ThemeService.SetMode(mode);
            if (mode == ThemeMode.System) app.RequestedThemeVariant = ThemeVariant.Dark;
            await Layout();
            AssertVerticalPanels();
            Assert.Contains(browser.GetVisualDescendants().OfType<ListBoxItem>(), row => row.Bounds.Height >= 40);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(), editor => editor.IsEffectivelyVisible);
            Capture($"calques-{mode.ToString().ToLowerInvariant()}.png");
        }
        app.ThemeService.SetMode(ThemeMode.Sport);
        await Layout();
        Assert.All(list.Items.OfType<ObjectBrowserLayerRowViewModel>(), row => Assert.False(viewModel.IsVehicleLayer(row.Layer)));
        Capture("atelier-mes-calques.png");

        tabs.SelectedIndex = 1;
        await Layout();
        Assert.NotEmpty(list.Items.OfType<ObjectBrowserLayerRowViewModel>());
        Assert.All(list.Items.OfType<ObjectBrowserLayerRowViewModel>(), row => Assert.True(viewModel.IsVehicleLayer(row.Layer)));
        var guide = document.Layers.Single(layer => layer.Id == document.Livery!.GuideLayer);
        Assert.True(guide.IsLocked);
        list.SelectedItem = list.Items.OfType<ObjectBrowserLayerRowViewModel>().Single(row => row.Layer == guide);
        await Layout();
        AssertVerticalPanels();
        Capture("atelier-calques-du-vehicule.png");

        var before = document.Layers.Select(layer => layer.IsVisible).ToArray();
        var baseline = Export();
        browser.FindControl<Button>("HideAllLayersButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Layout();
        Assert.All(document.Layers, layer => Assert.False(layer.IsVisible));
        Assert.True(guide.IsLocked);
        Assert.Equal(baseline, Export());
        AssertVerticalPanels();
        Capture("atelier-tout-masquer.png");

        browser.FindControl<Button>("RestoreVisibilityButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Layout();
        Assert.Equal(before, document.Layers.Select(layer => layer.IsVisible));
        Assert.Equal(baseline, Export());
        Assert.Equal(1, tabs.SelectedIndex);
        AssertVerticalPanels();
        Capture("atelier-visibilite-restauree.png");

        window.Width = 930;
        window.Height = 880;
        await Layout();
        AssertVerticalPanels();
        Capture("atelier-fenetre-etroite.png");

        void AssertVerticalPanels()
        {
            var hosts = window.GetVisualDescendants().OfType<ContentControl>().ToArray();
            var layers = hosts.Single(host => host.Name == "StudioLayers");
            var properties = hosts.Single(host => host.Name == "StudioProperties");
            var top = layers.TranslatePoint(default, window)!.Value;
            var bottom = properties.TranslatePoint(default, window)!.Value;
            Assert.Equal(top.X, bottom.X, 0);
            Assert.Equal(layers.Bounds.Width, properties.Bounds.Width, 0);
            Assert.True(top.Y < bottom.Y);
        }

        byte[] Export() => window.CaptureLiveryPaint(document, document.Livery!, null, document.Livery!.Width, document.Livery.Height,
            preserveAlpha: true);

        async Task Layout()
        {
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
            await Task.Delay(170);
            window.UpdateLayout();
        }

        void Capture(string name)
        {
            var scaling = window.RenderScaling;
            using var image = new RenderTargetBitmap(CaptureSize(), new Vector(96 * scaling, 96 * scaling));
            image.Render(window);
            image.Save(Path.Combine(output, name), PngBitmapEncoderOptions.Default);
        }

        PixelSize CaptureSize() => PixelSize.FromSize(window.ClientSize, window.RenderScaling);
    }
}
