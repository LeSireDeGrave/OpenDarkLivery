// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public enum PdfExportScope { Document, Selection, Layer }

public sealed record PdfExportOptions
{
    public PdfExportScope Scope { get; init; }
    public Guid? LayerId { get; init; }
    public IReadOnlyCollection<IShape> Selection { get; init; } = Array.Empty<IShape>();

    internal Document Snapshot(IDocument source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(!Enum.IsDefined(Scope))throw new ArgumentOutOfRangeException(nameof(Scope));
        using var hierarchy=new DocumentHierarchyReadScope();
        using var geometry=new PathGeometryCache.ReadScope();
        var selected=new HashSet<IShape>(Selection,ReferenceEqualityComparer.Instance);
        if(Scope==PdfExportScope.Selection && (selected.Count==0 || selected.Any(s=>DocumentHierarchyLocator.Find(source,s)==null)))
            throw new ArgumentException("Sélection vide ou étrangère au document.");
        if(Scope==PdfExportScope.Layer && !source.Layers.Any(l=>l.Id==LayerId))throw new ArgumentException("Choisissez un calque.");
        var document=new Document();document.Clear();document.PageBounds=source.PageBounds;
        IShape? Copy(IShape shape,bool include)
        {
            if(!shape.IsVisible || shape.VisualStyle.Opacity==0)return null;
            include|=selected.Contains(shape);
            if (shape is DynamicArrayShape array)
            {
                if (!include) return null;
                return Copy(array.Materialize(), true);
            }
            if(shape is IGroupShape group)
            {
                var children=group.Children.Select(s=>Copy(s,include)).Where(s=>s!=null).Cast<IShape>().ToArray();
                if(children.Length==0)return null;
                var copy=new GroupShape(children,id:group.Id,name:group.Name) { DocumentTransform=group.DocumentTransform };
                copy.VisualStyle.Opacity=shape.VisualStyle.Opacity;copy.VisualStyle.Shadow=shape.VisualStyle.Shadow;
                copy.VisualStyle.StainedGlass=shape.VisualStyle.StainedGlass;
                copy.Name=shape.Name;return copy;
            }
            if(!include)return null;
            if(shape is LinkedCloneShape clone)
            {
                var copy=clone.Materialize().Clone();
                copy.DocumentTransform=AffineGeometry.ParentTransform(clone).Inverse()*copy.DocumentTransform;
                return copy;
            }
            var leaf=LinkedCloneShape.WithIdentity(shape.Clone(),shape.Id);leaf.Name=shape.Name;return leaf;
        }
        foreach(var layer in source.Layers.Where(l=>l.IsVisibleForExport && (Scope!=PdfExportScope.Layer || l.Id==LayerId)))
        {
            var copy=new Layer(layer.Name,layer.Color,layer.Id);
            foreach(var shape in layer.Shapes)if(Copy(shape,Scope!=PdfExportScope.Selection) is { } item)copy.AddShape(item);
            document.AddLayer(copy);
        }
        return document;
    }
}
