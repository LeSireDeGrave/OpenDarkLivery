// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed record GuideClonePlacement(GuideOrientation Axis, double PositionMm, SymmetryContentOrientation Orientation)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? GuideId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Angle { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Manual { get; init; }
    internal GuideClonePlacement On(WorkspaceGuide guide) => this with
        { GuideId = guide.Id, Axis = guide.Orientation, PositionMm = guide.PositionMm, Angle = guide.Angle };

    internal DocumentAffine Map(IShape source) => Map(source.GetWorldBounds());

    internal DocumentAffine Map(ShapeBounds bounds)
    {
        if (Manual) return DocumentAffine.Identity;
        var center = new Point(bounds.CenterX, bounds.CenterY);
        var horizontal = Axis == GuideOrientation.Horizontal;
        var reflection = horizontal ? DocumentAffine.Scale(1, -1) : DocumentAffine.Scale(-1, 1);
        var anchor = horizontal ? new Point(0, PositionMm) : new Point(PositionMm, 0);
        if (Axis == GuideOrientation.Inclined)
        {
            var line = WorkspaceGuide.Geometry(Axis, PositionMm, Angle);
            anchor = line.Origin;
            reflection = DocumentAffine.Rotation(2 * Angle) * DocumentAffine.Scale(1, -1);
        }
        if (Orientation == SymmetryContentOrientation.Mirror)
            return DocumentAffine.Around(anchor, reflection);

        var target = DocumentAffine.Around(anchor, reflection).Apply(center);
        var placement = DocumentAffine.Translation(target.X - center.X, target.Y - center.Y);
        return Orientation == SymmetryContentOrientation.Rotate180
            ? placement * DocumentAffine.Around(center, DocumentAffine.Scale(-1, -1))
            : placement;
    }

    // The historical Preserve mode translates the whole group. Smart copies
    // reflect leaf centres separately, keeping all intermediate local frames.
    internal DocumentAffine Project(IShape source, IShape copy, ShapeBounds bounds, Document? document)
    {
        var world = AffineGeometry.EffectiveTransform(source);
        if (Orientation is not (SymmetryContentOrientation.Readable or SymmetryContentOrientation.SameOrientation))
            return Map(bounds) * world;

        if (source is IGroupShape group && copy is IGroupShape target)
        {
            copy.DocumentTransform = AffineGeometry.ParentTransform(copy).Inverse() * world;
            var inverse = world.Inverse();
            for (var i = 0; i < group.Children.Count; i++)
            {
                var child = group.Children[i];
                var replica = target.Children[i];
                replica.DocumentTransform = inverse * Project(child, replica, child.GetWorldBounds(), document);
            }
            return world;
        }

        var center = new Point(bounds.CenterX, bounds.CenterY);
        var opposite = Map(bounds).Apply(center);
        var orientation = DocumentAffine.Identity;
        if (Orientation == SymmetryContentOrientation.Readable)
        {
            // Rotate the world baseline onto the reversed reflected baseline.
            // A rigid rotation keeps the original handedness even under shear.
            var basis = world * DocumentAffine.Rotation(ReflectionGeometry.VisualRotation(source));
            var angle = Math.Atan2(basis.B, basis.A) * 180 / Math.PI;
            orientation = DocumentAffine.Rotation(ReadingAngle(document, center, opposite, angle));
        }
        var result = DocumentAffine.Translation(opposite.X, opposite.Y) * orientation *
            DocumentAffine.Translation(-center.X, -center.Y) * world;
        // A rotated asymmetric outline can change its bounding-box centre.
        copy.DocumentTransform = AffineGeometry.ParentTransform(copy).Inverse() * result;
        var placed = copy.GetWorldBounds();
        return DocumentAffine.Translation(opposite.X - placed.CenterX, opposite.Y - placed.CenterY) * result;
    }

    private double ReadingAngle(Document? document, Point center, Point opposite, double angle)
    {
        var fallback = (Axis == GuideOrientation.Inclined ? 180 + 2 * Angle : Axis == GuideOrientation.Horizontal ? 180 : 0) - 2 * angle;
        if (document?.Livery is not { Symmetries: { Length: > 0 } pairs } project) return fallback;
        bool Contains(string name, Point p)
        {
            var (u, v) = project.CanvasToUv(document.PageBounds, p.X, p.Y);
            return project.Zones.Any(z => z.Name == name && u >= z.U && u < z.U + z.Width &&
                v >= z.V && v < z.V + z.Height);
        }
        // Confirmed UV axes may resolve orientation, never stretch an island
        // or replace the position dictated by the document guide.
        var matches = pairs.Where(pair =>
            Contains(pair.Source, center) && Contains(pair.Target, opposite) ||
            Contains(pair.Target, center) && Contains(pair.Source, opposite)).Take(2).ToArray();
        if (matches.Length != 1) return fallback;
        var pair = matches[0];
        if (pair.MirrorU == pair.MirrorV) return pair.MirrorU ? 180 : 0;
        return (pair.MirrorV ? 180 : 0) - 2 * angle;
    }

    internal bool IsValid => GuideId != Guid.Empty && double.IsFinite(Angle) && Math.Abs(Angle) <= 360 && Enum.IsDefined(Axis) && Enum.IsDefined(Orientation) &&
        double.IsFinite(PositionMm) && Math.Abs(PositionMm) <= GeometryConstants.MaxCoordinate;
}

