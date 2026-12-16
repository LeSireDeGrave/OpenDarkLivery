// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpenDarkLivery.Candidate.Views;

internal sealed record PersonalLibraryEdit(string Name, string Category, string Description, string Tags, bool Favorite);
internal static class PersonalLibraryEntryDialog
{
    internal static async Task<PersonalLibraryEdit?> Edit(Window owner, string name, string category, string description, string[] categories, bool categoryOnly = false, bool updating = false, string tags = "", bool favorite = false)
    {
        var window = WindowUx.Dialog("Library." + (categoryOnly ? "NewCategory" : updating ? "Edit" : "Add"), 440); window.Name = "PersonalLibraryEntryDialog";
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        var input = new TextBox { Name = "LibraryEntryName", Text = name, MaxLength = categoryOnly ? 80 : 120 };
        body.Children.Add(WindowUx.Label("Library.Name")); body.Children.Add(input);
        var categoryInput = new TextBox { Name = "LibraryEntryCategory", Text = category, MaxLength = 80 };
        var descriptionInput = new TextBox { Name = "LibraryEntryDescription", Text = description, MaxLength = 4096, AcceptsReturn = true, MinHeight = 64, TextWrapping = TextWrapping.Wrap };
        var tagsInput = new TextBox { Name = "LibraryEntryTags", Text = tags, MaxLength = 512 };
        var favoriteInput = new CheckBox { Name = "LibraryEntryFavorite", Content = WindowUx.Text("Library.Favorite"), IsChecked = favorite };
        if (!categoryOnly)
        {
            body.Children.Add(WindowUx.Label("Library.CategoryPath")); body.Children.Add(categoryInput);
            var existing = new ComboBox { ItemsSource = categories, PlaceholderText = WindowUx.Text("Library.ExistingCategory"), HorizontalAlignment = HorizontalAlignment.Stretch };
            existing.SelectionChanged += (_, _) => { if (existing.SelectedItem is string value) categoryInput.Text = value; }; body.Children.Add(existing);
            body.Children.Add(WindowUx.Label("Library.Description")); body.Children.Add(descriptionInput);
            body.Children.Add(WindowUx.Label("Library.Tags")); body.Children.Add(tagsInput);
            body.Children.Add(favoriteInput);
            body.Children.Add(WindowUx.Label("Library.Portability"));
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = WindowUx.Action("Library.Cancel", isCancel: true); cancel.Click += (_, _) => window.Close();
        var save = WindowUx.Action("Library.Save", "LibraryEntrySave", isDefault: true); save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        input.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        save.Click += (_, _) => window.Close(new PersonalLibraryEdit(input.Text!.Trim(), categoryInput.Text?.Trim() ?? "",
            descriptionInput.Text?.Trim() ?? "", tagsInput.Text?.Trim() ?? "", favoriteInput.IsChecked == true));
        actions.Children.Add(cancel); actions.Children.Add(save); body.Children.Add(actions); window.Content = body; WindowUx.Prepare(window);
        window.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return await window.ShowDialog<PersonalLibraryEdit?>(owner);
    }
    internal static async Task<bool> Confirm(Window owner, string text)
    {
        var window = WindowUx.Dialog("Library.Delete", 420); var body = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = WindowUx.Action("Library.Cancel", isCancel: true); cancel.Click += (_, _) => window.Close(false);
        var remove = WindowUx.Action("Library.Delete"); remove.Click += (_, _) => window.Close(true);
        actions.Children.Add(cancel); actions.Children.Add(remove); body.Children.Add(actions); window.Content = body; WindowUx.Prepare(window);
        return await window.ShowDialog<bool>(owner);
    }
    internal static async Task Message(Window owner, string title, string text)
    {
        var window = WindowUx.Dialog("Library.Properties", 440); var body = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var close = new Button { Content = "OK", IsDefault = true, IsCancel = true }; close.Click += (_, _) => window.Close(); body.Children.Add(close);
        window.Content = body; WindowUx.Prepare(window); await window.ShowDialog(owner);
    }
}
