// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Zero-width division using the existing planar arrangement, canonical curves and winding rules.</summary>
public static class PathDivision
{
    public const string CommandId = "path.divide";
    public const string Label = "Couper par chemin";
    public static bool CanApply(IDocument document, IReadOnlyList<IShape> selection)
    {
        if (selection.Count < 2 || selection.Distinct().Count() != selection.Count || selection.Count(IsBlade) != 1 ||
            selection.Any(s => !IsBlade(s) && !IsTarget(s))) return false;
        try
        {
            foreach (var shape in selection) ContourGeometry.ValidateSource(document, shape);
            var blade = selection.Single(IsBlade);
            foreach (var master in selection.OfType<VectorMasterShape>().Where(m => m.IsComposed))
                if (Calculate(master, blade).Count == 0) return false;
        }
        catch (ContourToolException) { return false; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or BooleanGeometryException)
        { return false; }
        return true;
    }
    public static IReadOnlyList<IShape> Apply(IDocument document, IReadOnlyList<IShape> selection,
        Action<IReadOnlyList<IShape>> select)
    {
        if (!CanApply(document, selection)) return Array.Empty<IShape>();
        var beforeSelection = selection.ToArray();
        var blade = selection.Single(IsBlade);
        // Complete the batch before modifying any source, including when a later target fails.
        var replacements = selection.Where(s => !ReferenceEquals(s, blade))
            .Select(s => (Source: s, Location: DocumentHierarchyLocator.Find(document, s)!, Pieces: Calculate(s, blade)))
            .Where(r => r.Pieces.Count > 0).ToArray();
        var pieces = replacements.SelectMany(r => r.Pieces).ToArray();
        if (pieces.Length == 0) return pieces;
        document.History.Push(new UndoableAction(Label, () =>
        {
            foreach (var piece in pieces) DocumentHierarchyLocator.Find(document, piece)!.RemoveAtIndex();
            foreach (var replacement in replacements.OrderBy(r => r.Location.Index))
                replacement.Location.Insert(replacement.Location.Index, replacement.Source);
            select(beforeSelection); document.NotifyModified();
        }, () =>
        {
            foreach (var replacement in replacements.OrderByDescending(r => r.Location.Index))
            {
                replacement.Location.RemoveAtIndex();
                for (var i = 0; i < replacement.Pieces.Count; i++)
                    replacement.Location.Insert(replacement.Location.Index + i, replacement.Pieces[i]);
            }
            select(pieces); document.NotifyModified();
        }));
        return pieces;
    }
    public static bool IsBlade(IShape shape) => shape is ILineShape or ISpiralShape || shape is PathShape { IsClosed: false };
    public static bool IsTarget(IShape shape) => (shape is VectorMasterShape master ? master.Geometry.IsClosed : ShapeTopologyInspector.GetTopology(shape) == ShapeTopology.Closed) &&
        shape is not LinkedCloneShape && shape.VisualStyle.StainedGlass == null;

    /// <summary>Returns independent closed pieces, or an empty list when the blade creates no new region.
    /// Neither input is mutated; ambiguous geometry is rejected by the existing partition validator.</summary>
    public static IReadOnlyList<IShape> Calculate(IShape source, IShape blade) => CalculateCore(source, blade, false);

    // Closed cutters use the same local boundary partition and passive-hole
    // preservation as scissors; never split Boolean output into arbitrary cycles.
    internal static IReadOnlyList<IShape> CalculateClosed(IShape source, IShape cutter) => CalculateCore(source, cutter, true);

