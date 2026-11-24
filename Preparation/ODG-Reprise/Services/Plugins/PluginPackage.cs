// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal sealed class PluginManagerException(string code) : IOException(code)
{ internal string Code { get; } = code; }
internal sealed record PluginPackageInfo(int SchemaVersion, string Publisher);
internal sealed record PluginOwnedFile(string Path, long Size, string Sha256);
internal sealed class PluginPackageReview : IDisposable
{
    internal string Stage { get; }
    internal string Source { get; }
    internal PluginManifest Manifest { get; }
    internal string Publisher { get; }
    internal string Hash { get; }
    internal ImmutableArray<PluginOwnedFile> Files { get; }
    internal Guid Owner { get; }
    private readonly Action _discard;
    internal PluginPackageReview(string stage, string source, PluginManifest manifest, string publisher, string hash,
        ImmutableArray<PluginOwnedFile> files, Guid owner, Action discard)
    { Stage = stage; Source = source; Manifest = manifest; Publisher = publisher; Hash = hash; Files = files; Owner = owner; _discard = discard; }
    public void Dispose() => _discard();
}

/// <summary>Bounded ZIP/PE inspection: never loads an assembly or executes plugin code.</summary>
internal static class PluginPackage
{
    internal const long MaxPackage = 64L * 1024 * 1024, MaxExpanded = 128L * 1024 * 1024;
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void Fail(string code) => throw new PluginManagerException(code);
    internal static string PortablePath(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240 || name.Contains('\\') || name.Contains(':') || name[0] == '/' || name.Contains('\0')) Fail("UnsafeArchive");
        var parts = name.Split('/');
        if (parts.Length > 8 || parts.Any(p => p.Length == 0 || p is "." or ".." || p != p.Trim() || p.EndsWith('.') || p.Any(c => c < 32 || "<>\"|?*".Contains(c)) ||
            Reserved(p.Split('.')[0].TrimEnd()))) Fail("UnsafeArchive");
        return name.Normalize(NormalizationForm.FormC);
    }
    private static bool Reserved(string name) => new[] { "CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$" }.Contains(name, StringComparer.OrdinalIgnoreCase) ||
        name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "0123456789¹²³".Contains(name[3]);
    internal static void NoLinks(string path)
    {
        var full = Path.GetFullPath(path);
        for (var p = new DirectoryInfo(full); p != null; p = p.Parent)
            if (p.LinkTarget != null || p.Exists && (p.Attributes & FileAttributes.ReparsePoint) != 0) Fail("LinkedPath");
        if (new FileInfo(full).LinkTarget != null) Fail("LinkedPath");
        if (File.Exists(full)) PluginCatalog.NoLink(full);
    }
    internal static string Inside(string root, string relative)
    {
        PortablePath(relative);
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) Fail("UnsafeArchive");
        NoLinks(full); return full;
    }
    internal static void MoveDirectory(string source, string destination, CancellationToken token = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested(); NoLinks(source); NoLinks(destination);
            try { Directory.Move(source, destination); return; }
            catch (Exception e) when (OperatingSystem.IsWindows() && attempt < 5 && e is IOException or UnauthorizedAccessException &&
                (e.HResult & 0xFFFF) is 5 or 32 or 33)
            { if (token.WaitHandle.WaitOne(50 * (attempt + 1))) token.ThrowIfCancellationRequested(); }
        }
    }
    private static void ZipHeader(FileStream stream)
    {
        if (stream.Length < 22) Fail("InvalidArchive");
        if (stream.Length > MaxPackage) Fail("PackageLimit");
        var count = (int)Math.Min(stream.Length, 65557); var tail = new byte[count];
        stream.Position = stream.Length - count; stream.ReadExactly(tail); var valid = false;
        for (var i = count - 22; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(tail, i) != 0x06054b50 || i + 22 + BitConverter.ToUInt16(tail, i + 20) != count) continue;
            var entries = BitConverter.ToUInt16(tail, i + 10); var size = BitConverter.ToUInt32(tail, i + 12); var offset = BitConverter.ToUInt32(tail, i + 16);
            if (BitConverter.ToUInt16(tail, i + 4) != 0 || BitConverter.ToUInt16(tail, i + 6) != 0 || entries == 0 || entries > 256 ||
                BitConverter.ToUInt16(tail, i + 8) != entries || size > 256 * 1024 || (long)offset + size > stream.Length - 22) Fail("PackageLimit");
            if ((long)offset + size != stream.Length - count + i) Fail("InvalidArchive");
            var central = new byte[size]; stream.Position = offset; stream.ReadExactly(central); var at = 0;
            for (var item = 0; item < entries; item++)
            {
                if (at + 46 > central.Length || BitConverter.ToUInt32(central, at) != 0x02014b50) Fail("InvalidArchive");
                var length = 46 + BitConverter.ToUInt16(central, at + 28) + BitConverter.ToUInt16(central, at + 30) + BitConverter.ToUInt16(central, at + 32);
                if (at + length > central.Length || BitConverter.ToUInt16(central, at + 6) > 20 ||
                    (BitConverter.ToUInt16(central, at + 8) & 1) != 0 || BitConverter.ToUInt16(central, at + 34) != 0 ||
                    BitConverter.ToUInt32(central, at + 20) > MaxPackage || BitConverter.ToUInt32(central, at + 24) > MaxExpanded ||
                    BitConverter.ToUInt32(central, at + 42) >= offset) Fail("PackageLimit");
                at += length;
            }
            if (at != central.Length) Fail("InvalidArchive");
            valid = true; break;
        }
        if (!valid) Fail("InvalidArchive"); stream.Position = 0;
    }
    internal static void Extract(string file, string stage, HashSet<string> created, CancellationToken token)
    {
        NoLinks(file);
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        ZipHeader(source);
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        if (zip.Entries.Count > 256) Fail("PackageLimit");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var files = 0; long total = 0;
        var started = System.Diagnostics.Stopwatch.StartNew();
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var directory = entry.FullName.EndsWith('/'); var raw = directory ? entry.FullName[..^1] : entry.FullName;
            var name = PortablePath(raw);
            // Reject normalization ambiguity, links and special Unix/DOS file types.
            var kind = (entry.ExternalAttributes >> 16) & 0xF000;
            if (name != raw || !paths.Add(name) || (kind != 0 && kind != (directory ? 0x4000 : 0x8000)) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0) Fail("UnsafeArchive");
            if (directory) { if (entry.Length != 0) Fail("InvalidArchive"); continue; }
            if (++files > 128 || entry.Length < 0 || entry.Length > MaxExpanded - total) Fail("PackageLimit");
            total += entry.Length;
            var output = Inside(stage, name); Directory.CreateDirectory(Path.GetDirectoryName(output)!); created.Add(name);
            using var input = entry.Open(); using var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[65536]; long written = 0; uint crc = 0xFFFFFFFF;
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if ((written += read) > entry.Length || started.Elapsed > TimeSpan.FromSeconds(30)) Fail("PackageLimit");
                for (var i = 0; i < read; i++) crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                target.Write(buffer, 0, read);
            }
            if (written != entry.Length || ~crc != entry.Crc32) Fail("InvalidArchive");
        }
    }
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    { uint c = (uint)n; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    internal static PluginManifest InspectBundle(string directory)
    {
        var manifest = PluginCatalog.Read<PluginManifest>(Inside(directory, "plugin.json"), 64 * 1024);
        PluginCatalog.Validate(manifest, directory);
        if (!PluginCatalog.Compatible(manifest.ApiVersion)) Fail("IncompatibleApi");
        using var stream = File.OpenRead(PluginCatalog.LocalFile(directory, Path.Combine(directory, manifest.Assembly)));
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) Fail("IncompatibleAssembly");
        var reader = pe.GetMetadataReader(); var sdk = false;
        if (reader.AssemblyReferences.Count > 128 || reader.TypeDefinitions.Count > 10000) Fail("IncompatibleAssembly");
        foreach (var handle in reader.AssemblyReferences)
        {
            var reference = reader.GetAssemblyReference(handle); var name = reader.GetString(reference.Name);
            if (name == "OpenDark.PluginSdk") { sdk = true; if (reference.Version != new Version(1, 0, 0, 0)) Fail("IncompatibleAssembly"); }
            if (name == "OpenDark.DocumentContracts" && reference.Version != new Version(0, 1, 0, 0)) Fail("IncompatibleAssembly");
        }
        string Name(TypeDefinitionHandle h, int depth = 0)
        {
            if (depth > 16) Fail("IncompatibleAssembly");
            var t = reader.GetTypeDefinition(h); var parent = t.GetDeclaringType();
            var ns = reader.GetString(t.Namespace); var name = reader.GetString(t.Name);
            if (ns.Length > 256 || name.Length > 256) Fail("IncompatibleAssembly");
            return parent.IsNil ? (ns.Length > 0 ? ns + "." : "") + name : Name(parent, depth + 1) + "+" + name;
        }
        if (!sdk || !reader.TypeDefinitions.Any(h => Name(h) == manifest.EntryType)) Fail("IncompatibleAssembly");
        return manifest;
    }
    internal static string Publisher(string directory)
    {
        var path = Path.Combine(directory, "package-info.json");
        if (!File.Exists(path)) return "";
        var info = PluginCatalog.Read<PluginPackageInfo>(path, 4096);
        if (info.SchemaVersion != 1 || string.IsNullOrWhiteSpace(info.Publisher) || info.Publisher.Length > 128 || info.Publisher.Any(char.IsControl)) Fail("InvalidManifest");
        return info.Publisher;
    }
    internal static ImmutableArray<PluginOwnedFile> Inventory(string directory)
    {
        _ = PluginCatalog.Fingerprint(directory); // budgets, links, and official integrity algorithm
        return Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(p =>
        { using var stream = File.OpenRead(p); return new PluginOwnedFile(Path.GetRelativePath(directory, p).Replace('\\', '/'), stream.Length, Convert.ToHexString(SHA256.HashData(stream))); }).ToImmutableArray();
    }
    internal static void DeleteCreated(string directory, IEnumerable<string> owned)
    {
        if (!Directory.Exists(directory)) return;
        NoLinks(directory); var names = owned.ToHashSet(StringComparer.Ordinal);
        var actual = Inventory(directory);
        if (actual.Any(f => !names.Contains(f.Path))) Fail("ForeignFiles");
        var allowedDirs = names.SelectMany(n => { var parts = n.Split('/'); return Enumerable.Range(1, parts.Length - 1).Select(i => string.Join('/', parts.Take(i))); }).ToHashSet(StringComparer.Ordinal);
        foreach (var dir in Directory.GetDirectories(directory, "*", SearchOption.AllDirectories))
            if (!allowedDirs.Contains(Path.GetRelativePath(directory, dir).Replace('\\', '/'))) Fail("ForeignFiles");
        foreach (var f in actual) File.Delete(Inside(directory, f.Path));
        foreach (var d in allowedDirs.OrderByDescending(d => d.Length)) if (Directory.Exists(Inside(directory, d))) Directory.Delete(Inside(directory, d));
        Directory.Delete(directory); // Never recursive, never delete unlisted foreign content.
    }
}
