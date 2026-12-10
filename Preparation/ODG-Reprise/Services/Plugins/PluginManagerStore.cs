// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenDark.PluginSdk;

namespace OpenDarkLivery.Candidate.Services.Plugins;

internal sealed record PluginLocations(string UserRoot, string LegacyRoot)
{
    internal static PluginLocations Default => new(Path.Combine(UserDataPaths.Default, "Plugins"), Path.Combine(AppContext.BaseDirectory, "Plugins"));
}
internal sealed record PluginOwnedBundle(string Id, string Hash, Guid InstallationId, ImmutableArray<PluginOwnedFile> Files, bool Complete, bool PendingRemoval = false);
internal sealed record PluginOwnership(int SchemaVersion, ImmutableArray<PluginOwnedBundle> Plugins);
internal sealed record PluginRunningState(string Id, string? Hash, bool Active, string? Error);
internal sealed record PluginManagerEntry(PluginDiscovery Discovery, string Publisher, string Hash, bool Owned, bool Approved,
    bool EnabledNextStart, bool Active, bool RestartRequired, bool PendingRemoval, string? Error)
{
    internal bool Compatible => Discovery.Manifest != null && PluginCatalog.Compatible(Discovery.Manifest.ApiVersion) &&
        Discovery.Code is "Approved" or "Disabled" or "NotApproved" or "BundleChanged";
}

