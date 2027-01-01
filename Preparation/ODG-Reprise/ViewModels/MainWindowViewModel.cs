/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 * 
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 * 
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public class MainWindowViewModel
{
    private readonly IDocument _document;
    private ObservableCollection<string> _recentShapes = new();

    public MainWindowViewModel()
    {
        _document = new Document();
    }

    public ObservableCollection<string> RecentShapes
    {
        get => _recentShapes;
        set => _recentShapes = value;
    }

    public event Action? OnShapesChanged;

    public GraphicsWorkspaceBounds? GraphicsWorkspace { get; set; }

    internal IDocument Document => _document;

    internal MainWindowViewModel(IDocument document)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
    }

    public IEnumerable<IShape> GetAllShapes()
    {
        foreach (var layer in _document.Layers)
        {
            if (!layer.IsVisible) continue;
            foreach (var shape in layer.Shapes.SelectMany(shape => GroupHierarchy.RenderLeaves(shape)))
            {
                yield return shape;
            }
        }
    }

    public IEnumerable<IShape> GetAllDocumentNodes() =>
        _document.Layers.SelectMany(layer => layer.Shapes).SelectMany(FlattenNode);

    public IEnumerable<IShape> GetTopLevelShapes() => _document.Layers
        .Where(layer => layer.IsVisible)
        .SelectMany(layer => layer.Shapes)
        .Where(shape => shape is not IGroupShape group || group.IsVisible);

    private static IEnumerable<IShape> FlattenNode(IShape node)
    {
        yield return node;
        if (node is not IGroupShape group) yield break;
        foreach (var child in group.Children)
            foreach (var descendant in FlattenNode(child)) yield return descendant;
    }

    public void DeleteShapes(IEnumerable<IShape> shapes, Action<IReadOnlyList<IShape>>? selectAfterHistory = null)
    {
        if (shapes == null)
            throw new ArgumentNullException(nameof(shapes));

        var requested = shapes.ToHashSet();
        if (requested.SelectMany(GroupHierarchy.Leaves).Any(s => s is LinkedCloneShape || LinkedCloneService.HasClones(_document, s)))
        {
            if (LinkedCloneService.ExternalDependents(_document, requested).Count > 0)
                throw new InvalidOperationException("Choisir le traitement des clones avant de supprimer leur source.");
            LinkedCloneService.Delete(_document, requested, CloneSourceDeletion.DeleteClones, selectAfterHistory);
            OnShapesChanged?.Invoke(); return;
        }
        var locations = requested.Select(shape => (Shape: shape, Location: DocumentHierarchyLocator.Find(_document, shape)))
            .Where(item => item.Location != null && ShapeEditPolicy.CanEdit(_document, item.Shape, ShapeEditingLocks.None) && !item.Location.IsEffectivelyLocked)
            .Where(item => item.Location!.Ancestors.All(parent => !requested.Contains(parent)))
            .Select(item => (item.Shape, Location: item.Location!))
            .OrderByDescending(item => item.Location.Index).ToArray();
        if (locations.Length == 0) return;
        var textLinks = TextPathService.DetachDeletedSupports(_document, locations.Select(item => item.Shape));
        foreach (var item in locations) item.Location.RemoveAtIndex();
        var command = new UndoableAction("Supprimer",
            () => { foreach (var item in locations.Reverse()) item.Location.Insert(item.Location.Index, item.Shape); textLinks.Undo(); selectAfterHistory?.Invoke(locations.Select(item => item.Shape).ToArray()); _document.NotifyModified(); },
            () => { textLinks.Redo(); foreach (var item in locations) DocumentHierarchyLocator.Find(_document, item.Shape)?.RemoveAtIndex(); selectAfterHistory?.Invoke(Array.Empty<IShape>()); _document.NotifyModified(); });
        _document.History.Record(command);
        OnShapesChanged?.Invoke();
    }

    public void ImportDxfDocument(IDocument importedDocument, ShapeBounds? pageBounds = null, string format = "DXF")
    {
        ArgumentNullException.ThrowIfNull(importedDocument);
        var layers = importedDocument.Layers.ToArray();
        // Validate the combined native shapes before changing the live document.
        // A detached document keeps original layer boundaries during validation.
        var validation = new Document();
        validation.PageBounds = pageBounds ?? _document.PageBounds;
        foreach (var source in _document.Layers.Concat(layers))
        {
            var copy = new Layer(source.Name, source.Color);
            foreach (var shape in source.Shapes) copy.AddShape(shape.Clone());
            validation.AddLayer(copy);
        }
        validation.RemoveLayer(validation.Layers[0]);
        validation.ValidateDxfImport();
        var active = _document.ActiveLayerId;
        var oldPage = _document.PageBounds;
        var newPage = validation.PageBounds;
        foreach (var layer in layers) _document.AddLayer(layer);
        _document.PageBounds = newPage;
        _document.ActiveLayerId = layers.FirstOrDefault(l => l.Shapes.Count > 0)?.Id ?? active;
        _document.History.Record(new UndoableAction($"Importer {format}",
            () => { foreach (var layer in layers) _document.RemoveLayer(layer); _document.PageBounds = oldPage; _document.ActiveLayerId = active; OnShapesChanged?.Invoke(); },
            () => { foreach (var layer in layers) _document.AddLayer(layer); _document.PageBounds = newPage; _document.ActiveLayerId = layers.FirstOrDefault(l => l.Shapes.Count > 0)?.Id ?? active; OnShapesChanged?.Invoke(); }));
        OnShapesChanged?.Invoke();
    }

    public void ImportPdfDocument(IDocument importedDocument)
    {
        ArgumentNullException.ThrowIfNull(importedDocument);
        var target = GetActiveLayer();
        if (target == null || !ActiveLayerNavigation.IsValidCreationDestination(_document, target))
            throw new InvalidOperationException("Choisissez un calque visible et déverrouillé pour importer le PDF.");
        var shapes = importedDocument.Layers.SelectMany(l => l.Shapes).ToArray();
        ((Document)_document).ValidatePdfImport(shapes);
        if (shapes.Length == 0) return;
        var index = target.Shapes.Count;
        foreach (var shape in shapes) target.AddShape(shape);
        _document.History.Record(new UndoableAction("Importer PDF",
            () => { foreach (var shape in shapes) target.RemoveShape(shape); OnShapesChanged?.Invoke(); },
            () => { for (var i = 0; i < shapes.Length; i++) target.Shapes.Insert(Math.Min(index + i, target.Shapes.Count), shapes[i]); OnShapesChanged?.Invoke(); }));
        OnShapesChanged?.Invoke();
    }

    public void ImportDocument(IDocument importedDocument)
    {
        if (importedDocument == null)
            throw new ArgumentNullException(nameof(importedDocument));

        if (importedDocument.Layers.Count == 1 && importedDocument.Layers[0].Shapes.Count == 1 &&
            importedDocument.Layers[0].Shapes[0] is ImageShape image)
        {
            var target = GetActiveLayer();
            if (target == null || !ActiveLayerNavigation.IsValidCreationDestination(_document, target))
                throw new InvalidOperationException("Choisissez un calque visible et déverrouillé pour importer l'image.");
            // The file workflow has already placed the detached drawing. Native
            // coordinates and DPI stay intact; do not center this image a second time.
            ((Document)_document).ValidateImageImport(image);
            AddShape(image);
            return;
        }

        var importedLayers = importedDocument.Layers
            .Where(layer => layer.Shapes.Count > 0)
            .ToList();

        if (importedLayers.Count == 0)
            return;

        var addedLayers = new List<ILayer>();
        foreach (var importedLayer in importedLayers)
        {
            var layer = new Layer(importedLayer.Name, importedLayer.Color)
            {
                IsVisible = importedLayer.IsVisible,
                IsLocked = importedLayer.IsLocked,
                
                
                
                };

            foreach (var shape in importedLayer.Shapes)
                layer.AddShape(shape);

            _document.AddLayer(layer);
            addedLayers.Add(layer);
        }

        _document.History.Record(new UndoableAction("Importer un dessin",
            () => { foreach (var layer in addedLayers.AsEnumerable().Reverse()) _document.RemoveLayer(layer); OnShapesChanged?.Invoke(); },
            () => { foreach (var layer in addedLayers) _document.AddLayer(layer); OnShapesChanged?.Invoke(); }));
        OnShapesChanged?.Invoke();
    }

    public ILayer? GetActiveLayer()
    {
        return _document.Layers.Count > 0 ? _document.ActiveLayer : null;
    }

    public bool SetActiveLayer(ILayer layer) => ActiveLayerNavigation.TryActivate(_document, layer);

    public bool MoveActiveLayer(LayerNavigationDirection direction) =>
        ActiveLayerNavigation.TryMove(_document, direction);

    public ILayer CreateLayer(string? name = null)
    {
        var index = _document.Layers.Count;
        var palette = new[] { "#E25555", "#4E8DD6", "#55A868", "#C77CDA", "#D89B3C", "#45A9A5" };
        var layer = new Layer(string.IsNullOrWhiteSpace(name) ? $"Calque {index + 1}" : name.Trim(), palette[index % palette.Length]);
        _document.AddLayer(layer); _document.ActiveLayerId = layer.Id; return layer;
    }

    public ILayer DuplicateLayer(ILayer source)
    {
        if (!_document.Layers.Contains(source)) throw new InvalidOperationException("Le calque n'appartient pas au document.");
        var clone = new Layer($"{source.Name} copie", source.Color)
        {
            IsVisible = source.IsVisible,
            
        };
        foreach (var shape in source.Shapes) clone.AddShape(ShapeEditPolicy.UnlockCopy(shape.Clone()));
        var index = _document.Layers.IndexOf(source) + 1;
        _document.AddLayer(clone); _document.MoveLayer(clone, index); _document.ActiveLayerId = clone.Id;
        OnShapesChanged?.Invoke(); return clone;
    }

    public void RemoveLayer(ILayer layer) { _document.RemoveLayer(layer); OnShapesChanged?.Invoke(); }
    public void MoveLayer(ILayer layer, int delta)
    {
        var target = Math.Clamp(_document.Layers.IndexOf(layer) + delta, 0, _document.Layers.Count - 1);
        _document.MoveLayer(layer, target);
    }

    public void MoveShapeToLayer(IShape shape, ILayer target)
    {
        if (new LayerTransferService().Move(_document, shape, target)) OnShapesChanged?.Invoke();
    }

    public void AddShape(IShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var layer = GetActiveLayer();
        if (layer == null || !ActiveLayerNavigation.IsValidCreationDestination(_document, layer)) return;
        layer.AddShape(shape);
        var index = layer.Shapes.IndexOf(shape);
        _document.History.Record(new UndoableAction("Créer",
            () => { layer.RemoveShape(shape); OnShapesChanged?.Invoke(); },
            () => { layer.Shapes.Insert(Math.Min(index, layer.Shapes.Count), shape); OnShapesChanged?.Invoke(); }));
        AddRecentShape(ShapeCatalog.Get(shape.Type).DisplayName);
        OnShapesChanged?.Invoke();
    }

    internal bool AddDrawnShape(IShape shape, IReadOnlyList<IShape> previousSelection,
        Action<IReadOnlyList<IShape>> select)
    {
        var previousLayer = GetActiveLayer();
        var vehicleArtwork = _document is Document { Livery: not null } or Document { LayeredSource: not null };
        bool Editable(ILayer layer) => ActiveLayerNavigation.IsValidCreationDestination(_document, layer)
            && (!vehicleArtwork || ArtworkLayerRoles.ForLayer((Document)_document, layer) == ArtworkLayerRole.Decoration);
        var layer = previousLayer is not null && Editable(previousLayer)
            ? previousLayer : vehicleArtwork ? _document.Layers.LastOrDefault(Editable) : null;
        if (layer == null && !vehicleArtwork) return false;
        var createdLayer = layer == null;
        layer ??= new Layer("Décoration", "#4E8DD6");
        var destination = layer;
        void Insert()
        {
            if (createdLayer) _document.AddLayer(destination);
            _document.ActiveLayerId = destination.Id;
            destination.AddShape(shape);
        }
        void Undo()
        {
            destination.RemoveShape(shape);
            if (createdLayer) _document.RemoveLayer(destination);
            if (previousLayer != null && _document.Layers.Contains(previousLayer)) _document.ActiveLayerId = previousLayer.Id;
            select(previousSelection);
            OnShapesChanged?.Invoke();
        }
        Insert();
        _document.History.Record(new UndoableAction("Créer", Undo, () =>
        {
            Insert();
            select([shape]);
            OnShapesChanged?.Invoke();
        }));
        AddRecentShape(ShapeCatalog.Get(shape.Type).DisplayName);
        OnShapesChanged?.Invoke();
        return true;
    }

    public Dictionary<string, int> GetShapeCounts()
    {
        var counts = new Dictionary<string, int>();
        foreach (var shape in GetAllShapes())
        {
            string typeName = shape.Type.ToString();
            if (counts.ContainsKey(typeName))
                counts[typeName]++;
            else
                counts[typeName] = 1;
        }
        return counts;
    }

    public void AddRecentShape(string shapeName)
    {
        if (_recentShapes.Contains(shapeName))
            _recentShapes.Remove(shapeName);
        
        _recentShapes.Insert(0, shapeName);
        
        if (_recentShapes.Count > 5)
            _recentShapes.RemoveAt(_recentShapes.Count - 1);
    }

    public void CreateLine(double x, double y)
        => CreateDefaultShapeAt(ShapeType.Line, new Point(x, y));

    public IReadOnlyList<IShape> DuplicateShapes(IEnumerable<IShape> shapes, Action<IReadOnlyList<IShape>>? selectAfterHistory = null)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        var duplicates = new List<IShape>();
        var textPathCopies = new List<(IShape Source, IShape Copy)>();
        var grouping = new GroupingService();
        var destination = new CopyDestination(_document);
        var selected = shapes.ToHashSet();
        foreach (var source in selected)
        {
            if (!ShapeEditPolicy.CanCopy(_document, source)) continue;
            var location = DocumentHierarchyLocator.Find(_document, source)!;
            if (location.Ancestors.Any(selected.Contains)) continue;
            IShape duplicate;
            if (location.IsEffectivelyLocked)
            {
                duplicate = ShapeEditPolicy.UnlockCopy(source.Clone());
                duplicate.IsSelected = false;
                duplicate.Tag = null;
                duplicate.DocumentTransform = DocumentAffine.Translation(10, 10) *
                    AffineGeometry.ParentTransform(source) * duplicate.DocumentTransform;
                destination.Add(duplicate);
            }
            else duplicate = grouping.Duplicate(location.Layer, source);
            duplicates.Add(duplicate);
            textPathCopies.Add((source, duplicate));
        }
        if (duplicates.Count > 0)
        {
            TextPathService.RemapCopies(textPathCopies);
            var locations = duplicates.Select(shape => (Shape: shape, Location: DocumentHierarchyLocator.Find(_document, shape)!)).ToArray();
            _document.History.Record(new UndoableAction("Dupliquer",
                () => { foreach (var item in locations.OrderByDescending(item => item.Location.Index)) DocumentHierarchyLocator.Find(_document, item.Shape)?.RemoveAtIndex(); destination.Undo(); selectAfterHistory?.Invoke(Array.Empty<IShape>()); _document.NotifyModified(); },
                () => { destination.EnsureLayer(); foreach (var item in locations.OrderBy(item => item.Location.Index)) item.Location.Insert(item.Location.Index, item.Shape); selectAfterHistory?.Invoke(duplicates); _document.NotifyModified(); }));
            OnShapesChanged?.Invoke();
        }
        return duplicates;
    }

    public void CreateLine()
    {
        var center = GetDefaultCreationCenter();
        CreateLine(center.X, center.Y);
    }

    public void CreateRectangle(double x, double y)
        => CreateDefaultShapeAt(ShapeType.Rectangle, new Point(x, y));

    public void CreateRectangle()
    {
        var center = GetDefaultCreationCenter();
        CreateRectangle(center.X, center.Y);
    }

    public void CreateCircle(double x, double y)
        => CreateDefaultShapeAt(ShapeType.Circle, new Point(x, y));

    public void CreateCircle()
    {
        var center = GetDefaultCreationCenter();
        CreateCircle(center.X, center.Y);
    }

    public void CreateTriangle(double x, double y)
        => CreateDefaultShapeAt(ShapeType.Triangle, new Point(x, y));

    public void CreateTriangle()
    {
        var center = GetDefaultCreationCenter();
        CreateTriangle(center.X, center.Y);
    }

    public void CreateRegularPolygon(double x, double y)
        => CreateDefaultShapeAt(ShapeType.RegularPolygon, new Point(x, y));

    public void CreateRegularPolygon()
    {
        var center = GetDefaultCreationCenter();
        CreateRegularPolygon(center.X, center.Y);
    }

    public void CreateDefaultShape(ShapeType type)
    {
        CreateDefaultShapeAt(type, GetDefaultCreationCenter());
    }

    public IShape? CreateDefaultShapeAt(ShapeType type, Point center)
    {
        var layer = GetActiveLayer();
        if (layer == null || !ActiveLayerNavigation.IsValidCreationDestination(_document, layer))
            return null;
        var descriptor = ShapeCatalog.Get(type);
        var shape = ShapeCatalog.CreateDefault(type, center);
        layer.AddShape(shape);
        var index = layer.Shapes.IndexOf(shape);
        _document.History.Record(new UndoableAction("Créer",
            () => { layer.RemoveShape(shape); OnShapesChanged?.Invoke(); },
            () => { layer.Shapes.Insert(Math.Min(index, layer.Shapes.Count), shape); OnShapesChanged?.Invoke(); }));
        AddRecentShape(descriptor.DisplayName);
        OnShapesChanged?.Invoke();
        return shape;
    }

    public Point GetDefaultCreationCenter() => GraphicsWorkspace == null
        ? new Point(_document.WidthMm / 2, _document.HeightMm / 2)
        : new Point(GraphicsWorkspace.WidthMm / 2, GraphicsWorkspace.HeightMm / 2);

    public void DeleteLastShape()
    {
        var layer = GetActiveLayer();
        if (layer == null || layer.IsLocked || layer.Shapes.Count == 0) return;

        var lastIndex = layer.Shapes.Count - 1;
        layer.RemoveShape(layer.Shapes[lastIndex]);
        OnShapesChanged?.Invoke();
    }
}
