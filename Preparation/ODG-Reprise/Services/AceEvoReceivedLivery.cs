// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static OpenDarkLivery.Candidate.Services.ReceivedLiveryFiles;
using static OpenDarkLivery.Candidate.Services.AceEvoTextures;

namespace OpenDarkLivery.Candidate.Services;

// The sender's car and linker never replace a local SavedCar or its game-generated association.
internal sealed class AceEvoReceivedLivery
{
    internal sealed record Choice(string Name, string? Model, Guid? SourceCar,
        IReadOnlyDictionary<string,byte[]> Images, JsonArray? Materials)
    {
        public override string ToString() => Path.GetFileName(Name);

        // A revised texture in the same package updates only its own installation.
        internal Guid Project(Guid car) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"acevo-received/{car:D}/{Name.ToUpperInvariant()}"))[..16]);

        internal string? ResolveModel(AceEvoGarage.SavedCar[] garage)
        {
            var local = garage.Where(c => c.Id == SourceCar).Select(c => c.Model);
            return UniqueModel(local.Append(Model));
        }

        internal Dictionary<string,byte[]> Prepare(AceEvoGarage.SavedCar car)
        {
            if (!car.CanAssociate || Model != null && car.Model != Model)
                throw Invalid("Cette livrée ne correspond pas à la voiture sauvegardée.");
            var files = new Dictionary<string,byte[]>(Images, StringComparer.Ordinal);
            var color = files[Color];
            if (color.Length < 33) throw Invalid("Carrosserie PNG incomplète.");
            int width = BinaryPrimitives.ReadInt32BigEndian(color.AsSpan(16));
            int height = BinaryPrimitives.ReadInt32BigEndian(color.AsSpan(20));
            foreach (var (name, data) in files) VerifyPng(name, data, width, height, car.Model);
            if (Materials == null) AddManifest(files, car.Id);
            else
            {
                var materials = Materials.DeepClone().AsArray();
                var skin = materials.OfType<JsonObject>().Single(m => m["batch_name"]!.GetValue<string>() == "EXT_SKIN");
                // A sender can deliberately use the default mask for colour or PBR overrides.
                if (!files.ContainsKey(Detail) && !new[] { "red", "green", "blue" }.Any(k => HasOverride(skin[k])))
                {
                    EnsurePaintMask(files);
                    skin["splat_map_replacement_texture_path"] = Detail;
                }
                files.Add(Manifest, JsonSerializer.SerializeToUtf8Bytes(new { car_guid = car.Id, materials },
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            if (files.Values.Sum(b => b.LongLength) > MaxPackage) throw Invalid("Le paquet AC EVO dépasse 150 Mo.");
            return files;

            static bool HasOverride(JsonNode? value) => value switch
            {
                JsonObject obj => obj.Any(pair => HasOverride(pair.Value)),
                JsonValue number => number.GetValue<double>() != 0,
                _ => false
            };
        }
    }

    private readonly ReceivedLiveryFiles input;
    internal List<Choice> Choices { get; } = new();
    private static InvalidDataException Invalid(string message) => new(message);

    internal static bool Supports(string name) => Names.Equals(Path.GetFileName(name), Manifest)
        || Names.Equals(Path.GetFileName(name), Color);

    internal static AceEvoReceivedLivery? TryRead(string path, ReceivedLiveryFiles files)
    {
        if (!files.files.Keys.Any(Supports)) return null;
        return new(path, files);
    }

    private static string? UniqueModel(IEnumerable<string?> hints)
    {
        var models = hints.OfType<string>().Distinct().ToArray();
        if (models.Length > 1) throw Invalid("Les indices du paquet EVO désignent des modèles différents.");
        return models.SingleOrDefault();
    }

    private AceEvoReceivedLivery(string path, ReceivedLiveryFiles files)
    {
        input = files;
        var archive = path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var parent = new FileInfo(path).Directory!;
        if (!archive)
        {
            foreach (var name in Optional.Append(Manifest).Append(Color))
            {
                var file = Path.Combine(parent.FullName, name);
                if (!input.files.ContainsKey(name) && File.Exists(file)) input.Include(file, name);
            }
        }
        var used = new HashSet<string>(Names);
        var saves = new Dictionary<Guid,string>();
        var paths = input.files.Keys.ToList();
        if (!archive)
            paths.AddRange(parent.EnumerateFiles("*" + AceEvoGarage.SaveExtension).Take(MaxEntries).Select(f => f.Name));
        foreach (var name in paths.Where(n => n.EndsWith(AceEvoGarage.SaveExtension, StringComparison.OrdinalIgnoreCase)))
        {
            var stem = Path.GetFileNameWithoutExtension(name);
            if (stem.Length <= 37 || stem[^37] != '_' || !Guid.TryParseExact(stem[^36..], "D", out var guid)
                || !AceModel(stem[..^37], out var model) || !saves.TryAdd(guid, model))
                throw Invalid("Référence SavedCar inconnue ou en double dans le paquet reçu.");
            used.Add(name);
        }
        var roots = paths.Where(Supports).Select(n => n[..(n.LastIndexOf('/') + 1)]).Distinct(Names);
        foreach (var prefix in roots)
        {
            var title = prefix.Length > 0 ? prefix.TrimEnd('/') : archive ? Path.GetFileNameWithoutExtension(path) : parent.Name;
            var hints = title.Split('/').Select(AceEvoGarage.ModelHint).ToList();
            hints.Add(AceEvoGarage.ModelHint(archive ? Path.GetFileNameWithoutExtension(path) : parent.Parent?.Name ?? ""));
            if (input.files.ContainsKey(prefix + AceEvoDelivery.OwnerFile)) used.Add(prefix + AceEvoDelivery.OwnerFile);
            if (input.files.ContainsKey(prefix + AceEvoDelivery.LegacyOwnerFile)) used.Add(prefix + AceEvoDelivery.LegacyOwnerFile);
            var images = new Dictionary<string,byte[]>(StringComparer.Ordinal);
            Guid? source = null;
            JsonArray? materials = null;
            if (input.files.TryGetValue(prefix + Manifest, out var json))
            {
                used.Add(prefix + Manifest);
                var config = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
                    { AllowDuplicateProperties = false, MaxDepth = 10 }) as JsonObject ?? throw Invalid("Manifeste EVO invalide.");
                if (config["car_guid"] is JsonValue value)
                {
                    if (!value.TryGetValue<Guid>(out var id) || id == Guid.Empty) throw Invalid("Identifiant EVO invalide.");
                    source = id;
                    hints.Add(saves.GetValueOrDefault(id));
                }
                materials = config["materials"] as JsonArray ?? throw Invalid("Matériaux EVO absents.");
                var batches = new HashSet<string>();
                foreach (var node in materials)
                {
                    if (node is not JsonObject material || material["batch_name"]?.GetValue<string>() is not string batch
                        || batch is not ("EXT_SKIN" or "EXT_BANNER") || !batches.Add(batch)
                        || material["base"] is not JsonObject layer)
                        throw Invalid("Matériau AC EVO inconnu ou en double.");
                    var skin = batch == "EXT_SKIN";
                    Bind(layer, "base_color_replacement_texture_path", skin ? Color : Banner, true);
                    if (skin)
                    {
                        Bind(material, "splat_map_replacement_texture_path", Detail);
                        foreach (var (prop,file) in Pbr) Bind(layer, prop, file);
                    }
                    ValidateValues(material);
                }
            }
            else
            {
                foreach (var name in Optional.Prepend(Color).Where(n => n != Thumbnail))
                    if (input.files.ContainsKey(prefix + name)) ReadImage(name, name);
            }
            if (!images.ContainsKey(Color)) throw Invalid("Carrosserie EXT_SKIN manquante.");
            if (input.files.ContainsKey(prefix + Thumbnail)) ReadImage(Thumbnail, Thumbnail);
            if (images.Values.Sum(b => b.LongLength) > MaxPackage) throw Invalid("Paquet EVO trop volumineux.");
            Choices.Add(new(title, UniqueModel(hints), source, images, materials));

            void Bind(JsonObject obj, string property, string file, bool required = false)
            {
                var relative = obj[property]?.GetValue<string>();
                if (string.IsNullOrEmpty(relative))
                {
                    if (required) throw Invalid($"Texture obligatoire absente · {file}");
                    return;
                }
                ReadImage(SafeName(relative), file);
                obj[property] = file;
            }

            void ReadImage(string relative, string canonical)
            {
                if (!relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw Invalid("Seules les textures PNG EVO sont prises en charge.");
                var key = prefix + relative;
                if (!archive && !input.files.ContainsKey(key))
                    input.Include(Path.Combine(parent.FullName, relative), key);
                if (!input.files.TryGetValue(key, out var bytes) || bytes.Length > MaxFile)
                    throw Invalid($"PNG absent ou trop volumineux · {relative}");
                used.Add(key);
                images.Add(canonical, bytes);
            }
        }
        if (archive && paths.Any(name => !used.Contains(name)))
            throw Invalid("Le ZIP contient des fichiers sans correspondance avec ses livrées EVO.");

        static bool AceModel(string stem, out string model)
        {
            model = AceEvoGarage.NativeId(stem) ?? "";
            return model == stem;
        }
    }

    // Only the canonical file references bound above and numerical material values may reach the game.
    private static void ValidateValues(JsonObject material)
    {
        foreach (var (key, node) in material)
        {
            if (key == "batch_name") continue;
            if (key == "splat_map_replacement_texture_path" && (node?.GetValue<string>() is "" or Detail)) continue;
            if (key is not ("base" or "red" or "green" or "blue") || node is not JsonObject channel)
                throw Invalid("Propriété de matériau non prise en charge · " + key);
            foreach (var (name, value) in channel)
            {
                if (key == "base" && name.EndsWith("_replacement_texture_path", StringComparison.Ordinal))
                {
                    var path = value?.GetValue<string>();
                    if (path == "" || name == "base_color_replacement_texture_path" && path is Color or Banner
                        || Pbr.Any(p => p.Property == name && p.File == path)) continue;
                }
                if (value is JsonObject rgb && rgb.Count == 3 && rgb.All(pair => pair.Key is "x" or "y" or "z" && Number(pair.Value))) continue;
                if (!Number(value)) throw Invalid("Propriété de matériau non prise en charge · " + name);
            }
        }
        static bool Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d);
    }

    internal void Verify(string destination)
    {
        foreach (var (path, hash) in input.sources)
        {
            if (path.StartsWith(Path.TrimEndingDirectorySeparator(destination) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La destination remplacerait la source reçue. Ouvrez une copie.");
            using var stream = OpenLocal(path);
            if (Convert.ToHexString(SHA256.HashData(stream)) != hash)
                throw new IOException("Le paquet reçu a changé. Rouvrez-le avant de confirmer l’installation.");
        }
    }
}
