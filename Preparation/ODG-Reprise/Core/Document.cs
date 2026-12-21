/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiée par la Free Software Foundation, version 3 ou
 * (à votre choix) toute version ultérieure.
 * 
 * Ce programme est distribué dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans même la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION À UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de détails.
 * 
 * Vous avez dû recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenDarkLivery.Candidate.Core.Persistence;
using PersistenceDocumentData = OpenDarkLivery.Candidate.Core.Persistence.DocumentData;
using PersistenceLayerData = OpenDarkLivery.Candidate.Core.Persistence.LayerData;

namespace OpenDarkLivery.Candidate.Core;

// ============================================
// Types de base du document
// ============================================







// ============================================
// Paramètres laser
// ============================================



// ============================================
// Interface IHistory (Undo/Redo)
// ============================================

public interface IHistory
{
    event EventHandler? Changed;
    bool CanUndo { get; }
    bool CanRedo { get; }
    string? UndoName { get; }
    string? RedoName { get; }
    int UndoCount { get; }
    int RedoCount { get; }
    IReadOnlyList<HistoryStep> Steps { get; }
    bool NavigateTo(long stateId);
    bool IsAtSavePoint { get; }
    void Push(ICommand command);
    void Record(ICommand command);
    void Undo();
    void Redo();
    void Clear();
    void MarkSavePoint();
    void InvalidateSavePoint();
}

public interface ICommand
{
    string Name { get; }
    string HistoryLabelKey => HistoryLabels.ResourceKey(Name);
    void Execute();
    void Undo();
}

// ============================================
// Interface IDocument
// ============================================

public interface IDocument
{
    event EventHandler? StateChanged;
    double WidthMm { get; set; }
    double HeightMm { get; set; }
    ShapeBounds PageBounds { get; set; }
    string Title { get; set; }
    string Author { get; set; }
    DateTime Created { get; }
    DateTime Modified { get; }
    ObservableCollection<ILayer> Layers { get; }
    Guid ActiveLayerId { get; set; }
    ILayer ActiveLayer { get; }
    ObservableCollection<WorkspaceGuide> Guides { get; }
    IHistory History { get; }
    bool IsModified { get; }
    string? FilePath { get; }

    void AddLayer(ILayer layer);
    void RemoveLayer(ILayer layer);
    void MoveLayer(ILayer layer, int newIndex);
    void Save(string path);
    void Load(string path);
    void New();
    void NewFromImport(IDocument imported);
    void Clear();
    void NotifyModified();
}

// ============================================
// Implémentation du document
// ============================================

public sealed partial class Document : IDocument
{
    public const double DefaultWidthMm = 400.0;
    public const double DefaultHeightMm = 400.0;

    private readonly IHistory _history;
    private readonly IProjectFileSystem _projectFileSystem;
    private string? _filePath;
    private DateTime _modified;
    private double _widthMm = DefaultWidthMm;
    private double _heightMm = DefaultHeightMm;
    private double _pageOriginXmm;
    private double _pageOriginYmm;
    private Guid _activeLayerId;
    private int _stateChangeSuppressionDepth;
    public event EventHandler? StateChanged;

    public Document() : this(new ProjectFileSystem())
    {
    }

    internal Document(IProjectFileSystem projectFileSystem)
    {
        _projectFileSystem = projectFileSystem
            ?? throw new ArgumentNullException(nameof(projectFileSystem));
        _history = new History();
        _history.Changed += OnHistoryChanged;
        Layers = new ObservableCollection<ILayer>();
        Guides = new ObservableCollection<WorkspaceGuide>();
        Guides.CollectionChanged += OnGuidesCollectionChanged;
        Created = DateTime.Now;
        _modified = DateTime.Now;
        Title = DefaultTitle;
        Author = Environment.UserName;
        IsModified = false;
        
        // Créer un calque par défaut
        AddLayer(new Layer("Calque 1"));
        IsModified = false;
    }

