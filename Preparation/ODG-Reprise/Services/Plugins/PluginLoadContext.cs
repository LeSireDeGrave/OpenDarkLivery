// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using OpenDark.DocumentContracts;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

/// <summary>Dependency boundary only. Noncollectible V1; no hot-unload or security sandbox claim.</summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly string _directory;
    private readonly AssemblyDependencyResolver _resolver;
    private static readonly Dictionary<string, Assembly> Shared = new[] { typeof(IPlugin).Assembly, typeof(DocumentSnapshot).Assembly }.ToDictionary(a => a.GetName().Name!, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Framework = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator)
        .Where(p => p.StartsWith(RuntimeEnvironment.GetRuntimeDirectory(), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        .Select(p => Path.GetFileNameWithoutExtension(p))
        // A self-contained runtime may share its directory with application assemblies.
        // Do not treat all host/UI libraries in that directory as framework contracts.
        .Where(n => n == "System" || n.StartsWith("System.", StringComparison.Ordinal) || n is "mscorlib" or "netstandard" or "WindowsBase" or "Microsoft.CSharp" or "Microsoft.VisualBasic" or "Microsoft.VisualBasic.Core")
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    internal PluginLoadContext(string mainAssembly) : base("OpenDark plugin " + Path.GetFileNameWithoutExtension(mainAssembly), isCollectible: false)
    { _directory = Path.GetDirectoryName(mainAssembly)!; _resolver = new(mainAssembly); }
    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name != null && Shared.TryGetValue(name.Name, out var shared))
        {
            if (name.Version != shared.GetName().Version) throw new FileLoadException("Shared contract version mismatch.");
            return shared;
        }
        if (name.Name != null && Framework.Contains(name.Name)) return null;
        var path = _resolver.ResolveAssemblyToPath(name);
        if (path == null && name.Name != null)
        {
            var adjacent = Path.Combine(_directory, name.Name + ".dll");
            if (File.Exists(adjacent)) path = adjacent;
        }
        if (path == null) throw new FileNotFoundException("Private dependency is unavailable.");
        return LoadFromAssemblyPath(PluginCatalog.LocalFile(_directory, path));
    }
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) => throw new NotSupportedException("Private native dependencies are not supported in API 1.0.");
}
