using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Services;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed partial class ObjectBrowserViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IDocument _document;
    private readonly ISelectionService _selectionService;
    private readonly Dictionary<IShape, ObjectBrowserShapeRowViewModel> _shapeRows = new();
    private readonly List<ILayer> _subscribedLayers = new();
    private readonly HashSet<Guid> _collapsedGroups = new();
    private readonly HashSet<Guid> _expandedLayers = new();
    private readonly HashSet<string> _collapsedLayerGroups = new(StringComparer.Ordinal);
    private LiveryLayerSettings[]? _lastLayerSettings;
    private int _totalObjectCount;
    private int _selectedObjectCount;
    private int _refreshDepth;
    private bool _rowsPending, _statePending;
    private bool _fullLayerStructure;
    private bool _technicalOnly;

    internal IDisposable DeferRefresh()
    {
        _refreshDepth++;
        return new RefreshScope(this);
    }
    private sealed class RefreshScope(ObjectBrowserViewModel owner) : IDisposable
    {
        private ObjectBrowserViewModel? _owner = owner;
        public void Dispose()
        {
            var target = _owner; _owner = null;
            if (target == null || --target._refreshDepth != 0) return;
            var rows = target._rowsPending; var state = target._statePending;
            target._rowsPending = target._statePending = false;
            if (rows) target.RebuildRows();
            else if (state) target.OnDocumentStateChanged(null, EventArgs.Empty);
        }
    }

    internal Func<ILayer, bool, Avalonia.Media.Imaging.Bitmap?>? ThumbnailFactory {get;set;}

    public ObjectBrowserViewModel(IDocument document, ISelectionService selectionService)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _selectionService = selectionService ?? throw new ArgumentNullException(nameof(selectionService));
        Rows = new ObservableCollection<object>();
        _document.Layers.CollectionChanged += OnLayersChanged;
        _document.StateChanged += OnDocumentStateChanged;
        _selectionService.SelectionChanged += OnSelectionChanged;
        RebuildRows();
    }

    private void OnDocumentStateChanged(object? sender, EventArgs e)
    {
        using var performance=OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ObjectBrowser.DocumentStateChanged");
        if (_refreshDepth > 0) { _statePending = true; return; }
        if (_document is Document linkDocument && !ReferenceEquals(_lastTransformLinks, linkDocument.TransformationLinks))
        {
            _lastTransformLinks = linkDocument.TransformationLinks;
            foreach (var group in Rows.OfType<ObjectBrowserLayerGroup>()) group.RefreshLinks(linkDocument);
        }
        PropertyChanged?.Invoke(this, new(nameof(HasLiverySections)));
        PropertyChanged?.Invoke(this, new(nameof(CanCreateBasePaint)));
        var settings = (_document as Document)?.Livery?.LayerSettings;
        if (!ReferenceEquals(settings, _lastLayerSettings))
        {
            var previous = _lastLayerSettings;
            _lastLayerSettings = settings;
            if (!(previous ?? []).Where(item => item.Group != null).Select(item => (item.Layer, item.Group))
                .SequenceEqual((settings ?? []).Where(item => item.Group != null).Select(item => (item.Layer, item.Group))))
            {
                RebuildRows();
                return;
            }
        }
        foreach (var row in Rows.OfType<ObjectBrowserRowViewModel>().ToArray()) row.Refresh();
        foreach (var row in CreationLayers) row.Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? RowsRebuilding;
    public event Action? RowsRebuilt;

    public ObservableCollection<object> Rows { get; }
    private string _query="";
    private int _filter;
    private bool Filtering => _query.Length>0 || _filter>0;
    public string SearchText
    {
        get=>_query;
        set { var next=value?.Trim()??""; if(next!=_query){_query=next;RebuildRows();} }
    }
    public int FilterIndex
    {
        get=>_filter;
        set { if(value>=0&&value!=_filter){_filter=value;RebuildRows();} }
    }
    private bool MatchesRow(ILayer layer,IShape? shape)
    {
        if(!Filtering)return true;
        if(_query.StartsWith('#')?!layer.Color.StartsWith(_query,StringComparison.OrdinalIgnoreCase):
            !(shape?.Name??layer.Name).Contains(_query,StringComparison.CurrentCultureIgnoreCase))return false;
        return _filter switch {
            1=>shape==null,2=>shape is ImageShape,3=>shape is ITextShape,4=>shape is IGroupShape,
            5=>layer.IsLocked||shape?.IsLocked==true,6=>!layer.IsVisible||shape?.IsVisible==false,
            7=>shape is LinkedCloneShape||_document is Document doc&&
                (shape==null?doc.TransformationLinks.Layers.Contains(layer.Id):doc.TransformationLinks.Objects.Contains(shape.Id)),
            _=>true
        };
    }
    public ObservableCollection<ObjectBrowserLayerRowViewModel> CreationLayers { get; } = new();
    internal IDocument Document => _document;
    public bool HasLiverySections => _document is Document { Livery: not null };
    public bool CanCreateBasePaint => _document is Document { Livery: { Paint: null } };
    public bool FullLayerStructure
    {
        get => _fullLayerStructure;
        set
        {
            if (_fullLayerStructure == value) return;
            _fullLayerStructure = value;
            PropertyChanged?.Invoke(this, new(nameof(FullLayerStructure)));
            RebuildRows();
        }
    }

    internal void ToggleTechnicalSection()
    {
        ToggleLayerGroup(TechnicalFolder);
    }

    internal bool LayerIsExpandable(ILayer layer) => VisibleChildren(layer).Any();

    internal bool LayerIsExpanded(ILayer layer) => !HasLiverySections || FullLayerStructure
        ? !_expandedLayers.Contains(layer.Id)
        : _expandedLayers.Contains(layer.Id);

    private void SetLayerExpanded(ILayer layer)
    {
        if (LayerIsExpandable(layer) && !LayerIsExpanded(layer) && !_expandedLayers.Add(layer.Id))
            _expandedLayers.Remove(layer.Id);
    }

    internal void ToggleLayerContents(ILayer layer)
    {
        if (!LayerIsExpandable(layer)) return;
        if (!_expandedLayers.Add(layer.Id)) _expandedLayers.Remove(layer.Id);
        RebuildRows();
    }

    internal void ToggleLayerGroup(string group)
    {
        if (!_collapsedLayerGroups.Add(group)) _collapsedLayerGroups.Remove(group);
        RebuildRows();
    }

    internal void SetTechnicalOnly(bool value)
    {
        if (_technicalOnly == value) return;
        _technicalOnly = value;
        RebuildRows();
    }

    internal bool ShowsVehicleLayers => HasLiverySections && _technicalOnly;

    internal bool IsVehicleLayer(ILayer layer) => _document is Document { Livery: not null } document &&
        !ArtworkLayerRoles.IsCreationLayer(document, layer);

    private IEnumerable<ILayer> LayersForTab(IEnumerable<ILayer> layers) =>
        layers.Where(layer => IsVehicleLayer(layer) == ShowsVehicleLayers);

    private IEnumerable<IShape> VisibleChildren(ILayer layer)
    {
        if (_document is not Document { Livery: { } project } document) return layer.Shapes;
        if (project.IsRasterLayer(layer.Id) || project.IsPaintLayer(layer.Id)) return [];
        if (IsVehicleLayer(layer))
            return layer.Shapes.Count == 1 && layer.Shapes[0] is ImageShape { IsLocked: true } ? [] : layer.Shapes;
        return layer.Shapes.Where(shape => ArtworkLayerRoles.ForShape(document, layer, shape) == ArtworkLayerRole.Decoration);
    }

    public int TotalObjectCount
    {
        get => _totalObjectCount;
        private set => SetField(ref _totalObjectCount, value);
    }

    public int SelectedObjectCount
    {
        get => _selectedObjectCount;
        private set => SetField(ref _selectedObjectCount, value);
    }

    public ILayer ActiveLayer => _document.ActiveLayer;

    public bool SetActiveLayer(ILayer layer)
    {
        if (IsVehicleLayer(layer)) return false;
        if (!ActiveLayerNavigation.TryActivate(_document, layer)) return false;
        foreach (var row in Rows.OfType<ObjectBrowserLayerRowViewModel>()) row.Refresh();
        return true;
    }

    public ILayer CreateLayer() => CreateLayerAt(_document.Layers.Count);

    internal Layer CreateLayerAt(int index, LayerFill? fill = null, string? name = null)
    {
        var previousActive = _document.ActiveLayerId;
        var colors = new[] { "#E25555", "#4E8DD6", "#55A868", "#C77CDA", "#D89B3C", "#45A9A5" };
        var layer = new Layer(name ?? $"Calque {index + 1}", colors[index % colors.Length]) { Fill = fill };
        _document.AddLayer(layer);
        if (index < _document.Layers.Count - 1) _document.MoveLayer(layer, index);
        SetActiveLayer(layer);
        RecordLayerPresence("Créer un calque", layer, index, presentAfter: true, previousActive, layer.Id);
        return layer;
    }

    public ILayer DuplicateLayer(ILayer source)
    {
        var copy = new Layer($"{source.Name} copie", source.Color)
        { Fill = (source as Layer)?.Fill, IsVisible = source.IsVisible,
            ExportVisibility = source.ExportVisibility, BrowserFolder = source.BrowserFolder };
        foreach (var shape in source.Shapes) copy.AddShape(ShapeEditPolicy.UnlockCopy(shape.Clone()));
        TextPathService.RemapCopies(source.Shapes.Zip(copy.Shapes).Select(pair => (pair.First, pair.Second)));
        var previousActive = _document.ActiveLayerId; var index = _document.Layers.IndexOf(source) + 1;
        if (_document is Document { Livery: {} project } document)
        {
            var updated = project.CopyLayerSettings(source, copy);
            if (!ReferenceEquals(updated, project))
            {
                void Apply(bool present)
                {
                    using var rows = DeferRefresh();
                    using var changes = document.DeferStateChanges();
                    if (present)
                    {
                        document.AddLayer(copy);
                        document.MoveLayer(copy, index);
                        document.Livery = updated;
                        if (updated.Settings(copy).Composition?.Graphics?.Adjustment != true) SetActiveLayer(copy);
                    }
                    else
                    {
                        document.Livery = project;
                        document.RemoveLayer(copy);
                        RestoreActive(previousActive);
                    }
                }
                Apply(true);
                document.History.Record(new UndoableAction("Dupliquer un calque", () => Apply(false), () => Apply(true)));
                return copy;
            }
        }
        _document.AddLayer(copy); _document.MoveLayer(copy, index); SetActiveLayer(copy);
        RecordLayerPresence("Dupliquer un calque", copy, index, true, previousActive, copy.Id); return copy;
    }

    public void RemoveLayer(ILayer layer)
    {
        var index = _document.Layers.IndexOf(layer); if (index < 0) return;
        var dependents = TextPathService.DetachDeletedSupports(_document, layer.Shapes);
        var previousActive = _document.ActiveLayerId;
        try { _document.RemoveLayer(layer); }
        catch { dependents.Undo(); throw; }
        var nextActive = _document.ActiveLayerId;
        RecordLayerPresence("Supprimer un calque", layer, index, false, previousActive, nextActive, dependents);
    }
    public bool CanMoveLayer(ILayer layer, int delta)
    {
        var target = _document.Layers.IndexOf(layer) + delta;
        return target >= 0 && target < _document.Layers.Count;
    }
    public void MoveLayer(ILayer layer, int delta)
    {
        if (!CanMoveLayer(layer, delta)) return;
        var before = _document.Layers.IndexOf(layer); var after = before + delta; _document.MoveLayer(layer, after);
        _document.History.Record(new UndoableAction("Réordonner un calque",
            () => _document.MoveLayer(layer, before), () => _document.MoveLayer(layer, after)) { NotifiesDocument = true });
    }

    public void ToggleLayerVisibility(ILayer layer)
        => ChangeVisibility("Modifier la visibilité du calque", [layer], item => !item.IsVisible);
    public void ToggleLayerLocked(ILayer layer)
    {
        if (IsVehicleLayer(layer)) return;
        using var batch = (_document as Document)?.DeferStateChanges();
        var previous = layer.IsLocked; var activeBefore = _document.ActiveLayerId;
        layer.IsLocked = !layer.IsLocked;
        if (ReferenceEquals(layer, _document.ActiveLayer) && !ActiveLayerNavigation.IsValidCreationDestination(layer))
            ActiveLayerNavigation.TryActivateFirstValid(_document);
        var activeAfter = _document.ActiveLayerId;
        _document.History.Record(new UndoableAction("Modifier le verrouillage du calque",
            () => { layer.IsLocked = previous; RestoreActive(activeBefore); },
            () => { layer.IsLocked = !previous; RestoreActive(activeAfter); }) { NotifiesDocument = true });
    }

    public void SelectShape(IShape shape, bool additive = false)
    {
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));

        if (additive)
            _selectionService.Toggle(shape);
        else
            _selectionService.Select(shape);
    }

    public void RefreshShape(IShape shape)
    {
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));
        if (_shapeRows.TryGetValue(shape, out var row))
            row.Refresh();
        foreach (var dependent in _shapeRows.Values.Where(r => r.Shape is LinkedCloneShape clone && clone.SourceId == shape.Id)) dependent.Refresh();
    }

    public void RefreshTree() => RebuildRows();

    public void RevealShape(IShape shape)
    {
        if (DocumentHierarchyLocator.Find(_document, shape) is not { } location) return;
        if (LayerIsExpandable(location.Layer))
        {
            SetLayerExpanded(location.Layer);
            if (FolderOf(location.Layer) is { } group)
                _collapsedLayerGroups.Remove(group);
        }
        foreach (var parent in location.Ancestors) _collapsedGroups.Remove(parent.Id);
        RebuildRows();
    }

    public void ToggleGroup(IGroupShape group)
    {
        if (!_collapsedGroups.Add(group.Id)) _collapsedGroups.Remove(group.Id);
        RebuildRows();
    }

    public void ToggleVisibility(IShape shape)
    {
        var before = ShapeStateCapture.CaptureMany(new[] { shape });
        shape.IsVisible = !shape.IsVisible;
        if (!shape.IsVisible && _selectionService.IsSelected(shape))
            _selectionService.RemoveFromSelection(shape);
        RefreshShape(shape);
        var after = ShapeStateCapture.CaptureMany(new[] { shape });
        _document.History.Record(ShapeStateCapture.Command("Modifier la visibilité", before, after, RebuildRows));
    }

    public void ToggleLocked(IShape shape) => new ShapeLockService(_document, RebuildRows).Set(new[] { shape }, !shape.IsLocked);

    public bool CanMoveShape(IShape shape, int direction)
    {
        var location = DocumentHierarchyLocator.Find(_document, shape)
            ?? throw new InvalidOperationException("La forme n'appartient pas au document.");
        var targetIndex = _document.Layers.IndexOf(location.Layer) + direction;
        return targetIndex >= 0 && targetIndex < _document.Layers.Count &&
            MoveObjectsToLayerRefusal([shape], _document.Layers[targetIndex]) == null;
    }

    public bool MoveShapeToAdjacentLayer(IShape shape, int direction)
    {
        if (!CanMoveShape(shape, direction)) return false;
        var location = DocumentHierarchyLocator.Find(_document, shape)!;
        return MoveShapeToLayer(shape, _document.Layers[_document.Layers.IndexOf(location.Layer) + direction]);
    }

    public bool MoveShapeToLayer(IShape shape, ILayer target)
        => MoveObjectsToLayer([shape], target);

    private void RecordLayerPresence(string name, ILayer layer, int index, bool presentAfter, Guid activeBefore, Guid activeAfter,
        TextPathService.DependentStates? textDependents = null)
    {
        void Add() { _document.AddLayer(layer); if (_document.Layers.IndexOf(layer) != index) _document.MoveLayer(layer, Math.Min(index, _document.Layers.Count - 1)); textDependents?.Undo(); RestoreActive(activeAfter); RebuildRows(); }
        void Remove() { textDependents?.Redo(); if (_document.Layers.Contains(layer)) _document.RemoveLayer(layer); RestoreActive(activeBefore); RebuildRows(); }
        _document.History.Record(new UndoableAction(name, presentAfter ? Remove : Add, presentAfter ? Add : Remove));
    }
    private void RestoreActive(Guid id)
    { if (_document.Layers.Any(layer => layer.Id == id)) _document.ActiveLayerId = id; }

    public void Dispose()
    {
        _document.Layers.CollectionChanged -= OnLayersChanged;
        _document.StateChanged -= OnDocumentStateChanged;
        _selectionService.SelectionChanged -= OnSelectionChanged;
        UnsubscribeLayers();
    }

    private void RebuildRows()
    {
        if (_refreshDepth > 0) { _rowsPending = true; return; }
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ObjectBrowserViewModel.RebuildRows");
        RowsRebuilding?.Invoke();
        try
        {
            ResetFolderStateForDocument();
            _lastTransformLinks = (_document as Document)?.TransformationLinks;
            UnsubscribeLayers();
            Rows.Clear();
            CreationLayers.Clear();
            _shapeRows.Clear();

            var layers = _document.Layers.Reverse().ToArray();
            foreach (var layer in layers)
            {
                layer.Shapes.CollectionChanged += OnShapesChanged;
                layer.PropertyChanged += OnLayerPropertyChanged;
                _subscribedLayers.Add(layer);
                if (_document is Document { Livery: not null } livery &&
                    ArtworkLayerRoles.IsCreationLayer(livery, layer))
                    CreationLayers.Add(new ObjectBrowserLayerRowViewModel(layer, _document, this));
            }
            if (ShowsVehicleLayers && _document is Document vehicle)
            {
                foreach (var layer in layers)
                {
                    if (IsVehicleLayer(layer)) AddLayerRows(layer);
                    else if (vehicle.LayeredSource != null)
                        foreach (var shape in FrontFirst(layer.Shapes)) AddVehicleReference(vehicle, layer, shape);
                }
            }
            else
                AddFolders(LayersForTab(layers).ToArray(), HasLiverySections ? (Document)_document : null, 0);

            TotalObjectCount = HasLiverySections && !FullLayerStructure && _document is Document liveryDoc
                ? liveryDoc.Layers.Where(layer => liveryDoc.Livery?.IsRasterLayer(layer.Id) != true
                        && ArtworkLayerRoles.ForLayer(liveryDoc, layer) == ArtworkLayerRole.Decoration)
                    .Sum(layer => layer.Shapes.Count)
                : _shapeRows.Count;
            SelectedObjectCount = _selectionService.GetSelectionCount();
        }
        finally { RowsRebuilt?.Invoke(); }
    }

    private void AddLayerRows(ILayer layer, Document? decorationOnly = null, int depth = 0)
    {
        if (MatchesRow(layer,null)) Rows.Add(new ObjectBrowserLayerRowViewModel(layer, _document, this, depth));
        if (!Filtering && !LayerIsExpanded(layer)) return;
        foreach (var shape in FrontFirst(VisibleChildren(layer))) AddShapeRow(layer, shape, depth, decorationOnly);
    }

    private void AddShapeRow(ILayer layer, IShape shape, int depth, Document? decorationOnly)
    {
        if (decorationOnly != null && ArtworkLayerRoles.ForShape(decorationOnly, layer, shape) != ArtworkLayerRole.Decoration)
            return;
        var row = new ObjectBrowserShapeRowViewModel(layer, shape, depth,
            _document,
            shape is IGroupShape group && !_collapsedGroups.Contains(group.Id))
        {
            IsSelected = _selectionService.IsSelected(shape)
        };
        if(MatchesRow(layer,shape)) Rows.Add(row);
        _shapeRows.Add(shape, row);
        if (shape is not IGroupShape children || !Filtering && _collapsedGroups.Contains(children.Id)) return;
        foreach (var child in FrontFirst(children.Children)) AddShapeRow(layer, child, depth + 1, decorationOnly);
    }

    private void AddVehicleReference(Document vehicle, ILayer layer, IShape shape)
    {
        if (ArtworkLayerRoles.ForShape(vehicle, layer, shape) != ArtworkLayerRole.Decoration)
        {
            AddShapeRow(layer, shape, 0, null);
            return;
        }
        if (shape is IGroupShape group)
            foreach (var child in FrontFirst(group.Children)) AddVehicleReference(vehicle, layer, child);
    }

    private IEnumerable<IShape> FrontFirst(IEnumerable<IShape> shapes) =>
        shapes.Reverse();

    private void OnLayersChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

    private void OnShapesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ILayer.IsVisible) && sender is ILayer changed)
            foreach (var group in Rows.OfType<ObjectBrowserLayerGroup>().Where(g => g.Members.Contains(changed)))
                group.RefreshVisibility();
    }

    private void OnSelectionChanged(SelectionChangedEventArgs args)
    {
        using var performance = OpenDarkLivery.Candidate.Core.InteractionPerformance.Measure("ObjectBrowserViewModel.OnSelectionChanged");
        foreach (var shape in args.Removed)
        {
            if (_shapeRows.TryGetValue(shape, out var row))
                row.IsSelected = false;
        }
        foreach (var shape in args.Added)
        {
            if (_shapeRows.TryGetValue(shape, out var row))
                row.IsSelected = true;
        }
        SelectedObjectCount = _selectionService.GetSelectionCount();
    }

    private void UnsubscribeLayers()
    {
        foreach (var layer in _subscribedLayers)
        {
            layer.Shapes.CollectionChanged -= OnShapesChanged;
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }
        _subscribedLayers.Clear();
    }

    internal void SetLayerName(ILayer layer, string value) => RecordLayerValue("Renommer un calque", layer.Name, value,
        current => layer.Name = current);
    internal void RenameShape(IShape shape, string value) => RecordLayerValue("Renommer un objet", shape.Name, value,
        current => { shape.Name = current; _document.NotifyModified(); RefreshShape(shape); });
    internal void SetLayerColor(ILayer layer, string value) => RecordLayerValue("Changer la couleur du calque", layer.Color, value,
        current => layer.Color = current);
    internal void SetLayerExport(ILayer layer, bool value) => RecordLayerValue<bool?>("Participation du calque à l’export",
        layer.ExportVisibility, value, current => layer.ExportVisibility = current);

    private void RecordLayerValue<T>(string name, T before, T after, Action<T> apply)
    {
        if (EqualityComparer<T>.Default.Equals(before, after)) return;
        using var batch = (_document as Document)?.DeferStateChanges();
        apply(after);
        _document.History.Record(new UndoableAction(name,
            () => apply(before), () => apply(after)) { NotifiesDocument = true });
    }

    private void SetField(ref int field, int value, [CallerMemberName] string? propertyName = null)
    {
        if (field == value)
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public sealed record ObjectBrowserSection(string Title, bool IsTechnical)
{
    public bool IsDecoration => !IsTechnical;
}

public sealed record ObjectBrowserLayerGroup(string Name, bool IsExpanded) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void RefreshVisibility() => PropertyChanged?.Invoke(this,new(nameof(VisibilityIcon)));
    internal void RefreshLinks(Document doc)
    {
        if (IsSystem) return;
        TransformLinked = doc.TransformationLinks.Folders.Contains(Key);
        CanToggleTransformLink = TransformLinked || TransformLinks.FolderEligible(doc,Key);
        PropertyChanged?.Invoke(this,new(nameof(TransformLinked)));
        PropertyChanged?.Invoke(this,new(nameof(CanToggleTransformLink)));
        PropertyChanged?.Invoke(this,new(nameof(TransformLinkTip)));
    }
    public string Caption => (IsExpanded ? "▾  " : "▸  ") + Name;
    public string Key { get; init; } = Name;
    public bool IsSystem { get; init; }
    public bool TransformLinked { get; internal set; }
    public bool CanToggleTransformLink { get; internal set; }
    public string TransformLinkTip => TransformLinked ? "Dissocier les transformations" :
        CanToggleTransformLink ? "Lier les transformations du groupe" : "Aucun contenu transformable dans ce groupe";
    public ILayer[] Members { get; init; } = [];
    public int Depth { get; init; }
    public Avalonia.Thickness TreeIndent => new(Depth * 10, 0, 0, 0);
    public string ExpansionIcon => IsExpanded ? "down" : "right";
    public string VisibilityIcon => Members.Length == 0 || Members.All(layer => !layer.IsVisible)
        ? "hidden" : Members.All(layer => layer.IsVisible) ? "visible" : "partly-visible";
}

