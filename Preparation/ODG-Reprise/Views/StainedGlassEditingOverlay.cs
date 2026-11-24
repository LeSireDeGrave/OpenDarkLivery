// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public static class StainedGlassEditingOverlay
{
    // Visibility depends on the editing session, never on whether a boundary is still being drawn.
    public static IReadOnlyList<StainedGlassPath> VisibleBoundaries(StainedGlassFill? fill,bool editing,bool painting)
        =>editing&&fill!=null?fill.Boundaries:Array.Empty<StainedGlassPath>();
}
