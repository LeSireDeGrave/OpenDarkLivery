// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Immutable;
using OpenDark.DocumentContracts;

namespace OpenDark.PluginSdk;

public static class PluginApi
{
    public const string Version = "1.0";
    public const int ManifestSchema = 1;
    public const string DocumentRead = "document.read", DocumentInsert = "document.insert",
        Commands = "commands", MenuCreations = "menu.creations";
    public const string DesktopSession = "desktop.session";
}
public sealed record PluginIdentity(string Id, string Name, string Version);
/// <summary>JSON camelCase. Capabilities are explicit; unknown values are rejected.</summary>
public sealed record PluginManifest(int SchemaVersion, string Id, string Name, string Version,
    string ApiVersion, string Assembly, string EntryType, ImmutableArray<string> Capabilities, string? Description = null);
public sealed record PluginText(string Fallback, ImmutableDictionary<string, string> Translations)
{
    public static PluginText Literal(string text) => new(text, ImmutableDictionary<string, string>.Empty);
    public string Resolve(string language) => Translations.TryGetValue(language, out var text) ? text : Fallback;
}
public enum PluginIcon { None, Path, Group }
public enum PluginMenuLocation { Creations }
/// <summary>Cheap immutable UI state. CanExecute runs on a worker, never in an input/render callback.</summary>
public readonly record struct PluginAvailability(bool HasDocument, int SelectionCount, bool IsSelectionValid);
public sealed record PluginCommandContext(IPluginDocumentGateway Documents, PluginAvailability Availability);
public sealed record PluginCommand(string Id, PluginText Label,
    Func<PluginCommandContext, CancellationToken, Task> ExecuteAsync,
    Func<PluginAvailability, bool>? CanExecute = null, PluginIcon Icon = PluginIcon.None);
public sealed record PluginMenuContribution(string CommandId, PluginMenuLocation Location = PluginMenuLocation.Creations, int Order = 0);

/// <summary>Host marshals calls to the document owner. No Core or UI objects are exposed.</summary>
public interface IPluginDocumentGateway
{
    Task<DocumentSnapshot> CaptureAsync(SnapshotScope scope, CancellationToken cancellationToken = default);
    /// <summary>Only during a live command; one successful insertion per invocation. Initialization cannot write.</summary>
    Task<TransactionResult> InsertAsync(InsertVectorGroup operation, CancellationToken cancellationToken = default);
}
/// <summary>Register during InitializeAsync only. The host owns and revokes all registrations as one scope.</summary>
public interface IPluginContext
{
    PluginIdentity Identity { get; }
    string ApiVersion { get; }
    IPluginDocumentGateway Documents { get; }
    CancellationToken Stopping { get; }
    void RegisterCommand(PluginCommand command);
    void ContributeMenu(PluginMenuContribution contribution);
}
/// <summary>Trusted managed code. All callbacks run on workers and must cooperate with cancellation.
/// Dispose must release the plugin's own resources; assembly unload is not promised.</summary>
public interface IPlugin : IAsyncDisposable
{
    PluginIdentity Identity { get; }
    ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken);
}

/// <summary>Starts the desktop session on the host's entry thread after explicit bundle approval.</summary>
public interface IDesktopExtension
{
    void Run(string[] arguments, PluginIdentity identity, string bundleSha256);
}
