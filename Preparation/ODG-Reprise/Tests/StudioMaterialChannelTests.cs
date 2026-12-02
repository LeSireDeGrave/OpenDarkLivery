// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using Xunit;

namespace OpenDarkLivery.Candidate.Tests;

public sealed class StudioMaterialChannelTests
{
    [Fact]
    public void BakesIndependentChannelsIntoStandardGltfTextures()
    {
        var panel = new AutoMeshPart("Peinture", 0, [Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [0,1,2]);
        var model = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([panel]));
        var artwork = Enumerable.Repeat(new byte[] { 146, 98, 32, 255 }, 16).SelectMany(p => p).ToArray();
        var metal = Enumerable.Repeat(new byte[] { 192, 192, 192, 255 }, 16).SelectMany(p => p).ToArray();
        var input = new StudioChannelPaint(4, 4,
            new Dictionary<StudioPaintChannel, ImagePixels> { [StudioPaintChannel.Metallic] = ImagePixels.FromRgba(4, 4, metal) },
            new Dictionary<StudioPaintChannel, StudioChannelNode>
            {
                [StudioPaintChannel.Roughness] = new(StudioPaintChannel.Roughness, StudioProceduralSource.Checker, .1, .9, 2),
                [StudioPaintChannel.Clearcoat] = new(StudioPaintChannel.Clearcoat, StudioProceduralSource.Constant, .6, .6, 1),
                [StudioPaintChannel.ClearcoatRoughness] = new(StudioPaintChannel.ClearcoatRoughness, StudioProceduralSource.Constant, .25, .25, 1),
                [StudioPaintChannel.Alpha] = new(StudioPaintChannel.Alpha, StudioProceduralSource.Constant, .8, .8, 1)
            });
        var baked = StudioMaterialBaking.Bake(artwork, 4, 4, 0, 0, model, input);
        var result = StudioModel.ReadAdaptation(model.Export("pbr.glb", [baked])["pbr.glb"]);
        var material = result.Materials.Last();
        Assert.Equal("BLEND", material.Alpha);
        var packed = result.PreviewImage(material.Pbr!.MetalRoughness!.Image)!;
        Assert.InRange(packed.Rgba[1], 25, 26);
        Assert.InRange(packed.Rgba[9], 229, 230);
        Assert.Equal(192, packed.Rgba[2]);
        var coat = result.PreviewImage(material.Pbr.Coat!.Image)!;
        Assert.Equal(153, coat.Rgba[0]);
        Assert.Equal(64, coat.Rgba[1]);
        Assert.Equal(material.Pbr.Coat.Image, material.Pbr.CoatRoughness!.Image);
        Assert.Equal(204, result.PreviewImage(material.Image!.Value)!.Rgba[3]);
        Assert.Equal(255, artwork[3]);
    }
}
