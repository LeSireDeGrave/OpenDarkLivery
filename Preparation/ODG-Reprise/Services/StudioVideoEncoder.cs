// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal enum StudioVideoFormat { Mp4, WebM, PngSequence }
internal sealed record StudioVideoSettings(StudioVideoFormat Format, int Width, int Height, double Fps, int Quality)
{
    internal void Validate()
    {
        _ = ShowroomQuality.PhotoCost(Width, Height, false);
        if (!double.IsFinite(Fps) || Fps <= 0) throw new InvalidOperationException("La cadence doit être positive.");
        if (Format is StudioVideoFormat.Mp4 or StudioVideoFormat.WebM)
        {
            if ((Width & 1) != 0 || (Height & 1) != 0)
                throw new InvalidOperationException("La vidéo YUV 4:2:0 exige des dimensions paires. La séquence PNG accepte les dimensions impaires.");
            var max = Format == StudioVideoFormat.Mp4 ? 51 : 63;
            if (Quality < 0 || Quality > max) throw new InvalidOperationException($"Le codec accepte un CRF de 0 à {max}.");
        }
    }
}

internal static class StudioVideoEncoder
{
    internal static string? FindExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var configured = Environment.GetEnvironmentVariable("ODL_FFMPEG");
        if (configured != null && File.Exists(configured)) return Path.GetFullPath(configured);
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory.Trim('"'), name)).FirstOrDefault(File.Exists);
    }

    internal static async Task Export(string destination, StudioVideoSettings settings, double duration, string? ffmpeg,
        Func<double, CancellationToken, Task<byte[]>> frame, Action<long, long> progress, CancellationToken token)
    {
        settings.Validate();
        var count = StudioPresentation.Frames(duration, settings.Fps);
        if (settings.Format == StudioVideoFormat.PngSequence)
        {
            Directory.CreateDirectory(destination);
            var digits = Math.Max(4, count.ToString(CultureInfo.InvariantCulture).Length);
            for (long i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                var name = $"image-{(i + 1).ToString("D" + digits, CultureInfo.InvariantCulture)}.png";
                var bytes = await frame(i / settings.Fps, token);
                await WriteImage(Path.Combine(destination, name), bytes, overwrite: false, token);
                progress(i + 1, count);
            }
            return;
        }

        if (ffmpeg == null || !File.Exists(ffmpeg))
            throw new InvalidOperationException("Sélectionnez un exécutable FFmpeg compatible ou exportez une séquence PNG.");
        var h264 = settings.Format == StudioVideoFormat.Mp4;
        var codec = h264 ? "libx264" : "libvpx-vp9";
        await RequireEncoder(ffmpeg, codec, token);
        var extension = h264 ? ".mp4" : ".webm";
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        var temp = Path.Combine(directory, ".odl-" + Guid.NewGuid().ToString("N") + extension);
        var fps = settings.Fps.ToString("R", CultureInfo.InvariantCulture);
        var info = Create(ffmpeg, "-hide_banner", "-nostats", "-loglevel", "error", "-f", "image2pipe", "-framerate", fps,
            "-c:v", "png", "-i", "pipe:0", "-an", "-c:v", codec, "-crf", settings.Quality.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p");
        if (h264) { info.ArgumentList.Add("-movflags"); info.ArgumentList.Add("+faststart"); }
        else { info.ArgumentList.Add("-b:v"); info.ArgumentList.Add("0"); }
        info.ArgumentList.Add(temp);
        info.RedirectStandardInput = true;
        try
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpeg n’a pas démarré.");
            var errors = process.StandardError.ReadToEndAsync();
            try
            {
                for (long i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var png = await frame(i / settings.Fps, token);
                    await process.StandardInput.BaseStream.WriteAsync(png, token);
                    progress(i + 1, count);
                }
                process.StandardInput.Close();
                await process.WaitForExitAsync(token);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"FFmpeg ({codec}) · " + (await errors).Trim());
                token.ThrowIfCancellationRequested();
                File.Move(temp, destination, overwrite: true);
            }
            catch (IOException) when (!token.IsCancellationRequested)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                throw new InvalidOperationException($"Le flux FFmpeg ({codec}) s’est interrompu · " + (await errors).Trim());
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static async Task WriteImage(string path, byte[] bytes, bool overwrite, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ".odl-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static async Task RequireEncoder(string path, string codec, CancellationToken token)
    {
        var info = Create(path, "-hide_banner", "-encoders");
        info.RedirectStandardOutput = true;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Impossible de vérifier FFmpeg.");
        var listing = process.StandardOutput.ReadToEndAsync(token);
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            var output = await listing;
            var failure = await errors;
            if (process.ExitCode != 0 || !output.Split((char)10).Any(line =>
                line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault() == codec))
                throw new InvalidOperationException($"L’encodeur {codec} est indisponible dans ce FFmpeg. {failure.Trim()}");
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }

    private static ProcessStartInfo Create(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }
}
