// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal static class ReizaWorkshopTemplate
{
    private const int MaxArchiveBytes = 128 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal static bool Supports(WorkshopVehicle vehicle) =>
        OperatingSystem.IsWindows() && vehicle.Game == "ams2"
        && Ams2Vehicle.Find(vehicle.Id) is { OfficialPsdHash: not null, OfficialGuideScene: not null };

    internal static async Task<(string Path, PsdTemplateResult Template)> PrepareAsync(WorkshopVehicle vehicle,
        string? knownPsd, string? archive = null, CancellationToken cancellationToken = default)
    {
        if (!Supports(vehicle) || Ams2Vehicle.Find(vehicle.Id) is not { } car)
            throw new InvalidDataException("Aucun gabarit Reiza vérifié n’est associé à ce véhicule.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var entry = car.Template + ".psd";
        var folder = Path.Combine(CandidatePaths.DataDirectory, "reiza-templates", car.OfficialPsdHash!);
        var cached = Path.Combine(folder, entry);
        try
        {
            if (archive == null)
            {
                if (knownPsd != null && await MatchesAsync(knownPsd, car, token))
                    return Prepare(knownPsd);
                if (await MatchesAsync(cached, car, token)) return Prepare(cached);
            }

            var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
            if (!File.Exists(tar))
                throw new IOException("Windows ne fournit pas tar.exe. Extrayez le PSD Reiza et importez-le depuis l’atelier.");

            Directory.CreateDirectory(folder);
            var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                if (archive == null)
                {
                    archive = Path.Combine(temporary, "template.rar");
                    var source = WorkshopCatalog.Download(vehicle)!;
                    using var response = await Http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, token);
                    response.EnsureSuccessStatusCode();
                    await using var stream = await response.Content.ReadAsStreamAsync(token);
                    await CopyAsync(stream, archive, MaxArchiveBytes, token);
                }
                if (!File.Exists(archive) || new FileInfo(archive).Length > MaxArchiveBytes)
                    throw new InvalidDataException("Choisissez une archive Reiza de 128 Mio maximum.");
                var extracted = Path.Combine(temporary, entry);
                await ExtractAsync(tar, Path.GetFullPath(archive), entry, extracted, token);
                if (!await MatchesAsync(extracted, car, token))
                    throw new InvalidDataException($"Le PSD extrait ne correspond pas au gabarit Reiza vérifié pour {car.Name}. "
                        + "Vérifiez le véhicule et la variante dans la source officielle.");
                token.ThrowIfCancellationRequested();
                if (!await MatchesAsync(cached, car, token))
                {
                    try { File.Move(extracted, cached, overwrite: true); }
                    catch (IOException)
                    {
                        if (!await MatchesAsync(cached, car, token)) throw;
                    }
                }
                return Prepare(cached);
            }
            finally { Directory.Delete(temporary, recursive: true); }
        }
        catch (HttpRequestException error)
        {
            throw new IOException("Téléchargement Reiza indisponible. Ouvrez la source officielle ou importez l’archive locale.", error);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("La récupération du gabarit a expiré. Réessayez ou importez l’archive Reiza locale.", error);
        }
        catch (Win32Exception error)
        {
            throw new IOException("Extraction Windows indisponible. Extrayez le PSD Reiza puis importez-le dans l’atelier.", error);
        }

        (string, PsdTemplateResult) Prepare(string path)
        {
            token.ThrowIfCancellationRequested();
            using var guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(guard)) != car.OfficialPsdHash)
                throw new InvalidDataException("Le PSD Reiza a changé pendant sa lecture.");
            return (path, NativeWorkshopPsd.Prepare(vehicle, path, car.OfficialGuideScene));
        }
    }

    private static async Task<bool> MatchesAsync(string path, Ams2Vehicle car, CancellationToken token)
    {
        if (!File.Exists(path)) return false;
        await using var stream = File.OpenRead(path);
        return stream.Length <= LayeredArtwork.MaxSourceBytes
            && Convert.ToHexString(await SHA256.HashDataAsync(stream, token)) == car.OfficialPsdHash;
    }

    private static async Task ExtractAsync(string tar, string archive, string entry, string destination, CancellationToken token)
    {
        var start = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-xOf", archive, "--", entry }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Impossible d’ouvrir l’archive Reiza.");
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
        try
        {
            await CopyAsync(process.StandardOutput.BaseStream, destination, LayeredArtwork.MaxSourceBytes, token);
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0)
                throw new InvalidDataException($"L’archive ne permet pas de lire {entry}. Téléchargez le gabarit de ce véhicule.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await errors;
        }
    }

    private static async Task CopyAsync(Stream source, string destination, long limit, CancellationToken token)
    {
        await using var output = File.Create(destination);
        var buffer = new byte[81920];
        long total = 0;
        int length;
        while ((length = await source.ReadAsync(buffer, token)) != 0)
        {
            total += length;
            if (total > limit) throw new InvalidDataException("La taille du gabarit Reiza dépasse la limite autorisée.");
            await output.WriteAsync(buffer.AsMemory(0, length), token);
        }
    }
}
