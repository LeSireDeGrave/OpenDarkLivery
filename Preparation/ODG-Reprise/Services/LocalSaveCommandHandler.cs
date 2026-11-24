using System;
using System.Text.Json;
using System.Threading.Tasks;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Explicit desktop command allowlist; other registry entries are never exposed.</summary>
internal sealed class LocalSaveCommandHandler(MainWindowCommands commands, Func<string, bool> available)
{
    internal const int MaxBodyBytes = 256;

    internal static bool IsAllowed(string? id) => StreamDeckCommandCatalog.Contains(id);

    internal static bool TryParseCommand(ReadOnlyMemory<byte> body, out string? commandId)
    {
        commandId = null;
        if (body.Length is 0 or > MaxBodyBytes) return false;
        try
        {
            using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 2 });
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
            var count = 0;
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (++count != 1 || property.Name != "commandId" ||
                    property.Value.ValueKind != JsonValueKind.String || !IsAllowed(property.Value.GetString())) return false;
            }
            if (count != 1) return false;
            commandId = json.RootElement.GetProperty("commandId").GetString();
            return true;
        }
        catch (JsonException) { return false; }
    }

    // All registry access and availability checks occur on the UI thread.
    internal async Task<int> ExecuteAsync(string commandId = "file.save")
    {
        if (!IsAllowed(commandId)) return 400;
        var command = commands.FindCommand(commandId);
        if (!available(commandId) || command == null || !command.CanExecute(null)) return 409;
        if (commandId == "file.save")
            return command is SaveCommand save && await save.ExecuteAsync() ? 200 : 500;
        command.Execute(null);
        // Dialog commands acknowledge workflow dispatch, not the user's eventual choice.
        return 200;
    }
}
