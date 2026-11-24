// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using SkiaSharp;
using F = OpenDark.VectorCore.Fitting;
using R = OpenDark.VectorCore.Raster.Contracts;
using S = OpenDark.VectorCore.Segmentation;
using T = OpenDark.VectorCore.Topology;
using G = OpenDark.VectorCore.Geometry;

namespace OpenDarkLivery.Candidate.Services;

// Experimental, caller-stable input only. No command, document, history, shape materialization or GUID.
internal sealed record VectorCoreAdapterOptions
{
    internal R.RasterLimits Admission { get; init; } = new(maxPixels: 1_000_000, maxEstimatedBytes: 128L << 20);
    internal S.SegmentationOptions Segmentation { get; init; } = new(maxEstimatedBytes: 64L << 20);
    internal T.ExtractionOptions Topology { get; init; } = new(maxEstimatedBytes: 64L << 20);
    internal F.FittingOptions? ConservativeFitting { get; init; } = new(maxEstimatedBytes: 64L << 20);
    internal F.AdvancedFittingOptions? AdvancedFitting { get; init; }
    internal F.CornerPreservingFittingOptions? CornerFitting { get; init; }
    internal bool ExperimentalCoherentMonochrome { get; init; }
    internal bool ExperimentalCompact { get; init; }
    internal bool CompactOpaqueComplement { get; init; } = true;
    internal long MaximumProjectionBytes { get; init; } = 16L << 20;

    internal void Validate()
    {
        if (Admission is null || Segmentation is null || Topology is null ||
            (ConservativeFitting is null?0:1)+(AdvancedFitting is null?0:1)+(CornerFitting is null?0:1)!=1 || MaximumProjectionBytes < 1)
            throw new ArgumentException("Specify admission, segmentation, topology and exactly one fitting mode.");
        if (ExperimentalCoherentMonochrome && (!BwCoreExperimental.Enabled || AdvancedFitting is null || CornerFitting is not null))
            throw new ArgumentException("Coherent monochrome requires the isolated experimental Advanced profile.");
        if(ExperimentalCompact&&(!AdvancedCompactVectorization.Available||AdvancedFitting is null||CornerFitting is not null||ExperimentalCoherentMonochrome))
            throw new ArgumentException("Compact requires the explicitly available experimental Advanced profile.");
    }
}

internal sealed record VectorCorePhase(string Name, double Milliseconds, long ManagedBytes);
internal sealed record VectorCoreResourceLimit(string Stage,string Name,long Observed,long Maximum);
internal sealed record VectorCoreContourOrigin(int RegionId, int ContourId, G.ContourRole Role,
    int? ParentContourId, int NestingDepth, int[] PrimitiveIds, bool[] Forward);

// The receipt below belongs ONLY to CoreFitting in its raster grid, never to mutable Geometry.
internal sealed record VectorCoreDetachedResult(
    VectorizationGeometry Geometry, S.SegmentedRaster Segmentation, T.BoundaryGraph Topology,
    F.FittedGraph CoreFitting, R.PixelProvenance InputProvenance, R.Sha256Digest NormalizedPixelsId,
    R.Sha256Digest CompactPixelsSha256, VectorCoreContourOrigin[] Contours,
    DocumentAffine PixelToParentMm, DocumentAffine PixelToWorldMm,
    double IdealAffineFittingBoundParentMm, double IdealAffineFittingBoundWorldMm, bool MaterializedAppearance)
{
    internal PathFillRule FillRule => PathFillRule.EvenOdd;
    internal bool ProjectedGeometryIsCertified => false;
    // In-process B evidence remains bound to this immutable profile and Core
    // graph only. Editable ODG geometry never inherits a reusable certificate.
    internal F.CornerPreservingFittingOptions? CornerProfile { get; init; }
    internal F.CornerPreservationEvidence? CornerEvidence { get; init; }
}

internal sealed record VectorCoreAdapterResult(VectorCoreDetachedResult? Output, string Stage,
    string[] Diagnostics, VectorCorePhase[] Phases)
{
    internal bool IsSuccess => Output is not null || ExperimentalResult is not null;
    // Never manufacture a FittedGraph, certificate or receipt for this output.
    internal VectorizationResult? ExperimentalResult { get; init; }
    internal int SegmentedRegionCount { get; init; }
    internal int TopologyEdgeCount { get; init; }
    internal long ObservedTopologyBytes { get; init; }
    internal VectorCoreResourceLimit[] Limits { get; init; } = [];
}

