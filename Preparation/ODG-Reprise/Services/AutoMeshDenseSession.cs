// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

internal sealed record DenseKit(int Version, DenseTarget Target, string[] Frames);
internal sealed record DensePose(string Name, bool Holdout, bool CloseUp = false);
internal sealed record DenseSession(DensePose[] Poses, DenseWheelMark[] Marks, double Wheelbase, string ScaleSource,
    AutoMeshFormProfile? Form = null, ParametricConstruction? Construction = null);

internal static class AutoMeshDenseSession
{
    private const string Original = "original-lmu";
    private const string Recovery = "livree-temporaire.json";
    private const string Paint = AutoMeshDensePattern.ColorName;
    private const string Regions = AutoMeshDensePattern.RegionName;
    private static readonly string[] Names = AutoMeshDensePattern.GameFiles;
    private sealed record Installation(string GameRoot, Dictionary<string, string?> Before, string Region,
        string? Current, string? Pending);

    internal static DenseKit LoadKit(string path, LiveryProject project)
    {
        var kit = Read<DenseKit>(Path.Combine(path, "mire.json"));
        if (kit.Version != 1 || kit.Target is not { CellSize: > 0 } || kit.Target != DenseTarget.For(project) with { CellSize = kit.Target.CellSize }
            || !kit.Frames.SequenceEqual(AutoMeshDensePattern.Frames(kit.Target)))
            throw new InvalidDataException("La mire ne correspond pas au véhicule et à l'empreinte UV de ce projet.");
        return kit;
    }

    internal static DenseSession Load(string root, double wheelbase, string source)
    {
        var path = Path.Combine(root, "session.json");
        return File.Exists(path) ? Read<DenseSession>(path) : new([], [], wheelbase, source);
    }

    internal static void Save(string root, DenseSession state) => Write(Path.Combine(root, "session.json"), state);