    private string _title = "", _author = "";
    internal const string DefaultTitle = "Nouveau projet";
    public string Title { get => _title; set { EnsureNoContractMutation(); _title = value; } }
    public string Author { get => _author; set { EnsureNoContractMutation(); _author = value; } }
    public double WidthMm
    {
        get => _widthMm;
        set
        {
            ValidateDocumentDimension(value, nameof(WidthMm));
            EnsureNoContractMutation();
            if (_widthMm == value)
                return;
            _widthMm = value;
            MarkModified();
        }
    }

    public double HeightMm
    {
        get => _heightMm;
        set
        {
            ValidateDocumentDimension(value, nameof(HeightMm));
            EnsureNoContractMutation();
            if (_heightMm == value)
                return;
            _heightMm = value;
            MarkModified();
        }
    }
    public DateTime Created { get; private set; }
    public ShapeBounds PageBounds
    {
        get => new(_pageOriginXmm, _pageOriginYmm, _pageOriginXmm + WidthMm, _pageOriginYmm + HeightMm);
        set
        {
            ValidateDocumentDimension(value.Width, nameof(value.Width));
            EnsureNoContractMutation();
            ValidateDocumentDimension(value.Height, nameof(value.Height));
            foreach (var coordinate in new[] { value.MinX, value.MinY, value.MaxX, value.MaxY })
                if (!double.IsFinite(coordinate) || Math.Abs(coordinate) > ProjectPersistenceLimits.MaxCoordinateMagnitude)
                    throw new ArgumentOutOfRangeException(nameof(value));
            if (PageBounds == value) return;
            _pageOriginXmm = value.MinX; _pageOriginYmm = value.MinY;
            _widthMm = value.Width; _heightMm = value.Height;
            MarkModified();
        }
    }
    public DateTime Modified => _modified;
    public ObservableCollection<ILayer> Layers { get; private set; }
    public Guid ActiveLayerId
    {
        get => _activeLayerId;
        set
        {
            if (!Layers.Any(layer => layer.Id == value)) throw new ArgumentException("Le calque actif n'appartient pas au document.", nameof(value));
            EnsureNoContractMutation();
            if (_activeLayerId == value) return;
            _activeLayerId = value; MarkModified(visual: false);
        }
    }
    public ILayer ActiveLayer => Layers.First(layer => layer.Id == _activeLayerId);
    public ObservableCollection<WorkspaceGuide> Guides { get; private set; }
    public IHistory History => _history;
    public bool IsModified { get; private set; }
    public string? FilePath => _filePath;

    public void AddLayer(ILayer layer)
    {
        EnsureNoContractMutation();
        if (layer == null)
            throw new ArgumentNullException(nameof(layer));
        
        Layers.Add(layer);
        if (_activeLayerId == Guid.Empty) _activeLayerId = layer.Id;
        SubscribeLayer(layer);
        MarkModified();
    }

    public void RemoveLayer(ILayer layer)
    {
        EnsureNoContractMutation();
        if (layer == null)
            throw new ArgumentNullException(nameof(layer));
        
        if (Layers.Count <= 1)
            throw new InvalidOperationException("Le document doit avoir au moins un calque");
        
        if (LinkedCloneService.ExternalDependents(this, layer.Shapes).Count > 0)
            throw new InvalidOperationException("Ce calque contient des sources liées : supprimer leurs sources en traitant les clones avant de supprimer le calque.");
        UnsubscribeLayer(layer);
        Layers.Remove(layer);
        if (_activeLayerId == layer.Id)
            _activeLayerId = Layers.FirstOrDefault(candidate => ActiveLayerNavigation.IsValidCreationDestination(this, candidate))?.Id ?? Layers[0].Id;
        MarkModified();
    }

    public void MoveLayer(ILayer layer, int newIndex)
    {
        EnsureNoContractMutation();
        if (layer == null)
            throw new ArgumentNullException(nameof(layer));
        
        var oldIndex = Layers.IndexOf(layer);
        if (oldIndex == -1)
            throw new ArgumentException("Le calque n'existe pas dans le document");
        
        if (newIndex < 0 || newIndex >= Layers.Count)
            throw new ArgumentOutOfRangeException(nameof(newIndex));
        
        Layers.Move(oldIndex, newIndex);
        MarkModified();
    }

