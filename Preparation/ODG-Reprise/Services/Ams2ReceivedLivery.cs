// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using static OpenDarkLivery.Candidate.Services.ReceivedLiveryFiles;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

// Imported entries stay in memory. Only the local AMS2 profile constructs destination names.
internal sealed class Ams2ReceivedLivery
{
    private static InvalidDataException Invalid(string message) => new(message);

    internal sealed record Choice(string Name, byte[] Body, byte[]? Preview, Ams2Vehicle[] Vehicles, bool Identified)
    {
        public override string ToString() => Name;
    }

    internal sealed record Selection(Choice Item, Ams2Vehicle Car, IReadOnlyDictionary<string,string> Sources)
    {
        internal string Digest { get; } = Convert.ToHexString(SHA256.HashData(Item.Body));
        internal Guid Id { get; } = new(SHA256.HashData(Encoding.UTF8.GetBytes("ams2-import/" + Car.Id + "/"
            + Convert.ToHexString(SHA256.HashData(Item.Body))))[..16]);
        internal string Category => VehicleCatalog.Find("ams2", "", Car.CatalogId)?.Class.Name
            ?? throw Invalid("Catégorie AMS2 inconnue pour cette voiture.");

        internal void CheckSource(string directory, int slot)
        {
            if (!Item.Vehicles.Contains(Car) || !Compatible(Item.Body, Car))
                throw Invalid("La texture ne correspond plus au véhicule.");
            var names = Ams2Overrides.RestorationSets(slot, Car).SelectMany(set => set)
                .Select(name => Path.GetFullPath(Path.Combine(directory, name))).ToHashSet(Names);
            foreach (var (path, hash) in Sources)
            {
                if (names.Contains(path)) throw Invalid("Cette destination remplacerait un fichier reçu. Utilisez une copie.");
                using var input = OpenLocal(path);
                if (Convert.ToHexString(SHA256.HashData(input)) != hash)
                    throw Invalid("Le fichier reçu a changé. Ouvrez-le à nouveau avant l’installation.");
            }
        }

        internal Ams2InstallProgress Read() => LiveryGuideJournal.ReadReceived(Id);
        internal void Save(Ams2InstallProgress progress) => LiveryGuideJournal.SaveReceived(Id, progress);
    }

    private readonly ReceivedLiveryFiles input;
    private Dictionary<string,string> sources => input.sources;
    private Dictionary<string,byte[]> files => input.files;
    private Ams2ReceivedLivery(ReceivedLiveryFiles input) => this.input = input;
    internal List<Choice> Choices { get; } = new();
    internal Selection Select(Choice item, Ams2Vehicle car) =>
        Choices.Contains(item) && item.Vehicles.Contains(car) ? new(item, car, sources)
            : throw Invalid("Choisissez une voiture compatible avec la livrée.");

    internal static bool Supports(string path) => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".dds" or ".xml";

    internal static Ams2ReceivedLivery Open(string path) => Open(path, ReceivedLiveryFiles.Read(path));

    internal static Ams2ReceivedLivery Open(string path, ReceivedLiveryFiles input)
    {
        if (!Supports(path)) throw Invalid("Choisissez un fichier DDS, XML ou ZIP pour AMS2.");
        var package = new Ams2ReceivedLivery(input);
        var name = SafeName(Path.GetFileName(path));
        foreach (var (resource, bytes) in input.files)
        {
            if (IsXml(resource)) continue;
            if (!resource.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) throw Invalid("Ressource AMS2 inconnue.");
            CheckDds(bytes);
        }
        var configs = package.files.Keys.Where(IsXml).ToArray();
        if (configs.Length > 1) throw Invalid("Plusieurs configurations AMS2. Ouvrez celle de la voiture voulue séparément.");
        if (configs.Length == 1) package.ReadConfiguration(configs[0], IsXml(name) ? Path.GetDirectoryName(path) : null);
        else
        {
            var bodies = package.files.Where(f => !IsPreview(f.Key)).ToArray();
            var previews = package.files.Where(f => IsPreview(f.Key)).ToArray();
            if (previews.Length > 0 && (bodies.Length != 1 || previews.Length != 1))
                throw Invalid("Association de la miniature incertaine. Joignez le XML AMS2 ou ouvrez le DDS de carrosserie seul.");
            foreach (var (file, bytes) in bodies)
                package.AddChoice(file, file, bytes, previews.SingleOrDefault().Value, null, name);
        }
        if (package.Choices.Count == 0) throw Invalid("Aucune carrosserie BODY compatible dans ce fichier.");
        return package;
    }

    private static bool IsXml(string name) => name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
    private static bool IsPreview(string name) => Path.GetFileNameWithoutExtension(name).Contains("preview", StringComparison.OrdinalIgnoreCase);

