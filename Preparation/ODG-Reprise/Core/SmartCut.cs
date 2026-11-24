// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

internal enum SmartCutMode { Path, Shape, Segment }
internal sealed class SmartCutRefusal(string key) : InvalidOperationException(key)
{ internal string Key { get; } = key; }
internal sealed record SmartCutSource(IShape Original, IShape Copy, DocumentNodeLocation Location,
    DocumentAffine World, IShapeStateSnapshot Before);
internal sealed record SmartCutReplacement(SmartCutSource Source, IReadOnlyList<IShape> Pieces, bool Raster = false,
    IReadOnlyList<ITypedPathShape>? RasterRegions = null);
internal sealed record SmartCutPortion(SmartCutSource Source, IShape Piece, IShape WorldPiece, IReadOnlyList<IShape> Remainder);
internal sealed record SmartCutPlan(SmartCutSession Session, IReadOnlyList<SmartCutReplacement> Replacements)
{ internal IShape[] Pieces => Replacements.SelectMany(r => r.Pieces).ToArray(); }

/// <summary>Common cut transaction over the existing vector engines and shared raster masks.</summary>
internal sealed class SmartCutSession
{
    internal const string CommandId = "path.smartCut";
    private readonly IDocument _document;
    private readonly IShape[] _selection;
    private readonly IShape[] _restoreSelection;
    private readonly IShape? _temporaryBlade;
    internal IReadOnlyList<SmartCutSource> Sources { get; }
    internal SmartCutMode SuggestedMode => _selection.Length == 0 ? SmartCutMode.Segment : Sources.Count(s => PathDivision.IsBlade(s.Copy)) == 1 &&
        Sources.Any(s => PathDivision.IsTarget(s.Copy)) ? SmartCutMode.Path :
        Sources.Count == 2 && Sources.All(s => PathDivision.IsTarget(s.Copy)) ? SmartCutMode.Shape : SmartCutMode.Segment;

    internal static bool Supported(IShape shape) => shape is ImageShape or ITypedPathShape or VectorMasterShape || ShapeToPathConverter.CanConvert(shape);
    internal SmartCutSession(IDocument document, IReadOnlyList<IShape> selection,
        IShape? temporaryBlade = null, IReadOnlyList<IShape>? restoreSelection = null)
    {
        _document = document; _selection = selection.ToArray();
        _restoreSelection = (restoreSelection ?? selection).ToArray(); _temporaryBlade = temporaryBlade;
        if (temporaryBlade != null && (DocumentHierarchyLocator.Find(document, temporaryBlade) != null ||
            !Supported(temporaryBlade) || !PathDivision.IsBlade(ShapeAreaGeometry.NativePath(temporaryBlade))))
            throw new SmartCutRefusal("SmartCut.PathSelection");
        var roots = selection.Count == 0 ? document.Layers.SelectMany(l => l.Shapes) : selection;
        if (temporaryBlade != null) roots = roots.Append(temporaryBlade);
        var leaves = roots.SelectMany(GroupHierarchy.LogicalLeaves).Distinct().ToArray();
        if (selection.Count != 0 && leaves.Any(s => !Supported(s))) throw new SmartCutRefusal("SmartCut.Unsupported");
        var sources = new List<SmartCutSource>();
        foreach (var shape in leaves.Where(s => Supported(s) && (selection.Count != 0 || s is not ImageShape)))
        {
            DocumentNodeLocation location;
            try
            {
                if (ReferenceEquals(shape, temporaryBlade))
                {
                    // A private container supplies provenance only; never attached to the document.
                    var detached = new Layer("SmartCut"); detached.AddShape(shape);
                    location = new DocumentNodeLocation(detached, null, 0, Array.Empty<IGroupShape>());
                }
                else location = ContourGeometry.ValidateSource(document, shape);
            }
            catch (ContourToolException)
            {
                if (selection.Count != 0) throw new SmartCutRefusal("SmartCut.Protected");
                continue;
            }
            var world = AffineGeometry.EffectiveTransform(shape);
            // Use the established canonical projection; primitive cloning is not a geometry conversion.
            var copy = shape is ImageShape image ? RasterSmartCut.NativeRegion(image) : ContourGeometry.PathCopy(ShapeAreaGeometry.NativePath(shape));
            ContourGeometry.CopyStyle(shape, copy); copy.VisualStyle.Shadow = shape.VisualStyle.Shadow;
            copy.DocumentTransform = world;
            sources.Add(new(shape, copy, location, world, ShapeStateCapture.Capture(shape)));
        }
        if (sources.Count == 0) throw new SmartCutRefusal("SmartCut.Select");
        Sources = sources.AsReadOnly();
    }

