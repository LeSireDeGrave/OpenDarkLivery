using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void InitializeFileCommands()
    {
        void Add(string id, string name, MenuItem menu, Action execute, Func<bool>? enabled = null)
        {
            var command = new UiCommand(execute, enabled);
            UiCommands.Register(id, command, name, id.StartsWith("file.", StringComparison.Ordinal) ? "Fichier" : "Édition");
            menu.Command = command;
        }
        Add("file.new", "Nouveau", NewProjectMenu, () => OnNewClick(this, new RoutedEventArgs()));
        Add("file.open", "Ouvrir", OpenProjectMenu, () => OnOpenProjectClick(this, new RoutedEventArgs()), () => !_odlIoBusy);
        Add("file.recover", "Récupérer un projet", RecoverProjectMenu, () => _ = OfferProjectRecoveryAsync(false), () => !_odlIoBusy);
        InitializeRecentFilesMenu();
        var save = new UiCommand(() => RunOdlSave(false), () => !_odlIoBusy);
        UiCommands.Register("file.save", save, "Enregistrer", "Fichier");
        SaveProjectMenu.Command = save;
        Add("file.saveAs", "Enregistrer sous", SaveAsProjectMenu, () => OnSaveProjectAsClick(this, new RoutedEventArgs()), () => !_odlIoBusy);
        Add("edit.undo", "Annuler", UndoMenuItem, Undo, () => _viewModel?.Document.History.CanUndo == true);
        Add("edit.redo", "Rétablir", RedoMenuItem, Redo, () => _viewModel?.Document.History.CanRedo == true);
        var menus = new[] { NewProjectMenu, OpenProjectMenu, SaveProjectMenu, SaveAsProjectMenu };
        var defaults = CommandShortcuts.FileDefaults(OperatingSystem.IsMacOS());
        for (var i = 0; i < defaults.Count; i++)
        {
            menus[i].InputGesture = defaults[i].Gesture;
            KeyBindings.Add(new KeyBinding { Gesture = defaults[i].Gesture, Command = UiCommands.FindCommand(defaults[i].Id)! });
        }
        // Preserve the previously supported macOS Control+S alias.
        if (OperatingSystem.IsMacOS())
            KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = UiCommands.FindCommand("file.save")! });
        UndoMenuItem.InputGesture = new KeyGesture(Key.Z, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        RedoMenuItem.InputGesture = OperatingSystem.IsMacOS()
            ? new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift)
            : new KeyGesture(Key.Y, KeyModifiers.Control);
    }
}
