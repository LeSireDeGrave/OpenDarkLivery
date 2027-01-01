// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Services;

public sealed record ShellPreferences(string Language, IReadOnlyList<string> RecentColors,
    EditingGuidePreferences? EditingGuides = null, IReadOnlyList<string>? RecentFiles = null, DocumentBackgroundMode DocumentBackground = DocumentBackgroundMode.Auto, FileBrowserWindowSize? FileBrowser = null,
    IReadOnlyList<DockSide>? HiddenDockSides = null, Dictionary<string, int>? TemplateOrientations = null,
    bool Studio3dEnabled = false, RecentProjectInfo[]? RecentProjects = null, FirstRunSettings? FirstRun = null);
public enum FirstRunState { NeverPresented, Completed, Skipped }
public sealed record FirstRunSettings(FirstRunState State, string[] Selected, Dictionary<string,string> Roots);
public sealed record FileBrowserWindowSize(double Width = 1180, double Height = 720)
{
    public static FileBrowserWindowSize Normalize(FileBrowserWindowSize? size) => new(
        double.IsFinite(size?.Width ?? double.NaN) ? Math.Clamp(size!.Width, 960, 2400) : 1180,
        double.IsFinite(size?.Height ?? double.NaN) ? Math.Clamp(size!.Height, 540, 1600) : 720);
}
public sealed class ShellPreferenceStore(string path)
{
    private bool unreadable;
    public ShellPreferences Load()
    {
        try
        {
            var value=JsonSerializer.Deserialize<ShellPreferences>(File.ReadAllText(path));
            return Normalize(value??new("fr",Array.Empty<string>()));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        {
            unreadable = e is not (FileNotFoundException or DirectoryNotFoundException);
            return new("fr",Array.Empty<string>());
        }
    }
    public static ShellPreferences Normalize(ShellPreferences value)=>new(
        App.GetAvailableLanguages().Contains(value.Language)?value.Language:"fr",
        (value.RecentColors??Array.Empty<string>()).Where(c=>VectorColor.TryParse(c,out _)).Select(c=>VectorColor.Parse(c).ToHex()).Distinct().Take(OpenDarkLivery.Candidate.ViewModels.RecentColorService.MaximumCount).ToArray(),
        value.EditingGuides ?? new(), RecentFileService.Normalize(value.RecentFiles,value.RecentProjects),
        Enum.IsDefined(value.DocumentBackground) ? value.DocumentBackground : DocumentBackgroundMode.Auto, FileBrowserWindowSize.Normalize(value.FileBrowser),
        (value.HiddenDockSides??Array.Empty<DockSide>()).Where(side=>Enum.IsDefined(side)).Distinct().ToArray(),
        value.TemplateOrientations?.Where(item => !string.IsNullOrWhiteSpace(item.Key) && item.Value is >= 1 and <= 3)
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal), value.Studio3dEnabled,value.RecentProjects,value.FirstRun);
    public bool Save(ShellPreferences value)
    {
        if (unreadable) return false;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(temporary,JsonSerializer.Serialize(Normalize(value)));
            File.Move(temporary,path,true);return true;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }
}