    private static IReadOnlyList<IShape> CalculateCore(IShape source, IShape blade, bool closedBlade)
    {
        if (!IsTarget(source) || !(closedBlade ? IsTarget(blade) : IsBlade(blade))) throw new InvalidOperationException("Sélection incompatible avec la coupe par chemin.");
        if (source is VectorMasterShape master)
        {
            // Feed detached paths to the existing engine in the master's native frame.
            // Keeping that frame on the results preserves affine curves and stroke geometry.
            var geometry = master.CopyGeometry();
            geometry.DocumentTransform = DocumentAffine.Identity;
            if (master.IsComposed && ContourGeometry.Contours(geometry).Any(c => c.DocumentTransform != DocumentAffine.Identity))
                throw new NotSupportedException("Les repères propres aux contours ne sont pas pris en charge pour cette coupe.");
            var localBlade = blade is ITypedPathShape typedBlade
                ? VectorMasterShape.CopyPath(typedBlade) : ShapeToPathConverter.Convert(blade, Math.PI / 8);
            var toMaster = AffineGeometry.EffectiveTransform(master).Inverse() * AffineGeometry.EffectiveTransform(blade);
            ReflectionGeometry.TransformPath(localBlade, toMaster.Apply);
            localBlade.DocumentTransform = DocumentAffine.Identity;
            var results = CalculateCore(geometry, localBlade, closedBlade);
            if (master.IsComposed) return ComposePieces(master, results);
            foreach (var result in results) result.DocumentTransform = master.DocumentTransform;
            return results;
        }
        // Arrangement edges must bound the filled area, not historical overlapping
        // contours. PathOps removes internal edges and orients real holes first.
        var native = (ITypedPathShape)ContourGeometry.PathCopy(ShapeAreaGeometry.NativePath(source));
        native.DocumentTransform = DocumentAffine.Identity;
        var path = blade is ITypedPathShape typed ? VectorMasterShape.CopyPath(typed) : ShapeToPathConverter.Convert(blade, Math.PI / 8);
        var toSource = AffineGeometry.EffectiveTransform(source).Inverse() * AffineGeometry.EffectiveTransform(blade);
        ReflectionGeometry.TransformPath(path, toSource.Apply);
        path.DocumentTransform = DocumentAffine.Identity;
        var points = path.Nodes.Select(n => n.Position).Concat(path.Segments.OfType<PathCubicBezierSegment>().SelectMany(c => new[] { c.Control1, c.Control2 })).ToArray();
        if (points.Length < 2 || points.All(p => p.DistanceTo(points[0]) <= 1e-8)) return Array.Empty<IShape>();
        if (path.Nodes.Any(n => n.CornerRadius > 0))
            throw new InvalidOperationException("La lame contient des raccords arrondis non pris en charge pour cette coupe.");
        if (closedBlade && PathCutTopology.SourceComponents(path) == null)
        {
            // Only visible cutter boundaries may partition material. Remove
            // redundant/overlapping cutter rings using the existing fill rules.
            if (BooleanGeometry.Calculate(path, path, BooleanOperation.Intersection,
                _ => throw new NotSupportedException()).Shape is not ITypedPathShape canonicalCutter)
                return Array.Empty<IShape>();
            path = canonicalCutter;
        }
        var components=PathCutTopology.SourceComponents(native);
        if(components is {Length:>1})
        {
            var local=new List<IShape>();var changed=false;
            foreach(var component in components)
            {
                var contacts=PathSplitCore.CollectIntersections(PathSplitCore.Prepare(new IShape[]{component,path}));
                // Never submit an untouched component to normalization, clipping
                // or face reconstruction. Copy its original canonical geometry.
                var hit=contacts.Intersections.Any(h=>h.A.SourceId!=h.B.SourceId) || closedBlade &&
                    BooleanGeometry.Calculate(component,path,BooleanOperation.Intersection,_=>throw new NotSupportedException()).Shape != null;
                var cut=hit?CalculateCore(component,path,closedBlade):Array.Empty<IShape>();
                if(cut.Count==0)local.Add(component);else{changed=true;local.AddRange(cut);}
            }
            if(!changed)return Array.Empty<IShape>();
            foreach(var piece in local)
            {
                ContourGeometry.CopyStyle(source,piece);piece.VisualStyle.Shadow=source.VisualStyle.Shadow;
                piece.DocumentTransform=source.DocumentTransform;piece.Name=source.Name+" — coupe";piece.IsFlattened=false;
            }
            return local;
        }
        // An already canonical source needs no float-based normalization. This
        // keeps untouched curves available verbatim for the face's native path.
        var silhouette=components!=null?native:BooleanGeometry.Calculate(native,native,BooleanOperation.Intersection,
            _=>throw new NotSupportedException()).Shape??throw new InvalidOperationException("Silhouette vide.");
        var boundaries = ContourGeometry.Contours(path)
            // A closed cutter contour entirely in existing void/outside material
            // is not an active separator, including inside a passive source hole.
            .Where(c => !closedBlade || BooleanGeometry.Calculate(silhouette, c,
                BooleanOperation.Intersection, _ => throw new NotSupportedException()).Shape != null)
            .Select(c => StainedGlassPath.FromPath(c)).ToArray();
        if (boundaries.Length == 0) return Array.Empty<IShape>();
        var original = StainedGlassGeometry.CalculateCutPartition(silhouette, Array.Empty<StainedGlassPath>());
        var divided = StainedGlassGeometry.CalculateCutPartition(silhouette, boundaries);
        // Existing disconnected islands must not cause an unrelated blade to replace a target.
        if (divided.Regions.Count <= original.Regions.Count) return Array.Empty<IShape>();
        var pieces = divided.Regions.Select(r => (IShape)r.ToPath()).ToArray();
        foreach (var piece in pieces)
        {
            ContourGeometry.CopyStyle(source, piece);
            // The partition uses canonical winding, including holes. Source EvenOdd
            // is an input rule and must not replace the result's normalized rule.
            if (piece is CompoundPathShape compound) compound.FillRule = PathFillRule.NonZero;
            piece.DocumentTransform = source.DocumentTransform;
            piece.VisualStyle.Shadow = source.VisualStyle.Shadow;
            piece.Name = source.Name + " — coupe";
            piece.IsFlattened = false;
        }
        return pieces;
    }

