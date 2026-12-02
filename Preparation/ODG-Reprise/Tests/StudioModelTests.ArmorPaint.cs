// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunArmorPaintComparison(MainWindow window, string output)
    {
        var root = Path.GetDirectoryName(output)!;
        var inputs = File.ReadAllLines(Path.Combine(root, "projects.txt"));
        var hdrPath = Path.Combine(root, "eclairage-reference.hdr");
        var load = Stopwatch.StartNew();
        var hdri = await Task.Run(() => ShowroomHdri.Read(hdrPath));
        File.WriteAllText(Path.Combine(output, "chargement-hdri-ms.txt"), FormattableString.Invariant($"{load.Elapsed.TotalMilliseconds:F3}"));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var fields = typeof(MainWindow);
        window.OdlConfirmForTests = (_, _) => Task.FromResult(true);
        window.OdlMessageForTests = (title, message) => throw new InvalidOperationException(title + " · " + message);
        window.WindowState = WindowState.Normal;
        window.Width = 1460;
        window.Height = 940;
        for (var i = 0; i < inputs.Length; i++)
        {
            var path = inputs[i];
            var destination = Directory.CreateDirectory(Path.Combine(output, new[] { "CarConcept", "Executive-Sedan", "Boxy-Off-Roader" }[i])).FullName;
            await (Task)fields.GetMethod("OpenOdlProjectAsync", flags)!.Invoke(window, [path])!;
            var mesh = await Until(() => fields.GetField("_liveryMesh", flags)!.GetValue(window) as LiveryObjMesh);
            window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Showroom 3D"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var preview = await Until(() => fields.GetField("_activeWorkshop3d", flags)!.GetValue(window) as LiveryPreviewControl);
            preview.SetForceSoftware(false);
            await Until(() => preview.GpuMetrics, () => preview.GpuFailure);
            Assert.False(preview.GpuMetrics!.Software);
            var camera = LiveryPreviewRenderer.FrameModel(mesh, new(.52f, -.30f, 3.2f, Vector2.Zero), 960, 540);
            var scene = new ShowroomScene(ShowroomEnvironment.Transparent, ShowroomFinish.Gloss, Key: .42f, Fill: .36f,
                Hdri: hdri, Reflections: true);
            var modes = new[] { ShowroomFinish.Gloss, ShowroomFinish.Matte, ShowroomFinish.Metallic };
            foreach (var finish in modes)
            {
                var lit = scene with { Finish = finish };
                preview.UseStudioCamera(camera, lit);
                var timer = Stopwatch.StartNew();
                for (var n = 0; n < 4; n++)
                {
                    var gpuBytes = await preview.CaptureShowroom(960, 540, false, true, shot: camera, lighting: lit);
                    if (n == 3) File.WriteAllBytes(Path.Combine(destination, "GPU-" + finish + ".png"), gpuBytes);
                }
                var gpuMs = timer.Elapsed.TotalMilliseconds / 4;
                var graphics = preview.GpuMetrics;
                preview.SetForceSoftware(true);
                timer.Restart();
                var cpuBytes = await preview.CaptureShowroom(960, 540, false, true, shot: camera, lighting: lit);
                var cpuMs = timer.Elapsed.TotalMilliseconds;
                File.WriteAllBytes(Path.Combine(destination, "CPU-" + finish + ".png"), cpuBytes);
                using var photo = SKBitmap.Decode(cpuBytes);
                Assert.Equal((960, 540), (photo.Width, photo.Height));
                Assert.True(photo.Pixels.Count(p => p.Alpha == 255) > 2000, path);
                var renderer = new { GpuMs = gpuMs, CpuMs = cpuMs, Graphics = graphics?.ToString(),
                    RamBytes = Process.GetCurrentProcess().WorkingSet64, MeshFaces = mesh.Faces.Length, Finish = finish.ToString() };
                File.WriteAllText(Path.Combine(destination, "mesures-" + finish + ".json"),
                    JsonSerializer.Serialize(renderer, new JsonSerializerOptions { WriteIndented = true }));
                preview.SetForceSoftware(false);
                await Until(() => preview.GpuMetrics, () => preview.GpuFailure);
            }
        }
    }
}
