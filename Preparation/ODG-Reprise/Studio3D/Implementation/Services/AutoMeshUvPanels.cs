// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record AutoMeshPanelReport(int Panels, int Contours, int ClosedGaps, int UncertainGaps, int InterpolatedTriangles);
internal sealed record AutoMeshPanelResult(AutoMeshPart[] Parts, IReadOnlyDictionary<string, AutoMeshSurfaceInfo> Provenance,
    string SvgWire, AutoMeshPanelReport Report);

internal static class AutoMeshUvPanels
{
    private readonly record struct Edge(uint A, uint B, int Face, int Uses);

    internal static AutoMeshPanelResult Build(DenseFit fit, CancellationToken token)
    {
        var m = fit.Surface;
        var uv = m.Uvs ?? throw new InvalidOperationException("La reconstruction UV est vide.");
        var target = fit.Report.Target;
        var texels = new Vector2(target.Width, target.Height);
        var charts = AutoMeshSurfaceTransfer.Charts(m);
        var edges = new Dictionary<(uint,uint), Edge>();
        var winding = new Dictionary<int, double>();
        for (var i = 0; i < charts.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var a = m.Indices[3 * i]; var b = m.Indices[3 * i + 1]; var c = m.Indices[3 * i + 2];
            winding[charts[i]] = winding.GetValueOrDefault(charts[i]) + StudioModel.Cross(uv[a], uv[b], uv[c]);
            Add(a,b,i); Add(b,c,i); Add(c,a,i);
        }
        var boundary = edges.Values.Where(e => e.Uses == 1).ToArray();
        var next = boundary.ToLookup(e => (charts[e.Face], e.A));
        var visited = new HashSet<(uint,uint)>();
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var atlas = new List<Vector2>();
        var indices = new List<uint>();
        var svg = new StringBuilder(FormattableString.Invariant(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {target.Width} {target.Height}\"><g fill=\"none\" stroke=\"#13a7c7\" stroke-width=\"1\">"));
        var contours = 0;
        var closed = 0;
        var uncertain = 0;
        foreach (var first in boundary)
        {
            if (!visited.Add((first.A, first.B))) continue;
            token.ThrowIfCancellationRequested();
            var chart = charts[first.Face];
            var loop = new List<uint> { first.A };
            var current = first.B;
            while (current != first.A && next[(chart, current)].Count() == 1)
            {
                var edge = next[(chart, current)].Single();
                if (!visited.Add((edge.A, edge.B))) break;
                loop.Add(current);
                current = edge.B;
            }
            if (current != first.A || loop.Count < 3) continue;
            contours++;
            svg.Append("<path d=\"");
            for (var i = 0; i < loop.Count; i++)
            {
                var p = uv[loop[i]] * texels;
                svg.Append(FormattableString.Invariant($"{(i == 0 ? 'M' : 'L')}{p.X:G7},{p.Y:G7} "));
            }
            svg.Append("Z\"/>");
            var area = 0d;
            for (var i = 0; i < loop.Count; i++)
            {
                var a = uv[loop[i]];
                var b = uv[loop[(i + 1) % loop.Count]];
                area += a.X * b.Y - b.X * a.Y;
            }
            if (area * winding[chart] >= 0) continue;
            if (FitGap(loop)) closed++;
            else uncertain++;
        }
        svg.Append("</g></svg>");
        var parts = new List<AutoMeshPart> { m with { Name = "Panneaux · UV observés" } };
        var info = new Dictionary<string, AutoMeshSurfaceInfo>(StringComparer.Ordinal)
        {
            [parts[0].Name] = new(AutoMeshEvidence.ObservedUv, AutoMeshVehiclePart.Unknown,
                AutoMeshMaterialFamily.BodyPaint, 0, "coordonnées UV et positions mesurées", true, false)
        };
        if (indices.Count > 0)
        {
            var patch = new AutoMeshPart("Panneaux · interpolation locale", 0, points.ToArray(), normals.ToArray(),
                atlas.ToArray(), indices.ToArray());
            parts.Add(patch);
            info.Add(patch.Name, new(AutoMeshEvidence.PanelInterpolation, AutoMeshVehiclePart.Unknown,
                AutoMeshMaterialFamily.BodyPaint, 0, "intérieur d’un contour UV fermé, position interpolée sous contraintes", false, false));
        }
        return new(parts.ToArray(), info, svg.ToString(), new(winding.Count, contours, closed, uncertain, indices.Count / 3));

        void Add(uint a, uint b, int i)
        {
            var key = a < b ? (a,b) : (b,a);
            if (edges.TryGetValue(key, out var current)) edges[key] = current with { Uses = current.Uses + 1 };
            else edges.Add(key, new(a,b,i,1));
        }

        bool FitGap(List<uint> loop)
        {
            var centerUv = loop.Aggregate(Vector2.Zero, (sum, i) => sum + uv[i]) / loop.Count;
            var center = loop.Aggregate(Vector3.Zero, (sum, i) => sum + m.Points[i]) / loop.Count;
            var normal = Vector3.Normalize(loop.Aggregate(Vector3.Zero, (sum, i) => sum + m.Normals[i]));
            if (!float.IsFinite(normal.LengthSquared()) || loop.Any(i => Vector2.Distance(uv[i] * texels, centerUv * texels) > 3.2f * target.CellSize
                    || Vector3.Dot(m.Normals[i], normal) < .80f)) return false;
            // The local flat panel is triangulated by a fan. Anchor positions are fixed in the two measured domains.
            var oriented = 0f;
            for (var j = 0; j < loop.Count; j++)
            {
                var a = loop[(j + 1) % loop.Count];
                var b = loop[j];
                var determinant = StudioModel.Cross(centerUv, uv[a], uv[b]);
                if (!VehicleUvAdaptation.UsableTriangle(centerUv, uv[a], uv[b])
                    || j != 0 && determinant * oriented <= 0
                    || Vector3.Dot(Vector3.Cross(m.Points[a] - center, m.Points[b] - center), normal) <= 0
                    || Math.Abs(Vector3.Dot(m.Points[b] - center, normal)) > .0035f) return false;
                oriented = determinant;
            }
            var offset = (uint)points.Count;
            points.Add(center); atlas.Add(centerUv); normals.Add(normal);
            foreach (var i in loop) { points.Add(m.Points[i]); atlas.Add(uv[i]); normals.Add(m.Normals[i]); }
            for (var j = 0; j < loop.Count; j++)
            {
                indices.Add(offset);
                indices.Add(offset + 1 + (uint)((j + 1) % loop.Count));
                indices.Add(offset + 1 + (uint)j);
            }
            return true;
        }
    }
}