public abstract class ObjectBrowserRowViewModel : INotifyPropertyChanged
{
    protected ObjectBrowserRowViewModel(ILayer layer) =>
        Layer = layer ?? throw new ArgumentNullException(nameof(layer));

    public event PropertyChangedEventHandler? PropertyChanged;

    public ILayer Layer { get; }
    public abstract IShape? Shape { get; }
    public abstract string DisplayText { get; }
    public abstract string ToolTip { get; }

    public virtual void Refresh()
    {
        RaisePropertyChanged("TransformLinked");
        RaisePropertyChanged("CanToggleTransformLink");
        RaisePropertyChanged("TransformLinkTip");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToolTip)));
    }

    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class ObjectBrowserLayerRowViewModel : ObjectBrowserRowViewModel
{
    private readonly IDocument? _document;
    private readonly ObjectBrowserViewModel? _owner;
    private bool _isDropTarget;
    private bool _dropBefore;
    public bool IsDropTarget => _isDropTarget;
    public bool IsDropBefore => _isDropTarget && _dropBefore;
    public bool IsDropAfter => _isDropTarget && !_dropBefore;
    public ObjectBrowserLayerRowViewModel(ILayer layer, IDocument? document = null, ObjectBrowserViewModel? owner = null, int depth = 0) : base(layer)
    { _document = document; _owner = owner; TreeIndent = new(depth * 10, 0, 0, 0); }

    private long _thumbnailRevision = -1;
    private Avalonia.Media.Imaging.Bitmap? _thumbnail, _maskThumbnail;
    private void RefreshThumbnails()
    {
        if (_document is not Document doc || _owner?.ThumbnailFactory == null || _thumbnailRevision==doc.VisualRevision) return;
        _thumbnailRevision=doc.VisualRevision;
        _thumbnail=_owner.ThumbnailFactory(Layer,false);
        _maskThumbnail=_owner.ThumbnailFactory(Layer,true);
    }
    public Avalonia.Media.Imaging.Bitmap? Thumbnail {get{RefreshThumbnails();return _thumbnail;}}
    public Avalonia.Media.Imaging.Bitmap? MaskThumbnail {get{RefreshThumbnails();return _maskThumbnail;}}
    public bool HasThumbnail => Thumbnail!=null;
    public bool HasMaskThumbnail => MaskThumbnail!=null;

    public override IShape? Shape => null;
    public Avalonia.Thickness TreeIndent { get; }
    public string TypeIcon => _document is Document document ? ArtworkLayerRoles.ForLayer(document, Layer) switch
    {
        ArtworkLayerRole.BasePaint => "fill",
        ArtworkLayerRole.UvReference => "scan",
        ArtworkLayerRole.Material => "cube",
        ArtworkLayerRole.ExportMask => "mask",
        ArtworkLayerRole.Reference or ArtworkLayerRole.Protection => "image",
        _ when document.Livery?.IsRasterLayer(Layer.Id) == true => "raster-brush",
        _ => "layers"
    } : "layers";
    public string EditableName { get => Layer.Name; set { if (!string.IsNullOrWhiteSpace(value)) (_owner is null ? (Action)(() => Layer.Name = value.Trim()) : () => _owner.SetLayerName(Layer, value.Trim()))(); } }
    public string Color { get => Layer.Color; set { if (_owner == null) Layer.Color = value; else _owner.SetLayerColor(Layer, value); } }
    public string VisibilityGlyph => Layer.IsVisible ? "👁" : "◌";
    public string VisibilityIcon => Layer.IsVisible ? "visible" : "hidden";
    public string LockIcon => Layer.IsLocked ? "locked" : "unlocked";
    public bool LockedState => Layer.IsLocked;
    public bool CanChangeLock => _owner?.IsVehicleLayer(Layer) != true;
    public bool TransformLinked => _document is Document doc && doc.TransformationLinks.Layers.Contains(Layer.Id);
    public bool CanToggleTransformLink => TransformLinked || _document is Document doc && TransformLinks.LayerEligible(doc, Layer);
    public string TransformLinkTip => TransformLinked ? "Dissocier les transformations" :
        CanToggleTransformLink ? "Lier les transformations du calque" : "Calque de peinture fixe ou ressource technique protégée";
    public bool ActiveState => _document?.ActiveLayerId == Layer.Id;
    public string LockGlyph => Layer.IsLocked ? "🔒" : "🔓";
    public string ActiveGlyph => _document?.ActiveLayerId == Layer.Id ? "●" : "○";
    internal int UpDirection => 1;
    public bool CanMoveUp => CanMove(UpDirection);
    public bool CanMoveDown => CanMove(-UpDirection);
    public bool CanExpand => _owner?.LayerIsExpandable(Layer) == true;
    public string LayerExpansionIcon => _owner?.LayerIsExpanded(Layer) == true ? "down" : "right";
    private bool CanMove(int direction) => _document != null
        && _document.Layers.IndexOf(Layer) + direction is var index && index >= 0 && index < _document.Layers.Count;
    public string RoleText => _document is Document document && (document.LayeredSource != null || document.Livery != null)
        ? document.Livery?.IsRasterLayer(Layer.Id) == true ? "Peinture" : ArtworkLayerRoles.Label(ArtworkLayerRoles.ForLayer(document, Layer)) : "";
    public bool HasRole => RoleText.Length != 0;
    public Avalonia.Media.IBrush DropTargetBackground => _isDropTarget
        ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(55, 78, 141, 214))
        : Avalonia.Media.Brushes.Transparent;
    public void SetDropTarget(bool value, bool before = true)
    {
        if (_isDropTarget == value && _dropBefore == before) return;
        _isDropTarget = value; _dropBefore = before;
        RaisePropertyChanged(nameof(DropTargetBackground)); RaisePropertyChanged(nameof(IsDropTarget));
        RaisePropertyChanged(nameof(IsDropBefore)); RaisePropertyChanged(nameof(IsDropAfter));
    }
    public override string DisplayText => Layer.Name;
    public override string ToolTip => string.Join("\n", new[] { Layer.Name, RoleText,
        ActiveState ? "Calque actif pour la création" : "", $"{Layer.Shapes.Count} objet(s)" }.Where(text => text.Length != 0));
    public override void Refresh()
    {
        base.Refresh(); RaisePropertyChanged(nameof(Thumbnail)); RaisePropertyChanged(nameof(MaskThumbnail));
        RaisePropertyChanged(nameof(HasThumbnail)); RaisePropertyChanged(nameof(HasMaskThumbnail));
        RaisePropertyChanged(nameof(EditableName)); RaisePropertyChanged(nameof(Color));
        RaisePropertyChanged(nameof(VisibilityGlyph)); RaisePropertyChanged(nameof(LockGlyph)); RaisePropertyChanged(nameof(ActiveGlyph));
        RaisePropertyChanged(nameof(VisibilityIcon)); RaisePropertyChanged(nameof(LockIcon)); RaisePropertyChanged(nameof(LockedState)); RaisePropertyChanged(nameof(ActiveState));
        RaisePropertyChanged(nameof(CanMoveUp)); RaisePropertyChanged(nameof(CanMoveDown));
    }
}

