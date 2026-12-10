// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record VehicleUvCoverage(double ReferenceArea, double MappedArea, double UsableArea,
    double? P95AtlasPixels, double? P95PlacementMillimetres, double InvertedArea);

#if ODL_STUDIO_3D
internal static class VehicleUvCoverageCheck
{
    private static readonly Vector3[] Weights =
    [
        new(1f / 3), new(.7f, .15f, .15f), new(.15f, .7f, .15f), new(.15f, .15f, .7f),
        new(.45f, .45f, .1f), new(.1f, .45f, .45f), new(.45f, .1f, .45f)
    ];

    internal static VehicleUvCoverage Measure(DenseTriangle[] reference, int[] charts,
        IEnumerable<(DenseTriangle Triangle, int Chart)> transferred, Vector2 atlas, SurfaceUvOptions options,
        CancellationToken token, Func<Vector3, Vector3>? expectedPosition = null)
    {
        var target = transferred.Where(item => item.Chart >= 0).ToArray();
        var area = reference.Select((t, i) => charts[i] < 0 ? 0 : VehicleUvSurfaceMatch.Area(t)).ToArray();
        if (target.Length == 0) return new(area.Sum(), 0, 0, null, null, 0);
        var index = new AutoMeshSurfaceIndex(target.Select(item => VehicleUvSurfaceMatch.Face(item.Triangle)));
        var uvErrors = new List<(double Error, double Weight)>();
        var offsets = new List<(double Error, double Weight)>();
        double mapped = 0, usable = 0, inverted = 0;
        var acceptablePixels = options.MaximumUvResidual * Math.Min(atlas.X, atlas.Y);
        for (var i = 0; i < reference.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (area[i] == 0) continue;
            var face = reference[i];
            var chart = charts[i];
            var sourceNormal = VehicleUvSurfaceMatch.Face(face).Normal;
            var sign = StudioModel.Cross(face.Ua!.Value, face.Ub!.Value, face.Uc!.Value);
            var weight = area[i] / Weights.Length;
            foreach (var bary in Weights)
            {
                var point = SurfaceUvTransfer.Point(face, bary);
                var expected = expectedPosition?.Invoke(point) ?? point;
                if (index.Nearest(expected, options.DistanceMetres, sourceNormal, options.MinimumNormalDot,
                    id => target[id].Chart == chart) is not { } hit) continue;
                mapped += weight;
                var matched = target[hit.Triangle].Triangle;
                if (sign * StudioModel.Cross(matched.Ua!.Value, matched.Ub!.Value, matched.Uc!.Value) <= 0)
                {
                    inverted += weight;
                    continue;
                }
                var expectedUv = face.Ua.Value * bary.X + face.Ub.Value * bary.Y + face.Uc.Value * bary.Z;
                var actualUv = VehicleUvSurfaceMatch.Uv(matched, hit.Point);
                var error = Vector2.Distance(expectedUv * atlas, actualUv * atlas);
                uvErrors.Add((error, weight));
                offsets.Add((hit.Distance * 1000, weight));
                if (error <= acceptablePixels) usable += weight;
            }
        }
        return new(area.Sum(), mapped, usable, P95(uvErrors), P95(offsets), inverted);
    }

    private static double? P95(List<(double Error, double Weight)> values)
    {
        if (values.Count == 0) return null;
        values.Sort((a, b) => a.Error.CompareTo(b.Error));
        var limit = values.Sum(value => value.Weight) * .95;
        double seen = 0;
        foreach (var value in values)
            if ((seen += value.Weight) >= limit) return value.Error;
        return values[^1].Error;
    }
}
#endif
