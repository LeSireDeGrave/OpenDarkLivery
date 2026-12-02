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
    public void GlassKeepsFrontTransparencyAndReflectsAtGrazingIncidence()
    {
        Assert.Equal(.32f,ShowroomScene.GlassOpacity(-Vector3.UnitZ,true));
        Assert.InRange(ShowroomScene.GlassOpacity(Vector3.UnitX,true),.91f,.93f);
        Assert.Equal(.32f,ShowroomScene.GlassOpacity(Vector3.UnitX,false));
    }

    [Fact]
    public void MaskLevelsRemapConnectedValuesForMultipleChannels()
    {
        var input = new StudioGraphNode(Guid.NewGuid(),StudioNodeKind.Checker,.25,.5,2);
        var levels = new StudioGraphNode(Guid.NewGuid(),StudioNodeKind.Levels,.25,.75,A:input.Id);
        var graph = new StudioMaterialGraph([levels,input], [new(StudioPaintChannel.Roughness,levels.Id),
            new(StudioPaintChannel.Clearcoat,levels.Id)]);
        var sampler = new StudioGraphSampler(graph);
        Assert.Equal(0f,sampler.Sample(StudioPaintChannel.Roughness,.1,.1));
        Assert.Equal(.5f,sampler.Sample(StudioPaintChannel.Clearcoat,.6,.1));
        Assert.Throws<System.IO.InvalidDataException>(() => new StudioGraphSampler(graph with
        {
            Nodes = [levels with { High = levels.Low },input]
        }));
    }

    [Fact]
    public void ClearcoatRespondsToIncidenceAndToTheColorOfItsLight()
    {
        var studio = new ShowroomScene(Fill:0,KeyColor:new Vector3(1,.17f,.08f));
        var normal = Vector3.UnitZ;
        var view = Vector3.Normalize(new Vector3(1,0,.2f));
        var light = new Vector3(-view.X,0,view.Z);
        var grazing = Film(view,light,studio,1) - Film(view,light,studio,0);
        var frontal = Film(normal,normal,studio,1) - Film(normal,normal,studio,0);
        Assert.True(grazing.X > frontal.X * 2);
        Assert.True(grazing.X > 5*grazing.Y);
        Assert.Equal(Film(view,light,studio with { Reflections = false },0),
            Film(view,light,studio with { Reflections = false },1));
        Assert.True(float.IsFinite(Film(normal,-normal,studio,1).LengthSquared()));

        static Vector3 Film(Vector3 view,Vector3 light,ShowroomScene scene,float coat) =>
            scene.Shade(Vector3.Zero,Vector3.UnitZ,view,light,Vector3.UnitY,0,.92f,1,default,coat,coatRoughness:.18f);
    }

    [Fact]
    public void ConnectedGraphBakesMultipleChannelsAndRejectsCycles()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var mask = Guid.NewGuid();
        var blend = Guid.NewGuid();
        var invert = Guid.NewGuid();
        var graph = new StudioMaterialGraph(
            [new(invert, StudioNodeKind.Invert, A: blend), new(blend, StudioNodeKind.Blend, A: a, B: b, Mask: mask),
                new(a, StudioNodeKind.Constant, .2), new(b, StudioNodeKind.Constant, .8), new(mask, StudioNodeKind.Checker, Scale: 2)],
            [new(StudioPaintChannel.Roughness, blend), new(StudioPaintChannel.Clearcoat, invert)]);
        var sampler = new StudioGraphSampler(graph);
        Assert.Equal(.2f, sampler.Sample(StudioPaintChannel.Roughness, .1, .1));
        Assert.Equal(.8f, sampler.Sample(StudioPaintChannel.Roughness, .7, .1));
        Assert.Equal(.2f, sampler.Sample(StudioPaintChannel.Clearcoat, .7, .1));
        Assert.Null(sampler.Sample(StudioPaintChannel.Alpha, .7, .1));
        var cycle = graph with { Nodes = graph.Nodes.Select(n => n.Id == blend ? n with { B = invert } : n).ToArray() };
        Assert.Throws<System.IO.InvalidDataException>(() => new StudioGraphSampler(cycle));

        var part = new AutoMeshPart("Peinture", 0, [Vector3.Zero, Vector3.UnitX, Vector3.UnitY],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [0,1,2]);
        var source = StudioModel.ReadAdaptation(StudioModel.WriteAutoMesh([part]));
        var artwork = Enumerable.Repeat(new byte[] { 146, 98, 32, 255 }, 16).SelectMany(p => p).ToArray();
        var input = new StudioChannelPaint(4, 4, new Dictionary<StudioPaintChannel, ImagePixels>(),
            new Dictionary<StudioPaintChannel, StudioChannelNode>(), graph);
        var baked = StudioMaterialBaking.Bake(artwork, 4, 4, 0, 0, source, input);
        var result = StudioModel.ReadAdaptation(source.Export("pbr.glb", [baked])["pbr.glb"]);
        var material = result.Materials.Last();
        var roughness = result.PreviewImage(material.Pbr!.MetalRoughness!.Image)!;
        var coat = result.PreviewImage(material.Pbr.Coat!.Image)!;
        Assert.Equal(51, roughness.Rgba[1]);
        Assert.Equal(204, roughness.Rgba[9]);
        Assert.Equal(204, coat.Rgba[0]);
        Assert.Equal(51, coat.Rgba[8]);
    }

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
