// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Numerics;

namespace OpenDarkLivery.Candidate.Services;

internal static class VehicleUvSeamClip
{
    private const float PartitionPrecision = .00001f;
    private static readonly Vector2[] UnitTriangle = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY];

    internal static SurfaceUvPatch[]? Cut(DenseTriangle face, Vector3 normal, DenseTriangle[] reference,
        int[] charts, AutoMeshSurfaceIndex index, float planeTolerance)
    {
        var centre = (face.A + face.B + face.C) / 3;
        var radius = Math.Max(Vector3.Distance(centre, face.A),
            Math.Max(Vector3.Distance(centre, face.B), Vector3.Distance(centre, face.C)));
        var nearby = new List<int>();
        index.Nearby(centre, radius + planeTolerance, nearby);
        var regions = new List<(int Face, List<Vector2> Polygon)>();
        double covered = 0;
        foreach (var id in nearby)
        {
            var other = reference[id];
            if (charts[id] < 0 || !(Vector3.Dot(index.Normal(id), normal) > .9999f)
                || !OnPlane(other.A) || !OnPlane(other.B) || !OnPlane(other.C)) continue;
            Vector2[] clip = [Project(other.A), Project(other.B), Project(other.C)];
            var polygon = Clip(UnitTriangle, clip);
            var area = Area(polygon);
            if (area <= PartitionPrecision) continue;
            foreach (var region in regions)
                if (Area(Clip(polygon, region.Polygon)) > PartitionPrecision) return null;
            covered += area;
            if (covered > .5 + PartitionPrecision) return null;
            regions.Add((id, polygon));
        }
        if (regions.Count < 2 || covered < .5 - PartitionPrecision) return null;
        var result = new List<SurfaceUvPatch>();
        foreach (var (id, polygon) in regions)
        {
            var a = Weight(polygon[0]);
            for (var i = 1; i < polygon.Count - 1; i++)
            {
                if (StudioModel.Cross(polygon[0], polygon[i], polygon[i + 1]) <= 1e-10f) continue;
                var b = Weight(polygon[i]);
                var c = Weight(polygon[i + 1]);
                var uv = new AdaptedUvTriangle(charts[id], LookUp(a), LookUp(b), LookUp(c));
                if (!VehicleUvAdaptation.UsableTriangle(uv.A, uv.B, uv.C)) return null;
                result.Add(new(a, b, c, uv));
            }

            Vector2 LookUp(Vector3 weight) => Vector2.Clamp(
                VehicleUvSurfaceMatch.Uv(reference[id], SurfaceUvTransfer.Point(face, weight)), Vector2.Zero, Vector2.One);
        }
        return result.Count == 0 ? null : result.ToArray();

        bool OnPlane(Vector3 p) => Math.Abs(Vector3.Dot(p - face.A, normal)) <= planeTolerance;
        Vector2 Project(Vector3 p)
        {
            var w = VehicleUvSurfaceMatch.Barycentric(face, p);
            return new(w.Y, w.Z);
        }
        static Vector3 Weight(Vector2 p) => new(1 - p.X - p.Y, p.X, p.Y);
    }

    private static List<Vector2> Clip(IReadOnlyList<Vector2> subject, IReadOnlyList<Vector2> boundary)
    {
        var polygon = new List<Vector2>(subject);
        for (var edge = 0; edge < boundary.Count && polygon.Count > 0; edge++)
        {
            var a = boundary[edge];
            var b = boundary[(edge + 1) % boundary.Count];
            var clipped = new List<Vector2>();
            var previous = polygon[^1];
            var last = StudioModel.Cross(a, b, previous);
            foreach (var point in polygon)
            {
                var side = StudioModel.Cross(a, b, point);
                if ((last >= 0) != (side >= 0)) clipped.Add(Vector2.Lerp(previous, point, last / (last - side)));
                if (side >= 0) clipped.Add(point);
                previous = point;
                last = side;
            }
            polygon = clipped;
        }
        return polygon;
    }

    private static double Area(IReadOnlyList<Vector2> polygon)
    {
        double area = 0;
        for (var i = 1; i < polygon.Count - 1; i++) area += StudioModel.Cross(polygon[0], polygon[i], polygon[i + 1]);
        return .5 * area;
    }
}
