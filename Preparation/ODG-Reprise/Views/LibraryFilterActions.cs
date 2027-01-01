// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;

namespace OpenDarkLivery.Candidate.Views;

internal static class LibraryFilterActions
{
    internal static Button AttachClear(TextBox search, string name, string label)
    {
        var clear = OpenDarkIcons.Button("close", label);
        clear.Name = name;
        clear.Classes.Add("od-small");
        clear.Click += (_, _) => { search.Clear(); search.Focus(); };
        search.InnerRightContent = clear;
        search.TextChanged += (_, _) => clear.IsVisible = !string.IsNullOrEmpty(search.Text);
        clear.IsVisible = !string.IsNullOrEmpty(search.Text);
        return clear;
    }

    internal static Button Reset(string name, Action action)
    {
        var reset = Reset(name);
        reset.Click += (_, _) => action();
        return reset;
    }

    internal static Button Reset(string name)
    {
        var reset = OpenDarkIcons.Button("reset", "Réinitialiser");
        reset.Name = name;
        reset.Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
            Children = { new OpenDarkIcon { Key = "reset", Width = 16, Height = 16 }, new TextBlock { Text = "Réinitialiser" } } };
        return reset;
    }
}
