// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record StudioMaterialMaps(byte[]? MetalRoughness, byte[]? Normal, byte[]? Occlusion, byte[]? Clearcoat, bool Alpha);

internal sealed record StudioChannelPaint(int Width, int Height, IReadOnlyDictionary<StudioPaintChannel, ImagePixels> Layers,
    IReadOnlyDictionary<StudioPaintChannel, StudioChannelNode> Nodes, StudioMaterialGraph? Graph = null)
{
    internal bool Has(StudioPaintChannel channel) => Layers.ContainsKey(channel) || Nodes.ContainsKey(channel)
        || Graph?.Outputs.Any(output => output.Channel == channel) == true;
}

internal static class StudioMaterialBaking
{
    internal static string Name(StudioPaintChannel channel) => channel switch
    {
        StudioPaintChannel.Metallic => "Métallicité",
        StudioPaintChannel.Roughness => "Rugosité",
        StudioPaintChannel.Normal => "Normales",
        StudioPaintChannel.Clearcoat => "Vernis",
        StudioPaintChannel.ClearcoatRoughness => "Rugosité du vernis",
        StudioPaintChannel.Occlusion => "Occlusion ambiante",
        StudioPaintChannel.Alpha => "Transparence",
        _ => channel.ToString()
    };

    internal static ModelPaint Bake(byte[] color, int width, int height, int uv, int? selected, StudioModel model, StudioChannelPaint? paint)
    {
        var artwork = paint?.Has(StudioPaintChannel.Alpha) == true ? (byte[])color.Clone() : color;
        if (paint == null) return new(uv, selected, LiveryTextures.EncodePng(width, height, artwork));
        if (selected is not >= 0)
            throw new System.IO.InvalidDataException("Choisissez le matériau glTF dont les canaux PBR doivent recevoir les textures.");
        var value = model.Material(selected.Value);
        var pbr = value.Pbr;
        var sourceImages = new Dictionary<int, ImagePixels?>();
        var graph = paint.Graph is { Outputs.Length: > 0 } ? new StudioGraphSampler(paint.Graph) : null;
        var withMetal = paint.Has(StudioPaintChannel.Metallic) || paint.Has(StudioPaintChannel.Roughness);
        var withCoat = paint.Has(StudioPaintChannel.Clearcoat) || paint.Has(StudioPaintChannel.ClearcoatRoughness);
        var withAlpha = paint.Has(StudioPaintChannel.Alpha);
        using var budget = RasterMemoryBudget.Reserve(checked((long)width * height * 8));
        if (withAlpha)
            for (var i = 0; i < artwork.Length / 4; i++)
                artwork[4 * i + 3] = Byte(Sample(StudioPaintChannel.Alpha, i, 0, artwork[4 * i + 3] / 255f));
        return new(uv, selected, LiveryTextures.EncodePng(width, height, artwork), new(
            withMetal ? Pack(i => new(1, Sample(StudioPaintChannel.Roughness, i, 0, Source(pbr?.MetalRoughness, i, 1, value.Roughness)),
                Sample(StudioPaintChannel.Metallic, i, 0, Source(pbr?.MetalRoughness, i, 2, value.Metallic)))) : null,
            paint.Has(StudioPaintChannel.Normal) ? Pack(i => new(Sample(StudioPaintChannel.Normal, i, 0, Texel(pbr?.Normal, i, 0, .5f)),
                Sample(StudioPaintChannel.Normal, i, 1, Texel(pbr?.Normal, i, 1, .5f)),
                Sample(StudioPaintChannel.Normal, i, 2, Texel(pbr?.Normal, i, 2, 1)))) : null,
            paint.Has(StudioPaintChannel.Occlusion) ? Pack(i => new(Sample(StudioPaintChannel.Occlusion, i, 0,
                float.Lerp(1, Texel(pbr?.Occlusion, i, 0, 1), pbr?.Occlusion?.Strength ?? 1)), 1, 1)) : null,
            withCoat ? Pack(i => new(Sample(StudioPaintChannel.Clearcoat, i, 0, Source(pbr?.Coat, i, 0, pbr?.Clearcoat ?? 0)),
                Sample(StudioPaintChannel.ClearcoatRoughness, i, 0, Source(pbr?.CoatRoughness, i, 1, pbr?.ClearcoatRoughness ?? 0)), 1)) : null,
            withAlpha));

        float Sample(StudioPaintChannel channel, int i, int component, float background)
        {
            if (graph?.Has(channel) == true)
            {
                var uGraph = (i % width + .5d) / width;
                var vGraph = (i / width + .5d) / height;
                var graphValue = graph.Sample(channel,uGraph,vGraph)!.Value;
                background = graphValue;
                if (channel == StudioPaintChannel.Normal)
                    background = component == 2 ? 1 : .5f + .5f * (graphValue
                        - (graph.Sample(channel, Math.Min(1, uGraph + (component == 0 ? 1d / width : 0)),
                            Math.Min(1, vGraph + (component == 1 ? 1d / height : 0))) ?? graphValue));
            }
            else if (paint.Nodes.TryGetValue(channel, out var node))
            {
                var (x, y) = (node.Scale * (i % width + .5d) / width, node.Scale * (i / width + .5d) / height);
                var u = Math.Floor(x);
                var v = Math.Floor(y);
                var factor = node.Source switch
                {
                    StudioProceduralSource.Checker => (u + v) % 2 < 1 ? 0d : 1d,
                    StudioProceduralSource.Carbon => (u - v + 4 * Math.Ceiling(v / 4)) % 4 < 2
                        ? .5d + .45d * Math.Cos(Math.Tau * (x - u))
                        : .5d - .45d * Math.Cos(Math.Tau * (y - v)),
                    _ => 0d
                };
                background = (float)double.Lerp(node.Low, node.High, factor);
                if (channel == StudioPaintChannel.Normal)
                    background = component == 2 ? 1 : .5f + .3f * (background - .5f);
            }
            if (!paint.Layers.TryGetValue(channel, out var image)) return background;
            var data = image.Rgba.Slice(i * 4, 4);
            var ink = channel == StudioPaintChannel.Normal ? data[component] : (54 * data[0] + 183 * data[1] + 19 * data[2]) / 256f;
            return float.Lerp(background, ink / 255f, data[3] / 255f);
        }

        float Source(ModelPbrMap? map, int i, int component, float factor)
            => factor == 0 ? 0 : factor * Texel(map, i, component, 1);

        float Texel(ModelPbrMap? map, int i, int component, float fallback)
        {
            if (map == null) return fallback;
            if (map.Uv != uv)
                throw new System.IO.InvalidDataException("La carte PBR d’origine utilise un autre atlas. Choisissez son canal UV dans le Studio.");
            if (!sourceImages.TryGetValue(map.Image, out var pixels))
                sourceImages.Add(map.Image, pixels = model.PreviewImage(map.Image));
            if (pixels == null) return fallback;
            var coordinate = map.Placement.Map(new((i % width + .5f) / width, (i / width + .5f) / height));
            var x = Math.Clamp((int)(coordinate.X * pixels.Width), 0, pixels.Width - 1);
            var y = Math.Clamp((int)(coordinate.Y * pixels.Height), 0, pixels.Height - 1);
            return pixels.Rgba[(y * pixels.Width + x) * 4 + component] / 255f;
        }

        byte[] Pack(Func<int, Vector3> sampler)
        {
            var pixels = new byte[checked(width * height * 4)];
            for (var i = 0; i < pixels.Length / 4; i++)
            {
                var c = sampler(i);
                var j = 4 * i;
                pixels[j] = Byte(c.X); pixels[j + 1] = Byte(c.Y); pixels[j + 2] = Byte(c.Z); pixels[j + 3] = 255;
            }
            return LiveryTextures.EncodePng(width, height, pixels);
        }
    }

    private static byte Byte(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);
}
