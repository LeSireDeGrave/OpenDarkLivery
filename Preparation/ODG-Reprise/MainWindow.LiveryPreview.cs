// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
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
using OpenDarkLivery.Candidate.Core.Persistence;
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
#if ODL_STUDIO_3D
    private Action? _detachWorkshopPreview;
    private LiveryPreviewControl? _activeWorkshop3d;
    private bool _preferBodyAtlasOnOpen;
    private LiveryProject? _renderedWorkshopProject;
    private string? _workshopRecovery;
    private bool _workshopResourceControlsExpanded;
#endif
    private int _workshopLayout;
    private Button[] _workshopModeButtons = [];
    private (Guid Document, string Variant, byte[] Dds)? _workshopThumbnail;

    private Control CreateWorkshopWorkspace()
    {
        _workshopToolbar = new() { Spacing = 4, Margin = new Thickness(6, 4) };
        _workshopToolbarFrame = new() { Child = _workshopToolbar, Classes = { "od-structure" }, IsVisible = false };
        _workshopViews = new() { RowDefinitions = new("0,0,*"), ColumnDefinitions = new("*,0,0") };
        _workshopPreviewHost = new() { IsVisible = false };
        _workshopSplitter = new() { ResizeDirection = GridResizeDirection.Rows, IsVisible = false,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch };
#if ODL_STUDIO_3D
        _workshopSplitter.DragCompleted += (_, _) => Dispatcher.UIThread.Post(SaveWorkshopSplit, DispatcherPriority.Loaded);
#elif ODL_STUDIO_PRODUCT
        _workshopSplitter.DragCompleted += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if(_studio007==null || !_workshopSplitter.IsVisible)return;
            var left=_workshopViews.ColumnDefinitions[0].ActualWidth;
            var right=_workshopViews.ColumnDefinitions[2].ActualWidth;
            if(left<=0 || right<=0)return;
            var layout=_freeWorkshopLayout??DockShell.Layout;
            layout.WorkshopSideBySideShare=Math.Clamp(left/(left+right),.08,.92);
            layout.WorkshopSplitManual=true;
            _layoutSaveTimer.Stop();_layoutSaveTimer.Start();
        },DispatcherPriority.Loaded);
#endif
        ToolTip.SetTip(_workshopSplitter, "Glisser pour répartir l’espace entre les deux vues");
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
        var root = new Grid { RowDefinitions = new("Auto,Auto,Auto,*"), Children = { _workshopToolbarFrame, _artworkViewBar, _editorTabHost, _workshopViews } };
        Grid.SetRow(_artworkViewBar, 1);
        Grid.SetRow(_editorTabHost, 2);
        Grid.SetRow(_workshopViews, 3);
        WorkspaceGrid.SizeChanged += (_, e) =>
        {
#if ODL_STUDIO_3D
            if (_workshopLayout == 2 && _workshopMaximizedPane == null
                && _workshopAppliedSideBySide != WorkshopSideBySide(e.NewSize.Width))
            {
                UpdateWorkshopLayout();
                FrameVisibleWorkshopUv();
            }
#endif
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
        PlaceEditorDocumentTabs();
        ScheduleTabThumbnail();
        WorkshopStart.IsVisible = false;
        WorkshopStartContent.Content = null;
        _refreshLibreCorsaStudioOptions = null;
        MainMenu.IsVisible = true;
        WorkspaceGrid.IsVisible = true;
        _workshopDraft = null;
        CanvasViewport.Focus();
#if ODL_STUDIO_3D
        if (_restoreStudioOnReturn && _viewModel?.Document is Document { Livery: { } project } document)
        {
            _restoreStudioOnReturn = false;
            RestoreStudioPreview(document, project, preferBody: false);
        }
#endif
    }

    private void EnterWorkshopEditor()
    {
        _previousWorkshop = null;
#if ODL_STUDIO_3D
        var preferBody = _preferBodyAtlasOnOpen;
        _preferBodyAtlasOnOpen = false;
        _restoreStudioOnReturn = false;
        _workshopRecovery = null;
#endif
        _workshopEditorOpened = true;
        UpdateWindowTitle();
        _workshopDesignSourcePath = null;
        ResumeWorkshopEditor();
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
        if (!Studio3dEnabled || _liveryMeshDocument != document.OdlId || _liveryMesh?.Sha256 != project.Model?.Sha256)
            _liveryMesh = null;
        ShowWorkshopToolbar(project);
#if ODL_INTEGRATION_007A
        AttachStudio007(document, project);
#endif
#if ODL_STUDIO_3D
        RestoreStudioPreview(document, project, preferBody);
#endif
        FitWorkshopPage(document);
    }

