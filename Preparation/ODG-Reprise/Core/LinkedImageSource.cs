// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Runtime.CompilerServices;

namespace OpenDarkLivery.Candidate.Core;

public enum ImageSampling { Default, Smooth, Pixelated }

/// <summary>Documentary reference only. Decoded pixels never enter this record.</summary>
public sealed record LinkedImageSource(string Path, bool Relative, int PixelWidth, int PixelHeight,
    double DpiX, double DpiY, string ContentKey)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Path) || Path.Length > 4096 || Path.Any(char.IsControl) ||
            PixelWidth <= 0 || PixelHeight <= 0 || (long)PixelWidth * PixelHeight * 4 > ImagePixels.MaxPixelBytes ||
            !double.IsFinite(DpiX) || DpiX <= 0 || !double.IsFinite(DpiY) || DpiY <= 0 ||
            ContentKey is null || ContentKey.Length != 64 || ContentKey.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("Référence image liée invalide.");
    }
    internal static LinkedImageSource Create(string path, ImagePixels p) =>
        new(System.IO.Path.GetFullPath(path), false, p.Width, p.Height, p.DpiX, p.DpiY, p.ContentKey);
}

/// <summary>No network access. Untrusted projects can resolve only files beneath their own directory.</summary>
internal static class ImageLinkResolver
{
    private sealed record Stamp(string Path,long Length,long Write,DocumentFormat Format);
    private static readonly ConditionalWeakTable<ImagePixels,Stamp> DecodedSources=new();
    internal static void RecordDecoded(string path,ImagePixels pixels,long length,long write,DocumentFormat format)
    {
        var full=System.IO.Path.GetFullPath(path);var file=new FileInfo(full);
        if(!file.Exists||file.Length!=length||file.LastWriteTimeUtc.Ticks!=write)
            throw new IOException("La source a changé pendant sa lecture. Réessayez avec le fichier actuel.");
        DecodedSources.Add(pixels,new(full,length,write,format));
    }
    internal static (long Length,long Write,DocumentFormat Format) CurrentStamp(string path,ImagePixels pixels)
    {
        var full=System.IO.Path.GetFullPath(path);
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        if(!DecodedSources.TryGetValue(pixels,out var stamp)||!string.Equals(full,stamp.Path,comparison))
            throw new IOException("Relisez la source avec Retrouver le fichier… avant de créer le lien.");
        var f=new FileInfo(full);
        if(!f.Exists||f.Length!=stamp.Length||f.LastWriteTimeUtc.Ticks!=stamp.Write)
            throw new IOException("La source a changé depuis sa lecture. Retrouvez le fichier actuel.");
        return(stamp.Length,stamp.Write,stamp.Format);
    }
    internal static string LocalPath(string path,Func<string,FileAttributes>? attributes=null)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\") || path.StartsWith("//") ||
            path.Contains("://", StringComparison.Ordinal) || path.Any(char.IsControl) ||
            (!OperatingSystem.IsWindows() && (path.Contains('\\') || path.Contains(':'))))
            throw new IOException("Choisissez un fichier local ; les liens réseau ne sont pas chargés.");
        var full = System.IO.Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() && new DriveInfo(System.IO.Path.GetPathRoot(full)!).DriveType == DriveType.Network)
            throw new IOException("Choisissez un fichier sur un disque local.");
        // Inspect root-to-leaf. Never query a child through an unchecked redirect.
        // GetAttributes describes the link itself; Exists could follow its target.
        attributes??=File.GetAttributes;
        var cursor=System.IO.Path.GetPathRoot(full)!;
        foreach(var segment in full[cursor.Length..].Split(System.IO.Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
        {
            cursor=System.IO.Path.Combine(cursor,segment);
            FileAttributes flags;
            try{flags=attributes(cursor);}
            catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){break;}
            if((flags&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Ce chemin contient une redirection. Choisissez une copie locale standard du fichier.");
        }
        return full;
    }
    internal static string? AutomaticPath(LinkedImageSource source, string documentPath)
    {
        try
        {
            if (!source.Relative || source.Path.Contains('\\') || source.Path.Contains(':') ||
                source.Path.StartsWith('/') || source.Path.Split('/').Any(p => p is ".." or "")) return null;
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(documentPath))!;
            var full = LocalPath(System.IO.Path.Combine(folder, source.Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            var relative = System.IO.Path.GetRelativePath(folder, full);
            return relative.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative) ? null : full;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
    internal static ImagePixels Decode(string path)
    {
        var doc = new RasterImporter().Import(LocalPath(path));
        return ((ImageShape)doc.ActiveLayer.Shapes.Single()).Pixels;
    }
    internal static void Resolve(ImageShape image, string documentPath)
    {
        var source = image.Link;
        if (source is null) return;
        // Preserve the intended target for Save As without opening/stat'ing it.
        // Foreign, URI and network syntax remains documentary text only.
        if(source.Relative&&!source.Path.Contains('\\')&&!source.Path.Contains(':')&&!source.Path.StartsWith('/'))
            image.ReferencePath=System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(documentPath))!,source.Path));
        var path = AutomaticPath(source, documentPath);
        if (path is null) { image.SetUnavailable("Lien non chargé : utilisez Retrouver le fichier… pour choisir une source locale."); return; }
        image.ReferencePath = path;
        try
        {
            var pixels = Decode(path);
            if (pixels.ContentKey != source.ContentKey)
            { image.SetUnavailable("La source a changé. Utilisez Retrouver le fichier… pour adopter la nouvelle image."); return; }
            image.SetLinked(source, path, pixels);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { image.SetUnavailable("Source indisponible : " + e.Message + " Utilisez Retrouver le fichier…."); }
    }
    internal static LinkedImageSource ForSave(ImageShape image, string? destination)
    {
        var source = image.Link!;
        if (image.ReferencePath is null) return source;
        if (destination is null) return source with { Path=image.ReferencePath,Relative=false };
        var full = image.ReferencePath;
        var relative = System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(destination))!, full);
        return System.IO.Path.IsPathRooted(relative) ? source with { Path = full, Relative = false }
            : source with { Path = relative.Replace('\\', '/'), Relative = true };
    }
}
