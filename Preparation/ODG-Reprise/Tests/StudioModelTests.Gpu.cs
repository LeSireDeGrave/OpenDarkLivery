// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
using Point = Avalonia.Point;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunGpu(MainWindow window, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var diagnostics = new List<string>();
        Assert.NotEqual(IntPtr.Zero, window.TryGetPlatformHandle()!.Handle);
        window.WindowState = WindowState.Normal;
        window.Width = 1540;
        window.Height = 970;
        ((App)Application.Current!).ThemeService.SetMode(ThemeMode.Sport);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        await (Task)typeof(MainWindow).GetMethod("OpenOdlProjectAsync", flags)!
            .Invoke(window, [Path.Combine(output, "Showroom-source.odl")])!;
        await Until(() => Field("_liveryMesh") is LiveryObjMesh && !(bool)Field("_odlIoBusy")!);
        var mesh = (LiveryObjMesh)Field("_liveryMesh")!;
        var document = (Core.Document)((MainWindowViewModel)Field("_viewModel")!).Document;
        Assert.NotEmpty(document.StudioAtlases!.Others);
        if (Environment.GetEnvironmentVariable("ODL_PRESENTATION_RECIPE") == "1")
        {
            await RunPhotoVideo(window, document, mesh, output);
            return;
        }
        if (Environment.GetEnvironmentVariable("ODL_3D_PAINT_RECIPE") == "1")
        {
            await RunDirectSurfacePaint(window, document, mesh, output);
            return;
        }
        if (Environment.GetEnvironmentVariable("ODL_3D_OPERATION_RECIPE") == "1")
        {
            await RunGpuOperations(window, document, mesh, output);
            return;
        }
        window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Atelier mixte 2D/3D"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => Field("_activeWorkshop3d") is LiveryPreviewControl);
        var preview = (LiveryPreviewControl)Field("_activeWorkshop3d")!;
        preview.GraphicsChanged += text =>
        {
            diagnostics.Add(text);
            File.AppendAllText(Path.Combine(output, "contexte-3d.txt"), text + Environment.NewLine);
        };
        preview.SetForceSoftware(false);
        string? renderError = null;
        preview.RenderError += error => renderError = error;
        await Until(() => preview.GpuMetrics != null || preview.GpuFailure != null);
        Assert.True(preview.GpuMetrics != null, preview.GpuFailure);
        var initial = preview.GpuMetrics!;
        Assert.False(initial.Software);
        Assert.Equal(1, initial.MeshUploads);
        Assert.True(initial.FullUploads >= 2, initial.ToString());
        Assert.InRange(mesh.Faces.Length, 1000, int.MaxValue);
        var camera = preview.Camera;
        var tree = new WorkshopRayTree(mesh, CancellationToken.None);
        preview.SetRotation(120);
        await Until(() => CircularDistance(preview.Camera.Yaw, camera.Yaw) > .3f && preview.GpuMetrics?.Fps > 0);
        var motion = preview.GpuMetrics!;
        File.WriteAllText(Path.Combine(output, "rotation-gpu.txt"), motion.ToString());
        preview.SetRotation(0);
        preview.RestoreCamera(camera);
        preview.SetQuality(new(NativeTextures: true));
        await Until(() => preview.LastTextureUpdate.Area.Width == document.Livery!.Width);
        var wide = initial.MaxTarget + 17;
        using (var photo = SKBitmap.Decode(await preview.CaptureShowroom(wide, 128, false, false)))
            Assert.Equal((wide, 128), (photo.Width, photo.Height));
        Assert.Null(renderError);
        var engine = new List<string> { "Moteur;Angle;Rendu_capture_et_encodage_ms" };
        for (var i = 0; i < 2; i++)
        {
            var cpu = i == 1;
            preview.SetForceSoftware(cpu);
            preview.RestoreCamera(camera);
            if (cpu) await Until(() => preview.RouteFrame != null);
            for (var angle = 0; angle < 360; angle += 45)
            {
                preview.RestoreCamera(camera with { Yaw = camera.Yaw + angle * MathF.PI / 180 });
                var elapsed = Stopwatch.StartNew();
                var bytes = await preview.CaptureShowroom(960, 540, false, true);
                elapsed.Stop();
                Assert.Null(renderError);
                using var photo = SKBitmap.Decode(bytes);
                Assert.Equal((960, 540), (photo.Width, photo.Height));
                Assert.Equal((byte)0, photo.GetPixel(0, 0).Alpha);
                Assert.Contains(photo.Pixels, pixel => pixel.Alpha == 255);
                Assert.True(photo.Pixels.Distinct().Count() > 150);
                engine.Add(FormattableString.Invariant($"{(cpu ? "CPU" : "GPU")};{angle};{elapsed.Elapsed.TotalMilliseconds:F3}"));
                if (angle == 0) File.WriteAllBytes(Path.Combine(output, cpu ? "photo-CPU.png" : "photo-GPU.png"), bytes);
            }
        }
        File.WriteAllLines(Path.Combine(output, "mesures.csv"), engine);
        Assert.NotEmpty(diagnostics);
        preview.SetForceSoftware(false);
        preview.RestoreCamera(camera);
        await Until(() => preview.GpuMetrics != null);
        var before = preview.GpuMetrics!;
        var update = new PixelRect(0, 0, 2, 2);
        preview.UpdateTextureRegion(update, Enumerable.Repeat((byte)255, 16).ToArray());
        await Until(() => preview.GpuMetrics?.PartialUploads > before.PartialUploads);
        Assert.Equal(before.MeshUploads, preview.GpuMetrics!.MeshUploads);
        Assert.Equal(before.FullUploads, preview.GpuMetrics!.FullUploads);
        File.WriteAllText(Path.Combine(output, "transferts.txt"), before + Environment.NewLine + preview.GpuMetrics);
        var ray = WorkshopSurfacePicking.Ray(mesh, camera, before.FrameSize.Width, before.FrameSize.Height,
            before.FrameSize.Width / 2f, before.FrameSize.Height / 2f);
        Assert.NotNull(tree.At(ray.Origin, ray.Direction));
        preview.SetView(MathF.PI, -MathF.PI / 2);
        await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        var top = preview.GpuMetrics!;
        var project = document.Livery!;
        var coverage = RasterUvCoverage.Load(document, project, mesh, project.Width, project.Height)!;
        var reference = await Task.Run(() => LiveryPreviewRenderer.Render(mesh, null, 0, 0, project.Zones, preview.Camera,
            LiveryPreviewMode.Paint, top.FrameSize.Width, top.FrameSize.Height, CancellationToken.None));
        var hood = Enumerable.Range(0, reference.FaceIndices.Length).Where(i => reference.FaceIndices[i] >= 0
            && mesh.Faces[reference.FaceIndices[i]] is { ActiveUv: true, Surface: "BodyHood" }
            && coverage.CandidatesAt((int)(reference.Uvs[i].X * project.Width), (int)(reference.Uvs[i].Y * project.Height), project)
                is { Candidates.Length: 1, SelfOverlap: false })
            .MinBy(i => Math.Abs(i % reference.Width - reference.Width / 2) + Math.Abs(i / reference.Width - reference.Height * .65));
        var bodyPoint = preview.TranslatePoint(new((hood % reference.Width + .5) / reference.Width * preview.Bounds.Width,
            (hood / reference.Width + .5) / reference.Height * preview.Bounds.Height), window)!.Value;
        Drag(preview, bodyPoint, bodyPoint);
        Assert.NotNull(Field("_pixelSelection"));
        var viewport = window.GetVisualDescendants().OfType<CanvasViewportControl>().Single();
        var uv = reference.Uvs[hood];
        foreach (var (tool, color) in new[] { (RasterTool.Brush, "#FEF339"), (RasterTool.Spray, "#B753EC") })
        {
            typeof(MainWindow).GetMethod("SetRasterTool", flags)!.Invoke(window, [tool]);
            typeof(MainWindow).GetField("_rasterBrush", flags)!.SetValue(window, new RasterBrush(32, .8, 1, .75, .12, 1, 42, true));
            typeof(MainWindow).GetField("_rasterInk", flags)!.SetValue(window, Core.VectorColor.Parse(color));
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            var baseline = preview.GpuMetrics!;
            var history = document.History.UndoCount;
            Drag(viewport.InteractionSurface, At(uv), At(uv + new Vector2(.014f, .006f)));
            await Until(() => preview.GpuMetrics?.PartialUploads > baseline.PartialUploads);
            Assert.Equal(history + 1, document.History.UndoCount);
            Assert.Equal(baseline.MeshUploads, preview.GpuMetrics!.MeshUploads);
            Assert.Equal(baseline.FullUploads, preview.GpuMetrics!.FullUploads);
            File.AppendAllText(Path.Combine(output, "transferts.txt"), Environment.NewLine + tool + " " + preview.GpuMetrics);
        }

        static float CircularDistance(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau));
        Point At(Vector2 uv)
        {
            var page = document.PageBounds;
            var point = viewport.ViewportState.WorldToScreen(new(page.MinX + uv.X * page.Width, page.MinY + uv.Y * page.Height));
            return viewport.InteractionSurface.TranslatePoint(point, window)!.Value;
        }
        void Drag(Control control, Point from, Point to)
        {
            using var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            control.RaiseEvent(new PointerPressedEventArgs(control, mouse, window, from, 1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            if (from != to)
                control.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, control, mouse, window, to, 2,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
            control.RaiseEvent(new PointerReleasedEventArgs(control, mouse, window, to, 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        }
        object? Field(string member) => typeof(MainWindow).GetField(member, flags)!.GetValue(window);
        async Task Until(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(25))
            {
                if (ready()) return;
                await Task.Delay(50);
            }
            throw new InvalidOperationException("La fenêtre native n’a pas atteint l’état attendu. " + string.Join(" / ", diagnostics.TakeLast(4)));
        }
    }
}