#if ODL_STUDIO_3D
    private void RestoreStudioPreview(Document document, LiveryProject project, bool preferBody)
    {
        if (!Studio3dEnabled) return;
        if (_liveryMesh != null)
        {
            OpenWorkshopPreview(document, project, _liveryMesh,
                project.Game is "studio3d" or LibreCorsaProfile.GameId ? _liveryMesh.HasActiveUvs ? 2 : 1 : 0);
            if (preferBody) _ = PreferBodyAtlasOnOpen(document, project, _liveryMesh);
        }
        else if (project.Model is { UvConfirmed: true } or { UvSet: not null }) _ = RestoreWorkshopModel(document, project, preferBody);
        else if (project.Model == null) _ = TryUsePreparedVehicleModel(document, project, openMixed: false);
    }
#endif

    private void FitWorkshopPage(Document document)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!WorkshopStart.IsVisible && ReferenceEquals(_viewModel?.Document,document))
            {
                CanvasViewport.FitWorldBounds(document.PageBounds);
                if (document.Livery != null && !IsFinalArtworkPreview) RedrawShapes();
            }
        }, DispatcherPriority.Loaded);
    }

#if ODL_STUDIO_3D
    internal async Task<bool> TryUsePreparedVehicleModel(Document document, LiveryProject project, bool openMixed,
        bool replaceExisting = false)
    {
        if (!Studio3dEnabled || project.Model != null && !replaceExisting
            || _workshopCatalog.FindPreparedModel(project) is not { } prepared) return false;
        var generation = _studio3dGeneration;
        var id = document.OdlId;
        var layout = _workshopLayout;
        try
        {
            var (mesh, package) = await Task.Run(() => _workshopCatalog.LoadPreparedModel(prepared));
            if (generation != _studio3dGeneration || document.OdlId != id || document.Livery != project || WorkshopStart.IsVisible) return false;
            var updated = project with { Model = prepared.Binding };
            UpdateLiveryBinding(document, updated, "Associer le modèle préparé du véhicule", package, null, keepUvProfile: true);
            _liveryMesh = mesh;
            _liveryMeshDocument = id;
            _workshopRecovery = null;
            var showMatchedModel = layout == 0 && _workshopLayout == 0
                && (prepared.IsSurfaceReference || prepared.SurfaceMatch != null);
            OpenWorkshopPreview(document, updated, mesh, openMixed || showMatchedModel ? 2 : _workshopLayout);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or FormatException or System.Text.Json.JsonException)
        {
            if (generation == _studio3dGeneration && document.OdlId == id && document.Livery == project && !WorkshopStart.IsVisible)
            {
                _workshopRecovery = error.Message;
                ShowWorkshopToolbar(project);
            }
            return false;
        }
    }

    private async Task RestoreWorkshopModel(Document document, LiveryProject project, bool preferBody)
    {
        var generation = _studio3dGeneration;
        var id = document.OdlId;
        var embedded = document.PortableModel;
        try
        {
            var filePath = document.FilePath;
            var mesh = await Task.Run(() => ReadWorkshopMesh(project, embedded, filePath));
            if (generation != _studio3dGeneration || document.OdlId != id || document.Livery != project
                || document.PortableModel != embedded || WorkshopStart.IsVisible) return;
            _liveryMesh = mesh;
            _liveryMeshDocument = id;
            OpenWorkshopPreview(document, project, mesh,
                project.Game is "studio3d" or LibreCorsaProfile.GameId ? mesh.HasActiveUvs ? 2 : 1 : 0);
            FitWorkshopPage(document);
            if (preferBody) await PreferBodyAtlasOnOpen(document, project, mesh);
        }
        catch (Exception error)
        {
            if (generation != _studio3dGeneration || document.OdlId != id || document.Livery != project) return;
            _workshopRecovery = error.Message;
            ShowWorkshopToolbar(project);
        }
    }
