// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshComponentReviewResult(AutoMeshPart? Candidate, bool Qualified, string? Reason,
    WindscreenView[] Views, int Intersections, double? ContactP95Millimetres);

internal static class AutoMeshComponentReview
{
    internal static AutoMeshComponentReviewResult Build(DenseFit fit, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, AutoMeshPart[] paint, AutoMeshPart? baseline,
        string name, string maskName, int material, float spacing, CancellationToken token, GlassComponent? glazing = null)
    {
        var observed = captures.Where(c => !c.CloseUp && cameras.ContainsKey(c.Name))
            .Select(c => (Capture: c, Path: Path.Combine(Path.GetDirectoryName(c.AnchorPath)!, maskName)))
            .Where(item => File.Exists(item.Path)).ToArray();
        if (observed.Count(item => item.Capture.Holdout) < 2 || observed.Count(item => !item.Capture.Holdout) < 3)
            return new(null, false, "Trois contours d’ajustement et deux contours réservés sont requis.", [], 0, null);

        try
        {
            var candidate = glazing != null
                ? AutoMeshWindscreen.Build(fit, captures, cameras, paint, baseline, spacing, token, glazing).Candidate
                : AutoMeshPerspectiveHull.Reconstruct(fit, observed.Select(item => item.Capture).ToArray(),
                    cameras, spacing, token, maskName).Surface;
            if (candidate == null) return new(null, false, "Les contours ne bornent pas une surface exploitable.", [], 0, null);
            candidate = candidate with { Name = name, Material = material };
            var contact = Contact(candidate, paint, token);
            var views = observed.Where(item => item.Capture.Holdout).Select(item =>
            {
                var mask = AutoMeshWindscreen.ReadMask(item.Capture, cameras[item.Capture.Name], item.Path);
                return new WindscreenView(mask.Name, true, baseline == null ? 0 : mask.Compare(baseline, fit.Frame, token),
                    mask.Compare(candidate, fit.Frame, token));
            }).ToArray();
            var goodContours = views.All(view => view.CandidateIoU >= .77 && view.CandidateIoU >= view.BaselineIoU - .025)
                && views.Average(view => view.CandidateIoU) >= .88
                && (baseline == null || views.Average(view => view.CandidateIoU - view.BaselineIoU) >= .008);
            var reason = !goodContours ? "Amélioration insuffisante dans les vues réservées."
                : contact.Intersections != 0 ? "Intersection avec un panneau peignable."
                : glazing != null && (contact.EdgeP95 is not { } edge || edge > spacing * 2000)
                    ? "Raccord du bord du vitrage insuffisamment proche de la carrosserie." : null;
            return new(candidate, reason == null, reason, views, contact.Intersections, contact.EdgeP95);
        }
        catch (InvalidDataException error)
        {
            return new(null, false, error.Message, [], 0, null);
        }
    }

    private static (int Intersections, double? EdgeP95) Contact(AutoMeshPart component, AutoMeshPart[] paint,
        CancellationToken token)
    {
        var supports = paint.SelectMany(AutoMeshSurfaceIndex.Faces).ToArray();
        if (supports.Length == 0) return (0, null);
        var index = new AutoMeshSurfaceIndex(supports);
        var intersections = 0;
        var edges = new Dictionary<(uint, uint), int>();
        for (var i = 0; i < component.Indices.Length; i += 3)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            var a = component.Indices[i];
            var b = component.Indices[i + 1];
            var c = component.Indices[i + 2];
            if (index.Crosses(new(component.Points[a], component.Points[b], component.Points[c]))) intersections++;
            Edge(a, b); Edge(b, c); Edge(c, a);
        }
        var gaps = edges.Where(pair => pair.Value == 1)
            .Select(pair => (component.Points[pair.Key.Item1] + component.Points[pair.Key.Item2]) * .5f)
            .Select(point => index.Nearest(point)?.Distance * 1000 ?? double.PositiveInfinity).Order().ToArray();
        return (intersections, gaps.Length == 0 ? null : gaps[(int)Math.Ceiling(gaps.Length * .95) - 1]);

        void Edge(uint a, uint b)
        {
            var key = a < b ? (a, b) : (b, a);
            edges[key] = edges.GetValueOrDefault(key) + 1;
        }
    }
}