    private string SerializeProject(DateTime savedModified, ImageShape? additionalImage = null,
        IReadOnlyList<IShape>? additionalPdfShapes = null, bool validateOnly = false)
    {
        using var timing = InteractionPerformance.Measure("Save.SerializeProject");
        InteractionPerformance.Mark("T6.NativeSerialization.Begin");
        var rasterBytes = validateOnly ? 0 : RasterMemoryBudget.UniqueBytes(Layers.SelectMany(l => l.Shapes)
            .Concat(additionalImage is null ? Array.Empty<IShape>() : new IShape[] { additionalImage })
            .Concat(additionalPdfShapes ?? Array.Empty<IShape>()));
        using var rasterReservation = rasterBytes > 0 ? RasterMemoryBudget.Reserve(RasterMemoryBudget.SerializationPeak(rasterBytes)) : null;
        // Pour l'instant, sauvegarde simple en JSON
        // Plus tard : format ZIP avec compression
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            MaxDepth = ProjectPersistenceLimits.MaxJsonDepth,
            Converters = { new JsonStringEnumConverter() }
        };
        
        var nodeMapper = new DocumentNodeMapper(sharedRaster: true, captureRasterBytes: !validateOnly);
        var data = new PersistenceDocumentData
        {
            FormatVersion = Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).Any(s => s is DynamicArrayShape { Parameters.Mode: DynamicRepeatMode.Circular }) ? PersistenceDocumentData.DynamicRepeatFormatVersion : Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).Any(s => s is DynamicArrayShape) ? PersistenceDocumentData.DynamicArrayFormatVersion : Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s => s is VectorMasterShape { RequiresV31: true })
                ? PersistenceDocumentData.ComposedVectorMasterFormatVersion : Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s => s is VectorMasterShape)
                ? PersistenceDocumentData.VectorMasterFormatVersion : Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves)
                .Any(s=>s is CompoundPathShape p && (p.FillRule != PathFillRule.Legacy || !p.IsClosed)) ? PersistenceDocumentData.PathFillRuleFormatVersion :
                _pageOriginXmm != 0 || _pageOriginYmm != 0 ? PersistenceDocumentData.PageBoundsFormatVersion :
                Layers.SelectMany(l=>l.Shapes).Any(AffineGeometry.HasTransform) || additionalImage != null && AffineGeometry.HasTransform(additionalImage) || additionalPdfShapes?.Any(AffineGeometry.HasTransform) == true ? PersistenceDocumentData.AffineFormatVersion :
                additionalImage != null || additionalPdfShapes?.SelectMany(GroupHierarchy.Leaves).Any(s=>s is ImageShape) == true || Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s=>s is ImageShape) ? PersistenceDocumentData.ImageFormatVersion :
                Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s=>s is TextShape { PathBinding.InternalPath: not null }) ? PersistenceDocumentData.InternalTextPathFormatVersion :
                Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s=>s is LinkedCloneShape) ? PersistenceDocumentData.LinkedCloneFormatVersion :
                Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).Any(s=>s.VisualStyle.StainedGlass!=null) ? PersistenceDocumentData.StainedGlassFormatVersion : PersistenceDocumentData.CurrentFormatVersion,
            Title = this.Title,
            Author = this.Author,
            Created = this.Created,
            Modified = savedModified,
            WidthMm = this.WidthMm,
            HeightMm = this.HeightMm,
            PageOriginXmm = _pageOriginXmm,
            PageOriginYmm = _pageOriginYmm,
            ActiveLayerId = ActiveLayerId,
            Guides = Guides.Select(WorkspaceGuideData.FromGuide).ToList(),
            Layers = this.Layers.Select(layer => new PersistenceLayerData
            {
                Id = layer.Id,
                Name = layer.Name,
                Color = layer.Color,
                
                IsVisible = layer.IsVisible,
                IsLocked = layer.IsLocked,
                
                
                
                
                ShapeCount = layer.Shapes.SelectMany(GroupHierarchy.EnumerateLeafShapes).Count(),
                Shapes = null!,
                Nodes = layer.Shapes.Select(nodeMapper.ToData).ToList()
            }).ToList()
        };

        if (additionalImage != null)
        {
            var layer = data.Layers.Single(l => l.Id == ActiveLayerId);
            layer.Nodes!.Add(nodeMapper.ToData(additionalImage));
            layer.ShapeCount++;
        }
        if (additionalPdfShapes != null)
        {
            var layer = data.Layers.Single(l => l.Id == ActiveLayerId);
            layer.Nodes!.AddRange(additionalPdfShapes.Select(nodeMapper.ToData));
            layer.ShapeCount += additionalPdfShapes.SelectMany(GroupHierarchy.EnumerateLeafShapes).Count();
        }
        if(nodeMapper.RasterSources.Count>0)
        {
            data.RasterAssets=nodeMapper.RasterAssets;
            data.FormatVersion=Math.Max(data.FormatVersion,PersistenceDocumentData.SharedRasterFormatVersion);
            if(Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>()
                .Concat(additionalImage is null?Array.Empty<ImageShape>():new[]{additionalImage})
                .Concat(additionalPdfShapes?.SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>() ?? Array.Empty<ImageShape>())
                .Any(i=>i.Crop!=null||i.Adjustments!=ImageAdjustments.Neutral))
                data.FormatVersion=Math.Max(data.FormatVersion,PersistenceDocumentData.ImageAdjustmentsFormatVersion);
        }
        if (Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).Any(s =>
            s is IGroupShape group && s is not DynamicArrayShape && group.VisualStyle.Opacity != 1 ||
            s is LinkedCloneShape clone && clone.Source is IGroupShape))
            data.FormatVersion=Math.Max(data.FormatVersion,PersistenceDocumentData.VectorGroupFormatVersion);
        if(Layers.SelectMany(l=>l.Shapes).Concat(additionalImage is null?Array.Empty<IShape>():new IShape[]{additionalImage})
            .Concat(additionalPdfShapes??Array.Empty<IShape>()).SelectMany(GroupHierarchy.Leaves).OfType<ImageShape>()
            .Any(i=>i.Link!=null || i.Sampling!=ImageSampling.Default))data.FormatVersion=Math.Max(data.FormatVersion,PersistenceDocumentData.LinkedImageFormatVersion);
        // La validation précède toute création de fichier temporaire : une
        // hiérarchie invalide ne peut donc jamais altérer la destination.
        using (InteractionPerformance.Measure("Save.PersistenceValidation"))
            PersistenceValidation.Validate(data, data.FormatVersion,nodeMapper.RasterSources);
        if (validateOnly) return string.Empty;
        InteractionPerformance.Mark("Save.NativeDataReady");
        var assetBytes = data.RasterAssets?.Values.Aggregate(0L,(sum,asset)=>checked(sum+RasterMemoryBudget.Base64Bytes(asset.Rgba.LongLength))) ?? 0;
        if (assetBytes > RasterMemoryBudget.MaxProjectBytes - ProjectPersistenceLimits.MaxFileSizeBytes)
            throw ImportDiagnostics.WithKind(new InvalidDataException("Les ressources dépassent la capacité technique du sérialiseur ODG ; la destination est conservée."),ImportDiagnosticKind.Limit);
        // Keep the existing 50 MiB allowance for geometry/metadata; raster Base64 is separate.
        var fileLimit = ProjectPersistenceLimits.MaxFileSizeBytes + assetBytes;
        var json = JsonSerializer.Serialize(data, options);
        InteractionPerformance.Mark("Save.JsonEncoded", json.Length);
        // Dense native DXF paths may exceed the file budget through indentation alone.
        // Keep every node and segment and the existing schema/limit; only omit whitespace.
        if (System.Text.Encoding.UTF8.GetByteCount(json) > fileLimit)
        {
            var compactOptions = new JsonSerializerOptions(options) { WriteIndented = false };
            json = JsonSerializer.Serialize(data, compactOptions);
        }
        if (System.Text.Encoding.UTF8.GetByteCount(json) > fileLimit)
            throw ImportDiagnostics.WithKind(new InvalidDataException(data.RasterAssets is { Count: > 0 }
                ? "Le document dépasse la capacité technique du sérialiseur ODG ; la destination est conservée."
                : "Le document dépasse la limite ODG de 50 Mio ; la destination est conservée."), ImportDiagnosticKind.Limit);
        return json;
    }

    // The exact save representation is checked without touching layers, history, dirty state or files.
    internal void ValidateDxfImport() => _ = SerializeProject(DateTime.Now);

    internal void ValidatePdfImport(IReadOnlyList<IShape>? additionalShapes = null) =>
        _ = SerializeProject(DateTime.Now, additionalPdfShapes: additionalShapes);

    // ODL saves raster data in archive blocks. Validate structure and image references
    // without materializing the legacy ODG Base64 document for every added image.
    internal void ValidateImageImport(ImageShape? additionalImage = null) =>
        _ = SerializeProject(DateTime.Now, additionalImage, validateOnly: true);

    // Same persistence preflight for an atomic batch; validates aggregate resources.
    internal void ValidateImageImports(IReadOnlyList<ImageShape> additionalImages) =>
        _ = SerializeProject(DateTime.Now, additionalPdfShapes: additionalImages, validateOnly: true);

    public void Save(string path) => throw new NotSupportedException("La persistance de cette candidate attend le contrat de compatibilité .odl ; utilisez l’application ODL V1 conservée.");

    public void Load(string path) => throw new NotSupportedException("La persistance de cette candidate attend le contrat de compatibilité .odl ; utilisez l’application ODL V1 conservée.");

    private static Guid DeterministicLayerId(int index)
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes[0] = 0x4f; bytes[1] = 0x44; bytes[2] = 0x47; bytes[3] = 0x4c;
        BitConverter.TryWriteBytes(bytes[12..], index + 1);
        return new Guid(bytes);
    }

    public void NewFromImport(IDocument imported)
    {
        EnsureNoContractMutation();
        ArgumentNullException.ThrowIfNull(imported);
        if (ReferenceEquals(this, imported)) throw new ArgumentException("Le document importé doit être distinct.", nameof(imported));
        var preparedLayers = new ObservableCollection<ILayer>(imported.Layers);
        if (preparedLayers.Count == 0) preparedLayers.Add(new Layer("Calque 1"));
        var title = imported.Title;
        var author = imported.Author;
        var width = imported.WidthMm;
        var height = imported.HeightMm;
        ValidateDocumentDimension(width, nameof(imported.WidthMm));
        ValidateDocumentDimension(height, nameof(imported.HeightMm));
        var activeId = preparedLayers.Any(layer => layer.Id == imported.ActiveLayerId)
            ? imported.ActiveLayerId : preparedLayers[0].Id;
        Livery = null;
        Finishes = null; GlobalColors=[]; InkWarning=null;
        Presentation = null;
        BlenderLink = null;
        PortableModel = null;
        EmbeddedUvProfile = null;
        StudioAtlases = null;
        LayeredSource = null;
        BrowserFolders = [];
        BrowserFolderSlots = new(StringComparer.Ordinal);
        TransformationLinks = TransformLinks.Empty;

        // The importer has completed. Transfer its native layers, keeping the document's
        // identity and existing UI subscriptions just as Load does.
        if (imported is Document source)
            foreach (var layer in preparedLayers) source.UnsubscribeLayer(layer);
        foreach (var layer in Layers) UnsubscribeLayer(layer);
        Layers = preparedLayers;
        _activeLayerId = activeId;
        foreach (var layer in Layers) SubscribeLayer(layer);
        Guides.CollectionChanged -= OnGuidesCollectionChanged;
        foreach (var guide in Guides) guide.Changed -= OnGuideChanged;
        Guides = new ObservableCollection<WorkspaceGuide>();
        Guides.CollectionChanged += OnGuidesCollectionChanged;
        Title = title;
        Author = author;
        Created = DateTime.Now;
        _widthMm = width;
        _heightMm = height;
        _pageOriginXmm = imported.PageBounds.MinX;
        _pageOriginYmm = imported.PageBounds.MinY;
        _filePath = null;
        History.Clear();
        History.InvalidateSavePoint();
        NotifyModified();
    }

    public void New()
    {
        EnsureNoContractMutation();
        var defaultLayer = new Layer("Calque 1");
        // UI observers must see the completed reset, including clean history.
        _stateChangeSuppressionDepth++;
        try
        {
            Clear();
            Title = DefaultTitle;
            Author = Environment.UserName;
            _widthMm = DefaultWidthMm;
            _heightMm = DefaultHeightMm;
            _pageOriginXmm = _pageOriginYmm = 0;
            _filePath = null;
            OdlId = Guid.NewGuid();
            Livery = null;
            Finishes = null; GlobalColors=[]; InkWarning=null;
            Presentation = null;
            BlenderLink = null;
            PortableModel = null;
            EmbeddedUvProfile = null;
            StudioAtlases = null;
            LayeredSource = null;
            BrowserFolders = [];
            BrowserFolderSlots = new(StringComparer.Ordinal);
            TransformationLinks = TransformLinks.Empty;
            OdlOriginalImages = new();
            OdlOriginalImageObjects = new();
            AddLayer(defaultLayer);
            IsModified = false;
            _modified = DateTime.Now;
            History.Clear();
        }
        finally { _stateChangeSuppressionDepth--; }
        PublishStateChanged();
    }

    // Empty staging is used by import/export snapshots. It is not a published
    // document state; callers reconstruct the layers before notifying observers.
    public void Clear()
    {
        EnsureNoContractMutation();
        Guides.CollectionChanged -= OnGuidesCollectionChanged;
        foreach (var guide in Guides) guide.Changed -= OnGuideChanged;
        try
        {
            foreach (var layer in Layers) UnsubscribeLayer(layer);
            Layers.Clear();
            _activeLayerId = Guid.Empty;
            Guides.Clear();
            IsModified = false;
        }
        finally { Guides.CollectionChanged += OnGuidesCollectionChanged; }
    }

    private bool _stateChangePending, _visualChangePending;
    internal long VisualRevision { get; private set; }

    // Structural commands publish only their settled document. Reuses the
    // suppression already used by document replacement; nested scopes coalesce.
    internal IDisposable DeferStateChanges()
    {
        _stateChangeSuppressionDepth++;
        return new StateChangeScope(this);
    }

    private sealed class StateChangeScope(Document document) : IDisposable
    {
        private Document? _document = document;
        public void Dispose()
        {
            var owner = _document;
            _document = null;
            if (owner != null && --owner._stateChangeSuppressionDepth == 0 && owner._stateChangePending)
                owner.PublishStateChanged(visual: false);
        }
    }

    private void PublishStateChanged(bool visual = true)
    {
        _visualChangePending |= visual;
        if (_stateChangeSuppressionDepth > 0) { _stateChangePending = true; return; }
        _stateChangePending = false;
        if (_visualChangePending) VisualRevision++;
        _visualChangePending = false;
        InkRevision++;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnGuidesCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (WorkspaceGuide guide in e.OldItems) guide.Changed -= OnGuideChanged;
        if (e.NewItems != null)
            foreach (WorkspaceGuide guide in e.NewItems) guide.Changed += OnGuideChanged;
        MarkModified();
    }

    private void OnGuideChanged(object? sender, EventArgs e) => MarkModified();

    private void MarkModified(bool visual = true)
    {
        if (ContractMutationActive) { _stateChangePending = true; return; }
        IsModified = true;
        _modified = DateTime.Now;
        PublishStateChanged(visual);
    }

    internal void NotifyMetadataChanged() => MarkModified(visual: false);
    public void NotifyModified() { EnsureNoContractMutation(); MarkModified(); }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        if (!ContractMutationActive)
        {
            IsModified = !History.IsAtSavePoint;
            if (IsModified) _modified = DateTime.Now;
        }
        try { PublishStateChanged(visual: e != global::OpenDarkLivery.Candidate.Core.History.AlreadyNotified); }
        finally { RasterChangeBounds = null; PresentationOnlyChange = false; InkRgbOnly=false; InkMetadataOnly=false; InkMaskChanges=null; }
    }

    private void SubscribeLayer(ILayer layer)
    {
        AttachGroupCloneGuards(layer.Shapes);
        foreach (var text in layer.Shapes.SelectMany(GroupHierarchy.Leaves).OfType<TextShape>()) text.AttachPathDocument(this);
        foreach (var clone in layer.Shapes.SelectMany(GroupHierarchy.Leaves).OfType<LinkedCloneShape>()) clone.AttachDocument(this);
        layer.PropertyChanged += OnLayerPropertyChanged;
        layer.Shapes.CollectionChanged += OnLayerShapesChanged;
    }

    private void UnsubscribeLayer(ILayer layer)
    {
        layer.PropertyChanged -= OnLayerPropertyChanged;
        layer.Shapes.CollectionChanged -= OnLayerShapesChanged;
        LinkedCloneShape.ReleaseProjections(layer.Shapes);
    }

    private void OnLayerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Layered imports can infer technical roles from layer names.
        MarkModified(e.PropertyName switch
        {
            nameof(ILayer.IsLocked) or nameof(ILayer.Color) => false,
            nameof(ILayer.Name) => LayeredSource != null,
            _ => true
        });
    }
    private void OnLayerShapesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) LinkedCloneShape.ReleaseProjections(e.OldItems.Cast<IShape>());
        if (e.NewItems != null) AttachGroupCloneGuards(e.NewItems.Cast<IShape>());
        if (e.NewItems != null)
            foreach (var text in e.NewItems.Cast<IShape>().SelectMany(GroupHierarchy.Leaves).OfType<TextShape>()) text.AttachPathDocument(this);
        if (e.NewItems != null)
            foreach (var clone in e.NewItems.Cast<IShape>().SelectMany(GroupHierarchy.Leaves).OfType<LinkedCloneShape>()) clone.AttachDocument(this);
        MarkModified();
    }

    private void AttachGroupCloneGuards(IEnumerable<IShape> roots)
    {
        foreach (var group in roots.SelectMany(GroupHierarchy.Nodes).OfType<GroupShape>())
            {
                group.AttachCloneSourceGuard(() => LinkedCloneService.ClonesOf(this,group).Count != 0);
                if(group is DynamicArrayShape repeat)repeat.Host=this;
            }
    }

    private static void ValidateDocumentDimension(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0 ||
            value > ProjectPersistenceLimits.MaxDocumentDimensionMm)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"La dimension doit être finie, strictement positive et inférieure ou égale à " +
                $"{ProjectPersistenceLimits.MaxDocumentDimensionMm} mm.");
        }
    }

    // ============================================
    // Classe de sérialisation
    // ============================================

    private sealed class DocumentData
    {
        public string Title { get; set; } = "";
        public string Author { get; set; } = "";
        public DateTime Created { get; set; }
        public DateTime Modified { get; set; }
        public List<LayerData> Layers { get; set; } = new();
    }
}

