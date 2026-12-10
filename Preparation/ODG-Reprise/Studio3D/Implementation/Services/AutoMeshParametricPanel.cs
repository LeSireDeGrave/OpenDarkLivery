// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal enum PanelEdge { U0, U1, V0, V1 }
internal enum PanelContinuity { Position, Tangency, Curvature }

internal readonly record struct PanelControl(float X, float Y, float Z)
{
    internal Vector3 Point => new(X, Y, Z);
    internal static PanelControl From(Vector3 point) => new(point.X, point.Y, point.Z);
}

internal sealed record ParametricPanel(int Face, string Name, string Source, PanelControl[] Controls, bool ReverseNormal = false)
{
    internal void Validate()
    {
        if (Face < 0 || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Source)
            || Controls is not { Length: 16 } || Controls.Any(control => !float.IsFinite(control.Point.LengthSquared())))
            throw new InvalidDataException("Renseignez le contour, la provenance et les 16 points du réseau en mètres.");
    }

    internal ParametricPanel Mirror(int face) => this with
    {
        Face = face, ReverseNormal = !ReverseNormal,
        Controls = Controls.Select(control => control with { X = -control.X }).ToArray()
    };

    internal ParametricPanel Join(PanelEdge edge, ParametricPanel source, PanelEdge sourceEdge, bool reverse, PanelContinuity order)
    {
        var result = (PanelControl[])Controls.Clone();
        for (var i = 0; i < 4; i++)
        {
            var j = reverse ? 3 - i : i;
            var p = source.Controls[Index(sourceEdge, j, 0)].Point;
            var q = source.Controls[Index(sourceEdge, j, 1)].Point;
            var r = source.Controls[Index(sourceEdge, j, 2)].Point;
            // Reflect the first inward difference and preserve the second difference.
            result[Index(edge, i, 0)] = PanelControl.From(p);
            if (order >= PanelContinuity.Tangency) result[Index(edge, i, 1)] = PanelControl.From(2 * p - q);
            if (order >= PanelContinuity.Curvature) result[Index(edge, i, 2)] = PanelControl.From(4 * p - 4 * q + r);
        }
        return this with { Controls = result };
    }

    private static int Index(PanelEdge edge, int along, int inward) => edge switch
    {
        PanelEdge.U0 => 4 * along + inward,
        PanelEdge.U1 => 4 * along + 3 - inward,
        PanelEdge.V0 => 4 * inward + along,
        PanelEdge.V1 => 4 * (3 - inward) + along,
        _ => throw new ArgumentOutOfRangeException(nameof(edge))
    };
}

