// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Services;

internal sealed partial class StudioModel
{
    internal static void VerifySelfContainedGlb(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != stream.Length)
            throw new InvalidDataException("Un GLB 2.0 autonome est requis.");
        var size = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x4E4F534A || size <= 0 || size > stream.Length - stream.Position)
            throw new InvalidDataException("En-tête JSON du GLB invalide.");
        using var json = JsonDocument.Parse(reader.ReadBytes(size));
        foreach (var group in new[] { "images", "buffers" })
            if (json.RootElement.TryGetProperty(group, out var assets))
                foreach (var asset in assets.EnumerateArray())
                    if (asset.TryGetProperty("uri", out var uri)
                        && !(uri.GetString()?.StartsWith("data:", StringComparison.Ordinal) ?? false))
                        throw new InvalidDataException("Le GLB doit incorporer ses ressources.");
    }

    internal static StudioModel ReadAdaptation(byte[] glb)
    {
        const string filename = "modele-adapte.glb";
        var path = Path.Combine(AppContext.BaseDirectory, filename);
        return ReadCore(path, new StudioModel(path, new(StringComparer.OrdinalIgnoreCase) { [filename] = glb }));
    }

    internal OdlAttachment Package()
    {
        var path = SourcePath ?? throw new InvalidOperationException("Ce modèle provient déjà d’un projet autonome.");
        using var buffer = new MemoryStream();
        using var output = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        var current=new StudioModel(path);
        if(Path.GetRelativePath(_physicalRoot!,current._physicalRoot!)!=".")
            throw new InvalidDataException("Le dossier physique du modèle a changé depuis l’association.");
        ReadCore(path, current, source =>
        {
            if (source.Sha256 != Sha256) throw new InvalidDataException("Le modèle ou ses textures ont changé depuis l’association.");
            var size = source._files.Sum(item => item.Value.LongLength + Encoding.UTF8.GetByteCount(item.Key) + 10) + 4096;
            if (size > System.Array.MaxLength) throw new InvalidDataException("Le modèle autonome dépasse la capacité du tampon contigu.");
            using var memory = RasterMemoryBudget.Reserve(size * 3);
            buffer.Capacity = (int)size;
            output.Write("ODL-MODEL-1");
            output.Write(BundlePath(Path.GetFileName(path)));
            output.Write(source._files.Count);
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (asset, bytes) in source._files)
            {
                var name = BundlePath(Path.GetRelativePath(source._resourceRoot, asset).Replace('\\', '/'));
                if (!known.Add(name)) throw new InvalidDataException("Deux chemins du modèle diffèrent uniquement par la casse.");
                output.Write(name);
                output.Write(bytes.Length);
                output.Write(bytes);
            }
        });
        return new(buffer.ToArray());
    }
}
