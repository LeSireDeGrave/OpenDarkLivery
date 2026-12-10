// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal sealed record PluginApproval(string Id, string BundleSha256, bool Enabled);
internal sealed record PluginPolicy(int SchemaVersion, ImmutableArray<PluginApproval> Plugins);
internal sealed record PluginDiscovery(string Id, string Directory, PluginManifest? Manifest, string Code, string? BundleSha256 = null)
{ internal bool CanLoad => Code == "Approved"; }

internal static class PluginCatalog
{
    internal const string ManifestFile = "plugin.json", PolicyFile = "approved-plugins.json";
    internal static readonly JsonSerializerOptions Json = new()
    { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    private static readonly Regex IdPattern = new("^[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+$", RegexOptions.CultureInvariant);
    private static readonly Regex TypePattern = new("^[A-Za-z_][A-Za-z0-9_.+]*$", RegexOptions.CultureInvariant);
    private static readonly string[] Capabilities = { PluginApi.DocumentRead, PluginApi.DocumentInsert, PluginApi.Commands, PluginApi.MenuCreations, PluginApi.DesktopSession };
    internal static bool ValidId(string? id) => id is { Length: >= 4 and <= 96 } && IdPattern.IsMatch(id);
    private static bool Version3(string? s) => s != null && Regex.IsMatch(s, "^(0|[1-9][0-9]{0,5})\\.(0|[1-9][0-9]{0,5})\\.(0|[1-9][0-9]{0,5})$");
    internal static bool Compatible(string? api) => api == PluginApi.Version; // Host 1.0 accepts 1.0 only; no speculative compatibility.
    internal static ImmutableArray<PluginDiscovery> Discover(string root, PluginPolicy? overrides = null)
    {
        if (!System.IO.Directory.Exists(root)) return ImmutableArray<PluginDiscovery>.Empty;
        var found = ImmutableArray.CreateBuilder<PluginDiscovery>();
        try
        {
            NoLink(root);
            var approvals = new Dictionary<string, PluginApproval>(StringComparer.Ordinal);
            var policyPath = Path.Combine(root, PolicyFile);
            if (File.Exists(policyPath))
            {
                var policy = Read<PluginPolicy>(policyPath, 32 * 1024);
                if (policy.SchemaVersion != 1 || policy.Plugins.IsDefault || policy.Plugins.Length > 64) throw new InvalidDataException();
                foreach (var a in policy.Plugins)
                    if (a == null || !ValidId(a.Id) || a.BundleSha256 == null || !Regex.IsMatch(a.BundleSha256, "^[0-9a-fA-F]{64}$") || !approvals.TryAdd(a.Id, a))
                        throw new InvalidDataException();
            }
            if (overrides != null) foreach (var approval in overrides.Plugins) approvals[approval.Id] = approval;
            var directories = System.IO.Directory.GetDirectories(root).Order(StringComparer.Ordinal).Take(65).ToArray();
            if (directories.Length > 64) throw new InvalidDataException();
            foreach (var directory in directories)
            {
                var id = Path.GetFileName(directory);
                var safeId = ValidId(id) ? id : "unknown";
                try
                {
                    NoLink(directory);
                    var manifest = Read<PluginManifest>(Path.Combine(directory, ManifestFile), 64 * 1024);
                    Validate(manifest, directory);
                    if (manifest.Id != id) throw new InvalidDataException();
                    var code = !Compatible(manifest.ApiVersion) ? "IncompatibleApi" :
                        !approvals.TryGetValue(id, out var approval) ? "NotApproved" : !approval.Enabled ? "Disabled" :
                        !string.Equals(Fingerprint(directory), approval.BundleSha256, StringComparison.OrdinalIgnoreCase) ? "BundleChanged" : "Approved";
                    found.Add(new(id, directory, manifest, code, code == "Approved" ? approvals[id].BundleSha256 : null));
                }
                catch (FileNotFoundException) { found.Add(new(safeId, directory, null, "MissingFile")); }
                catch (Exception) { found.Add(new(safeId, directory, null, "InvalidManifestOrPath")); }
            }
        }
        catch (Exception) { return ImmutableArray.Create(new PluginDiscovery("host", root, null, "InvalidCatalogOrPolicy")); }
        return found.ToImmutable();
    }
    internal static T Read<T>(string file, long limit)
    {
        NoLink(file);
        using var stream = File.OpenRead(file);
        if (stream.Length > limit) throw new InvalidDataException();
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException();
    }
    internal static void Validate(PluginManifest m, string directory)
    {
        if (m.SchemaVersion != 1 || !ValidId(m.Id) || string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 128 || !Version3(m.Version) ||
            m.ApiVersion == null || m.ApiVersion.Length > 16 || m.Description?.Length > 1024 ||
            string.IsNullOrWhiteSpace(m.EntryType) || m.EntryType.Length > 256 || !TypePattern.IsMatch(m.EntryType) ||
            m.Capabilities.IsDefault || m.Capabilities.Length > Capabilities.Length || m.Capabilities.Distinct().Count() != m.Capabilities.Length ||
            m.Capabilities.Any(c => !Capabilities.Contains(c, StringComparer.Ordinal))
            || m.Capabilities.Contains(PluginApi.DesktopSession) && m.Capabilities.Length != 1) throw new InvalidDataException();
        if (string.IsNullOrWhiteSpace(m.Assembly) || Path.GetFileName(m.Assembly) != m.Assembly || !m.Assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            m.Assembly.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0) throw new InvalidDataException();
        _ = LocalFile(directory, Path.Combine(directory, m.Assembly));
    }
    internal static void NoLink(string path)
    { if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked paths are unsupported."); }
    internal static string LocalFile(string directory, string file)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(file);
        if (!full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new InvalidDataException();
        NoLink(directory);
        var current = directory;
        foreach (var part in Path.GetRelativePath(directory, full).Split(Path.DirectorySeparatorChar))
        { current = Path.Combine(current, part); NoLink(current); }
        if (!File.Exists(full)) throw new FileNotFoundException();
        return full;
    }
    /// <summary>SHA256 of sorted UTF8 relative path + NUL + SHA256(file) for every bundle file.</summary>
    internal static string Fingerprint(string directory)
    {
        NoLink(directory);
        var files = new List<string>();
        void Walk(string dir, int depth)
        {
            if (depth > 8) throw new InvalidDataException();
            foreach (var entry in System.IO.Directory.EnumerateFileSystemEntries(dir))
            {
                NoLink(entry);
                if (System.IO.Directory.Exists(entry)) Walk(entry, depth + 1);
                else { files.Add(entry); if (files.Count > 128) throw new InvalidDataException(); }
            }
        }
        Walk(directory, 0);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long bytes = 0;
        foreach (var file in files.OrderBy(f => Path.GetRelativePath(directory, f).Replace('\\', '/'), StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            bytes += stream.Length; if (bytes > 128L * 1024 * 1024) throw new InvalidDataException();
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(directory, file).Replace('\\', '/') + "\0"));
            hash.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
