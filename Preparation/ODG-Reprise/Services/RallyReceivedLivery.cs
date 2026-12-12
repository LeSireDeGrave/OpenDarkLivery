// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using static OpenDarkLivery.Candidate.Services.ReceivedLiveryFiles;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class RallyReceivedLivery
{
    internal const string Body = "body_livery_albedo.dds";
    private static readonly string[] Textures = [Body, .. RallyMaterialFiles.Names];
    private static readonly string[] Resources = ["livery.json", "icon.png", .. Textures,
        .. Textures.Select(n => Path.ChangeExtension(n, ".png"))];
    internal static bool IsResource(string name) => Resources.Contains(name, Names);
    internal static bool Supports(string path) => IsResource(Path.GetFileName(path)) || Directory.Exists(path);
    private readonly ReceivedLiveryFiles input;
    internal sealed record Choice(string Name, string? Vehicle, Dictionary<string,byte[]> Files)
    {
        public override string ToString() => Name;
        internal Guid Id(string vehicle) => new(SHA256.HashData(Encoding.UTF8.GetBytes("acr-import/" + vehicle + "/"
            + Convert.ToHexString(SHA256.HashData(Files[Body]))))[..16]);
    }
    internal List<Choice> Choices { get; } = new();

    internal static RallyReceivedLivery? TryRead(string path, ReceivedLiveryFiles input)
    {
        if (!input.files.Keys.Any(name => IsResource(Path.GetFileName(name)))) return null;
        return new(path, input);
    }

    private RallyReceivedLivery(string path, ReceivedLiveryFiles input)
    {
        this.input = input;
        var archive = path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var parent = new FileInfo(path).Directory!;
        if (!archive)
        {
            foreach (var name in Resources)
            {
                var file = Path.Combine(parent.FullName, name);
                if (!input.files.ContainsKey(name) && File.Exists(file)) input.Include(file, name);
            }
        }
        foreach (var group in input.files.GroupBy(pair => pair.Key[..(pair.Key.LastIndexOf('/') + 1)], Names))
        {
            var files = new Dictionary<string,byte[]>(Names);
            foreach (var pair in group)
            {
                var name = Resources.SingleOrDefault(r => Names.Equals(r, Path.GetFileName(pair.Key)))
                    ?? throw new InvalidDataException("Le ZIP mélange des ressources étrangères à la livrée Rally.");
                if (name.EndsWith(".png") && name != "icon.png") name = Path.ChangeExtension(name, ".dds");
                if (!files.TryAdd(name, pair.Value)) throw new InvalidDataException("Deux versions de la même texture Rally.");
            }
            if (!files.ContainsKey(Body)) throw new InvalidDataException("La carrosserie body_livery_albedo.dds ou .png est absente.");
            var names = archive ? group.Key.Split('/').Append(Path.GetFileNameWithoutExtension(path))
                : new[] { parent.Name, parent.Parent?.Name ?? "" };
            var hints = AssettoCorsaRallyProfile.Vehicles.Where(id => names.Contains(id, Names)
                || names.Contains(AssettoCorsaRallyProfile.GameFolder(id), Names)).ToArray();
            if (hints.Length > 1) throw new InvalidDataException("Deux voitures différentes sont indiquées dans le paquet Rally.");
            var vehicle = hints.SingleOrDefault();
            if (archive && vehicle == null && Path.GetFileName(path) is "3_livery.zip" or "4_basecoat.zip" or "5_vehiclebody.zip"
                && WorkshopCatalog.SteamInstallation("acr") is { } steam
                && Names.Equals(parent.FullName, Path.GetFullPath(Path.Combine(steam.Root, "acr", "Content", "LiveryTemplates", "step-by-step"))))
                vehicle = "HyundaiI20NRally2";
            Choices.Add(new(group.Key.Length > 0 ? group.Key.TrimEnd('/') : archive ? Path.GetFileName(path) : parent.Name,
                vehicle, files));
        }
    }

    internal void Verify(string destination)
    {
        foreach (var (file, hash) in input.sources)
        {
            if (file.StartsWith(Path.TrimEndingDirectorySeparator(destination) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cette installation remplacerait sa propre source. Ouvrez une copie.");
            using var stream = OpenLocal(file);
            if (Convert.ToHexString(SHA256.HashData(stream)) != hash)
                throw new IOException("La livrée reçue a changé. Rouvrez le paquet.");
        }
    }

    internal Dictionary<string,byte[]> Prepare(Choice item, string vehicle)
    {
        if (!Choices.Contains(item) || !AssettoCorsaRallyProfile.Vehicles.Contains(vehicle)
            || item.Vehicle != null && item.Vehicle != vehicle)
            throw new InvalidDataException("Vérifiez la voiture du paquet Rally.");
        if (item.Files.ContainsKey(RallyMaterialFiles.WindowAlbedo) && !AssettoCorsaRallyProfile.SupportsBanner(vehicle))
            throw new InvalidDataException("Cette voiture ne prend pas en charge le bandeau fourni.");
        var result = new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach (var name in Textures)
            if (item.Files.TryGetValue(name, out var data))
                result.Add(name, RallyMaterialFiles.Prepare(name, data, data.AsSpan().StartsWith(new byte[]{137,80,78,71})));
        if (vehicle == "Peugeot306IIMaxi" && !result.ContainsKey(RallyMaterialFiles.WindowAlbedo))
            result.Add(RallyMaterialFiles.WindowAlbedo, AssettoCorsaRallyProfile.EncodeNeutralWindow());
        var json = item.Files.GetValueOrDefault("livery.json") ?? "{}"u8.ToArray();
        using var settings = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 5, AllowDuplicateProperties = false });
        Validate(settings.RootElement);
        result.Add("livery.json", json);
        if (item.Files.TryGetValue("icon.png", out var icon))
        {
            var image = LiveryTextures.ReadPng(icon, 48);
            if (image.Width != 48 || image.Height != 48) throw new InvalidDataException("L’icône attendue mesure 48 × 48 px.");
            result.Add("icon.png", icon);
        }
        else result.Add("icon.png", MakeIcon(result[Body], settings.RootElement));
        return result;
    }

    private static void Validate(JsonElement settings, bool rims = false)
    {
        static bool Unit(JsonElement v) => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && n is >= 0 and <= 1;
        static bool Colour(JsonElement v) => v.ValueKind == JsonValueKind.Object && v.EnumerateObject().Count() == 3
            && v.EnumerateObject().All(channel => channel.Name is "r" or "g" or "b" && Unit(channel.Value));
        if (settings.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Réglages Rally illisibles.");
        foreach (var p in settings.EnumerateObject())
        {
            if (!rims && p.Name == "RimParams") { Validate(p.Value, true); continue; }
            var valid = p.Name switch
            {
                "UseStickers" when !rims => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "BaseCoat_AlbedoColor" => Colour(p.Value),
                "Accent_Color" or "Accent_SubsurfaceColor" when !rims => Colour(p.Value),
                "BaseCoat_Roughness" or "BaseCoat_Metallic" or "WindowLivery_Roughness" or "ClearCoat_Blend"
                    or "ClearCoat_Roughness" => Unit(p.Value),
                _ => false
            };
            if (!valid) throw new InvalidDataException("Paramètre Rally invalide dans livery.json · " + p.Name);
        }
    }

    private static byte[] MakeIcon(byte[] body, JsonElement settings)
    {
        using var dds = new ImageMagick.MagickImage(body, ImageMagick.MagickFormat.Dds);
        dds.Resize(48, 48);
        var pixels = dds.ToByteArray(ImageMagick.MagickFormat.Rgba);
        var hasBase = settings.TryGetProperty("BaseCoat_AlbedoColor", out var colour);
        byte Channel(string name) => hasBase ? (byte)(colour.GetProperty(name).GetDouble() * 255) : (byte)255;
        var bg = new SKColor(Channel("r"), Channel("g"), Channel("b"));
        using var icon = new SKBitmap(48, 48);
        for (int i = 0; i < 48 * 48; i++)
        {
            int p = i * 4, a = pixels[p + 3];
            byte Blend(int channel, byte b) => (byte)((pixels[p + channel] * a + b * (255 - a) + 127) / 255);
            icon.SetPixel(i % 48, i / 48, new(Blend(0, bg.Red), Blend(1, bg.Green), Blend(2, bg.Blue)));
        }
        using var encoded = icon.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
