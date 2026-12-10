// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record ParametricPanelReport(int Face, string Name, string Source, int Observations,
    float? MaximumObservationErrorMm, int AcceptedTriangles, int ProtectedTriangles, string? Reason,
    ParametricCurvatureSummary? Curvature = null);

internal sealed record ParametricCurvatureSummary(int Samples, int SingularSamples,
    double MinimumPerMetre, double MaximumPerMetre, double? TightestRadiusMetres);

internal sealed class AutoMeshParametricAssembly
{
    private readonly AutoMeshPart _observed;
    private readonly AutoMeshSurfaceIndex _measured;
    private readonly AutoMeshMeasuredVisibility? _visibility;
    private readonly Dictionary<(int X, int Y), List<int>> _atlas = [];
    private readonly Vector2 _scale;

    internal AutoMeshParametricAssembly(DenseFit fit, AutoMeshSurfaceIndex measured, AutoMeshMeasuredVisibility? visibility,
        CancellationToken token)
    {
        _observed = fit.Surface;
        _measured = measured;
        _visibility = visibility;
        _scale = new Vector2(fit.Report.Target.Width, fit.Report.Target.Height) / (6 * fit.Report.Target.CellSize);
        for (var i = 0; i < _observed.Indices.Length; i += 3)
        {
            if (i % 3072 == 0) token.ThrowIfCancellationRequested();
            var (a, b, c) = Address(_observed, i);
            foreach (var cell in Cells(a, b, c))
            {
                if (!_atlas.TryGetValue(cell, out var faces)) _atlas.Add(cell, faces = []);
                faces.Add(i);
            }
        }
    }

    internal (AutoMeshPart? Mesh, ParametricPanelReport Report) Build(ParametricPanel panel, AutoMeshRasterWire wire,
        IEnumerable<(Vector2 Uv, Vector3 Point, Vector3 Normal)> observations, IEnumerable<Vector3> previous,
        CancellationToken token)
    {
        const float tolerance = .0015f;
        const float measuredLimit = .006f;
        var observed = 0;
        var error = 0f;
        var protectedCount = 0;
        var contradicts = false;
        try
        {
            var surface = new AutoMeshParametricPanel(panel, wire);
            foreach (var (uv, point, normal) in observations)
            {
                token.ThrowIfCancellationRequested();
                var sample = surface.SampleUv(uv);
                observed++;
                error = Math.Max(error, Vector3.Distance(sample.Point, point));
                if (!(Vector3.Dot(sample.Normal, normal) * (panel.ReverseNormal ? -1 : 1) > .45f)) contradicts = true;
            }
            if (error > measuredLimit || contradicts) return Reject("Le réseau contredit les observations UV/3D.");
            var mesh = surface.Tessellate(tolerance, token);
            var accepted = new List<uint>(mesh.Indices.Length);
            var i = 0;
            foreach (var face in AutoMeshSurfaceIndex.Faces(mesh))
            {
                if (i % 3072 == 0) token.ThrowIfCancellationRequested();
                var (a, b, c) = Address(mesh, i);
                if (Cells(a, b, c).Any(cell => _atlas.TryGetValue(cell, out var measuredFaces)
                        && measuredFaces.Any(index => Overlaps(a, b, c, Address(_observed, index))))
                    || _measured.Crosses(face) || _measured.Nearest(face.Center, .002f, face.Normal, .5f) != null
                    || _visibility?.OccludesPaint(face, .002f) == true)
                    protectedCount++;
                else
                {
                    accepted.Add(mesh.Indices[i]);
                    accepted.Add(mesh.Indices[i + 1]);
                    accepted.Add(mesh.Indices[i + 2]);
                }
                i += 3;
            }
            if (accepted.Count == 0) return Reject("La surface est déjà couverte par les mesures ou les occulte.");
            mesh = mesh with { Indices = accepted.ToArray() };
            var coverage = new AutoMeshSurfaceIndex(AutoMeshSurfaceIndex.Faces(mesh));
            foreach (var point in previous)
            {
                token.ThrowIfCancellationRequested();
                if (coverage.Nearest(point, .018f) == null && _measured.Nearest(point, .006f) == null)
                    return Reject("Le réseau perd une zone couverte par la méthode précédente.");
            }
            var minimum = double.PositiveInfinity;
            var maximum = double.NegativeInfinity;
            var singular = 0;
            for (var face = 0; face < mesh.Indices.Length; face += 3)
            {
                if (face % 3072 == 0) token.ThrowIfCancellationRequested();
                var (a, b, c) = Address(mesh, face);
                if (surface.SampleUv((a + b + c) / 3).Curvatures(panel.ReverseNormal) is not { } sample)
                {
                    singular++;
                    continue;
                }
                minimum = Math.Min(minimum, sample.Minimum);
                maximum = Math.Max(maximum, sample.Maximum);
            }
            var samples = accepted.Count / 3 - singular;
            var magnitude = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
            var curvature = samples > 0
                ? new ParametricCurvatureSummary(samples, singular, minimum, maximum, magnitude <= 1e-10 ? null : 1 / magnitude)
                : null;
            return (mesh, Report(accepted.Count / 3, null) with { Curvature = curvature });
        }
        catch (InvalidDataException ex)
        {
            return Reject(ex.Message);
        }

        (AutoMeshPart?, ParametricPanelReport) Reject(string message) => (null, Report(0, message));
        ParametricPanelReport Report(int triangles, string? message) =>
            new(panel.Face, panel.Name, panel.Source, observed, observed > 0 ? 1000 * error : null, triangles, protectedCount, message);
    }

    private IEnumerable<(int X, int Y)> Cells(Vector2 a, Vector2 b, Vector2 c)
    {
        var lo = Vector2.Min(a, Vector2.Min(b, c)) * _scale;
        var hi = Vector2.Max(a, Vector2.Max(b, c)) * _scale;
        for (var y = (int)lo.Y; y <= (int)hi.Y; y++)
        for (var x = (int)lo.X; x <= (int)hi.X; x++)
            yield return (x, y);
    }

    private static (Vector2, Vector2, Vector2) Address(AutoMeshPart part, int i) =>
        (part.Uvs![part.Indices[i]], part.Uvs[part.Indices[i + 1]], part.Uvs[part.Indices[i + 2]]);

    private static bool Overlaps(Vector2 a, Vector2 b, Vector2 c, (Vector2 D, Vector2 E, Vector2 F) other)
    {
        var (d, e, f) = other;
        return Side(a, b, c, d, e, f) && Side(b, c, a, d, e, f) && Side(c, a, b, d, e, f)
            && Side(d, e, f, a, b, c) && Side(e, f, d, a, b, c) && Side(f, d, e, a, b, c);

        static bool Side(Vector2 a, Vector2 b, Vector2 interior, Vector2 d, Vector2 e, Vector2 f)
        {
            var sign = MathF.Sign(StudioModel.Cross(a, b, interior));
            return sign * StudioModel.Cross(a, b, d) > 0 || sign * StudioModel.Cross(a, b, e) > 0
                || sign * StudioModel.Cross(a, b, f) > 0;
        }
    }
}
