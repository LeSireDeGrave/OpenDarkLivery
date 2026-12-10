// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshIterationInput(DenseFit Fit, DenseCapture[] Captures, IReadOnlyDictionary<string, DenseCamera> Cameras);
internal sealed record AutoMeshIterationReport(int FittingViews, int UnregisteredViews, int RecomputedCells, bool ReusedFrame,
    IReadOnlyDictionary<DenseCellState, int> Cells, int NewlyTriangulated, int LostTriangulated,
    int AcceptedPoints, int MeshedCells, double SupportArea, double ObservedArea, double? DeltaObservedArea,
    AutoMeshViewSuggestion[] Directions);
internal sealed record AutoMeshIteration(AutoMeshIterationInput Input, AutoMeshPart Support, DenseFrame SupportFrame,
    AutoMeshAcquisitionResult Map, AutoMeshIterationReport Report);

internal static class AutoMeshAdaptive
{
    internal static AutoMeshIteration Run(DenseTarget target, DenseCapture[] captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, IReadOnlyList<DenseWheelMark> marks, double wheelbase,
        string scaleSource, string cameraSource, string? depth, AutoMeshIteration? previous, IProgress<string>? progress,
        CancellationToken token)
    {
        var training = captures.Where(c => !c.Holdout && cameras.ContainsKey(c.Name) && c.Samples.Count > c.Ambiguous).ToArray();
        var reuse = previous != null ? Reuse(previous.Input, target, training, cameras) : null;
        var fit = AutoMeshDense.Reconstruct(target, captures, cameras, marks, wheelbase, scaleSource, cameraSource, progress, token, reuse);
        var sameFrame = previous != null && previous.Input.Fit.Frame == fit.Frame && previous.Input.Fit.Report.Target == target;
        var supportFrame = sameFrame ? previous!.SupportFrame : fit.Frame;
        var support = sameFrame ? previous!.Support : Support(fit, training, cameras, token);
        var map = AutoMeshAcquisitionMap.Build(support, fit, depth, training, cameras, token, targetMissingUv: true);
        var area = AutoMeshSurfaceIndex.Faces(support).Sum(f => Vector3.Cross(f.B - f.A, f.C - f.A).Length() / 2d);
        var observed = Math.Clamp(map.ObservedArea, 0, area);
        var gain = 0;
        var lost = 0;
        if (sameFrame)
            for (var i = 0; i < fit.Points.Length; i++)
            {
                if (fit.Points[i].HasValue && previous!.Input.Fit.Points[i] == null) gain++;
                if (fit.Points[i] == null && previous!.Input.Fit.Points[i].HasValue) lost++;
            }
        var counts = fit.Cells!.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        var report = new AutoMeshIterationReport(training.Length, captures.Count(c => !c.Holdout && !cameras.ContainsKey(c.Name)),
            sameFrame && reuse != null ? reuse.ChangedCells.Count(i => !reuse.Fit.Points[i].HasValue) : fit.Points.Length, sameFrame && reuse != null,
            counts, gain, lost, fit.Report.AcceptedPoints, fit.Report.MeshedCells, area, observed,
            sameFrame ? observed - previous!.Report.ObservedArea : null, map.Directions);
        return new(new(fit, training, training.ToDictionary(c => c.Name, c => cameras[c.Name], StringComparer.OrdinalIgnoreCase)),
            support, supportFrame, map, report);
    }

    private static AutoMeshPart Support(DenseFit fit, DenseCapture[] training, IReadOnlyDictionary<string, DenseCamera> cameras,
        CancellationToken token)
    {
        try { return AutoMeshPerspectiveHull.Reconstruct(fit, training, cameras, .04f, token).Surface; }
        catch (InvalidDataException) { return fit.Surface; }
    }

    private static DenseReuse? Reuse(AutoMeshIterationInput previous, DenseTarget target, DenseCapture[] captures,
        IReadOnlyDictionary<string, DenseCamera> cameras)
    {
        if (target != previous.Fit.Report.Target) return null;
        var present = captures.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var old in previous.Captures)
            if (!present.TryGetValue(old.Name, out var current) || cameras[current.Name] != previous.Cameras[old.Name]
                || current.Width != old.Width || current.Height != old.Height || current.Samples.Count != old.Samples.Count
                || old.Samples.Any(sample => !current.Samples.TryGetValue(sample.Key, out var row) || row != sample.Value)) return null;
        var changed = captures.Where(c => !previous.Cameras.ContainsKey(c.Name)).SelectMany(c => c.Samples.Keys).ToHashSet();
        return new(previous.Fit, changed);
    }
}
