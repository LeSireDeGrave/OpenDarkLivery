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
    private ArtworkView _artworkView;
    private StackPanel? _artworkViewBar;
    private Border? _finalExportHost;
    private ComboBox? _artworkVariant;
    private Bitmap? _finalExportBitmap;
    private Button[] _artworkViewButtons = [];
    private DispatcherTimer? _finalExportRefresh;

    private void ConfigureArtworkViews(Document? document)
    {
        _finalExportRefresh?.Stop();
        _artworkView = ArtworkView.Creation;
        CanvasViewport.PreferDirectObjectMove = document?.Livery != null;
        ClearCreationReference();
        _referenceOptions = null;
        _basePaintPanel = null;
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
            WorkshopButton("Création", () => SetArtworkView(ArtworkView.Creation)),
            WorkshopButton("Template UV", () => SetArtworkView(ArtworkView.TemplateUv)),
            WorkshopButton("Export final", () => SetArtworkView(ArtworkView.FinalExport))
        ];
        _artworkViewButtons[0].Classes.Add("accent");
        var row = LiveryRow(_artworkViewButtons);
        if (document?.Livery is { } livery)
        {
            _referenceOptions = CreateReferenceOptions(LiveryTextures.TechnicalImage(document, livery.GuideLayer, livery.GuideHash) != null);
            row.Children.Add(_referenceOptions);
        }
        bar.Children.Add(row);
        if (document?.Livery != null) bar.Children.Add(CreateBasePaintPanel(document));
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

    private void SetArtworkView(ArtworkView view)
    {
        if (_viewModel?.Document is not Document document) return;
        if (_artworkView == view) return;
        EndInlineTextEditing();
        EndImagePreview(false);
        if (view == ArtworkView.FinalExport) SelectCreationTool();
        _artworkView = view;
        if (_basePaintPanel != null) _basePaintPanel.IsVisible = view == ArtworkView.Creation;
        if (_referenceOptions != null) _referenceOptions.IsVisible = view != ArtworkView.FinalExport;
        SetArtworkEditingAvailability();
        SetWorkshopLayout(_workshopLayout == 1 || view == ArtworkView.FinalExport ? 0 : _workshopLayout);
        for (var i = 0; i < _artworkViewButtons.Length; i++)
            _artworkViewButtons[i].Classes.Set("accent", i == (int)view);
        if (_artworkVariant != null)
            _artworkVariant.IsVisible = view == ArtworkView.FinalExport && document.Livery?.Variants.Length > 0;
        if (view == ArtworkView.FinalExport)
        {
            CreationHint("Aperçu en lecture seule. Revenez en Création ou Template UV pour modifier la livrée.");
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
        if (document.Livery == null && _artworkView == ArtworkView.TemplateUv && IsUvOverlay(document, location.Layer)) return true;
        var role = ArtworkLayerRoles.ForShape(document, location.Layer, shape);
        return role is ArtworkLayerRole.Decoration or ArtworkLayerRole.Protection
            || role == ArtworkLayerRole.BasePaint && document.Livery is { } project && BasePaint.Pixels(document, project) != null;
    }

    private bool IsArtworkNodeInteractive(IShape shape)
    {
        if (_viewModel?.Document is not Document document ||
            document.Livery == null && _artworkView != ArtworkView.TemplateUv) return true;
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
