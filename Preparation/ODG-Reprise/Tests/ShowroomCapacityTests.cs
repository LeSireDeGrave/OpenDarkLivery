// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class ShowroomCapacityTests
{
    [Fact]
    public void RenderQualityUsesRequestedDensityAndNativeTexturesUntilMemoryConstrainsThem()
    {
        const long available = 2L << 30;
        var quality = new ShowroomQuality(Automatic: false, RenderPercent: 100, NativeTextures: true);
        Assert.Equal(new PixelSize(5120, 2880), quality.Frame(new Size(2560, 1440),
            2, false, 120, available, 0, out var reduced));
        Assert.False(reduced);
        Assert.Equal(new PixelSize(8192, 4096), quality.Texture(8192, 4096, new Size(800, 600), 1, available, out reduced));
        Assert.False(reduced);
        var adapted = quality.Frame(new Size(2560, 1440), 2, false, 120, 32L << 20, 0, out reduced);
        Assert.True(reduced);
        Assert.InRange((long)adapted.Width * adapted.Height * 28, 1, 32L << 20);
        Assert.InRange(Math.Abs(adapted.Width / (double)adapted.Height - 16d / 9), 0, .01);
        var automatic = new ShowroomQuality();
        Assert.True(automatic.Frame(new(2560, 1440), 2, true, 250, available, 0, out _).Width < 5120);
    }

    [Fact]
    public void PhotoUsesResourceAndCodecLimitsAndImportedTextureKeepsItsDimensions()
    {
        Assert.True(ShowroomQuality.PhotoCost(8000, 2100, false) > 400_000_000);
        Assert.Throws<InvalidOperationException>(() => ShowroomQuality.PhotoCost(65501, 1, true));
        var rgba = new byte[5000 * 8 * 4];
        var png = LiveryTextures.EncodePng(5000, 8, rgba);
        var decoded = new ModelImage("image/png", png).Decode();
        Assert.Equal((5000, 8), (decoded.Width, decoded.Height));
        using var limited = RasterMemoryBudget.UseBudget(() => 32L << 20);
        Assert.Throws<RasterImportException>(() => RasterMemoryBudget.Ensure(ShowroomQuality.PhotoCost(8000, 2100, false), 8000, 2100));
    }

    [Fact]
    public void SixEditableAtlasesAndThreeHundredLayersRoundTrip()
    {
        var fixture = TestOutput.WorkDirectory("showroom-capacity");
        var path = Path.Combine(fixture, "multi.obj");
        File.WriteAllText(Path.Combine(fixture, "six.mtl"), string.Join("\n", Enumerable.Range(1, 6)
            .Select(i => $"newmtl Surface{i}\nKd 0.3 0.4 0.5")));
        File.WriteAllText(path, "mtllib six.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 0 1\n" +
            string.Join("\n", Enumerable.Range(1, 6).Select(i => $"o Part{i}\nusemtl Surface{i}\nf 1/1 2/2 3/3")));
        var source = StudioModel.Read(path);
        var documents = Enumerable.Range(0, 6).Select(i =>
        {
            var mesh = source.Mesh(0, i);
            return MainWindow.BuildStudioModelDocument(mesh, new("multi.obj", mesh.Sha256, true, 0, i), i == 0 ? 5000 : 64, 64);
        }).ToArray();
        var active = documents[0];
        while (active.Layers.Count < 300) active.AddLayer(new Layer($"Calque {active.Layers.Count}"));
        active.StudioAtlases = new(Guid.NewGuid(), documents.Skip(1).Select(other => StudioAtlas.Capture(other, Guid.NewGuid(), null)).ToArray());
        using var stream = new MemoryStream();
        OdlArchive.Write(stream, OdlGraphMapper.Capture(active));
        var restored = OdlArchive.Read(stream).Document;
        Assert.Equal(300, restored.Layers.Count);
        Assert.Equal((5000, 64), (restored.Livery!.Width, restored.Livery.Height));
        Assert.Equal(5, restored.StudioAtlases!.Others.Length);
        foreach (var atlas in restored.StudioAtlases.Others)
            Assert.Equal(atlas.Model, atlas.Open().Livery!.Model);
    }
}
