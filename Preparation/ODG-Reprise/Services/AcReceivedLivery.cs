// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static OpenDarkLivery.Candidate.Services.ReceivedLiveryFiles;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class AcReceivedLivery(ReceivedLiveryFiles input)
{
    internal sealed record Choice(string Name, string? Model, Dictionary<string, byte[]> Files)
    {
        internal byte[]? Preview => Files.GetValueOrDefault("preview.jpg") ?? Files.GetValueOrDefault("livery.png");
        internal string[] Textures => Files.Keys.Where(IsDds).ToArray();
        public override string ToString() => Model == null ? Name : $"{Name} · {Model}";
    }
    internal List<Choice> Choices { get; } = [];
    internal static bool Extra(string path) => Path.GetFileName(path).ToLowerInvariant() is "ui_skin.json" or "skin.ini" or "livery.png" or "preview.jpg";
    private static bool IsDds(string path) => path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
    private static bool IsAcPath(string path) => path.Split('/').Any(s => Names.Equals(s, "skins"));
    internal static string? Entry(string dir) => Directory.EnumerateFiles(dir).FirstOrDefault(f => Names.Equals(Path.GetFileName(f), "ui_skin.json"))
        ?? Directory.EnumerateFiles(dir, "*.dds").FirstOrDefault();

    internal static AcReceivedLivery? TryRead(string path, ReceivedLiveryFiles input, bool folder)
    {
        var zip = Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        var parent = new FileInfo(path).Directory!;
        var keys = input.files.Keys;
        if (keys.Any(k => k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) return null;
        if (!folder && !keys.Any(Extra) && !keys.Any(IsAcPath)
            && !(!zip && IsDds(path) && (Names.Equals(parent.Parent?.Name, "skins") || File.Exists(Path.Combine(parent.FullName, "ui_skin.json"))))
            && !keys.Any(n => IsDds(n) && Regex.IsMatch(Path.GetFileName(n), @"(?i)^(skin_?00|skinbase_default|carpaint_d|livery_d|ext_skin)\.dds$")))
            return null;
        if (keys.Any(n => !Extra(n) && !IsDds(n))) throw new InvalidDataException("Le paquet AC mélange plusieurs types de ressources.");
        if (!zip && (folder || Extra(path)))
        {
            LiveryDelivery.CheckDirectory(parent.FullName);
            foreach (var file in parent.EnumerateFiles().Where(f => Extra(f.Name) || IsDds(f.Name)))
                if (!keys.Contains(file.Name)) input.Include(file.FullName, SafeName(file.Name));
        }

        var package = new AcReceivedLivery(input);
        foreach (var group in input.files.GroupBy(p => p.Key[..(p.Key.LastIndexOf('/') + 1)], Names))
        {
            var parts = group.Key.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var model = parts.Length >= 3 && Names.Equals(parts[^2], "skins") ? parts[^3]
                : !zip && Names.Equals(parent.Parent?.Name, "skins") ? parent.Parent.Parent?.Name : null;
            var files = new Dictionary<string,byte[]>(Names);
            string? label = null;
            foreach (var (key, data) in group)
            {
                var name = AcGarage.Leaf(Path.GetFileName(key));
                if (IsDds(name)) AcTexture.Validate(data, false);
                else if (Names.Equals(name, "ui_skin.json"))
                {
                    using var metadata = JsonDocument.Parse(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
                    if (metadata.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Description de livrée AC invalide.");
                    label = AcGarage.Field(Encoding.UTF8.GetString(data), "skinname");
                }
                else if (Names.Equals(name, "skin.ini"))
                {
                    // Only the native, relative driver and crew equipment references.
                    if (data.Length > 16384 || Encoding.UTF8.GetString(data).Split('\n').Select(l => l.Trim()).Any(line =>
                        line.Length != 0 && !Regex.IsMatch(line, @"(?i)^(\[(crew|driver)\]|(suit|gloves|helmet|brand)\s*=\s*\\?[\w -]+(\\[\w -]+)*)$")))
                        throw new InvalidDataException("skin.ini contient des instructions non prises en charge.");
                }
                else AcTexture.CheckPreview(data);
                files.Add(name, data);
            }
            if (!files.Keys.Any(IsDds)) throw new InvalidDataException("Carrosserie DDS absente du dossier de livrée AC.");
            package.Choices.Add(new(label ?? parts.LastOrDefault() ?? (zip ? Path.GetFileNameWithoutExtension(path) : parent.Name), model, files));
        }
        return package;
    }

    internal void Verify(string destination)
    {
        foreach (var (path, hash) in input.sources)
        {
            if (Names.Equals(Path.GetDirectoryName(path), destination)) throw new IOException("Sélectionnez une autre destination pour cette copie.");
            using var stream = OpenLocal(path);
            if (Convert.ToHexString(SHA256.HashData(stream)) != hash) throw new IOException("La source a changé. Rouvrez la livrée.");
        }
    }
}
