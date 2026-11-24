using System.Collections.Generic;
using Avalonia.Input;

namespace OpenDarkLivery.Candidate.ViewModels;

/// <summary>Immutable defaults keyed by stable ID; future profiles must store overrides separately.</summary>
public static class CommandShortcuts
{
    public static IReadOnlyList<(string Id, KeyGesture Gesture)> EditDefaults(bool macOS)
    {
        var primary = macOS ? KeyModifiers.Meta : KeyModifiers.Control;
        return new[] {
            ("edit.copy", new KeyGesture(Key.C, primary)), ("edit.cut", new KeyGesture(Key.X, primary)),
            ("edit.paste", new KeyGesture(Key.V, primary)), ("edit.duplicate", new KeyGesture(Key.D, primary)),
            ("object.lock", new KeyGesture(Key.L, primary)), ("object.unlock", new KeyGesture(Key.L, primary | KeyModifiers.Shift))
        };
    }
    public static bool TryGetEditCommand(Key key, KeyModifiers modifiers, out string id)
    {
        foreach (var entry in EditDefaults(modifiers.HasFlag(KeyModifiers.Meta)))
            if (entry.Gesture.Key == key && entry.Gesture.KeyModifiers == modifiers) { id = entry.Id; return true; }
        id = ""; return false;
    }
    public static IReadOnlyList<(string Id, KeyGesture Gesture)> FileDefaults(bool macOS)
    {
        var primary = macOS ? KeyModifiers.Meta : KeyModifiers.Control;
        return new[]
        {
            ("file.new", new KeyGesture(Key.N, primary)),
            ("file.open", new KeyGesture(Key.O, primary)),
            ("file.save", new KeyGesture(Key.S, primary)),
            ("file.saveAs", new KeyGesture(Key.S, primary | KeyModifiers.Shift))
        };
    }
}
