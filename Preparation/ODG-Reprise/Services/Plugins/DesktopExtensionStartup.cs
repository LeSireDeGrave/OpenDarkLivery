// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal static class DesktopExtensionStartup
{
    internal static PluginRunningState? Active { get; set; }

    internal static bool TryRun(string[] arguments, PluginLocations locations)
    {
        var candidate = Select(locations);
        if (candidate == null) return false;
        var desktop = Load(candidate);
        if (desktop == null) return false;
        var manifest = candidate.Manifest!;
        desktop.Run(arguments, new(manifest.Id, manifest.Name, manifest.Version), candidate.BundleSha256!);
        return true;
    }

    internal static IDesktopExtension? Load(PluginDiscovery candidate)
    {
        var manifest = candidate.Manifest;
        if (!candidate.CanLoad || manifest?.Capabilities.Contains(PluginApi.DesktopSession) != true) return null;
        try
        {
            if (!string.Equals(PluginCatalog.Fingerprint(candidate.Directory), candidate.BundleSha256, StringComparison.OrdinalIgnoreCase))
                return null;
            var file = PluginCatalog.LocalFile(candidate.Directory, Path.Combine(candidate.Directory, manifest.Assembly));
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
            return Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!) as IDesktopExtension;
        }
        catch (Exception error) when (error is IOException or BadImageFormatException or MissingMethodException
            or TypeLoadException or System.Reflection.TargetInvocationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static PluginDiscovery? Select(PluginLocations locations)
    {
        try
        {
            var candidates = new PluginManagerStore(locations).Discover()
                .Where(item => item.CanLoad && item.Manifest?.Capabilities.Contains(PluginApi.DesktopSession) == true)
                .Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
