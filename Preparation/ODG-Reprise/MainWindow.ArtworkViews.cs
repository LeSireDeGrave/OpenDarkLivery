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
    private enum ArtworkView { Creation, TemplateUv, FinalExport, Variant }
    private enum WorkshopDisplay { Composition, Regions, Materials }
    private ArtworkView _artworkView;
    private WorkshopDisplay _workshopDisplay;
    private StackPanel? _artworkViewBar;
    private Border? _finalExportHost;
    private ComboBox? _artworkVariant;
    private Bitmap? _finalExportBitmap;
    private Button[] _artworkViewButtons = [];
#if ODL_STUDIO_3D
    private Button? _studio3dView;
#endif
    private DispatcherTimer? _finalExportRefresh;

    private void ConfigureArtworkViews(Document? document)
    {
        _finalExportRefresh?.Stop();
        StopRasterTool(resetSelection: true);
        _artworkView = ArtworkView.Creation;
        _workshopDisplay = WorkshopDisplay.Composition;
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
        _uvReferenceOpacity = .78;
        ClosePaintProperties();
        ShowStudioLayerProperties(null, null);
        _artworkTechnicalViews = null;
#if ODL_STUDIO_3D
        _studio3dView = null;
#endif
        _referenceOptions = null;
        RestoreTemplateOrientation(document);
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
            WorkshopButton(document?.Livery != null ? "UV seuls" : "Gabarit UV", () => SetArtworkView(ArtworkView.TemplateUv)),
            WorkshopButton("Texture finale", () => SetArtworkView(ArtworkView.FinalExport))
        ];
        _artworkViewButtons[0].Classes.Add("accent");
        var row = LiveryRow(_artworkViewButtons);
        if (document?.Livery != null)
        {
            _teamContext = WorkshopButton("Variantes d’équipe", () => OnLiveryVariants(null, new Avalonia.Interactivity.RoutedEventArgs()));
            row.Children.Add(_teamContext);
            UpdateTeamContext();
        }
        if (document?.Livery is { } livery)
        {
#if ODL_STUDIO_3D
            _studio3dView = WorkshopButton("Aperçu 3D", () => { ShowStudioCreation(); SetWorkshopLayout(1); });
            _studio3dView.IsVisible = false;
            row.Children.Add(_studio3dView);
#endif
            _referenceOptions = CreateReferenceOptions(document, livery);
            row.Children.Add(_referenceOptions);
            var maps = new MenuFlyout();
            var generated=new MenuItem{Header="Finitions · cartes générées"};
            generated.Click+=(_,_)=>{
                OpenFinishes();
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>{
                    if(_mapShelf!=null){_mapShelf.IsExpanded=true;_mapShelf.BringIntoView();}
                },Avalonia.Threading.DispatcherPriority.Loaded);
            };
            maps.Items.Add(generated);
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
                    _objectBrowser?.ShowLayers(document.Layers.Where(layer => display == WorkshopDisplay.Regions
                        ? layer.Id == livery.RegionLayer
                        : layer.Id != livery.RegionLayer && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Material));
                    CreationHint(title);
                    RedrawShapes();
                };
                maps.Items.Add(item);
            }
        }
        if(document?.Livery!=null)
        {
            var line=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};
            var viewport=new ScrollViewer{Content=row,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
            line.Children.Add(viewport);
            var divider=new Border{Width=1,Background=Brushes.Gray,Opacity=.5,Margin=new Thickness(0,4)};
            Grid.SetColumn(divider,1);line.Children.Add(divider);
            var actions=WorkshopDeliveryActions(document);
            Grid.SetColumn(actions,2);line.Children.Add(actions);
            bar.Children.Add(line);
        }
        else bar.Children.Add(row);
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
        if (!keep3d && _workshopLayout == 1) SetWorkshopLayout(0);
#if ODL_STUDIO_3D
        else if (!keep3d && _workshopMaximizedPane == 1)
        {
            _workshopMaximizedPane = null;
            UpdateWorkshopLayout();
        }