    internal bool IsCurrent() => Sources.All(s =>
        ShapeStateCapture.Capture(s.Original).StateEquals(s.Before) &&
        AffineGeometry.EffectiveTransform(s.Original) == s.World &&
        (ReferenceEquals(s.Original, _temporaryBlade) && DocumentHierarchyLocator.Find(_document,s.Original) == null ||
         DocumentHierarchyLocator.Find(_document, s.Original) is { } at &&
         at.Layer == s.Location.Layer && at.ParentGroup == s.Location.ParentGroup && at.Index == s.Location.Index));

    internal SmartCutPlan Calculate(SmartCutMode mode, bool swapped = false)
    {
        if (mode == SmartCutMode.Segment) throw new SmartCutRefusal("SmartCut.Hover");
        if (_selection.Length == 0) throw new SmartCutRefusal("SmartCut.Select");
        if (Sources.Any(s => s.Original is ImageShape)) return RasterSmartCut.Calculate(this, Sources, mode);
        var replacements = new List<SmartCutReplacement>();
        if (mode == SmartCutMode.Path)
        {
            var blades = Sources.Where(s => PathDivision.IsBlade(s.Copy)).ToArray();
            if (blades.Length != 1 || Sources.Count < 2 || Sources.Any(s => s != blades[0] && !PathDivision.IsTarget(s.Copy)))
                throw new SmartCutRefusal("SmartCut.PathSelection");
            // Confirm the exact contacts before invoking the established partition engine.
            Contacts();
            foreach (var target in Sources.Where(s => s != blades[0]))
            {
                var pieces = SmartCutContourPreservation.Restore(target.Copy, blades[0].Copy,
                    PathDivision.Calculate(target.Copy, blades[0].Copy));
                foreach (var piece in pieces) piece.DocumentTransform = target.Original.DocumentTransform;
                if (pieces.Length != 0) replacements.Add(new(target, RestoreAppearance(target, pieces)));
            }
        }
        else
        {
            if (Sources.Count != 2 || Sources.Any(s => !PathDivision.IsTarget(s.Copy)))
                throw new SmartCutRefusal("SmartCut.ShapeSelection");
            var target = Sources[swapped ? 1 : 0]; var blade = Sources[swapped ? 0 : 1];
            Contacts();
            var inside = BooleanGeometry.Calculate(target.Copy, blade.Copy, BooleanOperation.Intersection, NoText).Shape;
            var outside = BooleanGeometry.Calculate(target.Copy, blade.Copy, BooleanOperation.Difference, NoText).Shape;
            // A tangency, disjoint blade or blade covering the entire source creates no partition.
            if (inside != null && outside != null)
            {
                // The Boolean values only establish that both sides contain material.
                // Partition the original source rings, preserving passive holes and
                // untouched components, instead of walking normalized Boolean cycles.
                var fragments = SmartCutContourPreservation.Restore(target.Copy, blade.Copy,
                    PathDivision.CalculateClosed(target.Copy, blade.Copy));
                if (fragments.Length == 0) throw new SmartCutRefusal("SmartCut.NoEffect");
                // Shape cut publishes two sides, never one object per island/face.
                var pieces = GroupShapeSides(fragments, blade.Copy);
                foreach (var piece in pieces)
                {
                    var rule = (piece as CompoundPathShape)?.FillRule;
                    ContourGeometry.CopyStyle(target.Original, piece); piece.VisualStyle.Shadow = target.Original.VisualStyle.Shadow;
                    if (piece is CompoundPathShape compound) compound.FillRule = rule!.Value;
                    piece.DocumentTransform = target.Original.DocumentTransform;
                }
                replacements.Add(new(target, RestoreAppearance(target, pieces)));
            }
        }
        if (replacements.Count == 0) throw new SmartCutRefusal("SmartCut.NoEffect");
        return new(this, replacements.AsReadOnly());
    }
    private static IReadOnlyList<IShape> NoText(ITextShape text) => throw new SmartCutRefusal("SmartCut.Unsupported");

