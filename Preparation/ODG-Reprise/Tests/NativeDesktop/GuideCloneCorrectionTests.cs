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
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Core.Services;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    [Theory]
    [InlineData(GuideOrientation.Horizontal)]
    [InlineData(GuideOrientation.Vertical)]
    public void GuideCloneCorrectionsFollowTheMasterAndSurviveV6(GuideOrientation orientation)
    {
        var document = new Document();
        var guide = new WorkspaceGuide(orientation, 114) { Symmetry = new(IsLive: true) };
        document.Guides.Add(guide);
        var image = new ImageShape(ImagePixels.FromRgba(2, 1, [255, 0, 0, 255, 0, 128, 255, 255]), new(26, 21));
        image.Resize(22, 7);
        var text = new TextShape(new(42, 34), "PX 07");
        var triangle = ShapeCatalog.CreateDefault(ShapeType.Triangle, new(36, 45));
        var source = new GroupShape([image, text, triangle]);
        var parent = new GroupShape([source])
        {
            DocumentTransform = DocumentAffine.Translation(19, 23) * DocumentAffine.Rotation(12)
        };
        document.ActiveLayer.AddShape(parent);
        new GuideDuplication(document, guide, guide.Symmetry!, [source]).Apply(_ => { });
        var clone = Assert.Single(LinkedCloneService.ClonesOf(document, source));
        var projected = clone.GetWorldBounds();
        clone.Translate(5, -12);
        clone.Rotate(26);
        var rotated = clone.GetWorldBounds();
        clone.Resize(rotated.Width * 1.24, rotated.Height * .81);
        var corrected = clone.GetWorldBounds();
        Assert.Equal(projected.CenterX + 5, corrected.CenterX, 7);
        Assert.Equal(projected.CenterY - 12, corrected.CenterY, 7);
        Assert.Equal(rotated.Width * 1.24, clone.Width, 6);
        Assert.Equal(rotated.Height * .81, clone.Height, 6);
        var corrections = clone.Transform;

        AffineGeometry.ApplyWorld([source], DocumentAffine.Translation(16, 8));
        text.Content = "PX 001B";
        var replacement = ImagePixels.FromRgba(2, 1, [0, 255, 0, 255, 0, 128, 255, 255]);
        image.SetEmbedded(replacement);
        var materialized = Assert.IsAssignableFrom<IGroupShape>(clone.Materialize());
        Assert.Equal("PX 001B", materialized.Children.OfType<ITextShape>().Single().Content);
        Assert.True(materialized.Children.OfType<ImageShape>().Single().Pixels.ContentEquals(replacement));
        Assert.Equal(corrections, clone.Transform);
        var axis = orientation == GuideOrientation.Horizontal ? ReflectionAxis.Horizontal(114) : ReflectionAxis.Vertical(114);
        var masterBounds = source.GetWorldBounds();
        var target = axis.Reflect(new(masterBounds.CenterX, masterBounds.CenterY));
        var updated = clone.GetWorldBounds();
        Assert.Equal(target.X + 5, updated.CenterX, 7);
        Assert.Equal(target.Y - 12, updated.CenterY, 7);
        using var buffer = new MemoryStream();
        OdlArchive.Write(buffer, OdlGraphMapper.Capture(document));
        var reopened = OdlArchive.Read(buffer).Document;
        var linked = Assert.Single(LinkedCloneService.Leaves(reopened).OfType<LinkedCloneShape>());
        Assert.Equal(corrections, linked.Transform);
        Assert.Equal(source.Id, linked.Source.Id);
        Assert.Equal(updated, linked.GetWorldBounds());
        var depth = reopened.History.UndoCount;
        linked.EditingLocks = ShapeEditingLocks.Rotation;
        Assert.False(LinkedCloneService.CanResetSymmetry(reopened, linked));
        LinkedCloneService.ResetSymmetry(reopened, linked);
        Assert.Equal(depth, reopened.History.UndoCount);
        linked.EditingLocks = ShapeEditingLocks.None;
        LinkedCloneService.ResetSymmetry(reopened, linked);
        Assert.Equal(depth + 1, reopened.History.UndoCount);
        Assert.Equal(target.X, linked.PositionX, 7);
        Assert.Equal(target.Y, linked.PositionY, 7);
        Assert.Equal(0, linked.RotationDegrees);
        Assert.Null(linked.Transform.GuideDimensions);
        Assert.False(LinkedCloneService.CanResetSymmetry(reopened, linked));
        Assert.Equal(source.Id, linked.SourceId);
        reopened.History.Undo();
        Assert.Equal(corrections, linked.Transform);
        reopened.History.Redo();
        Assert.Null(linked.Transform.GuideDimensions);
        reopened.History.Undo();
        var independent = LinkedCloneService.BreakLink(reopened, linked);
        Assert.Equal(updated.CenterX, independent.GetWorldBounds().CenterX, 7);
        Assert.Equal(updated.CenterY, independent.GetWorldBounds().CenterY, 7);
    }

    [Fact]
    [Trait("Qualification", "GuideSymmetryWindows")]
    public async Task GuideCloneCorrectionsAdjustLinkedOrecaOnWindows()
    {
        var input = Environment.GetEnvironmentVariable("ODL_CLONE_CORRECTION_SOURCE");
        var output = Environment.GetEnvironmentVariable("ODL_CLONE_CORRECTION_OUTPUT");
        if (!OperatingSystem.IsWindows() || input == null || output == null) return;
        Directory.CreateDirectory(output);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var previous = CandidatePaths.DataDirectory;
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "etat-isole"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Recipe((MainWindow)desktop.MainWindow!); }
                    catch (Exception error) { done.TrySetException(error); }
                    finally { desktop.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
            finally { CandidatePaths.UseDataDirectory(previous); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(2));

        async Task Recipe(MainWindow editor)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            App.SetLanguage("fr");
            editor.WindowState = WindowState.Normal;
            editor.Width = 1650;
            editor.Height = 1050;
            editor.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            editor.OdlMessageForTests = (title, message) => throw new IOException(title + " · " + message);
            await (Task)Call(editor, "OpenOdlProjectAsync", input)!;
            await Layout(editor);
            var document = DocumentOf(editor);
            Assert.Equal("oreca_07", document.Livery!.Vehicle);
            foreach (var existing in document.Guides) existing.IsLocked = true;
            var guide = new WorkspaceGuide(GuideOrientation.Horizontal, 460) { Name = "Flancs Oreca", Symmetry = new(IsLive: true) };
            document.Guides.Add(guide);
            var master = Assert.Single(LinkedCloneService.Leaves(document), shape => shape.Name == "PX nez");
            var selection = (ISelectionService)typeof(MainWindow).GetField("_selectionService", flags)!.GetValue(editor)!;
            new GuideDuplication(document, guide, guide.Symmetry!, [master]).Apply(selection.ReplaceSelection);
            var clone = Assert.Single(LinkedCloneService.ClonesOf(document, master));
            Call(editor, "RefreshAfterHistory");
            var viewport = editor.FindControl<CanvasViewportControl>("CanvasViewport")!;
            var fit = Assert.Single(editor.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Cadrer l'UV"));
            fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Layout(editor);
            var browser = editor.FindControl<ObjectBrowserControl>("ObjectBrowserView")!;
            var model = (ObjectBrowserViewModel)browser.DataContext!;
            var layer = DocumentHierarchyLocator.Find(document, clone)!.Layer;
            if (!model.Rows.OfType<ObjectBrowserShapeRowViewModel>().Any(r => r.Shape == clone)) model.ToggleLayerContents(layer);
            var cloneRow = Assert.Single(model.Rows.OfType<ObjectBrowserShapeRowViewModel>(), r => r.Shape == clone);
            Assert.Equal("link", cloneRow.TypeIcon);
            Assert.Contains("Clone symétrique lié · Source : PX nez", cloneRow.LinkToolTip);
            await Layout(editor);
            Assert.Contains(browser.GetVisualDescendants().OfType<OpenDarkIcon>(), icon => icon.Key == "link" && ToolTip.GetTip(icon) is string tip && tip.Contains("PX nez"));

            var before = clone.GetWorldBounds();
            var history = document.History.UndoCount;
            Drag(viewport.ViewportState.WorldToScreen(new(before.CenterX, before.CenterY)), new(14, -9));
            Assert.Equal(history + 1, document.History.UndoCount);
            var moved = clone.GetWorldBounds();
            Assert.InRange(Math.Abs(moved.CenterX - before.CenterX), 1, 150);
            Assert.True(editor.UiCommands.TryExecute("edit.undo"));
            Assert.Equal(before, clone.GetWorldBounds());
            Assert.True(editor.UiCommands.TryExecute("edit.redo"));
            Assert.Equal(moved, clone.GetWorldBounds());
            var rotation = TransformationOverlayLayoutCalculator.Calculate(clone, viewport.ViewportState)
                .Handles.Single(h => h.Kind == TransformationHandleKind.Rotation);
            Drag(rotation.Center, new(14, 8));
            Assert.InRange(clone.RotationDegrees, 1, 359);
            var sizeBefore = clone.Width;
            var east = TransformationOverlayLayoutCalculator.Calculate(clone, viewport.ViewportState)
                .Handles.Single(h => h.Kind == TransformationHandleKind.East);
            Drag(east.Center, new(14, 0));
            Assert.True(clone.Width > sizeBefore);
            Assert.NotNull(clone.Transform.GuideDimensions);
            var corrections = clone.Transform;
            var affine = clone.DocumentTransform;
            var adjusted = clone.GetWorldBounds();
            AffineGeometry.ApplyWorld([master], DocumentAffine.Translation(10, -8));
            master.VisualStyle.Opacity = .62;
            document.NotifyModified();
            Call(editor, "RefreshAfterHistory");
            Assert.Equal(.62, clone.VisualStyle.Opacity);
            Assert.Equal(adjusted.CenterX + 10, clone.PositionX, 7);
            Assert.Equal(adjusted.CenterY + 8, clone.PositionY, 7);
            Assert.Equal(corrections, clone.Transform);
            Assert.Equal(affine, clone.DocumentTransform);
            await Layout(editor);
            Assert.True(CaptureNativeClient(editor, Path.Combine(output, "01-oreca-clone-lie-corrige.png")));

            if (Environment.GetEnvironmentVariable("ODL_CLONE_CAPTURE_TEXTURE") == "1")
            {
                var livery = document.Livery!;
                var profile = LiveryGames.Get(livery);
                var (width, height) = profile.OutputSize(livery);
                var overlay = LiveryTextures.TechnicalImage(document, livery.ProtectedLayer, livery.ProtectedHash);
                var exported = editor.CaptureLiveryPaint(document, livery, overlay, width, height,
                    preserveAlpha: profile.PreserveAlpha(livery));
                var png = MainWindow.WriteLiveryTexture(Path.Combine(output, "Oreca-001D.png"), width, height, exported);
                Assert.True(exported.AsSpan().SequenceEqual(LiveryTextures.ReadPng(png).CopyRgba()));
                if (Environment.GetEnvironmentVariable("ODL_CLONE_CAPTURE_AMS2") == "1")
                {
                    var ams2 = Assert.IsType<Automobilista2Profile>(profile);
                    var body = ams2.Encode(livery, exported, null)["body.dds"];
                    Assert.Equal("DXT1", System.Text.Encoding.ASCII.GetString(body, 84, 4));
                    Assert.Equal(width, BitConverter.ToInt32(body, 16));
                    Assert.Equal(height, BitConverter.ToInt32(body, 12));
                    File.WriteAllBytes(Path.Combine(output, "Oreca-PX-001E.dds"), body);
                }
                var page = document.PageBounds;
                var bounds = clone.GetWorldBounds();
                var left = (int)Math.Floor((bounds.MinX - page.MinX) / page.Width * width);
                var top = (int)Math.Floor((bounds.MinY - page.MinY) / page.Height * height);
                var right = (int)Math.Ceiling((bounds.MaxX - page.MinX) / page.Width * width);
                var bottom = (int)Math.Ceiling((bounds.MaxY - page.MinY) / page.Height * height);
                var area = new PixelRect(left, top, right - left, bottom - top);
                var withoutClone = editor.CaptureLiveryPaint(document, livery, overlay, width, height,
                    preserveAlpha: profile.PreserveAlpha(livery),
                    rootShapes: layer => layer.Shapes.Where(shape => shape != clone), previewArea: area);
                var withClone = editor.CaptureLiveryPaint(document, livery, overlay, width, height,
                    preserveAlpha: profile.PreserveAlpha(livery), previewArea: area);
                Assert.False(withoutClone.AsSpan().SequenceEqual(withClone));
            }

            var saved = Path.Combine(output, "Oreca 07 PX - Clone lie ajuste.odl");
            editor.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(saved);
            Assert.True(editor.UiCommands.TryExecute("file.saveAs"));
            await editor.OdlLastOperation;
            var second = (MainWindow)Call(editor, "NewWorkshopTab", true)!;
            await (Task)Call(second, "OpenOdlProjectAsync", saved)!;
            await Layout(second);
            var stored = Assert.Single(LinkedCloneService.Leaves(DocumentOf(second)).OfType<LinkedCloneShape>());
            Assert.Equal(master.Id, stored.SourceId);
            Assert.Equal(corrections, stored.Transform);
            Assert.Equal(affine, stored.DocumentTransform);
            Assert.Equal(clone.GetWorldBounds(), stored.GetWorldBounds());
            var reopenedSelection = (ISelectionService)typeof(MainWindow).GetField("_selectionService", flags)!.GetValue(second)!;
            reopenedSelection.ReplaceSelection([stored]);
            Call(second, "RefreshAfterHistory");
            Assert.True(second.UiCommands.TryExecute("clone.resetSymmetry"));
            Assert.False(second.UiCommands.TryExecute("clone.resetSymmetry"));
            Assert.Equal(0, stored.RotationDegrees);
            Assert.Null(stored.Transform.GuideDimensions);
            Assert.True(second.UiCommands.TryExecute("edit.undo"));
            Assert.Equal(corrections, stored.Transform);
            Assert.True(second.UiCommands.TryExecute("clone.unlink"));
            Assert.Empty(LinkedCloneService.Leaves(DocumentOf(second)).OfType<LinkedCloneShape>());

            void Drag(Avalonia.Point point, Avalonia.Vector delta)
            {
                var surface = viewport.InteractionSurface;
                var start = surface.TranslatePoint(point, editor)!.Value;
                var end = start + delta;
                var pointer = new Pointer(1, PointerType.Mouse, true);
                var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, editor, start, 1, pressed, KeyModifiers.None));
                surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, editor, end, 2, pressed, KeyModifiers.None));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, editor, end, 3,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            }
            object? Call(MainWindow window, string name, params object?[] args) =>
                typeof(MainWindow).GetMethod(name, flags)!.Invoke(window, args);
        }

        static Document DocumentOf(MainWindow window) => (Document)((MainWindowViewModel)window.DataContext!).Document;
        static async Task Layout(Window window)
        {
            window.UpdateLayout();
            await Task.Delay(250);
            window.UpdateLayout();
        }
    }
}
