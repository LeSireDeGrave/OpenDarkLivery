// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record LayeredSource(string Format, int Width, int Height, string[] Diagnostics,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Dictionary<Guid, ArtworkLayerRole>? LayerRoles = null)
{
    internal void Validate()
    {
        if (Format is not { Length: > 0 and <= 32 } || Width is < 1 or > 8192 || Height is < 1 or > 8192
            || Diagnostics is not { Length: <= 4096 } || Diagnostics.Any(note => note is not { Length: <= 2048 })
            || LayerRoles is { } roles && (roles.Count > 4096 || roles.Any(pair => pair.Key == Guid.Empty || !Enum.IsDefined(pair.Value))))
            throw new InvalidDataException("Métadonnées d’import PSD/XCF invalides.");
    }
}