internal static class VectorCoreVectorizationAdapter
{
    private sealed class ProjectionRefusal(string message) : Exception(message);
    private readonly record struct Primitive(Point Start, Point End, Point C1, Point C2, bool Cubic);

    // The input ImagePixels has ALREADY been decoded/oriented by ODG. Its DPI is not reinterpreted here.
    internal static VectorCoreAdapterResult Calculate(ImageShape image, VectorCoreAdapterOptions options,
        CancellationToken token = default, DocumentAffine? capturedPlacement = null, DocumentAffine? capturedWorldPlacement = null,
        Captured? preparedCapture = null)
    {
        ArgumentNullException.ThrowIfNull(image); ArgumentNullException.ThrowIfNull(options);
        options.Validate(); token.ThrowIfCancellationRequested();
        VectorCoreExecutionObservation.Parameters(options);
        var phases = new List<VectorCorePhase>(); var diagnostics = new List<string>();
        int regionCount=0,edgeCount=0;long topologyBytes=0;
        var limits=new List<VectorCoreResourceLimit>();
        void ResourceLimit(string stage,string message,long observed,(string Name,long Maximum)[] caps)
        {
            foreach(var cap in caps)if(message.Contains(cap.Name,StringComparison.Ordinal))
            {limits.Add(new(stage,cap.Name,observed,cap.Maximum));break;}
        }
        U Timed<U>(string name, Func<U> call)
        {
            VectorCoreExecutionObservation.Phase(name,true);
            var clock = Stopwatch.StartNew(); var bytes = GC.GetAllocatedBytesForCurrentThread();
            try { return call(); }
            finally { phases.Add(new(name, clock.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - bytes)); VectorCoreExecutionObservation.Phase(name,false); }
        }
        VectorCoreAdapterResult Refuse(string stage, string message)
        { diagnostics.Add(stage + ": " + message); return new(null, stage, diagnostics.ToArray(), phases.ToArray())
            {SegmentedRegionCount=regionCount,TopologyEdgeCount=edgeCount,ObservedTopologyBytes=topologyBytes,Limits=limits.ToArray()}; }

        var pixels = image.Pixels; int width = pixels.Width, height = pixels.Height;
        var placement = capturedPlacement ?? image.DocumentTransform * image.PixelPlacement;
        var worldPlacement = capturedWorldPlacement ?? AffineGeometry.EffectiveTransform(image) * image.PixelPlacement;
        placement.Validate(); worldPlacement.Validate();
        var local = placement * DocumentAffine.Scale(1.0 / width, 1.0 / height);
        var world = worldPlacement * DocumentAffine.Scale(1.0 / width, 1.0 / height);
        long count = (long)width * height, size = checked(count * 4);
        var admission = options.Admission;
        if (width > admission.MaxWidth || height > admission.MaxHeight || count > admission.MaxPixels ||
            size > admission.MaxOwnedBytes || size > admission.MaxInputBytes ||
            checked(size * 2 + 65536) > admission.MaxEstimatedBytes)
            return Refuse("admission", "Normalized raster resource limit exceeded before allocation.");
        // Conservative aggregate of configured stage ceilings plus owned copies/projection.
        // An admission estimate, not a measured native/RSS quota.
        long peak = checked(16 * count + options.Segmentation.MaxEstimatedBytes + options.Topology.MaxEstimatedBytes +
            (options.CornerFitting?.Advanced.MaxEstimatedBytes ?? options.AdvancedFitting?.MaxEstimatedBytes ?? options.ConservativeFitting!.MaxEstimatedBytes) +
            options.MaximumProjectionBytes + RasterMemoryBudget.WorkspaceBytes);
        using var reservation = RasterMemoryBudget.Reserve(peak, width, height);
        var appearance = image.Adjustments != ImageAdjustments.Neutral || image.Clip is not null || image.VisualStyle.Opacity != 1;
        var capture = Timed("ODG appearance/normalization", () => preparedCapture ?? Capture(image, appearance, token));
        var created = Timed("Core owned raster", () => R.NormalizedRaster.CreateCopy(
            capture.Pixels, width, height, checked(width * 4), capture.Provenance, admission, token));
        token.ThrowIfCancellationRequested();
        diagnostics.AddRange(created.Diagnostics.Select(d => "raster/" + d.Code + ": " + d.Message));
        if (!created.IsSuccess) return Refuse("raster", created.Status.ToString());
        using var raster = created.Image!;
        var segmented = Timed("Core segmentation", () => S.ColorSegmenter.Segment(raster, options.Segmentation, token));
        diagnostics.AddRange(segmented.Diagnostics.Select(d => "segmentation/" + d.Code + ": " + d.Message));
        if (!segmented.IsSuccess)
        {
            foreach(var d in segmented.Diagnostics.Where(d=>d.Code==S.SegmentationNotice.LimitExceeded))
                ResourceLimit("segmentation",d.Message,d.Count,[("MaxPixels",options.Segmentation.MaxPixels),("MaxSourceColors",options.Segmentation.MaxSourceColors),
                    ("MaxWorkingColors",options.Segmentation.MaxWorkingColors),("MaxRegions",options.Segmentation.MaxRegions),
                    ("MaxEstimatedBytes",options.Segmentation.MaxEstimatedBytes),("MaxDistanceEvaluations",options.Segmentation.MaxDistanceEvaluations)]);
            return Refuse("segmentation", segmented.Error.ToString()!);
        }
        regionCount=segmented.Output!.Regions.Length;
        VectorCoreExecutionObservation.Segmentation(segmented.Output!.Regions.Length,segmented.Output.Classes.Length,segmented.Output.EstimatedPeakBytes);
        var topology = Timed("Core topology", () => T.BoundaryExtractor.Extract(segmented.Output!, options.Topology, token));
        diagnostics.AddRange(topology.Diagnostics.Select(d => "topology/" + d.Code + ": " + d.Message));
        if (!topology.IsSuccess)
        {
            topologyBytes=topology.Diagnostics.Where(d=>d.Message.Contains("MaxEstimatedBytes",StringComparison.Ordinal)).Select(d=>d.Count).DefaultIfEmpty(0).Max();
            foreach(var d in topology.Diagnostics.Where(d=>d.Code==T.TopologyDiagnosticCode.LimitExceeded))
                ResourceLimit("topology",d.Message,d.Count,[("MaxPixels",options.Topology.MaxPixels),("MaxEdges",options.Topology.MaxEdges),
                    ("MaxVertices",options.Topology.MaxVertices),("MaxCycles",options.Topology.MaxCycles),("MaxEstimatedBytes",options.Topology.MaxEstimatedBytes)]);
            return Refuse("topology", topology.Error.ToString()!);
        }
        edgeCount=topology.Output!.Edges.Length;topologyBytes=topology.Output.EstimatedPeakBytes;
        VectorCoreExecutionObservation.Topology(topology.Output!.Edges.Length,topology.Output.Vertices.Length,topology.Output.Contours.Length,topology.Output.EstimatedPeakBytes);
        if(options.ExperimentalCompact)
        {
            var experimental=Timed("Core experimental compact fitting",()=>AdvancedCompactVectorization.FromGraph(
                topology.Output!,options.AdvancedFitting!,options.CompactOpaqueComplement,placement,token));
            return new(null,"complete-experimental",diagnostics.ToArray(),phases.ToArray())
            {ExperimentalResult=experimental,SegmentedRegionCount=regionCount,TopologyEdgeCount=edgeCount,ObservedTopologyBytes=topologyBytes};
        }
        F.CornerPreservationEvidence? cornerEvidence=null;
        var fitted = Timed("Core fitting including certification", () =>
        {
            if(options.CornerFitting is{} profile)
            {
                var corner=F.BoundaryFitter.FitCornerPreserving(topology.Output!,profile,token);
                cornerEvidence=corner.CornerEvidence;
                return new F.FittingResult(corner.IsSuccess?corner.Output:null,corner.Diagnostics);
            }
            if(options.ExperimentalCoherentMonochrome)
                return BwCoreExperimental.Fit(topology.Output!,options.AdvancedFitting!,token);
            return options.AdvancedFitting is { } advanced
                ? F.BoundaryFitter.FitAdvanced(topology.Output!, advanced, token)
                : F.BoundaryFitter.Fit(topology.Output!, options.ConservativeFitting!, token);
        });
        diagnostics.AddRange(fitted.Diagnostics.Select(d => "fitting/" + d.Code + ": " + d.Message));
        if (!fitted.IsSuccess)
        {
            var advanced=options.CornerFitting?.Advanced??options.AdvancedFitting;
            if(advanced!=null&&fitted.Diagnostics.Any(d=>d.Code==F.FittingCode.LimitExceeded))
            {
                long fittingAdmissionBytes=(16L<<20)+4096L*edgeCount+256L*topology.Output!.Vertices.Length;
                if(edgeCount>advanced.MaxEdges)limits.Add(new("fitting","MaxEdges",edgeCount,advanced.MaxEdges));
                if(fittingAdmissionBytes>advanced.MaxEstimatedBytes)limits.Add(new("fitting","MaxEstimatedBytes",fittingAdmissionBytes,advanced.MaxEstimatedBytes));
            }
            return Refuse("fitting", "Core fitting refused; no fallback.");
        }
        var graph = fitted.Output!;
        bool receipt = Timed("Core receipt check", () => options.CornerFitting is{} profile
            ? cornerEvidence?.IsValidFor(graph,profile)==true && graph.Evidence.AdvancedOptions is{} effective && graph.Evidence.IsValidFor(graph,effective)
            : options.AdvancedFitting is { } advanced
                ? graph.Evidence.IsValidFor(graph, advanced) : graph.Evidence.IsValidFor(graph, options.ConservativeFitting!));
        if (!receipt || !ReferenceEquals(graph.Source, topology.Output) ||
            !graph.Certificate.TopologyVerified || !graph.Certificate.ClosureVerified || !graph.Certificate.SharedGeometryVerified)
            return Refuse("receipt", "Source, options, geometry or certification mismatch.");
        try
        {
            var projected = Timed("ODG detached projection", () => Project(graph, segmented.Output!, placement, options.MaximumProjectionBytes, token));
            double parentBound = Bound(graph.Certificate.GuaranteedHausdorffBoundGrid, local);
            double worldBound = Bound(graph.Certificate.GuaranteedHausdorffBoundGrid, world);
            token.ThrowIfCancellationRequested();
            return new(new(projected.Geometry, segmented.Output!, topology.Output!, graph, capture.Provenance,
                raster.PixelsId, raster.LegacyPixelSha256, projected.Origins, local, world, parentBound, worldBound, appearance)
                {CornerProfile=options.CornerFitting,CornerEvidence=cornerEvidence},
                "complete", diagnostics.ToArray(), phases.ToArray())
                {SegmentedRegionCount=regionCount,TopologyEdgeCount=edgeCount,ObservedTopologyBytes=topologyBytes};
        }
        catch (ProjectionRefusal e) { return Refuse("projection", e.Message); }
    }