    private static IReadOnlyList<IShape> RestoreAppearance(SmartCutSource source, IReadOnlyList<IShape> pieces)
    {
        if (source.Original is not VectorMasterShape { IsComposed: true } master) return pieces;
        // The partition kept native coordinates. Clip paint in that same frame;
        // ComposePieces restores the owner's document transform exactly once.
        foreach (var piece in pieces) piece.DocumentTransform = DocumentAffine.Identity;
        return PathDivision.ComposePieces(master, pieces);
    }

    private static IShape[] GroupShapeSides(IReadOnlyList<IShape> fragments, IShape cutter)
    {
        var inside = new List<IShape>(); var outside = new List<IShape>();
        SKPath WorldPath(IShape shape, Point origin)
        {
            var copy=(ITypedPathShape)ContourGeometry.PathCopy(ShapeAreaGeometry.NativePath(shape));
            ReflectionGeometry.TransformPath(copy,AffineGeometry.EffectiveTransform(shape).Apply);
            var path=BooleanGeometry.BuildPath(ContourGeometry.Contours(copy),origin);
            if(ShapeAreaGeometry.IsEvenOdd(shape))path.FillType=SKPathFillType.EvenOdd;
            return path;
        }
        double Area(SKPath path, Point origin, IShape styleSource) =>
            BooleanGeometry.ReadResult(path, origin, styleSource) is ITypedPathShape mask
                ? BooleanGeometry.FilledArea(mask) : 0;
        foreach (var fragment in fragments)
        {
            // The local partition already follows cutter boundaries. Complementary
            // area probes classify its side without publishing their float geometry;
            // majority avoids a numerical sliver along a shared boundary deciding it.
            // These are area queries, not Boolean commands: an empty/sliver
            // operand is legal. Keep the precision origin near this fragment so
            // a tiny partition face is not erased by the cutter's larger bounds.
            var bounds=fragment.GetWorldBounds();var origin=new Point(bounds.CenterX,bounds.CenterY);
            using var native=WorldPath(fragment,origin);using var blade=WorldPath(cutter,origin);
            using var inner=new SKPath();using var outer=new SKPath();
            if(!native.Op(blade,SKPathOp.Intersect,inner)||!native.Op(blade,SKPathOp.Difference,outer))
                throw new SmartCutRefusal("SmartCut.Ambiguous");
            var innerArea=Area(inner,origin,fragment);var outerArea=Area(outer,origin,fragment);
            (innerArea > outerArea ? inside : outside).Add(fragment);
        }
        if (inside.Count == 0 || outside.Count == 0) throw new SmartCutRefusal("SmartCut.NoEffect");
        IShape Combine(IReadOnlyList<IShape> parts)
        {
            if (parts.Count == 1) return parts[0];
            // Copy native contours verbatim. No union, normalization, cycle walk
            // or automatic Separate: holes and independent islands stay together.
            return new CompoundPathShape(parts.Cast<ITypedPathShape>().SelectMany(ContourGeometry.Contours))
            {
                FillRule = parts.OfType<CompoundPathShape>().Any(p => p.FillRule == PathFillRule.EvenOdd)
                    ? PathFillRule.EvenOdd : PathFillRule.NonZero
            };
        }
        return new[] { Combine(inside), Combine(outside) };
    }

