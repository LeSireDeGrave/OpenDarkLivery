// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private WorkspaceLayout? _freeWorkshopLayout;
    private DockSide[] _freeWorkshopHiddenSides = [];
    private StackPanel? _workshopResourcesPanel;
    private TextBlock? _workshopFooterContext;
    private bool _workshopNavCompact;

    private Control CreateWorkshopTools()
    {
        var tools = new StackPanel { Spacing = 6, Margin = new Thickness(8) };
        tools.Children.Add(WorkshopHeading("Outils de création", 17));
        Add("Sélection", SelectCreationTool, "select");
        Add("Rectangle", () => UiCommands.CreateShape.Execute(ShapeType.Rectangle), "rectangle");
        Add("Ellipse", () => UiCommands.CreateShape.Execute(ShapeType.Ellipse), "circle");
        Add("Plume", () => UiCommands.CreateShape.Execute(ShapeType.Path), "path");
        Add("Texte", () => UiCommands.CreateShape.Execute(ShapeType.Text), "text");
        Add("Image", () => _ = ChooseCreationImageAsync(), "image");
        tools.Children.Add(new Separator());
        Add("Symétrie UV…", () => OnLiverySymmetry(null, new RoutedEventArgs()));
        Add("Continuité carrosserie…", () => OnLiveryContinuity(null, new RoutedEventArgs()));
        return _workshopCreationTools = new ScrollViewer { Content = tools };

        void Add(string title, Action click, string? icon = null)
        {
            var tool = WorkshopButton(title, click);
            tool.Classes.Add("workshop-entry");
            var label = WorkshopHeading(title, 15);
            tool.Content = icon == null ? label : new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { new Views.OpenDarkIcon { Key = icon, Width = 17, Height = 17 }, label }
            };
            Avalonia.Automation.AutomationProperties.SetName(tool, title);
            tools.Children.Add(tool);
        }
    }

    private Control CreateWorkshopResourcesPanel()
    {
        _workshopResourcesPanel = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        return new ScrollViewer { Content = _workshopResourcesPanel };
    }

    private void ShowWorkshopEditorChrome(Document? document)
    {
        if (document?.Livery is not { } project)
        {
            WorkshopEditorNavigation.IsVisible = false;
            WorkshopDeliveryStrip.IsVisible = false;
            _workshopFooterContext = null;
            if (_freeWorkshopLayout is { } free)
            {
                _freeWorkshopLayout = null;
                DockShell.Restore(free);
                DockShell.SetHiddenSides(_freeWorkshopHiddenSides);
            }
            return;
        }
        if (_freeWorkshopLayout == null)
        {
            _freeWorkshopLayout = DockShell.Layout.Normalize();
            _freeWorkshopHiddenSides = DockShell.HiddenSides.ToArray();
            var layout = _freeWorkshopLayout.Normalize();
            layout.Move("objects", DockSide.Right, 0);
            layout.Move("properties", DockSide.Right, 1);
            layout.Move("workshop-resources", DockSide.Right, 2);
            layout.Move("workshop-tools", DockSide.Left, 0);
            layout.Active[DockSide.Right] = "objects";
            layout.Active[DockSide.Left] = "workshop-tools";
            var width = WorkspaceGrid.Bounds.Width > 0 ? WorkspaceGrid.Bounds.Width : Bounds.Width;
            layout.LeftWidth = Math.Max(layout.LeftWidth, Math.Clamp(width * .13, 205, 270));
            layout.RightWidth = Math.Max(layout.RightWidth, Math.Clamp(width * .18, 300, 420));
            DockShell.Restore(layout);
            DockShell.ShowPanel("objects");
        }

        WorkshopEditorNavigation.Content = null;
        FitWorkshopNavigation(WorkspaceGrid.Bounds.Width);
        WorkshopEditorNavigation.IsVisible = true;
        WorkshopDeliveryStrip.IsVisible = true;
        var profile = LiveryGames.Get(project.Game);
        var exportSupported = profile.CanExport
            && (project.Game != "ams2" || string.Equals(project.Vehicle, Automobilista2Profile.Vehicle, StringComparison.OrdinalIgnoreCase));
        _workshopFooterContext = WorkshopSecondary("");
        _workshopFooterContext.VerticalAlignment = VerticalAlignment.Center;
        var actions = LiveryRow(
            WorkshopButton("Enregistrer", () => RunOdlSave(false)),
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
        panel.Children.Add(LiveryLabel(hasModel ? "UV + 3D compatible" : "UV seulement"));
        if (hasModel) panel.Children.Add(WorkshopSecondary(project.Model!.Path));
        if (project.RegionLayer != null) panel.Children.Add(WorkshopSecondary("Carte de matériaux associée"));
        if (project.ProtectedLayer != null) panel.Children.Add(WorkshopSecondary("Protections du gabarit associées"));
        panel.Children.Add(WorkshopButton(hasModel ? "Changer de modèle…" : "Associer un OBJ…", () => OnLiveryPreview(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Template et matériaux…", () => OnLiveryMaterials(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Options du jeu…", () => OnLiveryGameOptions(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Logos et numéros", () => OnLiveryLogos(null, new RoutedEventArgs())));
        panel.Children.Add(WorkshopButton("Variantes d’équipe…", () => OnLiveryVariants(null, new RoutedEventArgs())));
    }

    private void RefreshWorkshopFooter(Document document)
    {
        if (_workshopFooterContext == null || document.Livery is not { } project) return;
        var (width, height) = LiveryGames.Get(project.Game).OutputSize(project);
        var artwork = document.Layers.Where(layer => ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration).ToArray();
        var compatible = project.Model is { UvConfirmed: true } model && _liveryMesh?.Sha256 == model.Sha256;
        _workshopFooterContext.Text = $"{document.Title} · {(compatible ? "UV + 3D compatible" : "UV seulement")} · "
            + $"{artwork.Length} calque(s) de design · {artwork.Sum(layer => layer.Shapes.Count)} objet(s) · {width} × {height} px";
    }
}
