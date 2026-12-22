// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private WorkspaceLayout? _freeWorkshopLayout;
    private DockSide[] _freeWorkshopHiddenSides = [];
    private StackPanel? _workshopResourcesPanel;
    private TextBlock? _workshopFooterContext;
    private bool _workshopNavCompact;
    private Grid? _studioInspector, _studioFrame;
    private Grid? _studioLayerPanel;
    private GridSplitter? _studioPanelSplitter, _studioWidthSplitter;
    private bool _studioPanelsMounted;
    private ContentControl? _studioLayers, _studioProperties;
    private ILayer? _studioSelectedLayer;
    private ComboBox? _studioLayerOutput;
    private OpacityControl? _studioLayerOpacity;
    private (ILayer Layer, double Opacity)? _layerOpacityPreview;
    private ComboBox? _studioRasterBlend;
    private Control? _studioRasterMaskActions;
    private TextBlock? _studioRasterMaskStatus;
    private Button? _studioRemoveMask;
    private bool _refreshingStudioLayer;
    private void ShowStudioLayerProperties(Document? document, ILayer? layer)
    {
        var host = ShapePropertiesView.FindControl<ContentControl>("StudioLayerPropertiesHost")!;
        _studioLayerOpacity?.End(false);
        _studioSelectedLayer = layer;
        _studioLayerOutput = null;
        _studioLayerOpacity = null;
        _studioRasterBlend = null;
        _studioRasterMaskActions = null;
        _studioRasterMaskStatus = null;
        _studioRemoveMask = null;
        host.Content = null;
        ShapePropertiesView.FindControl<StackPanel>("ObjectPropertySections")!.IsVisible = layer == null;
        if (document == null || layer == null) return;
        var project = document.Livery;
        var role = ArtworkLayerRoles.ForLayer(document, layer);
        var body = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 5) };
        var appearance=new StackPanel{Spacing=6};
        var masks=new StackPanel{Spacing=6};
        var title = WorkshopHeading(layer.Name, 15);
        title.Bind(TextBlock.TextProperty, new Avalonia.Data.Binding(nameof(ILayer.Name)) { Source = layer });
        body.Children.Add(title);
        body.Children.Add(WorkshopSecondary(project?.IsRasterLayer(layer.Id) == true ? "Peinture" : ArtworkLayerRoles.Label(role)));
        Control? exportOptions = null;
        if (role is ArtworkLayerRole.Decoration or ArtworkLayerRole.BasePaint && project?.IsVariantLayer(layer.Id) != true
            && project?.IsStudioChannel(layer.Id) != true)
        {
            _studioLayerOutput = new ComboBox
            {
                ItemsSource = new[] { "Inclure à l’export", "Exclure de l’export" }
            };
            Avalonia.Automation.AutomationProperties.SetName(_studioLayerOutput, "Contribution du calque à l’export");
            _studioLayerOutput.SelectionChanged += (_, _) =>
            {
                if (_refreshingStudioLayer || _studioLayerOutput?.SelectedIndex is not (0 or 1)) return;
                var include = _studioLayerOutput.SelectedIndex == 0;
                if (document.Livery is { } current)
                    UpdateSettings(current, current.Settings(layer) with { Export = include }, "Contribution du calque à l’export");
                else _objectBrowser?.SetLayerExport(layer, include);
            };
            exportOptions = new StackPanel
            {
                Spacing = 4,
                Children = { WorkshopSecondary("Participation à l’export"), _studioLayerOutput }
            };
        }
        if (role == ArtworkLayerRole.Decoration && project != null && !project.IsStudioChannel(layer.Id))
        {
            _studioLayerOpacity = new OpacityControl { BeginEdit = BeginLayerOpacity };
            _studioLayerOpacity.SetCaption("Opacité du calque");
            appearance.Children.Add(_studioLayerOpacity);

            OpacityControl.Edit? BeginLayerOpacity()
            {
                if (layer.IsLocked || document.Livery == null || !document.Layers.Contains(layer)) return null;
                return new(value =>
                {
                    _layerOpacityPreview = (layer, value);
                    RedrawShapes();
                }, cancel =>
                {
                    var preview = _layerOpacityPreview;
                    _layerOpacityPreview = null;
                    if (!cancel && preview is { } pending && !layer.IsLocked && document.Layers.Contains(layer)
                        && document.Livery is { } current && current.Settings(layer).Opacity != pending.Opacity)
                        UpdateSettings(current, current.Settings(layer) with { Opacity = pending.Opacity }, "Opacité du calque");
                    else RedrawShapes();
                });
            }
        }
        if (project?.IsRasterLayer(layer.Id) == true)
        {
            _studioRasterBlend = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = new[] { "Normal", "Multiplier", "Écran", "Superposition", "Assombrir", "Éclaircir", "Lumière douce", "Lumière dure", "Addition", "Soustraction", "Différence", "Exclusion", "Teinte", "Saturation", "Couleur", "Luminosité" } };
            Avalonia.Automation.AutomationProperties.SetName(_studioRasterBlend, "Mode de fusion de la peinture");
            _studioRasterBlend.SelectionChanged += (_, _) =>
            {
                if (!_refreshingStudioLayer && !layer.IsLocked && _studioRasterBlend?.SelectedIndex is >= 0
                    && document.Livery is { } current && current.Settings(layer) is { Raster: { } raster } settings)
                    UpdateSettings(current, settings with { Raster = raster with { Blend = (RasterBlend)_studioRasterBlend.SelectedIndex } }, "Fusion du calque de peinture");
            };
            appearance.Children.Add(WorkshopSecondary("Mode de fusion"));
            appearance.Children.Add(_studioRasterBlend);
            _studioRasterMaskStatus = WorkshopSecondary("");
            _studioRemoveMask = LiveryButton("Retirer", () => ApplyRasterLayerMask(document, layer, true));
            _studioRasterMaskActions = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    WorkshopHeading("Masque", 14),
                    _studioRasterMaskStatus,
                    LiveryRow(LiveryButton("Blanc", () => ApplyRasterLayerMask(document, layer, false, "white")),
                        LiveryButton("Noir", () => ApplyRasterLayerMask(document, layer, false, "black")),
                        LiveryButton("Inverser", () => ApplyRasterLayerMask(document, layer, false, "invert"))),
                    LiveryRow(LiveryButton("Depuis la sélection", () => ApplyRasterLayerMask(document, layer, false)),
                        LiveryButton("Depuis les UV", () => ApplyRasterLayerMask(document, layer, false, "uv")),
                        LiveryButton("Depuis l’alpha", () => ApplyRasterLayerMask(document, layer, false, "alpha")), _studioRemoveMask),
                    LiveryRow(LiveryButton("Ajouter la sélection", () => ApplyRasterLayerMask(document, layer, false, "add")),
                        LiveryButton("Retirer la sélection", () => ApplyRasterLayerMask(document, layer, false, "subtract")),
                        LiveryButton("Intersection", () => ApplyRasterLayerMask(document, layer, false, "intersect"))),
                    LiveryButton(project.Settings(layer).MaskDisabled ? "Activer le masque" : "Désactiver le masque", () =>
                    {
                        if (document.Livery is {} current && RasterPaintLayers.Mask(layer) != null)
                        {
                            var setting = current.Settings(layer);
                            UpdateSettings(current, setting with { MaskDisabled = !setting.MaskDisabled }, "Activer le masque");
                        }
                    })
                }
            };
            masks.Children.Add(_studioRasterMaskActions);
        }
        if (project != null && role == ArtworkLayerRole.Decoration)
            masks.Children.Add(CompositionProperties(document,layer,null));
        if (exportOptions != null) body.Children.Add(exportOptions);
        var tabs=new TabControl();
        tabs.Items.Add(new TabItem{Header="Général",Content=body});
        if(appearance.Children.Count>0)tabs.Items.Add(new TabItem{Header="Apparence",Content=appearance});
        if(masks.Children.Count>0)tabs.Items.Add(new TabItem{Header="Masque",Content=masks});
        if(role is ArtworkLayerRole.Decoration or ArtworkLayerRole.Material)
            tabs.Items.Add(new TabItem{Header="Matériaux",Content=WorkshopButton("Matériaux et finitions…",OpenFinishes)});
        host.Content=tabs;
        RefreshStudioLayerProperties(document);

        void UpdateSettings(LiveryProject current, LiveryLayerSettings changed, string description)
        {
            if (current.Settings(layer) == changed) return;
            var settings = (current.LayerSettings ?? []).Where(entry => entry.Layer != layer.Id).ToList();
            if (changed.Opacity != 1 || changed.Export.HasValue || changed.Group != null || changed.Raster != null || changed.MaskDisabled || changed.Composition != null) settings.Add(changed);
            UpdateLiveryMetadata(document, current with { LayerSettings = settings.Count == 0 ? null : settings.ToArray() }, description);
        }
    }

    private void RefreshStudioLayerProperties(Document document)
    {
        if (_studioSelectedLayer is not { } layer) return;
        var project = document.Livery;
        if (!document.Layers.Contains(layer))
        {
            ShowStudioLayerProperties(null, null);
            return;
        }
        _refreshingStudioLayer = true;
        try
        {
            var settings = project?.Settings(layer);
            if (_studioLayerOutput != null)
                _studioLayerOutput.SelectedIndex = (project?.IsExportVisible(layer) ?? layer.IsVisibleForExport) ? 0 : 1;
            if (_studioLayerOpacity != null && settings != null)
            {
                _studioLayerOpacity.SetValue(settings.Opacity);
                _studioLayerOpacity.IsEnabled = !layer.IsLocked;
            }
            if (_studioRasterBlend != null && settings?.Raster is { } raster)
            {
                _studioRasterBlend.SelectedIndex = (int)raster.Blend;
                _studioRasterBlend.IsEnabled = !layer.IsLocked;
            }
            if (_studioRasterMaskActions != null) _studioRasterMaskActions.IsEnabled = !layer.IsLocked;
            if (_studioRasterMaskStatus != null && _studioRemoveMask != null)
            {
                var hasMask = RasterPaintLayers.Mask(layer) != null;
                _studioRasterMaskStatus.Text = hasMask ? "Masque appliqué" : "Aucun masque";
                _studioRemoveMask.IsEnabled = hasMask;
            }
        }
        finally { _refreshingStudioLayer = false; }
    }

    private void ShowStudioGroupProperties(ViewModels.ObjectBrowserLayerGroup group)
    {
        var host = ShapePropertiesView.FindControl<ContentControl>("StudioLayerPropertiesHost")!;
        ShapePropertiesView.FindControl<StackPanel>("ObjectPropertySections")!.IsVisible = false;
        host.Content = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                WorkshopHeading(group.Name, 15),
                WorkshopSecondary($"{group.Members.Length} calque(s)"),
                WorkshopButton("Afficher ou masquer le groupe", () => _objectBrowser?.ToggleGroupVisibility(group)),
                WorkshopButton("Isoler le groupe", () => _objectBrowser?.IsolateLayers(group.Members)),
                _viewModel?.Document is Document document ? CompositionProperties(document,null,group) : new StackPanel()
            }
        };
    }

    private void ShowStudioVehicleResourceProperties(Document vehicle, ViewModels.ObjectBrowserShapeRowViewModel row)
    {
        ShapePropertiesView.FindControl<StackPanel>("ObjectPropertySections")!.IsVisible = false;
        var host = ShapePropertiesView.FindControl<ContentControl>("StudioLayerPropertiesHost")!;
        host.Content = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                WorkshopHeading(row.Shape.Name, 15),
                WorkshopSecondary(ArtworkLayerRoles.Label(ArtworkLayerRoles.ForShape(vehicle, row.Layer, row.Shape)))
            }
        };
        _isApplyingObjectBrowserSelection = true;
        try { _selectionService.DeselectAll(); }
        finally { _isApplyingObjectBrowserSelection = false; }
        _selectedShapes.Clear();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private Control CreateStudioFrame(Control canvas)
    {
        _studioLayers = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _studioProperties = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var layers = new Grid { Children = { _studioLayers } };
        _studioLayerPanel = layers;
        _studioPanelSplitter = InspectorSplitter();
        _studioPanelSplitter.ResizeDirection = GridResizeDirection.Rows;
        _studioWidthSplitter = InspectorSplitter();
        _studioWidthSplitter.ResizeDirection = GridResizeDirection.Columns;
        _studioWidthSplitter.IsVisible = false;
        _studioInspector = new Grid { Name = "StudioInspector", IsVisible = false, RowDefinitions = new("*,5,*"),
            Children = { layers, _studioPanelSplitter, _studioProperties } };
        Grid.SetRow(_studioPanelSplitter, 1);
        Grid.SetRow(_studioProperties, 2);
        _studioLayers.Name = "StudioLayers";
        _studioProperties.Name = "StudioProperties";
        foreach (var panel in new Control[] { layers, _studioProperties })
            panel.Bind(panel is Panel ? Panel.BackgroundProperty : TemplatedControl.BackgroundProperty,
                new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelBackground"));
        _studioPanelSplitter.DragCompleted += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(
            () => SaveInspectorDimensions(false), Avalonia.Threading.DispatcherPriority.Loaded);
        _studioWidthSplitter.DragCompleted += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(
            () => SaveInspectorDimensions(true), Avalonia.Threading.DispatcherPriority.Loaded);
        var tools = CreateWorkshopTools();
        tools.IsVisible = false;
        Grid.SetColumn(canvas, 1);
        Grid.SetColumn(_studioWidthSplitter, 2);
        Grid.SetColumn(_studioInspector, 3);
        _studioFrame = new Grid { ColumnDefinitions = new("Auto,*,0,0"), Children = { tools, canvas, _studioWidthSplitter, _studioInspector } };
        _studioFrame.SizeChanged += (_, _) => ArrangeStudioInspectors();
        return _studioFrame;

        static GridSplitter InspectorSplitter() => new()
        {
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch, MinWidth = 0, MinHeight = 0
        };
    }

    private void ArrangeStudioInspectors()
    {
        if (_studioFrame == null || _studioInspector == null || _studioLayerPanel == null
            || _studioProperties == null || _studioWidthSplitter == null || _studioPanelSplitter == null) return;
        var layout = _freeWorkshopLayout ?? DockShell.Layout;
        var layers = _studioPanelsMounted && layout.StudioLayersVisible;
        var properties = _studioPanelsMounted && layout.StudioPropertiesVisible;
        var both = layers && properties;
        var width = _studioFrame.Bounds.Width;
        var desired = layout.StudioInspectorStackWidth ?? WorkspaceLayout.DefaultStudioInspectorWidth;
        _studioInspector.IsVisible = _studioWidthSplitter.IsVisible = layers || properties;
        _studioLayerPanel.IsVisible = layers;
        _studioProperties.IsVisible = properties;
        _studioPanelSplitter.IsVisible = both;
        _studioFrame.ColumnDefinitions[2].Width = new GridLength(layers || properties ? 5 : 0);
        _studioFrame.ColumnDefinitions[3].Width = new GridLength(layers || properties
            ? Math.Min(desired, width > 0 ? Math.Max(240, width - 280) : desired) : 0);

        _studioInspector.RowDefinitions[0].Height = layers
            ? new GridLength(layout.StudioInspectorStackShare, GridUnitType.Star) : new GridLength(0);
        _studioInspector.RowDefinitions[0].MinHeight = layers ? 110 : 0;
        _studioInspector.RowDefinitions[1].Height = new GridLength(both ? 5 : 0);
        _studioInspector.RowDefinitions[2].Height = properties
            ? new GridLength(1 - layout.StudioInspectorStackShare, GridUnitType.Star) : new GridLength(0);
        _studioInspector.RowDefinitions[2].MinHeight = properties ? 110 : 0;
    }

    private void SaveInspectorDimensions(bool widthChange)
    {
        if (_freeWorkshopLayout is not { } layout || _studioLayerPanel == null || _studioProperties == null
            || _studioInspector == null || !_studioInspector.IsVisible) return;
        if (widthChange) layout.StudioInspectorStackWidth = _studioInspector.Bounds.Width;
        else
        {
            var height = _studioLayerPanel.Bounds.Height + _studioProperties.Bounds.Height;
            if (height > 0) layout.StudioInspectorStackShare = Math.Clamp(_studioLayerPanel.Bounds.Height / height, .18, .82);
        }
        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }

    private void SetStudioInspectorVisibility(string panel, bool visible)
    {
        if (_freeWorkshopLayout is not { } layout) return;
        if (panel == "objects") layout.StudioLayersVisible = visible;
        else layout.StudioPropertiesVisible = visible;
        ApplyStudioInspectorPreferences();
    }

    private void ApplyStudioInspectorPreferences()
    {
        ArrangeStudioInspectors();
        UpdatePanelMenu();
        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }

    private Control CreateWorkshopTools()
    {
        var tools = new StackPanel { Spacing = 3, Margin = new Thickness(4) };
        Add("Sélection", SelectCreationTool, "select");
        Add("Rectangle", () => UiCommands.CreateShape.Execute(ShapeType.Rectangle), "rectangle");
        Add("Ellipse", () => UiCommands.CreateShape.Execute(ShapeType.Ellipse), "circle");
        Add("Polygone", () => UiCommands.CreateShape.Execute(ShapeType.RegularPolygon), "polygon");
        Add("Ligne", () => UiCommands.CreateShape.Execute(ShapeType.Line), "line");
        Add("Plume", () => UiCommands.CreateShape.Execute(ShapeType.Path), "path");
        AddCommand("Éditer les nœuds", "path.nodes.edit", "node-angle");
        Add("Texte", () => UiCommands.CreateShape.Execute(ShapeType.Text), "text");
        Add("Image", () => _ = ChooseCreationImageAsync(), "image");
        AddCommand("Découper", SmartCutSession.CommandId, "scissors");
        AddCommand("Pipette", "color.eyedropper", "eyedropper");
        AddCommand("Dégradé", "color.gradient.edit", "gradient");
        tools.Children.Add(new Separator());
        foreach (var (tool, icon) in new[]
        {
            (RasterTool.Brush, "raster-brush"), (RasterTool.Spray, "raster-spray"), (RasterTool.Smudge, "raster-smudge"),
            (RasterTool.Eraser, "raster-eraser"), (RasterTool.Bucket, "fill"), (RasterTool.Gradient, "gradient")
        }) Add(RasterToolName(tool), () => SetRasterTool(tool), icon);
        tools.Children.Add(CreateRasterSelectionMenu());
        return _workshopCreationTools = new ScrollViewer { Content = tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        void Add(string title, Action click, string icon)
        {
            var tool = OpenDarkIcons.Button(icon, title);
            tool.Width = 36;
            tool.Height = 33;
            tool.Click += (_, _) =>
            {
                StopRasterTool();
                if (_artworkView == ArtworkView.TemplateUv || _workshopDisplay != WorkshopDisplay.Composition || _workshopLayout == 1)
                    ShowStudioCreation();
                if (_paintDraft != null || _paintMaskTool != PaintMaskTool.None) ResetPaintMaskEdit();
                click();
            };
            tools.Children.Add(tool);
        }

        void AddCommand(string title, string commandId, string icon) =>
            Add(title, () => UiCommands.FindCommand(commandId)?.Execute(null), icon);
    }

    private static WorkspaceLayout CreateStudioLayout(WorkspaceLayout layout)
    {
        layout.Panels = layout.Panels.Select(panel => panel with { Visible = false }).ToList();
        layout.Toolbars = [new("main", ToolbarDock.Top, 0, false), layout.StudioContext ?? layout.Toolbars.Single(t=>t.Id=="context")];
        return layout;
    }

    private void SetStudioPanels(bool visible)
    {
        _studioPanelsMounted = visible;
        _workshopCreationTools!.IsVisible = visible;
        ShapePropertiesView.FindControl<Panel>("PropertiesIllustration")!.IsVisible = !visible;
        DockShell.SetStudioPanels(visible ? _studioLayers : null, visible ? _studioProperties : null);
        ArrangeStudioInspectors();
    }

    private void OnToggleStudioNavigation(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: not null } document) return;
        WorkshopEditorNavigation.IsVisible = !WorkshopEditorNavigation.IsVisible;
        if (WorkshopEditorNavigation.IsVisible) FitWorkshopNavigation(WorkspaceGrid.Bounds.Width);
        if (_workshopLayout != 1) FitWorkshopPage(document);
    }

    private void OnStudioGuide(object? sender, RoutedEventArgs e) => ShowWorkshopLiveryGuide();

    private Control CreateWorkshopResourcesPanel()
    {
        _workshopResourcesPanel = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        return new ScrollViewer { Content = _workshopResourcesPanel };
    }

    private void ShowWorkshopEditorChrome(Document? document)
    {
        CanvasViewport.PreserveCenterOnResize = document?.Livery != null;
        if (document?.Livery is not { } project)
        {
            WorkshopEditorNavigation.IsVisible = false;
            WorkshopDeliveryStrip.IsVisible = false;
            _workshopFooterContext = null;
            if (_freeWorkshopLayout is { } free)
            {
                SetStudioPanels(false);
                DockShell.Restore(free);
                DockShell.SetHiddenSides(_freeWorkshopHiddenSides);
                _freeWorkshopLayout = null;
            }
            return;
        }
        if (_freeWorkshopLayout == null)
        {
            _freeWorkshopLayout = DockShell.Layout.Normalize();
            _freeWorkshopHiddenSides = DockShell.HiddenSides.ToArray();
            DockShell.Restore(CreateStudioLayout(_freeWorkshopLayout.Normalize()));
            SetStudioPanels(true);
        }

        WorkshopEditorNavigation.Content = null;
        WorkshopEditorNavigation.IsVisible = false;
        WorkshopDeliveryStrip.IsVisible = false;
    }

    private Control WorkshopDeliveryActions(Document document)
    {

        _workshopFooterContext = WorkshopSecondary("");
        _workshopFooterContext.VerticalAlignment = VerticalAlignment.Center;
        var install = WorkshopButton("Installer…", () => UiCommands.TryExecute("livery.install"), true);
        var another = new MenuItem { Header = "Choisir une autre destination…" };
        another.Click += (_, _) => StartDelivery(LiveryDeliveryIntent.Install, true);
        install.ContextMenu = new ContextMenu { Items = { another } };
        ToolTip.SetTip(install, "Installer la livrée · clic droit pour changer de destination");
        var actions = LiveryRow(
            WorkshopButton("Exporter…", () => UiCommands.TryExecute("livery.export")),
            WorkshopButton("Préflight", () => UiCommands.TryExecute("livery.preflight")), install);
        actions.Children.Insert(0,WorkshopButton("Identité de la livrée",()=>EditLiveryIdentity(document)));
        ToolTip.SetTip(actions,_workshopFooterContext);
        RefreshWorkshopFooter(document);
        return actions;
    }

    private void FitWorkshopNavigation(double width)
    {
        var compact = width < 1360;
        WorkshopEditorNavigation.Width = compact ? 56 : Math.Clamp(width * .108, 190, 234);
        if (WorkshopEditorNavigation.Content == null || compact != _workshopNavCompact)
        {
            _workshopNavCompact = compact;
            WorkshopEditorNavigation.Content = CreateWorkshopNavigation("Atelier", compact);
        }
    }

    private void UpdateWorkshopResourcesPanel(LiveryProject project, bool hasModel)
    {
        var panel = _workshopResourcesPanel!;
        panel.Children.Clear();
        panel.Children.Add(WorkshopHeading("Ressources de la livrée", 17));
        panel.Children.Add(WorkshopSecondary(project.Template));
#if ODL_STUDIO_3D
        if (Studio3dEnabled) panel.Children.Add(LiveryLabel(Workshop3dStatus(hasModel ? project.Model : null)));
        if (hasModel) panel.Children.Add(WorkshopSecondary(project.Model!.Path));
#endif
        if (project.RegionLayer != null) panel.Children.Add(WorkshopSecondary("Carte de matériaux associée"));
        if (project.ProtectedLayer != null) panel.Children.Add(WorkshopSecondary("Protections du gabarit associées"));
#if ODL_STUDIO_3D
        if (Studio3dEnabled)
            panel.Children.Add(WorkshopButton(hasModel ? "Changer de modèle…" : "Associer un modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs())));
#endif
        panel.Children.Add(WorkshopButton("Template et matériaux…", () => OnLiveryMaterials(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Associer un masque de couverture UV vérifié…", () => _ = ImportRasterUvCoverage()));
        var padding = new NumericUpDown { Minimum = 0, Maximum = 32, Increment = 1, Value = project.UvPadding, FormatString = "0" };
        Avalonia.Automation.AutomationProperties.SetName(padding, "Débordement UV à l’export (px)");
        ToolTip.SetTip(padding, "0 désactive le débordement. Nécessite une couverture UV vérifiée.");
        padding.ValueChanged += (_, _) =>
        {
            if (_viewModel?.Document is Document { Livery: { } current } document
                && padding.Value is { } value && (int)value != current.UvPadding)
                UpdateLiveryMetadata(document, current with { UvPadding = (int)value }, "Débordement UV à l’export");
        };
        panel.Children.Add(LiveryRow(WorkshopSecondary("Débordement UV à l’export (px)"), padding));
        if (project.Game != "studio3d") panel.Children.Add(WorkshopButton("Options du jeu…", () => OnLiveryGameOptions(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Logos et numéros", () => OnLiveryLogos(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Variantes d’équipe…", () => OnLiveryVariants(null, new RoutedEventArgs())));
    }

    internal static string WorkshopDimensions(LiveryProject project) => $"{project.Width} × {project.Height} px";

    private void RefreshWorkshopFooter(Document document)
    {
        if (_workshopFooterContext == null || document.Livery is not { } project) return;
#if ODL_STUDIO_3D
        var status = Studio3dEnabled
            ? Workshop3dStatus(project.Model?.Sha256 == _liveryMesh?.Sha256 ? project.Model : null)
            : "Atelier UV";
#else
        const string status = "Atelier UV";
#endif
        _workshopFooterContext.Text = $"{document.LiveryName} · {status} · "
            + WorkshopDimensions(project);
    }

#if ODL_STUDIO_3D
    private static string Workshop3dStatus(LiveryModel? model) => model switch
    {
        null => "UV seulement",
        { AutoMesh: { } reconstruction } => AutoMeshDescription(reconstruction.Fidelity),
        { DenseReconstruction: true } => "AutoMesh · aperçu 3D reconstruit",
        { UvConfirmed: true } => "UV + 3D compatible",
        _ => "Aperçu 3D"
    };
#endif
}
