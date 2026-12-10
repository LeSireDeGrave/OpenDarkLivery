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