// ============================================
// Implémentation simple de l'historique
// ============================================

public sealed partial class History : IHistory
{
    internal static readonly EventArgs AlreadyNotified = new();
    private void PublishEntry(Entry entry) => Changed?.Invoke(this,
        entry.Command is UndoableAction { NotifiesDocument: true } ? AlreadyNotified : EventArgs.Empty);

    private readonly List<Entry> _undoStack = new();
    private readonly List<Entry> _redoStack = new();
    private const int MaxHistory = 100;
    private long _nextStateId;
    private long _currentStateId;
    private long _saveStateId;

    public event EventHandler? Changed;

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string? UndoName => CanUndo ? _undoStack[^1].Command.Name : null;
    public string? RedoName => CanRedo ? _redoStack[^1].Command.Name : null;
    internal bool UndoRestoresShapeState => CanUndo && _undoStack[^1].Command is IShapeStateHistoryCommand;
    internal bool RedoRestoresShapeState => CanRedo && _redoStack[^1].Command is IShapeStateHistoryCommand;
    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;
    public bool IsAtSavePoint => _currentStateId == _saveStateId;

    // A read-only projection of the existing stacks, with no commands or document snapshots.
    public IReadOnlyList<HistoryStep> Steps
    {
        get
        {
            var entries = _undoStack.Concat(_redoStack.AsEnumerable().Reverse()).ToArray();
            var start = entries.Length == 0 ? _currentStateId : entries[0].BeforeStateId;
            return new[] { new HistoryStep(start, entries.Length == 0 ? "History.Empty" : "History.Before", start == _currentStateId, false) }
                .Concat(entries.Select((entry, index) => new HistoryStep(entry.AfterStateId, entry.Command.HistoryLabelKey,
                    entry.AfterStateId == _currentStateId, index >= _undoStack.Count))).ToArray();
        }
    }

