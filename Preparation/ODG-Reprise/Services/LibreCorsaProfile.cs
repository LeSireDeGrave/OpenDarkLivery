// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record LibreCorsaTemplate(string Car, string Label, string Layout, string FileName, string Sha256, string GuideHash)
{
    internal bool IsFormula => Car is "lc25" or "lc26";
    internal string Category => IsFormula ? "Formule" : Car == "lc-lmdh" ? "Prototype" : "GT3";
}

internal sealed record LibreCorsaProfile() : LiveryGameProfile(GameId, "LibreCorsa",
    "Paquet de livrée local pour LibreCorsa Desktop.")
{
    internal const string GameId = "librecorsa";
    internal const int AtlasSize = 2048;
    internal static readonly Uri TemplatesSource = new("https://docs.librecorsa.org/modding/liveries/");
    internal static readonly LibreCorsaTemplate[] Templates =
    [
        new("lc-lmdh", "LC-LMDH · Porsche 963", "views", "lc-lmdh-template.png",
            "67E1FB9D6CABF2CEFED553E3C55013B3634BADE425CC8CEA6CAF573B77E472F0",
            "5F61FEFCE7A288E9108710ED86EDF1D449AB33777B8AC51294781EBB143CF054"),
        new("lc25", "LC25", "views", "lc25-template.png",
            "21A53DABC6CFDF8288BE6566EF7D9CC79B54372A77D80BACB2A87394B1274A09",
            "14E3250F4FA571F9B28BB1B4DD914674587B77EA84C7B607D50385408410268F"),
        new("lc25", "LC25", "unfolded", "lc25-unfolded-template.png",
            "BA1F84671D366B5031BA5ED1188C17321EE1AAF7DE4AA824FD5DE0D6C7E410F0",
            "443F5F69364BE63E019341CED84AC4E824D4DA8270B543A41B172B936A4D77F9"),
        new("lc26", "LC26", "views", "lc26-template.png",
            "3D0183E63C13B3515E071CE2CE54BD09A90F46BA3407A7B7E5A2A8A8A13E0CE1",
            "81602C4E82CFCCED7EB22A13F7A5EAE55F42E812D0BB86C8A6AC4BA80BB2BADA"),
        new("lc26", "LC26", "unfolded", "lc26-unfolded-template.png",
            "15DA1F487459D5B63AEAEE7431BFCE6CC51F71E605171529AA44ED412836E3C4",
            "230C42D017CBA57C5108D5D4CD75C0DCC33D2E6CA5A3D1334D50C69F282293AD"),
        new("amg-gt3", "Mercedes-AMG GT3 Evo", "views", "amg-gt3-template.png",
            "B5641593CC8D43B61FB086814C74A54BA987CFE9BE8F728F55EF4392CC50A315",
            "C380974D76D134D442A353F7FD39ACC2751F733856DDA3A204DC37E47295F939"),
        new("bmw-m4-gt3", "BMW M4 GT3 Evo", "views", "bmw-m4-gt3-template.png",
            "F7E2A370DED4C0849550438570A8732E377702FBDC95813A9C638BD03A6ECFD5",
            "F0ED547C9ACBA75830859889B1E3E75339086D318F7E82053CC5E24D03729EA6")
    ];

    internal static (LibreCorsaTemplate Template, ImagePixels Guide) ReadTemplate(string path)
    {
        using var source = File.OpenRead(path);
        var digest = Convert.ToHexString(SHA256.HashData(source));
        var template = Templates.SingleOrDefault(item => item.Sha256 == digest)
            ?? throw new InvalidDataException("Choisissez le PNG Guide du véhicule dans les gabarits officiels LibreCorsa.");
        var image = LiveryTextures.ReadPng(path);
        if (image.Width != AtlasSize || image.Height != AtlasSize || image.ContentKey != template.GuideHash)
            throw new InvalidDataException("Les pixels du gabarit officiel LibreCorsa ne correspondent pas à la référence 2048 × 2048.");
        return (template, image);
    }

    internal static LibreCorsaTemplate? Target(LiveryProject project) => Templates.SingleOrDefault(item =>
        item.Car == project.Vehicle && item.FileName == project.Template && item.GuideHash == project.GuideHash);
    internal override bool CanExport => true;
    internal override string? DetectRoot()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) return null;
        var root = Path.Combine(documents, "LibreCorsa");
        return Directory.Exists(Path.Combine(root, "mods")) ? root : null;
    }

    internal override (int Width, int Height) OutputSize(LiveryProject project) => (AtlasSize, AtlasSize);
    internal override string[] TextureNames(LiveryProject project) => [PackageName(project) + ".zip"];

    internal override void Check(LiveryProject project, ImagePixels? regions, ImagePixels? overlay, List<string> errors)
    {
        if (project.Game != GameId || Target(project) == null || !project.LevelsPrepared)
            errors.Add("Gabarit LibreCorsa non reconnu pour ce véhicule et cette disposition.");
        if (project.Width != AtlasSize || project.Height != AtlasSize)
            errors.Add("Le paquet LibreCorsa exige un atlas de 2048 × 2048 px.");
        if (project.LibreCorsa is not { } credit || !ValidText(credit.Name, 80)
            || !ValidText(credit.Author, 80) || !ValidText(credit.License, 120))
            errors.Add("Renseignez le nom, l’auteur et la licence de la livrée LibreCorsa.");
    }

    internal override Dictionary<string, byte[]> Encode(LiveryProject project, byte[] paint, ImagePixels? regions)
    {
        var package = PackageName(project);
        var files = PackageFiles(project, paint, package);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in files)
            {
                using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                entry.Write(bytes);
            }
        return new(StringComparer.Ordinal) { [package + ".zip"] = output.ToArray() };
    }

    internal Dictionary<string, byte[]> PackageFiles(LiveryProject project, byte[] paint, string package)
    {
        var errors = new List<string>();
        Check(project, null, null, errors);
        if (errors.Count != 0) throw new InvalidDataException(string.Join("\n", errors));
        if (paint.Length != AtlasSize * AtlasSize * 4) throw new InvalidDataException("Tampon RGBA de dimensions incorrectes.");
        var target = Target(project)!;
        var credit = project.LibreCorsa!;
        const string skin = "livree";
        var skinManifest = new Dictionary<string, object>
        {
            ["car"] = target.Car, ["id"] = skin, ["name"] = credit.Name, ["swatch"] = new[] { project.BaseColor, "#FFFFFF" },
            ["atlas"] = "atlas.png"
        };
        if (target.IsFormula) skinManifest["layout"] = target.Layout;
        var manifest = new
        {
            format = 1, id = package, name = credit.Name, version = "1.0.0",
            credit = new { author = credit.Author, license = credit.License }, skins = new[] { skinManifest }
        };
        return new(StringComparer.Ordinal)
        {
            ["mod.json"] = JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true }),
            [$"skins/{skin}/atlas.png"] = LiveryTextures.EncodePng(AtlasSize, AtlasSize, paint),
            ["ATTRIBUTION.txt"] = Encoding.UTF8.GetBytes($"{credit.Name}\r\nAuteur : {credit.Author}\r\nLicence : {credit.License}\r\n")
        };
    }

    internal static bool ValidText(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

    private static string PackageName(LiveryProject project)
    {
        var credit = project.LibreCorsa;
        var author = new string((credit?.Author ?? "odl").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).Take(16).ToArray());
        var name = new string((credit?.Name ?? "livree").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).Take(12).ToArray());
        var reference = Encoding.UTF8.GetBytes(project.Vehicle + "\n" + credit?.Author + "\n" + credit?.Name);
        var key = Convert.ToHexString(SHA256.HashData(reference))[..8].ToLowerInvariant();
        return $"{(author.Length == 0 ? "odl" : author)}.{(name.Length == 0 ? "livree" : name)}-{key}";
    }
}
