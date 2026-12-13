// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AcDelivery(AcGarage.Car Car, string Folder, string Body,
    Dictionary<string,byte[]> Files, Dictionary<string,string?>? Before, AcReceivedLivery? Package)
{
    internal static readonly string[] Processes = ["acs", "acs_x86", "acShowroom"];
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static AcDelivery Prepare(AcGarage.Car car, AcGarage.Skin? skin, string title, string body,
        Dictionary<string,byte[]> source, AcReceivedLivery? package)
    {
        if (AcGarage.Current.Require(car.Id) != car) throw new IOException("Rouvrez le catalogue de voitures.");
        var skins = AcGarage.Skins(car);
        var reference = skins.FirstOrDefault(s => s.Dds.Contains(body, Names))
            ?? throw new IOException("Texture absente des livrées du modèle.");
        var name = AcGarage.Leaf(reference.Dds.First(n => Names.Equals(n, body)));
        var (w,h) = AcTexture.Validate(AcTexture.Read(Path.Combine(reference.Folder, name)));
        var (x,y) = AcTexture.Validate(source[name]);
        if (w * y != h * x) throw new InvalidDataException("Proportions incompatibles avec la carrosserie installée.");
        var folder = Path.Combine(car.Skins, skin == null ? AcTexture.Slug(title) : AcGarage.Leaf(skin.Id));
        package?.Verify(folder);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [name] = source[name] };
        if (skin == null)
        {
            if (Path.Exists(folder)) throw new IOException("Ce nom existe déjà. Choisissez la livrée à modifier ou saisissez un autre nom.");
            foreach (var (key, bytes) in source)
            {
                if (Names.Equals(name, key)) continue;
                if (!AcReceivedLivery.Extra(key) && !skins.Any(s => s.Dds.Contains(key, Names)))
                    throw new InvalidDataException($"Texture inconnue pour ce modèle · {key}");
                files.Add(AcGarage.Leaf(key),bytes);
            }
            AcTexture.Complete(files, title);
            return new(car, folder, name, files, null, package);
        }
        if (!Names.Equals(folder, skin.Folder) || !skin.Dds.Contains(name,Names)) throw new IOException("Cette livrée a changé.");
        var before = LiveryDelivery.Inspect(folder, [name]);
        if (before[name] == null) throw new IOException("Carrosserie introuvable.");
        LiveryGuideTransfer.VerifyPair(folder, files);
        return new(car, folder, name, files, before, package);
    }

    internal string? Install()
    {
        Package?.Verify(Folder);
        if (AcGarage.Current.Require(Car.Id) != Car) throw new IOException("La destination a changé.");
        LiveryProcessGuard.EnsureClosed("Assetto Corsa", Processes);
        if (Before != null) return LiveryDelivery.Install(Folder, Files, Before);
        var installed = LiveryDelivery.InstallNewLivery(Car.Skins, Files, int.MaxValue, Path.GetFileName(Folder));
        LiveryDelivery.VerifyExport(installed, Files);
        return null;
    }
}
