using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using OpenDarkLivery.Candidate.ViewModels;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SportNativeVisualEvidenceTests
{
    [Fact]
    public async Task RenderSportOnWindowsBackend()
    {
        var path = Environment.GetEnvironmentVariable("ODL_WIN32_PREVIEW");
        if (path == null || !OperatingSystem.IsWindows()) return;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiThread = new Thread(() =>
        {
            MainWindow? window = null;
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(Path.GetDirectoryName(path)!, "win32-state"));
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().UseReactiveUI().SetupWithoutStarting();
                var app = (App)Application.Current!;
                app.ThemeService.SetMode(ThemeMode.Sport);
                window = new MainWindow { WindowState = WindowState.Normal, Width = 1400, Height = 940 };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var model = (MainWindowViewModel)window.DataContext!;
                AddBand("#29282B", 190, 30);
                var selected = AddBand("#D00016", 224, 22);
                AddBand("#A2A0A0", 253, 6);
                const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(MainWindow).GetMethod("RedrawShapes", privateInstance)!.Invoke(window, null);
                var selection = (Core.Services.ISelectionService)typeof(MainWindow)
                    .GetField("_selectionService", privateInstance)!.GetValue(window)!;
                selection.ReplaceSelection([selected]);
                Assert.Same(selected, Assert.Single(selection.GetSelectedShapes()));
                window.FindControl<CanvasViewportControl>("CanvasViewport")!.FitWorkspace();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var handle = window.TryGetPlatformHandle();
                Assert.NotNull(handle);
                Assert.Equal("HWND", handle.HandleDescriptor);
                Assert.Equal(App.SportTheme, window.ActualThemeVariant);
                var scale = window.RenderScaling;
                var size = new PixelSize((int)Math.Ceiling(window.ClientSize.Width * scale),
                    (int)Math.Ceiling(window.ClientSize.Height * scale));
                var properties = window.FindControl<ShapePropertiesControl>("ShapePropertiesView")!;
                var brush = Assert.IsType<DrawingBrush>(SemanticThemeResource.GetBrush(properties, "ShellRallyPropertiesBrush"));
                var artwork = Assert.Single(properties.GetVisualDescendants().OfType<Border>(), b => ReferenceEquals(b.Background, brush));
                Assert.False(artwork.IsHitTestVisible);
                Assert.False(artwork.IsVisible);
                Capture(path);
                selection.ReplaceSelection([]);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(artwork.IsVisible);
                Capture(Path.Combine(Path.GetDirectoryName(path)!, "Sport-Win32-Vehicule.png"));
                window.Close();
                completed.SetResult();

                void Capture(string destination)
                {
                    using var output = new RenderTargetBitmap(size, new Avalonia.Vector(96 * scale, 96 * scale));
                    output.Render(window);
                    output.Save(destination, PngBitmapEncoderOptions.Default);
                }

                Core.PathShape AddBand(string color, double y, double height)
                {
                    var shape = new Core.PathShape([new(46, y + 29), new(348, y - 30),
                        new(317, y + height - 30), new(46, y + height + 29)], true);
                    shape.VisualStyle.FillColor = Core.VectorColor.Parse(color);
                    shape.VisualStyle.FillEnabled = true;
                    shape.VisualStyle.Stroke.IsEnabled = false;
                    model.AddShape(shape);
                    return shape;
                }
            }
            catch (Exception error)
            {
                completed.TrySetException(error);
            }
        }) { IsBackground = true };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }
}
