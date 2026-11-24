// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public static class BooleanLayerConfirmation
{
    public static async Task<bool> ApplyAsync(LayerMergeDiagnostic? diagnostic,
        Func<LayerMergeDiagnostic, Task<bool>> confirm, Action apply)
    {
        if (diagnostic != null && !await confirm(diagnostic)) return false;
        apply();
        return true;
    }
}
