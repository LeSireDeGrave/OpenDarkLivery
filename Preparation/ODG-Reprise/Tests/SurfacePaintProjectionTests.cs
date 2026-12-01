// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class SurfacePaintProjectionTests
{
    [Fact]
    public void FootprintCrossesSeparatedUvIslandsAndRejectsOccludedGeometry()
    {
        var mesh = new LiveryObjMesh(
            [new(-1, -1, 0), new(1, -1, 0), new(-1, 1, 0), new(1, 1, 0), new(-1, -1, .2f), new(1, -1, .2f), new(-1, 1, .2f)],
            [new(0, 0), new(.25f, 0), new(0, 1), new(.75f, 0), new(1, 1), new(.75f, 1), new(.35f, 0), new(.65f, 0), new(.35f, 1)],
            [new(new(0, 0), new(1, 1), new(2, 2), "capot"),
             new(new(1, 3), new(3, 4), new(2, 5), "aile"),
             new(new(4, 6), new(5, 7), new(6, 8), "dessous")],
            [0, 1, 2], "synthetic");
        var camera = new LiveryCamera(0, 0, 2, Vector2.Zero, Orthographic: true);
        var visibility = new WorkshopRayTree(mesh, default);
        var surface = new SurfacePaintProjection(mesh, camera, 100, 100);
        var footprint = surface.Pixels(new SKRect(43, 43, 57, 57), 128, 128, index =>
        {
            var face = mesh.Faces[index];
            return (mesh.Uvs[face.A.Uv], mesh.Uvs[face.B.Uv], mesh.Uvs[face.C.Uv]);
        }, point =>
        {
            var ray = WorkshopSurfacePicking.Ray(mesh, camera, 100, 100, point.X, point.Y);
            return visibility.At(ray.Origin, ray.Direction);
        }).ToArray();
        Assert.Contains(footprint, p => p.X < 32);
        Assert.Contains(footprint, p => p.X >= 96);
        Assert.DoesNotContain(footprint, p => p.X is >= 32 and < 96);
        Assert.All(footprint, p => Assert.InRange(p.Screen.X, 43, 57));
    }
}
