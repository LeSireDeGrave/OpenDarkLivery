// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal static class VehicleModelDownload
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal static async Task<WorkshopAsset> GetAsync(string url, string sha256, string licence, CancellationToken cancellation,
        string? downloadDirectory = null, HttpClient? transport = null)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("Indiquez le lien HTTPS direct du GLB autorisé.");
        var digest = sha256.Trim().ToUpperInvariant();
        if (digest.Length != 64 || !digest.All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(licence))
            throw new InvalidDataException("Renseignez l’empreinte SHA‑256 et la licence ou l’autorisation du modèle.");
        var folder = downloadDirectory ?? Path.Combine(CandidatePaths.DataDirectory, "vehicle-downloads");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, digest + ".glb");
        var provenance = licence.Trim() + " · " + uri.GetLeftPart(UriPartial.Path);
        if (File.Exists(target) && WorkshopAsset.Read(target, provenance).Sha256 == digest)
        {
            StudioModel.VerifySelfContainedGlb(target);
            return new(target, digest, provenance);
        }
        var pending = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".glb");
        try
        {
            using var response = await (transport ?? Client).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if ((int)response.StatusCode is >= 300 and < 400)
                throw new HttpRequestException("Le serveur redirige la requête. Utilisez l’adresse HTTPS finale du fichier.");
            response.EnsureSuccessStatusCode();
            await using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                await response.Content.CopyToAsync(stream, cancellation);
            await using (var stream = File.OpenRead(pending))
                if (!SHA256.HashData(stream).AsSpan().SequenceEqual(Convert.FromHexString(digest)))
                    throw new InvalidDataException("Le GLB téléchargé ne correspond pas à l’empreinte autorisée.");
            StudioModel.VerifySelfContainedGlb(pending);
            cancellation.ThrowIfCancellationRequested();
            File.Move(pending, target, overwrite: true);
            return new(target, digest, provenance);
        }
        finally { File.Delete(pending); }
    }
}
