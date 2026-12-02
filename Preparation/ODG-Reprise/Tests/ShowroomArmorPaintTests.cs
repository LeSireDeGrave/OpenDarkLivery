// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using SkiaSharp;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class ShowroomArmorPaintTests
{
    [Fact]
    public void ConstantRadianceRemainsConstantAtEveryRoughnessAndNormal()
    {
        var expected = new Vector3(.3f, .7f, 1.4f);
        var light = new ShowroomEnvironmentLight(new(7, 3, Enumerable.Repeat(expected, 21).ToArray()));
        foreach (var normal in new[] { Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, -Vector3.UnitY })
        {
            Assert.InRange(Vector3.Distance(expected, light.Irradiance(normal)), 0, .0001f);
            Assert.InRange(Vector3.Distance(expected, light.Reflection(normal, .73f)), 0, .0001f);
        }
    }

    [Fact]
    public void ColoredHemisphereAndRoughnessControlDifferentPartsOfTheLighting()
    {
        var pixels = new Vector3[64 * 32];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = i / 64 < 16 ? new(.8f, .1f, 0) : new(0, .1f, .5f);
        for (var y = 14; y < 18; y++)
        for (var x = 30; x < 34; x++)
            pixels[y * 64 + x] = new(12, 12, 12);
        var light = new ShowroomEnvironmentLight(new(64, 32, pixels));
        Assert.True(light.Irradiance(Vector3.UnitY).X > light.Irradiance(Vector3.UnitY).Z);
        Assert.True(light.Irradiance(-Vector3.UnitY).Z > light.Irradiance(-Vector3.UnitY).X);
        Assert.True(light.Reflection(-Vector3.UnitZ, 0).Y > 8);
        Assert.True(light.Reflection(-Vector3.UnitZ, 1).Y < 3);
    }

    [Fact]
    public void ProjectedBrushPortsTheCubicFalloffWithoutChangingTextureBrush()
    {
        var ink = VectorColor.Parse("#FFFFFF");
        var brush = new RasterBrush(4, Hardness: 0, Opacity: 1, Flow: 1, Spacing: .2, Scatter: 1, Density: 10, Pressure: true);
        var projected = new RasterPaintStroke(8, 8, new System.Collections.Generic.Dictionary<PaintTile, ImageShape>(),
            null, RasterTool.Brush, brush, ink, (_, _) =>
            [(3, 3, new SKPoint(3.5f, 3.5f)), (4, 3, new SKPoint(4.5f, 3.5f)), (5, 3, new SKPoint(5.5f, 3.5f))]);
        var atlas = new RasterPaintStroke(8, 8, new System.Collections.Generic.Dictionary<PaintTile, ImageShape>(),
            null, RasterTool.Brush, brush, ink);
        var center = new SKPoint(3.5f, 3.5f);
        projected.Move(center, 1);
        atlas.Move(center, 1);
        Assert.Equal(255, projected.Sample(3, 3).A);
        Assert.Equal(165, projected.Sample(4, 3).A);
        Assert.Equal(27, projected.Sample(5, 3).A);
        Assert.Equal(153, atlas.Sample(4, 3).A);
        Assert.Equal(51, atlas.Sample(5, 3).A);
    }
}