/// <summary>Owns only installed receipts, user approval policy and its staging sibling. No document access.</summary>
internal sealed class PluginManagerStore
{
    internal PluginLocations Locations { get; }
    internal string Root => Locations.UserRoot;
    internal string Staging => Root + ".staging";
    private string LedgerPath => Path.Combine(Root, "managed-plugins.json");
    private string PolicyPath => Path.Combine(Root, PluginCatalog.PolicyFile);
    private readonly Guid _owner = Guid.NewGuid();
    internal Action<string>? Fault { get; set; } // deterministic I/O fault tests, never public SDK
    internal PluginManagerStore(PluginLocations locations)
    {
        Locations = new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(locations.UserRoot)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(locations.LegacyRoot)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (Root.Equals(Locations.LegacyRoot, comparison) || Root.StartsWith(Locations.LegacyRoot + Path.DirectorySeparatorChar, comparison) ||
            Locations.LegacyRoot.StartsWith(Root + Path.DirectorySeparatorChar, comparison)) PluginPackage.Fail("UnsafeLocation");
    }
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static byte[]? Bytes(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    private static PluginPolicy Policy(string path)
    {
        PluginPackage.NoLinks(path);
        if (!File.Exists(path)) return new(1, ImmutableArray<PluginApproval>.Empty);
        var p = PluginCatalog.Read<PluginPolicy>(path, 32 * 1024);
        if (p.SchemaVersion != 1 || p.Plugins.IsDefault || p.Plugins.Length > 64 || p.Plugins.Any(x => x == null || !PluginCatalog.ValidId(x.Id) || !Digest(x.BundleSha256)) ||
            p.Plugins.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != p.Plugins.Length) PluginPackage.Fail("InvalidPolicy");
        return p;
    }
    private PluginOwnership Ledger()
    {
        PluginPackage.NoLinks(LedgerPath);
        if (!File.Exists(LedgerPath)) return new(1, ImmutableArray<PluginOwnedBundle>.Empty);
        var p = PluginCatalog.Read<PluginOwnership>(LedgerPath, 2 * 1024 * 1024);
        if (p.SchemaVersion != 1 || p.Plugins.IsDefault || p.Plugins.Length > 64 || p.Plugins.Select(x => x.Id).Distinct().Count() != p.Plugins.Length) PluginPackage.Fail("InvalidOwnership");
        foreach (var x in p.Plugins)
        {
            if (!PluginCatalog.ValidId(x.Id) || !Digest(x.Hash) || x.InstallationId == Guid.Empty || x.Files.IsDefaultOrEmpty || x.Files.Length > 128 ||
                x.Files.Any(f => f == null || f.Size < 0 || !Digest(f.Sha256)) || x.Files.Sum(f => f.Size) > PluginPackage.MaxExpanded ||
                x.Files.Select(f => PluginPackage.PortablePath(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != x.Files.Length) PluginPackage.Fail("InvalidOwnership");
        }
        return p;
    }
    private FileStream Mutation()
    {
        PluginPackage.NoLinks(Root); Directory.CreateDirectory(Root); PluginPackage.NoLinks(Root);
        var file = Path.Combine(Root, ".manager.lock"); PluginPackage.NoLinks(file);
        return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private static void Atomic(string path, byte[]? data, byte[]? expected)
    {
        PluginPackage.NoLinks(path);
        var current = Bytes(path);
        if ((current == null) != (expected == null) || current != null && !current.AsSpan().SequenceEqual(expected)) PluginPackage.Fail("ConcurrentChange");
        if (data == null) { if (current != null) File.Delete(path); return; }
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(data); stream.Flush(true); }
            PluginPackage.NoLinks(path); current = Bytes(path);
            if ((current == null) != (expected == null) || current != null && !current.AsSpan().SequenceEqual(expected)) PluginPackage.Fail("ConcurrentChange");
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) { PluginCatalog.NoLink(temp); File.Delete(temp); } }
    }
    private static byte[] Json<T>(T value, int limit)
    { var data = JsonSerializer.SerializeToUtf8Bytes(value, PluginCatalog.Json); if (data.Length > limit) PluginPackage.Fail("PackageLimit"); return data; }
    private static PluginPolicy WithApproval(PluginPolicy policy, string id, string hash, bool enabled)
    {
        var entries = policy.Plugins.Where(p => p.Id != id).Append(new PluginApproval(id, hash, enabled)).ToImmutableArray();
        if (entries.Length > 64) PluginPackage.Fail("PackageLimit");
        return new(1, entries);
    }
    internal ImmutableArray<PluginDiscovery> Discover()
    {
        PluginPackage.NoLinks(Root); var overrides = Policy(PolicyPath); var owned = Ledger();
        var all = PluginCatalog.Discover(Root).AddRange(PluginCatalog.Discover(Locations.LegacyRoot, overrides));
        // A failed quarantine cleanup or an interrupted install must remain visible even without a bundle directory.
        foreach (var receipt in owned.Plugins)
            if (!all.Any(x => x.Id == receipt.Id && IsUser(x.Directory)))
                all = all.Add(new(receipt.Id, PluginPackage.Inside(Root, receipt.Id), null,
                    receipt.PendingRemoval ? "PendingRemoval" : receipt.Complete ? "MissingFile" : "InstallationInterrupted"));
        var duplicates = all.Where(x => PluginCatalog.ValidId(x.Id)).GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Select(x => duplicates.Contains(x.Id) ? x with { Code = "DuplicateId", BundleSha256 = null } :
            owned.Plugins.FirstOrDefault(p => p.Id == x.Id && (!p.Complete || p.PendingRemoval)) is { } pending && IsUser(x.Directory) ?
                x with { Code = pending.PendingRemoval ? "PendingRemoval" : "InstallationInterrupted", BundleSha256 = null } : x).ToImmutableArray();
    }
    private bool IsUser(string directory) => string.Equals(Path.GetDirectoryName(Path.GetFullPath(directory)), Root,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private PluginApproval? Approval(PluginDiscovery entry)
    {
        var policy = Policy(PolicyPath); var value = policy.Plugins.FirstOrDefault(p => p.Id == entry.Id);
        return value ?? (IsUser(entry.Directory) ? null : Policy(Path.Combine(Locations.LegacyRoot, PluginCatalog.PolicyFile)).Plugins.FirstOrDefault(p => p.Id == entry.Id));
    }
    internal ImmutableArray<PluginManagerEntry> List(ImmutableArray<PluginRunningState> running)
    {
        var owned = Ledger(); var result = ImmutableArray.CreateBuilder<PluginManagerEntry>();
        foreach (var item in Discover())
        {
            var d = item; var hash = ""; var publisher = ""; var own = owned.Plugins.FirstOrDefault(p => p.Id == d.Id && IsUser(d.Directory));
            var run = running.FirstOrDefault(p => p.Id == d.Id); var approval = PluginCatalog.ValidId(d.Id) ? Approval(d) : null;
            try { if (d.Manifest != null) { hash = PluginCatalog.Fingerprint(d.Directory); publisher = PluginPackage.Publisher(d.Directory); if (d.Code is "Approved" or "Disabled" or "NotApproved" or "BundleChanged") PluginPackage.InspectBundle(d.Directory); } }
            catch (Exception e) when (e is IOException or JsonException or BadImageFormatException or UnauthorizedAccessException) { d = d with { Code = "IncompatibleAssembly" }; }
            var approved = hash.Length > 0 && string.Equals(approval?.BundleSha256, hash, StringComparison.OrdinalIgnoreCase);
            var enabled = approved && approval?.Enabled == true && d.CanLoad;
            var active = run?.Active == true; var error = run?.Error;
            result.Add(new(d, publisher, hash, own != null, approved, enabled, active,
                own?.PendingRemoval == true || enabled != active || active && run?.Hash != hash, own?.PendingRemoval == true, error));
        }
        return result.ToImmutable();
    }
    internal PluginPackageReview Inspect(string file, CancellationToken token = default)
    {
        if (File.Exists(Root)) PluginPackage.Fail("Collision");
        PluginPackage.NoLinks(Staging); Directory.CreateDirectory(Staging);
        var stage = Path.Combine(Staging, "inspect-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        var created = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            PluginPackage.Extract(Path.GetFullPath(file), stage, created, token);
            var manifest = PluginPackage.InspectBundle(stage); var publisher = PluginPackage.Publisher(stage);
            if (Discover().Any(x => x.Id.Equals(manifest.Id, StringComparison.OrdinalIgnoreCase)) || Ledger().Plugins.Any(x => x.Id == manifest.Id)) PluginPackage.Fail("DuplicateId");
            var files = PluginPackage.Inventory(stage); var hash = PluginCatalog.Fingerprint(stage);
            return new(stage, Path.GetFullPath(file), manifest, publisher, hash, files, _owner, () => PluginPackage.DeleteCreated(stage, created));
        }
        catch { PluginPackage.DeleteCreated(stage, created); throw; }
    }
    internal void Install(PluginPackageReview review, bool explicitlyApproved, CancellationToken token = default)
    {
        if (!explicitlyApproved) PluginPackage.Fail("ApprovalRequired");
        if (review.Owner != _owner || Path.GetDirectoryName(review.Stage) != Staging || !Path.GetFileName(review.Stage).StartsWith("inspect-", StringComparison.Ordinal)) PluginPackage.Fail("OwnershipRequired");
        using var gate = Mutation(); token.ThrowIfCancellationRequested();
        var ledger = Ledger(); var policy = Policy(PolicyPath); var oldLedger = Bytes(LedgerPath); var oldPolicy = Bytes(PolicyPath);
        if (ledger.Plugins.Length >= 64 || Directory.GetDirectories(Root).Length >= 64) PluginPackage.Fail("PackageLimit");
        if (Discover().Any(x => x.Id.Equals(review.Manifest.Id, StringComparison.OrdinalIgnoreCase)) || ledger.Plugins.Any(x => x.Id == review.Manifest.Id)) PluginPackage.Fail("DuplicateId");
        if (PluginCatalog.Fingerprint(review.Stage) != review.Hash || PluginPackage.InspectBundle(review.Stage).Id != review.Manifest.Id) PluginPackage.Fail("BundleChanged");
        var target = PluginPackage.Inside(Root, review.Manifest.Id);
        if (Directory.Exists(target) || File.Exists(target)) PluginPackage.Fail("Collision");
        var receipt = new PluginOwnedBundle(review.Manifest.Id, review.Hash, Guid.NewGuid(), review.Files, false);
        var preparing = Json(ledger with { Plugins = ledger.Plugins.Add(receipt) }, 2 * 1024 * 1024);
        var ready = Json(ledger with { Plugins = ledger.Plugins.Add(receipt with { Complete = true }) }, 2 * 1024 * 1024);
        var enabled = !review.Manifest.Capabilities.Contains(PluginApi.DesktopSession);
        var approved = Json(WithApproval(policy, receipt.Id, receipt.Hash, enabled), 32 * 1024);
        bool moved = false, wrotePolicy = false, wroteLedger = false;
        try
        {
            Atomic(LedgerPath, preparing, oldLedger); wroteLedger = true; Fault?.Invoke("ReceiptPrepared"); token.ThrowIfCancellationRequested();
            PluginPackage.MoveDirectory(review.Stage, target, token); moved = true; Fault?.Invoke("BundlePublished"); token.ThrowIfCancellationRequested();
            Atomic(PolicyPath, approved, oldPolicy); wrotePolicy = true; Fault?.Invoke("PolicyWritten"); token.ThrowIfCancellationRequested();
            Atomic(LedgerPath, ready, preparing);
        }
        catch
        {
            // No loaded code. Roll back only bytes/files owned by this transaction.
            if (wrotePolicy) Atomic(PolicyPath, oldPolicy, approved);
            if (moved && PluginCatalog.Fingerprint(target) == receipt.Hash) PluginPackage.DeleteCreated(target, receipt.Files.Select(f => f.Path));
            if (wroteLedger) Atomic(LedgerPath, oldLedger, preparing);
            throw;
        }
    }
    internal void SetEnabled(string id, bool enabled, bool explicitlyApproved = false, string? reviewedHash = null)
    {
        using var gate = Mutation(); var candidates = Discover().Where(x => x.Id == id).ToArray();
        if (candidates.Length != 1 || candidates[0].Code is "DuplicateId" or "PendingRemoval") PluginPackage.Fail("DuplicateId");
        var d = candidates[0]; var old = Bytes(PolicyPath); var policy = Policy(PolicyPath); var previous = Approval(d);
        var hash = enabled ? PluginCatalog.Fingerprint(d.Directory) : previous?.BundleSha256 ?? new string('0', 64);
        if (enabled)
        {
            PluginPackage.InspectBundle(d.Directory);
            if (!string.Equals(previous?.BundleSha256, hash, StringComparison.OrdinalIgnoreCase) && (!explicitlyApproved || reviewedHash != hash)) PluginPackage.Fail("ApprovalRequired");
        }
        Atomic(PolicyPath, Json(WithApproval(policy, id, hash, enabled), 32 * 1024), old);
    }
    internal void QueueUninstall(string id, bool explicitlyConfirmed)
    {
        if (!explicitlyConfirmed) PluginPackage.Fail("ConfirmationRequired");
        using var gate = Mutation(); var ledger = Ledger(); var record = ledger.Plugins.SingleOrDefault(p => p.Id == id);
        if (record == null) PluginPackage.Fail("OwnershipRequired");
        var bundle = PluginPackage.Inside(Root, id);
        if (File.Exists(bundle)) PluginPackage.Fail("ForeignFiles");
        if (Directory.Exists(bundle)) VerifyOwned(bundle, record!, false);
        var oldPolicy = Bytes(PolicyPath); var oldLedger = Bytes(LedgerPath); var policy = Policy(PolicyPath);
        var disabled = Json(WithApproval(policy, id, record!.Hash, false), 32 * 1024);
        Atomic(PolicyPath, disabled, oldPolicy);
        try { Atomic(LedgerPath, Json(ledger with { Plugins = ledger.Plugins.Replace(record, record with { PendingRemoval = true }) }, 2 * 1024 * 1024), oldLedger); }
        catch { Atomic(PolicyPath, oldPolicy, disabled); throw; }
    }
    private static void VerifyOwned(string directory, PluginOwnedBundle record, bool remaining)
    {
        var actual = PluginPackage.Inventory(directory);
        if (!remaining && (PluginCatalog.Fingerprint(directory) != record.Hash || actual.Length != record.Files.Length ||
            PluginCatalog.Read<OpenDark.PluginSdk.PluginManifest>(Path.Combine(directory, "plugin.json"), 64 * 1024).Id != record.Id)) PluginPackage.Fail("ForeignFiles");
        if (actual.Any(f => !record.Files.Any(owned => owned == f))) PluginPackage.Fail("ForeignFiles");
    }
    internal ImmutableArray<string> ApplyPendingUninstalls()
    {
        if (!File.Exists(LedgerPath)) return ImmutableArray<string>.Empty;
        using var gate = Mutation(); var errors = ImmutableArray.CreateBuilder<string>(); var ledger = Ledger();
        foreach (var record in ledger.Plugins.Where(p => p.PendingRemoval).ToArray())
        {
            try
            {
                var bundle = PluginPackage.Inside(Root, record.Id); var quarantine = PluginPackage.Inside(Staging, "remove-" + record.InstallationId.ToString("N"));
                if (File.Exists(bundle)) PluginPackage.Fail("ForeignFiles");
                if (Directory.Exists(bundle))
                {
                    VerifyOwned(bundle, record, false); PluginPackage.NoLinks(Staging); Directory.CreateDirectory(Staging);
                    if (Directory.Exists(quarantine) || File.Exists(quarantine)) PluginPackage.Fail("Collision");
                    PluginPackage.MoveDirectory(bundle, quarantine);
                }
                if (Directory.Exists(quarantine)) { VerifyOwned(quarantine, record, true); PluginPackage.DeleteCreated(quarantine, record.Files.Select(f => f.Path)); }
                var oldPolicy = Bytes(PolicyPath); var policy = Policy(PolicyPath);
                Atomic(PolicyPath, Json(policy with { Plugins = policy.Plugins.Where(p => p.Id != record.Id || p.BundleSha256 != record.Hash).ToImmutableArray() }, 32 * 1024), oldPolicy);
                var oldLedger = Bytes(LedgerPath); var next = ledger with { Plugins = ledger.Plugins.Remove(record) };
                Atomic(LedgerPath, Json(next, 2 * 1024 * 1024), oldLedger); ledger = next;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { errors.Add(record.Id + ": PendingRemovalFailed"); }
        }
        return errors.ToImmutable();
    }
}

internal static class PluginManagerStartup
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<ImmutableArray<string>>>> Runs = new(StringComparer.Ordinal);
    // Once per process/location, before any load. Newly queued removal waits for a new process.
    internal static Task<ImmutableArray<string>> Prepare(PluginManagerStore store) => Runs.GetOrAdd(store.Root,
        _ => new(() => Task.Run(store.ApplyPendingUninstalls))).Value;
}
