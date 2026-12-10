// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshPanelsAndSurfacesReport(int PaintedTriangles, int ComplementCandidates,
    int AcceptedComplements, int RejectedGeometry, int RejectedOcclusion, int VisibilityViews,
    AutoMeshContinuity PaintedContinuity, AutoMeshContinuity CombinedContinuity);

internal static class AutoMeshPanelsAndSurfaces
{
    internal static (AutoMeshPart[] Parts, Dictionary<string, AutoMeshSurfaceInfo> Evidence,
        AutoMeshPanelsAndSurfacesReport Report) Combine(DenseFit fit, AutoMeshWirePanelsResult panels,
        AutoMeshFusionResult fusion, IReadOnlyList<DenseCapture> captures,
        IReadOnlyDictionary<string, DenseCamera> cameras, CancellationToken token)
    {
        var (parts, evidence) = AutoMeshWirePanels.PaintedParts(fit, panels);
        var paintedTriangles = parts.Sum(part => part.Indices.Length / 3);
        var paintContinuity = AutoMeshFusion.Continuity(parts);
        var painted = new AutoMeshSurfaceIndex(parts.SelectMany(AutoMeshSurfaceIndex.Faces));
        using var visibility = AutoMeshMeasuredVisibility.Raster(fit, captures, cameras, token,
            extraPaint: panels.Estimated, protectFullPaint: true, additionalPaint: panels.Native?.Select(item => item.Mesh));

        var candidates = 0;
        var accepted = 0;
        var overlaps = 0;
        var occlusions = 0;
        foreach (var part in fusion.Parts)
        {
            token.ThrowIfCancellationRequested();
            if (part.Uvs != null || fusion.Report.Surfaces[part.Name].VerifiedUv) continue;

            var indices = new List<uint>(part.Indices.Length);
            var i = 0;
            foreach (var face in AutoMeshSurfaceIndex.Faces(part))
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                candidates++;
                if (painted.Crosses(face) || painted.Nearest(face.Center, .003f, face.Normal, .5f) != null)
                    overlaps++;
                else if (visibility.OccludesPaint(face, .002f))
                    occlusions++;
                else
                {
                    indices.Add(part.Indices[i]);
                    indices.Add(part.Indices[i + 1]);
                    indices.Add(part.Indices[i + 2]);
                }
                i += 3;
            }
            if (indices.Count == 0) continue;
            accepted += indices.Count / 3;
            parts.Add(part with { Indices = indices.ToArray() });
            evidence.Add(part.Name, fusion.Report.Surfaces[part.Name]);
        }

        return (parts.ToArray(), evidence, new(paintedTriangles, candidates, accepted, overlaps, occlusions, visibility.Views,
            paintContinuity, AutoMeshFusion.Continuity(parts)));
    }
}
