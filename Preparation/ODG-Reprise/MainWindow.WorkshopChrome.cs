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
    private Grid? _studioInspector;
    private ContentControl? _studioLayers, _studioProperties;
    private WrapPanel? _studioLayerActions;
    private ILayer? _studioSelectedLayer;
    private ComboBox? _studioLayerOutput;
    private NumericUpDown? _studioLayerOpacity;
    private ComboBox? _studioRasterBlend;
    private Control? _studioRasterMaskActions;
    private bool _refreshingStudioLayer;
    private Button? _groupStudioLayers, _ungroupStudioLayers;

    private ILayer[] SelectedStudioLayers() => (ObjectBrowserView.SelectedItems ?? Array.Empty<object>())
        .OfType<ViewModels.ObjectBrowserLayerRowViewModel>().Select(row => row.Layer).Distinct().ToArray();

    private void RefreshStudioGrouping()
    {
        if (_groupStudioLayers == null || _ungroupStudioLayers == null
            || _viewModel?.Document is not Document { Livery: { } project } document) return;
        var selected = SelectedStudioLayers();
        _groupStudioLayers.IsVisible = selected.Length > 1 && selected.All(layer =>
            ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration);
        _ungroupStudioLayers.IsVisible = selected.Any(layer => project.Settings(layer).Group != null);
    }

    private void GroupStudioLayers(bool ungroup)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || IsFinalArtworkPreview) return;
        var selected = SelectedStudioLayers()
            .Where(layer => ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration).ToArray();
        if (!ungroup && selected.Length < 2 || selected.Length == 0) return;
        var settings = (project.LayerSettings ?? []).ToDictionary(item => item.Layer);
        string? group = null;
        if (!ungroup)
        {
            var number = 1;
            do group = $"Groupe de calques {number++}";
            while (settings.Values.Any(item => item.Group == group));
        }
        foreach (var layer in selected)
        {
            var updated = project.Settings(layer) with { Group = group };
            if (updated.Group == null && updated.Opacity == 1 && !updated.Export.HasValue && updated.Raster == null) settings.Remove(layer.Id);
            else settings[layer.Id] = updated;
        }
        UpdateLiveryMetadata(document, project with { LayerSettings = settings.Count == 0 ? null : settings.Values.ToArray() },
            ungroup ? "Dégrouper les calques" : "Grouper les calques");
        RefreshStudioGrouping();
    }

    private void ShowStudioLayerProperties(Document? document, ILayer? layer)
    {
        var host = ShapePropertiesView.FindControl<ContentControl>("StudioLayerPropertiesHost")!;
        _studioSelectedLayer = layer;
        _studioLayerOutput = null;
        _studioLayerOpacity = null;
        _studioRasterBlend = null;
        _studioRasterMaskActions = null;
        host.Content = null;
        if (document?.Livery is not { } project || layer == null) return;
        var role = ArtworkLayerRoles.ForLayer(document, layer);
        var body = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 5) };
        body.Children.Add(WorkshopSecondary(project.IsRasterLayer(layer.Id) ? "Peinture raster · canal alpha" : ArtworkLayerRoles.Label(role)));
        if (role is ArtworkLayerRole.Decoration or ArtworkLayerRole.BasePaint && !project.IsVariantLayer(layer.Id))
        {
            _studioLayerOutput = new ComboBox
            {
                ItemsSource = new[] { "Selon la visibilité", "Inclure à l’export", "Exclure de l’export" }
            };
            Avalonia.Automation.AutomationProperties.SetName(_studioLayerOutput, "Contribution du calque à l’export");
            _studioLayerOutput.SelectionChanged += (_, _) =>
            {
                if (!_refreshingStudioLayer && _studioLayerOutput?.SelectedIndex is >= 0 && document.Livery is { } current)
                    UpdateSettings(current, current.Settings(layer) with { Export = _studioLayerOutput.SelectedIndex switch
                    {
                        1 => true, 2 => false, _ => null
                    } }, "Contribution du calque à l’export");
            };
            body.Children.Add(_studioLayerOutput);
        }
        if (role == ArtworkLayerRole.Decoration)
        {
            _studioLayerOpacity = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 5, FormatString = "0" };
            Avalonia.Automation.AutomationProperties.SetName(_studioLayerOpacity, "Opacité du calque (%)");
            _studioLayerOpacity.ValueChanged += (_, _) =>
            {
                if (!_refreshingStudioLayer && _studioLayerOpacity?.Value is { } value && document.Livery is { } current
                    && !layer.IsLocked)
                    UpdateSettings(current, current.Settings(layer) with { Opacity = (double)value / 100 }, "Opacité du calque");
            };
            body.Children.Add(LiveryRow(WorkshopSecondary("Opacité (%)"), _studioLayerOpacity));
        }
        if (project.IsRasterLayer(layer.Id))
        {
            _studioRasterBlend = new ComboBox { ItemsSource = new[] { "Normal", "Produit", "Écran", "Incrustation", "Obscurcir", "Éclaircir" } };
            Avalonia.Automation.AutomationProperties.SetName(_studioRasterBlend, "Mode de fusion raster");
            _studioRasterBlend.SelectionChanged += (_, _) =>
            {
                if (!_refreshingStudioLayer && !layer.IsLocked && _studioRasterBlend?.SelectedIndex is >= 0
                    && document.Livery is { } current && current.Settings(layer) is { Raster: { } raster } settings)
                    UpdateSettings(current, settings with { Raster = raster with { Blend = (RasterBlend)_studioRasterBlend.SelectedIndex } }, "Fusion du calque raster");
            };
            body.Children.Add(LiveryRow(WorkshopSecondary("Fusion"), _studioRasterBlend));
            _studioRasterMaskActions = LiveryRow(WorkshopButton("Masquer par la sélection", () => ApplyRasterLayerMask(document, layer, false)),
                WorkshopButton("Retirer le masque", () => ApplyRasterLayerMask(document, layer, true)));
            body.Children.Add(_studioRasterMaskActions);
        }
        host.Content = body;
        RefreshStudioLayerProperties(document);

        void UpdateSettings(LiveryProject current, LiveryLayerSettings changed, string description)
        {
            if (current.Settings(layer) == changed) return;
            var settings = (current.LayerSettings ?? []).Where(entry => entry.Layer != layer.Id).ToList();
            if (changed.Opacity != 1 || changed.Export.HasValue || changed.Group != null || changed.Raster != null) settings.Add(changed);
            UpdateLiveryMetadata(document, current with { LayerSettings = settings.Count == 0 ? null : settings.ToArray() }, description);
        }
    }

    private void RefreshStudioLayerProperties(Document document)
    {
        if (_studioSelectedLayer is not { } layer || document.Livery is not { } project) return;
        if (!document.Layers.Contains(layer))
        {
            ShowStudioLayerProperties(null, null);
            return;
        }
        _refreshingStudioLayer = true;
        try
        {
            var settings = project.Settings(layer);
            if (_studioLayerOutput != null)
                _studioLayerOutput.SelectedIndex = settings.Export switch { true => 1, false => 2, _ => 0 };
            if (_studioLayerOpacity != null)
            {
                _studioLayerOpacity.Value = (decimal)settings.Opacity * 100;
                _studioLayerOpacity.IsEnabled = !layer.IsLocked;
            }
            if (_studioRasterBlend != null && settings.Raster is { } raster)
            {
                _studioRasterBlend.SelectedIndex = (int)raster.Blend;
                _studioRasterBlend.IsEnabled = !layer.IsLocked;
            }
            if (_studioRasterMaskActions != null) _studioRasterMaskActions.IsEnabled = !layer.IsLocked;
        }
        finally { _refreshingStudioLayer = false; }
    }

    private Control CreateStudioFrame(Control canvas)
    {
        _studioLayers = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _studioProperties = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _studioLayerActions = new WrapPanel { Margin = new Thickness(6, 0, 6, 3) };
        var layers = new Grid { RowDefinitions = new("*,Auto"), Children = { _studioLayers, _studioLayerActions } };
        Grid.SetRow(_studioLayerActions, 1);
        var split = new GridSplitter { Height = 5, ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(split, 1);
        Grid.SetRow(_studioProperties, 2);
        _studioInspector = new Grid { Width = 318, RowDefinitions = new("11*,Auto,9*"), IsVisible = false,
            Children = { layers, split, _studioProperties } };
        var tools = CreateWorkshopTools();
        tools.IsVisible = false;
        Grid.SetColumn(canvas, 1);
        Grid.SetColumn(_studioInspector, 2);
        var frame = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Children = { tools, canvas, _studioInspector } };
        frame.SizeChanged += (_, e) => _studioInspector.Width = Math.Clamp(e.NewSize.Width * .25, 228, 360);
        return frame;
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
        layout.Toolbars = [new("main", ToolbarDock.Top, 0, false), layout.StudioContext ?? new("context", ToolbarDock.Top, 0, true)];
        return layout;
    }

    private void SetStudioPanels(bool visible)
    {
        _studioInspector!.IsVisible = _workshopCreationTools!.IsVisible = visible;
        ShapePropertiesView.FindControl<Button>("HidePropertiesButton")!.IsVisible = !visible;
        ShapePropertiesView.FindControl<Panel>("PropertiesIllustration")!.IsVisible = !visible;
        DockShell.SetStudioPanels(visible ? _studioLayers : null, visible ? _studioProperties : null);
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
                _freeWorkshopLayout = null;
                SetStudioPanels(false);
                DockShell.Restore(free);
                DockShell.SetHiddenSides(_freeWorkshopHiddenSides);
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
        WorkshopDeliveryStrip.IsVisible = true;
        var profile = LiveryGames.Get(project);
        var exportSupported = profile.CanExport;
        _workshopFooterContext = WorkshopSecondary("");
        _workshopFooterContext.VerticalAlignment = VerticalAlignment.Center;
        var actions = project.Game == "studio3d" ? new WrapPanel() : LiveryRow(
            WorkshopButton("Exporter…", () => OpenLiveryDelivery(LiveryDeliveryIntent.Export)),
            WorkshopButton("Préflight", () => OpenLiveryDelivery(LiveryDeliveryIntent.Preflight)),
            WorkshopButton("Installer…", () => OpenLiveryDelivery(LiveryDeliveryIntent.Install), true));
        foreach (var button in actions.Children.OfType<Button>())
        {
            if (Equals(button.Content, "Exporter…")) button.IsEnabled = exportSupported;
            if (Equals(button.Content, "Installer…")) button.IsEnabled = profile.CanInstall && exportSupported;
        }
        var footer = new Grid { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto") };
        footer.Children.Add(_workshopFooterContext);
        footer.Children.Add(actions);
        void Fit(double width)
        {
            var narrow = width < 1060;
            Grid.SetColumn(actions, narrow ? 0 : 1);
            Grid.SetRow(actions, narrow ? 1 : 0);
        }
        footer.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Fit(Bounds.Width);
        WorkshopDeliveryStrip.Content = WorkshopPanel(footer, 7);
        RefreshWorkshopFooter(document);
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
        panel.Children.Add(LiveryLabel(hasModel ? project.Model?.UvConfirmed == true ? "UV + 3D compatible" : "Aperçu 3D" : "UV seulement"));
        if (hasModel) panel.Children.Add(WorkshopSecondary(project.Model!.Path));
        if (project.RegionLayer != null) panel.Children.Add(WorkshopSecondary("Carte de matériaux associée"));
        if (project.ProtectedLayer != null) panel.Children.Add(WorkshopSecondary("Protections du gabarit associées"));
        panel.Children.Add(WorkshopButton(hasModel ? "Changer de modèle…" : "Associer un modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs())));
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

    private void RefreshWorkshopFooter(Document document)
    {
        if (_workshopFooterContext == null || document.Livery is not { } project) return;
        var (width, height) = LiveryGames.Get(project).OutputSize(project);
        var compatible = project.Model is { UvConfirmed: true } model && _liveryMesh?.Sha256 == model.Sha256;
        var modelLoaded = project.Model != null && _liveryMesh?.Sha256 == project.Model.Sha256;
        var status = compatible ? "UV + 3D compatible" : modelLoaded ? "Aperçu 3D" : "UV seulement";
        _workshopFooterContext.Text = $"{document.Title} · {status} · "
            + $"{width} × {height} px";
    }
}
