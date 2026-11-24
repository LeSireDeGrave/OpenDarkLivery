// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Explicit V3 desktop allowlist; IDs resolve the same UI commands.
/// No machine, shell, arbitrary file path or script operation is exposed.</summary>
internal static class StreamDeckCommandCatalog
{
    internal static IReadOnlyList<string> Ids { get; } = System.Array.AsReadOnly(new[] {
        "file.new", "file.open", "file.save", "file.saveAs",
        "selection.clear", "selection.selectAll",
        "create.line", "create.text", "create.rectangle", "create.circle", "create.ellipse", "create.triangle", "create.diamond",
        "create.regularpolygon", "create.star", "create.spiral", "create.path",
        "edit.undo", "edit.redo", "edit.copy", "edit.paste", "edit.cut", "edit.duplicate", "edit.delete",
        "object.group", "object.ungroup", "object.lock", "object.unlock", "object.flatten", "path.convert",
        "path.nodes.edit", "path.closed.toggle", "path.segment.cubic", "path.node.Angle", "path.node.Smooth", "path.node.Symmetric",
        "path.boolean.union", "path.boolean.difference", "path.boolean.intersection", "path.boolean.xor",
        "text.bold", "text.italic", "text.underline", "text.overline", "text.strike",
        "text.align.Left", "text.align.Center", "text.align.Right", "text.path.Place", "text.path.Remove", "text.path.Reverse",
        "guides.angles", "guides.angularSnap", "guides.step.15", "guides.step.30", "guides.step.45",
        "view.zoom.in", "view.zoom.out", "object.center", "object.position.edit", "object.rotation.edit",
        "object.mirror.horizontal", "object.mirror.vertical", "object.arrange.AlignLeft", "object.arrange.AlignHorizontalCenter", "object.arrange.AlignRight",
        "layers.mergeSelected", "layer.groupContents", "editingGuides.showAll", "editingGuides.hideAll", "editingGuides.toggleSelectionFrame", "editingGuides.toggleTransformHandles", "editingGuides.toggleNodes", "editingGuides.toggleBezierHandles", "editingGuides.toggleBezierLines", "editingGuides.toggleGuidesHV", "editingGuides.toggleAngles", "editingGuides.toggleDistances", "editingGuides.togglePivot"
    });
    internal static bool Contains(string? id) => id != null && Ids.Contains(id, System.StringComparer.Ordinal);
}