    internal static IReadOnlyList<IShape> ComposePieces(VectorMasterShape master, IReadOnlyList<IShape> pieces)
    {
        var results = new List<IShape>();
        foreach (var piece in pieces.Cast<ITypedPathShape>())
        {
            var regions = new List<ITypedPathShape>();
            foreach (var region in master.Appearance)
            {
                if (region.DocumentTransform != DocumentAffine.Identity ||
                    ContourGeometry.Contours(region).Any(c => c.DocumentTransform != DocumentAffine.Identity))
                    throw new NotSupportedException("Les repères propres aux régions ne sont pas pris en charge pour cette coupe.");
                if (region.Segments.Any(s => s is not PathLineSegment and not PathCubicBezierSegment))
                    throw new NotSupportedException("Cette région contient une courbe non prise en charge par le moteur de coupe.");
                // Reuse PathOps through the existing Boolean engine on detached native-frame paths.
                // Each source region stays independent, including overlapping paint layers.
                var fragment = BooleanGeometry.Calculate(region, piece, BooleanOperation.Intersection,
                    _ => throw new NotSupportedException()).Shape as ITypedPathShape;
                if (fragment == null) continue;
                // A whole paint region is already native geometry. An area query
                // establishes containment; never publish its float reconstruction.
                if (BooleanGeometry.Calculate(region, piece, BooleanOperation.Difference,
                    _ => throw new NotSupportedException()).Shape == null)
                    fragment = VectorMasterShape.CopyPath(region);
                if (region is CompoundPathShape && fragment is not CompoundPathShape)
                    fragment = new CompoundPathShape(new[] { fragment });
                ContourGeometry.CopyStyle(region, fragment);
                fragment.VisualStyle.Shadow = region.VisualStyle.Shadow;
                regions.Add(fragment);
            }
            if (regions.Count == 0)
                throw new InvalidOperationException("La pièce ne possède aucune région d’apparence conservable.");
            ContourGeometry.CopyStyle(master.Geometry, piece);
            piece.VisualStyle.Shadow = master.VisualStyle.Shadow;
            piece.Name = master.Name + " — coupe";
            var result = new VectorMasterShape(piece, regions)
            {
                DocumentTransform = master.DocumentTransform,
                IsFlattened = false,
                IsVisible = master.IsVisible,
                IsLocked = master.IsLocked,
                EditingLocks = master.EditingLocks
            };
            results.Add(result);
        }
        return results;
    }
}
