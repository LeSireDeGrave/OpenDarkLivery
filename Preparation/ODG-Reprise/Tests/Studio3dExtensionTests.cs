// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

[Collection("Avalonia controls")]
public sealed class Studio3dExtensionTests(LiveryRecipeTestSession runtime) : IClassFixture<LiveryRecipeTestSession>
{
    [Fact]
    public void PreferencesBeforeTheExtensionDefaultToOffAndRememberAnExplicitChoice()
    {
        var path = Path.Combine(TestOutput.WorkDirectory("studio-preferences"), "shell-preferences.json");
        File.WriteAllText(path, """{"Language":"fr","RecentColors":["#112233"]}""");
        var store = new ShellPreferenceStore(path);
        var before = store.Load();
        Assert.False(before.Studio3dEnabled);
        Assert.True(store.Save(before with { Studio3dEnabled = true }));
        var enabled = store.Load();
        Assert.True(enabled.Studio3dEnabled);
        Assert.Equal(before.RecentColors, enabled.RecentColors);
        Assert.True(store.Save(enabled with { Studio3dEnabled = false }));
        Assert.False(store.Load().Studio3dEnabled);
    }

    [Fact]
    public void StudioAtlasUsesItsOwnNativeModule()
    {
        if (!OperatingSystem.IsWindows()) return;
        var uvs = new float[6];
        var charts = new int[3];
        var extent = new float[3];
        Assert.Equal(0, XatlasNative.Generate([0, 0, 0, 1, 0, 0, 0, 1, 0], 3, [0, 1, 2], 3,
            [0], 128, uvs, charts, extent));
        Assert.True(extent[0] > 0);
        Assert.All(charts, chart => Assert.True(chart >= 0));
    }

    [Fact]
    public async Task ExistingV6ReopensInFullWidthUvAndKeepsItsModelAndExportWhenToggled()
    {
        var input = Environment.GetEnvironmentVariable("ODL_V6_WITH_STUDIO");
        if (input == null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        Assert.True(await runtime.Session.Dispatch<bool>(async () =>
        {
            using var fixture = new LiveryRecipeTestWindow();
            var window = fixture.Window;
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var activePreview = typeof(MainWindow).GetField("_activeWorkshop3d", privateInstance)!;
            var mesh = typeof(MainWindow).GetField("_liveryMesh", privateInstance)!;
            var editor = window.FindControl<CanvasViewportControl>("CanvasViewport")!;
            Assert.Null(window.FindControl<MenuItem>("Studio3dExtensionMenuItem"));
            await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", privateInstance)!.Invoke(window, [input])!;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var document = (Document)fixture.Model.Document;
            var project = Assert.IsType<LiveryProject>(document.Livery);
            var attachment = Assert.IsType<OdlAttachment>(document.PortableModel);
            var hash = project.Model!.Sha256;
            Assert.False(window.Studio3dEnabled);
            Assert.Empty(PreviewMenus());
            Assert.Null(activePreview.GetValue(window));
            Assert.Null(mesh.GetValue(window));
            Assert.True(editor.IsEffectivelyVisible);
            var full = editor.Bounds.Size;
            var paddedProject = project with { UvPadding = 2 };
            byte[] Paint() => window.CaptureLiveryPaint(document, paddedProject, null, project.Width, project.Height);
            var pixels = Paint();
            Assert.Null(activePreview.GetValue(window));
            Assert.Null(mesh.GetValue(window));

            ToggleStudio();
            Assert.True(window.Studio3dEnabled);
            Assert.True(Assert.Single(PreviewMenus()).IsVisible);
            while (activePreview.GetValue(window) == null)
                await Task.Delay(25, timeout.Token);
            Assert.IsType<LiveryPreviewControl>(activePreview.GetValue(window));
            Assert.True(pixels.AsSpan().SequenceEqual(Paint()));

            ToggleStudio();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(window.Studio3dEnabled);
            Assert.False(Assert.Single(PreviewMenus()).IsVisible);
            Assert.Null(activePreview.GetValue(window));
            Assert.True(editor.IsEffectivelyVisible);
            Assert.Equal(full, editor.Bounds.Size);
            Assert.Same(project, document.Livery);
            Assert.Same(attachment, document.PortableModel);
            Assert.False(document.IsModified);
            using var archive = new MemoryStream();
            OdlArchive.Write(archive, OdlGraphMapper.Capture(document));
            archive.Position = 0;
            var reopened = OdlArchive.Read(archive);
            Assert.Equal(6, reopened.SchemaVersion);
            Assert.Equal(hash, reopened.Document.Livery!.Model!.Sha256);
            Assert.Equal(attachment.Paths, reopened.Document.PortableModel!.Paths);

            if (Environment.GetEnvironmentVariable("ODL_STUDIO_3D_CAPTURES") is { } output)
            {
                var app = Assert.IsAssignableFrom<App>(App.Current);
                foreach (var (theme, name) in new[] { (ThemeVariant.Light, "clair"), (ThemeVariant.Dark, "sombre"), (App.SportTheme, "sport") })
                {
                    app.RequestedThemeVariant = theme;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.Equal(theme, window.ActualThemeVariant);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(output, $"atelier-uv-{name}.png"), PngBitmapEncoderOptions.Default);
                }
            }

            void ToggleStudio()
            {
                typeof(MainWindow).GetMethod("ToggleStudio3d", privateInstance)!.Invoke(window, null);
            }
            MenuItem[] PreviewMenus() => window.FindControl<MenuItem>("LiveryEditingMenu")!.Items
                .OfType<MenuItem>().Where(item => item.Name == "StudioPreviewMenuItem").ToArray();

            return true;
        }, timeout.Token));
    }
}
