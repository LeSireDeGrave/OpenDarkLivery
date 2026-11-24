// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public sealed record ShapeConversionMutation(DocumentNodeLocation Location, IShape Source, IReadOnlyList<IShape> Replacements);
public sealed record ShapeConversionResult(IReadOnlyList<IShape> Shapes, bool Mutated,
    IReadOnlyList<ShapeConversionMutation>? Mutations = null);

/// <summary>Prépare toutes les géométries avant de muter les calques, afin d'éviter une conversion partielle.</summary>
public static class ShapeConversionService
{
    public static ShapeConversionResult ConvertSelection(
        IDocument document,
        IReadOnlyList<IShape> selection,
        Func<ITextShape, IReadOnlyList<IShape>> textConverter)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(textConverter);
        var prepared = new List<(DocumentNodeLocation Location, IShape Source, IReadOnlyList<IShape> Replacements)>();
        foreach (var source in selection.Distinct())
        {
            if (source is LinkedCloneShape || LinkedCloneService.HasClones(document, source))
                throw new InvalidOperationException("Rompre les liens de clonage avant de convertir cet objet.");
            if (source is ITypedPathShape) continue;
            var location = DocumentHierarchyLocator.Find(document, source)
                ?? throw new InvalidOperationException("La forme sélectionnée n'appartient pas au document.");
            if (!ShapeEditPolicy.CanEdit(document, source, ShapeEditingLocks.All) || location.IsEffectivelyLocked)
                throw new InvalidOperationException("La forme sélectionnée est verrouillée.");
            IReadOnlyList<IShape> replacements = source is ITextShape text
                ? textConverter(text)
                : ShapeToPathConverter.CanConvert(source)
                    ? new IShape[] { (IShape)ShapeToPathConverter.Convert(source) }
                    : throw new NotSupportedException($"{source.Type} ne peut pas être converti en chemin.");
            if (replacements.Count == 0 || replacements.Any(shape => shape is not ITypedPathShape))
                throw new InvalidOperationException("La conversion doit produire au moins un chemin éditable.");
            foreach (var replacement in replacements)
            {
                replacement.DocumentTransform = source.DocumentTransform;
                if (replacement is PathShape path) PathPropertyDimensions.Preserve(source, path);
            }
            prepared.Add((location, source, replacements));
        }
        if (prepared.Count == 0) return new(selection.ToArray(), false);
        // A source remains one owned node even when text conversion produces several contours.
        for (var i = 0; i < prepared.Count; i++)
            if (prepared[i].Location.ParentGroup is DynamicArrayShape && prepared[i].Replacements.Count > 1)
            {
                var item = prepared[i];
                prepared[i] = (item.Location,item.Source,new IShape[] { new GroupShape(item.Replacements,name:item.Source.Name) });
            }
        var arrays = prepared.SelectMany(item => item.Location.Ancestors).OfType<DynamicArrayShape>().Distinct().ToArray();
        foreach (var array in arrays)
        {
            IShape Project(IShape source)
            {
                var replacement = prepared.FirstOrDefault(item => ReferenceEquals(item.Source,source));
                if (replacement.Source != null) return replacement.Replacements.Count == 1 ? replacement.Replacements[0].Clone()
                    : new GroupShape(replacement.Replacements.Select(s => s.Clone()),name:source.Name);
                if (source is not IGroupShape group) return source.Clone();
                return new GroupShape(group.Children.Select(Project),name:group.Name) { DocumentTransform = group.DocumentTransform };
            }
            _ = new DynamicArrayShape(Project(array.Source),array.Parameters);
        }
        foreach (var containerGroup in prepared.GroupBy(item => (item.Location.Layer, item.Location.ParentGroup)))
            foreach (var item in containerGroup.OrderByDescending(item => item.Location.Index))
            {
                item.Location.RemoveAtIndex();
                for (var offset = item.Replacements.Count - 1; offset >= 0; offset--)
                    item.Location.Insert(item.Location.Index, item.Replacements[offset]);
            }
        var converted = selection.SelectMany(source => prepared.FirstOrDefault(item => ReferenceEquals(item.Source, source)) is { Source: not null } item
            ? item.Replacements : new[] { source }).ToArray();
        return new(converted, true, prepared.Select(item => new ShapeConversionMutation(item.Location, item.Source, item.Replacements)).ToArray());
    }
}