public sealed class ObjectBrowserShapeRowViewModel : ObjectBrowserRowViewModel
{
    private bool _isSelected;
    private readonly IDocument? _document;

    public ObjectBrowserShapeRowViewModel(ILayer layer, IShape shape, int depth = 0, IDocument? document = null, bool isExpanded = true) : base(layer)
    {
        Shape = shape ?? throw new ArgumentNullException(nameof(shape));
        Depth = depth;
        _document = document;
        IsExpanded = isExpanded;
    }

    public override IShape Shape { get; }
    public string GraphicNames=>_document is Document {Livery.ObjectGraphics:{} effects}&&effects.TryGetValue(Shape.Id,out var stack)
        ?string.Join("\n",stack.Items.Select(item=>(item.Enabled?"✓ ":"○ ")+item.Title)):"";
    public bool HasGraphics=>GraphicNames.Length!=0;
    public int Depth { get; }
    public Avalonia.Thickness TreeIndent => new(Math.Min(Depth + 1, 9) * 9, 0, 0, 0);
    public string ArtworkType => _document is Document { LayeredSource: not null }
        ? Shape switch
        {
            ImageShape { ArtworkMaskBaked: true } => "Image · masque intégré · texte non éditable",
            ImageShape => "Image · texte non éditable",
            IGroupShape { Children.Count: 0 } => "Aucun contenu compatible",
            IGroupShape => "Groupe",
            _ => "Vecteur éditable"
        } : "";
    public string ArtworkDetails => _document is Document { LayeredSource: not null } document
        ? $"{ArtworkType} · {ArtworkLayerRoles.Label(ArtworkLayerRoles.ForShape(document, Layer, Shape))}" : "";
    public bool HasArtworkDetails => ArtworkType.Length != 0;
    public bool HasThumbnail => HasArtworkDetails && Shape is ImageShape { AvailablePixels: not null };
    public Avalonia.Media.IImage? Thumbnail => HasThumbnail && Shape is ImageShape { AvailablePixels: { } pixels }
        ? ObjectBrowserThumbnail.Get(pixels) : null;
    public bool IsGroup => Shape is IGroupShape;
    public bool IsLinkedClone => Shape is LinkedCloneShape;
    public bool HasExpansionAction => IsGroup || IsLinkedClone;
    public bool IsVehicleResource => _document is Document { Livery: not null } vehicle &&
        ArtworkLayerRoles.ForShape(vehicle, Layer, Shape) is not (ArtworkLayerRole.Decoration or ArtworkLayerRole.BasePaint);
    public bool CanChangeLock => !IsVehicleResource;
    public bool TransformLinked => _document is Document doc && doc.TransformationLinks.Objects.Contains(Shape.Id);
    public bool CanToggleTransformLink => TransformLinked || _document is Document doc && TransformLinks.CanLinkObject(doc, Shape);
    public string TransformLinkTip => TransformLinked ? "Dissocier les transformations" :
        CanToggleTransformLink ? "Lier les transformations de l’objet" : "Ressource protégée ou source de répétition";
    public bool IsExpanded { get; }
    public bool CanMoveToPreviousLayer => CanMove(-1);
    public bool CanMoveToNextLayer => CanMove(1);
    private bool CanMove(int direction)
    {
        if (Depth != 0 || _document == null) return false;
        var target = _document.Layers.IndexOf(Layer) + direction;
        return target >= 0 && target < _document.Layers.Count && !_document.Layers[target].IsLocked;
    }
    public string ExpansionGlyph => !IsGroup ? "◇" : IsExpanded ? "▾" : "▸";
    public string ExpansionIcon => IsLinkedClone ? "select" : !IsGroup ? "rectangle" : IsExpanded ? "down" : "right";
    public string ExpansionToolTip => IsLinkedClone ? "Sélectionner la source" : "Développer / Réduire le groupe";
    public string TypeIcon => Shape switch
    {
        LinkedCloneShape => "link", IGroupShape => "folder-open", ITextShape => "text", ImageShape => "image", _ => "path"
    };
    public string? LinkToolTip => Shape is LinkedCloneShape clone
        ? $"{(clone.IsGuideClone ? "Clone symétrique lié" : "Clone lié")} · Source : {clone.Source.Name}"
        : null;
    public string VisibilityIcon => Shape.IsVisible ? "visible" : "hidden";
    public string LockIcon => Shape.IsLocked ? "locked" : "unlocked";
    public bool LockedState => Shape.IsLocked;
    public string VisibilityGlyph => Shape.IsVisible ? "👁" : "◌";
    public string LockGlyph => Shape.IsLocked ? "🔒" : "🔓";
    public string Indent => "";
    public override string DisplayText => $"{Indent}{Shape.Name}" + (Shape is LinkedCloneShape ? " ↳ lié" : _document != null && LinkedCloneService.HasClones(_document, Shape) ? " · source" : "");
    public bool IsSelected
    {
        get => _isSelected;
        internal set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            RaisePropertyChanged();
        }
    }

    public override string ToolTip => string.Create(
        CultureInfo.InvariantCulture,
        $"{Shape.Name}\n" +
        $"{(LinkToolTip is { } link ? link + "\n" : "")}" +
        $"Type : {Shape.Type}\n" +
        $"X : {Shape.PositionX:F2} mm\n" +
        $"Y : {Shape.PositionY:F2} mm\n" +
        $"L : {Shape.Width:F2} mm\n" +
        $"H : {Shape.Height:F2} mm\n" +
        $"Rotation : {Shape.RotationDegrees:F2}°\n" +
        $"Calque : {Layer.Name}");

    public override void Refresh()
    {
        base.Refresh();
        RaisePropertyChanged(nameof(LinkToolTip));
        RaisePropertyChanged(nameof(VisibilityGlyph)); RaisePropertyChanged(nameof(LockGlyph));
        RaisePropertyChanged(nameof(VisibilityIcon)); RaisePropertyChanged(nameof(LockIcon)); RaisePropertyChanged(nameof(LockedState));
    }
}
