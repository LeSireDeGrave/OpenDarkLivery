// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace OpenDarkLivery.App;

public sealed class NativeProjectDialogs(Window owner) : IProjectDialogs
{
    private static FilePickerFileType ProjectType => new("Projet OpenDarkLivery") { Patterns = new[] { "*.odl" } };
    public async Task<string?> PickOpenAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "Ouvrir un projet", AllowMultiple = false, FileTypeFilter = new[] { ProjectType } });
        if (files.Count == 0) return null;
        using var file = files[0];
        return file.TryGetLocalPath() ?? throw new NotSupportedException("Choisissez un fichier local pour ouvrir ce projet.");
    }
    public async Task<string?> PickSaveAsync(string suggestedName)
    {
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer le projet", SuggestedFileName = suggestedName, DefaultExtension = "odl",
            FileTypeChoices = new[] { ProjectType }, ShowOverwritePrompt = false
        });
        return file == null ? null : file.TryGetLocalPath() ?? throw new NotSupportedException("Choisissez un emplacement local pour un enregistrement sécurisé.");
    }
    public async Task<UnsavedChoice> ConfirmUnsavedAsync(string name) => await ChoiceAsync("Modifications non enregistrées",
        "Enregistrer les modifications de « " + name + " » avant de continuer ?",
        ("Enregistrer", "save"), ("Abandonner les modifications", "discard"), ("Annuler", "cancel")) switch
    { "save" => UnsavedChoice.Save, "discard" => UnsavedChoice.Discard, _ => UnsavedChoice.Cancel };
    public async Task<bool> ConfirmOverwriteAsync(string path) => await ChoiceAsync("Remplacer le fichier ?",
        "Ce fichier existe déjà :\n" + path + "\nLe remplacer avec le projet actuel ?",
        ("Remplacer", "replace"), ("Annuler", "cancel")) == "replace";
    public async Task ShowErrorAsync(string message) => _ = await ChoiceAsync("Opération impossible", message, ("Fermer", "cancel"));
    private async Task<string?> ChoiceAsync(string title, string message, params (string Text, string Value)[] choices)
    {
        var dialog = new Window
        {
            Title = title, Width = 520, MaxWidth = Math.Max(320, owner.Bounds.Width),
            SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var choice in choices)
        {
            var button = new Button { Content = choice.Text, Margin = new Thickness(4), IsCancel = choice.Value == "cancel" };
            button.Click += (_, _) => dialog.Close(choice.Value);
            buttons.Children.Add(button);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 }, buttons }
        };
        // Closing the dialog's X returns null, which always means cancel, never discard/save.
        return await dialog.ShowDialog<string?>(owner);
    }
}
