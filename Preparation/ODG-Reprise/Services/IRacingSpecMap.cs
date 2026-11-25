// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class IRacingSpecMap
{
    internal static IReadOnlyDictionary<string, byte[]> Read(string directory, LiveryProject project)
    {
        var filename = Filename(project);
        var metallic = LiveryTextures.ReadPng(Path.Combine(directory, "metallic.png"));
        var roughness = LiveryTextures.ReadPng(Path.Combine(directory, "roughness.png"));
        var maskPath = Path.Combine(directory, "mask-light.png");
        var mask = File.Exists(maskPath) ? LiveryTextures.ReadPng(maskPath) : null;
        return new Dictionary<string, byte[]>(StringComparer.Ordinal) { [filename] = Encode(project, metallic, roughness, mask) };
    }

    internal static string Filename(LiveryProject project)
    {
        if (project.CustomerId <= 0) throw new IOException("Renseignez l’identifiant pilote ou équipe iRacing.");
        return "car_spec_" + (project.IRacing?.Team == true ? "team_" : "")
            + project.CustomerId.ToString(CultureInfo.InvariantCulture) + ".tga";
    }

    internal static byte[] Encode(LiveryProject project, ImagePixels metallic, ImagePixels roughness, ImagePixels? mask)
    {
        var (width, height) = (project.Width, project.Height);
        if (width != height || width is not (1024 or 2048))
            throw new IOException("La carte spéculaire iRacing doit suivre le template en 1024 ou 2048 pixels carrés.");
        CheckDimensions(metallic, "metallic.png");
        CheckDimensions(roughness, "roughness.png");
        if (mask != null) CheckDimensions(mask, "mask-light.png");
        var pixels = new byte[width * height * 4];
        var metals = metallic.Rgba;
        var rough = roughness.Rgba;
        ReadOnlySpan<byte> reflection = mask != null ? mask.Rgba : [];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = Gray(metals, index, "metallic.png");
            pixels[index + 1] = Gray(rough, index, "roughness.png");
            pixels[index + 2] = 255;
            pixels[index + 3] = mask == null ? (byte)255 : Gray(reflection, index, "mask-light.png");
        }
        return LiveryTextures.Tga(width, height, pixels, rle: true, alpha: mask != null);

        void CheckDimensions(ImagePixels map, string name)
        {
            if (map.Width != width || map.Height != height)
                throw new IOException(name + " doit avoir les dimensions du template iRacing.");
        }
    }

    private static byte Gray(ReadOnlySpan<byte> pixels, int index, string name)
    {
        var value = pixels[index];
        if (pixels[index + 1] != value || pixels[index + 2] != value || pixels[index + 3] != 255)
            throw new IOException(name + " doit être en niveaux de gris opaques.");
        return value;
    }
}
