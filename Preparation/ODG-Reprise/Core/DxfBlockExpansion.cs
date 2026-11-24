// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using OpenDarkLivery.Candidate.Core.Persistence;
using CadLayer = ACadSharp.Tables.Layer;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record DxfExpandedEntity(Entity Entity, DocumentAffine Transform, CadLayer Layer,
    Color Color, bool Visible, LineWeightType LineWeight);

/// <summary>Read-only INSERT traversal. Coordinates and block bases are converted to the ODG frame once.</summary>
internal sealed class DxfBlockExpansion(double millimetersPerUnit, Action<string> warn)
{
    internal const int MaxDepth = 32;
    private int _visited;
    private readonly HashSet<BlockRecord> _ancestors = new(ReferenceEqualityComparer.Instance);

    internal IEnumerable<DxfExpandedEntity> Expand(IEnumerable<Entity> entities) => Visit(entities, DocumentAffine.Identity, null, null, true, LineWeightType.Default, 0);

    private IEnumerable<DxfExpandedEntity> Visit(IEnumerable<Entity> entities, DocumentAffine parent, CadLayer? inheritedLayer,
        Color? inheritedColor, bool visible, LineWeightType inheritedWeight, int depth)
    {
        foreach (var entity in entities)
        {
            if (++_visited > ProjectPersistenceLimits.MaxTotalShapes) throw new DxfImportException("Expansion DXF : quota d'entités dépassé.", kind: ImportDiagnosticKind.Limit);
            var layer = entity.Layer.Name == "0" && inheritedLayer != null ? inheritedLayer : entity.Layer;
            var color = entity.Color.IsByLayer ? layer.Color : entity.Color.IsByBlock && inheritedColor.HasValue ? inheritedColor.Value : entity.Color;
            var weight = (int)entity.LineWeight == -1 ? layer.LineWeight : (int)entity.LineWeight == -2 ? inheritedWeight : entity.LineWeight;
            var leafVisible = visible && !entity.IsInvisible;
            if (entity is not Insert insert)
            {
                yield return new(entity, parent, layer, color, leafVisible, weight);
                continue;
            }
            if (insert.Block == null) throw new DxfImportException("INSERT sans définition BLOCK.");
            if (((int)insert.Block.BlockEntity.Flags & 12) != 0)
            { warn("XREF ignorée explicitement : " + insert.Block.Name); continue; }
            if (depth >= MaxDepth) throw new DxfImportException("Expansion DXF : profondeur de blocs excessive.", kind: ImportDiagnosticKind.Limit);
            if (!_ancestors.Add(insert.Block)) throw new DxfImportException("Expansion DXF : cycle de blocs détecté (" + insert.Block.Name + ").", kind: ImportDiagnosticKind.Limit);
            try
            {
                if (!double.IsFinite(insert.InsertPoint.X + insert.InsertPoint.Y + insert.InsertPoint.Z + insert.Normal.X + insert.Normal.Y + insert.Normal.Z + insert.Rotation + insert.XScale + insert.YScale + insert.ZScale) ||
                    Math.Abs(insert.InsertPoint.Z) > 1e-8 || Math.Abs(insert.Normal.X) > 1e-8 || Math.Abs(insert.Normal.Y) > 1e-8 || Math.Abs(insert.Normal.Z - 1) > 1e-8)
                    throw new DxfImportException("INSERT hors du plan XY ou transformation invalide.", kind: double.IsFinite(insert.InsertPoint.X + insert.InsertPoint.Y + insert.InsertPoint.Z + insert.Normal.X + insert.Normal.Y + insert.Normal.Z + insert.Rotation + insert.XScale + insert.YScale + insert.ZScale) ? ImportDiagnosticKind.Unsupported : ImportDiagnosticKind.Invalid);
                if (insert.IsMultiple) throw new DxfImportException("INSERT en réseau non pris en charge ; aucune copie perdue silencieusement.", kind: ImportDiagnosticKind.Unsupported);
                var b = insert.Block.BlockEntity.BasePoint;
                if (!double.IsFinite(b.X + b.Y + b.Z) || Math.Abs(b.Z) > 1e-8) throw new DxfImportException("Origine BLOCK non représentable en 2D.", kind: double.IsFinite(b.X + b.Y + b.Z) ? ImportDiagnosticKind.Unsupported : ImportDiagnosticKind.Invalid);
                var matrix = parent * DocumentAffine.Translation(insert.InsertPoint.X * millimetersPerUnit, -insert.InsertPoint.Y * millimetersPerUnit) *
                    DocumentAffine.Rotation(-insert.Rotation * 180 / Math.PI) * DocumentAffine.Scale(insert.XScale, insert.YScale) *
                    DocumentAffine.Translation(-b.X * millimetersPerUnit, b.Y * millimetersPerUnit);
                matrix.Validate();
                if (insert.HasAttributes) warn("Attributs INSERT non importés : " + insert.Block.Name);
                foreach (var leaf in Visit(insert.Block.Entities, matrix, layer, color, leafVisible && layer.IsOn && ((int)layer.Flags & 1) == 0, weight, depth + 1)) yield return leaf;
            }
            finally { _ancestors.Remove(insert.Block); }
        }
    }
}