internal sealed record ParametricConstruction(int Version, DenseTarget Atlas, string WireHash, ParametricPanel[] Panels)
{
    internal void Validate(DenseTarget target, string wireHash, AutoMeshRasterWire wire)
    {
        if (Version != 1 || Atlas == null || Atlas with { CellSize = target.CellSize } != target
            || !string.Equals(WireHash, wireHash, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(wireHash) || wire.Width != target.Width || wire.Height != target.Height
            || Panels == null || Panels.Any(panel => panel == null || panel.Face >= wire.Faces.Length)
            || Panels.Select(panel => panel.Face).Distinct().Count() != Panels.Length)
            throw new InvalidDataException("La construction doit correspondre au véhicule, au gabarit et au filaire de la session.");
        foreach (var panel in Panels) panel.Validate();
    }
}

internal readonly record struct PanelCurvatures(double Minimum, double Maximum, double Mean, double Gaussian)
{
    internal double? MinimumRadiusMetres => Radius(Minimum);
    internal double? MaximumRadiusMetres => Radius(Maximum);
    private static double? Radius(double curvature) => Math.Abs(curvature) <= 1e-10 ? null : 1 / Math.Abs(curvature);
}

internal readonly record struct PanelSample(Vector3 Point, Vector3 U, Vector3 V, Vector3 UU, Vector3 UV, Vector3 VV)
{
    internal Vector3 Normal => Vector3.Normalize(Vector3.Cross(U, V));
    internal float MeanCurvature => (float)(Curvatures()?.Mean ?? double.NaN);

    internal PanelCurvatures? Curvatures(bool reverseNormal = false)
    {
        static double Dot(Vector3 a, Vector3 b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
        var (e, f, g) = (Dot(U, U), Dot(U, V), Dot(V, V));
        var cross = Vector3.Cross(U, V);
        var determinant = Dot(cross, cross);
        if (!double.IsFinite(determinant) || determinant <= 1e-12 * e * g) return null;
        var normal = cross * (float)((reverseNormal ? -1 : 1) / Math.Sqrt(determinant));
        var (l, m, n) = (Dot(normal, UU), Dot(normal, UV), Dot(normal, VV));
        var mean = (g * l - 2 * f * m + e * n) / (2 * determinant);
        var gaussian = (l * n - m * m) / determinant;
        if (!double.IsFinite(mean) || !double.IsFinite(gaussian)) return null;
        var split = Math.Sqrt(Math.Max(0, mean * mean - gaussian));
        return new(mean - split, mean + split, mean, gaussian);
    }
}

internal sealed class AutoMeshParametricPanel
{
    private static readonly float[] ChordSamples = [.25f, .5f, .75f];
    private readonly Vector3[] _controls;
    private readonly ParametricPanel _panel;
    private readonly Vector2 _min;
    private readonly Vector2 _size;
    private readonly AutoMeshRasterWire _wire;
    private readonly AutoMeshWireFace _face;

    internal AutoMeshParametricPanel(ParametricPanel panel, AutoMeshRasterWire wire)
    {
        panel.Validate();
        _panel = panel;
        _wire = wire;
        _controls = panel.Controls.Select(control => control.Point).ToArray();
        _face = wire.Faces[panel.Face];
        _min = _face.Boundary.Select(Address).Aggregate(Vector2.Min);
        _size = _face.Boundary.Select(Address).Aggregate(Vector2.Max) - _min;
        if (_size.X <= 0 || _size.Y <= 0)
            throw new InvalidDataException("Le contour UV du panneau est dégénéré.");
    }

    internal PanelSample SampleUv(Vector2 uv) => Sample((uv - _min) / _size);

    internal bool HasFullEdge(PanelEdge edge)
    {
        var axis = edge is PanelEdge.U0 or PanelEdge.U1 ? 0 : 1;
        var at = edge is PanelEdge.U0 or PanelEdge.V0 ? _min[axis] : _min[axis] + _size[axis];
        var edgeLength = 0f;
        for (var i = 0; i < _face.Boundary.Length; i++)
        {
            var a = Address(_face.Boundary[i]);
            var b = Address(_face.Boundary[(i + 1) % _face.Boundary.Length]);
            if (MathF.Abs(a[axis] - at) < 1e-7f && MathF.Abs(b[axis] - at) < 1e-7f)
                edgeLength += MathF.Abs(a[1 - axis] - b[1 - axis]);
        }
        return MathF.Abs(edgeLength - _size[1 - axis]) <= 1e-6f;
    }

    private Vector2 Address(int index) => _wire.Vertices[index] / new Vector2(_wire.Width, _wire.Height);

    internal PanelSample Sample(Vector2 parameter)
    {
        var (u, du, ddu) = Bernstein(parameter.X);
        var (v, dv, ddv) = Bernstein(parameter.Y);
        var sample = new PanelSample();
        for (var row = 0; row < 4; row++)
        for (var col = 0; col < 4; col++)
        {
            var p = _controls[row * 4 + col];
            sample = new(sample.Point + u[col] * v[row] * p,
                sample.U + du[col] * v[row] * p, sample.V + u[col] * dv[row] * p,
                sample.UU + ddu[col] * v[row] * p, sample.UV + du[col] * dv[row] * p,
                sample.VV + u[col] * ddv[row] * p);
        }
        return sample;
    }

    internal AutoMeshPart Tessellate(float tolerance, CancellationToken token)
    {
        if (!(tolerance > 0) || !float.IsFinite(tolerance)) throw new ArgumentOutOfRangeException(nameof(tolerance));
        var uv = new List<Vector2>();
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var vertices = new Dictionary<Vector2, uint>();
        var triangles = new List<(uint A, uint B, uint C)>();
        var direction = _panel.ReverseNormal ? -1 : 1;
        for (var i = 0; i < _face.Triangles.Length; i += 3)
            triangles.Add((Vertex(Address(_face.Triangles[i])), Vertex(Address(_face.Triangles[i + 1])),
                Vertex(Address(_face.Triangles[i + 2]))));

        // Mark edges before splitting faces so both incident triangles use the same midpoint.
        // Quarter samples detect cubic inflections that a midpoint alone can miss.
        while (true)
        {
            token.ThrowIfCancellationRequested();
            using var memory = RasterMemoryBudget.Reserve(checked(triangles.Count * 400L + points.Count * 160L));
            var edges = new Dictionary<(uint, uint), uint?>();
            var next = new List<(uint, uint, uint)>(triangles.Count);
            var refined = false;
            foreach (var triangle in triangles)
            {
                var (a, b, c) = triangle;
                if ((next.Count & 255) == 0) token.ThrowIfCancellationRequested();
                var ab = Split(a, b);
                var bc = Split(b, c);
                var ca = Split(c, a);
                var centerUv = (uv[(int)a] + uv[(int)b] + uv[(int)c]) / 3;
                var center = SampleUv(centerUv);
                var faceNormal = Vector3.Normalize(Vector3.Cross(points[(int)b] - points[(int)a], points[(int)c] - points[(int)a]));
                var bends = Vector3.Distance(center.Point, (points[(int)a] + points[(int)b] + points[(int)c]) / 3) > tolerance
                    || !(Vector3.Dot(faceNormal, center.Normal) > 0);
                if (!bends && ab == null && bc == null && ca == null)
                {
                    next.Add((a, b, c));
                    continue;
                }
                if (!float.IsFinite(center.Normal.LengthSquared()) || Vector3.Dot(faceNormal, center.Normal) <= 0
                    && Vector3.Distance(center.Point, (points[(int)a] + points[(int)b] + points[(int)c]) / 3) <= tolerance / 10)
                    throw new InvalidDataException("Le réseau contient un pli ou une surface singulière.");
                refined = true;
                if (ab is { } mab && bc is { } mbc && ca is { } mca)
                {
                    next.Add((a, mab, mca));
                    next.Add((mab, b, mbc));
                    next.Add((mca, mbc, c));
                    next.Add((mab, mbc, mca));
                    continue;
                }
                if (ab == null && bc == null && ca == null)
                {
                    var middle = Vertex(centerUv);
                    if (middle == a || middle == b || middle == c)
                        throw new InvalidDataException("Résolution numérique insuffisante pour trianguler ce panneau.");
                    next.Add((a, b, middle));
                    next.Add((b, c, middle));
                    next.Add((c, a, middle));
                    continue;
                }
                // Rotate to a split AB. If two edges are split, put them at AB and BC.
                var two = (ab.HasValue ? 1 : 0) + (bc.HasValue ? 1 : 0) + (ca.HasValue ? 1 : 0) == 2;
                if (two ? ab == null : bc.HasValue) (a, b, c, ab, bc, ca) = (b, c, a, bc, ca, ab);
                else if (two ? bc == null : ca.HasValue) (a, b, c, ab, bc, ca) = (c, a, b, ca, ab, bc);
                var first = ab!.Value;
                next.Add((a, first, c));
                if (bc is { } second)
                {
                    next.Add((first, b, second));
                    next.Add((first, second, c));
                }
                else next.Add((first, b, c));
            }
            triangles = next;
            if (!refined) break;

            uint? Split(uint a, uint b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (edges.TryGetValue(key, out var saved)) return saved;
                var x = uv[(int)a];
                var y = uv[(int)b];
                foreach (var t in ChordSamples)
                {
                    var chord = Vector3.Lerp(points[(int)a], points[(int)b], t);
                    if (Vector3.Distance(SampleUv(Vector2.Lerp(x, y, t)).Point, chord) <= tolerance) continue;
                    var midpoint = Vertex((x + y) / 2);
                    if (midpoint == a || midpoint == b)
                        throw new InvalidDataException("Résolution numérique insuffisante sur un bord de panneau.");
                    edges.Add(key, midpoint);
                    return midpoint;
                }
                edges.Add(key, null);
                return null;
            }
        }
        return new($"014 · {_panel.Face + 1} · {_panel.Name}", 0, points.ToArray(), normals.ToArray(), uv.ToArray(),
            triangles.SelectMany(face => direction > 0 ? new[] { face.A, face.B, face.C } : [face.A, face.C, face.B]).ToArray());

        uint Vertex(Vector2 address)
        {
            if (vertices.TryGetValue(address, out var index)) return index;
            var sample = SampleUv(address);
            var normal = sample.Normal;
            if (!float.IsFinite(sample.Point.LengthSquared()) || !float.IsFinite(normal.LengthSquared()))
                throw new InvalidDataException("Le réseau contient une surface singulière.");
            index = (uint)points.Count;
            vertices.Add(address, index);
            uv.Add(address);
            points.Add(sample.Point);
            normals.Add(direction * normal);
            return index;
        }
    }

    internal static (Vector4 Value, Vector4 Derivative, Vector4 Second) Bernstein(float t)
    {
        var s = 1 - t;
        return (new(s * s * s, 3 * s * s * t, 3 * s * t * t, t * t * t),
            new(-3 * s * s, 3 * s * (1 - 3 * t), 3 * t * (2 - 3 * t), 3 * t * t),
            new(6 * s, 18 * t - 12, 6 - 18 * t, 6 * t));
    }
}
