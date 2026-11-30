// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Grid? _workshopViews;
    private StackPanel? _workshopToolbar;
    private Border? _workshopToolbarFrame;
    private ContentControl? _workshopPreviewHost;
    private GridSplitter? _workshopSplitter;
    private Action? _detachWorkshopPreview;
    private LiveryProject? _renderedWorkshopProject;
    private string? _workshopRecovery;
    private int _workshopLayout;
    private Button[] _workshopModeButtons = [];
    private bool _workshopResourceControlsExpanded;
    private (Guid Document, string Variant, byte[] Dds)? _workshopThumbnail;

    private Control CreateWorkshopWorkspace()
    {
        _workshopToolbar = new() { Spacing = 4, Margin = new Thickness(6, 4) };
        _workshopToolbarFrame = new() { Child = _workshopToolbar, Classes = { "od-structure" }, IsVisible = false };
        _workshopViews = new() { RowDefinitions = new("0,0,*") };
        _workshopPreviewHost = new() { IsVisible = false };
        _workshopSplitter = new() { ResizeDirection = GridResizeDirection.Rows, IsVisible = false };
        Grid.SetRow(_workshopSplitter, 1);
        Grid.SetRow(CanvasViewport, 2);
        _workshopViews.Children.Add(CanvasViewport);
        _workshopViews.Children.Add(_workshopSplitter);
        _workshopViews.Children.Add(_workshopPreviewHost);
        _artworkViewBar = new StackPanel { Margin = new Thickness(6, 4), IsVisible = false };
        _finalExportHost = new Border { IsVisible = false };
        _finalExportHost[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelBackground");
        Grid.SetRow(_finalExportHost, 2);
        _workshopViews.Children.Add(_finalExportHost);
        var root = new Grid { RowDefinitions = new("Auto,Auto,*"), Children = { _workshopToolbarFrame, _artworkViewBar, _workshopViews } };
        Grid.SetRow(_artworkViewBar, 1);
        Grid.SetRow(_workshopViews, 2);
        WorkspaceGrid.SizeChanged += (_, e) =>
        {
            if (!WorkshopEditorNavigation.IsVisible) return;
            var compact = _workshopNavCompact;
            FitWorkshopNavigation(e.NewSize.Width);
            if (compact != _workshopNavCompact && _workshopLayout != 1
                && _viewModel?.Document is Document document)
                FitWorkshopPage(document);
        };
        Closed += (_, _) => { DetachWorkshopPreview(); _finalExportRefresh?.Stop(); ClearFinalExport(); ClearCreationReference(); };
        return root;
    }

    private void ResumeWorkshopEditor()
    {
        WorkshopStart.IsVisible = false;
        WorkshopStartContent.Content = null;
        MainMenu.IsVisible = true;
        WorkspaceGrid.IsVisible = true;
        _workshopDraft = null;
        CanvasViewport.Focus();
    }

    private void EnterWorkshopEditor()
    {
        _workshopEditorOpened = true;
        UpdateWindowTitle();
        _workshopDesignSourcePath = null;
        ResumeWorkshopEditor();
        _workshopRecovery = null;
        _workshopThumbnail = null;
        _workshopLayout = 0;
        DetachWorkshopPreview();
        ShowWorkshopEditorChrome(_viewModel?.Document as Document);
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            _liveryMesh = null;
            if (_workshopToolbarFrame != null) _workshopToolbarFrame.IsVisible = false;
            if (_viewModel?.Document is Document { LayeredSource: not null } layered) FitWorkshopPage(layered);
            return;
        }
        if (_liveryMeshDocument != document.OdlId || _liveryMesh?.Sha256 != project.Model?.Sha256)
            _liveryMesh = null;
        ShowWorkshopToolbar(project);
        if (_liveryMesh != null) OpenWorkshopPreview(document, project, _liveryMesh,
            project.Game == "studio3d" ? _liveryMesh.HasActiveUvs ? 2 : 1 : 0);
        else if (project.Model is { UvConfirmed: true } or { UvSet: not null }) _ = RestoreWorkshopModel(document, project);
        FitWorkshopPage(document);
    }

    private void FitWorkshopPage(Document document)
    {
        var id = document.OdlId;
        Dispatcher.UIThread.Post(() =>
        {
            if (!WorkshopStart.IsVisible && document.OdlId == id)
                CanvasViewport.FitWorldBounds(document.PageBounds);
        }, DispatcherPriority.Loaded);
    }

    private async Task RestoreWorkshopModel(Document document, LiveryProject project)
    {
        var id = document.OdlId;
        var registered = _workshopCatalog.FindModel(project);
        var sibling = string.IsNullOrWhiteSpace(document.FilePath) ? null
            : Path.Combine(Path.GetDirectoryName(document.FilePath)!, Path.GetFileName(project.Model!.Path));
        if (registered == null && !File.Exists(sibling)) return;
        try
        {
            var model = project.Model!;
            var mesh = await Task.Run(() => new[] { registered?.Path, sibling }.OfType<string>().Distinct()
                .Where(File.Exists).Select(path => model.UvSet is { } set
                    ? StudioModel.Read(path).Mesh(set, model.Material, model.UvConfirmed) : LiveryObjMesh.Read(path))
                .FirstOrDefault(item => item.Sha256 == model.Sha256));
            if (document.OdlId != id || document.Livery != project || WorkshopStart.IsVisible) return;
            if (mesh == null) throw new InvalidDataException("L’empreinte du modèle connu a changé.");
            _liveryMesh = mesh;
            _liveryMeshDocument = id;
            OpenWorkshopPreview(document, project, mesh, project.Game == "studio3d" ? mesh.HasActiveUvs ? 2 : 1 : 0);
            FitWorkshopPage(document);
        }
        catch (Exception error)
        {
            if (document.OdlId != id || document.Livery != project) return;
            _workshopRecovery = error.Message;
            ShowWorkshopToolbar(project);
        }
    }

    private void ShowWorkshopToolbar(LiveryProject project, Control? controls = null)
    {
        var toolbar = _workshopToolbar!;
        toolbar.Children.Clear();
        _workshopToolbarFrame!.IsVisible = true;
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        var context = WorkshopHeading(project.Game == "studio3d" ? project.Template : vehicle.Label, 14);
        context.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        context.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var model = _liveryMesh?.Sha256 == project.Model?.Sha256 && _liveryMesh != null;
        if (_studio3dView != null) _studio3dView.IsVisible = model;
        var uv = WorkshopButton("UV 2D", () => SetWorkshopLayout(0));
        var only3d = WorkshopButton("3D", () => SetWorkshopLayout(1));
        var shared = WorkshopButton("3D + UV", () => SetWorkshopLayout(2));
        only3d.IsEnabled = shared.IsEnabled = model;
        _workshopModeButtons = [uv, only3d, shared];
        var resources = new StackPanel { Spacing = 4, IsVisible = _workshopResourceControlsExpanded };
        var toggle = new ToggleButton { Content = "Ressources et aperçu 3D", IsChecked = _workshopResourceControlsExpanded };
        toggle.IsCheckedChanged += (_, _) =>
            resources.IsVisible = _workshopResourceControlsExpanded = toggle.IsChecked == true;
        toolbar.Children.Add(LiveryRow(context, WorkshopSecondary(vehicle.DisplayCategory + " · " + LiveryGames.Get(project.Game).Name),
            toggle));
        toolbar.Children.Add(resources);
        resources.Children.Add(LiveryRow(uv, shared,
            WorkshopButton("Cadrer l'UV", () => { if (_workshopLayout == 1) SetWorkshopLayout(2); FitWorkshopPage((Document)_viewModel!.Document); }),
            WorkshopButton("Ressources UV", () => DockShell.ShowPanel("workshop-resources"))));
        if (!model)
            resources.Children.Add(LiveryRow(WorkshopSecondary((vehicle.IsPorscheRsr
                ? "Aperçu 3D ODL indisponible : aucun maillage compatible associé"
                : "Aucun modèle 3D compatible associé.")
                + (_workshopRecovery == null ? "" : " " + _workshopRecovery)),
                LiveryButton("Associer un modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs()))));
        else
            resources.Children.Add(LiveryRow(LiveryButton("Remplacer le modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs()))));
        if (vehicle.IsPorscheRsr && project.TemplateLayers is { Length: > 0 })
            resources.Children.Add(WorkshopSecondary("Template UV chargé — Porsche 911 RSR-19"));
        if (controls != null) resources.Children.Add(controls);
        if (_viewModel?.Document is Document current)
        {
            UpdateWorkshopResourcesPanel(project, model);
            RefreshWorkshopFooter(current);
        }
        SetWorkshopLayout(_workshopLayout);
    }

    private void SetWorkshopLayout(int mode)
    {
        if (_workshopViews == null) return;
        if (_artworkView == ArtworkView.FinalExport) mode = 0;
        if (_workshopPreviewHost!.Content == null) mode = 0;
        if (mode == 1) StopRasterTool();
        var changed = _workshopLayout != mode;
        _workshopLayout = mode;
        _studio3dView?.Classes.Set("accent", mode == 1);
        if (_artworkViewButtons.Length > 0)
            _artworkViewButtons[0].Classes.Set("accent", mode != 1 && _artworkView == ArtworkView.Creation);
        _workshopPreviewHost.IsVisible = mode != 0;
        CanvasViewport.IsVisible = mode != 1 && _artworkView != ArtworkView.FinalExport;
        _workshopSplitter!.IsVisible = mode == 2;
        _workshopViews.RowDefinitions[0].Height = mode == 0 ? new GridLength(0) : new GridLength(1.45, GridUnitType.Star);
        _workshopViews.RowDefinitions[1].Height = new GridLength(mode == 2 ? 5 : 0);
        _workshopViews.RowDefinitions[2].Height = mode == 1 ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        for (var index = 0; index < _workshopModeButtons.Length; index++)
        {
            if (index == mode) _workshopModeButtons[index].Classes.Add("accent");
            else _workshopModeButtons[index].Classes.Remove("accent");
        }
        if (changed && mode != 1 && _viewModel?.Document is Document document) FitWorkshopPage(document);
    }

    private async void OnLiveryPreview(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await OdlMessage("Aperçu 3D", "Ouvrez ou créez une livrée pour une voiture.");
            return;
        }
        if (sender != null && _liveryMeshDocument == document.OdlId && _liveryMesh?.Sha256 == project.Model?.Sha256
            && _liveryMesh != null)
        {
            ResumeWorkshopEditor();
            if (_workshopPreviewHost?.Content == null) OpenWorkshopPreview(document, project, _liveryMesh, 2);
            else SetWorkshopLayout(2);
            return;
        }
        await ChooseStudioModel(document, project);
    }

    private async Task<LiveryObjMesh?> PickLiveryModel(Document document, LiveryProject project)
    {
        try
        {
            if (!await ConfirmAsync("Associer un modèle 3D",
                "Choisissez uniquement un OBJ que vous êtes autorisé à utiliser et dont vous avez vérifié la correspondance avec le guide UV de ce véhicule.",
                "Choisir l’OBJ", 285)) return null;
            if (await PickWorkshopFile("Carrosserie OBJ avec UV", ObjWorkshopFiles) is not { } path) return null;
            var (mesh, asset) = await RunLiveryIo(() =>
                (LiveryObjMesh.Read(path), WorkshopAsset.Read(path, "OBJ fourni et UV confirmés")));
            if (mesh.Sha256 != asset.Sha256) throw new IOException("L’OBJ a changé pendant sa lecture.");
            if (document.Livery != project) return null;
            var updated = project with { Model = new(Path.GetFileName(path), mesh.Sha256, true) };
            _workshopCatalog.SaveModel(updated, asset);
            _liveryMesh = mesh;
            _liveryMeshDocument = document.OdlId;
            UpdateLiveryMetadata(document, updated, "Associer un modèle 3D");
            ResumeWorkshopEditor();
            OpenWorkshopPreview(document, updated, mesh, 2);
            return mesh;
        }
        catch (Exception error) { await OdlMessage("Aperçu 3D", error.Message); return null; }
    }

    private void DetachWorkshopPreview()
    {
        var cleanup = _detachWorkshopPreview;
        _detachWorkshopPreview = null;
        cleanup?.Invoke();
        _renderedWorkshopProject = null;
        if (_workshopPreviewHost != null) _workshopPreviewHost.Content = null;
        SetWorkshopLayout(0);
    }

    private void OpenWorkshopPreview(Document document, LiveryProject project, LiveryObjMesh mesh, int layout)
    {
        DetachWorkshopPreview();
        if (project.Model is not { } model || !model.UvConfirmed && model.UvSet == null || model.Sha256 != mesh.Sha256)
        {
            ShowWorkshopToolbar(project);
            return;
        }
        var id = document.OdlId;
        var preview = new LiveryPreviewControl(mesh, project.Zones);
        Avalonia.Media.Imaging.Bitmap? thumbnailBitmap = null;
        var frame = new Grid { RowDefinitions = new("*,Auto,Auto") };
        var message = LiveryLabel("Glisser pour tourner · Clic droit pour décaler · Molette pour zoomer");
        Grid.SetRow(message, 2);
        frame.Children.Add(preview);
        frame.Children.Add(message);
        _workshopPreviewHost!.Content = frame;
        _renderedWorkshopProject = project;
        var mode = new ComboBox { ItemsSource = new[] { "Livrée", "Repères UV", "Zones", "Îlots UV", "Maillage" }, SelectedIndex = 0 };
        var variant = LiveryVariantChoice(project);
        var front = mesh.Source?.IsGltf == true ? MathF.PI : 0;
        mode.SelectionChanged += (_, _) => { if (mode.SelectedIndex >= 0) preview.SetMode((LiveryPreviewMode)mode.SelectedIndex); };
        var actions = new StackPanel { Spacing = 4, Children =
        {
            LiveryRow(mode, variant,
                LiveryButton("Trois-quarts", () => preview.SetView(front + .65f, mesh.Source == null ? -.21f : -.32f)),
                LiveryButton("Avant", () => preview.SetView(front, 0)),
                LiveryButton("Arrière", () => preview.SetView(front + MathF.PI, 0)),
                LiveryButton("Gauche", () => preview.SetView(MathF.PI / 2, 0)),
                LiveryButton("Droite", () => preview.SetView(-MathF.PI / 2, 0)),
                LiveryButton("Dessus", () => preview.SetView(front, -MathF.PI / 2)))
        } };
        if (mesh.Source != null)
        {
            var export = LiveryRow(LiveryButton("Exporter le modèle 3D…", async () => await Export(false)));
            if (FindBlender() != null)
                export.Children.Add(LiveryButton("Ouvrir dans Blender…", async () => await Export(true)));
            if (mesh.HasActiveUvs)
                export.Children.Add(LiveryButton("Générer les sélections UV", async () =>
                {
                    try
                    {
                        if (document.OdlId != id || document.Livery is not { } current || current.Model != model) return;
                        var key = UvProfileKey.For(current, RasterSize(current));
                        await Task.Run(() => StudioModelAtlas.SaveSelections(mesh, key,
                            WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, key)));
                        if (document.OdlId != id || document.Livery?.Model != model) return;
                        SetLoadedUvProfile(null, null);
                        message.Text = "Sélections disponibles dans Profil UV. La qualification des surfaces peinturables reste manuelle.";
                    }
                    catch (Exception error) { message.Text = error.Message; }
                }));
            actions.Children.Add(export);
            if (!mesh.HasActiveUvs)
                message.Text = project.Game == "studio3d"
                    ? "Visualisation du modèle · Dépliez une carte UV dans Blender pour générer un atlas de peinture."
                    : "Visualisation du modèle avec ses matériaux d’origine · Correspondance de l’atlas à confirmer.";

            async Task Export(bool blender)
            {
                if (document.OdlId == id && document.Livery is { } current && current.Model == model)
                    await ExportStudioModel(document, current, mesh, SelectedLiveryVariant(current, variant), blender, message);
            }
        }
        if (project.Game == "ams2")
        {
            var exposure = new Slider { Minimum = -2, Maximum = 2, Value = 0, Width = 100 };
            var backdrop = new ComboBox { ItemsSource = new[] { "Studio", "Clair", "Transparent" }, SelectedIndex = 0 };
            var thumbnail = new Image { MaxHeight = 100, Stretch = Avalonia.Media.Stretch.Uniform, IsVisible = false };
            var cameraActions = new StackPanel { Spacing = 4, Children =
            {
                LiveryLabel("Cadrez la voiture avec la caméra de l’atelier."),
                LiveryRow(LiveryLabel("Exposition"), exposure, backdrop,
                    LiveryButton("Créer la miniature", async () =>
                    {
                        try
                        {
                            var name = SelectedLiveryVariant(project, variant)?.Name ?? "";
                            var bytes = await preview.CaptureAms2Preview(exposure.Value, backdrop.SelectedIndex);
                            var png = await Task.Run(() => Ams2Preview.PreviewPng(bytes));
                            if (document.OdlId != id || _renderedWorkshopProject != project) return;
                            _workshopThumbnail = (id, name, bytes);
                            thumbnailBitmap?.Dispose();
                            using var stream = new MemoryStream(png, writable: false);
                            thumbnailBitmap = new Avalonia.Media.Imaging.Bitmap(stream);
                            thumbnail.Source = thumbnailBitmap;
                            thumbnail.IsVisible = true;
                            message.Text = "Miniature 2048 × 600 prête dans le prochain export de cette variante.";
                        }
                        catch (Exception error) { message.Text = error.Message; }
                    })),
                thumbnail
            } };
            actions.Children.Add(new Expander { Header = "Miniature AMS2", Content = cameraActions });
        }
        Grid.SetRow(actions, 1);
        frame.Children.Add(actions);
        ShowWorkshopToolbar(project);
        SetWorkshopLayout(layout);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        void Refresh()
        {
            timer.Stop();
            if (document.OdlId != id || document.Livery is not { } current || current.Model != project.Model
                || !ReferenceEquals(current.Zones, project.Zones) || !ReferenceEquals(current.Variants, project.Variants))
            {
                var wanted = _workshopLayout;
                DetachWorkshopPreview();
                if (document.OdlId == id && document.Livery is { } updated)
                    OpenWorkshopPreview(document, updated, mesh, wanted);
                return;
            }
            try
            {
                if (!mesh.HasActiveUvs) { preview.ClearTexture(); return; }
                var scale = Math.Min(1, 1024.0 / Math.Max(current.Width, current.Height));
                var w = Math.Max(1, (int)(current.Width * scale));
                var h = Math.Max(1, (int)(current.Height * scale));
                var overlay = LiveryTextures.TechnicalImage(document, current.ProtectedLayer, current.ProtectedHash);
                preview.SetTexture(CaptureLiveryPaint(document, current, overlay, w, h, SelectedLiveryVariant(current, variant),
                    preserveAlpha: StudioModelPreservesAlpha(mesh, current), applyUvPadding: false), w, h);
            }
            catch (Exception error) { preview.ClearTexture(); message.Text = error.Message; }
        }
        void QueueUpdate(object? sender, EventArgs e) { timer.Stop(); timer.Start(); }
        timer.Tick += (_, _) => Refresh();
        variant.SelectionChanged += (_, _) => Refresh();
        document.StateChanged += QueueUpdate;
        preview.RenderError += error => message.Text = error;
        preview.Picked += (uv, surface, island) =>
        {
            if (island < 0)
            {
                message.Text = string.IsNullOrWhiteSpace(surface) ? "Surface hors de l’atlas actif." : surface + " · Hors de l’atlas actif";
                return;
            }
            var zone = LiveryPreviewRenderer.FindZone(project.Zones, uv, surface);
            message.Text = $"{(zone?.Name ?? surface)} · Îlot {island + 1} · UV {uv.X:0.000}, {uv.Y:0.000}";
            var page = document.PageBounds;
            var world = new Core.Point(page.MinX + uv.X * page.Width, page.MinY + uv.Y * page.Height);
            var hit = document.Layers.Reverse().Where(layer => layer.IsVisible && !layer.IsLocked && !project.IsTechnical(layer.Id))
                .SelectMany(layer => layer.Shapes.Reverse()).FirstOrDefault(shape => shape.IsVisible && !shape.IsLocked
                    && ShapeHitTester.HitTest(shape, world, 0));
            _selectionService.ReplaceSelection(hit == null ? [] : [hit]);
            if (zone != null) FitLiveryZone(document, zone);
        };
        void HighlightSelection()
        {
            var selected = _selectionService.GetSelectedShapes().Where(shape => !IsEffectivelyLocked(shape)).ToArray();
            if (selected.Length == 0) { preview.SetSelection(null); return; }
            var bounds = selected.Select(shape => shape.GetWorldBounds()).ToArray();
            var (left, top) = project.CanvasToUv(document.PageBounds, bounds.Min(b => b.MinX), bounds.Min(b => b.MinY));
            var (right, bottom) = project.CanvasToUv(document.PageBounds, bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
            preview.SetSelection(new Vector4((float)left, (float)top, (float)right, (float)bottom));
        }
        void SelectionChanged(Core.Services.SelectionChangedEventArgs _) => HighlightSelection();
        _selectionService.SelectionChanged += SelectionChanged;
        _detachWorkshopPreview = () =>
        {
            document.StateChanged -= QueueUpdate;
            _selectionService.SelectionChanged -= SelectionChanged;
            timer.Stop();
            thumbnailBitmap?.Dispose();
            preview.Dispose();
        };
        Refresh();
        HighlightSelection();
    }

    private static void UpdateLiveryMetadata(Document document, LiveryProject updated, string name)
    {
        var previous = document.Livery;
        if (previous == updated) return;
        updated.Validate();
        document.History.Push(new LiveryEdit(name, () => document.Livery = updated, () => document.Livery = previous));
    }
}
