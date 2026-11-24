// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Graphic colors only. No cut mode, device or manufacturing setting.</summary>
internal static class LightBurnGraphicPalette
{
    // Official numbered layer palette C00–C29, also matching the embedded
    // cubeshayah2 thumbnail for C07 and C27:
    // https://docs.lightburnsoftware.com/2.2/Reference/UI/ColorPalette/
    private static readonly VectorColor[] Colors = new[] {
        "#000000", "#0000FF", "#FF0000", "#00E000", "#D0D000", "#FF8000", "#00E0E0", "#FF00FF",
        "#B4B4B4", "#0000A0", "#A00000", "#00A000", "#A0A000", "#C08000", "#00A0FF", "#A000A0",
        "#808080", "#7D87B9", "#BB7784", "#4A6FE3", "#D33F6A", "#8CD78C", "#F0B98D", "#F6C4E1",
        "#FA9ED4", "#500A78", "#B45A00", "#004754", "#86FA88", "#FFDB66"
    }.Select(VectorColor.Parse).ToArray();

    // Numeric serialization of T1/T2 is not qualified by this lot's sources.
    internal static VectorColor? Get(int? index) => index is >= 0 and < 30 ? Colors[index.Value] : null;
}
