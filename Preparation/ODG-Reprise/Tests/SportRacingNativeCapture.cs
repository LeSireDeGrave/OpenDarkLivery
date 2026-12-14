using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SportRacingNativeCapture
{
    [Fact]
    public async Task CaptureWindowsClient()
    {
        var directory = Environment.GetEnvironmentVariable("ODL_NATIVE_THEME_DIR");
        if (directory == null || !OperatingSystem.IsWindows()) return;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var data = Path.GetFullPath(Path.Combine(directory, "native-test-state"));
                CandidatePaths.UseDataDirectory(data);
                var preferences = new JsonThemePreferenceStore(Path.Combine(data, "OpenDarkLivery.Candidate", "ui-preferences.json"));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                    .AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                    {
                        var app = (App)Application.Current!;
                        var lifetime = (IClassicDesktopStyleApplicationLifetime)app.ApplicationLifetime!;
                        try
                        {
                            var window = Assert.IsType<MainWindow>(lifetime.MainWindow);
                            await Task.Delay(850);
                            var handle = window.TryGetPlatformHandle();
                            Assert.NotNull(handle);
                            Assert.NotEqual(IntPtr.Zero, handle.Handle);
                            app.ThemeService.SetMode(ThemeMode.System);
                            var settings = app.PlatformSettings!;
                            var windowsIsDark = settings.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
                            await CheckTheme(windowsIsDark ? ThemeVariant.Dark : ThemeVariant.Light,
                                windowsIsDark ? "#161617" : "#F2F2F1");
                            var splitButton = window.FindControl<SplitButton>("QuickThemeButton")!;
                            var quickMenu = Assert.IsType<MenuFlyout>(splitButton.Flyout);
                            var click = typeof(MenuItem).GetMethod("Avalonia.Controls.IMenuItem.RaiseClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
                            foreach (var choice in new[] { ThemeMode.Sport, ThemeMode.Light })
                            {
                                var quickChoice = Assert.Single(quickMenu.Items.OfType<MenuItem>(),
                                    item => item.Name == $"QuickTheme{choice}MenuItem");
                                click.Invoke(quickChoice, null);
                                await CheckTheme(choice == ThemeMode.Sport ? App.SportTheme : ThemeVariant.Light,
                                    choice == ThemeMode.Sport ? "#300E17" : "#F2F2F1");
                                Assert.True(quickChoice.IsChecked);
                                Assert.True(window.FindControl<MenuItem>($"Theme{choice}MenuItem")!.IsChecked);
                                Assert.Equal(choice, preferences.Load());
                                click.Invoke(window.FindControl<MenuItem>("ThemeSystemMenuItem"), null);
                                windowsIsDark = settings.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
                                await CheckTheme(windowsIsDark ? ThemeVariant.Dark : ThemeVariant.Light,
                                    windowsIsDark ? "#161617" : "#F2F2F1");
                            }

                            var notify = typeof(App).GetMethod("OnPlatformColorsChanged", BindingFlags.Instance | BindingFlags.NonPublic);
                            Assert.NotNull(notify);
                            var listener = notify.CreateDelegate<EventHandler<PlatformColorValues>>(app);
                            // Keep the real setting from superseding the synthetic notifications
                            // when Win32 reapplies non-client appearance to the capture window.
                            settings.ColorValuesChanged -= listener;
                            SetPlatformTheme(PlatformThemeVariant.Light);
                            await Capture("Systeme-Clair", ThemeVariant.Light, "#F2F2F1");
                            SetPlatformTheme(PlatformThemeVariant.Dark);
                            await Capture("Systeme-Noir-et-Or", ThemeVariant.Dark, "#161617");
                            Assert.Equal(ThemeMode.System, preferences.Load());
                            SetPlatformTheme(PlatformThemeVariant.Light);
                            await CheckTheme(ThemeVariant.Light, "#F2F2F1");
                            SetPlatformTheme(PlatformThemeVariant.Dark);

                            app.ThemeService.SetMode(ThemeMode.Light);
                            await Capture("Clair-Rallye", ThemeVariant.Light, "#F2F2F1");
                            Assert.Equal(ThemeMode.Light, preferences.Load());
                            SetPlatformTheme(PlatformThemeVariant.Light);
                            await CheckTheme(ThemeVariant.Light, "#F2F2F1");

                            app.ThemeService.SetMode(ThemeMode.Sport);
                            await Capture("Sport-Racing", App.SportTheme, "#300E17");
                            Assert.Equal(ThemeMode.Sport, preferences.Load());
                            SetPlatformTheme(PlatformThemeVariant.Dark);
                            await CheckTheme(App.SportTheme, "#300E17");

                            void SetPlatformTheme(PlatformThemeVariant mode)
                            {
                                listener(settings, settings.GetColorValues() with { ThemeVariant = mode });
                                if (app.ThemeService.CurrentMode == ThemeMode.System)
                                    Assert.Equal((ThemeVariant)mode, app.RequestedThemeVariant);
                            }

                            async Task CheckTheme(ThemeVariant variant, string background)
                            {
                                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
                                Assert.Equal(variant, window.ActualThemeVariant);
                                Assert.Equal(Color.Parse(background), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
                            }

                            async Task Capture(string name, ThemeVariant variant, string background)
                            {
                                await CheckTheme(variant, background);
                                var size = window.ClientSize;
                                var scaling = window.RenderScaling;
                                Assert.True(size.Width > 500 && size.Height > 300);
                                using var client = new RenderTargetBitmap(
                                    new PixelSize((int)Math.Round(size.Width * scaling), (int)Math.Round(size.Height * scaling)),
                                    new Vector(96 * scaling, 96 * scaling));
                                client.Render(window);
                                client.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
                            }
                        }
                        catch (Exception ex) { finished.TrySetException(ex); }
                        finally { lifetime.Shutdown(); }
                    }, DispatcherPriority.ApplicationIdle))
                    .StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                finished.TrySetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(35));
        Assert.True(File.Exists(Path.Combine(directory, "Sport-Racing.png")));
    }
}
