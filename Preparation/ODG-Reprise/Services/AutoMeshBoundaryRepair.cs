// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshBoundaryReport(int ClosedLoops, int KeptOpenings, int UncertainLoops, int BranchVertices,
    double RepairedMetres, int MeasuredSeamPairs = 0);

internal static class AutoMeshBoundaryRepair
{
    private readonly record struct Side(Vector3 A, Vector3 B, Vector3 Normal, AutoMeshVehiclePart Part, AutoMeshEvidence Evidence, int Count);

    internal static (AutoMeshPart? Patches, AutoMeshBoundaryReport Report) Repair(IReadOnlyList<AutoMeshPart> parts,
        IReadOnlyDictionary<string, AutoMeshSurfaceInfo> labels, float spacing, float wheelbase,
        AutoMeshMeasuredVisibility visibility, AutoMeshSurfaceIndex measured, CancellationToken token)
    {
        var sides = new Dictionary<(Vector3, Vector3), Side>();
        foreach (var mesh in parts)
        {
            token.ThrowIfCancellationRequested();
            var label = labels[mesh.Name];
            foreach (var face in AutoMeshSurfaceIndex.Faces(mesh))
            {
                Add(face.A, face.B, face.Normal, label);
                Add(face.B, face.C, face.Normal, label);
                Add(face.C, face.A, face.Normal, label);
            }
        }
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<uint>();
        var filled = 0;
        var openings = 0;
        var uncertain = 0;
        double perimeter = 0;
        var paired = PairMeasuredSeams();
        var borders = sides.Values.Where(side => side.Count == 1).ToArray();
        var outgoing = borders.ToLookup(side => side.A);
        var incoming = borders.ToLookup(side => side.B);
        var visited = new HashSet<(Vector3 A, Vector3 B)>();
        foreach (var border in borders)
        {
            if (!visited.Add((border.A, border.B))) continue;
            var group = new List<Side> { border };
            if (outgoing[border.A].Count() != 1 || incoming[border.A].Count() != 1) continue;
            var end = border.B;
            while (end != border.A && outgoing[end].Count() == 1 && incoming[end].Count() == 1)
            {
                var next = outgoing[end].Single();
                if (!visited.Add((next.A, next.B))) break;
                group.Add(next);
                end = next.B;
            }
            if (end != border.A || group.Count < 3) continue;
            token.ThrowIfCancellationRequested();
            var center = group.Aggregate(Vector3.Zero, (sum, side) => sum + side.A) / group.Count;
            if (group.Any(side => side.Part is AutoMeshVehiclePart.AirIntake or AutoMeshVehiclePart.Wheel
                    or AutoMeshVehiclePart.Diffuser or AutoMeshVehiclePart.Headlight or AutoMeshVehiclePart.TailLight)
                || Math.Abs(Math.Abs(center.Z) - wheelbase / 2) < 3 * spacing && center.Y < 4 * spacing)
            {
                openings++;
                continue;
            }
            var normal = Vector3.Normalize(group.Aggregate(Vector3.Zero, (sum, side) => sum + side.Normal));
            if (!float.IsFinite(normal.LengthSquared()) || incoming.Contains(center) || outgoing.Contains(center)
                || group.Any(side => Vector3.Distance(side.A, center) > spacing * 2.45f
                    || Math.Abs(Vector3.Dot(side.A - center, normal)) > spacing * .5f
                    || Vector3.Dot(side.Normal, normal) < .48f)
                || !group.Any(side => side.Evidence != AutoMeshEvidence.ApproximateEnvelope)
                    && measured.Nearest(center, spacing * 1.9f, normal) == null
                || group.Any(side => !Allowed(side, center, normal)))
            {
                uncertain++;
                continue;
            }
            // Reverse the perimeter winding so every existing boundary edge gains its opposite half-edge.
            var start = (uint)points.Count;
            points.Add(center);
            normals.Add(normal);
            foreach (var side in group) { points.Add(side.A); normals.Add(normal); }
            for (var i = 0; i < group.Count; i++)
            {
                indices.Add(start);
                indices.Add(start + 1 + (uint)((i + 1) % group.Count));
                indices.Add(start + 1 + (uint)i);
                perimeter += Vector3.Distance(group[i].A, group[i].B);
            }
            filled++;
        }
        var branches = outgoing.Select(g => g.Key).Union(incoming.Select(g => g.Key))
            .Count(v => outgoing[v].Count() != 1 || incoming[v].Count() != 1);
        var report = new AutoMeshBoundaryReport(filled, openings, uncertain, branches, perimeter, paired);
        return (indices.Count == 0 ? null : new("Micro-raccords de continuité · estimés", 11,
            points.ToArray(), normals.ToArray(), null, indices.ToArray()), report);

        void Add(Vector3 a, Vector3 b, Vector3 n, AutoMeshSurfaceInfo label)
        {
            var key = Key(a, b);
            if (sides.TryGetValue(key, out var known)) sides[key] = known with { Count = known.Count + 1 };
            else sides.Add(key, new(a, b, n, label.Part, label.Evidence, 1));
        }

        bool Allowed(Side side, Vector3 pivot, Vector3 normal)
        {
            var center = (side.A + side.B + pivot) / 3;
            var cross = Vector3.Cross(side.B - pivot, side.A - pivot);
            return Vector3.Dot(cross, normal) > spacing * spacing * .0001f
                && !visibility.Conflicts(center, normal, spacing, protectPaint: true)
                && !measured.Crosses(new(pivot, side.B, side.A));
        }

        int PairMeasuredSeams()
        {
            var maxGap = spacing * .60f;
            var open = sides.Values.Where(side => side.Count == 1 && side.Evidence == AutoMeshEvidence.ObservedUv).ToArray();
            var buckets = open.ToLookup(side => Box((side.A + side.B) / 2));
            var paired = 0;
            var metadata = new AutoMeshSurfaceInfo(AutoMeshEvidence.ReconstructedJoin, AutoMeshVehiclePart.Unknown,
                AutoMeshMaterialFamily.Unspecified, 0, "continuité entre deux bords UV", false, false);
            foreach (var first in open)
            {
                token.ThrowIfCancellationRequested();
                if (sides[Key(first.A, first.B)].Count != 1) continue;
                var axis = first.B - first.A;
                var length = axis.Length();
                var (ox, oy, oz) = Box((first.A + first.B) / 2);
                var best = float.PositiveInfinity;
                Side? candidate = null;
                for (var x = -1; x <= 1; x++)
                for (var y = -1; y <= 1; y++)
                for (var z = -1; z <= 1; z++)
                foreach (var second in buckets[(ox + x, oy + y, oz + z)])
                {
                    if (sides[Key(second.A, second.B)].Count != 1 || Vector3.Dot(first.Normal, second.Normal) < .75f
                        || Vector3.Dot(Vector3.Normalize(axis), Vector3.Normalize(second.B - second.A)) > -.78f
                        || second.Part != first.Part && second.Part != AutoMeshVehiclePart.Unknown && first.Part != AutoMeshVehiclePart.Unknown)
                        continue;
                    var left = Vector3.Distance(first.A, second.B);
                    var right = Vector3.Distance(first.B, second.A);
                    if (left > maxGap || right > maxGap || left + right >= best
                        || left + right >= .7f * (length + Vector3.Distance(second.A, second.B))) continue;
                    var normal = Vector3.Normalize(first.Normal + second.Normal);
                    if (!Allowed(new(second.B, first.A, normal, first.Part, metadata.Evidence, 0), first.B, normal)
                        || !Allowed(new(second.A, second.B, normal, first.Part, metadata.Evidence, 0), first.B, normal)
                        || sides.GetValueOrDefault(Key(first.B, second.B)).Count != 0
                        || sides.GetValueOrDefault(Key(first.A, second.B)).Count >= 2
                        || sides.GetValueOrDefault(Key(first.B, second.A)).Count >= 2) continue;
                    candidate = second;
                    best = left + right;
                }
                if (candidate is not { } match) continue;
                Append(first.B, first.A, match.B, first.Normal);
                Append(first.B, match.B, match.A, match.Normal);
                perimeter += length + Vector3.Distance(match.A, match.B) - best;
                paired++;
            }
            return paired;

            (int, int, int) Box(Vector3 p) => ((int)MathF.Floor(p.X / maxGap), (int)MathF.Floor(p.Y / maxGap),
                (int)MathF.Floor(p.Z / maxGap));
            void Append(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
            {
                var start = (uint)points.Count;
                points.Add(a); points.Add(b); points.Add(c);
                normals.Add(normal); normals.Add(normal); normals.Add(normal);
                indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
                Add(a, b, normal, metadata); Add(b, c, normal, metadata); Add(c, a, normal, metadata);
            }
        }

        static (Vector3, Vector3) Key(Vector3 a, Vector3 b) =>
            (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) <= 0 ? (a, b) : (b, a);
    }
}
