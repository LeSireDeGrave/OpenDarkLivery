// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed record GuideClonePlacement(GuideOrientation Axis, double PositionMm, SymmetryContentOrientation Orientation)
{
    internal DocumentAffine Map(IShape source) => Map(source.GetWorldBounds());

    internal DocumentAffine Map(ShapeBounds bounds)
    {
        var center = new Point(bounds.CenterX, bounds.CenterY);
        var horizontal = Axis == GuideOrientation.Horizontal;
        var reflection = horizontal ? DocumentAffine.Scale(1, -1) : DocumentAffine.Scale(-1, 1);
        var anchor = horizontal ? new Point(0, PositionMm) : new Point(PositionMm, 0);
        if (Orientation == SymmetryContentOrientation.Mirror)
            return DocumentAffine.Around(anchor, reflection);

        var target = DocumentAffine.Around(anchor, reflection).Apply(center);
        var placement = DocumentAffine.Translation(target.X - center.X, target.Y - center.Y);
        return Orientation == SymmetryContentOrientation.Rotate180
            ? placement * DocumentAffine.Around(center, DocumentAffine.Scale(-1, -1))
            : placement;
    }

    internal bool IsValid => Enum.IsDefined(Axis) && Enum.IsDefined(Orientation) &&
        double.IsFinite(PositionMm) && Math.Abs(PositionMm) <= GeometryConstants.MaxCoordinate;
}

internal sealed class GuideDuplication
{
    private readonly IDocument _document;
    private readonly WorkspaceGuide _guide;
    private readonly GuideSymmetry _settings;
    private readonly (DocumentNodeLocation Parent, IShape Source, IShape Copy)[] _copies;

    internal GuideDuplication(IDocument document, WorkspaceGuide guide, GuideSymmetry settings, IReadOnlyList<IShape> selection)
    {
        _document = document;
        _guide = guide;
        _settings = settings;
        var placement = new GuideClonePlacement(guide.Orientation, guide.PositionMm, settings.ContentOrientation);
        var selected = selection.ToHashSet();
        _copies = selection.Distinct().Where(source => IsOnSourceSide(source, guide, settings))
            .Select(source => (Source: source, Parent: DocumentHierarchyLocator.Find(document, source)))
            .Where(item => item.Parent is { IsEffectivelyLocked: false, Layer.IsVisible: true } parent &&
                parent.Ancestors.All(group => group.IsVisible && !selected.Contains(group)) &&
                item.Source.IsVisible && !item.Source.IsLocked &&
                item.Source is not LinkedCloneShape && LinkedCloneService.CanCreate(document, item.Source))
            .Select(item => (item.Parent!, item.Source, MakeCopy(document, item.Source, placement, settings.IsLive)))
            .ToArray();
    }

    internal IEnumerable<IShape> Preview => _copies.Select(item => item.Copy);
    internal int Count => _copies.Length;

    private static bool IsOnSourceSide(IShape shape, WorkspaceGuide guide, GuideSymmetry settings)
    {
        var bounds = shape.GetWorldBounds();
        var coordinate = guide.Orientation == GuideOrientation.Horizontal ? bounds.CenterY : bounds.CenterX;
        var distance = coordinate - guide.PositionMm;
        return settings.SourceSide == SymmetrySourceSide.Negative
            ? distance < -GeometryConstants.Tolerance
            : distance > GeometryConstants.Tolerance;
    }

    private static IShape MakeCopy(IDocument document, IShape source, GuideClonePlacement placement, bool linked)
    {
        var prefix = linked ? "Symétrie liée · " : "Copie symétrique · ";
        var name = prefix + source.Name;
        if (name.Length > GeometryConstants.MaxShapeNameLength)
            name = name[..GeometryConstants.MaxShapeNameLength];
        if (linked)
        {
            var transform = new CloneTransform(0, 0) { GuidePlacement = placement };
            var clone = new LinkedCloneShape(source.Id, id => LinkedCloneService.Nodes(document).FirstOrDefault(s => s.Id == id),
                transform, name: name) { IsFlattened = source.IsFlattened };
            return clone;
        }
        var copy = source.Clone();
        copy.Name = name;
        copy.IsSelected = false;
        copy.DocumentTransform = placement.Map(source) * AffineGeometry.EffectiveTransform(source);
        return copy;
    }

    internal void Apply(Action<IReadOnlyList<IShape>> select)
    {
        if (!_document.Guides.Contains(_guide) || _guide.Symmetry is not { } previous) return;
        var placements = _copies.Select(item =>
        {
            var transform = item.Copy is LinkedCloneShape ? DocumentAffine.Identity :
                AffineGeometry.ParentTransform(item.Source).Inverse() * item.Copy.DocumentTransform;
            return (item.Parent, item.Source, item.Copy, Transform: transform);
        }).OrderByDescending(item => item.Parent.Index).ToArray();
        var originals = _copies.Select(item => item.Source).ToArray();
        var copies = _copies.Select(item => item.Copy).ToArray();
        if (copies.Length == 0 && previous == _settings) return;
        _document.History.Push(new UndoableAction(copies.Length == 0 ? "Régler la symétrie" : "Dupliquer par symétrie",
            () =>
            {
                foreach (var item in placements)
                    DocumentHierarchyLocator.Find(_document, item.Copy)?.RemoveAtIndex();
                _guide.Symmetry = previous;
                if (copies.Length != 0) select(originals);
                _document.NotifyModified();
            },
            () =>
            {
                foreach (var item in placements)
                {
                    if (item.Copy is LinkedCloneShape && item.Source is GroupShape group)
                        group.AttachCloneSourceGuard(() => LinkedCloneService.ClonesOf(_document, group).Count != 0);
                    item.Copy.DocumentTransform = item.Transform;
                    item.Parent.Insert(item.Parent.Index + 1, item.Copy);
                }
                _guide.Symmetry = _settings;
                if (copies.Length != 0) select(copies);
                _document.NotifyModified();
            }));
    }
}
