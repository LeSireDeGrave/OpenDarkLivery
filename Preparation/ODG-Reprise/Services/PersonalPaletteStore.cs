// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed class PersonalPaletteStore(string path)
{
    private sealed record Archive(int Version, ColorPalette[] Palettes);
    internal static PersonalPaletteStore ForCurrentProfile() =>
        new(Path.Combine(CandidatePaths.DataDirectory, "personal-palettes.json"));

    internal ColorPalette[] List() => File.Exists(path) ? Read(path) : [];

    internal ColorPalette Save(string? id, string name, IEnumerable<string> colors)
    {
        var palette = Normalize(new(id ?? Guid.NewGuid().ToString("N"), name, colors.ToArray()));
        using var lease = Lock();
        var palettes = List().ToList();
        var index = palettes.FindIndex(existing => existing.Id == palette.Id);
        if (index >= 0) palettes[index] = palette;
        else palettes.Add(palette);
        Write(path, palettes.ToArray());
        return palette;
    }

    internal void Delete(string id)
    {
        using var lease = Lock();
        var items = List();
        var kept = items.Where(palette => palette.Id != id).ToArray();
        if (kept.Length != items.Length) Write(path, kept);
    }

    internal void Export(string destination)
    {
        RejectLibraryPath(destination);
        Write(destination, List());
    }

    internal int Import(string source)
    {
        RejectLibraryPath(source);
        var imported = Read(source);
        using var lease = Lock();
        var palettes = List().ToList();
        var count = palettes.Count;
        foreach (var item in imported)
        {
            if (palettes.Any(existing => existing.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase) &&
                existing.Colors.SequenceEqual(item.Colors))) continue;
            var id = palettes.Any(existing => existing.Id == item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
            palettes.Add(item with { Id = id });
        }
        if (palettes.Count > count) Write(path, palettes.ToArray());
        return palettes.Count - count;
    }

    private FileStream Lock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private void RejectLibraryPath(string file)
    {
        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(path),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("Choisissez un fichier distinct de la bibliothèque de palettes.");
    }

    private static ColorPalette[] Read(string file)
    {
        using var stream = File.OpenRead(file);
        var archive = JsonSerializer.Deserialize<Archive>(stream);
        if (archive is not { Version: 1, Palettes: not null })
            throw new InvalidDataException("Le fichier ne contient pas une collection de palettes ODL version 1.");
        var palettes = archive.Palettes.Select(Normalize).ToArray();
        if (palettes.Select(palette => palette.Id).Distinct().Count() != palettes.Length)
            throw new InvalidDataException("La collection contient des identifiants de palette en double.");
        return palettes;
    }

    private static ColorPalette Normalize(ColorPalette palette)
    {
        if (palette == null || !Guid.TryParseExact(palette.Id, "N", out _) ||
            string.IsNullOrWhiteSpace(palette.Name) || palette.Colors == null || palette.Colors.Count == 0)
            throw new InvalidDataException("Indiquez un nom et au moins une couleur pour la palette.");
        var colors = palette.Colors.Select(text => VectorColor.TryParse(text, out var color) ? color.ToHex()
            : throw new InvalidDataException($"Couleur de palette invalide : {text}")).Distinct().ToArray();
        return palette with { Name = palette.Name.Trim(), Colors = colors };
    }

    private static void Write(string file, ColorPalette[] palettes)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Archive(1, palettes));
                stream.Flush(true);
            }
            File.Move(temp, file, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal static bool IsFileError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException;
}
