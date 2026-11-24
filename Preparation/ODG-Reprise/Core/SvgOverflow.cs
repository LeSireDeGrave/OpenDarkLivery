// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

public static partial class SvgParser
{
    private static void ValidateOverflow(XmlElement element, XmlElement root)
    {
        var overflow = PaintProperty(element, "overflow");
        if (overflow.Length == 0) return;
        // Only the demonstrated root viewport case is admitted here. Its ink
        // must subsequently fit the physical viewport (ValidateOverflowContent).
        // Nested viewports remain subject to their separate V1 refusal.
        if (element == root && overflow == "visible") return;
        throw new NotSupportedException($"SVG V1 : overflow='{overflow}' non pris en charge dans <{element.LocalName}> ; " +
            "ODG ne peut pas encore reproduire fidèlement ce comportement de viewport.");
    }

    private static void ValidateOverflowContent(XmlElement root, IReadOnlyCollection<IShape> shapes)
    {
        if (PaintProperty(root, "overflow") != "visible") return;
        // SVG 1.1 standalone rendering retains an initial viewport clip. Do not
        // import unclipped ink outside it. The demonstrated file needs no clip
        // because all its ink lies strictly inside; native geometry stays intact.
        var viewport = ReadPageBounds(root);
        foreach (var shape in shapes.SelectMany(s => GroupHierarchy.VisibleLeaves(s)))
        {
            var bounds = InkBounds(shape);
            if (!double.IsFinite(bounds.MinX) || !double.IsFinite(bounds.MinY) ||
                !double.IsFinite(bounds.MaxX) || !double.IsFinite(bounds.MaxY) ||
                bounds.MinX < viewport.MinX || bounds.MinY < viewport.MinY ||
                bounds.MaxX > viewport.MaxX || bounds.MaxY > viewport.MaxY)
                throw new NotSupportedException("SVG V1 : overflow='visible' avec encre susceptible de dépasser le viewport ; " +
                    "ODG ne peut pas encore reproduire fidèlement le découpage initial d'un SVG autonome.");
        }
    }
}
