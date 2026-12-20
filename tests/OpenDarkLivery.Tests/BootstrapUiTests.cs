using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using OpenDarkLivery.App.Views;
using OpenDarkLivery.App.Viewport;
using OpenDarkLivery.Core;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<OpenDarkLivery.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

[Collection("Avalonia UI")]
public class BootstrapUiTests
{
    [Fact]
    public async Task CommandsPointerNavigationRenderingAndCancel()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(async () =>
        {
            var w = new MainWindow(new ProjectDialogsFake { Choice = OpenDarkLivery.App.UnsavedChoice.Discard }); w.Show(); w.UpdateLayout();
            void Click(string name) => w.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Point Screen(double x, double y) => w.Canvas.TranslatePoint(w.Canvas.Camera.WorldToScreen(new Point(x, y)), w)!.Value;
            Click("RectangleButton"); var original = w.Document.Items.Single();
            var p = Screen(70, 70); var q = Screen(110, 90);
            w.MouseDown(p, MouseButton.Left); w.MouseMove(q); w.MouseUp(q, MouseButton.Left);
            Assert.Equal(original.Transform.E + 40, w.Document.Items[0].Transform.E, 5);
            Assert.Equal(2, w.Document.History.UndoCount);
            Click("UndoButton"); Assert.Equal(original, w.Document.Items[0]);
            Click("RedoButton"); Assert.NotEqual(original, w.Document.Items[0]);
            var moved = w.Document.Items[0];
            w.MouseDown(q, MouseButton.Left); w.MouseMove(Screen(160, 120)); w.Canvas.CancelGesture();
            Assert.Equal(moved, w.Document.Items[0]); Assert.Equal(2, w.Document.History.UndoCount);
            var camera = w.Canvas.Camera; var origin = camera.ScreenOrigin;
            var empty = Screen(400, 300);
            w.MouseDown(empty, MouseButton.Middle); w.MouseMove(empty + new Vector(30, 20)); w.MouseUp(empty + new Vector(30, 20), MouseButton.Middle);
            Assert.Equal(origin.X + 30, camera.ScreenOrigin.X, 5);
            var beforeZoom = camera.Zoom; w.MouseWheel(empty, new Vector(0, 1)); Assert.True(camera.Zoom > beforeZoom);
            Assert.Equal(2, w.Document.History.UndoCount);
            Click("RotateButton"); Click("GrowButton"); Click("TextButton");
            using var frame = w.CaptureRenderedFrame(); Assert.NotNull(frame); Assert.True(frame.PixelSize.Width > 0);
            var dir = Environment.GetEnvironmentVariable("ODL_TEST_OUTPUT") ?? Path.Combine(Environment.CurrentDirectory, "artifacts", "qualification"); Directory.CreateDirectory(dir);
            using (var output = File.Create(Path.Combine(dir, "bootstrap-headless.png"))) frame.Save(output, PngBitmapEncoderOptions.Default);
            w.Document.Select([]);
            w.MouseDown(Screen(0, 0), MouseButton.Left); w.MouseMove(Screen(350, 250)); w.MouseUp(Screen(350, 250), MouseButton.Left);
            Assert.Equal(2, w.Document.Selection.Count);
            Click("DeleteButton"); Assert.Empty(w.Document.Items); Click("UndoButton"); Assert.Equal(2, w.Document.Items.Count);
            w.Close(); await w.LastProjectOperation;
            return 0;
        }, CancellationToken.None);
    }
    [Fact]
    public void CameraAnchorSelectionAndWheelRemainIndependent()
    {
        var c = new ViewportState(); c.FitWorldSize(800, 500, new Size(1000, 700), 30); c.SetCurrentZoomAsReference();
        var anchor = new Point(237, 141); var before = c.ScreenToWorld(anchor); c.ZoomAt(anchor, 2);
        var after = c.ScreenToWorld(anchor); Assert.Equal(before.X, after.X, 8); Assert.Equal(before.Y, after.Y, 8);
        var r = SelectionDragCoordinates.Calculate(c, new Point(200, 200), new Point(100, 100));
        Assert.Equal(100, r.ScreenBounds.Width); Assert.True(r.WorldBounds.Width > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.PanBy(new Point(double.NaN, 0)));
        var wheel = new WheelInputNormalizer(); Assert.Equal(WheelIntent.None, wheel.Normalize(0, .001));
        Assert.Equal(WheelIntent.Increment, wheel.Normalize(0, .01)); Assert.Equal(WheelIntent.Decrement, wheel.Normalize(-1, 0));
    }
    [Fact]
    public async Task ImageDecodeRenderUndoAndSmallWindow()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(async () =>
        {
            using var bitmap = new SkiaSharp.SKBitmap(32, 16);
            bitmap.Erase(SkiaSharp.SKColors.LimeGreen);
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            var bytes = encoded.ToArray(); var image = OpenDarkLivery.App.ImageImport.Inspect(bytes);
            Assert.Equal(32, image.Width); Assert.Equal(16, image.Height);
            Assert.Throws<ArgumentException>(() => OpenDarkLivery.App.ImageImport.Inspect(new byte[] { 1, 2, 3 }));
            var w = new MainWindow(new ProjectDialogsFake { Choice = OpenDarkLivery.App.UnsavedChoice.Discard }) { Width = 640, Height = 420 }; w.Show(); w.UpdateLayout();
            w.Document.Add(ItemKind.Image, image: image.Asset, width: 160, height: 80);
            var added = w.Document.Items.Single();
            w.FindControl<Button>("RotateButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            using var frame = w.CaptureRenderedFrame(); Assert.NotNull(frame);
            var pixels = new byte[frame.PixelSize.Width * frame.PixelSize.Height * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { frame.CopyPixels(new PixelRect(frame.PixelSize), handle.AddrOfPinnedObject(), pixels.Length, frame.PixelSize.Width * 4); }
            finally { handle.Free(); }
            Assert.True(Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 1] > 150 && pixels[i * 4] < 100 && pixels[i * 4 + 2] < 100) > 200);
            w.Document.History.Undo(); Assert.Equal(added, w.Document.Items.Single());
            w.Document.History.Undo(); Assert.Empty(w.Document.Items);
            w.Document.History.Redo(); Assert.Same(image.Asset, w.Document.Items.Single().Image);
            foreach (var name in new[] { "RectangleButton", "FitButton", "TextContentInput", "ApplyTextButton", "Status" })
            {
                var control = w.FindControl<Control>(name)!;
                var position = control.TranslatePoint(default, w)!.Value;
                Assert.InRange(position.X, 0, w.ClientSize.Width);
                Assert.InRange(position.Y + control.Bounds.Height, 0, w.ClientSize.Height + 1);
            }
            w.Close(); await w.LastProjectOperation;
            return 0;
        }, CancellationToken.None);
    }
}
