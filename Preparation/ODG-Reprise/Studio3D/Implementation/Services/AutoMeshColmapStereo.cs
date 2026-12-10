// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal static class AutoMeshColmapStereo
{
    internal static async Task<string> Compute(string executable, string work, DenseFit fit, AutoMeshPart envelope,
        IReadOnlyList<DenseCapture> captures, IReadOnlyDictionary<string, DenseCamera> cameras,
        IProgress<string>? progress, CancellationToken token)
    {
        var training = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name))
            .Select(c => (Capture: c, Photo: Path.Combine(Path.GetDirectoryName(c.AnchorPath)!, AutoMeshColorStudy.FileName)))
            .Where(item => File.Exists(item.Photo)).ToArray();
        if (training.Length < 2)
            throw new InvalidDataException("La stéréo requiert des références couleur prises à plusieurs poses calibrées.");
        Directory.CreateDirectory(work);
        var log = Path.Combine(work, "colmap-stereo.log");
        var stereoHelp = await AutoMeshDenseCameras.Run(executable, log, token, "patch_match_stereo", "-h");
        if (!stereoHelp.Contains("PatchMatchStereo.depth_min", StringComparison.Ordinal))
            throw new InvalidDataException("Cette distribution de COLMAP ne fournit pas la stéréo PatchMatch.");

        var images = Directory.CreateDirectory(Path.Combine(work, "images")).FullName;
        var text = Directory.CreateDirectory(Path.Combine(work, "calibration-txt")).FullName;
        var binary = Directory.CreateDirectory(Path.Combine(work, "sparse")).FullName;
        var stereo = Directory.CreateDirectory(Path.Combine(work, "stereo")).FullName;
        var maps = Directory.CreateDirectory(Path.Combine(stereo, "depth_maps")).FullName;
        Directory.CreateDirectory(Path.Combine(stereo, "normal_maps"));
        Directory.CreateDirectory(Path.Combine(stereo, "consistency_graphs"));
        var poseRows = new List<string>();
        var cameraRows = new List<string>();
        var viewAngles = training.Select(item => Vector3.Normalize(
            fit.Frame.Convert(cameras[item.Capture.Name].Center))).ToArray();
        using (var configuration = File.CreateText(Path.Combine(stereo, "patch-match.cfg")))
        {
            for (var i = 0; i < training.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var (capture, photo) = training[i];
                var camera = cameras[capture.Name];
                var neighbors = Enumerable.Range(0, training.Length).Where(j => j != i
                    && Vector3.Dot(viewAngles[i], viewAngles[j]) is > .60f and < .9986f)
                    .OrderByDescending(j => Vector3.Dot(viewAngles[i], viewAngles[j]))
                    .Select(j => training[j].Capture.Name + ".png").ToArray();
                if (neighbors.Length == 0) continue;
                var id = i + 1;
                var image = capture.Name + ".png";
                using (var reference = AutoMeshDensePattern.ReadBitmap(photo))
                    if ((reference.Width, reference.Height) != (camera.Width, camera.Height))
                        throw new InvalidDataException($"La référence couleur {capture.Name} ne correspond pas à sa caméra.");
                File.Copy(photo, Path.Combine(images, image), overwrite: true);
                var q = camera.Rotation;
                var t = camera.Translation;
                cameraRows.Add(FormattableString.Invariant(
                    $"{id} PINHOLE {camera.Width} {camera.Height} {camera.Fx:R} {camera.Fy:R} {camera.Cx:R} {camera.Cy:R}"));
                poseRows.Add(FormattableString.Invariant($"{id} {q.W:R} {q.X:R} {q.Y:R} {q.Z:R} {t.X:R} {t.Y:R} {t.Z:R} {id} {image}"));
                poseRows.Add("");
                configuration.WriteLine(image);
                configuration.WriteLine(string.Join(", ", neighbors));
            }
        }
        if (cameraRows.Count < 2) throw new InvalidDataException("Les poses couleur manquent de recouvrement et de parallaxe.");
        File.WriteAllLines(Path.Combine(text, "cameras.txt"), cameraRows);
        File.WriteAllLines(Path.Combine(text, "images.txt"), poseRows);
        File.WriteAllText(Path.Combine(text, "points3D.txt"), "");
        await AutoMeshDenseCameras.Run(executable, log, token, "model_converter", "--input_path", text,
            "--output_path", binary, "--output_type", "BIN");

        var low = envelope.Points.Aggregate(Vector3.Min);
        var high = envelope.Points.Aggregate(Vector3.Max);
        var corners = Enumerable.Range(0, 8).Select(i => fit.Frame.Source(new((i & 1) == 0 ? low.X : high.X,
            (i & 2) == 0 ? low.Y : high.Y, (i & 4) == 0 ? low.Z : high.Z))).ToArray();
        var depths = training.SelectMany(item => corners.Select(corner =>
        {
            var camera = cameras[item.Capture.Name];
            return (Vector3.Transform(corner, camera.Rotation) + camera.Translation).Z;
        })).ToArray();
        var min = Math.Max(.001f, depths.Min() * .94f);
        var max = depths.Max() * 1.06f;
        if (!(max > min)) throw new InvalidDataException("La plage de profondeur des caméras est incohérente.");
        progress?.Report("COLMAP · stéréo dense GPU sur les poses d’ajustement");
        await AutoMeshDenseCameras.Run(executable, log, token, "patch_match_stereo", "--workspace_path", work,
            "--workspace_format", "COLMAP", "--PatchMatchStereo.geom_consistency", "1",
            "--PatchMatchStereo.window_step", "2",
            "--PatchMatchStereo.depth_min", min.ToString("R", CultureInfo.InvariantCulture),
            "--PatchMatchStereo.depth_max", max.ToString("R", CultureInfo.InvariantCulture));
        if (!Directory.EnumerateFiles(maps, "*.geometric.bin").Any())
            throw new InvalidDataException("COLMAP n'a produit aucune carte de profondeur géométrique.");
        return maps;
    }
}
