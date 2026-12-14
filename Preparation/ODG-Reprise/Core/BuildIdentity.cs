// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace OpenDarkLivery.Candidate.Core;

public sealed record BuildIdentity(string Version, string Commit, DateTimeOffset? BuiltAtUtc)
{
    public const string ProductAbbreviation = "ODL";
    public static BuildIdentity Current { get; } = FromAssembly(typeof(BuildIdentity).Assembly);

    public string DisplayText => $"{ProductAbbreviation} {Version} | {Commit} | " +
        (BuiltAtUtc?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "date inconnue");

    public static BuildIdentity FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = string.IsNullOrWhiteSpace(informational)
            ? assembly.GetName().Version?.ToString() ?? "version inconnue"
            : informational.Split('+')[0];
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.Last().Value);
        metadata.TryGetValue("BuildCommit", out var commit);
        metadata.TryGetValue("BuildTimestampUtc", out var timestamp);
        if (metadata.TryGetValue("OdlTarget", out var target) && target == "2D")
        {
            var revision = informational?.Split('+', 2).ElementAtOrDefault(1);
            var fingerprint = assembly.ManifestModule.ModuleVersionId.ToString("N");
            return FromMetadata($"{version} 2D", $"{revision ?? "local"} / {fingerprint}", timestamp);
        }
        return FromMetadata(version, commit, timestamp);
    }

    public static BuildIdentity FromMetadata(string? version, string? commit, string? timestampUtc)
    {
        var parsed = DateTimeOffset.TryParseExact(timestampUtc, "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var date) ? date : (DateTimeOffset?)null;
        return new(string.IsNullOrWhiteSpace(version) ? "version inconnue" : version,
            string.IsNullOrWhiteSpace(commit) ? "unknown" : commit, parsed);
    }
}
