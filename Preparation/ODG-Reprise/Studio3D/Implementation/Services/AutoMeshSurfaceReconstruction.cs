// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshMeshingStage(string Method, string Path, double Seconds, long PeakBytes);
internal sealed record AutoMeshSurfaceRun(string Workspace, AutoMeshMeshingStage Cloud, AutoMeshMeshingStage[] Meshes);

internal static class AutoMeshSurfaceReconstruction
{
    internal static async Task<AutoMeshSurfaceRun> Compute(string executable, string work, string depthFolder,
        DenseFit fit, IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras,
        bool compare, string? open3dPython, string? toolsScript, IProgress<string>? progress, CancellationToken token,
        bool preferDelaunay = false, bool preferPivot = false)
    {
        var training = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .Select(c => (Capture: c, Image: c.Name + ".png", Photo: Path.Combine(Path.GetDirectoryName(c.AnchorPath)!, AutoMeshColorStudy.FileName)))
            .Where(item => File.Exists(item.Photo) && File.Exists(Path.Combine(depthFolder, item.Image + ".geometric.bin"))
                && File.Exists(Path.Combine(Path.GetDirectoryName(depthFolder)!, "normal_maps", item.Image + ".geometric.bin"))).ToArray();
        if (training.Length < 2)
            throw new InvalidDataException("La reconstruction surfacique requiert des images couleur et leurs cartes de profondeur et de normales calibrées.");
        Directory.CreateDirectory(work);
        var images = Directory.CreateDirectory(Path.Combine(work, "images")).FullName;
        var text = Directory.CreateDirectory(Path.Combine(work, "sparse-text")).FullName;
        var sparse = Directory.CreateDirectory(Path.Combine(work, "sparse")).FullName;
        var stereo = Directory.CreateDirectory(Path.Combine(work, "stereo")).FullName;
        var depth = Directory.CreateDirectory(Path.Combine(stereo, "depth_maps")).FullName;
        var normals = Directory.CreateDirectory(Path.Combine(stereo, "normal_maps")).FullName;
        var sourceNormals = Path.Combine(Path.GetDirectoryName(depthFolder)!, "normal_maps");
        var cameraRows = new List<string>();
        var imageRows = new List<string>();
        var features = training.Select(_ => new List<string>()).ToArray();
        using (var points = File.CreateText(Path.Combine(text, "points3D.txt")))
        {
            var pointId = 0;
            var observations = new List<(int View, DenseObservation Sample)>();
            for (var cell = 0; cell < fit.Points.Length; cell++)
            {
                if ((cell & 4095) == 0) token.ThrowIfCancellationRequested();
                if (fit.Points[cell] is not { } sample) continue;
                var location = fit.Frame.Source(sample.Position);
                observations.Clear();
                for (var j = 0; j < training.Length; j++)
                {
                    if (!training[j].Capture.Samples.TryGetValue(cell, out var s) || s.Confidence <= 0
                        || cameras[training[j].Capture.Name].Project(location) is not { } projected
                        || Vector2.DistanceSquared(projected, s.Pixel) > 4f) continue;
                    observations.Add((j, s));
                }
                if (observations.Count < 2) continue;
                pointId++;
                var track = new List<string>(observations.Count);
                foreach (var (view, mark) in observations)
                {
                    track.Add(FormattableString.Invariant($"{view + 1} {features[view].Count}"));
                    features[view].Add(FormattableString.Invariant($"{mark.Pixel.X:R} {mark.Pixel.Y:R} {pointId}"));
                }
                points.WriteLine(FormattableString.Invariant($"{pointId} {location.X:R} {location.Y:R} {location.Z:R} 180 180 180 {sample.Error:R} ")
                    + string.Join(" ", track));
            }
            if (pointId == 0) throw new InvalidDataException("Aucune correspondance mesurée ne relie les caméras couleur.");
        }
        for (var i = 0; i < training.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var (capture, image, photo) = training[i];
            var camera = cameras[capture.Name];
            var id = i + 1;
            File.Copy(photo, Path.Combine(images, image), overwrite: true);
            var map = image + ".geometric.bin";
            File.Copy(Path.Combine(depthFolder, map), Path.Combine(depth, map), overwrite: true);
            File.Copy(Path.Combine(sourceNormals, map), Path.Combine(normals, map), overwrite: true);
            var q = camera.Rotation;
            var t = camera.Translation;
            cameraRows.Add(FormattableString.Invariant(
                $"{id} PINHOLE {camera.Width} {camera.Height} {camera.Fx:R} {camera.Fy:R} {camera.Cx:R} {camera.Cy:R}"));
            imageRows.Add(FormattableString.Invariant($"{id} {q.W:R} {q.X:R} {q.Y:R} {q.Z:R} {t.X:R} {t.Y:R} {t.Z:R} {id} {image}"));
            imageRows.Add(string.Join(" ", features[i]));
        }
        File.WriteAllLines(Path.Combine(text, "cameras.txt"), cameraRows);
        File.WriteAllLines(Path.Combine(text, "images.txt"), imageRows);
        File.WriteAllLines(Path.Combine(stereo, "fusion.cfg"), training.Select(item => item.Image));
        var output = Path.Combine(work, "fused.ply");
        await Run(executable, work, "Calibration", "", token, "model_converter", "--input_path", text,
            "--output_path", sparse, "--output_type", "BIN");
        progress?.Report("COLMAP · fusion des profondeurs et des observations communes");
        var cloud = await Run(executable, work, "Fusion multivue", output, token, "stereo_fusion",
            "--workspace_path", work, "--input_type", "geometric", "--StereoFusion.min_num_pixels", "3", "--output_path", output);
        var data = AutoMeshPly.Read(output, token);
        var length = (data.Positions.Aggregate(Vector3.Max) - data.Positions.Aggregate(Vector3.Min)).Length() * fit.Frame.Scale;
        var target = Math.Clamp((int)Math.Ceiling(Math.Log2(length / .013)), 6, 12);
        var stages = new List<AutoMeshMeshingStage>();
        if (compare || !preferDelaunay && !preferPivot)
        {
            progress?.Report("COLMAP · reconstruction de la surface Poisson");
            var mesh = Path.Combine(work, "poisson.ply");
            stages.Add(await Run(executable, work, "Poisson", mesh, token, "poisson_mesher", "--input_path", output,
                "--output_path", mesh, "--PoissonMeshing.depth", target.ToString(CultureInfo.InvariantCulture), "--PoissonMeshing.trim", "0"));
        }
        if (compare || preferDelaunay)
        {
            progress?.Report("COLMAP · reconstruction de la surface Delaunay");
            var delaunay = Path.Combine(work, "delaunay.ply");
            stages.Add(await Run(executable, work, "Delaunay", delaunay, token, "delaunay_mesher",
                "--input_path", work, "--input_type", "dense", "--output_path", delaunay));
        }
        if ((compare || preferPivot) && open3dPython != null && toolsScript != null)
        {
            var pivot = Path.Combine(work, "pivot.ply");
            stages.Add(await Run(open3dPython, work, "Ball Pivoting", pivot, token, toolsScript, "pivot", output, pivot,
                fit.Frame.Scale.ToString("R", CultureInfo.InvariantCulture)));
        }
        return new(work, cloud, stages.ToArray());
    }

