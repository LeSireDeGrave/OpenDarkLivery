// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using Xunit;
using WorldPoint = OpenDarkLivery.Candidate.Core.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    [Fact]
    [Trait("Qualification", "GuideSymmetryWindows")]
    public async Task GuideClonePorscheShowroomAndNativeExportAgree()
    {
        var source = Environment.GetEnvironmentVariable("ODL_CLONE_SHOWROOM_SOURCE");
        var output = Environment.GetEnvironmentVariable("ODL_CLONE_SHOWROOM_OUTPUT");
        if (!OperatingSystem.IsWindows() || source == null || output == null) return;
        Directory.CreateDirectory(output);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var previous = CandidatePaths.DataDirectory;
            try
            {
                CandidatePaths.UseDataDirectory(Path.Combine(output, "profile"));
                Program.BuildAvaloniaApp().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    try { await Recipe((MainWindow)desktop.MainWindow!); }
                    catch (Exception ex) { done.TrySetException(ex); }
                    finally { desktop.Shutdown(); }
                }, DispatcherPriority.ApplicationIdle)).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { CandidatePaths.UseDataDirectory(previous); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(3));

        async Task Recipe(MainWindow editor)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            ((App)Application.Current!).SetStudio3dEnabled(true);
            App.SetLanguage("fr");
            editor.WindowState = WindowState.Normal;
            editor.Width = 1580;
            editor.Height = 1050;
            editor.OdlConfirmForTests = (_, _) => Task.FromResult(true);
            editor.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
            await (Task)Call("OpenOdlProjectAsync", source)!;
            var document = (Document)((MainWindowViewModel)editor.DataContext!).Document;
            var project = Assert.IsType<LiveryProject>(document.Livery);
            Assert.Equal("porsche-911-rsr-19", project.Vehicle);
            await Until(() => Field("_activeWorkshop3d") is LiveryPreviewControl);
            Call("SetWorkshopLayout", 1);
            var preview = Assert.IsType<LiveryPreviewControl>(Field("_activeWorkshop3d"));
            preview.SetForceSoftware(true);
            preview.SetQuality(new ShowroomQuality(NativeTextures: true));
            await Until(() => Texture() != null && preview.RouteFrame != null);
            var initial = preview.RouteFrame!;
            var index = Enumerable.Range(0, initial.FaceIndices.Length)
                .Where(i => initial.FaceIndices[i] >= 0 && initial.Uvs[i].X is > .25f and < .75f &&
                    initial.Uvs[i].Y is > .20f and < .80f)
                .OrderBy(i => Math.Abs(i / initial.Width - initial.Height * .42) +
                    Math.Abs(i % initial.Width - initial.Width * .5)).First();
            var uv = initial.Uvs[index];
            var page = document.PageBounds;
            var destination = new WorldPoint(page.MinX + page.Width * uv.X, page.MinY + page.Height * uv.Y);
            var masterCenter = new WorldPoint(destination.X - page.Width * .12, destination.Y);
            var marker = new RectangleShape(masterCenter, page.Width * .05, page.Height * .035);
            marker.VisualStyle.FillEnabled = true;
            marker.VisualStyle.FillColor = VectorColor.Parse("#0AE99D");
            marker.VisualStyle.Opacity = .62;
            marker.VisualStyle.Stroke.IsEnabled = false;
            var label = new TextShape(new(masterCenter.X - 12, masterCenter.Y - 6), "PX 07");
            label.VisualStyle.FillEnabled = true;
            label.VisualStyle.FillColor = VectorColor.Parse("#14283D");
            var master = new GroupShape([marker, label], name: "Motif de qualification");
            master.MoveTo(masterCenter.X, masterCenter.Y);
            var layer = new Layer("Contrôle 001D");
            document.AddLayer(layer);
            layer.AddShape(master);
            var axis = new WorkspaceGuide(GuideOrientation.Vertical, (masterCenter.X + destination.X) / 2)
                { Name = "Axe de recette Porsche", Symmetry = new(IsLive: true) };
            document.Guides.Add(axis);
            var before = Texture()!;
            new GuideDuplication(document, axis, axis.Symmetry!, [master]).Apply(_ => { });
            var clone = Assert.Single(LinkedCloneService.ClonesOf(document, master));
            clone.Translate(2, 1);
            clone.Rotate(8);
            clone.Resize(clone.Width * .97, clone.Height * 1.08);
            Call("RefreshAfterHistory");
            await Until(() => Texture() is { } pixels && !ReferenceEquals(before, pixels) &&
                preview.RouteFrame is { } rendered && !ReferenceEquals(rendered, initial));
            var frame = preview.RouteFrame!;
            var previewPixels = Texture()!;
            var profile = LiveryGames.Get(project);
            var (width, height) = profile.OutputSize(project);
            Assert.Equal((long)width * height * 4, previewPixels.LongLength);
            var offset = ((int)(uv.Y * height) * width + (int)(uv.X * width)) * 4;
            Assert.False(before.AsSpan(offset, 4).SequenceEqual(previewPixels.AsSpan(offset, 4)));
            Assert.NotEqual(initial.Pixels[index], frame.Pixels[index]);
            var overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
            var exported = editor.CaptureLiveryPaint(document, project, overlay, width, height, preserveAlpha: profile.PreserveAlpha(project));
            var png = MainWindow.WriteLiveryTexture(Path.Combine(output, "Porsche-001D.png"), width, height, exported);
            Assert.True(exported.AsSpan().SequenceEqual(LiveryTextures.ReadPng(png).CopyRgba()));
            Assert.True(exported.AsSpan().SequenceEqual(previewPixels),
                "La texture exportée et la texture utilisée par le showroom doivent être identiques sur cet atlas sans marge UV ajoutée.");
            await Task.Delay(350);
            editor.UpdateLayout();
            Assert.True(CaptureNativeClient(editor, Path.Combine(output, "02-porsche-showroom.png")));
            Call("SetWorkshopLayout", 0);
            Call("FitWorkshopPage", document);
            await Task.Delay(350);
            editor.UpdateLayout();
            Assert.True(CaptureNativeClient(editor, Path.Combine(output, "01-porsche-uv.png")));

            var path = Path.Combine(output, "Porsche 911 RSR - clones 001D.odl");
            editor.OdlPathPickerForTests = (_, _) => Task.FromResult<string?>(path);
            Assert.True(editor.UiCommands.TryExecute("file.saveAs"));
            await editor.OdlLastOperation;
            Assert.True(File.Exists(path));
            File.WriteAllLines(Path.Combine(output, "mesures.txt"),
                [FormattableString.Invariant($"UV = {uv.X:R}, {uv.Y:R}"),
                    $"Preview SHA256 {Convert.ToHexString(SHA256.HashData(previewPixels))}",
                    $"Export RGBA SHA256 {Convert.ToHexString(SHA256.HashData(exported))}"]);

            byte[]? Texture() => (byte[]?)typeof(LiveryPreviewControl).GetField("_texture", flags)!.GetValue(preview);
            object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(editor);
            object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, flags)!.Invoke(editor, args);
            async Task Until(Func<bool> ready)
            {
                for (var attempt = 0; attempt < 160; attempt++)
                {
                    editor.UpdateLayout();
                    if (ready()) return;
                    await Task.Delay(125);
                }
                Assert.True(ready(), "Le rendu Windows n’a pas atteint l’état attendu.");
            }
        }
    }
}
