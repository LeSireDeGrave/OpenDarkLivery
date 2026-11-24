// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public enum UserFontClassification { Standard, FineStroke, SingleStroke, Stencil }

public sealed record UserFontEntry(
    string FamilyName,
    string FileName,
    string Fingerprint,
    UserFontClassification Classification = UserFontClassification.Standard,
    bool CenterlineGeometryAvailable = false,
    IReadOnlyDictionary<string, string>? ExtendedMetadata = null);
public enum UserFontOperationStatus { Added, Removed, Updated, DuplicateFile, DuplicateFamily, InvalidExtension, MissingFile, EmptyFile, TooLarge, Unreadable, InvalidFont, NotFound }
public sealed record UserFontOperationResult(UserFontOperationStatus Status, UserFontEntry? Entry = null, string? Diagnostic = null)
{ public bool Succeeded => Status is UserFontOperationStatus.Added or UserFontOperationStatus.Removed or UserFontOperationStatus.Updated; }

public interface IUserFontInspector
{
    bool TryInspect(string path, out string familyName, out string diagnostic);
}

public sealed class SkiaUserFontInspector : IUserFontInspector
{
    public bool TryInspect(string path, out string familyName, out string diagnostic)
    {
        familyName = ""; diagnostic = "Le moteur de rendu ne peut pas charger cette police.";
        try
        {
            using var typeface = SKTypeface.FromFile(path);
            if (typeface == null || string.IsNullOrWhiteSpace(typeface.FamilyName)) return false;
            familyName = typeface.FamilyName;
            diagnostic = "";
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { diagnostic = exception.Message; return false; }
    }
}

/// <summary>
/// Bibliothèque privée ODG. Une famille ODG est prioritaire sur une famille système
/// homonyme. Une seconde version de la même famille est refusée plutôt que remplacée.
/// </summary>
public sealed class UserFontLibraryService
{
    public const long MaximumFontFileSize = 64L * 1024 * 1024;
    public const string MetadataFileName = "odg-fonts.metadata.json";
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".ttf", ".otf" };
    private readonly IUserFontInspector _inspector;
    private IReadOnlyList<UserFontEntry> _fonts = Array.Empty<UserFontEntry>();

    public UserFontLibraryService(string libraryDirectory, IUserFontInspector? inspector = null)
    {
        if (string.IsNullOrWhiteSpace(libraryDirectory)) throw new ArgumentException("Le répertoire est requis.", nameof(libraryDirectory));
        LibraryDirectory = Path.GetFullPath(libraryDirectory);
        _inspector = inspector ?? new SkiaUserFontInspector();
        Refresh();
    }

    public string LibraryDirectory { get; }
    public IReadOnlyList<UserFontEntry> Fonts => _fonts;
    public IReadOnlyList<string> Diagnostics { get; private set; } = Array.Empty<string>();
    public event EventHandler? Changed;

    public static string DefaultLibraryDirectory() => Path.Combine(
        CandidatePaths.DataDirectory, "OpenDarkLivery.Candidate", "fonts");