    internal static async Task<AutoMeshMeshingStage> Run(string executable, string work, string method, string output,
        CancellationToken token, params string[] arguments)
    {
        token.ThrowIfCancellationRequested();
        var cli = new ProcessStartInfo(executable) { WorkingDirectory = work, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in arguments) cli.ArgumentList.Add(argument);
        var time = Stopwatch.StartNew();
        using var process = Process.Start(cli) ?? throw new IOException("Le moteur de reconstruction n’a pas démarré.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var ended = process.WaitForExitAsync(token);
        long peak = 0;
        try
        {
            while (!process.HasExited)
            {
                process.Refresh();
                if (!process.HasExited) peak = Math.Max(peak, process.PeakWorkingSet64);
                await Task.WhenAny(ended, Task.Delay(250, token));
                token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var messages = await stdout;
        var errors = await stderr;
        File.WriteAllText(Path.Combine(work, method.Replace(' ', '-') + ".log"), messages + errors);
        const string resident = "ODL_PEAK_RSS=";
        foreach (var line in messages.Split('\n'))
            if (line.StartsWith(resident, StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(resident.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var workerPeak))
                peak = Math.Max(peak, workerPeak);
        if (process.ExitCode != 0 || output.Length > 0 && !File.Exists(output))
            throw new IOException($"{method} · code {process.ExitCode} · {errors.Trim()[Math.Max(0, errors.Trim().Length - 500)..]}");
        return new(method, output, time.Elapsed.TotalSeconds, peak);
    }
}
