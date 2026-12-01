// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Persistence;

internal sealed record OdlStoredAtlas(Guid Id, LiveryModel Model, string[] Parts);
internal sealed record OdlStoredAtlases(Guid ActiveId, OdlStoredAtlas[] Others);
internal sealed record StudioAtlas(Guid Id, LiveryModel Model, OdlAttachment Content)
{
    internal Document Open()
    {
        using var stream = new MemoryStream(Content.Bytes, writable: false);
        var document = OdlArchive.Read(stream, allowAtlases: false).Document;
        OdlArchive.Require(document is { Livery.Game: "studio3d", PortableModel: null } && document.Livery.Model == Model,
            "L’atlas enregistré ne correspond pas au modèle déclaré.");
        return document;
    }

    internal static StudioAtlas Capture(Document document, Guid id, OdlAttachment? profile)
    {
        using var stream = new MemoryStream();
        OdlArchive.Write(stream, OdlGraphMapper.Capture(document, standaloneAtlas: true, atlasProfile: profile));
        return new(id, document.Livery!.Model!, new(stream.ToArray()));
    }
}

internal sealed record StudioAtlases(Guid ActiveId, StudioAtlas[] Others)
{
    internal OdlStoredAtlases Capture(Dictionary<string, byte[]>? blobs) =>
        new(ActiveId, Others.Select(atlas => new OdlStoredAtlas(atlas.Id, atlas.Model, atlas.Content.Capture(blobs))).ToArray());

    internal static StudioAtlases? Restore(OdlStoredAtlases? state, LiveryProject? project,
        Dictionary<string, byte[]> blobs, HashSet<string> used)
    {
        if (state == null) return null;
        OdlArchive.Require(project is { Game: "studio3d", Model: { UvConfirmed: true, Material: not null, UvSet: not null } }
            && state.ActiveId != Guid.Empty && state.Others is { Length: > 0 }, "Groupe d’atlas invalide.");
        var materials = new HashSet<int> { project!.Model!.Material!.Value };
        var ids = new HashSet<Guid> { state.ActiveId };
        var atlases = new List<StudioAtlas>(state.Others.Length);
        foreach (var atlas in state.Others)
        {
            OdlArchive.Require(atlas is { Model: { UvConfirmed: true, Material: { } material, UvSet: >= 0 and <= 15 } }
                && atlas.Id != Guid.Empty && ids.Add(atlas.Id) && materials.Add(material) && material >= -1
                && atlas.Model.Sha256 is { Length: 64 } && atlas.Model.Sha256.All(Uri.IsHexDigit)
                && atlas.Model.Path is { Length: > 0 and <= 4096 }, "Association d’atlas incohérente.");
            var content = OdlAttachment.Restore(atlas.Parts, blobs, used) ?? throw new InvalidDataException("Atlas absent du projet.");
            atlases.Add(new(atlas.Id, atlas.Model, content));
        }
        return new(state.ActiveId, atlases.ToArray());
    }
}