    private (PathSplitInput Input, PathIntersectionSet Hits, IReadOnlyList<PathSplitSource> Owners) Contacts()
    {
        var segments = new List<PathSplitSegment>(); var owners = new List<PathSplitSource>();
        foreach (var source in Sources)
        {
            var native = ShapeAreaGeometry.NativePath(source.Original);
            if (native.Nodes.Any(n => n.CornerRadius > 0)) throw new SmartCutRefusal("SmartCut.Canonical");
            var copy = (IShape)ContourGeometry.PathCopy(native); copy.DocumentTransform = source.World;
            var prepared = PathSplitCore.Prepare(new[] { copy });
            foreach (var segment in prepared.Segments)
                segments.Add(new(source.Original.Id, segment.ContourId,
                    native.Segments.Single(s => s.Id == segment.SegmentId), segment.StartNodeId, segment.EndNodeId,
                    segment.Curve, segment.FillRule, segment.SourceClosed, source.Original.VisualStyle, source.World));
            owners.Add(new(source.Original, source.Original.Clone(), source.Location, source.World,
                source.Original.DocumentTransform, ContourGeometry.Contours((ITypedPathShape)copy)
                    .Select(c => new PathSplitContour(c.Id, c.Segments.Select(s => s.Id).ToArray(), c.IsClosed)).ToArray()));
        }
        var input = new PathSplitInput(segments, new PathSplitBudgets());
        var hits = PathSplitCore.CollectIntersections(input);
        if (hits.Intersections.Any(h => h.Kind == PathIntersectionKind.Overlap) || hits.Diagnostics.Any(d => d.Code == "IntersectionAmbiguous"))
            throw new SmartCutRefusal("SmartCut.Ambiguous");
        return (input, hits, owners);
    }

    private static bool Useful(PathIntersection h) => h.Kind == PathIntersectionKind.Crossing ||
        h.Kind == PathIntersectionKind.Endpoint && !(h.A.SourceId == h.B.SourceId && h.A.ContourId == h.B.ContourId &&
            (h.TA == 1 && h.TB == 0 && h.A.EndNodeId == h.B.StartNodeId || h.TB == 1 && h.TA == 0 && h.B.EndNodeId == h.A.StartNodeId));
    internal IReadOnlyList<Point> IntersectionPoints() => (Sources.Any(s => s.Original is ImageShape)
        ? PathSplitCore.CollectIntersections(PathSplitCore.Prepare(Sources.Select(s => s.Copy).ToArray()))
        : Contacts().Hits).Intersections.Where(Useful).Select(h => h.Point).Distinct().ToArray();

    internal IReadOnlyList<SmartCutPortion> Portions()
    {
        if (Sources.Any(s => s.Original is ImageShape)) throw new SmartCutRefusal("SmartCut.Unsupported");
        var (input, all, owners) = Contacts();
        var useful = all.Intersections.Where(Useful).ToArray();
        var split = PathSplitCore.SplitAtIntersections(input, new PathIntersectionSet(input, useful, Array.Empty<PathSplitDiagnostic>(), all.CandidateCount));
        if (split.Diagnostics.Any(d => d.Code == "Degenerate")) throw new SmartCutRefusal("SmartCut.Ambiguous");
        var result = new List<SmartCutPortion>();
        foreach (var owner in owners)
        {
            var groups = new List<IReadOnlyList<IShape>>(); var choices = new List<IShape>();
            foreach (var contour in owner.Contours)
            {
                var one = owner with { Contours = new[] { contour } };
                var paths = PathSplitEditing.OpenPieces(one, split, useful, CancellationToken.None);
                if (paths.Count == 0 || contour.Closed && paths.Count == 1)
                {
                    var bySegment = split.Fragments.Where(f => f.Source.SourceId == owner.Original.Id && f.Source.ContourId == contour.Id)
                        .GroupBy(f => f.Source.SegmentId).ToDictionary(g => g.Key, g => g.OrderBy(f => f.StartParameter));
                    var fragments = contour.Segments.SelectMany(id => bySegment[id]).ToArray();
                    paths = new[] { PathSplitEditing.Materialize(one, fragments, contour.Closed) };
                }
                else choices.AddRange(paths);
                groups.Add(paths);
            }
            foreach (var choice in choices)
            {
                var rest = groups.SelectMany(g => g).Where(p => !ReferenceEquals(p, choice)).ToArray();
                if (rest.Length == 0) continue; // A whole source can never be the removal target.
                var world = (IShape)ContourGeometry.PathCopy((ITypedPathShape)choice);
                world.DocumentTransform = owner.NativeToWorld; world.VisualStyle.FillEnabled = false;
                result.Add(new(Sources.Single(s => ReferenceEquals(s.Original, owner.Original)), choice, world, rest));
            }
        }
        return result.AsReadOnly();
    }

