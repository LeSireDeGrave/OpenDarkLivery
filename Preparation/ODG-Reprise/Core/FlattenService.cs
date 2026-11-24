// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public static class FlattenService
{
    // Fixed document-space accuracy: the result never depends on viewport zoom.
    private const double ArcSweep = Math.PI / 128;

    public static bool CanFlatten(IDocument document, IReadOnlyList<IShape> selection)
    {
        using var read = DocumentHierarchyReadScope.IsActive ? null : new DocumentHierarchyReadScope();
        return selection.Count > 0 && selection.All(shape =>
            DocumentHierarchyLocator.Find(document, shape) is { IsEffectivelyLocked: false } &&
            CanProcess(document, shape)) && selection.Any(NeedsFlattening);
    }

    private static bool NeedsFlattening(IShape shape) => !shape.IsFlattened || shape.VisualStyle.StainedGlass != null ||
        shape is IGroupShape group && group.Children.Any(NeedsFlattening);

    private static bool CanProcess(IDocument document, IShape shape) =>
        ShapeEditPolicy.CanEdit(document, shape, ShapeEditingLocks.All) && UnsupportedReason(document, shape) == null &&
        (shape is not IGroupShape group || group.Children.All(child => CanProcess(document, child)));

    private static string? UnsupportedReason(IDocument document, IShape source)
    {
        if (source is LinkedCloneShape || LinkedCloneService.HasClones(document, source) &&
            source.VisualStyle.StainedGlass == null && source is not VectorMasterShape { IsComposed: true })
            return "Rompez les liens de clonage avant d'aplatir.";
        if (source is ITextShape)
            return "Texte non pris en charge par Aplatir V1 : l'équivalence avec le rendu du texte n'est pas garantie par le convertisseur actuel.";
        if (source is ILineShape)
            return "Ligne non prise en charge par Aplatir V1 : le rendu des extrémités, tirets et marqueurs n'est pas repris par les Path.";
        if (source.VisualStyle.StainedGlass != null && !source.VisualStyle.FillEnabled)
            return "Réactivez le remplissage Vitrail avant de l'aplatir.";
        return source is IGroupShape or ITypedPathShape or VectorMasterShape || ShapeToPathConverter.CanConvert(source)
            ? null : $"{source.Type} n'est pas pris en charge par Aplatir V1.";
    }

    public static ICommand Prepare(IDocument document, IReadOnlyList<IShape> selection,
        bool createCopy, Action<IReadOnlyList<IShape>>? select = null)
    {
        var roots = selection.Distinct().Where(shape => !selection.OfType<IGroupShape>()
            .Any(group => !ReferenceEquals(group, shape) && GroupHierarchy.Contains(group, shape))).ToArray();
        if (roots.Length == 0) throw new InvalidOperationException("Sélectionnez un objet à aplatir.");
        var changes = roots.Select(source =>
        {
            var location = DocumentHierarchyLocator.Find(document, source)
                ?? throw new InvalidOperationException("L'objet n'appartient pas au document.");
            if (location.IsEffectivelyLocked) throw new InvalidOperationException("Le calque ou le groupe est verrouillé.");
            var result = Convert(document, source, preserveIdentity: !createCopy);
            return new Change(location, source, result,
                createCopy ? Array.Empty<IShapeStateSnapshot>() : LinkedCloneService.ClonesOf(document,source).Select(ShapeStateCapture.Capture).ToArray());
        }).ToArray();
        // All conversions succeed before any document mutation is allowed.
        return new UndoableAction(createCopy ? "Créer une copie et aplatir" : "Aplatir",
            undo: () =>
            {
                using var resolution = new CloneSourceResolutionScope(changes.Select(c=>c.Source));
                foreach (var change in changes.OrderBy(item => item.Location.Index))
                {
                    DocumentHierarchyLocator.Find(document, change.Result)!.RemoveAtIndex();
                    if (!createCopy) change.Location.Insert(change.Location.Index, change.Source);
                }
                foreach (var state in changes.SelectMany(c=>c.ClonesBefore)) state.Restore();
                document.NotifyModified(); select?.Invoke(roots);
            },
            redo: () =>
            {
                using var resolution = new CloneSourceResolutionScope(changes.Select(c=>c.Source));
                foreach (var change in changes.OrderByDescending(item => item.Location.Index))
                {
                    var location = DocumentHierarchyLocator.Find(document, change.Source)!;
                    if (!createCopy) location.RemoveAtIndex();
                    location.Insert(location.Index + (createCopy ? 1 : 0), change.Result);
                }
                if (!createCopy)
                    foreach (var change in changes)
                        LinkedCloneService.RebaseSourceFrame(LinkedCloneService.ClonesOf(document,change.Result),change.Source,change.Result);
                document.NotifyModified(); select?.Invoke(changes.Select(item => item.Result).ToArray());
            });
    }

    private static IShape Convert(IDocument document, IShape source, bool createMaster = true, bool preserveIdentity = false)
    {
        if (source.IsLocked) throw new InvalidOperationException($"« {source.Name} » est verrouillé.");
        if (UnsupportedReason(document, source) is { } reason) throw new NotSupportedException(reason);
        if (source.VisualStyle.StainedGlass != null)
        {
            var standard = VectorMasterStainedGlass.Materialize(source).StandardGeometry(preserveIdentity ? source.Id : null);
            LightBurnGraphicMetadata.Copy(source,standard);
            return standard;
        }
        IShape result = source switch
        {
            IGroupShape group => new GroupShape(group.Children.Select(child => Convert(document, child, false)), name: source.Name),
            VectorMasterShape { IsComposed: true } composed => composed.StandardGeometry(preserveIdentity ? source.Id : Guid.NewGuid()),
            VectorMasterShape master => master.Clone(),
            ITypedPathShape path when createMaster => VectorMasterShape.FromPath(path),
            ITypedPathShape path => VectorMasterShape.CopyPath(path),
            _ when ShapeToPathConverter.CanConvert(source) => (IShape)ShapeToPathConverter.Convert(source, ArcSweep),
            _ => throw new NotSupportedException($"{source.Type} n'est pas pris en charge par Aplatir V1.")
        };
        result.Name = source.Name;
        result.IsVisible = source.IsVisible;
        result.IsLocked = source.IsLocked;
        result.EditingLocks = source.EditingLocks;
        result.DocumentTransform = source.DocumentTransform;
        if (source is GroupShape originalGroup && result is GroupShape flattenedGroup)
            flattenedGroup.AffinePivot = originalGroup.AffinePivot;
        if (source is not IGroupShape && result is not IGroupShape && source.RotationPivotMode == RotationPivotMode.Custom)
            result.SetRotationPivot(new Point(source.RotationPivotX, source.RotationPivotY));
        result.VisualStyle.Stroke = source.VisualStyle.Stroke.Clone();
        result.VisualStyle.FillEnabled = source.VisualStyle.FillEnabled;
        if (source is not VectorMasterShape { IsComposed:true }) result.VisualStyle.FillColor = source.VisualStyle.FillColor;
        result.VisualStyle.FillGradient = source.VisualStyle.FillGradient;
        result.VisualStyle.Opacity = source.VisualStyle.Opacity;
        result.VisualStyle.Shadow = source.VisualStyle.Shadow;
        result.IsFlattened = true;
        return result;
    }

    private sealed record Change(DocumentNodeLocation Location, IShape Source, IShape Result, IShapeStateSnapshot[] ClonesBefore);
}
