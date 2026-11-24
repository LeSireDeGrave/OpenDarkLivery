// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Security.Cryptography;
using OpenDarkLivery.Candidate.Core;
using R = OpenDark.VectorCore.Raster.Contracts;
using S = OpenDark.VectorCore.Segmentation;

namespace OpenDarkLivery.Candidate.Services;

// Process-local qualification recipes. Never persisted as documentary or historical settings.
internal static class VectorCoreExperimentalProfiles
{
    internal const string Existing = "VC005B.Exact";
    internal const string MiniExact = "QP6.Mini.Exact";
    internal const string MiniAdvanced = "QP6.Mini.Advanced";
    internal static string? FromEnvironment() => Parse(Environment.GetEnvironmentVariable("ODG_EXPERIMENTAL_VECTORCORE"));
    internal static string? Parse(string? value) => value is Existing or MiniExact or MiniAdvanced ? value : null;
    internal static bool IsMini(string profile) => profile is MiniExact or MiniAdvanced;
    internal static VectorCoreAdapterOptions Options(string profile, int colors = 32)
    {
        if (profile == Existing) return new()
        {
            Segmentation = new(maxSourceColors: colors, maxWorkingColors: colors, maxEstimatedBytes: 64L << 20),
            Topology = new(splitVertexContacts: true, maxEstimatedBytes: 64L << 20)
        };
        if (!IsMini(profile)) throw new ArgumentException("Unknown experimental profile.", nameof(profile));
        return new()
        {
            Admission = new(maxPixels: 4_071_041, maxEstimatedBytes: 256L << 20),
            Segmentation = new(mode: S.SegmentationMode.ImposedPalette,
                palette: new R.Rgba32[] { new(0,0,0,255), new(227,61,122,255), new(243,175,189,255), new(254,229,206,255), new(255,255,255,255) },
                partialAlpha: S.PartialAlphaPolicy.BinaryCoverageThreshold, binaryAlphaThreshold: 128,
                antialiasNeighbourRadius: 2, mixtureResidualSquared: 9, maxPixels: 4_071_041, maxEstimatedBytes: 128L << 20),
            Topology = new(maxPixels: 4_071_041, splitVertexContacts: true, maxEstimatedBytes: 128L << 20),
            ConservativeFitting = profile == MiniExact ? new(0, maxEstimatedBytes: 64L << 20) : null,
            AdvancedFitting = profile == MiniAdvanced ? new(.9, maxCertificationSteps: 32_000_000,
                maxEstimatedBytes: 384L << 20, distanceProofSubdivisionDepth: 8) : null,
            MaximumProjectionBytes = 48L << 20
        };
    }
    internal static void ValidateSource(string profile, ImageShape image)
    {
        if (!IsMini(profile)) return;
        if (image.Pixels.Width != 1417 || image.Pixels.Height != 2873)
            throw new VectorizationException("QP6 mini : dimensions source 1417 × 2873 requises. Ce profil qualifié n'accepte que l'original mini sRGB, sans redimensionnement des pixels.");
        if (image.Clip != null)
            throw new VectorizationException("QP6 mini : image découpée non admise. Réimportez l'original intégral ou choisissez le moteur historique.");
        if (image.Adjustments != ImageAdjustments.Neutral || image.VisualStyle.Opacity != 1)
            throw new VectorizationException("QP6 mini : réglages d'image neutres et opacité 100 % requis. Choisissez explicitement une image compatible ou le moteur historique.");
        if (Convert.ToHexString(SHA256.HashData(image.Pixels.Rgba)) != "26BB9C6686FEBDFF775B5162847791FF1E31B2A27C71E381282C615BE84E20DD")
            throw new VectorizationException("QP6 mini : les pixels ne correspondent pas à l'original sRGB qualifié. Une autre image, un rééchantillonnage ou une autre normalisation ne sont pas admis par ce profil ; aucun repli historique.");
    }
}
