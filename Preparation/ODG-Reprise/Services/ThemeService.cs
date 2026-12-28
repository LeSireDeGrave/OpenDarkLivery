using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenDarkLivery.Candidate.Services;

public enum ThemeMode
{
    System,
    Light,
    Sport,
    RallyDark
}

public interface IThemePreferenceStore
{
    ThemeMode Load();
    void Save(ThemeMode mode);
}

public interface IThemeService
{
    ThemeMode CurrentMode { get; }
    event Action<ThemeMode>? ThemeChanged;
    void SetMode(ThemeMode mode);
    void ToggleLightSport();
}

public sealed class ThemeService : IThemeService
{
    private readonly IThemePreferenceStore _store;
    private readonly Action<ThemeMode> _applyTheme;

    public ThemeService(IThemePreferenceStore store, Action<ThemeMode> applyTheme)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _applyTheme = applyTheme ?? throw new ArgumentNullException(nameof(applyTheme));
        CurrentMode = _store.Load();
        _applyTheme(CurrentMode);
    }

    public ThemeMode CurrentMode { get; private set; }
    public event Action<ThemeMode>? ThemeChanged;

    public void SetMode(ThemeMode mode)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (CurrentMode == mode)
            return;

        _store.Save(mode);
        // Applying a variant can synchronously trigger a Windows color notification.
        // Its handler must see the new preference before it decides to follow Windows.
        CurrentMode = mode;
        _applyTheme(mode);
        ThemeChanged?.Invoke(mode);
    }

    public void ToggleLightSport() =>
        SetMode(CurrentMode == ThemeMode.Sport ? ThemeMode.Light : ThemeMode.Sport);
}

public sealed class JsonThemePreferenceStore : IThemePreferenceStore
{
    private readonly string _filePath;

    public JsonThemePreferenceStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Le chemin des préférences est obligatoire.", nameof(filePath));
        _filePath = filePath;
    }

    public ThemeMode Load()
    {
        if (!File.Exists(_filePath))
            return ThemeMode.System;

        try
        {
            if (JsonNode.Parse(File.ReadAllText(_filePath)) is not JsonObject preferences ||
                preferences["Theme"] is not JsonValue value || !value.TryGetValue<string>(out var stored))
                return ThemeMode.System;

            var mode = stored?.Trim().ToUpperInvariant() switch
            {
                "LIGHT" or "CLAIR" => ThemeMode.Light,
                "RALLYDARK" => ThemeMode.RallyDark,
                "SPORT" or "DARK" or "SOMBRE" or "BORDEAUX DOUX" or "BORDEAUXDOUX" or "SOFTBORDEAUX" or "BORDEAUX" => ThemeMode.Sport,
                _ => ThemeMode.System
            };
            if (stored != mode.ToString())
            {
                try { Write(preferences, mode); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return mode;
        }
        catch (JsonException)
        {
            return ThemeMode.System;
        }
        catch (IOException)
        {
            return ThemeMode.System;
        }
        catch (UnauthorizedAccessException)
        {
            return ThemeMode.System;
        }
    }

    public void Save(ThemeMode mode)
    {
        JsonObject preferences;
        try
        {
            preferences = File.Exists(_filePath) && JsonNode.Parse(File.ReadAllText(_filePath)) is JsonObject existing
                ? existing : new JsonObject();
        }
        catch (JsonException) { preferences = new JsonObject(); }
        Write(preferences, mode);
    }

    private void Write(JsonObject preferences, ThemeMode mode)
    {
        preferences["Theme"] = mode.ToString();
        var destination = Path.GetFullPath(_filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, preferences.ToJsonString());
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
