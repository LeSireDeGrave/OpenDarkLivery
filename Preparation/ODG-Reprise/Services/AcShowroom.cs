// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ImageMagick;

namespace OpenDarkLivery.Candidate.Services;

// The game renders its own car. No model or SDK asset is bundled with ODL.
internal static class AcShowroom
{
    internal static readonly string[] Targets = ["preview.jpg", "livery.png"];
    private const string Output = "preview_original.jpg";

    internal static Dictionary<string,byte[]> Photos(byte[] capture)
    {
        if (!capture.AsSpan().StartsWith(new byte[]{255,216,255}) || !capture.AsSpan().EndsWith(new byte[]{255,217}))
            throw new IOException("Photo AC manquante ou incomplète.");
        AcTexture.CheckPreview(capture);
        using var image = new MagickImage(capture, MagickFormat.Jpeg);
        if (image.Width < 320 || image.Height < 180) throw new IOException("Photo du showroom trop petite.");
        image.Thumbnail(1020,574);
        var preview = image.ToByteArray(MagickFormat.Jpeg);
        image.BackgroundColor = MagickColors.Black;
        image.Extent((uint)Math.Min(image.Width,image.Height * 3 / 2), image.Height, Gravity.Center);
        image.Thumbnail(64,64);
        image.Extent(64,64,Gravity.Center);
        return new(StringComparer.OrdinalIgnoreCase) { [Targets[0]] = preview, [Targets[1]] = image.ToByteArray(MagickFormat.Png) };
    }

    internal static (byte[] Preview, string Warning) Render(AcGarage.Car car, AcGarage.Skin skin, string body, bool replace)
    {
        var root = WorkshopCatalog.SteamInstallation("ac")?.Root;
        if (root == null || !string.Equals(Path.GetFullPath(root), Path.GetFullPath(AcGarage.Current.Root!), StringComparison.OrdinalIgnoreCase)
            || AcGarage.Current.Require(car.Id) != car || Path.Combine(car.Skins,AcGarage.Leaf(skin.Id)) != skin.Folder)
            throw new IOException("Le showroom requiert la voiture de l’installation Steam détectée.");
        LiveryDelivery.CheckDirectory(skin.Folder);
        var shot = Path.Combine(skin.Folder,Output);
        if (Path.Exists(shot)) throw new IOException("Une photo originale existe déjà. ODL la conserve.");
        var exe = Path.Combine(root,"acShowroom.exe");
        var preset = Path.Combine(root,"sdk","dev","ksPreviewBuilder","dev","showroom_start.ini");
        var cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Assetto Corsa","cfg","showroom_start.ini");
        if (!File.Exists(exe) || !File.Exists(cfg) || !File.Exists(preset) || !Directory.Exists(Path.Combine(root,"content","showroom","studio_white"))
            || File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Initialisez le showroom et vérifiez le SDK local de Kunos.");
        var paint = Path.Combine(skin.Folder,AcGarage.Leaf(body));
        var hash = LiveryDelivery.Fingerprint(paint) ?? throw new IOException("Carrosserie introuvable.");
        var before = LiveryDelivery.Inspect(skin.Folder,Targets);
        if (!replace && before[Targets[0]] != null) throw new IOException("Une vignette a déjà été fournie.");
        var config = Encoding.ASCII.GetString(AcTexture.Read(preset,65536));
        foreach (var (key,value) in new[] { ("CAR",car.Id), ("SKIN",skin.Id), ("TRACK","studio_white") })
        {
            if (value.Any(c => c is ';' or '#' or '=' or '[' or ']' || !char.IsAscii(c) || char.IsControl(c)))
                throw new IOException("Identifiant non pris en charge par le mode photo natif.");
            var field = new Regex("(?m)^" + key + @"=[^\r\n]*");
            if (field.Matches(config).Count != 1) throw new IOException("Préréglage du SDK incomplet.");
            config = field.Replace(config, _ => key + "=" + value);
        }
        var original = AcTexture.Read(cfg,65536);
        var backup = cfg + ".odl-backup";
        if (Path.Exists(backup)) throw new IOException($"Une sauvegarde du showroom est en attente · {backup}");
        var temp = cfg + "." + Guid.NewGuid().ToString("N");
        var staged = Encoding.ASCII.GetBytes(config);
        var warning = "";
        LiveryProcessGuard.EnsureClosed("Assetto Corsa et Content Manager", [..AcDelivery.Processes, "AssettoCorsa", "Content Manager"]);
        LiveryDelivery.Write(temp,staged);
        try
        {
            if (!File.ReadAllBytes(cfg).SequenceEqual(original) || Path.Exists(backup)) throw new IOException("Le réglage du showroom a changé.");
            File.Replace(temp,cfg,backup);
            try
            {
                using var process = Process.Start(new ProcessStartInfo(exe,"pictureMode")
                    { WorkingDirectory = root, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden })
                    ?? throw new IOException("Impossible de démarrer le showroom AC.");
                if (!process.WaitForExit(60000) || !File.Exists(shot))
                    throw new IOException("Le showroom n’a pas produit la photo attendue.");
                // Some builds fail in CarModel destruction after writing a complete JPEG.
                if (process.ExitCode != 0) warning = "Photo vérifiée. Le showroom a signalé une erreur en se fermant.";
            }
            finally
            {
                if (!File.ReadAllBytes(cfg).SequenceEqual(staged))
                    throw new IOException($"Configuration modifiée pendant la photo. Original conservé dans {backup}.");
                File.Replace(backup,cfg,null);
                if (!File.ReadAllBytes(cfg).SequenceEqual(original)) throw new IOException("Vérifiez la configuration du showroom.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }

        var bytes = AcTexture.Read(shot,32*1024*1024);
        var photos = Photos(bytes);
        if (!replace && before[Targets[1]] != null)
        {
            photos.Remove(Targets[1]);
            before.Remove(Targets[1]);
        }
        LiveryProcessGuard.EnsureClosed("Assetto Corsa",AcDelivery.Processes);
        if (LiveryDelivery.Fingerprint(paint) != hash) throw new IOException("La peinture a changé pendant la photo.");
        LiveryDelivery.Install(skin.Folder,photos,before);
        if (File.ReadAllBytes(shot).SequenceEqual(bytes)) File.Delete(shot);
        return (photos[Targets[0]],warning);
    }
}