    public void Refresh()
    {
        var entries = new List<UserFontEntry>(); var diagnostics = new List<string>();
        var metadata = ReadMetadata(diagnostics);
        string[] paths;
        try { Directory.CreateDirectory(LibraryDirectory); paths = Directory.GetFiles(LibraryDirectory); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PathTooLongException)
        { _fonts = Array.Empty<UserFontEntry>(); Diagnostics = new[] { exception.Message }; return; }
        foreach (var path in paths.OrderBy(path => path, StringComparer.Ordinal))
        {
            if (!Extensions.Contains(Path.GetExtension(path))) continue;
            if (IsReparsePoint(path))
            { diagnostics.Add($"{Path.GetFileName(path)} : lien symbolique ignoré."); continue; }
            if (!TryBasicValidation(path, out var status, out var diagnostic) ||
                !_inspector.TryInspect(path, out var family, out diagnostic))
            { diagnostics.Add($"{Path.GetFileName(path)} : {diagnostic}"); continue; }
            if (!TryFingerprint(path, out var fingerprint, out diagnostic))
            { diagnostics.Add($"{Path.GetFileName(path)} : {diagnostic}"); continue; }
            if (entries.Any(entry => entry.Fingerprint == fingerprint))
            { diagnostics.Add($"{Path.GetFileName(path)} : fichier dupliqué."); continue; }
            if (entries.Any(entry => string.Equals(entry.FamilyName, family, StringComparison.OrdinalIgnoreCase)))
            { diagnostics.Add($"{Path.GetFileName(path)} : famille dupliquée « {family} »."); continue; }
            var stored = metadata.Fonts.GetValueOrDefault(fingerprint);
            entries.Add(new UserFontEntry(family, Path.GetFileName(path), fingerprint,
                stored?.Classification ?? UserFontClassification.Standard,
                stored?.CenterlineGeometryAvailable ?? false,
                stored?.Extensions ?? new Dictionary<string, string>()));
        }
        _fonts = entries.OrderBy(entry => entry.FamilyName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Diagnostics = diagnostics;
    }

    public UserFontOperationResult Add(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return new(UserFontOperationStatus.MissingFile);
        var extension = Path.GetExtension(sourcePath);
        if (!Extensions.Contains(extension)) return new(UserFontOperationStatus.InvalidExtension);
        if (!TryBasicValidation(sourcePath, out var basicStatus, out var diagnostic)) return new(basicStatus, Diagnostic: diagnostic);
        if (!_inspector.TryInspect(sourcePath, out var family, out diagnostic)) return new(UserFontOperationStatus.InvalidFont, Diagnostic: diagnostic);
        if (string.IsNullOrWhiteSpace(family) || family.Length > TextShape.MaxFontFamilyLength)
            return new(UserFontOperationStatus.InvalidFont, Diagnostic: "Le nom de famille fourni par la police est invalide.");
        if (!TryFingerprint(sourcePath, out var fingerprint, out diagnostic))
            return new(UserFontOperationStatus.Unreadable, Diagnostic: diagnostic);
        var duplicateFile = _fonts.FirstOrDefault(entry => entry.Fingerprint == fingerprint);
        if (duplicateFile != null) return new(UserFontOperationStatus.DuplicateFile, duplicateFile);
        var duplicateFamily = _fonts.FirstOrDefault(entry => string.Equals(entry.FamilyName, family, StringComparison.OrdinalIgnoreCase));
        if (duplicateFamily != null) return new(UserFontOperationStatus.DuplicateFamily, duplicateFamily);

        var fileName = $"{fingerprint[..32]}{extension.ToLowerInvariant()}";
        var destination = SafeLibraryPath(fileName);
        var temporary = SafeLibraryPath($".{Guid.NewGuid():N}.partial");
        try
        {
            Directory.CreateDirectory(LibraryDirectory);
            using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) input.CopyTo(output);
            File.Move(temporary, destination, false);
            if (!TryFingerprint(destination, out var copiedFingerprint, out diagnostic) || copiedFingerprint != fingerprint ||
                !_inspector.TryInspect(destination, out var copiedFamily, out diagnostic) ||
                !string.Equals(copiedFamily, family, StringComparison.Ordinal))
            {
                TryDelete(destination);
                return new(UserFontOperationStatus.InvalidFont, Diagnostic: diagnostic.Length == 0
                    ? "La copie locale ne correspond pas au fichier validé." : diagnostic);
            }
            Refresh();
            var entry = _fonts.FirstOrDefault(item => item.Fingerprint == fingerprint);
            if (entry == null) { TryDelete(destination); Refresh(); return new(UserFontOperationStatus.InvalidFont); }
            PersistCurrentMetadata();
            Changed?.Invoke(this, EventArgs.Empty);
            return new(UserFontOperationStatus.Added, entry);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PathTooLongException)
        { TryDelete(temporary); return new(UserFontOperationStatus.Unreadable, Diagnostic: exception.Message); }
    }