    private void ReadConfiguration(string xml, string? folder)
    {
        using var reader = XmlReader.Create(new MemoryStream(files[xml], false), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = XmlLimit,
            MaxCharactersFromEntities = 1024
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != "USER_OVERRIDES" || root.Elements().Any(e => e.Name != "LIVERY_OVERRIDE"))
            throw Invalid("Configuration de livrée AMS2 attendue.");
        if (root.Elements().Take(MaxEntries + 1).Count() > MaxEntries) throw Invalid("Trop de livrées dans la configuration.");
        var profile = Ams2Vehicle.Find(Path.GetFileNameWithoutExtension(xml));
        if (profile == null && !Names.Equals(Path.GetFileName(xml), "override.xml"))
            throw Invalid("Nom de configuration AMS2 inconnu. Ouvrez directement la carrosserie DDS.");
        var prefix = xml[..(xml.LastIndexOf('/') + 1)];
        var used = new HashSet<string>(Names) { xml };
        (string Name, byte[] Data) Resource(XElement node)
        {
            var name = prefix + SafeName((string?)node.Attribute("PATH") ?? "");
            if (!name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) throw Invalid("Seules les textures DDS sont admises.");
            if (!files.ContainsKey(name) && folder != null)
            {
                input.Include(Path.Combine(folder, name), name);
                CheckDds(files[name]);
            }
            if (!files.TryGetValue(name, out var item)) throw Invalid($"Texture absente du ZIP : {name}");
            used.Add(name);
            return (name, item);
        }
        foreach (var entry in root.Elements())
        {
            var body = entry.Elements("TEXTURE").Where(e => Names.Equals((string?)e.Attribute("NAME"), "BODY")).ToArray();
            var preview = entry.Elements("PREVIEWIMAGE").ToArray();
            if (body.Length != 1 || preview.Length > 1 || entry.Elements().Count() != 1 + preview.Length
                || entry.Descendants().Any(n => n.HasElements))
                throw Invalid("Ce pack contient des ressources supplémentaires. Ouvrez le DDS BODY seul ou un pack BODY avec sa miniature.");
            var resource = Resource(body[0]);
            var label = (string?)entry.Attribute("NAME");
            if (label is { Length: > 150 } || label?.Any(char.IsControl) == true) throw Invalid("Nom de livrée invalide.");
            AddChoice(string.IsNullOrWhiteSpace(label) ? resource.Name : label, resource.Name, resource.Data,
                preview.Length == 1 ? Resource(preview[0]).Data : null, profile, xml);
        }
        if (files.Count != used.Count) throw Invalid("Le ZIP contient des fichiers sans correspondance dans le XML.");
    }

    private void AddChoice(string label, string name, byte[] data, byte[]? preview, Ams2Vehicle? profile, string container)
    {
        if (preview != null) Ams2Preview.Validate(preview);
        var tokens = Path.GetFileNameWithoutExtension(name).ToLowerInvariant().Split(['_', '-', '.', ' ']);
        if (tokens.Any(t => t is "spec" or "specular" or "fresnel" or "normal" or "plate" or "helmet" or "visor"
            or "gloves" or "window" or "windows" or "wheel" or "wheels" or "rim" or "rims" or "numberplate"))
            throw Invalid("Cette ressource n’est pas une carrosserie. Choisissez la texture BODY.");
        var vehicles = Ams2Vehicle.Profiles.Append(Ams2Vehicle.OrecaGen1).Where(car => Compatible(data, car)).ToArray();
        var parts = name.Split('/').Append(Path.GetFileNameWithoutExtension(name)).Append(Path.GetFileNameWithoutExtension(container));
        if (sources.Count == 1 && sources.Keys.Single().EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
        {
            var parent = new FileInfo(sources.Keys.Single()).Directory;
            if (parent != null) parts = parts.Append(parent.Name).Append(parent.Parent?.Name ?? "");
        }
        var identified = profile != null;
        foreach (var hint in parts.Select(Ams2Vehicle.Find).OfType<Ams2Vehicle>())
        {
            if (hint != Ams2Vehicle.Oreca) identified = true;
            // The common Oreca directory alone never distinguishes IMSA from Gen 1.
            vehicles = vehicles.Where(car => car == hint || hint == Ams2Vehicle.Oreca && car == Ams2Vehicle.OrecaGen1).ToArray();
        }
        if (profile != null) vehicles = vehicles.Where(car => car == profile).ToArray();
        if (vehicles.Length == 0)
            throw Invalid("Véhicule, variante ou format BODY incompatible. Vérifiez le nom du dossier, le XML et les dimensions DDS.");
        Choices.Add(new(label, data, preview, vehicles, identified && vehicles.Length == 1));
    }

    private static int Field(byte[] dds, int offset) => BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(offset));
    private static void CheckDds(byte[] data)
    {
        if (data.Length < 128 || !data.AsSpan(0,4).SequenceEqual("DDS "u8) || Field(data,4) != 124
            || Field(data,76) != 32 || Field(data,112) != 0 || Field(data,24) > 1 || (Field(data,8) & 0x800000) != 0
            || (Field(data,108) & 0x1000) == 0)
            throw Invalid("DDS 2D invalide ou incomplet.");
        if (Field(data,84) == 0) { Ams2Preview.Validate(data); return; }
        if ((Field(data,80) & 4) == 0) throw Invalid("Format DDS invalide.");
        if (data.AsSpan(84,4).SequenceEqual("DXT5"u8)) { LiveryDds.ReadBc3(data); return; }
        int w = Field(data,16), h = Field(data,12), levels = Field(data,28);
        if (!data.AsSpan(84,4).SequenceEqual("DXT1"u8) || w is < 1 or > 6144 || h is < 1 or > 6144
            || levels != 1 + BitOperations.Log2((uint)Math.Max(w,h)) || (Field(data,8) & 0x20000) == 0
            || (Field(data,108) & 0x400000) == 0) throw Invalid("Carrosserie DDS DXT1 avec tous ses niveaux ou BC3 McLaren attendue.");
        var length = 128;
        for (var n = 0; n < levels; n++)
        {
            length += ((w + 3) / 4) * ((h + 3) / 4) * 8;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        if (data.Length != length) throw Invalid("Données DDS tronquées ou excédentaires.");
    }

    private static bool Compatible(byte[] data, Ams2Vehicle car) =>
        Field(data,16) == car.BodyWidth && Field(data,12) == car.BodyHeight &&
        data.AsSpan(84,4).SequenceEqual(car == Ams2Vehicle.McLaren ? "DXT5"u8 : "DXT1"u8);
}
