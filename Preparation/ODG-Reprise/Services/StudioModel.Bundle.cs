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
        ReadCore(path, new StudioModel(path), source =>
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

    internal static StudioModel ReadBundle(OdlAttachment bundle, Action<byte[]>? retainRootGlb = null)
    {
        using var input = new BinaryReader(new MemoryStream(bundle.Bytes, writable: false), Encoding.UTF8);
        if (input.ReadString() != "ODL-MODEL-1") throw new InvalidDataException("Signature du modèle incorporé invalide.");
        var root = BundlePath(input.ReadString());
        if (root.Contains('/')) throw new InvalidDataException("Modèle racine incorporé invalide.");
        var count = input.ReadInt32();
        if (count < 1 || count > (input.BaseStream.Length - input.BaseStream.Position) / 6)
            throw new InvalidDataException("Nombre de ressources incorporées incohérent.");
        using var memory = RasterMemoryBudget.Reserve(bundle.Bytes.LongLength * 2);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            var name = BundlePath(input.ReadString());
            var size = input.ReadInt32();
            if (size < 0 || size > input.BaseStream.Length - input.BaseStream.Position
                || !files.TryAdd(name, input.ReadBytes(size)))
                throw new InvalidDataException("Ressource incorporée invalide ou dupliquée.");
        }
        if (!files.ContainsKey(root) || input.BaseStream.Position != input.BaseStream.Length)
            throw new InvalidDataException("Modèle racine absent ou ressource inattendue.");
        var path = Path.GetFullPath(root, AppContext.BaseDirectory);
        return ReadCore(path, new StudioModel(path, files), result =>
        {
            if (result._files.Count != files.Count) throw new InvalidDataException("Ressource du modèle incorporé inutilisée.");
            if (retainRootGlb != null)
            {
                if (files.Count != 1 || !string.Equals(Path.GetExtension(root),".glb",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Cette opération attend un GLB autonome incorporé.");
                retainRootGlb(files[root]);
            }
        });
    }

    private static string BundlePath(string path)
    {
        if (path.Length is < 1 or > 1024 || path.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c))
            || path.Split('/').Any(piece => piece is "" or "." or ".." || piece.EndsWith(' ') || piece.EndsWith('.')))
            throw new InvalidDataException("Chemin de ressource 3D non portable · " + path);
        return path;
    }
}
