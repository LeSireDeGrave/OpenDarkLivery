// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2Overrides
{
    private const string Vehicle = Automobilista2Profile.Vehicle;
    internal const string UserFile = Vehicle + ".xml";
    internal const string TemplateFile = Vehicle + "_dist.xml";
    internal sealed record Transfer(Dictionary<string, byte[]> Files, Dictionary<string, string?> Expected, string? PreviousBody);

    internal static string[] InstallationNames(int slot) =>
        [BodyName(slot), UserFile];

    internal static string[][] RestorationSets(int slot) =>
        [InstallationNames(slot), [PreviewName(slot), UserFile], [BodyName(slot), PreviewName(slot), UserFile]];

    internal static Transfer Prepare(string directory, int slot, byte[] dds, byte[]? preview = null) =>
        PrepareFiles(directory, slot, dds, preview);

    internal static Transfer PreparePreview(string directory, int slot, byte[] preview) =>
        PrepareFiles(directory, slot, null, preview);

    private static Transfer PrepareFiles(string directory, int slot, byte[]? dds, byte[]? preview)
    {
        if (!Ams2SlotCatalog.IsKnown(slot))
            throw new IOException("Cet identifiant n’existe pas dans la liste vérifiée de la Mercedes-AMG GT3 Evo.");
        if (preview != null) Ams2Preview.Validate(preview);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (dds != null) files.Add(BodyName(slot), dds);
        if (preview != null) files.Add(PreviewName(slot), preview);
        var names = files.Keys.Append(UserFile).ToArray();
        var expected = LiveryDelivery.Inspect(directory, names);
        var current = Path.Combine(directory, UserFile);
        var source = expected[UserFile] == null ? Path.Combine(directory, TemplateFile) : current;
        var document = Read(source);
        var root = document.Root;
        if (root?.Name != "USER_OVERRIDES")
            throw new IOException("Le XML AMS2 doit contenir USER_OVERRIDES.");
        var matching = root.Elements("LIVERY_OVERRIDE")
            .Where(entry => int.TryParse((string?)entry.Attribute("LIVERY"), NumberStyles.None,
                CultureInfo.InvariantCulture, out var id) && id == slot).ToArray();
        if (matching.Length > 1) throw new IOException("Plusieurs entrées XML utilisent le même identifiant AMS2.");
        var entry = matching.SingleOrDefault();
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
            new XElement("TEXTURE", new XAttribute("NAME", "BODY")), BodyName(slot));
        if (preview != null)
        {
            SetPath(entry.Elements("PREVIEWIMAGE"), new XElement("PREVIEWIMAGE"), PreviewName(slot));
        }
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.None, Indent = false
        }))
            document.Save(writer);
        if (LiveryDelivery.Inspect(directory, names).Any(pair => pair.Value != expected[pair.Key]))
            throw new IOException("Le XML ou la texture a changé pendant la préparation.");
        files.Add(UserFile, output.ToArray());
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

    internal static IReadOnlyDictionary<int, string> ReadSlotNames(string directory)
    {
        var file = Path.Combine(directory, UserFile);
        var names = new Dictionary<int, string>();
        if (!File.Exists(file)) return names;
        var root = Read(file).Root;
        if (root?.Name != "USER_OVERRIDES") throw new IOException("Le XML AMS2 doit contenir USER_OVERRIDES.");
        foreach (var entry in root.Elements("LIVERY_OVERRIDE"))
        {
            if (!int.TryParse((string?)entry.Attribute("LIVERY"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !Ams2SlotCatalog.IsKnown(id)) continue;
            var name = (string?)entry.Attribute("NAME");
            if (!names.TryAdd(id, string.IsNullOrWhiteSpace(name) ? "Livrée personnalisée" : name))
                throw new IOException($"Plusieurs entrées XML utilisent le slot {id}.");
        }
        return names;
    }

    private static string BodyName(int slot) => "odl-body-" + slot.ToString(CultureInfo.InvariantCulture) + ".dds";
    private static string PreviewName(int slot) => "odl-preview-" + slot.ToString(CultureInfo.InvariantCulture) + ".dds";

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
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }
}
