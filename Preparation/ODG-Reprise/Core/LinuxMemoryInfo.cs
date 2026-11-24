// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Current reclaimable system memory and effective cgroup headroom. No GC or system configuration changes.</summary>
internal static class LinuxMemoryInfo
{
    internal readonly record struct Snapshot(long? Capacity, long? Available, bool Uncertain);

    internal static Snapshot Read(Func<string, string?>? read = null)
    {
        read ??= ReadFile;
        long? capacity = null, available = null;
        foreach (var line in (read("/proc/meminfo") ?? "").Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 3 || fields[2] != "kB" || !Number(fields[1], out var kb) || kb > long.MaxValue / 1024) continue;
            if (fields[0] == "MemTotal:" && kb > 0) capacity = kb * 1024;
            if (fields[0] == "MemAvailable:") available = kb * 1024;
        }
        if (capacity == null || available > capacity.Value) available = null;
        var uncertain = available == null || capacity == null;
        var membershipText = read("/proc/self/cgroup"); var mountText = read("/proc/self/mountinfo");
        var memberships = (membershipText ?? "").Split('\n');
        var observedMount = false;
        foreach (var line in (mountText ?? "").Split('\n'))
        {
            var halves = line.Split(" - ", 2); if (halves.Length != 2) continue;
            var fs = halves[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var mount = halves[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fs.Length < 3 || mount.Length < 5) continue;
            var v2 = fs[0] == "cgroup2";
            if (!v2 && (fs[0] != "cgroup" || !fs[2].Split(',').Contains("memory"))) continue;
            observedMount = true;
            var membership = memberships.Select(s => s.Split(':', 3)).FirstOrDefault(p => p.Length == 3 &&
                (v2 ? p[0] == "0" && p[1] == "" : p[1].Split(',').Contains("memory")));
            if (membership == null) { uncertain = true; continue; }
            var mountRoot = Unescape(mount[3]).TrimEnd('/');
            var member = Unescape(membership[2]);
            if (!member.StartsWith('/') || !mount[4].StartsWith('/')) { uncertain = true; continue; }
            string relative;
            if (member == "/") relative = ""; // A cgroup namespace exposes its root as '/'.
            else if (mountRoot == "" || member.StartsWith(mountRoot + "/", StringComparison.Ordinal)) relative = member[mountRoot.Length..].TrimStart('/');
            else if (member == mountRoot) relative = "";
            else { uncertain = true; continue; }
            string mountPoint, current;
            try
            {
                mountPoint = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Unescape(mount[4])));
                current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(mountPoint, relative)));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException) { uncertain = true; continue; }
            var prefix = Path.EndsInDirectorySeparator(mountPoint) ? mountPoint : mountPoint + Path.DirectorySeparatorChar;
            if (current != mountPoint && !current.StartsWith(prefix, StringComparison.Ordinal)) { uncertain = true; continue; }
            var observedController = false;
            var memberDirectory = current;
            for (;;)
            {
                var observedDirectory = false;
                var usageText = read(Path.Combine(current, v2 ? "memory.current" : "memory.usage_in_bytes"));
                var hasUsage = Number(usageText?.Trim(), out var usage);
                foreach (var file in v2 ? new[] { "memory.max", "memory.high" } : new[] { "memory.limit_in_bytes" })
                {
                    var text = read(Path.Combine(current, file))?.Trim();
                    if (text == null)
                    {
                        // A readable/unlimited soft limit cannot establish that
                        // an unreadable hard limit is also unlimited.
                        if (file != "memory.high" && (current != mountPoint || current == memberDirectory || usageText != null)) uncertain = true;
                        continue;
                    }
                    observedController = true; observedDirectory = true;
                    if (text == "max") continue;
                    if (!Number(text, out var limit)) { uncertain = true; continue; }
                    capacity = capacity is { } cap ? Math.Min(cap, limit) : limit;
                    if (!hasUsage) { uncertain = true; continue; }
                    var headroom = Math.Max(0, limit - usage);
                    available = available is { } free ? Math.Min(free, headroom) : headroom;
                }
                if (current == memberDirectory && !observedDirectory) uncertain = true;
                if (current == mountPoint) break;
                current = Path.GetDirectoryName(current)!;
            }
            if (!observedController) uncertain = true;
        }
        // Missing membership/mount information cannot prove an unlimited container.
        if (!observedMount || string.IsNullOrWhiteSpace(membershipText)) uncertain = true;
        return new(capacity, available, uncertain);
    }

    private static bool Number(string? value, out long number) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 0;
    private static string Unescape(string path) => Regex.Replace(path, @"\\([0-7]{3})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());
    private static string? ReadFile(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
