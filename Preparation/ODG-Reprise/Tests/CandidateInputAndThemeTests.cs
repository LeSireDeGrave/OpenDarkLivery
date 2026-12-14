// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public class CandidateInputWitnessTests : IClassFixture<UiSmokeSession>
{
    private readonly UiSmokeSession _runtime;
    public CandidateInputWitnessTests(UiSmokeSession runtime) => _runtime = runtime;

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ImageSelectionThenDragDistinguishesDoubleClickFromTranslation(bool separated)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await _runtime.Session.Dispatch(() =>
        {
            using var fixture = new UiSmokeWindow();
            var image = ImageShapeTests.Create(); fixture.Model.AddShape(image); fixture.Flush();
            var clickCounts = new List<int>();
            fixture.Viewport.InteractionSurface.AddHandler(InputElement.PointerPressedEvent,
                (_, e) => clickCounts.Add(e.ClickCount), RoutingStrategies.Tunnel, true);
            fixture.Click(new Core.Point(135, 140));
            if (separated) Thread.Sleep(550); // Same deliberate gesture separation used by ODG conversion smoke tests.
            fixture.Drag(new Core.Point(135, 140), new Core.Point(165, 170));
            var properties = typeof(MainWindow).GetField("_imagePropertiesWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Window);
            Directory.CreateDirectory(CandidatePaths.DataDirectory);
            File.WriteAllText(Path.Combine(CandidatePaths.DataDirectory, "image-input-witness-" + separated + ".json"),
                System.Text.Json.JsonSerializer.Serialize(new { separated, clickCounts, image.PositionX, image.PositionY, propertiesOpened = properties != null }));
            if (separated)
            {
                Assert.Equal(1, clickCounts[^1]); Assert.Null(properties);
                Assert.True(image.PositionX > 150); Assert.True(image.PositionY > 150);
            }
            else
            {
                Assert.True(clickCounts[^1] >= 2); Assert.NotNull(properties);
                Assert.Equal(150, image.PositionX); Assert.Equal(150, image.PositionY);
            }
        }, timeout.Token);
    }
}

