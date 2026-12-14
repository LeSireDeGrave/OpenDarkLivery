using System;
using OpenDarkLivery.Candidate.Core;
using InputCommand = System.Windows.Input.ICommand;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed class UiCommand : InputCommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;
    private Func<bool>? _contextEnabled;
    private Action? _beforeExecute;
    internal string? DiagnosticId { get; set; }

    public UiCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        using var read = new DocumentHierarchyReadScope();
        return (_canExecute?.Invoke() ?? true) && (_contextEnabled?.Invoke() ?? true);
    }

    internal void SetContext(Action? beforeExecute, Func<bool>? enabled)
    {
        _beforeExecute = beforeExecute;
        _contextEnabled = enabled;
    }

    public void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        if (DiagnosticId is { } id) OpenDarkLivery.Candidate.Services.CrashDiagnosticsRuntime.Current?.RecordCommand(id);
        _beforeExecute?.Invoke();
        _execute();
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class MainWindowCommands
{
    private readonly System.Collections.Generic.Dictionary<string, CommandDescriptor> _registered = new(StringComparer.Ordinal);
    public System.Collections.Generic.IReadOnlyCollection<CommandDescriptor> Commands => _registered.Values;

    public void Register(string id, InputCommand command, string? name = null, string? category = null, Func<bool>? active = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(command);
        if (_registered.ContainsKey(id)) throw new ArgumentException($"Command ID already registered: {id}", nameof(id));
        _registered.Add(id, new CommandDescriptor(id, name ?? id, category ?? id.Split('.')[0], command, active));
        OpenDarkLivery.Candidate.Services.CrashDiagnosticsRuntime.Current?.RegisterCommand(id);
        if (command is UiCommand ui) ui.DiagnosticId = id;
    }

    // Call on the UI thread. Availability is queried again at execution time.
    internal Func<bool>? IsCurrentDocument { get; set; }
    public bool TryExecute(string id) => (IsCurrentDocument?.Invoke() ?? true) &&
        _registered.TryGetValue(id, out var entry) && entry.TryExecute();
    // Scoped contributors must never remove another owner's replacement command.
    internal bool Unregister(string id, InputCommand expected)
    {
        if (!_registered.TryGetValue(id, out var entry) || !ReferenceEquals(entry.Command, expected)) return false;
        _registered.Remove(id);
        return true;
    }
    public MainWindowCommands(
        Action<ShapeType> createShape,
        Action deleteSelection,
        Action duplicateSelection,
        Action centerSelection,
        Action selectAll,
        Action clearSelection,
        Action zoomIn,
        Action zoomOut,
        Action? resetSelection = null,
        Action<ShapeArrangementOperation>? arrangeSelection = null,
        Func<ShapeArrangementOperation, bool>? canArrangeSelection = null,
        Action? groupSelection = null,
        Func<bool>? canGroupSelection = null,
        Action? ungroupSelection = null,
        Func<bool>? canUngroupSelection = null,
        Action<MirrorDirection>? mirrorSelection = null,
        Action<bool>? beginSymmetry = null,
        Action? completeSymmetry = null,
        Action? cancelSymmetry = null)
    {
        CreateShape = new ShapeCreationCommand(createShape);
        DeleteSelection = new UiCommand(deleteSelection);
        DuplicateSelection = new UiCommand(duplicateSelection);
        CenterSelection = new UiCommand(centerSelection);
        SelectAll = new UiCommand(selectAll);
        ClearSelection = new UiCommand(clearSelection);
        ZoomIn = new UiCommand(zoomIn);
        ZoomOut = new UiCommand(zoomOut);
        ResetSelection = new UiCommand(resetSelection ?? (() => { }));
        ArrangeSelection = new ShapeArrangementCommand(
            arrangeSelection ?? (_ => { }),
            canArrangeSelection ?? (_ => false));
        GroupSelection = new UiCommand(groupSelection ?? (() => { }), canGroupSelection);
        UngroupSelection = new UiCommand(ungroupSelection ?? (() => { }), canUngroupSelection);
        MirrorHorizontal = new UiCommand(() => mirrorSelection?.Invoke(MirrorDirection.Horizontal));
        MirrorVertical = new UiCommand(() => mirrorSelection?.Invoke(MirrorDirection.Vertical));
        CreateSymmetry = new UiCommand(() => beginSymmetry?.Invoke(false));
        EditSymmetry = new UiCommand(() => beginSymmetry?.Invoke(true));
        CompleteSymmetry = new UiCommand(() => completeSymmetry?.Invoke());
        CancelSymmetry = new UiCommand(() => cancelSymmetry?.Invoke());
        Register("edit.delete", DeleteSelection, "Supprimer la sélection", "Édition");
        Register("edit.duplicate", DuplicateSelection, "Dupliquer", "Édition");
        Register("selection.selectAll", SelectAll, "Tout sélectionner", "Sélection");
        Register("object.reset", ResetSelection, "Réinitialiser la forme", "Organisation");
        Register("object.mirror.horizontal", MirrorHorizontal, "Miroir horizontal", "Organisation");
        Register("object.mirror.vertical", MirrorVertical, "Miroir vertical", "Organisation");
        Register("path.symmetry.create", CreateSymmetry, "Dessiner en symétrie", "Géométrie");
        Register("path.symmetry.edit", EditSymmetry, "Éditer la symétrie", "Géométrie");
        Register("path.symmetry.apply", CompleteSymmetry, "Appliquer la symétrie", "Géométrie");
        Register("path.symmetry.cancel", CancelSymmetry, "Annuler la symétrie", "Géométrie");
    }

    public InputCommand CreateShape { get; }
    public InputCommand DeleteSelection { get; }
    public InputCommand DuplicateSelection { get; }
    public InputCommand CenterSelection { get; }
    public InputCommand SelectAll { get; }
    public InputCommand ClearSelection { get; }
    public InputCommand ZoomIn { get; }
    public InputCommand ZoomOut { get; }
    public InputCommand ResetSelection { get; }
    public ShapeArrangementCommand ArrangeSelection { get; }
    public UiCommand GroupSelection { get; }
    public UiCommand UngroupSelection { get; }
    public UiCommand MirrorHorizontal { get; }
    public UiCommand MirrorVertical { get; }
    public UiCommand CreateSymmetry { get; }
    public UiCommand EditSymmetry { get; }
    public UiCommand CompleteSymmetry { get; }
    public UiCommand CancelSymmetry { get; }
    public InputCommand? FindCommand(string id) => _registered.TryGetValue(id, out var entry) ? entry.Command : null;

}

public sealed class ShapeArrangementCommand : InputCommand
{
    private readonly Action<ShapeArrangementOperation> _execute;
    private readonly Func<ShapeArrangementOperation, bool> _canExecute;

    public ShapeArrangementCommand(
        Action<ShapeArrangementOperation> execute,
        Func<ShapeArrangementOperation, bool> canExecute)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute ?? throw new ArgumentNullException(nameof(canExecute));
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) =>
        parameter is ShapeArrangementOperation operation && _canExecute(operation);

    public void Execute(object? parameter)
    {
        if (parameter is not ShapeArrangementOperation operation || !CanExecute(operation))
            return;
        _execute(operation);
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class ShapeCreationCommand : InputCommand
{
    private readonly Action<ShapeType> _execute;

    public ShapeCreationCommand(Action<ShapeType> execute) =>
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));

    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) =>
        parameter is ShapeType type && (type == ShapeType.Path || ShapeCatalog.Get(type).IsUiCreatable);

    public void Execute(object? parameter)
    {
        if (parameter is not ShapeType type || !CanExecute(type))
            throw new ArgumentException("Une forme créable est requise.", nameof(parameter));
        _execute(type);
    }
}
