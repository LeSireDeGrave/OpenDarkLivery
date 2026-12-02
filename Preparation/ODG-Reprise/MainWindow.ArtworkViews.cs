// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private enum ArtworkView { Creation, TemplateUv, FinalExport }
    private enum WorkshopDisplay { Composition, Regions, Materials }
    private ArtworkView _artworkView;
    private WorkshopDisplay _workshopDisplay;
    private StackPanel? _artworkViewBar;
    private Border? _finalExportHost;
    private ComboBox? _artworkVariant;
    private Button? _artworkIsolation;
    private Guid? _isolatedArtworkLayer;
    private Bitmap? _finalExportBitmap;
    private Button[] _artworkViewButtons = [];
    private Button? _studio3dView;
    private DispatcherTimer? _finalExportRefresh;

    private void ConfigureArtworkViews(Document? document)
    {
        _finalExportRefresh?.Stop();
        StopRasterTool(resetSelection: true);
        _artworkView = ArtworkView.Creation;
        _workshopDisplay = WorkshopDisplay.Composition;
        _artworkIsolation = null;
        _isolatedArtworkLayer = null;
        var workshop = document?.Livery != null;
        CanvasViewport.BoundsOverlay.NeutralSurface = workshop;
        CanvasViewport.BoundsOverlay.InvalidateVisual();
        if (CanvasViewport.FindControl<Views.AdaptiveGridControl>("AdaptiveGrid") is { } grid)
        {
            grid.NeutralSurface = workshop;
            grid.InvalidateVisual();
        }
        CanvasViewport.PreferDirectObjectMove = document?.Livery != null;
        ClearCreationReference();
        ClosePaintProperties();
        ShowStudioLayerProperties(null, null);
        _createBasePaint = null;
        _artworkTechnicalViews = null;
        _studio3dView = null;
        _groupStudioLayers = _ungroupStudioLayers = null;
        _referenceOptions = null;
        _studioLayerActions?.Children.Clear();
        ClearFinalExport();
        SetArtworkEditingAvailability();
        if (_workshopLayout != 1) CanvasViewport.IsVisible = true;
        var bar = _artworkViewBar!;
        bar.Children.Clear();
        var hasArtwork = document?.LayeredSource != null || document?.Livery != null;
        bar.IsVisible = document != null;
        _artworkInteractionHint = WorkshopSecondary("");
        _artworkInteractionHint.IsVisible = false;
        if (!hasArtwork)
        {
            bar.Children.Add(_artworkInteractionHint);
            return;
        }
        _artworkViewButtons =
        [
            WorkshopButton("Création", ShowStudioCreation),
            WorkshopButton(document?.Livery != null ? "UV seuls" : "Template UV", () => SetArtworkView(ArtworkView.TemplateUv)),
            WorkshopButton("Texture finale", () => SetArtworkView(ArtworkView.FinalExport))
        ];
        _artworkViewButtons[0].Classes.Add("accent");
        var row = LiveryRow(_artworkViewButtons);
        if (document?.Livery is { } livery)
        {
            _studio3dView = WorkshopButton("Aperçu 3D", () => { ShowStudioCreation(); SetWorkshopLayout(1); });
            _studio3dView.IsVisible = false;
            row.Children.Add(_studio3dView);
            _referenceOptions = CreateReferenceOptions(document, livery);
            row.Children.Add(_referenceOptions);
            var maps = new MenuFlyout();
            AddMap("Carte de régions", WorkshopDisplay.Regions, livery.RegionLayer != null);
            AddMap("Carte de matériaux", WorkshopDisplay.Materials, document.Layers.Any(layer =>
                layer.Id != livery.RegionLayer && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Material));
            _artworkTechnicalViews = new Button { Content = "Cartes techniques", Flyout = maps };
            row.Children.Add(_artworkTechnicalViews);
            void AddMap(string title, WorkshopDisplay display, bool available)
            {
                var item = new MenuItem { Header = title, IsEnabled = available };
                item.Click += (_, _) =>
                {
                    ShowStudioCreation();
                    _workshopDisplay = display;
                    CreationHint(title);
                    RedrawShapes();
                };
                maps.Items.Add(item);
            }
            _artworkIsolation = WorkshopButton("Isoler", ToggleArtworkIsolation);
            _artworkIsolation.IsVisible = false;
            _studioLayerActions!.Children.Add(_artworkIsolation);
            _studioLayerActions.Children.Add(WorkshopButton("+ Raster", () => AddRasterLayer()));
            _groupStudioLayers = WorkshopButton("Grouper", () => GroupStudioLayers(false));
            _ungroupStudioLayers = WorkshopButton("Dégrouper", () => GroupStudioLayers(true));
            _groupStudioLayers.IsVisible = _ungroupStudioLayers.IsVisible = false;
            _studioLayerActions.Children.Add(_groupStudioLayers);
            _studioLayerActions.Children.Add(_ungroupStudioLayers);
            _createBasePaint = WorkshopButton("Ajouter une peinture de base", CreateStudioBasePaint);
            _createBasePaint.IsVisible = livery.Paint == null;
            _studioLayerActions.Children.Add(_createBasePaint);
        }
        bar.Children.Add(row);
        bar.Children.Add(_artworkInteractionHint);
        _artworkVariant = document!.Livery is { } project ? LiveryVariantChoice(project) : null;
        if (_artworkVariant != null)
        {
            var selector = _artworkVariant;
            selector.IsVisible = false;
            selector.SelectionChanged += (_, _) => QueueFinalExportRefresh();
            row.Children.Add(selector);
        }
    }

    private Button? _artworkTechnicalViews;

    private void ShowStudioCreation() => ShowStudioCreation(false);

    private void ShowStudioCreation(bool keep3d)
    {
        if (_artworkView != ArtworkView.Creation) SetArtworkView(ArtworkView.Creation);
        _workshopDisplay = WorkshopDisplay.Composition;
        ClearArtworkIsolation();
        if (!keep3d && _workshopLayout == 1) SetWorkshopLayout(0);
        else if (!keep3d && _workshopMaximizedPane == 1)
        {
            _workshopMaximizedPane = null;
            UpdateWorkshopLayout();
        }
        CreationHint("");
        RedrawShapes();
    }

    private void SetArtworkView(ArtworkView view)
    {
        if (_viewModel?.Document is not Document document) return;
        if (_artworkView == view) return;
        EndInlineTextEditing();
        EndImagePreview(false);
        if (view != ArtworkView.Creation) SelectCreationTool();
        _artworkView = view;
        _workshopDisplay = WorkshopDisplay.Composition;
        ClearArtworkIsolation();
        if (view == ArtworkView.FinalExport) ResetPaintMaskEdit();
        if (_referenceOptions != null) _referenceOptions.IsVisible = view != ArtworkView.FinalExport;
        if (_artworkTechnicalViews != null) _artworkTechnicalViews.IsVisible = view != ArtworkView.FinalExport;
        if (_studioLayerActions != null) _studioLayerActions.IsEnabled = view != ArtworkView.FinalExport;
        SetArtworkEditingAvailability();
        SetWorkshopLayout(view != ArtworkView.Creation || _workshopLayout == 1 ? 0 : _workshopLayout);
        for (var i = 0; i < _artworkViewButtons.Length; i++)
            _artworkViewButtons[i].Classes.Set("accent", i == (int)view);
        if (_artworkVariant != null)
            _artworkVariant.IsVisible = view == ArtworkView.FinalExport && document.Livery?.Variants.Length > 0;
        if (view == ArtworkView.FinalExport)
        {
            CreationHint("Aperçu en lecture seule. Revenez en Création pour modifier la livrée.");
            RefreshFinalExport();
        }
        else
        {
            CreationHint("");
            _finalExportRefresh?.Stop();
            ClearFinalExport();
            RedrawShapes();
            CanvasViewport.Focus();
        }
    }

    private void ToggleArtworkIsolation()
    {
        if (_viewModel?.Document is not Document document || _artworkIsolation == null || IsFinalArtworkPreview) return;
        if (_isolatedArtworkLayer.HasValue)
        {
            ClearArtworkIsolation();
            CreationHint("");
        }
        else
        {
            var selected = (ObjectBrowserView.SelectedItems ?? Array.Empty<object>())
                .OfType<ViewModels.ObjectBrowserLayerRowViewModel>().LastOrDefault()?.Layer;
            var shape = _selectionService.GetSelectedShapes().FirstOrDefault();
            var layer = selected ?? (shape == null ? null : DocumentHierarchyLocator.Find(document, shape)?.Layer);
            if (layer == null)
            {
                CreationHint("Sélectionnez un calque ou un objet à isoler.");
                return;
            }
            _isolatedArtworkLayer = layer.Id;
            _artworkIsolation.Content = "Réafficher les calques";
            CreationHint("Calque isolé · " + layer.Name);
        }
        RedrawShapes();
    }

    private void ClearArtworkIsolation()
    {
        _isolatedArtworkLayer = null;
        if (_artworkIsolation != null) _artworkIsolation.Content = "Isoler";
    }

    private void ClearFinalExport()
    {
        if (_finalExportHost == null) return;
        _finalExportHost.IsVisible = false;
        _finalExportHost.Child = null;
        _finalExportBitmap?.Dispose();
        _finalExportBitmap = null;
    }

    private void QueueFinalExportRefresh()
    {
        if (_artworkView != ArtworkView.FinalExport) return;
        if (_finalExportRefresh == null)
        {
            _finalExportRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _finalExportRefresh.Tick += (_, _) =>
            {
                _finalExportRefresh.Stop();
                RefreshFinalExport();
            };
        }
        _finalExportRefresh.Stop();
        _finalExportRefresh.Start();
    }

    private void RefreshFinalExport()
    {
        if (_artworkView != ArtworkView.FinalExport || _viewModel?.Document is not Document document) return;
        ClearFinalExport();
        var host = _finalExportHost!;
        host.IsVisible = true;
        try
        {
            byte[] png;
            string label;
            string? blockingReason = null;
            if (document.Livery is { } project)
            {
                if (project.AceEvo is { CarGuid: not null } target && AceEvoGarage.Find(EvoGarageRoot(), target) == null)
                    project = project with { AceEvo = target with { CarGuid = null, Profile = null } };
                var profile = LiveryGames.Get(project);
                var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
                var chosen = _artworkVariant == null ? null : SelectedLiveryVariant(project, _artworkVariant);
                var errors = PrepareLiveryOutput(document, project, profile, chosen, out var paint, out var regions, out var bc3);
                var (width, height) = errors.Count == 0 ? profile.OutputSize(project) : (project.Width, project.Height);
                if (errors.Count != 0)
                {
                    blockingReason = string.Join("\n", errors);
                    var overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
                    paint = CaptureLiveryPaint(document, project, overlay, width, height, chosen, profile.PreserveAlpha(project));
                }
                if (blockingReason == null && profile is (Automobilista2Profile or AssettoCorsaRallyProfile))
                {
                    try
                    {
                        var filename = profile.TextureNames(project)[0];
                        var dds = bc3?.Patch.Bytes ?? EncodeLivery(profile, project, paint!, regions, null)[filename];
                        using var decoded = new ImageMagick.MagickImage(dds, ImageMagick.MagickFormat.Dds);
                        png = decoded.ToByteArray(ImageMagick.MagickFormat.Png32);
                    }
                    catch (Exception error)
                    {
                        blockingReason = error.Message;
                        png = LiveryTextures.EncodePng(width, height, paint!);
                    }
                }
                else png = LiveryTextures.EncodePng(width, height, paint!);
                label = $"{profile.Name} · {vehicle.Label} ({vehicle.DisplayCategory}) · {width} × {height} px";
            }
            else if (document.LayeredSource is { } source)
            {
                var scene = RasterExportScene.Capture(document, RasterExportScope.Document, [], null,
                    shape => CreateShapeControl(shape, static text => text),
                    includeLayer: layer => ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration,
                    includeShape: (layer, shape) => ArtworkLayerRoles.ForShape(document, layer, shape) == ArtworkLayerRole.Decoration);
                png = scene.EncodeTexture(source.Width, source.Height);
                label = $"Décoration · {source.Width} × {source.Height} px · Véhicule à associer";
            }
            else return;
            using var stream = new MemoryStream(png, writable: false);
            _finalExportBitmap = new Bitmap(stream);
            var caption = WorkshopSecondary(label);
            var grid = new Grid { RowDefinitions = new("Auto,Auto,*"), Margin = new Thickness(12) };
            var image = new Image { Source = _finalExportBitmap, Stretch = Stretch.Uniform };
            Grid.SetRow(image, 2);
            grid.Children.Add(caption);
            if (blockingReason != null)
            {
                var status = LiveryLabel("Aperçu de la composition · Export bloqué\n" + blockingReason);
                Grid.SetRow(status, 1);
                grid.Children.Add(status);
            }
            grid.Children.Add(image);
            host.Child = grid;
        }
        catch (Exception error)
        {
            host.Child = new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14) };
        }
    }

    private IEnumerable<IShape> ArtworkViewRoots()
    {
        if (_viewModel?.Document is not Document document ||
            document.Livery == null && _artworkView != ArtworkView.TemplateUv)
            return _viewModel!.GetTopLevelShapes();
        if (document.Livery is { } project)
        {
            if (_isolatedArtworkLayer is { } layerId)
                return document.Layers.Where(layer => layer.Id == layerId && layer.Id != project.GuideLayer).SelectMany(layer => layer.Shapes);
            if (_artworkView == ArtworkView.TemplateUv) return [];
            if (_workshopDisplay == WorkshopDisplay.Regions)
                return document.Layers.Where(layer => layer.Id == project.RegionLayer).SelectMany(layer => layer.Shapes);
            if (_workshopDisplay == WorkshopDisplay.Materials)
                return document.Layers.Where(layer => layer.Id != project.RegionLayer
                    && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Material).SelectMany(layer => layer.Shapes);
        }
        var visibleLayers = document.Layers.Where(layer => layer.IsVisible);
        if (document.Livery?.Paint is { } paint)
            visibleLayers = visibleLayers.OrderBy(layer => layer.Id != paint.Layer);
        var layers = visibleLayers.SelectMany(layer => layer.Shapes);
        if (_artworkView != ArtworkView.TemplateUv) return layers;
        var guides = document.Layers.Where(layer => document.Livery == null && IsUvOverlay(document, layer)).SelectMany(layer => layer.Shapes);
        return layers.Where(shape => ArtworkRole(document, shape) != ArtworkLayerRole.UvReference).Concat(guides);
    }

    private bool IsArtworkNodeVisible(IShape shape)
    {
        if (_viewModel?.Document is not Document document ||
            document.Livery == null && _artworkView != ArtworkView.TemplateUv) return true;
        var location = DocumentHierarchyLocator.Find(document, shape);
        if (location == null) return true;
        if (_isolatedArtworkLayer is { } isolatedLayer) return location.Layer.Id == isolatedLayer;
        if (document.Livery == null && _artworkView == ArtworkView.TemplateUv && IsUvOverlay(document, location.Layer)) return true;
        var role = ArtworkLayerRoles.ForShape(document, location.Layer, shape);
        if (_workshopDisplay == WorkshopDisplay.Regions) return location.Layer.Id == document.Livery?.RegionLayer;
        if (_workshopDisplay == WorkshopDisplay.Materials) return role == ArtworkLayerRole.Material;
        return role is ArtworkLayerRole.Decoration or ArtworkLayerRole.Protection
            || role == ArtworkLayerRole.BasePaint && document.Livery is { } project && project.Paint?.Layer == location.Layer.Id
                && BasePaint.Pixels(document, project) != null;
    }

    private bool IsArtworkNodeInteractive(IShape shape)
    {
        if (_viewModel?.Document is not Document document ||
            document.Livery == null && _artworkView != ArtworkView.TemplateUv) return true;
        if (_isolatedArtworkLayer is { } isolatedLayer)
            return DocumentHierarchyLocator.Find(document, shape)?.Layer.Id == isolatedLayer &&
                ArtworkRole(document, shape) == ArtworkLayerRole.Decoration && !ShapeEditPolicy.IsGloballyLocked(document, shape);
        if (document.Livery != null && (_artworkView == ArtworkView.TemplateUv || _workshopDisplay != WorkshopDisplay.Composition))
            return false;
        if (document.Livery is { } project && DocumentHierarchyLocator.Find(document, shape) is { } rasterLocation
            && project.IsRasterLayer(rasterLocation.Layer.Id)) return false;
        return ArtworkRole(document, shape) == ArtworkLayerRole.Decoration &&
            (document.Livery == null || !ShapeEditPolicy.IsGloballyLocked(document, shape));
    }

    private static ArtworkLayerRole ArtworkRole(Document document, IShape shape) =>
        DocumentHierarchyLocator.Find(document, shape) is { } location
            ? ArtworkLayerRoles.ForShape(document, location.Layer, shape) : ArtworkLayerRole.Decoration;

    private static bool IsUvOverlay(Document document, ILayer layer) =>
        ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.UvReference
        && (document.Livery == null || layer.Id == document.Livery.GuideLayer);

    private void SetArtworkEditingAvailability()
    {
        bool editable = !IsFinalArtworkPreview;
        foreach (var panel in new Control?[] { _workshopCreationTools, _workshopResourcesPanel, _workshopToolbar,
            ObjectBrowserView, ShapePropertiesView, MainToolBar, ContextToolBar, ContextExtras,
            CreationToolPalette, LibraryPanel, EditMenu, ImportFileMenu, ImportDrawingButton, CreationsMenu,
            QuickColorAccess, QuickPaletteTarget, QuickPaletteScroll,
            ShapeEditingMenu, TextEditingMenu, LayerEditingMenu, ObjectEditingMenu, LiveryEditingMenu })
            if (panel != null) panel.IsEnabled = editable;
    }
}