    internal SmartCutPlan Remove(SmartCutPortion portion)
    {
        var paths = portion.Remainder.Cast<ITypedPathShape>().ToArray();
        IShape result = paths.Length == 1 ? (IShape)paths[0] : new CompoundPathShape(paths) { FillRule =
            portion.Source.Original is CompoundPathShape compound ? compound.FillRule : PathFillRule.NonZero };
        var stroke = paths.Length == 1 ? paths[0].Stroke.Clone() : null;
        ContourGeometry.CopyStyle(portion.Source.Original, result); result.VisualStyle.Shadow = portion.Source.Original.VisualStyle.Shadow;
        if (stroke != null) result.VisualStyle.Stroke = stroke;
        result.VisualStyle.FillEnabled = false; // An open contour must not be implicitly closed by its fill.
        result.DocumentTransform = portion.Source.Original.DocumentTransform;
        return new(this, new[] { new SmartCutReplacement(portion.Source, new[] { result }) });
    }

    internal IReadOnlyList<IShape> Apply(SmartCutPlan plan, Action<IReadOnlyList<IShape>> select, SmartCutMode mode)
    {
        if (!ReferenceEquals(plan.Session, this) || !IsCurrent()) throw new SmartCutRefusal("SmartCut.Stale");
        if (_temporaryBlade != null && plan.Replacements.Any(r => ReferenceEquals(r.Source.Original, _temporaryBlade)))
            throw new SmartCutRefusal("SmartCut.Stale");
        foreach (var source in Sources.Where(s => !ReferenceEquals(s.Original, _temporaryBlade)))
            ContourGeometry.ValidateSource(_document, source.Original);
        // Materialize all raster objects only at validation, before the atomic history operation.
        var replacements = plan.Replacements.Select(RasterSmartCut.Materialize).ToArray();
        var pieces = replacements.SelectMany(r => r.Pieces).ToArray();
        _document.History.Push(new CutHistory(mode, new UndoableAction("SmartCut." + mode, () =>
        {
            foreach (var piece in pieces) DocumentHierarchyLocator.Find(_document, piece)!.RemoveAtIndex();
            foreach (var replacement in replacements.OrderBy(r => r.Source.Location.Index))
                replacement.Source.Location.Insert(replacement.Source.Location.Index, replacement.Source.Original);
            select(_restoreSelection); _document.NotifyModified();
        }, () =>
        {
            foreach (var replacement in replacements.OrderByDescending(r => r.Source.Location.Index))
            {
                replacement.Source.Location.RemoveAtIndex();
                for (var i = 0; i < replacement.Pieces.Count; i++)
                    replacement.Source.Location.Insert(replacement.Source.Location.Index + i, replacement.Pieces[i]);
            }
            select(pieces); _document.NotifyModified();
        })));
        return pieces;
    }
    private sealed class CutHistory(SmartCutMode mode, UndoableAction action) : ICommand
    {
        public string Name => action.Name;
        public string HistoryLabelKey => "SmartCut." + mode;
        public void Execute() => action.Execute();
        public void Undo() => action.Undo();
    }
}
