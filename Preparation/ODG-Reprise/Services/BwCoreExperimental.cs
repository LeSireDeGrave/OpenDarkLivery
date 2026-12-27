// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using OpenDarkLivery.Candidate.Core;
using F = OpenDark.VectorCore.Fitting;
using T = OpenDark.VectorCore.Topology;
using S = OpenDark.VectorCore.Segmentation;

#if ODG_BW_COHERENT_EXPERIMENTAL
[assembly: AssemblyMetadata("ODG.BW.CoreExperiment", "ODG-BW-CORE-INTEGRATION-001/step2")]
#endif
namespace OpenDarkLivery.Candidate.Services;

internal static class BwCoreExperimental
{
    internal const string ExpectedSha256 = "8C33D437B3FDF44B36A3044C05D033AE2DB3DBFAD472551C13155DC6223B2BA6";
    internal static bool Enabled =>
#if ODG_BW_COHERENT_EXPERIMENTAL
        true;
#else
        false;
#endif
    internal sealed record LoadedIdentity(string CorePath, string CoreSha256, string CoreModuleId,
        string ApplicationPath, string? ProcessPath, int ProcessId, string PublicApi, bool CoherentSupports);
    private static readonly Lazy<LoadedIdentity> Identity = new(() =>
    {
        var assembly = typeof(F.BoundaryFitter).Assembly;
        using var stream = File.OpenRead(assembly.Location);
        string sha = Convert.ToHexString(SHA256.HashData(stream));
        if (!Enabled || sha != ExpectedSha256)
            throw new InvalidOperationException("BW Core experiment: loaded Core SHA-256 mismatch; no fallback.");
        return new(assembly.Location, sha, assembly.ManifestModule.ModuleVersionId.ToString(),
            typeof(BwCoreExperimental).Assembly.Location, Environment.ProcessPath, Environment.ProcessId,
            "FitAdvancedCoherentExperimental", true);
    });
    internal static LoadedIdentity VerifyLoaded() => Identity.Value;
#if ODG_BW_COHERENT_EXPERIMENTAL
    [ModuleInitializer]
    internal static void VerifyExperimentalProcess()
    {
        var identity = VerifyLoaded();
        var directory = Environment.GetEnvironmentVariable("ODG_BW_CORE_RECEIPT_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        var root = Environment.GetEnvironmentVariable("OdlArtifactsRoot");
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("Set OdlArtifactsRoot and an absolute receipt directory.");
        var runs = Path.GetFullPath(Path.Combine(root, "OpenDarkLivery.Candidate", "runs")) + Path.DirectorySeparatorChar;
        directory = Path.GetFullPath(directory);
        if (!directory.StartsWith(runs, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || !Directory.Exists(directory)) throw new InvalidOperationException("BW Core receipt requires an existing isolated runs directory.");
        using var output = new FileStream(Path.Combine(directory, "core-loaded-"+Environment.ProcessId+"-"+Guid.NewGuid().ToString("N")+".json"), FileMode.CreateNew);
        JsonSerializer.Serialize(output, identity);
        output.Flush(true);
        // Explicit startup probe for this isolated build: prove the native apphost
        // loads the candidate, then exit before user preferences or windows open.
        if (Environment.GetEnvironmentVariable("ODG_BW_CORE_STARTUP_PROBE") == "1") Environment.Exit(0);
    }
#endif
    internal static F.FittingResult Fit(T.BoundaryGraph graph, F.AdvancedFittingOptions options, CancellationToken token)
    {
#if ODG_BW_COHERENT_EXPERIMENTAL
        VerifyLoaded(); token.ThrowIfCancellationRequested();
        if (graph.ColorClasses.Any(c => c.PixelCount > 0 && c.Kind == S.ColorClassKind.Opaque &&
            (c.Color.A != 255 || c.Color.R != c.Color.G || c.Color.R != c.Color.B || c.Color.R is not (0 or 255))))
            throw new VectorizationException("BW Core experiment requires an explicitly prepared black/white image.");
        return F.BoundaryFitter.FitAdvancedCoherentExperimental(graph, options, token);
#else
        throw new InvalidOperationException("BW Core experiment is not enabled in this build.");
#endif
    }
}
