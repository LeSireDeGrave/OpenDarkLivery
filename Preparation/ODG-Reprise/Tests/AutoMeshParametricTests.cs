// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class AutoMeshParametricTests
{
    [Fact]
    public void LoftTrimsToTheTemplateAndRefinesCurvature()
    {
        var wire = new AutoMeshRasterWire(100, 100, [new(0, 0), new(90, 0), new(90, 50), new(40, 100), new(0, 100)],
            [new([0, 1, 2, 3, 4], [0, 1, 2, 0, 2, 3, 0, 3, 4], 0)], [], 0, 0, AutoMeshWireInk.Dark);
        var panel = Panel(0, 0, .30f);
        var surface = new AutoMeshParametricPanel(panel, wire);
        var mesh = surface.Tessellate(.0015f, CancellationToken.None);
        Assert.True(mesh.Indices.Length > wire.Faces[0].Triangles.Length);
        Assert.All(wire.Uvs(), address => Assert.Contains(address, mesh.Uvs!));
        Assert.All(mesh.Uvs!, address => Assert.True(address.X / .90f + address.Y <= 1.51f));
        Assert.InRange(MathF.Abs(surface.Sample(new(.5f, .5f)).MeanCurvature), .2f, 4);
        Assert.All(AutoMeshSurfaceIndex.Faces(mesh), triangle => Assert.True(float.IsFinite(triangle.Normal.LengthSquared())));
        Assert.Equal(0, AutoMeshFusion.Continuity([mesh]).NonManifoldEdges);
    }

    [Fact]
    public void ReversedSeamSharesPositionTangentAndSecondDerivative()
    {
        var wire = Quad();
        var left = Panel(0, 0, .28f);
        var right = Panel(1, 1, .41f).Join(PanelEdge.U0, left, PanelEdge.U1, reverse: true, PanelContinuity.Curvature);
        var a = new AutoMeshParametricPanel(left, wire);
        var b = new AutoMeshParametricPanel(right, wire);
        Assert.True(a.HasFullEdge(PanelEdge.U1));
        Assert.True(b.HasFullEdge(PanelEdge.U0));
        foreach (var t in new[] { 0f, .18f, .5f, .92f, 1f })
        {
            var x = a.Sample(new(1, 1 - t));
            var y = b.Sample(new(0, t));
            AssertNear(x.Point, y.Point);
            AssertNear(x.U, y.U);
            AssertNear(x.V, -y.V);
            AssertNear(x.UU, y.UU);
            AssertNear(x.VV, y.VV);
            AssertNear(x.UV, -y.UV);
        }
        var reflected = left.Mirror(1);
        Assert.Equal(-left.Controls[3].X, reflected.Controls[3].X);
        Assert.NotEqual(left.ReverseNormal, reflected.ReverseNormal);
    }

    [Fact]
    public void AssemblyKeepsObservedGeometryAndAddsOnlyUnobservedAddresses()
    {
        var token = CancellationToken.None;
        var target = new DenseTarget("lmu", "fixture", "guide", 100, 100);
        var wire = AutoMeshPanelTopology.Refine(Quad(), 12, token);
        var panel = Panel(0, 0, 0);
        var surface = new AutoMeshParametricPanel(panel, wire);
        Vector2[] uv = [new(0, 0), new(.125f, 0), new(0, .25f)];
        var observed = new AutoMeshPart("mesures", 0, uv.Select(p => surface.SampleUv(p).Point).ToArray(),
            Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(), uv, [0, 1, 2]);
        var report = new DenseReport(3, target, "fixture", "fixture", 2, 1, 0, 3, 3, 1, 1, 0, 0, 0, 0,
            null, 0, new(1, 1, 1), []);
        var fit = new DenseFit(observed, [], report, new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 1));
        var assembly = new AutoMeshParametricAssembly(fit, new(AutoMeshSurfaceIndex.Faces(observed)), null, token);
        var sample = surface.SampleUv(uv[1]);
        var (mesh, evidence) = assembly.Build(panel, wire, [(uv[1], sample.Point, sample.Normal)], [], token);
        Assert.NotNull(mesh);
        Assert.True(evidence.ProtectedTriangles > 0);
        Assert.True(evidence.AcceptedTriangles > 0);
        var panels = new AutoMeshWirePanelsResult(observed, null,
            new(1, 1, 0, 0, 0, 1, 1, 0, 0, 0, "fixture"), [(mesh, evidence)]);
        var (parts, _) = AutoMeshWirePanels.PaintedParts(fit, panels);
        Assert.Same(observed, parts[0]);
        Assert.Same(mesh, parts[1]);
        Assert.Null(assembly.Build(panel, wire, [(uv[1], sample.Point + Vector3.UnitZ, sample.Normal)], [], token).Mesh);
        var document = new ParametricConstruction(1, target, "wire", [panel]);
        var saved = JsonSerializer.Deserialize<ParametricConstruction>(JsonSerializer.Serialize(document))!;
        saved.Validate(target, "wire", wire);
        Assert.Throws<InvalidDataException>(() => saved.Validate(target, "other wire", wire));
    }

    private static ParametricPanel Panel(int face, float offset, float bow) =>
        new(face, "Panneau", "Géométrie analytique de test", Enumerable.Range(0, 16).Select(i =>
            new PanelControl(offset + (i % 4) / 3f, (i / 4) / 3f, i % 4 is 1 or 2 ? bow : 0)).ToArray());

    private static AutoMeshRasterWire Quad() => new(100, 100,
        [new(0, 0), new(50, 0), new(50, 100), new(0, 100), new(100, 0), new(100, 100)],
        [new([0, 1, 2, 3], [0, 1, 2, 0, 2, 3], 0), new([1, 4, 5, 2], [1, 4, 5, 1, 5, 2], 1)],
        [], 0, 0, AutoMeshWireInk.Dark);

    private static void AssertNear(Vector3 a, Vector3 b) => Assert.InRange(Vector3.Distance(a, b), 0, .00001f);
}
