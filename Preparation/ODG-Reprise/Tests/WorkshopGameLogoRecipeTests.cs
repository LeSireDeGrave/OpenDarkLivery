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
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class WorkshopGameLogoRecipeTests
{
    [Fact]
    public async Task WindowsGameSelection()
    {
        var directory = Environment.GetEnvironmentVariable("ODL_NATIVE_GAME_LOGO_DIR");
        if (directory == null || !OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(directory);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(directory, "state-" + Guid.NewGuid().ToString("N")));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var app = (App)Application.Current!;
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!;
                        try { await CheckSelection(app, (MainWindow)lifetime.MainWindow!, directory); }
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
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    private static async Task CheckSelection(App app, MainWindow window, string directory)
    {
        var start = typeof(MainWindow).GetMethod("BeginWorkshopCreation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var profiles = LiveryGames.Profiles.ToArray();
        var source = Path.Combine(directory, "specimen.png");
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
        window.WindowState = WindowState.Normal;
        await Layout();

        app.ThemeService.SetMode(ThemeMode.Sport);
        start.Invoke(window, [false, null, null]);
        await Layout();
        Assert.All(Cards(), card => Assert.Null(Logo(card).Source));
        await Capture("Sport-1920-noms", 1920, 1080);

        if (Environment.GetEnvironmentVariable("ODL_NATIVE_GAME_LOGO_LIBRARY") is { } originalLibrary)
        {
            foreach (var game in profiles)
            foreach (var light in new[] { false, true })
            {
                var target = WorkshopGameLogos.PathFor(game.Id, light);
                var original = Path.Combine(originalLibrary, Path.GetFileName(target));
                using var image = SKBitmap.Decode(original);
                Assert.NotNull(image);
                Assert.InRange(image.Width, 500, 4096);
                Assert.Contains(image.Pixels, pixel => pixel.Alpha == 0);
                Assert.Contains(image.Pixels, pixel => pixel.Alpha == 255);
                WorkshopGameLogos.Associate(game.Id, light, original);
                Assert.Equal(File.ReadAllBytes(original), File.ReadAllBytes(target));
            }

            start.Invoke(window, [false, null, null]);
            foreach (var mode in new[] { ThemeMode.Sport, ThemeMode.Light, ThemeMode.System })
            {
                app.ThemeService.SetMode(mode);
                await Layout();
                var cardsWithLogos = Cards();
                Assert.Equal(profiles.Select(game => game.Name), cardsWithLogos.Select(AutomationProperties.GetName));
                var light = window.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
                for (var index = 0; index < cardsWithLogos.Length; index++)
                {
                    var shown = Logo(cardsWithLogos[index]);
                    using var expected = WorkshopGameLogos.Load(profiles[index].Id, light);
                    Assert.NotNull(expected);
                    Assert.True(shown.IsVisible);
                    Assert.Equal(Stretch.Uniform, shown.Stretch);
                    using var expectedBytes = new MemoryStream();
                    using var shownBytes = new MemoryStream();
                    expected.Save(expectedBytes, PngBitmapEncoderOptions.Default);
                    Assert.IsType<Bitmap>(shown.Source).Save(shownBytes, PngBitmapEncoderOptions.Default);
                    Assert.Equal(expectedBytes.ToArray(), shownBytes.ToArray());
                }
                await Capture($"{mode}-1920-logos-originaux", 1920, 1080);
            }
            return;
        }

        for (var index = 0; index < profiles.Length; index++)
        {
            foreach (var light in new[] { false, true })
            {
                MakePng(source, index, light, transparent: true);
                WorkshopGameLogos.Associate(profiles[index].Id, light, source);
                Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(WorkshopGameLogos.PathFor(profiles[index].Id, light)));
            }
        }
        MakePng(source, 0, false, transparent: false);
        Assert.Throws<InvalidDataException>(() => WorkshopGameLogos.Associate(profiles[0].Id, false, source));

        start.Invoke(window, [false, null, null]);
        await Layout();
        CheckCards(false);
        await Capture("Sport-1920-png-recette", 1920, 1080);
        await Capture("Sport-3440-png-recette", 3440, 1440);
        await Capture("Sport-900-png-recette", 900, 700);
        var cards = Cards();
        var entries = cards.Select(card => Assert.IsType<StackPanel>(card.Parent)).ToArray();
        Assert.Equal(3, Assert.IsType<UniformGrid>(entries[0].Parent).Columns);
        Assert.Equal(entries[0].Bounds.Y, entries[2].Bounds.Y);
        Assert.True(entries[3].Bounds.Y > entries[2].Bounds.Y);

        app.ThemeService.SetMode(ThemeMode.Light);
        await Layout();
        CheckCards(true);
        await Capture("Clair-1920-png-recette", 1920, 1080);
        app.ThemeService.SetMode(ThemeMode.System);
        await Layout();
        CheckCards(window.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light);
        await Capture("Systeme-1920-png-recette", 1920, 1080);

        Assert.True(cards[0].Focus(NavigationMethod.Tab));
        var move = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right };
        cards[0].RaiseEvent(move);
        Assert.True(move.Handled);
        Assert.Same(cards[1], window.FocusManager!.GetFocusedElement());
        PressSpace(cards[1]);
        await Layout();
        Assert.True(Cards()[1].IsChecked);
        Assert.Contains(window.GetVisualDescendants().OfType<ToggleButton>(), card => card.Classes.Contains("workshop-choice"));

        app.ThemeService.SetMode(ThemeMode.Sport);
        start.Invoke(window, [false, null, null]);
        await Layout();
        cards = Cards();
        cards[0].IsEnabled = false;
        await Layout();
        Assert.Equal(0.5, cards[0].Opacity);
        ClickButton(cards[2], window);
        await Layout();
        Assert.True(Cards()[2].IsChecked);
        Assert.Contains(window.GetVisualDescendants().OfType<ToggleButton>(), card => card.Classes.Contains("workshop-choice"));
        await Capture("Sport-1920-apres-selection", 1920, 1080);

        var manage = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Logos locaux…"));
        ClickButton(manage, window);
        await Layout();
        var lifetime = (IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!;
        var dialog = Assert.Single(lifetime.Windows, child => child.Name == "WorkshopGameLogoSettings");
        var games = Assert.Single(dialog.GetVisualDescendants().OfType<ComboBox>());
        Assert.Equal(2, games.SelectedIndex);
        var remove = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetName(button) == "Retirer le logo · Sombre et Sport");
        Assert.True(remove.IsEnabled);
        ClickButton(remove, dialog);
        Assert.False(File.Exists(WorkshopGameLogos.PathFor(profiles[2].Id, false)));
        Assert.True(File.Exists(WorkshopGameLogos.PathFor(profiles[2].Id, true)));
        dialog.Close();
        await Layout();
        Assert.Null(Logo(Cards()[2]).Source);

        ToggleButton[] Cards() => window.GetVisualDescendants().OfType<ToggleButton>()
            .Where(card => card.Classes.Contains("workshop-game-card")).ToArray();

        static Image Logo(ToggleButton card) => card.GetVisualDescendants().OfType<Image>()
            .Single(image => image.Name == "WorkshopGameLogo");

        void CheckCards(bool light)
        {
            var displayed = Cards();
            Assert.Equal(profiles.Select(game => game.Name), displayed.Select(AutomationProperties.GetName));
            for (var index = 0; index < displayed.Length; index++)
            {
                var logo = Logo(displayed[index]);
                Assert.True(logo.IsVisible);
                Assert.Equal(Stretch.Uniform, logo.Stretch);
                var size = Assert.IsType<Bitmap>(logo.Source).PixelSize;
                Assert.Equal(FixtureWidth(index, light) - 8, size.Width);
                Assert.Equal(56 + index * 7, size.Height);
            }
        }

        Task Layout() => Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle).GetTask();

        async Task Capture(string name, int width, int height)
        {
            window.Width = width;
            window.Height = height;
            await Layout();
            var root = Assert.IsAssignableFrom<Control>(window.Content);
            Assert.InRange(root.Bounds.Width, width - 2, width + 2);
            Assert.InRange(root.Bounds.Height, height - 2, height + 2);
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private static void PressSpace(ToggleButton card)
    {
        card.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        card.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
    }

    private static void ClickButton(Button button, Window window)
    {
        using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var position = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        button.RaiseEvent(new PointerPressedEventArgs(button, mouse, window, position, 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        button.RaiseEvent(new PointerReleasedEventArgs(button, mouse, window, position, 2,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
    }

    private static int FixtureWidth(int index, bool light) => 235 + index * 33 + (light ? 10 : 0);

    private static void MakePng(string path, int index, bool light, bool transparent)
    {
        using var bitmap = new SKBitmap(FixtureWidth(index, light), 64 + index * 7);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(transparent ? SKColors.Transparent : SKColors.White);
        using var paint = new SKPaint { Color = light ? SKColors.DarkSlateBlue : SKColors.LightBlue, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(4, 4, 41, bitmap.Height - 4), 8, 8, paint);
        using var font = new SKFont(SKTypeface.Default, 21);
        canvas.DrawText("PNG DE RECETTE", 52, bitmap.Height / 2 + 7, SKTextAlign.Left, font, paint);
        canvas.DrawCircle(bitmap.Width - 9, bitmap.Height / 2f, 5, paint);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path);
        png.SaveTo(output);
    }
}