internal sealed class GuideDuplication
{
    private readonly IDocument _document;
    private readonly WorkspaceGuide? _guide;
    private readonly GuideSymmetry _settings;
    private readonly bool _fromSelection;
    private readonly (DocumentNodeLocation Parent, IShape Source, IShape Copy)[] _copies;

    internal GuideDuplication(IDocument document, WorkspaceGuide? guide, GuideSymmetry settings, IReadOnlyList<IShape> selection, bool fromSelection = false, Point? destination = null)
    {
        _document = document;
        _guide = guide;
        _fromSelection = fromSelection;
        _settings = fromSelection ? guide?.Symmetry ?? settings : settings;
        if (guide == null && destination == null) throw new ArgumentNullException(nameof(guide));
        var placement = guide == null
            ? new GuideClonePlacement(GuideOrientation.Horizontal, 0, SymmetryContentOrientation.Preserve) { Manual = true }
            : new GuideClonePlacement(guide.Orientation, guide.PositionMm, settings.ContentOrientation).On(guide);
        var selected = selection.ToHashSet();
        _copies = selection.Distinct().Where(source => fromSelection || guide == null || IsOnSourceSide(source, guide, settings))
            .Select(source => (Source: source, Parent: DocumentHierarchyLocator.Find(document, source)))
            .Where(item => item.Parent is { Layer.IsVisible: true } parent &&
                parent.Ancestors.All(group => group.IsVisible && !selected.Contains(group)) &&
                item.Source.IsVisible &&
                item.Source is not LinkedCloneShape && LinkedCloneService.CanCreate(document, item.Source))
            .Select(item => (item.Parent!, item.Source, MakeCopy(document, item.Source, placement, settings.IsLive)))
            .ToArray();
        if (destination is { } point && Count > 0)
        {
            var boxes = Preview.Select(s => s.GetWorldBounds()).ToArray();
            var dx = point.X - (boxes.Min(b => b.MinX) + boxes.Max(b => b.MaxX)) / 2;
            var dy = point.Y - (boxes.Min(b => b.MinY) + boxes.Max(b => b.MaxY)) / 2;
            foreach (var copy in Preview)
                if (copy is LinkedCloneShape clone) clone.Translate(dx, dy);
                else copy.DocumentTransform = DocumentAffine.Translation(dx, dy) * copy.DocumentTransform;
        }
    }

    internal IEnumerable<IShape> Preview => _copies.Select(item => item.Copy);
    internal int Count => _copies.Length;

    private static bool IsOnSourceSide(IShape shape, WorkspaceGuide guide, GuideSymmetry settings)
    {
        var bounds = shape.GetWorldBounds();
        var coordinate = guide.Coordinate(bounds.CenterX, bounds.CenterY);
        var distance = coordinate - guide.PositionMm;
        return settings.SourceSide == SymmetrySourceSide.Negative
            ? distance < -GeometryConstants.Tolerance
            : distance > GeometryConstants.Tolerance;
    }

    internal static IShape MakeCopy(IDocument document, IShape source, GuideClonePlacement placement, bool linked)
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
            clone.AttachDocument(document);
            return clone;
        }
        var copy = ShapeEditPolicy.UnlockCopy(source.Clone());
        copy.Name = name;
        copy.IsSelected = false;
        copy.DocumentTransform = placement.Project(source, copy, source.GetWorldBounds(), document as Document);
        return copy;
    }

    internal void Apply(Action<IReadOnlyList<IShape>> select, bool draftAxis = false)
    {
        if (draftAxis && (!_fromSelection || _guide == null || _document.Guides.Any(g => g.Id == _guide.Id))) return;
        if (_guide != null && (_guide.Symmetry == null || !draftAxis && !_document.Guides.Contains(_guide))) return;
        // A linked placement references its axis by ID. Keep both in one undo step.
        var newAxis = draftAxis && _copies.Any(c => c.Copy is LinkedCloneShape) ? _guide : null;
        var previous = _guide?.Symmetry;
        var prior = _document.Guides.FirstOrDefault(g => g.IsActive);
        var destination = new CopyDestination(_document);
        var placements = _copies.Select(item =>
        {
            var transform = item.Copy is LinkedCloneShape ? DocumentAffine.Identity :
                item.Parent.IsEffectivelyLocked ? item.Copy.DocumentTransform :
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
                destination.Undo();
                if (newAxis != null) _document.Guides.Remove(newAxis);
                if (!_fromSelection && _guide != null)
                {
                    GuideAxes.Activate(_document.Guides, prior);
                    _guide.Symmetry = previous;
                }
                if (copies.Length != 0) select(originals);
                _document.NotifyModified();
            },
            () =>
            {
                if (newAxis != null) _document.Guides.Add(newAxis);
                foreach (var item in placements)
                {
                    if (item.Copy is LinkedCloneShape && item.Source is GroupShape group)
                        group.AttachCloneSourceGuard(() => LinkedCloneService.ClonesOf(_document, group).Count != 0);
                    item.Copy.DocumentTransform = item.Transform;
                    if (item.Parent.IsEffectivelyLocked) destination.Add(item.Copy);
                    else item.Parent.Insert(item.Parent.Index + 1, item.Copy);
                }
                if (!_fromSelection && _guide != null)
                {
                    GuideAxes.Activate(_document.Guides, _guide);
                    _guide.Symmetry = _settings;
                }
                if (copies.Length != 0) select(copies);
                _document.NotifyModified();
            }));
    }
}