#endif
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
        if (view == ArtworkView.TemplateUv)
            _objectBrowser?.ShowLayers(document.Layers.Where(layer => IsUvOverlay(document, layer)));
        if (view == ArtworkView.Variant) ResetPaintMaskEdit();
        if (view == ArtworkView.FinalExport)
        {
            ResetPaintMaskEdit();
            if (_artworkVariant is { } selector && document.Livery is { } team)
            {
                var previous = selector.SelectedItem as string;
                selector.ItemsSource = new[] { "Livrée maître" }.Concat(team.Variants.Select(v => v.Name)).ToArray();
                var active = Array.FindIndex(team.Variants, v => v.Owns(document.ActiveLayerId));
                selector.SelectedIndex = 1 + (active >= 0 ? active : Array.FindIndex(team.Variants, v => v.Name == previous));
            }
        }
        if (_referenceOptions != null) _referenceOptions.IsVisible = !IsFinalArtworkPreview;
        if (_artworkTechnicalViews != null) _artworkTechnicalViews.IsVisible = !IsFinalArtworkPreview;
        SetArtworkEditingAvailability();
        SetWorkshopLayout(view != ArtworkView.Creation || _workshopLayout == 1 ? 0 : _workshopLayout);
        for (var i = 0; i < _artworkViewButtons.Length; i++)
            _artworkViewButtons[i].Classes.Set("accent", i == (int)view);
        if (_artworkVariant != null)
            _artworkVariant.IsVisible = view == ArtworkView.FinalExport && document.Livery?.Variants.Length > 0;
        if (view == ArtworkView.Variant)
        {
            ShowPilotCanvas();
            return;
        }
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
#if ODL_INTEGRATION_007A
            if (_studio007 is { } studio)
            {
                var atlas = document.Livery!;
                if (studio.Doc != document || atlas.Width != studio.Car.Size || atlas.Height != studio.Car.Height)
                    throw new InvalidDataException("Le matériau actif ne correspond plus à l’atlas du projet. Rouvrez ce matériau.");
                png = LiveryTextures.EncodePng(atlas.Width, atlas.Height, StudioPixels(document, studio.Car, true));
                label = $"{studio.Car.Label} · {atlas.Width} × {atlas.Height} px · atlas protégé · {studio.Car.Codec}";
            }
            else
#endif
            if (document.Livery is { } project)
            {
                if (project.AceEvo is { CarGuid: not null } target && AceEvoGarage.Find(EvoGarageRoot(), target) == null)
                    project = project with { AceEvo = target with { CarGuid = null, Profile = null } };
                var profile = LiveryGames.Get(project, Studio3dEnabled);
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
                label = !Studio3dEnabled && project.Game == "studio3d"
                    ? $"{profile.Name} · {width} × {height} px"
                    : $"{profile.Name} · {vehicle.Label} ({vehicle.DisplayCategory}) · {width} × {height} px";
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
            if (_artworkView == ArtworkView.TemplateUv) return [];
            if (_workshopDisplay == WorkshopDisplay.Regions)
                return document.Layers.Where(layer => layer.IsVisible && layer.Id == project.RegionLayer).SelectMany(layer => layer.Shapes);
            if (_workshopDisplay == WorkshopDisplay.Materials)
                return document.Layers.Where(layer => layer.IsVisible && layer.Id != project.RegionLayer
                    && ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Material).SelectMany(layer => layer.Shapes);
        }
        var visibleLayers = document.Layers.Where(layer => layer.IsVisible);
#if ODL_STUDIO_PRODUCT
        if (_studio007 is {Car.Islands: not null} studio && studio.Doc==document)
        {
            if (studio.Settings.Mode==5) return [];
            if (studio.Settings.Mode==3)
            {
                var original = studio.Car.Original(document);
                visibleLayers=visibleLayers.Where(l=>original != null && l.Shapes.Contains(original));
            }
            if (studio.Settings.Mode==4) visibleLayers=visibleLayers.Where(l=>l.Id!=document.Livery!.ProtectedLayer && l.Id!=document.Livery.GuideLayer);
        }
#endif
        if (document.Livery?.Paint is { } paint)
            visibleLayers = visibleLayers.OrderBy(layer => layer.Id != paint.Layer);
        var layers = visibleLayers.SelectMany(layer => layer.Shapes);
        if (_artworkView != ArtworkView.TemplateUv) return layers;
        var guides = visibleLayers.Where(layer => document.Livery == null && IsUvOverlay(document, layer)).SelectMany(layer => layer.Shapes);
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
        if (_workshopDisplay == WorkshopDisplay.Regions) return location.Layer.Id == document.Livery?.RegionLayer;
        if (_workshopDisplay == WorkshopDisplay.Materials) return role == ArtworkLayerRole.Material;
        return role is ArtworkLayerRole.Decoration or ArtworkLayerRole.Protection or ArtworkLayerRole.ExportMask or ArtworkLayerRole.Reference or ArtworkLayerRole.Material
            || role == ArtworkLayerRole.BasePaint && document.Livery is { } project && project.Paint?.Layer == location.Layer.Id
                && BasePaint.Pixels(document, project) != null;
    }

    private bool IsArtworkNodeInteractive(IShape shape)
    {
        if (_viewModel?.Document is not Document document ||
            document.Livery == null && _artworkView != ArtworkView.TemplateUv) return true;
        if (document.Livery != null && (_artworkView == ArtworkView.TemplateUv || _workshopDisplay != WorkshopDisplay.Composition))
            return false;
        if (document.Livery is { } project && DocumentHierarchyLocator.Find(document, shape) is { } rasterLocation
            && (project.IsRasterLayer(rasterLocation.Layer.Id) || ActivePilot(document) is { } pilot && !pilot.Owns(rasterLocation.Layer.Id))) return false;
        return ArtworkRole(document, shape) == ArtworkLayerRole.Decoration;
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
            ShapeEditingMenu, TextEditingMenu, LayerEditingMenu, ObjectEditingMenu, LiveryEditingMenu })
            if (panel != null) panel.IsEnabled = editable;
    }
}
