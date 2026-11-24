using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public static class LayerShortcutPolicy
{
    public static bool TryGetDirection(Key key, KeyModifiers modifiers, out LayerNavigationDirection direction)
    {
        direction = default;
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0) return false;
        if (key is Key.OemPlus or Key.Add)
        {
            direction = LayerNavigationDirection.Next;
            return true;
        }
        if (key is Key.OemMinus or Key.Subtract)
        {
            direction = LayerNavigationDirection.Previous;
            return true;
        }
        return false;
    }
}
