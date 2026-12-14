// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
using Screen = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class EasyCreationNativeTests
{
    [Theory]
    [InlineData("lmu")]
    [InlineData("ams2")]
    [InlineData("acr")]
    [InlineData("acevo")]
    [InlineData("iracing")]
    public void CreationDestinationForGame(string game)
    {
        var document = new Document();
        document.ActiveLayer.IsLocked = true;
        var guide = new Layer("Guide UV") { IsLocked = true };
        document.AddLayer(guide);
        document.ActiveLayerId = guide.Id;
        var project = new LiveryProject(game, "recette", "recette", "Guide UV", 256, 256,
            guide.Id, null, null, true, [], null, [], new string('0', 64), null, null);
        document.Livery = project;

        var model = new MainWindowViewModel(document);
        var shape = ShapeCatalog.CreateDefault(ShapeType.Rectangle, new(10, 10));
        Assert.True(model.AddDrawnShape(shape, [], _ => { }));
        var decoration = document.ActiveLayer;
        Assert.Equal("Décoration", decoration.Name);
        Assert.Same(shape, Assert.Single(decoration.Shapes));
        Assert.Empty(guide.Shapes);
        Assert.True(ArtworkLayerRoles.IncludesPaintLayer(document, project, decoration, null));
        Assert.False(ArtworkLayerRoles.IncludesPaintLayer(document, project, guide, null));
        document.History.Undo();
        Assert.DoesNotContain(decoration, document.Layers);
        Assert.Same(guide, document.ActiveLayer);
        document.History.Redo();
        Assert.Same(decoration, document.ActiveLayer);
        Assert.Same(shape, Assert.Single(decoration.Shapes));
    }

    [Fact]
    public async Task PorscheCreationWithNativePointer()
    {
        var directory = Environment.GetEnvironmentVariable("ODL_EASY_CREATION_RECIPE");
        var input = Environment.GetEnvironmentVariable("ODL_EASY_CREATION_PROJECT");
        if (directory == null || input == null || !OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(directory);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(directory, "profile-" + Guid.NewGuid().ToString("N")));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var app = (App)Application.Current!;
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!;
                        try { await Check((MainWindow)lifetime.MainWindow!, directory, input); }
                        catch (Exception error) { finished.TrySetException(error); }
                        finally { lifetime.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle))
                    .StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                finished.TrySetResult();
            }
            catch (Exception error) { finished.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromMinutes(4));
    }

    private static async Task Check(MainWindow window, string directory, string input)
    {
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.WindowState = WindowState.Normal;
        window.Width = 1920;
        window.Height = 1080;
        await Layout();
        var testCopy = Path.Combine(directory, "Porsche-source-copie.odl");
        var output = Path.Combine(directory, "Porsche-911-RSR-19-Creation.odl");
        File.Copy(input, testCopy, overwrite: false);
        var beforeSource = SHA256.HashData(File.ReadAllBytes(input));
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " " + message);
        window.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(output);
        await (Task)Invoke(window, "OpenOdlProjectAsync", testCopy)!;
        await Layout();
        var model = (MainWindowViewModel)Field(window, "_viewModel")!;
        var document = Assert.IsType<Document>(model.Document);
        var project = Assert.IsType<LiveryProject>(document.Livery);
        Assert.Equal("porsche-911-rsr-19", project.Vehicle);
        Assert.NotNull(document.LayeredSource);
        var viewport = window.GetLogicalDescendants().OfType<CanvasViewportControl>().Single();
        Assert.Equal("#FFFFFF", project.BaseColor);
        Assert.Equal(Avalonia.Media.Color.Parse("#2A2C30"),
            Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(viewport.BoundsOverlay.DocumentBackgroundBrush).Color);
        var surface = viewport.InteractionSurface;
        var selection = (ISelectionService)Field(window, "_selectionService")!;
        var browser = (ObjectBrowserViewModel)Field(window, "_objectBrowser")!;
        var guide = document.Layers.Single(layer => layer.Id == project.GuideLayer);
        var technical = document.Layers.Where(layer => ArtworkLayerRoles.ForLayer(document, layer) != ArtworkLayerRole.Decoration).ToArray();
        Assert.True(guide.IsLocked);
        Assert.False(browser.ShowsVehicleLayers);
        Assert.NotEmpty(browser.CreationLayers);
        Assert.DoesNotContain(browser.Rows.OfType<ObjectBrowserLayerRowViewModel>(), row => row.Layer == guide);
        var creationTab = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CreationLayersTab");
        var technicalTab = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "TechnicalLayersTab");
        Assert.Contains("accent", creationTab.Classes);
        Assert.All(browser.CreationLayers, row => Assert.Equal(ArtworkLayerRole.Decoration, ArtworkLayerRoles.ForLayer(document, row.Layer)));
        technicalTab.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(browser.ShowsVehicleLayers);
        browser.FullLayerStructure = true;
        Assert.Contains(browser.Rows.OfType<ObjectBrowserLayerRowViewModel>(), row => row.Layer == guide);
        Assert.Contains(browser.Rows.OfType<ObjectBrowserShapeRowViewModel>(), row =>
            row.Layer.Name.Contains("Number Plates", StringComparison.OrdinalIgnoreCase) && row.Shape is ImageShape &&
            row.ArtworkType.Contains("texte non éditable"));
        browser.FullLayerStructure = false;
        creationTab.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(browser.ShowsVehicleLayers);
        Assert.All(guide.Shapes, shape => Assert.False(IsRendered(shape)));
        var visibleInitially = guide.IsVisible;
        Assert.False(document.IsModified);
        if (!visibleInitially) await Mode("UV");
        Assert.True(guide.IsVisible);
        Assert.False(ReferenceVisual().IsHitTestVisible);
        Assert.Equal(.78, ReferenceVisual().Opacity);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), button =>
            Equals(button.Content, "Ressources UV") && button.IsEffectivelyVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), button =>
            Equals(button.Content, "Cadrer l'UV") && button.IsEffectivelyVisible);
        var opacity = window.GetVisualDescendants().OfType<Slider>()
            .Single(slider => AutomationProperties.GetName(slider) == "Opacité UV");
        opacity.Value = 50;
        Assert.Equal(.5, ReferenceVisual().Opacity);
        opacity.Value = 78;
        if (!visibleInitially)
        {
            Assert.True(document.IsModified);
            Command("edit.undo");
            await Layout();
            Assert.False(guide.IsVisible);
        }
        Assert.False(document.IsModified);
        Capture("01-creation-sans-uv");

        if (Environment.GetEnvironmentVariable("ODL_EASY_CREATION_FORCE_LAYER") == "1")
            foreach (var layer in document.Layers.Where(layer => ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration))
                layer.IsLocked = true;
        var technicalState = technical.Select(layer => (layer.Id, layer.IsVisible, layer.IsLocked)).ToArray();
        document.ActiveLayerId = guide.Id;
        var layerCount = document.Layers.Count;
        var page = document.PageBounds;
        var left = At(.23, .31);
        var right = At(.42, .45);

        Tool("Rectangle", ShapeType.Rectangle);
        await Layout();
        Assert.Equal(ShapeType.Rectangle, Field(window, "_dragCreationTool"));
        var creationStart = ToScreen(left);
        var creationEnd = ToScreen(right);
        using (var mouse = Mouse())
        {
            Press(mouse, creationStart);
            Assert.NotNull(Field(window, "_creationPreview"));
            Move(mouse, creationEnd);
            Assert.NotNull(Field(window, "_creationPreview"));
            Capture("02-trace-rectangle");
            Release(mouse, creationEnd);
        }
        await Layout();
        var rectangle = Assert.IsType<RectangleShape>(Assert.Single(selection.GetSelectedShapes()));
        Assert.True(rectangle.Width > 0 && rectangle.Height > 0 && IsRendered(rectangle));
        Assert.InRange(rectangle.PositionX, (left.X + right.X) / 2 - 2, (left.X + right.X) / 2 + 2);
        Assert.InRange(rectangle.PositionY, (left.Y + right.Y) / 2 - 2, (left.Y + right.Y) / 2 + 2);
        Assert.Null(Field(window, "_dragCreationTool"));
        Assert.Equal(ArtworkLayerRole.Decoration, ArtworkLayerRoles.ForLayer(document, document.ActiveLayer));
        Assert.False(document.ActiveLayer.IsLocked);
        var creationLayer = document.ActiveLayerId;
        var creationLayerCount = document.Layers.Count;
        if (Environment.GetEnvironmentVariable("ODL_EASY_CREATION_FORCE_LAYER") == "1")
        {
            Assert.Equal(layerCount + 1, document.Layers.Count);
            Assert.Equal("Décoration", document.ActiveLayer.Name);
            Command("edit.undo");
            Assert.Equal(layerCount, document.Layers.Count);
            Assert.Equal(guide.Id, document.ActiveLayerId);
            Command("edit.redo");
            Assert.Contains(rectangle, document.ActiveLayer.Shapes);
            await Layout();
        }

        var center = Center(rectangle);
        Drag(center, center + new Screen(24, 17));
        Assert.NotEqual(center, Center(rectangle));
        var width = rectangle.Width;
        var handles = Handles();
        Assert.Contains(handles.Handles, handle => handle.Kind == TransformationHandleKind.Rotation);
        var resize = handles.Handles.Single(handle => handle.Kind == TransformationHandleKind.SouthEast);
        Drag(resize.Center, resize.Center + new Screen(28, 20));
        Assert.NotEqual(width, rectangle.Width);
        Capture("03-rectangle-deplace-et-redimensionne");

        Tool("Texte", ShapeType.Text);
        await Layout();
        Click(ToScreen(At(.66, .37)));
        await EditText("PORSCHE 19");
        var text = Assert.IsType<TextShape>(Assert.Single(selection.GetSelectedShapes()));
        CheckCreationLayer(text);
        Assert.Equal("PORSCHE 19", text.Content);
        Assert.NotEmpty(Handles().Handles);
        var beforeMove = text.PositionX;
        center = Center(text);
        Drag(center, center + new Screen(22, 19));
        Assert.NotEqual(beforeMove, text.PositionX);
        CenterClick(text, 2);
        await EditText("PORSCHE RSR 19");
        Assert.Equal("PORSCHE RSR 19", text.Content);
        Command("edit.undo");
        Assert.Equal("PORSCHE 19", text.Content);
        Command("edit.redo");
        Assert.Equal("PORSCHE RSR 19", text.Content);
        Assert.Same(text, Assert.Single(selection.GetSelectedShapes()));
        var propertiesPanel = (ShapePropertiesViewModel)Field(window, "_shapeProperties")!;
        Assert.False(string.IsNullOrWhiteSpace(propertiesPanel.TextFontFamily));
        Assert.False(string.IsNullOrWhiteSpace(propertiesPanel.TextFontSizePoints));
        Assert.False(string.IsNullOrWhiteSpace(propertiesPanel.PositionX));
        var originalFill = text.VisualStyle.FillColor;
        propertiesPanel.FillColor = "#E73550";
        Assert.Equal(new VectorColor(231, 53, 80), text.VisualStyle.FillColor);
        Command("edit.undo");
        Assert.Equal(originalFill, text.VisualStyle.FillColor);
        Command("edit.redo");
        Assert.Equal(new VectorColor(231, 53, 80), text.VisualStyle.FillColor);
        var decorationLayer = document.ActiveLayer;
        var visibility = window.GetVisualDescendants().OfType<Button>().Single(button =>
            AutomationProperties.GetName(button) == "Visibilité dans l’atelier" &&
            button.DataContext is ObjectBrowserLayerRowViewModel row && ReferenceEquals(row.Layer, decorationLayer));
        visibility.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(decorationLayer.IsVisible);
        Command("edit.undo");
        Assert.True(decorationLayer.IsVisible);
        await Layout();
        CenterClick(text, 1);
        Assert.Same(text, Assert.Single(selection.GetSelectedShapes()));
        technicalTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains(browser.Rows.OfType<ObjectBrowserLayerRowViewModel>(), row => row.Layer == guide);
        creationTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Same(text, Assert.Single(selection.GetSelectedShapes()));
        Capture("04-texte-edite-et-deplace");

        await Mode("UV seuls");
        Assert.Same(text, Assert.Single(selection.GetSelectedShapes()));
        Assert.All(guide.Shapes, shape => Assert.False(IsRendered(shape)));
        Assert.Equal(.78, ReferenceVisual("UvContours").Opacity);
        Assert.False(ReferenceVisual().IsHitTestVisible);
        await Mode("Création");
        Assert.True(IsRendered(text) && IsRendered(rectangle));
        var oldPosition = text.PositionX;
        center = Center(text);
        Drag(center, center + new Screen(-18, 11));
        Assert.NotEqual(oldPosition, text.PositionX);
        var oldRectangle = rectangle.PositionX;
        center = Center(rectangle);
        Drag(center, center + new Screen(15, -16));
        Assert.NotEqual(oldRectangle, rectangle.PositionX);
        Assert.Same(rectangle, Assert.Single(selection.GetSelectedShapes()));
        Capture("05-uv-deplacement");

        Tool("Ellipse", ShapeType.Ellipse);
        await Layout();
        Drag(ToScreen(At(.65, .59)), ToScreen(At(.76, .7)));
        await Layout();
        var ellipse = Assert.IsType<EllipseShape>(Assert.Single(selection.GetSelectedShapes()));
        CheckCreationLayer(ellipse);
        Assert.True(IsRendered(ellipse));
        var ellipseStart = ShapeStateCapture.Capture(ellipse);
        center = Center(ellipse);
        Drag(center, center + new Screen(17, 13));
        var ellipseMoved = ShapeStateCapture.Capture(ellipse);
        Assert.False(ellipseStart.StateEquals(ellipseMoved));
        var ellipseHandle = Handles().Handles.Single(handle => handle.Kind == TransformationHandleKind.SouthEast);
        var ellipseWidth = ellipse.Width;
        Drag(ellipseHandle.Center, ellipseHandle.Center + new Screen(23, 14));
        Assert.NotEqual(ellipseWidth, ellipse.Width);
        var ellipseResized = ShapeStateCapture.Capture(ellipse);
        Command("edit.undo");
        Assert.True(ellipseMoved.StateEquals(ShapeStateCapture.Capture(ellipse)));
        Command("edit.undo");
        Assert.True(ellipseStart.StateEquals(ShapeStateCapture.Capture(ellipse)));
        Command("edit.redo");
        Command("edit.redo");
        Assert.True(ellipseResized.StateEquals(ShapeStateCapture.Capture(ellipse)));
        Capture("05b-ellipse-modifiee");
        Tool("Plume", ShapeType.Path);
        await Layout();
        var pathStart = ToScreen(At(.20, .64));
        Drag(pathStart, pathStart + new Screen(24, 12));
        Click(ToScreen(At(.32, .70)));
        Click(ToScreen(At(.43, .65)));
        KeyPress(surface, Key.Enter);
        await Layout();
        var path = Assert.IsType<PathShape>(Assert.Single(selection.GetSelectedShapes()));
        CheckCreationLayer(path);
        Assert.True(IsRendered(path));
        Assert.NotEmpty(Handles().Handles);
        var pathBeforeMove = ShapeStateCapture.Capture(path);
        var from = NodePosition(1);
        var to = NodePosition(2);
        var segment = new Screen((from.X + to.X) / 2, (from.Y + to.Y) / 2);
        var pathOffset = new Screen(-16, 17);
        Drag(segment, segment + pathOffset);
        var pathMoved = ShapeStateCapture.Capture(path);
        Assert.False(pathBeforeMove.StateEquals(pathMoved));
        Command("edit.undo");
        Assert.True(pathBeforeMove.StateEquals(ShapeStateCapture.Capture(path)));
        Command("edit.redo");
        Assert.True(pathMoved.StateEquals(ShapeStateCapture.Capture(path)));
        Click(segment + pathOffset, 2);
        var node = NodePosition(1);
        Drag(node, node + new Screen(14, 23));
        var pathEdited = ShapeStateCapture.Capture(path);
        Assert.NotEqual(node, NodePosition(1));
        Command("edit.undo");
        Assert.True(pathMoved.StateEquals(ShapeStateCapture.Capture(path)));
        Command("edit.redo");
        Assert.True(pathEdited.StateEquals(ShapeStateCapture.Capture(path)));
        Capture("05c-plume-noeud-modifie");
        Screen NodePosition(int index)
        {
            var point = AffineGeometry.ToWorld(path, path.Nodes[index].Position);
            return ToScreen(new Screen(point.X, point.Y));
        }
        var imagePath = Path.Combine(directory, "image-recette.png");
        var imageBytes = Enumerable.Repeat(new byte[] { 36, 130, 230, 255 }, 256 * 160).SelectMany(pixel => pixel).ToArray();
        File.WriteAllBytes(imagePath, LiveryTextures.EncodePng(256, 160, imageBytes));
        await (Task)Invoke(window, "PrepareCreationImageAsync", imagePath, document.OdlId)!;
        await Layout();
        Click(ToScreen(At(.66, .56)));
        await Layout();
        var placed = Assert.IsType<ImageShape>(Assert.Single(selection.GetSelectedShapes()));
        CheckCreationLayer(placed);
        Assert.True(IsRendered(placed));
        var imageWidth = placed.Width;
        var imageResize = Handles().Handles.Single(handle => handle.Kind == TransformationHandleKind.SouthEast);
        Drag(imageResize.Center, imageResize.Center + new Screen(28, 18));
        Assert.NotEqual(imageWidth, placed.Width);
        Command("edit.undo");
        Assert.Equal(imageWidth, placed.Width);
        Command("edit.undo");
        Assert.DoesNotContain(placed, model.GetAllDocumentNodes());
        Command("edit.redo");
        Command("edit.redo");
        Assert.NotEqual(imageWidth, placed.Width);
        var selected = Assert.Single(selection.GetSelectedShapes());
        Capture("05b-image-placee");

        Assert.True(guide.IsVisible);
        if (!visibleInitially) await Mode("UV");
        Assert.Equal(technicalState, technical.Select(layer => (layer.Id, layer.IsVisible, layer.IsLocked)));
        await Mode("Texture finale");
        Assert.Same(selected, Assert.Single(selection.GetSelectedShapes()));
        Assert.False(viewport.IsVisible);
        Assert.False(window.GetVisualDescendants().OfType<Button>().Single(button =>
            Equals(button.Content, "Ressources UV")).IsEffectivelyEnabled);
        var bitmap = Assert.IsType<Bitmap>(Field(window, "_finalExportBitmap"));
        Assert.Equal(project.Width, bitmap.PixelSize.Width);
        Assert.Equal(project.Height, bitmap.PixelSize.Height);
        var profile = LiveryGames.Get(project.Game);
        object?[] prepare = [document, project, profile, null, null, null];
        Assert.Empty(Assert.IsType<System.Collections.Generic.List<string>>(Invoke(window, "PrepareLiveryPaint", prepare)));
        var paint = Assert.IsType<byte[]>(prepare[4]);
        var texture = profile.Encode(project, paint, (ImagePixels?)prepare[5]);
        var actualTexture = Path.Combine(directory, "texture-reelle-customskin.tga");
        File.WriteAllBytes(actualTexture, texture["customskin.tga"]);
        var decoded = LiveryTextures.ReadTga(actualTexture);
        using var visibleTexture = new MemoryStream();
        bitmap.Save(visibleTexture, PngBitmapEncoderOptions.Default);
        using var visible = SkiaSharp.SKBitmap.Decode(visibleTexture.ToArray());
        using var encoded = SkiaSharp.SKBitmap.Decode(LiveryTextures.EncodePng(decoded.Width, decoded.Height, decoded.CopyRgba()));
        Assert.True(visible.GetPixelSpan().SequenceEqual(encoded.GetPixelSpan()));
        Assert.Equal(technicalState, technical.Select(layer => (layer.Id, layer.IsVisible, layer.IsLocked)));
        var count = document.Layers.Sum(layer => layer.Shapes.Count);
        window.UiCommands.CreateShape.Execute(ShapeType.Rectangle);
        Command("edit.undo");
        Assert.Equal(count, document.Layers.Sum(layer => layer.Shapes.Count));
        Capture("06-export-final-lecture-seule");

        await Mode("Création");
        Assert.Same(selected, Assert.Single(selection.GetSelectedShapes()));
        var properties = (text.PositionX, text.PositionY, text.Content, text.FontSize, text.FontFamilyName,
            text.VisualStyle.FillColor, rectangle.PositionX, rectangle.PositionY, rectangle.Width, rectangle.Height);
        var textId = text.Id;
        var rectangleId = rectangle.Id;
        var imageId = placed.Id;
        var imageGeometry = placed.GetWorldBounds();
        var imageHash = placed.AvailablePixels!.ContentKey;
        Assert.True(await (Task<bool>)Invoke(window, "SaveDocumentAsync", true)!);
        using (var zip = ZipFile.OpenRead(output))
        using (var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open()))
            Assert.Equal(6, manifest.RootElement.GetProperty("schemaVersion").GetInt32());
        Invoke(window, "OnCloseWorkshopProject", null, new RoutedEventArgs());
        await Layout();
        Assert.Null(document.Livery);
        await (Task)Invoke(window, "OpenOdlProjectAsync", output)!;
        window = WorkshopRecipe.Active(window);
        document = WorkshopRecipe.DocumentOf(window);
        await Layout();
        var reopenedText = Assert.IsType<TextShape>(model.GetAllDocumentNodes().Single(shape => shape.Id == textId));
        var reopenedRectangle = Assert.IsType<RectangleShape>(model.GetAllDocumentNodes().Single(shape => shape.Id == rectangleId));
        var reopenedImage = Assert.IsType<ImageShape>(model.GetAllDocumentNodes().Single(shape => shape.Id == imageId));
        Assert.Equal(imageGeometry, reopenedImage.GetWorldBounds());
        Assert.Equal(imageHash, reopenedImage.AvailablePixels!.ContentKey);
        Assert.Equal(properties, (reopenedText.PositionX, reopenedText.PositionY, reopenedText.Content,
            reopenedText.FontSize, reopenedText.FontFamilyName, reopenedText.VisualStyle.FillColor, reopenedRectangle.PositionX,
            reopenedRectangle.PositionY, reopenedRectangle.Width, reopenedRectangle.Height));
        Assert.Equal(technicalState, document.Layers.Where(layer => technical.Any(original => original.Id == layer.Id))
            .Select(layer => (layer.Id, layer.IsVisible, layer.IsLocked)));
        Assert.Equal(beforeSource, SHA256.HashData(File.ReadAllBytes(input)));
        Capture("07-v6-reouvert");
        var savedPosition = (reopenedText.PositionX, reopenedText.PositionY);
        center = Center(reopenedText);
        Drag(center, center + new Screen(19, 13));
        var movedPosition = (reopenedText.PositionX, reopenedText.PositionY);
        Assert.NotEqual(savedPosition, movedPosition);
        Command("edit.undo");
        Assert.Equal(savedPosition, (reopenedText.PositionX, reopenedText.PositionY));
        Command("edit.redo");
        Assert.Equal(movedPosition, (reopenedText.PositionX, reopenedText.PositionY));
        Command("edit.undo");

        Screen At(double x, double y) => new(page.MinX + x * page.Width, page.MinY + y * page.Height);
        Screen ToScreen(Screen point) => viewport.ViewportState.WorldToScreen(point);
        void CheckCreationLayer(IShape shape)
        {
            Assert.Equal(creationLayer, document.ActiveLayerId);
            Assert.Equal(creationLayerCount, document.Layers.Count);
            Assert.Contains(shape, document.ActiveLayer.Shapes);
        }
        Screen Center(IShape shape)
        {
            var bounds = shape.GetWorldBounds();
            return ToScreen(new Screen(bounds.CenterX, bounds.CenterY));
        }
        void CenterClick(IShape shape, int clicks) => Click(Center(shape), clicks);
        bool IsRendered(IShape shape) => viewport.GetVisualDescendants().OfType<Control>()
            .Any(control => ReferenceEquals(control.Tag, shape));
        Image ReferenceVisual(string name = "UvContours") => viewport.GetVisualDescendants().OfType<Image>()
            .Single(image => image.Name == name);
        TransformationOverlayLayout Handles() => viewport.CurrentTransformationLayout();
        void Command(string id) => window.UiCommands.FindCommand(id)!.Execute(null);
        void Tool(string name, ShapeType fallback)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(control => control.Classes.Contains("workshop-entry") &&
                    AutomationProperties.GetName(control) == name && control.IsEffectivelyVisible);
            if (button != null) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else window.UiCommands.CreateShape.Execute(fallback);
        }
        async Task Mode(string name)
        {
            var button = window.GetLogicalDescendants().OfType<Button>().Last(control => Equals(control.Content, name));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Layout();
        }
        async Task EditText(string content)
        {
            await Layout();
            var editor = Assert.IsType<TextBox>(Field(window, "_inlineTextEditor"));
            editor.Text = content;
            await Layout();
            KeyPress(editor, Key.Enter);
            await Layout();
            Assert.Null(Field(window, "_inlineTextEditor"));
        }
        Task Layout() => Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).GetTask();
        void Capture(string name)
        {
            window.UpdateLayout();
            var size = window.ClientSize;
            var scale = window.RenderScaling;
            using var image = new RenderTargetBitmap(new PixelSize((int)(size.Width * scale), (int)(size.Height * scale)),
                new Vector(96 * scale, 96 * scale));
            image.Render(window);
            image.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        void Drag(Screen from, Screen to)
        {
            using var mouse = Mouse();
            Press(mouse, from);
            Move(mouse, to);
            Release(mouse, to);
        }
        void Click(Screen point, int clicks = 1)
        {
            using var mouse = Mouse();
            Press(mouse, point, clicks);
            Release(mouse, point);
        }
        void Press(Pointer mouse, Screen point, int clicks = 1) =>
            surface.RaiseEvent(new PointerPressedEventArgs(surface, mouse, window, InWindow(point), 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, clicks));
        void Move(Pointer mouse, Screen point) =>
            surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, mouse, window, InWindow(point), 2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        void Release(Pointer mouse, Screen point) =>
            surface.RaiseEvent(new PointerReleasedEventArgs(surface, mouse, window, InWindow(point), 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
        Screen InWindow(Screen point) => surface.TranslatePoint(point, window)!.Value;
    }

    private static Pointer Mouse() => new(Pointer.GetNextFreeId(), PointerType.Mouse, true);
    private static void KeyPress(InputElement element, Key key) =>
        element.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
    private static object? Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private static object? Invoke(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
}
