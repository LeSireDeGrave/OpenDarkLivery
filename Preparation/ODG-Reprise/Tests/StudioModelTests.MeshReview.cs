// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed partial class StudioModelTests
{
    private static async Task RunMeshReview(MainWindow window, string parent)
    {
        window.WindowState = WindowState.Normal;
        window.Width = 1100;
        window.Height = 800;
        foreach (var vehicle in Directory.GetDirectories(parent))
        {
            var directory = Path.Combine(vehicle, "maillage-015");
            if (!File.Exists(Path.Combine(directory, "gris-015.glb"))) continue;
            LiveryCamera? shot = null;
            foreach (var version in new[] { "012", "015" })
            {
                var input = Path.Combine(directory, $"gris-{version}.glb");
                var mesh = StudioModel.Read(input).Mesh(0, 0, enablePainting: false);
                var scene = new ShowroomScene(ShowroomEnvironment.Dark, ShowroomFinish.Matte, Floor: false, Reflections: false);
                using var preview = new LiveryPreviewControl(mesh, [], showroom: true);
                window.Content = new Grid { Children = { preview.AttachGpu(), preview } };
                preview.SetScene(scene);
                shot ??= LiveryPreviewRenderer.FrameModel(mesh, new(MathF.PI + .65f, -.26f, 2.25f, Vector2.Zero), 1100, 760);
                preview.UseStudioCamera(shot.Value, scene);
                var error = "";
                preview.RenderError += message => error = message;
                await Until(() => preview.GpuMetrics, () => preview.GpuFailure);
                Assert.False(preview.GpuMetrics!.Software);
                File.WriteAllBytes(Path.Combine(directory, $"odl-gpu-{version}.png"),
                    await preview.CaptureShowroom(1100, 760, false, false, shot: shot, lighting: scene));
                Assert.Empty(error);
                preview.SetForceSoftware(true);
                File.WriteAllBytes(Path.Combine(directory, $"odl-cpu-{version}.png"),
                    await preview.CaptureShowroom(1100, 760, false, false, shot: shot, lighting: scene));
                Assert.Null(preview.GpuMetrics);
                window.Content = null;
            }
        }
    }
}