    public UserFontOperationResult Remove(string familyName)
    {
        var entry = _fonts.FirstOrDefault(item => string.Equals(item.FamilyName, familyName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return new(UserFontOperationStatus.NotFound);
        try { File.Delete(SafeLibraryPath(entry.FileName)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { return new(UserFontOperationStatus.Unreadable, entry, exception.Message); }
        Refresh(); PersistCurrentMetadata(); Changed?.Invoke(this, EventArgs.Empty);
        return new(UserFontOperationStatus.Removed, entry);
    }

    public UserFontOperationResult SetClassification(string familyName, UserFontClassification classification)
    {
        if (!Enum.IsDefined(classification)) throw new ArgumentOutOfRangeException(nameof(classification));
        var index = _fonts.ToList().FindIndex(item =>
            string.Equals(item.FamilyName, familyName, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return new(UserFontOperationStatus.NotFound);
        var updated = _fonts[index] with { Classification = classification };
        var entries = _fonts.ToArray(); entries[index] = updated; _fonts = entries;
        try { PersistCurrentMetadata(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { Refresh(); return new(UserFontOperationStatus.Unreadable, updated, exception.Message); }
        Changed?.Invoke(this, EventArgs.Empty);
        return new(UserFontOperationStatus.Updated, updated);
    }

    public string PathFor(UserFontEntry entry) => SafeLibraryPath(entry.FileName);

    private FontMetadataDocument ReadMetadata(List<string> diagnostics)
    {
        var path = SafeLibraryPath(MetadataFileName);
        if (!File.Exists(path)) return new();
        try
        {
            var document = JsonSerializer.Deserialize<FontMetadataDocument>(File.ReadAllText(path));
            if (document == null || document.Version != 1 || document.Fonts == null)
                throw new JsonException("Version ou contenu de métadonnées invalide.");
            foreach (var item in document.Fonts.Where(item => !Enum.IsDefined(item.Value.Classification)).ToArray())
            { diagnostics.Add($"Métadonnées de police {item.Key} : classification invalide, Standard utilisée."); document.Fonts.Remove(item.Key); }
            return document;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        { diagnostics.Add($"{MetadataFileName} : métadonnées ignorées ({exception.Message})."); return new(); }
    }

    private void PersistCurrentMetadata()
    {
        Directory.CreateDirectory(LibraryDirectory);
        var document = new FontMetadataDocument();
        foreach (var font in _fonts)
            document.Fonts[font.Fingerprint] = new FontMetadata(font.Classification, font.CenterlineGeometryAvailable,
                font.ExtendedMetadata?.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal) ?? new());
        var destination = SafeLibraryPath(MetadataFileName);
        var temporary = SafeLibraryPath($".{Guid.NewGuid():N}.metadata.partial");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, destination, true);
        }
        finally { TryDelete(temporary); }
    }

    private sealed class FontMetadataDocument
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, FontMetadata> Fonts { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record FontMetadata(
        UserFontClassification Classification = UserFontClassification.Standard,
        bool CenterlineGeometryAvailable = false,
        Dictionary<string, string>? Extensions = null);

    private bool TryBasicValidation(string path, out UserFontOperationStatus status, out string diagnostic)
    {
        try
        {
            var length = new FileInfo(path).Length;
            if (length == 0) { status = UserFontOperationStatus.EmptyFile; diagnostic = "Le fichier est vide."; return false; }
            if (length > MaximumFontFileSize) { status = UserFontOperationStatus.TooLarge; diagnostic = "Le fichier dépasse 64 Mio."; return false; }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); _ = stream.ReadByte();
            status = default; diagnostic = ""; return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { status = UserFontOperationStatus.Unreadable; diagnostic = exception.Message; return false; }
    }

    private string SafeLibraryPath(string fileName)
    {
        if (Path.GetFileName(fileName) != fileName) throw new InvalidOperationException("Nom de fichier de police non sûr.");
        var path = Path.GetFullPath(Path.Combine(LibraryDirectory, fileName));
        var prefix = LibraryDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("Le chemin sort de la bibliothèque ODG.");
        return path;
    }

    private static bool TryFingerprint(string path, out string fingerprint, out string diagnostic)
    {
        try { using var stream = File.OpenRead(path); fingerprint = Convert.ToHexString(SHA256.HashData(stream)); diagnostic = ""; return true; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { fingerprint = ""; diagnostic = exception.Message; return false; }
    }
    private static bool IsReparsePoint(string path)
    { try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; } catch { return true; } }
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
}
