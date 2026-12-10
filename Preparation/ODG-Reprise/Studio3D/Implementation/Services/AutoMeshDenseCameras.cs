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
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record DenseCamera(int Width, int Height, double Fx, double Fy, double Cx, double Cy,
    Quaternion Rotation, Vector3 Translation)
{
    internal Vector3 Center => Vector3.Transform(-Translation, Quaternion.Conjugate(Rotation));
    internal Vector3 Ray(Vector2 pixel) => Vector3.Normalize(Vector3.Transform(
        new((float)((pixel.X - Cx) / Fx), (float)((pixel.Y - Cy) / Fy), 1), Quaternion.Conjugate(Rotation)));

    internal Vector2? Project(Vector3 point)
    {
        var local = Vector3.Transform(point, Rotation) + Translation;
        if (!(local.Z > 1e-6f)) return null;
        return new((float)(Fx * local.X / local.Z + Cx), (float)(Fy * local.Y / local.Z + Cy));
    }
}

internal static class AutoMeshDenseCameras
{
    internal static string? FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("ODL_COLMAP");
        if (configured != null && File.Exists(configured)) return Path.GetFullPath(configured);
        var name = OperatingSystem.IsWindows() ? "colmap.exe" : "colmap";
        var local = Path.Combine(AppContext.BaseDirectory, "tools", "COLMAP", "bin", name);
        if (File.Exists(local)) return local;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.Combine(path.Trim('"'), name)).FirstOrDefault(File.Exists);
    }

    internal static string? FindStereoExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("ODL_COLMAP_STEREO");
        if (configured != null && File.Exists(configured)) return Path.GetFullPath(configured);
        var filename = OperatingSystem.IsWindows() ? "colmap.exe" : "colmap";
        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "COLMAP-CUDA", "bin", filename);
        return File.Exists(bundled) ? bundled : FindExecutable();
    }

    internal static Dictionary<string, DenseCamera> ReadColmap(string directory)
    {
        var optics = new Dictionary<int, (int Width, int Height, double Fx, double Fy, double Cx, double Cy)>();
        foreach (var line in File.ReadLines(Path.Combine(directory, "cameras.txt")))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            var row = Fields(line);
            if (row is not ([_, "PINHOLE", _, _, _, _, _, _] or [_, "SIMPLE_PINHOLE", _, _, _, _, _]))
                throw new InvalidDataException("Caméras COLMAP PINHOLE ou SIMPLE_PINHOLE attendues, avec les images correspondantes.");
            var width = Integer(row[2]);
            var height = Integer(row[3]);
            var fx = Number(row[4]);
            var fy = row[1] == "PINHOLE" ? Number(row[5]) : fx;
            var cx = Number(row[^2]);
            var cy = Number(row[^1]);
            if (width <= 0 || height <= 0 || fx <= 0 || fy <= 0 || cx < 0 || cx > width || cy < 0 || cy > height)
                throw new InvalidDataException("Intrinsèques de caméra incohérentes.");
            optics.Add(Integer(row[0]), (width, height, fx, fy, cx, cy));
        }
        var cameras = new Dictionary<string, DenseCamera>(StringComparer.OrdinalIgnoreCase);
        using var images = File.OpenText(Path.Combine(directory, "images.txt"));
        while (images.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            var row = line.Trim().Split((char[]?)null, 10, StringSplitOptions.RemoveEmptyEntries);
            if (row.Length != 10 || !optics.TryGetValue(Integer(row[8]), out var o))
                throw new InvalidDataException("Pose COLMAP invalide.");
            var q = new Quaternion(Float(row[2]), Float(row[3]), Float(row[4]), Float(row[1]));
            if (Math.Abs(q.LengthSquared() - 1) > .005) throw new InvalidDataException("Rotation COLMAP non unitaire.");
            var t = new Vector3(Float(row[5]), Float(row[6]), Float(row[7]));
            var normalizedName = row[9].Replace('\\', '/');
            var localName = Path.GetFileNameWithoutExtension(normalizedName);
            var name = localName.Equals("ancre", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(Path.GetDirectoryName(normalizedName)) ?? localName : localName;
            cameras.Add(name, new(o.Width, o.Height, o.Fx, o.Fy, o.Cx, o.Cy, Quaternion.Normalize(q), t));
            _ = images.ReadLine(); // COLMAP writes a points row, which can be empty, after each pose.
        }
        return cameras;
    }

    internal static async Task<Dictionary<string, DenseCamera>> Estimate(string executable, string work,
        IReadOnlyList<DenseCapture> captures, bool gpu, bool sharedLens, IProgress<string>? progress, CancellationToken token)
    {
        var images = Directory.CreateDirectory(Path.Combine(work, "images")).FullName;
        var masks = Directory.CreateDirectory(Path.Combine(work, "masks")).FullName;
        var sparse = Directory.CreateDirectory(Path.Combine(work, "sparse")).FullName;
        var database = Path.Combine(work, "database.db");
        foreach (var capture in captures)
        {
            token.ThrowIfCancellationRequested();
            using var anchor = AutoMeshDensePattern.ReadBitmap(capture.AnchorPath);
            using var encoded = anchor.Encode(SKEncodedImageFormat.Png, 100);
            var name = capture.Name + ".png";
            using (var output = File.Create(Path.Combine(images, name))) encoded.SaveTo(output);
            using var mask = new SKBitmap(capture.Width, capture.Height);
            using var canvas = new SKCanvas(mask);
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.Clear(SKColors.Black);
            foreach (var sample in capture.Samples.Values)
                if (sample.Confidence > 0) canvas.DrawRect(sample.Pixel.X - 2, sample.Pixel.Y - 2, 4, 4, paint);
            using var png = mask.Encode(SKEncodedImageFormat.Png, 100);
            using var maskOutput = File.Create(Path.Combine(masks, name + ".png"));
            png.SaveTo(maskOutput);
        }

        var log = Path.Combine(work, "colmap.log");
        var modern = (await Run(executable, log, token, "feature_extractor", "-h"))
            .Contains("FeatureExtraction.use_gpu", StringComparison.Ordinal);
        var extractionFlag = modern ? "--FeatureExtraction.use_gpu" : "--SiftExtraction.use_gpu";
        var matchingFlag = modern ? "--FeatureMatching.use_gpu" : "--SiftMatching.use_gpu";
        var backend = gpu ? "1" : "0";
        var training = captures.Where(c => !c.Holdout).ToArray();
        var holdout = captures.Where(c => c.Holdout).ToArray();
        var sameResolution = sharedLens && training.Select(c => (c.Width, c.Height)).Distinct().Count() == 1;
        var list = Path.Combine(work, "ajustement.txt");
        File.WriteAllLines(list, training.Select(c => c.Name + ".png"));
        progress?.Report("COLMAP · extraction SIFT dans les zones peintes");
        await Run(executable, log, token, "feature_extractor", "--database_path", database, "--image_path", images,
            "--ImageReader.mask_path", masks, "--ImageReader.camera_model", "SIMPLE_PINHOLE",
            "--ImageReader.single_camera", sameResolution ? "1" : "0", "--image_list_path", list, extractionFlag, backend);
        progress?.Report("COLMAP · correspondances et ajustement des caméras");
        await Run(executable, log, token, "exhaustive_matcher", "--database_path", database, matchingFlag, backend);
        await Run(executable, log, token, "mapper", "--database_path", database, "--image_path", images,
            "--output_path", sparse, "--Mapper.ba_refine_extra_params", "0",
            "--Mapper.min_model_size", "2", "--Mapper.tri_ignore_two_view_tracks", "0");
        Dictionary<string, DenseCamera> best = new(StringComparer.OrdinalIgnoreCase);
        string? bestModel = null;
        string? bestText = null;
        foreach (var model in Directory.EnumerateDirectories(sparse))
        {
            var text = Directory.CreateDirectory(Path.Combine(work, "colmap-" + Path.GetFileName(model))).FullName;
            await Run(executable, log, token, "model_converter", "--input_path", model, "--output_path", text, "--output_type", "TXT");
            var candidate = ReadColmap(text);
            if (candidate.Count <= best.Count) continue;
            best = candidate;
            bestModel = model;
            bestText = text;
        }
        if (best.Count < 2)
            throw new InvalidDataException("COLMAP n'a pas relié deux poses. Ajoutez du recouvrement entre positions ou importez des caméras calibrées.");
        if (holdout.Length > 0)
        {
            progress?.Report("COLMAP · localisation des vues indépendantes sur le modèle de calibration figé");
            var testList = Path.Combine(work, "controle.txt");
            File.WriteAllLines(testList, holdout.Select(c => c.Name + ".png"));
            string[] shareCamera = sameResolution && holdout.All(c => (c.Width, c.Height) == (training[0].Width, training[0].Height))
                ? ["--ImageReader.existing_camera_id", Fields(File.ReadLines(Path.Combine(bestText!, "cameras.txt"))
                    .First(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#')))[0]]
                : [];
            try
            {
                await Run(executable, log, token, ["feature_extractor", "--database_path", database, "--image_path", images,
                    "--ImageReader.mask_path", masks, "--ImageReader.camera_model", "SIMPLE_PINHOLE",
                    "--image_list_path", testList, extractionFlag, backend, .. shareCamera]);
                await Run(executable, log, token, "exhaustive_matcher", "--database_path", database, matchingFlag, backend);
                var testModel = Directory.CreateDirectory(Path.Combine(work, "controle-colmap")).FullName;
                await Run(executable, log, token, "image_registrator", "--database_path", database,
                    "--input_path", bestModel!, "--output_path", testModel);
                var testText = Directory.CreateDirectory(Path.Combine(work, "controle-colmap-txt")).FullName;
                await Run(executable, log, token, "model_converter", "--input_path", testModel, "--output_path", testText, "--output_type", "TXT");
                var localized = ReadColmap(testText);
                foreach (var c in holdout)
                    if (localized.TryGetValue(c.Name, out var camera)) best.Add(c.Name, camera);
            }
            catch (IOException ex)
            {
                File.AppendAllText(log, $"\n[localisation indépendante indisponible]\n{ex.Message}\n");
            }
        }
        return best;
    }

    internal static async Task ExtractVideoFrame(string executable, string video, TimeSpan time, string output, CancellationToken token)
    {
        if (time < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(time));
        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".png";
        try
        {
            await Run(executable, null, token, "-nostdin", "-loglevel", "error", "-ss",
                time.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture), "-i", video,
                "-frames:v", "1", "-f", "image2", temporary);
            if (!File.Exists(temporary)) throw new IOException("Aucune image à cet instant de la vidéo.");
            File.Move(temporary, output, overwrite: false);
        }
        finally { File.Delete(temporary); }
    }

    internal static async Task<string> Run(string executable, string? log, CancellationToken token, params string[] arguments)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        if (log != null) start.WorkingDirectory = Path.GetDirectoryName(log)!;
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Le moteur externe n'a pas démarré.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var result = await stdout + "\n" + await stderr;
        if (log != null) File.AppendAllText(log, $"\n[{arguments[0]}]\n" + result);
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(executable)} · {arguments[0]} : {result.Trim()[^Math.Min(1200, result.Trim().Length)..]}");
        return result;
    }

    private static string[] Fields(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static int Integer(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
    private static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value) ? value : throw new InvalidDataException("Paramètre de caméra non fini.");
    private static float Float(string text) => Math.Abs(Number(text)) <= float.MaxValue ? (float)Number(text)
        : throw new InvalidDataException("Paramètre de caméra hors plage.");
}