    public bool NavigateTo(long stateId)
    {
        EnsureNoContractMutation();
        var target = Steps.ToList().FindIndex(step => step.StateId == stateId);
        if (target < 0) return false; // Cleared or discarded branch: a stale UI item must do nothing.
        while (UndoCount > target) Undo();
        while (UndoCount < target) Redo();
        return true;
    }

    public void Push(ICommand command)
    {
        EnsureNoContractMutation();
        command.Execute();
        Record(command);
    }

    public void Record(ICommand command)
    {
        EnsureNoContractMutation();
        using var performance = InteractionPerformance.Measure("History.Record");
        ArgumentNullException.ThrowIfNull(command);
        if (!IsAtSavePoint && OdlPendingSave != _currentStateId && _undoStack.Count > 0 && _undoStack[^1].Command is ICoalescibleCommand previous && previous.TryCoalesce(command))
        {
            _currentStateId = ++_nextStateId;
            _undoStack[^1] = _undoStack[^1] with { AfterStateId = _currentStateId };
            _redoStack.Clear(); Changed?.Invoke(this, EventArgs.Empty); return;
        }
        var entry = new Entry(command, _currentStateId, ++_nextStateId);
        _undoStack.Add(entry);
        _currentStateId = entry.AfterStateId;
        _redoStack.Clear();
        if (_undoStack.Count > MaxHistory)
            _undoStack.RemoveAt(0);
        PublishEntry(entry);
    }

