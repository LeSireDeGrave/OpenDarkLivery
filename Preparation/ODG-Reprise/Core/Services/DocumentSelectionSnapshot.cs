// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core.Services;

/// <summary>Stable object references, independent of the service's live selection view.</summary>
internal sealed class DocumentSelectionSnapshot
{
    private readonly IShape[] _shapes;
    public DocumentSelectionSnapshot(IEnumerable<IShape> shapes) => _shapes = shapes.Distinct().ToArray();

    public void Restore(IDocument document, ISelectionService selection)
    {
        var present = _shapes.Where(shape =>
        {
            var location = DocumentHierarchyLocator.Find(document, shape);
            return location != null && shape.IsVisible && location.Layer.IsVisible && location.Ancestors.All(group => group.IsVisible);
        }).ToArray();
        if (selection.GetSelectedShapes().SequenceEqual(present)) return;
        selection.ReplaceSelection(present);
    }
}