    internal static string PoseDirectory(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.')
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name != Path.GetFileName(name))
            throw new InvalidDataException("Nom de pose invalide.");
        return Path.Combine(root, "captures", name);
    }

    internal static bool IsInstalled(string root) => File.Exists(Path.Combine(root, Recovery));

    internal static void InstallFrame(string root, string gameRoot, LiveryProject project, DenseKit kit, string frame)
    {
        if (!kit.Frames.Contains(frame, StringComparer.Ordinal)) throw new InvalidDataException("Image de calibration inconnue.");
        if (LiveryGames.Get(project.Game) is not LeMansUltimateProfile profile)
            throw new InvalidDataException("Ce simulateur attend un import des captures réalisé par le mécanisme qu'il autorise.");
        gameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
        var destination = profile.Destination(gameRoot, project);
        var path = Path.Combine(root, Recovery);
        var from = Path.Combine(root, frame, Paint);
        var to = Path.Combine(destination, Paint);
        var color = LiveryDelivery.Fingerprint(from) ?? throw new FileNotFoundException("TGA de calibration absent.", from);
        var regionFile = Path.Combine(root, Regions);
        var region = LiveryDelivery.Fingerprint(regionFile) ?? throw new FileNotFoundException("TGA de régions absent.", regionFile);
        var live = LiveryDelivery.Inspect(destination, Names);
        if (!File.Exists(path))
        {
            LiveryProcessGuard.EnsureClosed("Le Mans Ultimate", "Le Mans Ultimate");
            var backup = Directory.CreateDirectory(Path.Combine(root, Original, Guid.NewGuid().ToString("N")));
            var state = new Installation(gameRoot, live, region, null, color);
            foreach (var name in Names.Where(name => live[name] != null))
            {
                var saved = Path.Combine(backup.FullName, name);
                File.Copy(Path.Combine(destination, name), saved, overwrite: false);
                if (LiveryDelivery.Fingerprint(saved) != live[name]) throw new IOException("Les fichiers LMU ont changé pendant leur sauvegarde.");
            }
            Write(Path.Combine(backup.FullName, Recovery), state);
            // Write the recovery pointer before changing the two game files.
            Write(path, new { Backup = backup.Name });
            LiveryDelivery.Install(destination, new Dictionary<string, byte[]>
            {
                [Paint] = File.ReadAllBytes(from), [Regions] = File.ReadAllBytes(regionFile)
            }, live);
            Write(Path.Combine(backup.FullName, Recovery), state with { Current = color, Pending = null });
            return;
        }

        var (journal, previous) = GetInstallation(root);
        if (!string.Equals(previous.GameRoot, gameRoot, StringComparison.OrdinalIgnoreCase) || region != previous.Region)
            throw new IOException("Cette session de mire est liée à une autre installation LMU ou sa carte de régions a changé.");
        if (live[Regions] != region || live[Paint] == null || (live[Paint] != previous.Current && live[Paint] != previous.Pending))
            throw new IOException("Les TGA actifs ont été modifiés. Vérifiez la session avant de remplacer un fichier.");
        using var lease = new FileStream(Path.Combine(destination, ".odl-install.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        if (LiveryDelivery.Fingerprint(to) != live[Paint] || LiveryDelivery.Fingerprint(Path.Combine(destination, Regions)) != region)
            throw new IOException("Les TGA actifs ont été modifiés pendant le changement de mire.");
        Write(journal, previous with { Current = live[Paint], Pending = color });
        var temporary = Path.Combine(destination, ".odl-calibration-" + Guid.NewGuid().ToString("N") + ".tga");
        try
        {
            File.Copy(from, temporary, overwrite: false);
            if (LiveryDelivery.Fingerprint(temporary) != color) throw new IOException("L'image de calibration a changé pendant la copie.");
            File.Move(temporary, to, overwrite: true);
            if (LiveryDelivery.Fingerprint(to) != color) throw new IOException("Vérification du TGA temporaire impossible.");
            Write(journal, previous with { Current = color, Pending = null });
        }
        finally { File.Delete(temporary); }
    }

    internal static void Restore(string root, LiveryProject project)
    {
        if (!IsInstalled(root)) return;
        LiveryProcessGuard.EnsureClosed("Le Mans Ultimate", "Le Mans Ultimate");
        var (journal, state) = GetInstallation(root);
        var destination = LiveryGames.Get(project.Game).Destination(state.GameRoot, project);
        var live = LiveryDelivery.Inspect(destination, Names);
        var backup = Path.GetDirectoryName(journal)!;
        var originals = new Dictionary<string, byte[]>();
        foreach (var name in Names)
        {
            var expected = state.Before[name];
            var saved = Path.Combine(backup, name);
            if (LiveryDelivery.Fingerprint(saved) != expected)
                throw new IOException($"Sauvegarde originale altérée. Dossier à conserver : {backup}");
            if (expected != null) originals.Add(name, File.ReadAllBytes(saved));
        }
        if (Names.Any(name => live[name] != state.Before[name]))
        {
            if ((live[Paint] != state.Before[Paint] && live[Paint] != state.Current && live[Paint] != state.Pending)
                || (live[Regions] != state.Before[Regions] && live[Regions] != state.Region))
                throw new IOException($"Les TGA actifs ont été modifiés hors de la session. Originaux conservés dans {backup}");
            LiveryDelivery.ReplaceLiveryFiles(destination, originals, live);
        }
        if (LiveryDelivery.Inspect(destination, Names).Any(pair => pair.Value != state.Before[pair.Key]))
            throw new IOException($"La restauration n'a pas été vérifiée. Originaux conservés dans {backup}");
        File.Delete(Path.Combine(root, Recovery));
    }

    private sealed record RecoveryPointer(string Backup);

    private static (string Path, Installation Value) GetInstallation(string root)
    {
        var name = Read<RecoveryPointer>(Path.Combine(root, Recovery)).Backup;
        if (!Guid.TryParseExact(name, "N", out _)) throw new InvalidDataException("Pointeur de restauration malformé.");
        var directory = Path.Combine(root, Original, name);
        LiveryDelivery.CheckDirectory(directory);
        var path = Path.Combine(directory, Recovery);
        return (path, Read<Installation>(path));
    }

    private static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path))
        ?? throw new InvalidDataException($"Fichier AutoMesh vide : {path}");

    private static void Write<T>(string path, T data)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            LiveryDelivery.Write(temporary, JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