    internal sealed record Captured(byte[] Pixels, R.PixelProvenance Provenance);
    internal static Captured Capture(ImageShape image, bool appearance, CancellationToken token)
    {
        var pixels = image.Pixels;
        using var bitmap = appearance ? ImageAdjustmentRendering.MaterializeEffective(image) : null;
        if (bitmap is not null && (bitmap.ColorType != SKColorType.Rgba8888 || bitmap.AlphaType != SKAlphaType.Premul))
            throw new InvalidOperationException("Unexpected ODG appearance pixel format.");
        ReadOnlySpan<byte> input = bitmap is null ? pixels.Rgba : bitmap.GetPixelSpan();
        int stride = bitmap?.RowBytes ?? checked(pixels.Width * 4);
        var compact = new byte[checked(pixels.Width * pixels.Height * 4)]; bool cleared = false;
        for (int y = 0; y < pixels.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < pixels.Width; x++)
            {
                int i = y * stride + 4 * x, j = (y * pixels.Width + x) * 4;
                int a = input[i + 3]; compact[j + 3] = (byte)a;
                for (int k = 0; k < 3; k++)
                {
                    if (a == 0) { cleared |= input[i + k] != 0; compact[j + k] = 0; }
                    else compact[j + k] = appearance && a < 255
                        ? (byte)Math.Min(255, (input[i + k] * 255 + a / 2) / a) : input[i + k];
                }
            }
        }
        // A host-appearance root, never an encoded-source attestation or a second EXIF/color conversion.
        var normalization = new R.NormalizationDescriptor(
            appearance ? R.PixelColorEncoding.SrgbAssumed : R.PixelColorEncoding.SrgbDeclared,
            pixels.Width, pixels.Height, transparentRgbWasCleared: cleared,
            unpremultiplyRule: appearance ? "odg-round-half-up-clamp-rgba8" : null,
            processing: [new R.PixelProcessingStep(appearance ? "odg-effective-appearance" : "odg-oriented-document-rgba8", "1")]);
        return new(compact, new(R.PixelSourceKind.HostAppearance, "OpenDarkLivery.Candidate.DocumentRaster", "VC005A.1", normalization));
    }

    private static (VectorizationGeometry Geometry, VectorCoreContourOrigin[] Origins) Project(
        F.FittedGraph graph, S.SegmentedRaster partition, DocumentAffine map, long maximumBytes, CancellationToken token)
    {
        long uses = graph.Contours.Sum(c => (long)c.Segments.Length);
        if (checked(256L * graph.Segments.Length + 192L * uses + 256L * graph.Contours.Length + 256L * partition.Regions.Length) > maximumBytes)
            throw new ProjectionRefusal("Detached projection resource limit exceeded.");
        Point Map(G.GridPoint p)
        {
            // Match historical ODG operation order: normalize grid first, then apply placement.
            var result = map.Apply(new(p.X / partition.Width, p.Y / partition.Height));
            if (!double.IsFinite(result.X) || !double.IsFinite(result.Y)) throw new ProjectionRefusal("Non-finite projected coordinate.");
            return result;
        }
        var primitives = new Primitive[graph.Segments.Length];
        for (int i = 0; i < primitives.Length; i++)
        {
            token.ThrowIfCancellationRequested(); var s = graph.Segments[i];
            if (s.Id != i) throw new ProjectionRefusal("Noncanonical primitive ID.");
            primitives[i] = new(Map(s.Start), Map(s.End), Map(s.Control1), Map(s.Control2), s.Kind == F.FittedKind.Cubic);
        }
        var regions = new List<VectorizationGeometry.Region>(); var origins = new List<VectorCoreContourOrigin>();
        // Preserve canonical contour order without scanning every contour for
        // every region (quadratic on fragmented photographs/illustrations).
        var contoursByRegion=graph.Contours.ToLookup(c=>graph.Source.Contours[c.SourceContourId].RegionId);
        foreach (var region in partition.Regions)
        {
            token.ThrowIfCancellationRequested(); var color = partition.Classes[region.ClassId];
            if (color.Kind == S.ColorClassKind.Transparent) continue;
            var contours = new List<VectorizationGeometry.Contour>();
            foreach (var c in contoursByRegion[region.Id])
            {
                if (c.Segments.Length < 2) throw new ProjectionRefusal("ODG requires at least two nodes in a closed contour.");
                var points = new Point[c.Segments.Length]; var segments = new VectorizationGeometry.Segment[points.Length];
                var oriented = c.Segments.Select(u =>
                {
                    var p = primitives[u.SegmentId];
                    return u.Forward ? p : new Primitive(p.End, p.Start, p.C2, p.C1, p.Cubic);
                }).ToArray();
                for (int i = 0; i < points.Length; i++)
                {
                    if (!oriented[i].End.Equals(oriented[(i + 1) % points.Length].Start))
                        throw new ProjectionRefusal("Projected contour is not exactly closed/continuous.");
                    var p = oriented[i]; points[i] = p.Start;
                    segments[i] = new(i, (i + 1) % points.Length, p.C1, p.C2, p.Cubic);
                }
                var source = graph.Source.Contours[c.SourceContourId];
                origins.Add(new(region.Id, source.Id, source.Role, source.ParentCycleId, source.NestingDepth,
                    c.Segments.Select(u => u.SegmentId).ToArray(), c.Segments.Select(u => u.Forward).ToArray()));
                contours.Add(new(points, segments));
            }
            if (contours.Count == 0) throw new ProjectionRefusal("Opaque region has no fitted contour.");
            regions.Add(new(contours.ToArray(), new(color.Color.R, color.Color.G, color.Color.B, color.Color.A)));
        }
        return (new(regions.ToArray()), origins.ToArray());
    }

    // Frobenius upper bound for the IDEAL affine transport of the Core grid-distance bound.
    // Includes neither projection roundoff nor a new certificate for edited/arbitrary ODG Paths.
    private static double Bound(double gridBound, DocumentAffine map)
    {
        if (!double.IsFinite(gridBound) || gridBound < 0) throw new ProjectionRefusal("Invalid Core distance bound.");
        if (gridBound == 0) return 0;
        double sum = 0;
        foreach (double v in new[] { map.A, map.B, map.C, map.D })
            sum = Math.BitIncrement(sum + Math.BitIncrement(v * v));
        double bound = Math.BitIncrement(gridBound * Math.BitIncrement(Math.Sqrt(sum)));
        if (!double.IsFinite(bound)) throw new ProjectionRefusal("Non-finite transported fitting bound.");
        return bound;
    }
}
