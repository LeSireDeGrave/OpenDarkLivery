// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

public static partial class SvgParser
{
    // A rectangular SVG clip can still cut stroked curves. Intersecting their
    // closed centerline areas would create strokes on the clipping boundary,
    // while retaining the source curves would expose ink outside the clip.
    // ODG V1 has no persistent clipping container: keep this loss explicit.
    private static NotSupportedException UnsupportedClipPath(XmlElement element, string reference) =>
        new("Ce SVG utilise un masque de découpe que cette version d'ODG ne peut pas encore reproduire fidèlement. " +
            $"clip-path={reference} dans <{element.LocalName}> ; le dessin n'est pas importé partiellement.");
}