#endif

    private static string? LinkedStudioModelPath(string? projectPath, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath)) return null;
        var root = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var parts = modelPath.Replace('\\', '/').Split('/');
        if (parts.Length > 0 && parts.All(part => part.Length > 0 && part is not ("." or "..") && !part.Contains(':')))
        {
            var relative = Path.Combine(root, Path.Combine(parts));
            if (File.Exists(relative)) return relative;
        }
        return parts[^1] is "" or "." or ".." || parts[^1].Contains(':') ? null : Path.Combine(root, parts[^1]);
    }

    private LiveryObjMesh ReadWorkshopMesh(LiveryProject project, OdlAttachment? embedded, string? documentPath)
    {
        var model = project.Model!;
        if (embedded != null && model.UvSet is { } embeddedSet)
        {
            var packaged = Bind(StudioModel.ReadBundle(embedded), embeddedSet);
            return packaged.Sha256 == model.Sha256 ? packaged
                : throw new InvalidDataException("Empreinte du modèle incorporé incorrecte.");
        }

        var sibling = LinkedStudioModelPath(documentPath, model.Path);
        var registered = _workshopCatalog.FindModel(project)?.Path;
        Exception? failure = null;
        foreach (var path in new[] { sibling, registered }.OfType<string>().Distinct().Where(File.Exists))
        {
            try
            {
                var candidate = model.UvSet is { } set ? Bind(StudioModel.Read(path), set) : LiveryObjMesh.Read(path);
                if (candidate.Sha256 == model.Sha256) return candidate;
                failure = new InvalidDataException("L'empreinte du modèle ou de ses ressources a changé.");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                or FormatException or ArgumentException or System.Text.Json.JsonException) { failure = error; }
        }
        throw failure ?? new FileNotFoundException("Modèle lié introuvable. Utilisez Retrouver le modèle pour le réassocier.");

        LiveryObjMesh Bind(StudioModel source, int set) => project.Game == LibreCorsaProfile.GameId && project.Vehicle == "lc-lmdh"
            ? source.LibreCorsaMesh() : source.Mesh(set, model.Material, model.UvConfirmed);
    }

    private void ShowWorkshopToolbar(LiveryProject project, Control? controls = null)
    {
        RestoreTemplateOrientation(_viewModel?.Document as Document);
        var toolbar = _workshopToolbar!;
#if ODL_STUDIO_3D
        _refreshWorkshopViewButtons = null;
#endif
        toolbar.Children.Clear();
        _workshopToolbarFrame!.IsVisible = true;
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        var context = WorkshopHeading(project.Game == "studio3d" ? project.Template : vehicle.Label, 14);
        context.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        context.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        TextBlock VehicleDetails(string text)
        {
            var details=WorkshopSecondary(text);
            details.VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center;
            details.Margin=new Avalonia.Thickness(8,0,12,0);
            return details;
        }
        var model = Studio3dEnabled && _liveryMesh?.Sha256 == project.Model?.Sha256 && _liveryMesh != null;
#if ODL_STUDIO_3D
        if (_studio3dView != null) _studio3dView.IsVisible = model;
#endif
        if (!Studio3dEnabled)
        {
            _workshopModeButtons = [];
            var profile = LiveryGames.Get(project, studioEnabled: false);
            var subtitle = project.Game == "studio3d" ? profile.Name : $"{vehicle.DisplayCategory} · {profile.Name}";
            toolbar.Children.Add(LiveryRow(context, VehicleDetails("│  "+subtitle),
                WorkshopButton("Cadrer l'UV", () => FitWorkshopPage((Document)_viewModel!.Document)),
                WorkshopButton("Gabarits UV", () => DockShell.ShowPanel("workshop-resources"))));
            UpdateWorkshopResourcesPanel(project, hasModel: false);
            if (_viewModel?.Document is Document uvDocument) RefreshWorkshopFooter(uvDocument);
            SetWorkshopLayout(0);
            return;
        }
#if ODL_STUDIO_3D
        var uv = WorkshopButton("Atelier UV", () => SetWorkshopLayout(0));
        var only3d = WorkshopButton("Showroom 3D", () => SetWorkshopLayout(1));
        var shared = WorkshopButton("Atelier mixte 2D/3D", () => SetWorkshopLayout(2));
        only3d.IsEnabled = shared.IsEnabled = model;
        _workshopModeButtons = [uv, only3d, shared];
        var resources = new StackPanel { Spacing = 4, IsVisible = _workshopResourceControlsExpanded };
        var toggle = new ToggleButton { Content = "Ressources et aperçu 3D", IsChecked = _workshopResourceControlsExpanded };
        toggle.IsCheckedChanged += (_, _) =>
            resources.IsVisible = _workshopResourceControlsExpanded = toggle.IsChecked == true;
        toolbar.Children.Add(LiveryRow(context, VehicleDetails("│  "+vehicle.DisplayCategory + " · " + LiveryGames.Get(project.Game).Name),
            toggle));
        if (project.Model?.FusedReconstruction == true)
            toolbar.Children.Add(WorkshopSecondary(project.Model.ReconstructionVersion >= 6
                ? $"AutoMesh-{project.Model.ReconstructionVersion:000} · provenance des surfaces et des UV"
                : $"AutoMesh-{Math.Max(4, project.Model.ReconstructionVersion):000} · UV observés et géométrie complétée"));
        else if (project.Model?.DenseReconstruction == true)
            toolbar.Children.Add(WorkshopSecondary("AutoMesh-003 · surfaces et UV observés"));
        else if (project.Model?.AutoMesh is { } autoMesh) toolbar.Children.Add(WorkshopSecondary(AutoMeshDescription(autoMesh.Fidelity)));
        if (model) toolbar.Children.Add(CreateWorkshopViewControls(uv, shared, only3d));
        if (model && project.Game == "studio3d" && _liveryMesh?.Source is { } studioSource && _viewModel?.Document is Document studioDocument)
            toolbar.Children.Add(StudioAtlasControls(studioDocument, project, studioSource));
        toolbar.Children.Add(resources);
        resources.Children.Add(LiveryRow(
            WorkshopButton("Cadrer l'UV", () => { if (_workshopLayout == 1) SetWorkshopLayout(2); FitWorkshopPage((Document)_viewModel!.Document); }),
            WorkshopButton("Gabarits UV", () => DockShell.ShowPanel("workshop-resources"))));
        if (!model && project.Model == null && AutoMesh.Supports(project) && _viewModel?.Document is Document autoDocument)
            resources.Children.Add(WorkshopButton("Générer la Porsche 3D", async () => await RunAutoMeshAsync(autoDocument, project, AutoMesh.Porsche)));
        if (project.Game != "studio3d" && !string.IsNullOrWhiteSpace(project.GuideHash))
            resources.Children.Add(LiveryButton("Exporter une enveloppe multivue…", async () => await ExportAutoMeshEnvelopeAsync(project)));
        if (!string.IsNullOrWhiteSpace(project.GuideHash) && _viewModel?.Document is Document { StudioAtlases: null } denseDocument)
            resources.Children.Add(LiveryButton("Reconstruire le véhicule en 3D", async () => await ReconstructVehicle3DAsync(denseDocument, project)));
        if (project.Model?.FusedReconstruction == true && _liveryMesh is { } correctionMesh
            && _viewModel?.Document is Document { StudioAtlases: null } correctionDocument)
            resources.Children.Add(LiveryButton("Corriger la géométrie…", async () =>
                await CorrectAutoMeshGeometry(correctionDocument, project, correctionMesh)));
        if (AutoMesh.Supports(project) && _viewModel?.Document is Document calibrationDocument
            && (project.Model == null || project.Model.AutoMesh != null))
            resources.Children.Add(LiveryRow(
                LiveryButton("Exporter la mire de calibration UV…", async () => await ExportAutoMeshCalibrationAsync(project)),
                LiveryButton("Affiner avec des vues calibrées…", async () => await RefineAutoMeshAsync(calibrationDocument, project)),
                LiveryButton("Reconstruire depuis des silhouettes…", async () => await ReconstructAutoMeshAsync(calibrationDocument, project))));
        if (project.Model?.AutoMeshComparison is { } comparison)
            resources.Children.Add(LiveryButton("Comparer les silhouettes…", async () => await ShowAutoMeshComparisonAsync(comparison)));
        if (project.Game != "studio3d" && project.Model is { } binding
            && (binding.AutoMesh != null || binding.DenseReconstruction) && _liveryMesh?.Source is { } fitted
            && _viewModel?.Document is Document fittedDocument)
            resources.Children.Add(LiveryButton("Ajuster les raccords UV…", async () =>
            {
                try
                {
                    var portable = fittedDocument.PortableModel;
                    var origin = await Task.Run(() =>
                    {
                        var path = fitted.SourcePath;
                        if (portable != null)
                            StudioModel.ReadBundle(portable, bytes => path = VehicleUvAdaptation.StoreGlb(bytes));
                        if (path == null) throw new InvalidDataException("Le GLB AutoMesh associé est indisponible.");
                        var description = binding.ReconstructionVersion >= 6 ? $"AutoMesh-{binding.ReconstructionVersion:000} · provenance des surfaces et des UV"
                            : binding.FusedReconstruction ? $"AutoMesh-{Math.Max(4, binding.ReconstructionVersion):000} · UV observés et géométrie complétée"
                            : binding.DenseReconstruction ? "AutoMesh-003 · surfaces et UV observés"
                            : AutoMeshDescription(binding.AutoMesh!.Fidelity);
                        var asset = WorkshopAsset.Read(path, description);
                        if (asset.Sha256 != fitted.FileSha256)
                            throw new InvalidDataException("Le GLB AutoMesh a changé depuis l’association au projet.");
                        return asset;
                    });
                    if (fittedDocument.Livery != project) return;
                    await AdaptVehicleModel(fittedDocument, project, fitted, binding.UvSet ?? 0, binding.Material ?? 0, origin);
                }
                catch (Exception error) { await OdlMessage("Ajustement UV", error.GetBaseException().Message); }
            }));
        if (!model)
        {
            var recovery = LiveryRow(WorkshopSecondary((vehicle.IsPorscheRsr
                ? "Porsche 911 RSR-19 · maillage autorisé et UV compatibles avec le gabarit GTE requis"
                : "Aucun modèle 3D compatible associé.")
                + (_workshopRecovery == null ? "" : " " + _workshopRecovery)));
            if (_viewModel?.Document is Document { StudioAtlases: null } vehicleDocument)
            {
                recovery.Children.Add(LiveryButton("Associer un modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs())));
                if (project.Game != "studio3d")
                    recovery.Children.Add(LiveryButton("Télécharger un GLB autorisé…",
                        async () => await DownloadAndAssociateVehicle(vehicleDocument, project)));
            }
            resources.Children.Add(recovery);
        }
        else if (_viewModel?.Document is not Document { StudioAtlases: not null })
            resources.Children.Add(LiveryRow(LiveryButton("Remplacer le modèle 3D…", () => OnLiveryPreview(null, new RoutedEventArgs()))));
        if (project.Model is { Material: >= 0 } && _liveryMesh is { HasActiveUvs: true } pbrMesh
            && _viewModel?.Document is Document pbrDocument)
            resources.Children.Add(LiveryButton("Canaux de matériau PBR…", async () => await ShowStudioMaterialChannels(pbrDocument, pbrMesh)));
        if (project.Model is { UvSet: not null } && _viewModel?.Document is Document modelDocument)
        {
            var portable = modelDocument.PortableModel != null;
            var link = LiveryRow(WorkshopSecondary(portable ? "Modèle incorporé" : "Modèle lié"),
                LiveryButton(portable ? "Lier un fichier externe…" : "Retrouver le modèle…",
                    async () => await RelinkStudioProject(modelDocument, project)));
            if (model && !portable && _liveryMesh?.Source?.SourcePath != null)
                link.Children.Add(LiveryButton("Rendre le projet autonome…", async () => await MakeStudioProjectPortable(modelDocument, project)));
            resources.Children.Add(link);
        }
        if (vehicle.IsPorscheRsr && project.TemplateLayers is { Length: > 0 })
            resources.Children.Add(WorkshopSecondary("Template UV chargé — Porsche 911 RSR-19"));
        if (controls != null) resources.Children.Add(controls);
        if (_viewModel?.Document is Document current)
        {
            UpdateWorkshopResourcesPanel(project, model);
            RefreshWorkshopFooter(current);
        }
        SetWorkshopLayout(_workshopLayout);
#endif
    }

    private void SetWorkshopLayout(int mode)
    {
        if (_workshopViews == null) return;
        if (!Studio3dEnabled || _artworkView == ArtworkView.FinalExport) mode = 0;
        if (_workshopPreviewHost!.Content == null) mode = 0;
        var changed = _workshopLayout != mode;
#if ODL_STUDIO_3D
        if (changed) _workshopMaximizedPane = null;
#endif
        _workshopLayout = mode;
        UpdateWorkshopLayout();
#if ODL_STUDIO_3D
        if (changed) FrameVisibleWorkshopUv();
#endif
    }

    private void UpdateWorkshopLayout()
    {
#if ODL_INTEGRATION_007A
        if (_studio007 != null) { ArrangeStudio007(); return; }
#endif
        var mode = _workshopLayout;
#if ODL_STUDIO_3D
        var presented = mode == 2 && _workshopMaximizedPane is { } view ? view : mode;
#else
        const int presented = 0;
#endif
#if ODL_STUDIO_3D
        _studio3dView?.Classes.Set("accent", presented == 1);
#endif
        if (_artworkViewButtons.Length > 0)
            _artworkViewButtons[0].Classes.Set("accent", presented != 1 && _artworkView == ArtworkView.Creation);
        _workshopPreviewHost!.IsVisible = presented != 0;
#if ODL_STUDIO_3D
        _activeWorkshop3d?.PresentSelectionOverlay(mode == 2);
#endif
        CanvasViewport.IsVisible = presented != 1 && _artworkView != ArtworkView.FinalExport;
#if ODL_STUDIO_3D
        ApplyWorkshopSplit(presented);
#endif
        for (var index = 0; index < _workshopModeButtons.Length; index++)
        {
            if (index == mode) _workshopModeButtons[index].Classes.Add("accent");
            else _workshopModeButtons[index].Classes.Remove("accent");
        }
#if ODL_STUDIO_3D
        _refreshWorkshopViewButtons?.Invoke();
        _refreshWorkshopTexture?.Invoke();
#endif
    }

#if ODL_STUDIO_3D
    private async void OnLiveryPreview(object? sender, RoutedEventArgs e)
    {
        if (!Studio3dEnabled) return;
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
        if (project.Model == null && (await TryUsePreparedVehicleModel(document, project, openMixed: true)
            || document.Livery != project || !Studio3dEnabled)) return;
        await ChooseStudioModel(document, project);
    }

    private async Task<LiveryObjMesh?> PickLiveryModel(Document document, LiveryProject project)
    {
        if (!Studio3dEnabled) return null;
        try
        {
            if (!await ConfirmAsync("Associer un modèle 3D",
                "Choisissez uniquement un OBJ que vous êtes autorisé à utiliser et dont vous avez vérifié la correspondance avec le guide UV de ce véhicule.",
                "Choisir l’OBJ", 285)) return null;
            if (await PickWorkshopFile("Carrosserie OBJ avec UV", ObjWorkshopFiles) is not { } path) return null;
            var (mesh, asset) = await RunLiveryIo(() =>
                (LiveryObjMesh.Read(path), WorkshopAsset.Read(path, "OBJ fourni et UV confirmés")));
            if (mesh.Sha256 != asset.Sha256) throw new IOException("L’OBJ a changé pendant sa lecture.");
            if (!Studio3dEnabled || document.Livery != project) return null;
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
#endif

    private void DetachWorkshopPreview()
    {
#if ODL_INTEGRATION_007A
        DetachStudio007();
#endif
#if ODL_STUDIO_3D
        var cleanup = _detachWorkshopPreview;
        _detachWorkshopPreview = null;
        cleanup?.Invoke();
        _renderedWorkshopProject = null;
        if (_workshopPreviewHost != null) _workshopPreviewHost.Content = null;
#endif
        SetWorkshopLayout(0);
    }

#if ODL_STUDIO_3D
    private void OpenWorkshopPreview(Document document, LiveryProject project, LiveryObjMesh mesh, int layout)
    {
        if (!Studio3dEnabled) return;
        DetachWorkshopPreview();
        if (project.Model is not { } model || !model.UvConfirmed && model.UvSet == null || model.Sha256 != mesh.Sha256)
        {
            ShowWorkshopToolbar(project);
            return;
        }
        var id = document.OdlId;
        var preview = new LiveryPreviewControl(mesh, project.Zones, showroom: true);
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(preview, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        _activeWorkshop3d = preview;
        Avalonia.Media.Imaging.Bitmap? thumbnailBitmap = null;
        var frame = new Grid { RowDefinitions = new("Auto,*,Auto") };
        var message = LiveryLabel("");
        message.MaxLines = 2;
        message.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(preview, "Clic : sélection · Glisser : rotation · Glisser droit : déplacement · Molette : zoom");
        Grid.SetRow(message, 2);
        Grid.SetRow(preview, 1);
        var gpu = preview.AttachGpu();
        Grid.SetRow(gpu, 1);
        frame.Children.Add(gpu);
        frame.Children.Add(preview);
        frame.Children.Add(message);
        _workshopPreviewHost!.Content = frame;
        _renderedWorkshopProject = project;
        var mode = new ComboBox { ItemsSource = new[] { "Livrée", "Repères UV", "Zones", "Îlots UV", "Maillage", "Neutre" }, SelectedIndex = 0 };
        var variant = LiveryVariantChoice(project);
        var front = mesh.Source?.IsGltf == true ? MathF.PI : 0;
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex < 0) return;
            _cancelSurfaceStroke?.Invoke();
            preview.SetMode((LiveryPreviewMode)mode.SelectedIndex);
            UpdateShellContext();
        };
        Button? views = null;
        var presets = new StackPanel { Spacing = 5, Children =
        {
            LiveryRow(View("Trois-quarts", front + .65f, mesh.Source == null ? -.21f : -.32f), View("Avant", front, 0),
                View("Arrière", front + MathF.PI, 0), View("Gauche", MathF.PI / 2, 0),
                View("Droite", -MathF.PI / 2, 0), View("Dessus", front, -MathF.PI / 2))
        } };
        views = ShowroomMenu("Vues", presets);
        variant.IsVisible = project.Variants.Length > 0;
        var actions = new WrapPanel { Margin = new Thickness(4), ItemSpacing = 5, LineSpacing = 3,
            Children = { mode, variant, views, LiveryButton("Cadrer la 3D", preview.FitModel) } };
        Button View(string text, float yaw, float pitch) => LiveryButton(text, () =>
        {
            preview.SetView(yaw, pitch);
            views?.Flyout?.Hide();
        });
        if (mesh.LibreCorsaFaces != null)
            message.Text = "Projection LibreCorsa · les zones partagées sont protégées en peinture 3D. Modifiez le gabarit en 2D pour ces zones.";
        if (mesh.Source != null && mesh.LibreCorsaFaces == null)
        {
            var export = new StackPanel { Spacing = 6, Children = { LiveryButton("Exporter le modèle 3D…", async () => await Export(false)) } };
            if (mesh.Source.CanSculpt && (!model.DenseReconstruction || model.FusedReconstruction))
                actions.Children.Add(LiveryButton("Sculpter la surface…", async () => await ShowStudioSculpt(document, project, mesh)));
            if (FindBlender() != null)
                export.Children.Add(LiveryButton("Ouvrir dans Blender…", async () => await Export(true)));
            if (mesh.HasActiveUvs)
                export.Children.Add(LiveryButton("Générer les sélections UV", async () =>
                {
                    try
                    {
                        if (document.OdlId != id || document.Livery is not { } current || current.Model != model) return;
                        var key = UvProfileKey.For(current, RasterSize(current));
                        var profile = CurrentUvProfile(document, current);
                        if (profile == null && _uvProfileError != null) throw new InvalidDataException(_uvProfileError);
                        var incoming = profile ?? new WorkshopUvProfile(1, key, []);
                        var generated = await Task.Run(() => StudioModelAtlas.GenerateSelections(mesh, incoming));
                        if (document.OdlId != id || document.Livery?.Model != model) return;
                        if (generated != incoming) PersistUvProfile(generated);
                        message.Text = "Sélections disponibles dans Profil UV. La qualification des surfaces peinturables reste manuelle.";
                    }
                    catch (Exception error) { message.Text = error.Message; }
                }));
            actions.Children.Add(ShowroomMenu("Fichiers", export));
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
            actions.Children.Add(ShowroomMenu("Miniature AMS2", cameraActions));
        }
        var closeShowroom = CreateShowroomControls(preview, frame, actions, message, (width, height, jpeg, transparent) =>
            CaptureWorkshopPhoto(document, mesh, preview, SelectedLiveryVariant(document.Livery ?? project, variant),
                width, height, jpeg, transparent));
        actions.Children.Add(LiveryButton("Studio Photo & Vidéo", () =>
        {
            try { OpenStudioPresentation(document, mesh, preview, SelectedLiveryVariant(document.Livery ?? project, variant)); }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        }));
        var disconnectSelection = ConnectWorkshopSelection(document, project, mesh, preview, actions, message);
        var disconnectSurfacePaint = ConnectSurfacePaint(document, project, mesh, preview, actions, message);
        var disconnectSurfaceDecoration = ConnectSurfaceDecoration(document, project, mesh, preview, actions, message);
        frame.Children.Add(actions);
        ShowWorkshopToolbar(project);
        SetWorkshopLayout(layout);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        var invalidateAll = true;
        var textureReady = false;
        var textureSize = (Width: 0, Height: 0);
        (ShowroomQuality Quality, Size Area, double Density)? inactiveQuality = null;
        StudioAtlases? inactiveState = null;
        var inactiveDrafts = new Dictionary<Guid, (StudioAtlas Atlas, Document Document, RasterDraft Raster, ShapeBounds Dirty)>();
        ShapeBounds? dirty = null;
        void Refresh()
        {
            timer.Stop();
            if (!_workshopPreviewHost!.IsVisible && frame.Parent == _workshopPreviewHost) return;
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
                if (preview.RenderArea.Width < 2 || preview.RenderArea.Height < 2) return;
                var requested = (preview.Quality, preview.RenderArea, preview.ScreenDensity);
                if ((inactiveQuality != requested || inactiveState != document.StudioAtlases) && document.StudioAtlases != null && mesh.Source is { } source)
                {
                    preview.SetOtherAtlases(CaptureOtherStudioAtlases(document, source, preview, notice => message.Text = notice));
                    inactiveQuality = requested;
                    inactiveState = document.StudioAtlases;
                    foreach (var (key, pending) in inactiveDrafts.ToArray())
                        inactiveDrafts[key] = pending with { Dirty = pending.Document.PageBounds };
                }
                foreach (var (atlas, targetDoc, raster, changed) in inactiveDrafts.Values)
                {
                    if (atlas.Model.Material is not { } material || preview.OtherAtlas(material) is not { } texture) continue;
                    var targetProject = targetDoc.Livery!;
                    var patch = PaintPreviewArea(targetDoc.PageBounds, changed, texture.Width, texture.Height);
                    var targetOverlay = LiveryTextures.TechnicalImage(targetDoc, targetProject.ProtectedLayer, targetProject.ProtectedHash);
                    var alpha = mesh.Source?.Material(material).Alpha is "MASK" or "BLEND";
                    var patchPixels = CaptureLiveryPaint(targetDoc, targetProject, targetOverlay, texture.Width, texture.Height,
                        preserveAlpha: alpha, applyUvPadding: false, previewArea: patch, rasterDraft: raster);
                    preview.UpdateOtherAtlasRegion(texture, patch, patchPixels);
                }
                inactiveDrafts.Clear();
                var dimensions = preview.Quality.Texture(current.Width, current.Height, preview.RenderArea,
                    preview.ScreenDensity, RasterMemoryBudget.CurrentBudget(), out var reduced);
                var (w, h) = (dimensions.Width, dimensions.Height);
                if (reduced) message.Text = $"Mémoire disponible limitée · texture d’aperçu {w} × {h}. L’export conserve la résolution native.";
                if (textureSize != (w, h)) invalidateAll = true;
                if (!invalidateAll && dirty == null && textureReady) return;
                var area = new PixelRect(0, 0, w, h);
                if (!invalidateAll && textureReady && dirty is { } changes)
                {
                    area = PaintPreviewArea(document.PageBounds, changes, w, h);
                }
                var overlay = LiveryTextures.TechnicalImage(document, current.ProtectedLayer, current.ProtectedHash);
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var draft = _rasterGesture is { } gesture && gesture.Document == document && gesture.Project == current
                    ? gesture.RasterDraft : null;
                var pixels = CaptureLiveryPaint(document, current, overlay, w, h, SelectedLiveryVariant(current, variant),
                    preserveAlpha: StudioModelPreservesAlpha(mesh, current), applyUvPadding: false, previewArea: area, rasterDraft: draft);
                if (area.Width == w && area.Height == h) preview.SetTexture(pixels, w, h);
                else preview.UpdateTextureRegion(area, pixels);
                preview.LastTextureUpdate = (area, System.Diagnostics.Stopwatch.GetElapsedTime(started), started);
                invalidateAll = false;
                dirty = null;
                textureReady = true;
                textureSize = (w, h);
            }
            catch (Exception error) { textureReady = false; preview.ClearTexture(); message.Text = error.Message; }
        }
        void QueueUpdate(object? sender, EventArgs e)
        {
            if (document.PresentationOnlyChange) return;
            if (document.RasterChangeBounds is not { } region) invalidateAll = true;
            else dirty = dirty is { } old ? new(Math.Min(old.MinX, region.MinX), Math.Min(old.MinY, region.MinY),
                Math.Max(old.MaxX, region.MaxX), Math.Max(old.MaxY, region.MaxY)) : region;
            if (!timer.IsEnabled) timer.Start();
        }
        timer.Tick += (_, _) => Refresh();
        variant.SelectionChanged += (_, _) => { invalidateAll = true; Refresh(); };
        _refreshWorkshopTexture = Refresh;
        _refreshRasterWorkshop = region =>
        {
            dirty = MergeRasterBounds(dirty, region);
            if (!timer.IsEnabled) timer.Start();
        };
        _refreshSurfaceAtlas = (atlas, targetDoc, raster, changed) =>
        {
            if (inactiveDrafts.TryGetValue(atlas.Id, out var pending)) changed = MergeRasterBounds(pending.Dirty, changed);
            inactiveDrafts[atlas.Id] = (atlas, targetDoc, raster, changed);
            if (!timer.IsEnabled) timer.Start();
        };
        _cancelSurfaceAtlasPreviews = () =>
        {
            inactiveDrafts.Clear();
            inactiveQuality = null;
            if (!timer.IsEnabled) timer.Start();
        };
        void TextureQualityChanged() { if (!timer.IsEnabled) timer.Start(); }
        preview.TextureQualityChanged += TextureQualityChanged;
        document.StateChanged += QueueUpdate;
        preview.RenderError += error => message.Text = error;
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
            disconnectSurfacePaint();
            disconnectSurfaceDecoration();
            document.StateChanged -= QueueUpdate;
            _selectionService.SelectionChanged -= SelectionChanged;
            timer.Stop();
            preview.TextureQualityChanged -= TextureQualityChanged;
            _activeWorkshop3d = null;
            _refreshWorkshopTexture = null;
            _refreshRasterWorkshop = null;
            _refreshSurfaceAtlas = null;
            _cancelSurfaceAtlasPreviews = null;
            closeShowroom();
            disconnectSelection();
            thumbnailBitmap?.Dispose();
            preview.Dispose();
        };
        Refresh();
        HighlightSelection();
        if (project.Game == "studio3d" && mesh.Faces.Any(face => face.Panel != null)) RedrawShapes();
    }

    private static PixelRect PaintPreviewArea(ShapeBounds page, ShapeBounds changes, int width, int height)
    {
        var left = Math.Clamp((int)Math.Floor((changes.MinX - page.MinX) / page.Width * width) - 2, 0, width - 1);
        var top = Math.Clamp((int)Math.Floor((changes.MinY - page.MinY) / page.Height * height) - 2, 0, height - 1);
        var right = Math.Clamp((int)Math.Ceiling((changes.MaxX - page.MinX) / page.Width * width) + 2, left + 1, width);
        var bottom = Math.Clamp((int)Math.Ceiling((changes.MaxY - page.MinY) / page.Height * height) + 2, top + 1, height);
        return new(left, top, right - left, bottom - top);
    }
#endif

    private static void UpdateLiveryMetadata(Document document, LiveryProject updated, string name) =>
        UpdateLiveryBinding(document, updated, name, null, null);

    private static void UpdateLiveryBinding(Document document, LiveryProject updated, string name,
        OdlAttachment? embedded, BlenderLink? blenderLink, bool keepUvProfile = false, StudioAtlases? replacementAtlases = null)
    {
        var previous = document.Livery;
        if (previous == updated && embedded == null) return;
        updated.Validate();
        var bundle = document.PortableModel;
        var profile = document.EmbeddedUvProfile;
        var link = document.BlenderLink;
        var atlases = document.StudioAtlases;
        var sameBinding = previous?.Model?.Sha256 == updated.Model?.Sha256 && previous?.GuideHash == updated.GuideHash;
        var preserveInitialUv = previous is { Model: null }
            && (updated.Model?.AutoMesh != null || updated.Model?.DenseReconstruction == true)
            && previous.GuideHash == updated.GuideHash;
        document.History.Push(new LiveryEdit(name, () =>
        {
            document.Livery = updated;
            if (!sameBinding)
            {
                document.PortableModel = null;
                if (!preserveInitialUv && !keepUvProfile) document.EmbeddedUvProfile = null;
                document.BlenderLink = null;
            }
            if (embedded != null) { document.PortableModel = embedded; document.BlenderLink = blenderLink; }
            if (replacementAtlases != null) document.StudioAtlases = replacementAtlases;
        }, () =>
        {
            document.Livery = previous;
            if (!sameBinding) document.EmbeddedUvProfile = profile;
            if (!sameBinding || embedded != null) { document.PortableModel = bundle; document.BlenderLink = link; }
            if (replacementAtlases != null) document.StudioAtlases = atlases;
        }));
    }
}
