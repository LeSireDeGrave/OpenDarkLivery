using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDarkLivery.Candidate.Core;

public interface ICoalescibleCommand { bool TryCoalesce(ICommand newer); }

public sealed class UndoableAction : ICommand
{
    // The operation itself already publishes its pixel changes via the document.
    internal bool NotifiesDocument { get; init; }
    private readonly Action _redo;
    private readonly Action _undo;
    public UndoableAction(string name, Action undo, Action redo)
    {
        Name = name; _undo = undo; _redo = redo;
    }
    public string Name { get; }
    public void Execute() => _redo();
    public void Undo() => _undo();
}

public sealed class HistoryTransaction
{
    private readonly List<ICommand> _commands = new();
    public string Name { get; }
    public HistoryTransaction(string name) => Name = name;
    public void AddExecuted(ICommand command) => _commands.Add(command);
    public bool Commit(IHistory history)
    {
        if (_commands.Count == 0) return false;
        history.Record(new CompositeCommand(Name, _commands.ToArray())); return true;
    }
    private sealed class CompositeCommand : ICommand
    {
        private readonly IReadOnlyList<ICommand> _commands;
        public CompositeCommand(string name, IReadOnlyList<ICommand> commands) { Name = name; _commands = commands; }
        public string Name { get; }
        public void Execute() { foreach (var command in _commands) command.Execute(); }
        public void Undo() { for (var i = _commands.Count - 1; i >= 0; i--) _commands[i].Undo(); }
    }
}

public sealed class ShapeConversionHistoryCommand : ICommand
{
    private readonly IDocument _document;
    private readonly IReadOnlyList<ShapeConversionMutation> _mutations;
    private readonly Action<IReadOnlyList<IShape>>? _select;
    public ShapeConversionHistoryCommand(IDocument document, IReadOnlyList<ShapeConversionMutation> mutations,
        Action<IReadOnlyList<IShape>>? select = null)
    { _document = document; _mutations = mutations; _select = select; }
    public string Name => "Convertir en chemin";
    public void Execute()
    {
        foreach (var item in _mutations.OrderByDescending(item => item.Location.Index))
        {
            DocumentHierarchyLocator.Find(_document, item.Source)?.RemoveAtIndex();
            for (var offset = item.Replacements.Count - 1; offset >= 0; offset--) item.Location.Insert(item.Location.Index, item.Replacements[offset]);
        }
        _document.NotifyModified(); _select?.Invoke(_mutations.SelectMany(item => item.Replacements).ToArray());
    }
    public void Undo()
    {
        foreach (var item in _mutations.OrderByDescending(item => item.Location.Index))
        {
            foreach (var replacement in item.Replacements.Reverse()) DocumentHierarchyLocator.Find(_document, replacement)?.RemoveAtIndex();
            item.Location.Insert(item.Location.Index, item.Source);
        }
        _document.NotifyModified(); _select?.Invoke(_mutations.Select(item => item.Source).ToArray());
    }
}

public sealed class GroupingHistoryCommand : ICommand
{
    private readonly IDocument _document; private readonly IGroupShape _group;
    private readonly IReadOnlyList<(IShape Shape, DocumentNodeLocation Location)> _children;
    private readonly DocumentNodeLocation _groupLocation; private readonly bool _groupedAfter;
    private readonly DocumentAffine[] _groupedTransforms;
    private readonly Action<IReadOnlyList<IShape>>? _select;
    public GroupingHistoryCommand(IDocument document, IGroupShape group,
        IReadOnlyList<(IShape Shape, DocumentNodeLocation Location)> children, DocumentNodeLocation groupLocation,
        bool groupedAfter, Action<IReadOnlyList<IShape>>? select = null,
        IReadOnlyDictionary<IShape,DocumentAffine>? groupedTransforms = null)
    { _document = document; _group = group; _children = children; _groupLocation = groupLocation; _groupedAfter = groupedAfter; _select = select;
        _groupedTransforms = children.Select(c => groupedTransforms != null ? groupedTransforms[c.Shape] :
            ReferenceEquals(AffineGeometry.Parent(c.Shape),group) ? c.Shape.DocumentTransform : group.DocumentTransform.Inverse()*c.Shape.DocumentTransform).ToArray();
    }
    public string Name => _groupedAfter ? "Grouper" : "Dégrouper";
    public void Execute() { if (_groupedAfter) Group(); else Ungroup(); }
    public void Undo() { if (_groupedAfter) Ungroup(); else Group(); }
    private void Group()
    {
        using var timing = InteractionPerformance.Measure("Grouping.History.Group");
        using var documentUpdate = (_document as Document)?.DeferStateChanges();
        using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Leaves(_document));
        DocumentNodeLocation[] locations;
        using (var hierarchy = new DocumentHierarchyReadScope())
            locations = _children.Select(item => DocumentHierarchyLocator.Find(_document, item.Shape))
                .Where(location => location != null).Cast<DocumentNodeLocation>()
                .OrderByDescending(location => location.Index).ToArray();
        // Descending sibling indices stay valid through the mutation.
        foreach (var location in locations) location.RemoveAtIndex();
        for(var i=0;i<_children.Count;i++)_children[i].Shape.DocumentTransform=_groupedTransforms[i];
        foreach (var item in _children.OrderBy(item => item.Location.Index)) _group.AddChild(item.Shape);
        _groupLocation.Insert(_groupLocation.Index, (IShape)_group); _select?.Invoke(new[] { (IShape)_group }); _document.NotifyModified();
    }
    private void Ungroup()
    {
        using var timing = InteractionPerformance.Measure("Grouping.History.Ungroup");
        using var documentUpdate = (_document as Document)?.DeferStateChanges();
        using var resolution = new CloneSourceResolutionScope(LinkedCloneService.Leaves(_document));
        DocumentHierarchyLocator.Find(_document, (IShape)_group)?.RemoveAtIndex();
        foreach (var item in _children.OrderBy(item => item.Location.Index)) _group.RemoveChild(item.Shape);
        for(var i=0;i<_children.Count;i++)_children[i].Shape.DocumentTransform=_group.DocumentTransform*_groupedTransforms[i];
        foreach (var item in _children.OrderBy(item => item.Location.Index)) item.Location.Insert(item.Location.Index, item.Shape);
        _select?.Invoke(_children.OrderBy(item => item.Location.Index).Select(item => item.Shape).ToArray()); _document.NotifyModified();
    }
}
