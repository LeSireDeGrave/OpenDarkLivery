// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenDarkLivery.Candidate.Core;
using static OpenDarkLivery.Candidate.Services.LeMansUltimateProfile;
using static OpenDarkLivery.Candidate.Services.ReceivedLiveryFiles;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class LmuReceivedLivery
{
    internal sealed record Target(WorkshopVehicle Car)
    {
        public override string ToString() => $"{Car.DisplayCategory} · {Car.Label}";
    }

    internal static Target[] Catalog()
    {
        var snapshot = VehicleCatalog.For("lmu");
        return snapshot.Classes.SelectMany(group => group.Cars.Select(car =>
            WorkshopCatalog.Describe(new(snapshot, group, car)))).Where(car => car.Template != null)
            .Select(car => new Target(car)).OrderBy(t => t.ToString()).ToArray();
    }

    internal static bool Supports(string name) => Pair.Contains(Path.GetFileName(name), Names);
    internal sealed record Choice(string Name, byte[] Paint, byte[]? Map, byte[]? Thumbnail, Target[] Targets)
    {
        internal Dictionary<string, byte[]> Prepare(Target target, string root)
        {
            if (!Targets.Contains(target)) throw new InvalidDataException("Gabarit LMU incompatible.");
            return new(StringComparer.Ordinal)
            {
                [Body] = PrepareTexture(Paint, false),
                [Region] = Map == null ? TemplateRegions(target.Car, root) : PrepareTexture(Map, true)
            };
        }
    }

    private readonly ReceivedLiveryFiles input;
    internal List<Choice> Choices { get; } = [];
    private static readonly string[] Previews = ["preview.png", "thumbnail.png", "livery_thumbnail.png", "customskin.png"];

    internal static LmuReceivedLivery? TryRead(string path, ReceivedLiveryFiles input) =>
        input.files.Keys.Any(Supports) ? new(path, input) : null;

    private LmuReceivedLivery(string path, ReceivedLiveryFiles inventory)
    {
        input = inventory;
        var zip = path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var folder = Path.GetDirectoryName(path)!;
        if (!zip)
            foreach (var name in Pair.Concat(Previews))
            {
                var file = Path.Combine(folder, name);
                if (!input.files.ContainsKey(name) && File.Exists(file)) input.Include(file, name);
            }

        var targets = Catalog();
        var used = new HashSet<string>(Names);
        foreach (var prefix in input.files.Keys.Where(Supports).Select(n => n[..(n.LastIndexOf('/') + 1)]).Distinct(Names))
        {
            var title = prefix.Length != 0 ? prefix.TrimEnd('/') : zip ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(folder);
            var candidates = targets;
            foreach (var hint in title.Split('/').Append(zip ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(Path.GetDirectoryName(folder))))
            {
                if (string.IsNullOrEmpty(hint)) continue;
                var matching = targets.Where(t => Names.Equals(hint, t.Car.Template) || Names.Equals(hint, t.Car.Id)
                    || Names.Equals(hint, t.Car.Label) || Names.Equals(hint, t.Car.InstalledId)
                    || Names.Equals(hint, t.Car.Reference?.Car.Id)).ToArray();
                if (matching.Length != 0) candidates = candidates.Intersect(matching).ToArray();
            }
            if (candidates.Length == 0) throw new InvalidDataException("Le paquet désigne plusieurs modèles LMU incompatibles.");
            var paint = Read(Body) ?? throw new InvalidDataException("Ajoutez customskin.tga à côté de la carte de régions.");
            var regions = Read(Region);
            byte[]? thumbnail = null;
            foreach (var name in Previews)
                if (Read(name) is { } preview)
                {
                    if (preview.Length > 8 * 1024 * 1024) throw new InvalidDataException("Miniature LMU trop volumineuse.");
                    LiveryTextures.ReadPng(preview, 2048);
                    thumbnail ??= preview;
                }
            Choices.Add(new(title, paint, regions, thumbnail, candidates));

            byte[]? Read(string name)
            {
                if (!input.files.TryGetValue(prefix + name, out var data)) return null;
                used.Add(prefix + name);
                return data;
            }
        }
        if (input.files.Keys.Any(n => !used.Contains(n)))
            throw new InvalidDataException("Le paquet LMU contient des fichiers sans correspondance avec ses livrées.");
    }

    internal void Verify(string destination)
    {
        foreach (var (path, hash) in input.sources)
        {
            if (Pair.Any(n => Names.Equals(path, Path.Combine(destination, n))))
                throw new IOException("Cette paire occupe déjà le showroom. Utilisez une copie comme source.");
            using var stream = OpenLocal(path);
            if (Convert.ToHexString(SHA256.HashData(stream)) != hash)
                throw new IOException("La livrée reçue a changé. Rouvrez-la avant le transfert.");
        }
    }

    private static byte[] PrepareTexture(byte[] bytes, bool regions)
    {
        using var stream = new MemoryStream(bytes, false);
        var pixels = LiveryTextures.ReadTga(stream);
        if ((pixels.Width, pixels.Height) != (4096,4096))
            throw new InvalidDataException("Chaque TGA LMU doit mesurer 4 096 × 4 096 px.");
        if (regions && LiveryTextures.FirstInvalidLmuRegionPixel(pixels) >= 0)
            throw new InvalidDataException("Régions LMU invalides. Utilisez uniquement noir, rouge, vert, bleu et blanc opaques.");
        // Preserve the sender's uncompressed file, including its origin, alpha and metadata.
        return bytes[2] == 2 ? bytes : LiveryTextures.Tga(4096,4096,pixels.Rgba,false,bytes[16] == 32);
    }

    private static byte[] TemplateRegions(WorkshopVehicle car, string root)
    {
        var paths = WorkshopCatalog.Discover(car, root, null).Where(f => Names.Equals(Path.GetExtension(f), ".psd")
            && Names.Equals(Path.GetFileNameWithoutExtension(f), car.Template)).ToArray();
        const string help = "Régions du gabarit indisponibles ou ambiguës. Joignez customskin_region.tga à la carrosserie.";
        if (paths.Length != 1) throw new InvalidDataException(help);
        var path = paths[0];
        using var guard = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var index = PsdTemplateIndex.Read(path);
        if ((index.Width, index.Height) != (4096,4096)) throw new InvalidDataException(help);
        using var raster = NativeWorkshopPsd.LmuRegions(path, index) ?? throw new InvalidDataException(help);
        return LiveryTextures.Tga(4096,4096,raster.GetPixelSpan(),false);
    }

    internal static byte[] Preview(byte[] paint)
    {
        using var stream = new MemoryStream(paint, false);
        var small = LiveryTextures.Reduce(LiveryTextures.ReadTga(stream), 240, 240);
        return LiveryTextures.EncodePng(small.Width, small.Height, small.Rgba);
    }
}
