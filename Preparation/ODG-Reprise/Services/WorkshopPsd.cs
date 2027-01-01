// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class WorkshopPsd
{
    internal static string? GimpConsole()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GIMP 3", "bin");
        var gimp = Path.Combine(bin, "gimp-console.exe");
        return File.Exists(gimp) ? gimp : null;
    }

    internal static async Task<(string Guide, string? Regions, string Protection)> Prepare(WorkshopVehicle vehicle, string path)
    {
        var ams2 = vehicle.IsMercedes;
        if (!ams2 && !vehicle.IsCorvette)
            throw new InvalidOperationException("La préparation automatique n’est pas disponible pour ce véhicule.");
        var gimp = GimpConsole() ?? throw new InvalidOperationException("GIMP 3 est requis pour préparer ce PSD. Vous pouvez aussi importer les PNG préparés.");
        if (!Path.IsPathFullyQualified(CandidatePaths.WorkshopCache) || !Directory.Exists(Path.GetPathRoot(CandidatePaths.WorkshopCache)))
            throw new IOException("Le volume de préparation des ressources est indisponible.");
        var asset = await Task.Run(() => WorkshopAsset.Read(path, "Gabarit PSD"));
        var cache = Path.Combine(CandidatePaths.WorkshopCache, (ams2 ? "mercedes-body-native-v3-" : "corvette-wec-v1-") + asset.Sha256);
        var result = (Guide: Path.Combine(cache, "guide.png"), Regions: ams2 ? null : Path.Combine(cache, "regions.png"),
            Protection: Path.Combine(cache, "protection.png"));
        var expected = new[] { result.Guide, result.Regions, result.Protection }.OfType<string>().ToArray();
        var ready = Path.Combine(cache, "ready");
        bool Ready() => File.Exists(ready) && expected.All(File.Exists) && File.ReadAllLines(ready).SequenceEqual(expected.Select(file => WorkshopAsset.Read(file, "GIMP").Sha256)) && LiveryTextures.ValidGuide(result.Guide, vehicle);
        if (Ready()) return result;
        Directory.CreateDirectory(cache);
        using var preparation = new FileStream(Path.Combine(cache, "prepare.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        if (Ready()) return result;
        var code = Path.Combine(cache, "prepare.py");
        await File.WriteAllTextAsync(code, Script);
        using var process = new Process { StartInfo = new ProcessStartInfo(gimp)
        {
            WorkingDirectory = cache, UseShellExecute = false, CreateNoWindow = true
        } };
        var start = process.StartInfo;
        foreach (var argument in new[] { "--no-interface", "--new-instance", "--no-splash",
            "--batch-interpreter=python-fu-eval", "--batch=exec(open('prepare.py', encoding='utf-8').read())", "--quit" })
            start.ArgumentList.Add(argument);
        start.Environment["ODL_WORKSHOP_PSD"] = asset.Path;
        start.Environment["ODL_WORKSHOP_PROFILE"] = ams2 ? "ams2" : "lmu";
        start.Environment["GIMP3_DIRECTORY"] = Path.Combine(CandidatePaths.WorkshopCache, "gimp-settings");
        start.Environment["TEMP"] = cache;
        start.Environment["TMP"] = cache;
        var status = Path.Combine(cache, "gimp-complete");
        File.Delete(status);
        process.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new IOException("La préparation PSD a dépassé le délai.");
        }
        if (process.ExitCode != 0 || !File.Exists(status) || expected.Any(file => !File.Exists(file)))
            throw new InvalidDataException("Le PSD ne contient pas les calques attendus du gabarit sélectionné.");
        if (result.Regions != null) await Task.Run(() => NormalizeRegions(result.Regions));
        LiveryTextures.ReadWorkshopGuide(result.Guide, vehicle);
        await File.WriteAllLinesAsync(ready, expected.Select(file => WorkshopAsset.Read(file, "GIMP").Sha256));
        return result;
    }

    private static void NormalizeRegions(string path)
    {
        var map = LiveryTextures.ReadPng(path);
        var rgb = map.CopyRgba();
        for (var i = 0; i < rgb.Length; i += 4)
        {
            var (r, g, b, alpha) = (rgb[i], rgb[i + 1], rgb[i + 2], rgb[i + 3]);
            var value = alpha < 128 ? (0, 0, 0) : (r >= 128, g >= 128, b >= 128) switch
            {
                (true, true, true) => (255, 255, 255),
                (true, _, _) when r >= g && r >= b => (255, 0, 0),
                (_, true, _) when g >= b => (0, 255, 0),
                (_, _, true) => (0, 0, 255),
                _ => (0, 0, 0)
            };
            rgb[i] = (byte)value.Item1;
            rgb[i + 1] = (byte)value.Item2;
            rgb[i + 2] = (byte)value.Item3;
            rgb[i + 3] = 255;
        }
        File.WriteAllBytes(path, LiveryTextures.EncodePng(map.Width, map.Height, rgb));
    }

    private const string Script = """
        import os
        from gi.repository import Gimp, Gio

        source = Gio.File.new_for_path(os.environ["ODL_WORKSHOP_PSD"])
        ams2 = os.environ["ODL_WORKSHOP_PROFILE"] == "ams2"

        image = Gimp.file_load(Gimp.RunMode.NONINTERACTIVE, source)
        if (image.get_width(), image.get_height()) != (4096, 6144 if ams2 else 4096):
            raise ValueError("Unexpected PSD dimensions")

        def export(name, expected):
            layers = image.get_layers()
            if not set(expected).issubset({layer.get_name() for layer in layers}):
                raise ValueError("Missing template layers")
            for layer in layers:
                layer.set_visible(layer.get_name() in expected)
            if len(expected) > 1:
                image.merge_visible_layers(Gimp.MergeType.CLIP_TO_IMAGE).resize_to_image_size()
            procedure = Gimp.get_pdb().lookup_procedure("file-png-export")
            config = procedure.create_config()
            config.set_property("run-mode", Gimp.RunMode.NONINTERACTIVE)
            config.set_property("image", image)
            config.set_property("file", Gio.File.new_for_path(os.path.abspath(name)))
            if procedure.run(config).index(0) != Gimp.PDBStatusType.SUCCESS:
                raise RuntimeError("PNG export failed")

        try:
            if ams2:
                export("guide.png", ["UV"])
                # Reiza's CARBON is a full-atlas background, not a protection mask.
                export("protection.png", ["MAND"])
            else:
                export("guide.png", ["Body_UV"])
                export("regions.png", ["Region"])
                export("protection.png", ["Number Plates (Don't Move)", "Carbon"])
            with open("gimp-complete", "w", encoding="ascii") as marker:
                marker.write("ok")
        finally:
            image.delete()
        """;
}