    public void Undo()
    {
        EnsureNoContractMutation();
        if (!CanUndo)
            throw new InvalidOperationException("Rien à annuler");
        
        var entry = _undoStack[^1];
        if (entry.Command is IControlledHistoryCommand controlled) { controlled.Replay(true); return; }
        entry.Command.Undo();
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(entry);
        _currentStateId = entry.BeforeStateId;
        PublishEntry(entry);
    }

    public void Redo()
    {
        EnsureNoContractMutation();
        if (!CanRedo)
            throw new InvalidOperationException("Rien à rétablir");
        
        var entry = _redoStack[^1];
        if (entry.Command is IControlledHistoryCommand controlled) { controlled.Replay(false); return; }
        entry.Command.Execute();
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(entry);
        _currentStateId = entry.AfterStateId;
        PublishEntry(entry);
    }

    public void Clear()
    {
        EnsureNoContractMutation();
        _undoStack.Clear();
        _redoStack.Clear();
        _currentStateId = _saveStateId = ++_nextStateId;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSavePoint() { EnsureNoContractMutation(); _saveStateId = _currentStateId; Changed?.Invoke(this, EventArgs.Empty); }
    public void InvalidateSavePoint() { EnsureNoContractMutation(); _saveStateId = -1; Changed?.Invoke(this, EventArgs.Empty); }
    internal sealed record Entry(ICommand Command, long BeforeStateId, long AfterStateId);
}
