// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal static class Ams2GameLiveries
{
    private const int MaxIndexBytes = 512 * 1024;
    internal sealed record Row(int Id, string? Name, string? RaceNumber, string? SeenOverride,
        string Evidence, string? Thumbnail = null, string? Screenshot = null);
    internal sealed record Index(int Schema, Ams2LiveryCatalogue.Game Game, string Variant, Row[] Rows,
        string? Vehicle = null);

    internal static IReadOnlyList<Row> Read(string root, Ams2Vehicle car) =>
        Read(Ams2LiveryCatalogue.ReadGame(root), car);

    private static Row[] Read(Ams2LiveryCatalogue.Game game, Ams2Vehicle car)
    {
        var path = new FileInfo(IndexPath(game, car));
        if (!path.Exists) return [];
        if (path.Length > MaxIndexBytes || (path.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Le relevé des livrées AMS2 est illisible.");
        var index = JsonSerializer.Deserialize<Index>(File.ReadAllBytes(path.FullName));
        if (index is not { Schema: 1, Rows: not null } || index.Game != game || index.Variant != car.Id
            || index.Vehicle != null && index.Vehicle != car.CatalogId)
            return [];
        if (index.Rows.Any(row => row == null || !Valid(row)) || index.Rows.Select(row => row.Id).Distinct().Count() != index.Rows.Length)
            throw new InvalidDataException("Le relevé des livrées AMS2 contient une entrée invalide.");
        return index.Rows;
    }

    internal static void RecordManual(string root, Ams2Vehicle car, Ams2SlotObservation observation)
    {
        var game = Ams2LiveryCatalogue.ReadGame(root);
        if (observation.Build != game.Build || observation.Vehicle != car.Id || !observation.IsValid)
            throw new IOException("Le build ou la variante AMS2 a changé. Vérifiez à nouveau l’identifiant.");
        if (Read(game, car).Any(row => row.Id == observation.Slot)) return;
        Record(root, car, game, [new(observation.Slot, null, null, null, "Identifiant relevé dans AMS2")]);
    }

    internal static void ValidateBatch(string root, Ams2Vehicle car, Ams2LiveryCatalogue.Game game, IReadOnlyList<Row> rows)
    {
        if (game != Ams2LiveryCatalogue.ReadGame(root))
            throw new IOException("La version d’AMS2 a changé. Rouvrez le relevé pour la vérifier.");
        Ams2SlotCatalog.CheckInstallation(root, car);
        if (rows.Count == 0 || rows.Any(row => !Valid(row)) || rows.Select(row => row.Id).Distinct().Count() != rows.Count)
            throw new IOException("Vérifiez les identifiants avant d’enregistrer le relevé.");
        if (VariantIssue(car, game, rows) is { } issue) throw new IOException(issue);
    }

    internal static string? VariantIssue(Ams2Vehicle car, Ams2LiveryCatalogue.Game game, IReadOnlyList<Row> rows)
    {
        if (car != Ams2Vehicle.Oreca || game is not { Build: "25391793", Version: "1.6.9.96" }) return null;
        if (MatchesObservedGen1(rows))
            return "Ce relevé correspond à l’Oreca 07 LMP2 Gen1. Choisissez l’Oreca 07 dans la catégorie LMP2.";
        // Check each ambiguous page independently of the rest of the batch.
        foreach (var page in rows.Where(row => row.Screenshot != null).GroupBy(row => row.Screenshot))
            if (page.Count() == 6 && page.All(row => row.Id is >= 51 and <= 56)
                && page.All(row => string.IsNullOrWhiteSpace(row.RaceNumber) || row.RaceNumber == Gen1Numbers[row.Id - 51]))
                return "Les ID 51 à 56 existent aussi en LMP2 Gen1 (n° 15, 22, 35, 47, 50, 62). "
                    + "Pour l’IMSA, renseignez un numéro de course différent sur la carte correspondante.";
        return null;
    }

    internal static void Record(string root, Ams2Vehicle car, Ams2LiveryCatalogue.Game game, IReadOnlyList<Row> rows)
    {
        ValidateBatch(root, car, game, rows);
        foreach (var row in rows.Where(row => row.Thumbnail != null))
            if (ReadThumbnail(row) == null) throw new IOException("Une vignette du relevé est introuvable.");
        var index = Read(game, car).ToDictionary(row => row.Id);
        foreach (var row in rows) index[row.Id] = row;
        var data = JsonSerializer.SerializeToUtf8Bytes(new Index(1, game, car.Id, index.Values.OrderBy(row => row.Id).ToArray(), car.CatalogId));
        if (data.Length > MaxIndexBytes) throw new IOException("Le relevé des livrées AMS2 est trop volumineux.");
        var path = IndexPath(game, car);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(stage, data);
            File.Move(stage, path, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    private static readonly string[] Gen1Numbers = ["15", "22", "35", "47", "50", "62"];

    private static bool MatchesObservedGen1(IReadOnlyList<Row> rows)
    {
        // All six pairs were read together on the native selector in this game build.
        return Gen1Numbers.Select((number, offset) => (number, Id: 51 + offset))
            .All(pair => rows.Any(row => row.Id == pair.Id && row.Thumbnail != null && row.RaceNumber == pair.number));
    }

    internal static void EnsureVerifiedForWrite(string root, Ams2Vehicle car, int slot)
    {
        if (car.AcceptObservedSlots && !Read(root, car).Any(row => row.Id == slot))
            throw new IOException("Identifiant non vérifié dans ce build d’AMS2. Utilisez un relevé du jeu ou saisissez l’identifiant affiché.");
    }

    internal static string StoreThumbnail(byte[] png)
    {
        if (png.Length > MaxIndexBytes) throw new IOException("La vignette AMS2 est trop volumineuse.");
        var hash = Convert.ToHexString(SHA256.HashData(png));
        var path = ThumbnailPath(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) File.WriteAllBytes(path, png);
        return hash;
    }

    internal static byte[]? ReadThumbnail(Row row)
    {
        if (!Hash(row.Thumbnail)) return null;
        var info = new FileInfo(ThumbnailPath(row.Thumbnail!));
        if (!info.Exists || info.Length is < 8 or > MaxIndexBytes || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
        var bytes = File.ReadAllBytes(info.FullName);
        return bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && Convert.ToHexString(SHA256.HashData(bytes)) == row.Thumbnail ? bytes : null;
    }

    private static bool Valid(Row row) => row.Id >= 0
        && ValidText(row.Name, 200) && ValidText(row.RaceNumber, 24) && ValidText(row.SeenOverride, 200)
        && row.Evidence is { Length: > 0 and <= 200 } && !row.Evidence.Any(char.IsControl)
        && (row.Thumbnail == null && row.Screenshot == null || Hash(row.Thumbnail) && Hash(row.Screenshot));

    private static bool ValidText(string? value, int limit) =>
        value == null || value.Length <= limit && !value.Any(char.IsControl);

    private static bool Hash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static string Cache => Path.Combine(CandidatePaths.DataDirectory, "ams2-releves");
    private static string IndexPath(Ams2LiveryCatalogue.Game game, Ams2Vehicle car) => Path.Combine(Cache, $"{game.Build}-{car.Id}.json");
    private static string ThumbnailPath(string hash) => Path.Combine(Cache, "vignettes", hash + ".png");
}