[Collection("Avalonia controls")]
public class CandidateThemeTests
{
    [Theory]
    [InlineData("Dark")]
    [InlineData("Sombre")]
    [InlineData("Bordeaux doux")]
    public void LegacyThemeMigratesWithoutDroppingOtherPreferences(string oldTheme)
    {
        var path = OdlPersistenceTests.Output("ui-preferences.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { Theme = oldTheme, Dock = new { Left = 267 } }));
        var store = new JsonThemePreferenceStore(path);
        Assert.Equal(ThemeMode.Sport, store.Load());
        using (var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)))
        {
            Assert.Equal("Sport", saved.RootElement.GetProperty("Theme").GetString());
            Assert.Equal(267, saved.RootElement.GetProperty("Dock").GetProperty("Left").GetInt32());
        }
        store.Save(ThemeMode.System);
        Assert.Equal(ThemeMode.System, new JsonThemePreferenceStore(path).Load());
    }

    [Fact]
    public async Task ActualApplicationThemesAndCompactShellRemainUsableWithIsolatedPreferences()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await UiSmokeApplication.DispatchWithPreferences(() =>
        {
            using var fixture = new UiSmokeWindow();
            var app = Assert.IsAssignableFrom<App>(Application.Current);
            var shape = new Core.RectangleShape(new(200, 200), 80, 60);
            shape.VisualStyle.FillColor = Core.VectorColor.Parse("#336699");
            shape.VisualStyle.FillEnabled = true;
            fixture.Model.AddShape(shape);
            typeof(MainWindow).GetMethod("RedrawShapes", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Window, null);
            fixture.Flush();
            var baseline = fixture.Window.CaptureRasterExport(Core.RasterExportScope.Document).EncodeTexture(128, 80);
            var pixels = LiveryTextures.ReadRenderedPng(baseline).CopyRgba();
            Assert.Contains(Enumerable.Range(0, pixels.Length / 4), pixel =>
                pixels[4 * pixel] == 0x33 && pixels[4 * pixel + 1] == 0x66 && pixels[4 * pixel + 2] == 0x99 && pixels[4 * pixel + 3] == 255);
            var originalDock = fixture.Window.GetVisualDescendants().OfType<ToolbarFrame>().Select(f => f.IsVertical).ToArray();
            Assert.Contains(true, originalDock);
            foreach (var mode in new[] { ThemeMode.Sport, ThemeMode.Light, ThemeMode.System })
            {
                var menu = fixture.Window.FindControl<MenuItem>($"Theme{mode}MenuItem")!;
                fixture.MenuClick(menu);
                Assert.Equal(mode, app.ThemeService.CurrentMode);
                Assert.True(menu.IsChecked);
                Assert.Equal(mode, new JsonThemePreferenceStore(Path.Combine(CandidatePaths.DataDirectory,
                    "OpenDarkLivery.Candidate", "ui-preferences.json")).Load());
                var osIsDark = app.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark;
                Assert.Equal(mode switch { ThemeMode.Sport => App.SportTheme, ThemeMode.System when osIsDark => ThemeVariant.Dark, _ => ThemeVariant.Light },
                    app.RequestedThemeVariant);
                var frame = fixture.Window.GetVisualDescendants().OfType<ToolbarFrame>().First();
                Assert.Equal(originalDock, fixture.Window.GetVisualDescendants().OfType<ToolbarFrame>().Select(f => f.IsVertical).ToArray());
                if (mode != ThemeMode.Sport) Assert.IsType<DrawingBrush>(frame.Background);
                Assert.Equal(baseline, fixture.Window.CaptureRasterExport(Core.RasterExportScope.Document).EncodeTexture(128, 80));
                Assert.Equal("#336699", shape.VisualStyle.FillColor.ToHex());
                if (mode == ThemeMode.System)
                {
                    var expected = osIsDark ? "#161617" : "#F2F2F1";
                    Assert.Equal(Color.Parse(expected), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Window.Background).Color);
                }
                if (mode == ThemeMode.Sport)
                {
                    Assert.Equal("Sport", menu.Header);
                    Assert.Equal(App.SportTheme, fixture.Window.ActualThemeVariant);
                    Assert.Equal(Color.Parse("#300E17"), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Window.Background).Color);
                    Assert.Equal(Color.Parse("#31151A"), Assert.IsAssignableFrom<ISolidColorBrush>(
                        SemanticThemeResource.GetBrush(menu, "MenuFlyoutPresenterBackground")).Color);
                    Assert.Equal(Color.Parse("#211C1F"), ViewportBrush("CanvasSurroundBackground").Color);
                    Assert.Equal(Color.Parse("#E8E3DF"), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Viewport.BoundsOverlay.DocumentBackgroundBrush).Color);
                    Assert.Equal(Color.Parse("#DF2534"), ViewportBrush("CanvasGuideBrush").Color);
                    Assert.All(fixture.Window.GetVisualDescendants().OfType<ToolbarFrame>(), bar =>
                        Assert.Equal(Color.Parse("#B90014"), Assert.IsType<LinearGradientBrush>(bar.Background).GradientStops[0].Color));
                    var mainMenu = fixture.Window.GetVisualDescendants().OfType<Menu>().First();
                    Assert.Equal(Color.Parse("#87000D"), Assert.IsType<LinearGradientBrush>(mainMenu.Background).GradientStops[0].Color);
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Window, "LayerListBackground"));
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Viewport, "CanvasRacingPageFlagBrush"));
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Viewport, "CanvasRacingMarginsBrush"));
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Window, "ShellRacingStripes"));
                    Assert.IsType<LinearGradientBrush>(SemanticThemeResource.GetBrush(fixture.Window, "ShellRacingHeadingBrush"));
                    Assert.False(fixture.Viewport.BoundsOverlay.IsHitTestVisible);
                    Assert.False(fixture.Viewport.GridOverlay.IsHitTestVisible);
                    Assert.NotEqual(ViewportBrush("CanvasGridMinorBrush").Color, ViewportBrush("CanvasGridMajorBrush").Color);
                    Assert.True(ViewportBrush("CanvasLightPageGridMinorBrush").Opacity < ViewportBrush("CanvasLightPageGridMajorBrush").Opacity);
                    var ticks = fixture.Viewport.TopRuler.Children.OfType<Avalonia.Controls.Shapes.Line>().ToArray();
                    Assert.Contains(ticks, tick => ReferenceEquals(tick.Stroke, ViewportBrush("CanvasRulerMinorBrush")));
                    Assert.Contains(ticks, tick => ReferenceEquals(tick.Stroke, ViewportBrush("CanvasRulerMajorBrush")));
                    Assert.Contains(fixture.Viewport.TopRuler.Children.OfType<TextBlock>(),
                        label => ReferenceEquals(label.Foreground, ViewportBrush("CanvasRulerLabelBrush")));
                    var beforeZoom = fixture.Viewport.ViewportState.EffectivePixelsPerMillimeter;
                    fixture.Viewport.ZoomIn();
                    fixture.Flush();
                    Assert.True(fixture.Viewport.ViewportState.EffectivePixelsPerMillimeter > beforeZoom);
                    Assert.Contains(fixture.Viewport.TopRuler.Children.OfType<Avalonia.Controls.Shapes.Line>(),
                        tick => ReferenceEquals(tick.Stroke, ViewportBrush("CanvasRulerMajorBrush")));
                    fixture.Viewport.ZoomOut();
                    fixture.Flush();
                    fixture.Viewport.SetTransformationSelection(shape);
                    fixture.Flush();
                    Assert.Contains(fixture.Viewport.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Shape>(),
                        visual => ReferenceEquals(visual.Stroke, ViewportBrush("CanvasSelectionBrush")));
                    typeof(MainWindow).GetMethod("SelectHistoryShapes", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(fixture.Window, [new Core.IShape[] { shape }]);
                    fixture.Flush();
                    var properties = fixture.Window.FindControl<ShapePropertiesControl>("ShapePropertiesView")!;
                    var field = properties.GetVisualDescendants().OfType<TextBox>()
                        .First(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable && c.Bounds.Width > 0);
                    fixture.Window.Activate();
                    field.Focus(NavigationMethod.Tab);
                    fixture.Flush();
                    Assert.True(field.IsFocused);
                    var border = field.GetVisualDescendants().OfType<Border>().First(c => c.Name == "PART_BorderElement");
                    Assert.Equal(Color.Parse("#FF8088"), Assert.IsAssignableFrom<ISolidColorBrush>(border.BorderBrush).Color);
                    Assert.DoesNotContain(fixture.Viewport.GetVisualDescendants().OfType<Border>(), b => b.Background is DrawingBrush);
                    fixture.Viewport.BoundsOverlay.SetDocumentBackground(DocumentBackgroundMode.Dark);
                    Assert.Equal(Color.Parse("#2A2C30"), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Viewport.BoundsOverlay.DocumentBackgroundBrush).Color);
                    fixture.Viewport.BoundsOverlay.SetDocumentBackground(DocumentBackgroundMode.Light);

                    ISolidColorBrush ViewportBrush(string key) =>
                        Assert.IsAssignableFrom<ISolidColorBrush>(SemanticThemeResource.GetBrush(fixture.Viewport, key));
                }
                else
                {
                    Assert.Same(Brushes.Transparent, SemanticThemeResource.GetBrush(fixture.Viewport, "CanvasRacingPageFlagBrush", fallbackBrush: Brushes.Transparent));
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Window, "ShellRacingStripes"));
                    Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(fixture.Window, "ShellRallyPropertiesBrush"));
                    Assert.IsType<LinearGradientBrush>(SemanticThemeResource.GetBrush(fixture.Window, "ShellRacingHeadingBrush"));
                }
                using var capture = fixture.Window.CaptureRenderedFrame();
                Assert.NotNull(capture);
                if (Environment.GetEnvironmentVariable("ODL_THEME_PREVIEW") is { } directory)
                    capture.Save(Path.Combine(directory, mode + ".png"), PngBitmapEncoderOptions.Default);
            }
            var platform = Assert.IsAssignableFrom<Avalonia.Platform.IPlatformSettings>(app.PlatformSettings);
            var originalColors = platform.GetColorValues();
            var notify = platform.GetType().GetMethod("OnColorValuesChanged", BindingFlags.Instance | BindingFlags.NonPublic,
                null, [typeof(Avalonia.Platform.PlatformColorValues)], null);
            Assert.NotNull(notify);
            foreach (var systemIsDark in new[] { true, false })
            {
                var variant = systemIsDark ? Avalonia.Platform.PlatformThemeVariant.Dark : Avalonia.Platform.PlatformThemeVariant.Light;
                notify.Invoke(platform, [originalColors with { ThemeVariant = variant }]);
                fixture.Flush();
                Assert.Equal((ThemeVariant)variant, fixture.Window.ActualThemeVariant);
                Assert.Equal(ThemeMode.System, app.ThemeService.CurrentMode);
                Assert.Equal(Color.Parse(systemIsDark ? "#161617" : "#F2F2F1"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Window.Background).Color);
                Assert.Equal(Color.Parse(systemIsDark ? "#E2DED6" : "#FFFCF7"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Viewport.BoundsOverlay.DocumentBackgroundBrush).Color);
                Assert.Equal(baseline, fixture.Window.CaptureRasterExport(Core.RasterExportScope.Document).EncodeTexture(128, 80));
            }
            notify.Invoke(platform, [originalColors]);
            fixture.Flush();
            var quickTheme = Assert.IsType<SplitButton>(fixture.Window.FindControl<SplitButton>("QuickThemeButton"));
            var quickMenu = Assert.IsType<MenuFlyout>(quickTheme.Flyout);
            void NotifyDuringThemeChange(object? sender, EventArgs e)
            {
                if (app.ActualThemeVariant == App.SportTheme)
                    notify.Invoke(platform, [originalColors with { ThemeVariant = Avalonia.Platform.PlatformThemeVariant.Dark }]);
            }

            app.ActualThemeVariantChanged += NotifyDuringThemeChange;
            try
            {
                foreach (var prefix in new[] { "", "Quick" })
                {
                    app.ThemeService.SetMode(ThemeMode.System);
                    fixture.Flush();
                    var classicSport = fixture.Window.FindControl<MenuItem>("ThemeSportMenuItem")!;
                    var quickSport = Assert.Single(quickMenu.Items.OfType<MenuItem>(), item => item.Name == "QuickThemeSportMenuItem");
                    fixture.MenuClick(prefix == "Quick" ? quickSport : classicSport);
                    Assert.Equal(ThemeMode.Sport, app.ThemeService.CurrentMode);
                    Assert.Equal(App.SportTheme, fixture.Window.ActualThemeVariant);
                    Assert.Equal(Color.Parse("#300E17"), Assert.IsAssignableFrom<ISolidColorBrush>(fixture.Window.Background).Color);
                    Assert.True(classicSport.IsChecked);
                    Assert.True(quickSport.IsChecked);
                    Assert.False(fixture.Window.FindControl<MenuItem>("ThemeSystemMenuItem")!.IsChecked);
                }
            }
            finally
            {
                app.ActualThemeVariantChanged -= NotifyDuringThemeChange;
            }

            foreach (var size in new[] { (960d, 640d), (640d, 480d), (1400d, 1000d) })
            {
                fixture.Window.Width = size.Item1; fixture.Window.Height = size.Item2; fixture.Flush();
                Assert.True(fixture.Viewport.InteractionSurface.Bounds.Width > 16);
                Assert.True(fixture.Viewport.InteractionSurface.Bounds.Height > 16);
                Assert.NotNull(fixture.Window.FindControl<Views.ObjectBrowserControl>("ObjectBrowserView"));
                Assert.NotNull(fixture.Window.FindControl<Views.ShapePropertiesControl>("ShapePropertiesView"));
            }
            Assert.StartsWith(CandidatePaths.DataDirectory, Services.UserDataPaths.Default);
            Assert.StartsWith(CandidatePaths.DataDirectory, Services.PersonalLibraryStore.DefaultRoot);
        }, timeout.Token);
    }

    [Fact]
    public async Task SportUpdatesAnOpenPreviewAndARealExportDialog()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await UiSmokeApplication.DispatchWithPreferences(() =>
        {
            using var fixture = new UiSmokeWindow();
            var app = Assert.IsAssignableFrom<App>(Application.Current);
            app.ThemeService.SetMode(ThemeMode.Light);
            app.SetStudio3dEnabled(true);
            var document = (Core.Document)fixture.Model.Document;
            document.PageBounds = new(0, 0, 128 * 25.4 / 96, 64 * 25.4 / 96);
            var obj = OdlPersistenceTests.Output("car.obj");
            File.WriteAllText(obj, "v 0 0 0\nv 1 0 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 0 1\nf 1/1 2/2 3/3\n");
            var mesh = LiveryObjMesh.Read(obj);
            var project = new Core.LiveryProject("lmu", "Test", "GT", "UV", 128, 64, Guid.NewGuid(), null, null,
                false, [], new("car.obj", mesh.Sha256, true), [], new string('a', 64), null, null);
            document.Livery = project;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainWindow).GetMethod("OpenWorkshopPreview", flags)!.Invoke(fixture.Window, [document, project, mesh, 1]);
            fixture.Flush();
            var preview = Assert.Single(fixture.Window.GetVisualDescendants().OfType<Views.LiveryPreviewControl>());
            Assert.True(preview.IsEffectivelyVisible);
            Assert.Equal(ThemeVariant.Light, preview.ActualThemeVariant);
            app.ThemeService.SetMode(ThemeMode.Sport);
            fixture.Flush();
            Assert.Equal(App.SportTheme, preview.ActualThemeVariant);
            Assert.Same(preview, Assert.Single(fixture.Window.GetVisualDescendants().OfType<Views.LiveryPreviewControl>()));

            typeof(MainWindow).GetMethod("OnLiveryExport", flags)!.Invoke(fixture.Window, [fixture.Window, new RoutedEventArgs()]);
            fixture.Flush();
            var export = Assert.Single(fixture.Window.OwnedWindows);
            Assert.Equal(App.SportTheme, export.ActualThemeVariant);
            Assert.Equal(Color.Parse("#401A22"), Assert.IsAssignableFrom<ISolidColorBrush>(export.Background).Color);
            Assert.Contains(export.GetVisualDescendants().OfType<Button>(), button => !button.IsEffectivelyEnabled);
            export.Close();
            app.SetStudio3dEnabled(false);
            app.ThemeService.SetMode(ThemeMode.System);
        }, timeout.Token);
    }
}
