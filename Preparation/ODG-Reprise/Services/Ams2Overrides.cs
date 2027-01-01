// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2Overrides
{
    private const string Vehicle = Automobilista2Profile.Vehicle;
    internal const string UserFile = Vehicle + ".xml";
    internal const string TemplateFile = Vehicle + "_dist.xml";
    internal sealed record Transfer(Dictionary<string, byte[]> Files, Dictionary<string, string?> Expected, string? PreviousBody);
    internal sealed record BodySource(string RelativePath, byte[] Bytes);

    internal static bool HasInstalledBody(string directory, Ams2Vehicle car, int slot)
    {
        var entries = ReadUserEntries(directory, car).Where(e =>
            int.TryParse((string?)e.Attribute("LIVERY"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id == slot).ToArray();
        if (entries.Length != 1) return false;
        var bodies = entries[0].Elements("TEXTURE").Where(t =>
            string.Equals((string?)t.Attribute("NAME"), "BODY", StringComparison.OrdinalIgnoreCase)).ToArray();
        return bodies.Length == 1 && string.Equals((string?)bodies[0].Attribute("PATH"), BodyName(slot, car), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasInstalledPreview(string directory, Ams2Vehicle car, int slot) =>
        ReadUserEntries(directory, car).SingleOrDefault(e => (string?)e.Attribute("LIVERY") ==
            slot.ToString(CultureInfo.InvariantCulture))?.Elements("PREVIEWIMAGE").SingleOrDefault()?.Attribute("PATH")?.Value
            .Equals(PreviewName(slot, car), StringComparison.OrdinalIgnoreCase) == true;

    internal static BodySource ReadBodySource(string directory, int slot, Ams2Vehicle car)
    {
        var user = Path.Combine(directory, car.UserFile);
        var document = Read(File.Exists(user) ? user : Path.Combine(directory, car.DistributionFile));
        var installed = HasInstalledBody(directory, car, slot);
        if (installed) document = OriginalBodyXml(directory, car, slot);
        var matches = document.Root?.Elements("LIVERY_OVERRIDE")
            .Where(entry => (string?)entry.Attribute("LIVERY") == slot.ToString(CultureInfo.InvariantCulture))
            .Where(HasBody).ToArray();
        if (document.Root?.Name != "USER_OVERRIDES" || matches?.Length != 1)
            throw new InvalidDataException($"Référence BODY indéterminée pour la {car.Name}, slot {slot}.");
        var entry = matches[0];
        var relative = ((string)entry.Elements("TEXTURE").Single(element =>
            string.Equals((string?)element.Attribute("NAME"), "BODY", StringComparison.OrdinalIgnoreCase)).Attribute("PATH")!);
        var parts = relative.Split(['/', '\\']);
        if (!string.Equals(Path.GetExtension(relative), ".dds", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Le lien BODY du slot doit désigner un DDS local au dossier de la voiture.");
        if (parts[^1].StartsWith("odl-body-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Restaurez le BODY d’origine du slot avant de préparer un nouveau DDS BC3.");
        var full = LocalBodyPath(directory, parts);
        using var input = File.OpenRead(full);
        if (input.Length > 64L * 1024 * 1024) throw new InvalidDataException("Le BODY du slot est trop volumineux.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        var first = LiveryDds.ReadBc3(bytes)[0];
        if ((first.Width, first.Height) != car.AtlasSize && (first.Width, first.Height) != (car.BodyWidth, car.BodyHeight))
            throw new InvalidDataException($"Dimensions du BODY d’origine incompatibles avec la {car.Name}.");
        if (installed)
        {
            var active = LocalBodyPath(directory, [BodyName(slot, car)]);
            if (new FileInfo(active).Length != bytes.Length) throw new InvalidDataException("Le BODY installé a changé de format.");
            LiveryDds.VerifyBc3Reference(bytes, File.ReadAllBytes(active));
        }
        return new(Path.Combine(parts), bytes);
    }

    // Never paint over a previous BC3 export. Walk back from both active fingerprints
    // to the verified pre-install XML, then load the native DDS still referenced there.
    private static XDocument OriginalBodyXml(string directory, Ams2Vehicle car, int slot)
    {
        const string failure = "Restaurez le BODY d’origine du slot. Sa sauvegarde ne peut pas être vérifiée.";
        var body = BodyName(slot, car);
        var xml = car.UserFile;
        var active = LiveryDelivery.Inspect(directory, [body, xml]);
        var receipts = LiveryDelivery.ReadAms2History(directory, RestorationSets(slot, car));
        var seen = new HashSet<(string?, string?)>();
        var bodyHash = active[body];
        var xmlHash = active[xml];
        while (bodyHash != null && xmlHash != null && seen.Add((bodyHash, xmlHash)))
        {
            var candidates = receipts.Where(item =>
                item.After[xml] == xmlHash && item.After.GetValueOrDefault(body, bodyHash) == bodyHash
                && (item.Before[xml] != xmlHash || item.Before.GetValueOrDefault(body, bodyHash) != bodyHash))
                .DistinctBy(item => (item.Before[xml], item.Before.GetValueOrDefault(body, bodyHash))).Take(2).ToArray();
            if (candidates.Length != 1) break;
            var prior = candidates[0];
            xmlHash = prior.Before[xml];
            var previousXml = Path.Combine(prior.Path, xml);
            if (xmlHash == null || LiveryDelivery.Fingerprint(previousXml) != xmlHash) break;
            if (prior.Before.TryGetValue(body, out var previousBody))
            {
                bodyHash = previousBody;
                if (bodyHash == null)
                {
                    var document = Read(previousXml);
                    if (LiveryDelivery.Fingerprint(previousXml) == xmlHash) return document;
                    break;
                }
                if (LiveryDelivery.Fingerprint(Path.Combine(prior.Path, body)) != bodyHash) break;
            }
        }
        throw new InvalidDataException(failure);
    }

    internal static void RefuseBc1OverBc3(string directory, int slot, Ams2Vehicle car)
    {
        if (UsesBc3(directory, slot, car))
            throw new InvalidDataException($"Le slot {slot} de la {car.Name} utilise un BODY BC3. L'export BC1 vers ce slot est refusé.");
    }

    internal static bool UsesBc3(string directory, int slot, Ams2Vehicle car)
    {
        var xml = Path.Combine(directory, car.UserFile);
        if (!File.Exists(xml)) xml = Path.Combine(directory, car.DistributionFile);
        if (!File.Exists(xml)) return false;
        var entry = Read(xml).Root?.Elements("LIVERY_OVERRIDE").SingleOrDefault(node =>
            (string?)node.Attribute("LIVERY") == slot.ToString(CultureInfo.InvariantCulture));
        var relative = (string?)entry?.Elements("TEXTURE").SingleOrDefault(node =>
            string.Equals((string?)node.Attribute("NAME"), "BODY", StringComparison.OrdinalIgnoreCase))?.Attribute("PATH");
        if (string.IsNullOrWhiteSpace(relative)) return false;
        var parts = relative.Split(['/', '\\']);
        string path;
        try { path = LocalBodyPath(directory, parts); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        using var input = File.OpenRead(path);
        Span<byte> header = stackalloc byte[148];
        var length = input.ReadAtLeast(header, 132, throwOnEndOfStream: false);
        if (length < 128 || !header[..4].SequenceEqual("DDS "u8)) return false;
        return header[84..88].SequenceEqual("DXT5"u8) || (header[84..88].SequenceEqual("DX10"u8)
                && length >= 132 && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header[128..]) is >= 76 and <= 78);
    }

    private static string LocalBodyPath(string directory, string[] parts)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Le dossier des overrides ne doit pas être redirigé.");
        if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')
                || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("Le lien BODY du slot doit désigner un DDS local au dossier de la voiture.");
        var full = directory;
        foreach (var part in parts)
        {
            full = Path.Combine(full, part);
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Le lien BODY du slot ne doit pas traverser de redirection.");
        }
        return full;
    }

    internal static string[] InstallationNames(int slot, Ams2Vehicle? car = null) =>
        [BodyName(slot, car), (car ?? Ams2Vehicle.Mercedes).UserFile];

    internal static string[] PreviewInstallationNames(int slot, Ams2Vehicle car) => [PreviewName(slot, car), car.UserFile];

    internal static string[][] RestorationSets(int slot, Ams2Vehicle? car = null)
    {
        car ??= Ams2Vehicle.Mercedes;
        var preview = PreviewInstallationNames(slot, car);
        return [InstallationNames(slot, car), preview, [BodyName(slot, car), .. preview]];
    }

    internal static Transfer Prepare(string directory, int slot, byte[] dds, byte[]? preview = null,
        Ams2Vehicle? car = null, Ams2SlotObservation? observation = null) =>
        PrepareFiles(directory, slot, dds, preview, car ?? Ams2Vehicle.Mercedes, observation: observation);

    internal static byte[] PrepareBc3Configuration(string directory, int slot, byte[] body, byte[]? preview, Ams2Vehicle car,
        Ams2SlotObservation? observation = null) =>
        PrepareFiles(directory, slot, body, preview, car, export: true, observation: observation).Files[car.UserFile];

    internal static Transfer PreparePreview(string directory, int slot, byte[] preview, Ams2Vehicle? car = null,
        Ams2SlotObservation? observation = null) =>
        PrepareFiles(directory, slot, null, preview, car ?? Ams2Vehicle.Mercedes, observation: observation);

    private static Transfer PrepareFiles(string directory, int slot, byte[]? dds, byte[]? preview, Ams2Vehicle car,
        bool export = false, Ams2SlotObservation? observation = null)
    {
        if (!Ams2SlotCatalog.IsSelected(slot, car, observation))
            throw new IOException($"Cet identifiant n’existe pas dans la liste vérifiée de la {car.Name}.");
        var userFile = car.UserFile;
        if (preview != null) Ams2Preview.Validate(preview);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var bodyName = export ? "body.dds" : BodyName(slot, car);
        var previewName = export ? Ams2Preview.ExportName : PreviewName(slot, car);
        if (dds != null)
        {
            if (car == Ams2Vehicle.McLaren || UsesBc3(directory, slot, car)) LiveryDds.VerifyBc3Reference(ReadBodySource(directory, slot, car).Bytes, dds);
            else RefuseBc1OverBc3(directory, slot, car);
            files.Add(bodyName, dds);
        }
        if (preview != null) files.Add(previewName, preview);
        var names = files.Keys.Append(userFile).ToArray();
        var expected = LiveryDelivery.Inspect(directory, names);
        var current = Path.Combine(directory, userFile);
        var source = expected[userFile] == null ? Path.Combine(directory, car.DistributionFile) : current;
        if (car.Package != null) Ams2SlotCatalog.VerifyBodySpec(Path.Combine(directory, car.DistributionFile), car);
        XDocument document;
        try { document = Read(source); }
        catch (XmlException) when (expected[userFile] == null && car.Package != null)
        {
            // Some distribution files contain invalid comments around the examples.
            // The active user file always uses the strict parser and keeps its comments.
            document = ReadDistributionWithoutExamples(source);
        }
        catch (XmlException) when (expected[userFile] == null && car.AtlasOwner == Ams2Vehicle.Oreca
            && WorkshopAsset.Read(source, "XML Reiza").Sha256 ==
                "CD6F712326D3DF69613359B95B212E3C612B7A2EDA489CD437AE2E161F0CD279")
        {
            // This distribution file contains only examples, including an unclosed XML comment.
            document = new XDocument(new XElement("USER_OVERRIDES"));
        }
        var root = document.Root;
        if (root?.Name != "USER_OVERRIDES")
            throw new IOException("Le XML AMS2 doit contenir USER_OVERRIDES.");
        var matching = root.Elements("LIVERY_OVERRIDE")
            .Where(entry => int.TryParse((string?)entry.Attribute("LIVERY"), NumberStyles.None,
                CultureInfo.InvariantCulture, out var id) && id == slot).ToArray();
        if (matching.Length > 1) throw new IOException("Plusieurs entrées XML utilisent le même identifiant AMS2.");
        var entry = matching.SingleOrDefault();
        if (car == Ams2Vehicle.McLaren && (entry == null || expected[userFile] == null || !HasBody(entry)))
            throw new IOException($"Aucune entrée BODY active pour le slot {slot} de la {car.Name}.");
        if (entry == null)
        {
            if (dds == null) throw new IOException("Installez la carrosserie ODL avant de joindre sa miniature.");
            entry = new XElement("LIVERY_OVERRIDE", new XAttribute("LIVERY", slot),
                new XAttribute("NAME", "OpenDarkLivery " + slot.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("BASELIVERY", "Default"));
            root.Add(new XText("\n    "), entry, new XText("\n"));
        }
        else if (string.IsNullOrWhiteSpace((string?)entry.Attribute("BASELIVERY"))
            || string.IsNullOrWhiteSpace((string?)entry.Attribute("NAME")))
            throw new IOException("L’entrée AMS2 sélectionnée ne décrit pas la livrée de base et son nom.");

        var previous = dds == null ? null : SetPath(entry.Elements("TEXTURE").Where(texture =>
            string.Equals((string?)texture.Attribute("NAME"), "BODY", StringComparison.OrdinalIgnoreCase)),
            new XElement("TEXTURE", new XAttribute("NAME", "BODY")), bodyName);
        if (preview != null)
        {
            SetPath(entry.Elements("PREVIEWIMAGE"), new XElement("PREVIEWIMAGE"), previewName);
        }
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.None, Indent = false
        }))
            document.Save(writer);
        if (LiveryDelivery.Inspect(directory, names).Any(pair => pair.Value != expected[pair.Key]))
            throw new IOException("Le XML ou la texture a changé pendant la préparation.");
        files.Add(userFile, output.ToArray());
        return new(files, expected, previous);

        string? SetPath(IEnumerable<XElement> candidates, XElement created, string name)
        {
            var matches = candidates.ToArray();
            if (matches.Length > 1) throw new IOException($"Plusieurs entrées {created.Name} pour ce slot AMS2.");
            var target = matches.SingleOrDefault();
            var oldPath = (string?)target?.Attribute("PATH");
            if (expected[name] != null && !string.Equals(oldPath, name, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"Le fichier {name} est déjà présent sans être associé à cette entrée.");
            if (root.Elements("LIVERY_OVERRIDE").SelectMany(overrideEntry => overrideEntry.Elements())
                .Any(other => other != target && SamePath((string?)other.Attribute("PATH"), name)))
                throw new IOException($"Le fichier {name} est référencé par une autre entrée XML.");
            if (target == null) entry.Add(target = created);
            target.SetAttributeValue("PATH", name);
            return oldPath;
        }
    }

    internal static IReadOnlyDictionary<int, string> ReadSlotNames(string directory, Ams2Vehicle? car = null,
        Ams2SlotObservation? observation = null)
    {
        car ??= Ams2Vehicle.Mercedes;
        var entries = ReadUserEntries(directory, car);
        var names = Names(entries, id => Ams2SlotCatalog.IsSelected(id, car, observation));
        if (car == Ams2Vehicle.McLaren)
            foreach (var entry in entries.Where(entry => !HasBody(entry)))
                if (int.TryParse((string?)entry.Attribute("LIVERY"), out var id)) names.Remove(id);
        return names;
    }

    internal static IReadOnlyDictionary<int, string> ReadCustomSlots(string directory, Ams2Vehicle car) =>
        Names(ReadUserEntries(directory, car), _ => true);

    internal static IReadOnlyDictionary<int, string> ReadCustomPreviews(string directory, Ams2Vehicle car)
    {
        var previews = new Dictionary<int, string>();
        foreach (var entry in ReadUserEntries(directory, car))
        {
            if (!int.TryParse((string?)entry.Attribute("LIVERY"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || (string?)entry.Element("PREVIEWIMAGE")?.Attribute("PATH") is not { Length: > 0 } relative
                || !string.Equals(Path.GetExtension(relative), ".dds", StringComparison.OrdinalIgnoreCase)) continue;
            try { previews.TryAdd(id, LocalBodyPath(directory, relative.Split(['/', '\\']))); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
        }
        return previews;
    }

    private static XElement[] ReadUserEntries(string directory, Ams2Vehicle car)
    {
        var file = Path.Combine(directory, car.UserFile);
        if (!File.Exists(file)) return [];
        var root = Read(file).Root;
        if (root?.Name != "USER_OVERRIDES") throw new IOException("Le XML AMS2 doit contenir USER_OVERRIDES.");
        return root.Elements("LIVERY_OVERRIDE").ToArray();
    }

    private static Dictionary<int, string> Names(IEnumerable<XElement> entries, Func<int, bool> include)
    {
        var names = new Dictionary<int, string>();
        foreach (var entry in entries)
        {
            if (!int.TryParse((string?)entry.Attribute("LIVERY"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !include(id)) continue;
            var name = (string?)entry.Attribute("NAME");
            if (!names.TryAdd(id, string.IsNullOrWhiteSpace(name) ? "Livrée personnalisée" : name))
                throw new IOException($"Plusieurs entrées XML utilisent le slot {id}.");
        }
        return names;
    }

    private static bool HasBody(XElement entry) => entry.Elements("TEXTURE").Count(texture =>
        string.Equals((string?)texture.Attribute("NAME"), "BODY", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace((string?)texture.Attribute("PATH"))) == 1;

    private static string Prefix(Ams2Vehicle? car) => car == Ams2Vehicle.OrecaGen1 ? "odl-g1-" : "odl-";
    private static string BodyName(int slot, Ams2Vehicle? car) => Prefix(car) + "body-" + slot.ToString(CultureInfo.InvariantCulture) + ".dds";
    private static string PreviewName(int slot, Ams2Vehicle car) => Prefix(car) + "preview-" + slot.ToString(CultureInfo.InvariantCulture) + ".dds";

    private static bool SamePath(string? relative, string name)
    {
        if (string.IsNullOrWhiteSpace(relative)) return false;
        // The generated DDS is always a single filename beside the XML.
        var normalized = relative.Replace('\\', '/');
        return string.Equals(normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(), name,
            StringComparison.OrdinalIgnoreCase);
    }

    private static XDocument Read(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new IOException("Le XML AMS2 doit être un fichier ordinaire.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 2 * 1024 * 1024) throw new IOException("Le XML AMS2 est trop volumineux.");
        using var reader = XmlReader.Create(stream, ReaderSettings());
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XDocument ReadDistributionWithoutExamples(string path)
    {
        var source = new FileInfo(path);
        if (!source.Exists || source.Length > 2 * 1024 * 1024 || (source.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Le fichier de distribution Reiza doit être un fichier ordinaire.");
        var text = Regex.Replace(File.ReadAllText(path), "<!--.*?-->", string.Empty,
            RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        using var input = new StringReader(text);
        using var reader = XmlReader.Create(input, ReaderSettings());
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XmlReaderSettings ReaderSettings() =>
        new()
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024
        };
}
