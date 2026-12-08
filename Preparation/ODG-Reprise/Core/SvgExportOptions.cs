// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum SvgExportScope { Document, Selection, Layer }
public sealed record SvgExportOptions
{
    public SvgExportScope Scope { get; init; }
    public Guid? LayerId { get; init; }
    public IReadOnlyCollection<IShape> Selection { get; init; } = Array.Empty<IShape>();

    internal Document Snapshot(IDocument source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(Scope)) throw new ArgumentOutOfRangeException(nameof(Scope));
        using var hierarchy = new DocumentHierarchyReadScope();
        using var geometry = new PathGeometryCache.ReadScope();
        var selected = new HashSet<IShape>(Selection, ReferenceEqualityComparer.Instance);
        if (Scope == SvgExportScope.Selection && (selected.Count == 0 || selected.Any(s => DocumentHierarchyLocator.Find(source,s) == null)))
            throw new ArgumentException("Sélection vide ou étrangère au document.");
        if (Scope == SvgExportScope.Layer && !source.Layers.Any(l => l.Id == LayerId)) throw new ArgumentException("Calque absent.");
        var result = new Document(); result.Clear(); result.PageBounds = source.PageBounds;
        IShape? Copy(IShape shape, bool included)
        {
            included |= selected.Contains(shape);
            if (shape is DynamicArrayShape array) return included ? Copy(array.Materialize(), true) : null;
            if (shape is IGroupShape group)
            {
                var children = group.Children.Select(s => Copy(s,included)).Where(s => s != null).Cast<IShape>().ToArray();
                if (children.Length == 0) return null;
                return new GroupShape(children, id:group.Id, name:group.Name) { DocumentTransform=group.DocumentTransform, IsVisible=group.IsVisible, IsLocked=group.IsLocked };
            }
            if (!included) return null;
            if (shape is LinkedCloneShape clone)
            {
                var materialized=LinkedCloneShape.WithIdentity(clone.Materialize().Clone(),clone.Id);
                materialized.DocumentTransform=AffineGeometry.ParentTransform(clone).Inverse()*materialized.DocumentTransform;
                return materialized;
            }
            return LinkedCloneShape.WithIdentity(shape.Clone(),shape.Id);
        }
        foreach (var layer in source.Layers)
        {
            if (Scope == SvgExportScope.Layer && layer.Id != LayerId) continue;
            var copy = new Layer(layer.Name,layer.Color,layer.Id) { IsVisible=layer.IsVisibleForExport, IsLocked=layer.IsLocked, };
            foreach (var shape in layer.Shapes)
                if (Copy(shape,Scope != SvgExportScope.Selection) is { } item) copy.AddShape(item);
            if (copy.Shapes.Count > 0 || Scope != SvgExportScope.Selection) result.AddLayer(copy);
        }
        if (Scope != SvgExportScope.Document)
        {
            var bounds = result.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Select(s=>
            {
                var b=s.GetWorldBounds();
                var half=s is ITypedPathShape or ILineShape or ImageShape ? 0 : s.VisualStyle.Stroke.IsEnabled ? s.VisualStyle.Stroke.Width/2*AffineGeometry.EffectiveTransform(s).MaxScale : 0;
                return new ShapeBounds(b.MinX-half,b.MinY-half,b.MaxX+half,b.MaxY+half);
            }).ToArray();
            if (bounds.Length==0) throw new ArgumentException("Zone d'export vide.");
            var x=bounds.Min(b=>b.MinX);var y=bounds.Min(b=>b.MinY);
            result.PageBounds=new(x,y,Math.Max(x+.001,bounds.Max(b=>b.MaxX)),Math.Max(y+.001,bounds.Max(b=>b.MaxY)));
        }
        return result;
    }
}
