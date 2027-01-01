// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly Regex LiveryToken = CrewIdentity.Token;

    private enum LiveryDeliveryIntent { Preflight, Export, Install }

    private void OnLiveryExport(object? sender, RoutedEventArgs e) => OpenLiveryDelivery(LiveryDeliveryIntent.Preflight);

    private void OpenLiveryDelivery(LiveryDeliveryIntent intent) => StartDelivery(intent, false);

    private async Task OpenLiveryDeliveryCore(LiveryDeliveryIntent intent, bool manualAms2 = false,
        Ams2InstallProgress? progress = null, RallyInstallDraft? rallyDraft = null, bool manualRally = false,
        EvoInstallDraft? evoDraft = null, bool manualEvo = false, LmuInstallDraft? lmuDraft = null, bool manualLmu = false,
        bool manualOther = false)
    {
        if (DeliveryDocument is not Document { Livery: { } project } document)
        {
            await ShowMessage("Préflight", "Ouvrez ou créez une livrée avec un gabarit UV.");
            return;
        }
        EndInlineTextEditing();
        EndImagePreview(true);
        var profile = LiveryGames.Get(project, Studio3dEnabled);
        if (intent != LiveryDeliveryIntent.Install)
        {
            try { project = await VerifyInstallationTemplate(document, project, profile); }
            catch (Exception error) { CreationHint(error.Message); }
            if (!ReferenceEquals(document.Livery, project) || !ReferenceEquals(DeliveryDocument, document)) return;
            profile = LiveryGames.Get(project, Studio3dEnabled);
        }
        if (intent == LiveryDeliveryIntent.Install)
        {
            while (true)
            {
                try { project = await VerifyInstallationTemplate(document, project, profile); }
                catch (Exception error) { CreationHint(error.Message); }
                if (!ReferenceEquals(document.Livery, project) || !ReferenceEquals(DeliveryDocument, document)) return;
                profile = LiveryGames.Get(project, Studio3dEnabled);
                var route = GuidedInstallationPolicy.Route(profile);
                if (route == GuidedInstallRoute.None || manualAms2 || manualRally || manualEvo || manualLmu || manualOther) break;
                List<string> issues;
                try
                {
                    var target = route == GuidedInstallRoute.Ams2 ? LiveryGuideJournal.Ams2Target(document.OdlId, project) : project;
                    issues = GuidedResourceIssues(document, target, LiveryGames.Get(target, Studio3dEnabled));
                }
                catch (Exception ex) { issues = [ex.Message]; }
                if (issues.Count == 0) break;
                var decision = await OfferGuidedRepair(document, project, profile, issues);
                if (decision == GuidedRepair.Cancel || !ReferenceEquals(DeliveryDocument, document) ||
                    document.Livery is not { } current) return;
                project = current;
                profile = LiveryGames.Get(project, Studio3dEnabled);
                if (decision == GuidedRepair.Retry) continue;
                manualAms2 = route == GuidedInstallRoute.Ams2;
                manualRally = route == GuidedInstallRoute.Rally;
                manualEvo = route == GuidedInstallRoute.Evo;
                manualLmu = route == GuidedInstallRoute.Lmu;
                manualOther = route is GuidedInstallRoute.Ac or GuidedInstallRoute.Pmr;
                break;
            }
        }
        if (await OpenHistoricalDelivery(document,project,profile,intent,manualOther,manualEvo,manualRally,manualAms2,manualLmu,
            evoDraft,rallyDraft,lmuDraft)) return;
        var deliveryProject = manualAms2 ? LiveryGuideJournal.Ams2Target(document.OdlId, project) : project;
        if (deliveryProject != project) profile = LiveryGames.Get(deliveryProject, Studio3dEnabled);
        var (width, height) = profile.OutputSize(deliveryProject);
        var heading = intent switch
        {
            LiveryDeliveryIntent.Export => "Exporter la livrée",
            LiveryDeliveryIntent.Install => "Installer la livrée",
            _ => "Préflight de la livrée"
        };
        var dialog = LiveryDialog(heading, out var body);
        var vehicle = WorkshopCatalog.Resolve(deliveryProject.Game, deliveryProject.VehicleClass, deliveryProject.Vehicle);
        if (manualAms2 || manualRally || manualEvo || manualLmu)
            body.Children.Add(LiveryButton("Installation guidée", () => dialog.Close("guided")));
        body.Children.Add(LiveryLabel($"{profile.Name} · {vehicle.Label} ({vehicle.DisplayCategory}) · Atelier {project.Width} × {project.Height} px · Sortie {width} × {height} px"));
        body.Children.Add(LiveryLabel($"{document.LiveryName} · Document UV · {project.Template}"));
        body.Children.Add(LiveryLabel(profile.Status));
        if (profile.Id == "lmu")
        {
            if (vehicle.InstalledId != null) body.Children.Add(LiveryLabel($"Identifiant LMU · {vehicle.InstalledId}"));
            var directory = WorkshopCatalog.InstalledRoot(profile) is { } root
                ? Path.Combine(root, LeMansUltimateProfile.ShowroomDirectory) : LeMansUltimateProfile.ShowroomDirectory;
            body.Children.Add(LiveryLabel($"Dossier partagé du Showroom · {directory}"));
        }
        var canInstall = profile.CanInstall;
        var evoRoot = profile is AssettoCorsaEvoProfile ? EvoGarageRoot() : null;
        var evoNative = false;
        string? inlineAms2Root = null;
        var ams2DraftNumber = progress?.Number;
        string? installRoot = null;
        var installDestination = LiveryLabel("");
        var localFolderTarget = intent == LiveryDeliveryIntent.Install
            && profile is (LeMansUltimateProfile or AssettoCorsaRallyProfile or IRacingProfile);
        var libreCorsaTarget = intent == LiveryDeliveryIntent.Install && profile is LibreCorsaProfile;
        Action<LiveryProject>? resetAms2Picker = null;
        Action? refreshPreflight = null;
        Action? refreshInstall = null;
        var evoTarget = LiveryLabel("");
        var evoMaps = new StackPanel { Spacing = 6 };
        if (intent == LiveryDeliveryIntent.Install && profile is (Automobilista2Profile { Car: not null }
            or AssettoCorsaEvoProfile or AssettoCorsaRallyProfile or IRacingProfile))
        {
            body.Children.Add(LiveryButton("Options du jeu…", async () =>
            {
                var previousRoot = _ams2Root;
                await ShowLiveryGameOptionsAsync(dialog, inlineAms2Root);
                if (!ReferenceEquals(DeliveryDocument, document) || document.Livery is not { } current
                    || ReferenceEquals(current, project) && (resetAms2Picker == null || previousRoot == _ams2Root)) return;
                project = deliveryProject = current;
                evoDraft = null;
                if (resetAms2Picker != null) resetAms2Picker(current);
                else
                {
                    if (profile is AssettoCorsaEvoProfile) UpdateEvoTarget();
                    if (localFolderTarget) UpdateInstallFolder();
                    refreshPreflight?.Invoke();
                }
            }));
        }
        if (profile is AssettoCorsaEvoProfile)
        {
            body.Children.Add(evoTarget);
            UpdateEvoTarget();
        }
        if (localFolderTarget)
        {
            installRoot = lmuDraft?.Root ?? rallyDraft?.Root ?? DetectLocalRoot();
            body.Children.Add(installDestination);
            body.Children.Add(LiveryButton("Choisir le dossier du jeu…", async () =>
            {
                if (await PickLiveryDirectory(dialog, "Dossier de " + profile.Name, installRoot) is not { } root) return;
                installRoot = root;
                UpdateInstallFolder();
                refreshPreflight?.Invoke();
            }));
            UpdateInstallFolder();
        }
        if (libreCorsaTarget)
        {
            body.Children.Add(installDestination);
            UpdateLibreCorsaFolder();
        }
        if (profile is Automobilista2Profile { Car: { } ams2Car } ams2)
        {
            canInstall = false;
            if (intent == LiveryDeliveryIntent.Install)
            {
                var selection = progress?.Slot is { } savedSlot
                    ? deliveryProject with { Ams2Slot = savedSlot, Ams2ObservedSlot = progress.Observation } : deliveryProject;
                resetAms2Picker = AddAms2SlotPicker(dialog, body, ams2, ams2Car, selection, (selected, root) =>
                {
                    deliveryProject = selected;
                    inlineAms2Root = root;
                    canInstall = root != null && selected.Ams2Slot.HasValue;
                    refreshPreflight?.Invoke();
                }, progress?.Root, ams2DraftNumber, number => ams2DraftNumber = number);
            }
            else
            {
                var root = _ams2Root ?? ams2.DetectRoot();
                if (root == null || !Ams2SlotCatalog.IsSelected(project, ams2Car))
                    body.Children.Add(LiveryLabel("Choisissez un slot vérifié dans Installer la livrée."));
                else
                {
                    try { canInstall = Ams2SlotCatalog.Read(root, ams2Car, project.Ams2ObservedSlot).Any(slot => slot.Id == project.Ams2Slot); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    { body.Children.Add(LiveryLabel(error.Message)); }
                }
            }
        }
        var variant = LiveryVariantChoice(project);
        if ((progress?.Variant ?? rallyDraft?.Variant ?? evoDraft?.Variant ?? lmuDraft?.Variant) is { } savedVariant && Array.FindIndex(project.Variants, item => item.Name == savedVariant) is >= 0 and var savedIndex)
            variant.SelectedIndex = savedIndex + 1;
        if (variant.IsVisible) body.Children.Add(variant);
        var status = LiveryLabel("Vérification en cours…");
        body.Children.Add(status);
        var repairResources = LiveryButton("Vérifier le gabarit et les ressources…", () => dialog.Close("resources"));
        repairResources.IsVisible = false;
        body.Children.Add(repairResources);
        var repairBc3Mask = LiveryButton("Vérifier les zones de peinture BC3…", () => dialog.Close("bc3-mask"));
        repairBc3Mask.IsVisible = profile is Automobilista2Profile;
        body.Children.Add(repairBc3Mask);
        var installSummary = LiveryLabel("");
        installSummary.IsVisible = intent == LiveryDeliveryIntent.Install;
        body.Children.Add(installSummary);
        string? summaryError = null;
        var advanced = intent == LiveryDeliveryIntent.Install ? new StackPanel { Spacing = 6 } : body;
        IReadOnlyDictionary<string, byte[]>? materials = rallyDraft?.Materials ?? evoDraft?.Materials;
        byte[]? paint = null;
        if (profile is AssettoCorsaEvoProfile)
        {
            var channels = LiveryLabel(materials == null ? "Couleur RVB 8 bits. Joignez les cartes du modèle pour modifier le masque de détail, les matériaux ou le bandeau."
                : string.Join(", ", materials.Keys));
            evoMaps.Children.Add(LiveryRow(LiveryButton("Joindre les cartes PNG AC EVO…", async () =>
            {
                if (await PickLiveryDirectory(dialog, "Cartes PNG facultatives du gabarit AC EVO", null) is not { } directory) return;
                try
                {
                    materials = await RunLiveryIo(() => AceEvoTextures.ReadOptional(directory, project));
                    channels.Text = string.Join(", ", materials.Keys);
                }
                catch (Exception error) { await ShowMessage("Cartes AC EVO", error.Message); }
            }), LiveryButton("Retirer les cartes jointes", () =>
            {
                materials = null;
                channels.Text = "Couleur seule. Les propriétés non remplacées proviennent du jeu.";
            })));
            evoMaps.Children.Add(channels);
            advanced.Children.Add(evoMaps);
        }
        var installPreview = LiveryButton("Installer la miniature seule…", () => dialog.Close("preview"));
        installPreview.IsVisible = profile is Automobilista2Profile { CanExport: true };
        installPreview.IsEnabled = false;
        if (profile is AssettoCorsaRallyProfile)
        {
            var defaultMaps = AssettoCorsaRallyProfile.SupportsBanner(project.Vehicle)
                ? "Sans bandeau joint, vitrage transparent à l’export et vitrage existant conservé à la mise à jour."
                : "Dossier facultatif pour les cartes de vernis, rugosité, métal et bandeau.";
            var maps = LiveryLabel(materials == null ? defaultMaps : string.Join(", ", materials.Keys));
            advanced.Children.Add(LiveryRow(LiveryButton("Joindre des cartes Rally…", async () =>
            {
                var folder = await PickLiveryDirectory(dialog, "Dossier contenant les cartes Rally (PNG ou DDS)", null);
                if (folder == null) return;
                try
                {
                    materials = await RunLiveryIo(() => RallyMaterialFiles.ReadForVehicle(folder, project.Vehicle));
                    maps.Text = string.Join(", ", materials.Keys);
                }
                catch (Exception ex) { await ShowMessage("Cartes Rally", ex.Message); }
            }), LiveryButton("Retirer les cartes jointes", () =>
            {
                materials = null;
                maps.Text = defaultMaps;
            })));
            advanced.Children.Add(maps);
        }
        else if (profile is Automobilista2Profile { CanExport: true })
        {
            const string hint = "Miniature facultative pour l’export unitaire ou l’installation. Utilisez une vue recadrée de la voiture.";
            var source = LiveryLabel(hint);
            if (Studio3dEnabled && _workshopThumbnail is { } capture && capture.Document == document.OdlId)
            {
                var useCamera = LiveryButton("Utiliser la capture 3D", () =>
                {
                    if ((SelectedLiveryVariant(project, variant)?.Name ?? "") != capture.Variant)
                    {
                        source.Text = "Choisissez la variante utilisée pour la capture de l’atelier.";
                        return;
                    }
                    materials = new Dictionary<string, byte[]> { [Ams2Preview.ExportName] = capture.Dds };
                    source.Text = "Caméra de l’atelier · DDS 2048 × 600";
                    refreshInstall?.Invoke();
                });
                variant.SelectionChanged += (_, _) =>
                {
                    if (materials?.GetValueOrDefault(Ams2Preview.ExportName) != capture.Dds) return;
                    materials = null;
                    source.Text = hint;
                    refreshInstall?.Invoke();
                };
                advanced.Children.Add(useCamera);
            }
            advanced.Children.Add(LiveryRow(LiveryButton("Importer la miniature AMS2…", async () =>
            {
                var picked = await dialog.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Vue de la voiture ou miniature DDS",
                    FileTypeFilter = [new FilePickerFileType("Image PNG ou JPEG") { Patterns = ["*.png", "*.jpg", "*.jpeg"] },
                        new FilePickerFileType("Miniature DDS 2048 × 600") { Patterns = ["*.dds"] }]
                });
                if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
                try
                {
                    var data = await RunLiveryIo(() => Ams2Preview.Read(path));
                    materials = new Dictionary<string, byte[]> { [Ams2Preview.ExportName] = data };
                    source.Text = $"{Path.GetFileName(path)} · DDS 2048 × 600, sans déformation.";
                    refreshInstall?.Invoke();
                }
                catch (Exception error) { await ShowMessage("Miniature AMS2", error.Message); }
            }), LiveryButton("Retirer la miniature", () =>
            {
                materials = null;
                source.Text = hint;
                refreshInstall?.Invoke();
            })));
            advanced.Children.Add(source);
        }
        else if (profile is IRacingProfile)
        {
            var maps = LiveryLabel("Carte facultative. Le TGA sert à iRacing, qui produit le MIP à joindre sur Trading Paints.");
            advanced.Children.Add(LiveryRow(LiveryButton("Joindre la carte spéculaire…", async () =>
            {
                var folder = await PickLiveryDirectory("Dossier des cartes de matériaux iRacing");
                if (folder == null) return;
                try
                {
                    var loaded = await RunLiveryIo(() => IRacingSpecMap.Read(folder, project));
                    materials = loaded;
                    maps.Text = string.Join(", ", loaded.Keys) + " · Incluse à l’export et à l’installation.";
                }
                catch (Exception ex) { await ShowMessage("Carte spéculaire iRacing", ex.Message); }
            }), LiveryButton("Joindre un TGA spéculaire…", async () =>
            {
                if (await PickWorkshopFile("Carte spéculaire TGA iRacing", new("Carte TGA") { Patterns = ["*.tga"] }) is not { } path) return;
                try
                {
                    materials = await RunLiveryIo(() => IRacingSpecMap.ReadPacked(path, project));
                    maps.Text = string.Join(", ", materials.Keys) + " · Incluse à l’export et à l’installation.";
                }
                catch (Exception ex) { await ShowMessage("Carte spéculaire iRacing", ex.Message); }
            }), LiveryButton("Retirer la carte jointe", () =>
            {
                materials = null;
                maps.Text = "Aucune carte spéculaire jointe.";
            })));
            advanced.Children.Add(maps);
            advanced.Children.Add(LiveryButton("Instructions Trading Paints ↗", async () =>
                await Launcher.LaunchUriAsync(new Uri("https://help.tradingpaints.com/painting/how-do-i-create-a-spec-map-file-for-use-in-iracing/"))));
        }
        var export = LiveryButton("Exporter vers un dossier…", () => dialog.Close("export"));
        var zip = LiveryButton("Exporter un ZIP…", () => dialog.Close("zip"));
        var libreCorsaZip = profile is LibreCorsaProfile;
        zip.IsVisible = evoNative || libreCorsaZip;
        export.IsVisible = !libreCorsaZip;
        var isolated = LiveryButton("Tester en dossier isolé", () => dialog.Close("isolated"));
        var batch = LiveryButton("Exporter les variantes…", () => dialog.Close("batch"));
        batch.IsVisible = profile.CanExport && project.Variants.Length != 0;
        var imageOnly = LiveryButton("Exporter la texture seule…", () => dialog.Close("texture"));
        imageOnly.IsVisible = false;
        var opensGuide = intent != LiveryDeliveryIntent.Install && profile.CanInstall;
        var install = LiveryButton("Installer", () => dialog.Close(opensGuide ? "guided" : "install"));
        install.Name = "InstallLivery";
        export.IsEnabled = install.IsEnabled = false;
        install.IsVisible = profile.CanInstall;
        var restore = LiveryButton("Restaurer une version…", () => dialog.Close("restore"));
        var installStatus = LiveryLabel("");
        installStatus.IsVisible = false;
        var gameCloseCheck = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        gameCloseCheck.Tick += (_, _) => RefreshInstall();
        dialog.Closed += (_, _) => gameCloseCheck.Stop();
        if (intent == LiveryDeliveryIntent.Install)
        {
            advanced.Children.Add(LiveryRow(batch, isolated));
            body.Children.Add(new Expander { Header = "Options avancées", Content = advanced });
            var scroll = (ScrollViewer)dialog.Content!;
            var footer = new StackPanel { Margin = new Thickness(20, 6, 20, 12), Spacing = 6,
                Children = { installStatus, LiveryRow(install, restore, export, zip) } };
            var layout = new Grid { RowDefinitions = new("*,Auto") };
            Grid.SetRow(footer, 1);
            dialog.Content = null;
            layout.Children.Add(scroll);
            layout.Children.Add(footer);
            dialog.Content = layout;
        }
        else
        {
            body.Children.Add(installStatus);
            body.Children.Add(LiveryRow(export, zip, batch, isolated, install, restore));
        }
        body.Children.Add(imageOnly);
        if (installPreview.IsVisible) advanced.Children.Add(installPreview);

        ImagePixels? regions = null;
        Bc3Export? bc3 = null;
        refreshPreflight = Preflight;
        refreshInstall = RefreshInstall;

        void UpdateEvoTarget()
        {
            evoRoot = EvoGarageRoot();
            var selection = evoDraft?.Target ?? project.AceEvo;
            var car = AceEvoGarage.Find(evoRoot, selection);
            canInstall = evoNative = car != null;
            evoMaps.IsVisible = evoNative;
            deliveryProject = project with { AceEvo = !evoNative && selection != null
                ? selection with { CarGuid = null, Profile = null } : selection };
            evoTarget.Text = car != null ? $"Voiture sauvegardée · {car}"
                : "Associez une sauvegarde compatible dans Options du jeu pour installer le paquet AC EVO.";
            if (evoRoot == null || car == null) return;
            try { evoTarget.Text += $"\nDestination · {AceEvoDelivery.Inspect(evoRoot, document.OdlId, document.LiveryName, car.Id).Destination}"; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                canInstall = false;
                evoTarget.Text += "\n" + error.Message;
            }
        }

        void UpdateInstallFolder()
        {
            canInstall = false;
            if (installRoot == null)
            {
                installDestination.Text = "Choisissez le dossier du jeu pour vérifier la destination.";
                return;
            }
            try
            {
                installDestination.Text = $"Destination · {profile.Destination(installRoot, project)}";
                canInstall = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { installDestination.Text = error.Message; }
        }

        string? DetectLocalRoot() => profile is LeMansUltimateProfile ? WorkshopCatalog.InstalledRoot(profile) : profile.DetectRoot();

        void UpdateLibreCorsaFolder()
        {
            installRoot = profile.DetectRoot();
            canInstall = installRoot != null;
            installDestination.Text = installRoot is { } root ? $"Dossier des mods · {Path.Combine(root, "mods")}"
                : "Ouvrez LibreCorsa Desktop pour initialiser son dossier de mods. Vous pouvez aussi exporter le ZIP.";
        }

        void RefreshInstall()
        {
            var gameRunning = canInstall && (profile switch
            {
                Automobilista2Profile => Ams2SlotCatalog.IsGameRunning(),
                AssettoCorsaRallyProfile => RallyDelivery.IsRunning(),
                AssettoCorsaEvoProfile => AceEvoDelivery.IsRunning(),
                _ => false
            });
            var hasThumbnail = materials?.ContainsKey(Ams2Preview.ExportName) == true;
            install.IsEnabled = opensGuide || canInstall && paint != null && !gameRunning && summaryError == null;
            installPreview.IsVisible = profile is Automobilista2Profile { CanExport: true } && hasThumbnail;
            installPreview.IsEnabled = canInstall && paint != null && !gameRunning && hasThumbnail;
            installStatus.IsVisible = install.IsVisible && !install.IsEnabled;
            installStatus.Text = gameRunning ? $"Fermez {profile.Name} pour activer l’installation."
                : !canInstall ? profile switch
                {
                    Automobilista2Profile => intent == LiveryDeliveryIntent.Install
                        ? "Sélectionnez un slot AMS2 vérifié. Le bouton ? aide à obtenir son identifiant."
                        : "Ouvrez Installer la livrée pour sélectionner un slot AMS2 vérifié.",
                    AssettoCorsaEvoProfile => "Associez la voiture sauvegardée dans Options du jeu.",
                    LibreCorsaProfile => "Ouvrez LibreCorsa Desktop pour initialiser son dossier de mods. Vous pouvez exporter le ZIP.",
                    IRacingProfile => "Vérifiez votre identifiant et le dossier de peinture dans Options du jeu.",
                    _ => "Vérifiez le dossier du jeu et la destination affichée."
                }
                : paint == null ? "Corrigez les points signalés par le préflight pour installer la livrée." : summaryError ?? "";
            if (gameRunning && !gameCloseCheck.IsEnabled) gameCloseCheck.Start();
            if (!gameRunning) gameCloseCheck.Stop();
            restore.IsEnabled = !gameRunning;
            restore.IsVisible = profile.CanInstall && (!profile.InstallAsNewFolder || profile is AssettoCorsaRallyProfile)
                && (profile is not AssettoCorsaEvoProfile || deliveryProject.AceEvo?.CarGuid != null && evoRoot != null)
                && (profile is not Automobilista2Profile || project.Ams2Slot.HasValue && project.Ams2Slot == deliveryProject.Ams2Slot);
        }

        void Preflight()
        {
            paint = null;
            summaryError = null;
            installSummary.Text = "";
            repairResources.IsVisible = false;
            export.IsEnabled = zip.IsEnabled = install.IsEnabled = false;
            batch.IsEnabled = batch.IsVisible;
            isolated.IsEnabled = false;
            installPreview.IsEnabled = false;
            zip.IsVisible = evoNative || libreCorsaZip;
            imageOnly.IsVisible = profile.Id != "studio3d" && (!canInstall || !profile.CanExport || profile.DetectRoot() == null);
            try
            {
                var chosen = SelectedLiveryVariant(project, variant);
                var errors = PrepareLiveryOutputForTarget(document, deliveryProject, profile, chosen, inlineAms2Root,
                    out paint, out regions, out bc3);
                if (errors.Count != 0)
                {
                    paint = null;
                    status.Text = string.Join("\n", errors.Select(error => "• " + error));
                    repairResources.IsVisible = intent == LiveryDeliveryIntent.Install;
                    imageOnly.IsVisible = profile.Id != "studio3d";
                }
                else
                {
                    var preserveAlpha = profile.PreserveAlpha(deliveryProject);
                    var detail = preserveAlpha && profile is IRacingProfile ? "Le canal alpha vérifié du gabarit est appliqué."
                        : preserveAlpha ? $"Le canal alpha de la décoration est conservé. Couleur de base {project.BaseColor}."
                        : $"Les éléments protégés sont composés au-dessus de la décoration. Couleur de fond {project.BaseColor}.";
                    if (bc3 != null)
                        detail = $"Slot {bc3.Slot} · BC3/DXT5 · {bc3.Patch.Levels.Count} niveau(x). "
                            + "Alpha d’origine conservé. Transition de la décoration adoucie à l’intérieur du masque confirmé.";
                    else if (profile is Automobilista2Profile { Car: { } mcLaren } && mcLaren == Ams2Vehicle.McLaren)
                        detail = "DDS BC1 de travail, sans association à un slot. Choisissez un slot pour préparer le BODY BC3 natif.";
                    var warnings = LiveryPaintLeaves(document, deliveryProject, chosen).OfType<ImageShape>()
                        .Select(image => KnownLiveryTexture.Warning(image.AvailablePixels, deliveryProject))
                        .OfType<string>().Distinct().ToArray();
                    status.Text = warnings.Length == 0
                        ? "Prêt à exporter. Dimensions, ressources et règles du profil vérifiées. " + detail
                        : string.Join("\n", warnings) + "\nExport technique disponible.";
                    if(document.Finishes!=null)status.Text+="\n"+FinishNotice(deliveryProject.Game);
                    if (intent == LiveryDeliveryIntent.Install && canInstall && profile is (Automobilista2Profile or LeMansUltimateProfile))
                    {
                        var root = inlineAms2Root ?? installRoot;
                        if (root == null) throw new IOException("Sélectionnez le dossier du jeu.");
                        var destination = profile.Destination(root, deliveryProject);
                        var names = LiveryInstallationPreflight.InstallationFiles(profile, deliveryProject,
                            materials?.ContainsKey(Ams2Preview.ExportName) == true);
                        try
                        {
                            var existing = LiveryDelivery.Inspect(destination, names);
                            installSummary.Text = $"Installation dans {destination}\n" +
                                LiveryGuideTransfer.Describe(names, existing) +
                                (profile is LeMansUltimateProfile ? "\nLes deux TGA seront remplacés ensemble. Rechargez la livrée dans le showroom." :
                                    "\nLes fichiers précédents seront sauvegardés automatiquement.") +
                                "\nContrôle technique effectué. Validation dans le jeu à réaliser après installation.";
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            summaryError = error.Message;
                            installSummary.Text = summaryError;
                        }
                    }
                    export.IsEnabled = true;
                    batch.IsEnabled = batch.IsVisible;
                    zip.IsEnabled = evoNative || libreCorsaZip;
                    isolated.IsEnabled = profile is not (AssettoCorsaEvoProfile or Automobilista2Profile) || canInstall;
                }
            }
            catch (Exception ex)
            {
                paint = null;
                status.Text = "Préflight refusé. " + ex.Message;
                repairResources.IsVisible = intent == LiveryDeliveryIntent.Install;
                imageOnly.IsVisible = profile.Id != "studio3d";
            }
            RefreshInstall();
        }
        dialog.Opened += (_, _) =>
        {
            Preflight();
            if (intent == LiveryDeliveryIntent.Export && libreCorsaZip && zip.IsEnabled) zip.Focus();
            else if (intent == LiveryDeliveryIntent.Export && export.IsEnabled) export.Focus();
            else if (intent == LiveryDeliveryIntent.Install && install.IsEnabled) install.Focus();
        };
        variant.SelectionChanged += (_, _) => Preflight();
        dialog.Activated += (_, _) =>
        {
            if (localFolderTarget)
            {
                installRoot ??= DetectLocalRoot();
                UpdateInstallFolder();
            }
            if (libreCorsaTarget) UpdateLibreCorsaFolder();
            RefreshInstall();
        };

        var manualDraftWarning = "";
        if (manualAms2)
            dialog.Closed += (_, _) => manualDraftWarning = PersistManualAms2Draft();

        string PersistManualAms2Draft()
        {
            if (!ReferenceEquals(document.Livery, project)) return "";
            var previous = progress ?? new();
            var draft = previous with
            {
                Root = inlineAms2Root ?? previous.Root, Number = ams2DraftNumber,
                Slot = deliveryProject.Ams2Slot, Observation = deliveryProject.Ams2ObservedSlot,
                Variant = SelectedLiveryVariant(project, variant)?.Name
            };
            if (previous.Backup != null && (!SameAms2Root(previous.Root, draft.Root) || previous.Slot != draft.Slot
                || previous.Observation != draft.Observation || previous.Variant != draft.Variant))
                draft = draft with { Step = Ams2InstallStep.Slot, Backup = null, ThumbnailBackup = null, ThumbnailSource = null };
            if (draft.Step >= Ams2InstallStep.Install && draft.Slot == null)
                draft = draft with { Step = Ams2InstallStep.Slot };
            if (draft.Step > Ams2InstallStep.Detect && inlineAms2Root == null)
                draft = draft with { Step = Ams2InstallStep.Detect };
            return draft != previous ? SaveAms2Progress(document, deliveryProject, draft) : "";
        }

        try
        {
            var action = await dialog.ShowDialog<string?>(this);
            if (action != null && !ReferenceEquals(document.Livery, project)) return;
            var selectedVariant = SelectedLiveryVariant(project, variant)?.Name;
            if (action == "bc3-mask")
            {
                if (await ConfirmAms2Bc3Mask(document, this) && ReferenceEquals(DeliveryDocument, document))
                    await OpenLiveryDeliveryCore(intent, manualAms2: manualAms2,
                        progress: new Ams2InstallProgress(Root: inlineAms2Root, Slot: deliveryProject.Ams2Slot,
                            Observation: deliveryProject.Ams2ObservedSlot, Variant: selectedVariant));
                return;
            }
            if (action == "resources")
            {
                await EditLiveryMaterialsAsync();
                if (ReferenceEquals(DeliveryDocument, document))
                    await OpenLiveryDeliveryCore(LiveryDeliveryIntent.Install, manualAms2: manualAms2, progress: manualAms2 ? new Ams2InstallProgress(
                        Root: inlineAms2Root, Slot: deliveryProject.Ams2Slot, Observation: deliveryProject.Ams2ObservedSlot,
                        Variant: selectedVariant) : null,
                        rallyDraft: manualRally ? new(installRoot, selectedVariant, materials) : null, manualRally: manualRally,
                        evoDraft: manualEvo ? new(deliveryProject.AceEvo, selectedVariant, materials) : null, manualEvo: manualEvo,
                        lmuDraft: profile is LeMansUltimateProfile ? new(installRoot, selectedVariant) : null, manualLmu: manualLmu);
                return;
            }
            if (manualDraftWarning.Length != 0 && (action is null or "guided"))
                await ShowMessage("Reprise de l’installation AMS2", manualDraftWarning.Trim());
            if (action == "guided")
            {
                await OpenLiveryDeliveryCore(LiveryDeliveryIntent.Install, rallyDraft: profile is AssettoCorsaRallyProfile
                    ? new(installRoot, selectedVariant, materials) : null,
                    evoDraft: profile is AssettoCorsaEvoProfile ? new(deliveryProject.AceEvo, selectedVariant, materials) : null,
                    lmuDraft: profile is LeMansUltimateProfile ? new(installRoot, selectedVariant) : null);
                return;
            }
            var master = selectedVariant == null;
            string? key = null;
            if (action != null && master && (!manualAms2 || project.Vehicle == deliveryProject.Vehicle))
            {
                try { key = LiveryGuideJournal.Key(document); }
                catch (InvalidDataException) { /* Legacy documents may export without local guide tracking. */ }
            }
            if (action == "restore")
            {
                if (profile is AssettoCorsaEvoProfile) await TransferAceEvo(document, deliveryProject, null, null, restore: true, key);
                else if (profile is LibreCorsaProfile libreCorsa) await TransferLibreCorsa(document, project, libreCorsa, null, key);
                else await RestoreLivery(document, project, profile, key, selectedVariant, inlineAms2Root ?? installRoot,
                    manualAms2 ? deliveryProject : null);
                return;
            }
            if (action == "preview" && paint != null && profile is Automobilista2Profile ams2Preview
                && materials?.GetValueOrDefault(Ams2Preview.ExportName) is { } preview)
            {
                await InstallAms2Preview(document, project, deliveryProject, ams2Preview, preview, inlineAms2Root);
                return;
            }
            if (action == "texture")
            {
                await SaveLiveryTexture(document, project, profile, SelectedLiveryVariant(project, variant));
                return;
            }
            var exportProject = profile is Automobilista2Profile && !canInstall
                ? project with { Ams2Slot = null, Ams2ObservedSlot = null } : deliveryProject;
            if (action == "batch")
            {
                await ExportLiveryVariants(document, project, exportProject, profile,
                    profile is Automobilista2Profile ? null : materials, inlineAms2Root);
                return;
            }
            if (action == null || paint == null) return;
            (regions,materials)=await FinishOutput(document,deliveryProject,SelectedLiveryVariant(project,variant),regions,materials);
            if (action == "isolated")
            {
                var destination = GuideDestination(document, deliveryProject, inlineAms2Root ?? installRoot);
                await RunLiveryIo(() =>
                {
                    var files = profile is LibreCorsaProfile libreCorsa
                        ? libreCorsa.PackageFiles(project, paint, LibreCorsaDelivery.PackageId(document.OdlId))
                        : EncodeLivery(profile, deliveryProject, paint, regions, materials, bc3);
                    LiveryGuideTransfer.VerifyIsolated(deliveryProject, profile, destination.Root, destination.Destination,
                        document.OdlId, document.LiveryName, files);
                    return true;
                });
                var detail = "Écriture et restauration vérifiées à partir des empreintes."
                    + (destination.Destination == null ? " Cible réelle non vérifiée." : "\n" + destination.Note);
                var warning = UpdateGuideEvidence(document, deliveryProject == project ? key : null,
                    log => log with { Isolated = new(DateTimeOffset.Now, detail) });
                await ShowMessage("Installation isolée vérifiée", "Le test a utilisé un dossier temporaire. Le rendu dans le jeu reste à vérifier." + warning);
                return;
            }
            if (action == "zip")
            {
                if (libreCorsaZip)
                {
                    var target = await StorageProvider.SaveFilePickerAsync(new()
                    {
                        Title = "Exporter un paquet LibreCorsa",
                        SuggestedFileName = profile.TextureNames(exportProject)[0],
                        DefaultExtension = "zip",
                        ShowOverwritePrompt = true,
                        FileTypeChoices = [new FilePickerFileType("Paquet ZIP") { Patterns = ["*.zip"] }]
                    });
                    if (target?.TryGetLocalPath() is not { } zipPath) return;
                    await RunLiveryIo(() =>
                    {
                        var bytes = EncodeLivery(profile, exportProject, paint, regions, null).Single().Value;
                        var stage = Path.Combine(Path.GetDirectoryName(zipPath)!, ".odl-zip-" + Guid.NewGuid().ToString("N"));
                        try
                        {
                            LiveryDelivery.Write(stage, bytes);
                            File.Move(stage, zipPath, overwrite: true);
                        }
                        finally { if (File.Exists(stage)) File.Delete(stage); }
                        return zipPath;
                    });
                    await ShowMessage("Paquet LibreCorsa exporté", zipPath + "\n\n" + profile.Status
                        + UpdateGuideEvidence(document, key, log => log with { Export = new(DateTimeOffset.Now, zipPath) }));
                    return;
                }
                var name = AceEvoDelivery.Name(document.OdlId, SelectedLiveryVariant(project,variant)?.LiveryName ?? document.LiveryName);
                var file = await StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Exporter un paquet AC EVO",
                    SuggestedFileName = name + ".zip",
                    DefaultExtension = "zip",
                    FileTypeChoices = [new FilePickerFileType("Paquet ZIP") { Patterns = ["*.zip"] }]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                await RunLiveryIo(() =>
                {
                    var files = EncodeLivery(profile, exportProject, paint, regions, materials, bc3);
                    var folder = "ExternalLiveries/" + name;
                    LiveryDelivery.ExportZip(path, folder, files);
                    LiveryDelivery.VerifyExport(path, files, folder);
                    return path;
                });
                await ShowMessage("Paquet ZIP exporté", path + UpdateGuideEvidence(document, key,
                    log => log with { Export = new(DateTimeOffset.Now, path) }));
            }
            else if (action == "export")
            {
                var parent = await PickLiveryDirectory("Dossier de destination pour la livrée");
                if (parent == null) return;
                var displayName = SelectedLiveryVariant(project,variant)?.LiveryName ?? document.LiveryName;
                var folder = await RunLiveryIo(() =>
                {
                    var files = EncodeLivery(profile, exportProject, paint, regions, materials, bc3);
                    if (profile is AssettoCorsaProfile) AcTexture.Complete(files,displayName,exportProject.Identity);
                    var path = LiveryDelivery.Export(parent, files,"Livree-"+PackPart(displayName));
                    LiveryDelivery.VerifyExport(path, files);
                    return path;
                });
                var exportDescription = profile is Automobilista2Profile && exportProject.Ams2Slot == null
                    ? "BODY DDS seul · " + folder : folder;
                var warning = profile is AssettoCorsaEvoProfile && !evoNative
                    ? "\nPNG de travail vérifié. Le paquet natif reste non testé."
                    : UpdateGuideEvidence(document, key, log => log with { Export = new(DateTimeOffset.Now, exportDescription) });
                await ShowMessage("Livrée exportée", folder + "\n\n" + profile.Status + warning);
            }
            else if (profile is AssettoCorsaEvoProfile) await TransferAceEvo(document, deliveryProject, paint, materials, restore: false, key);
            else if (profile is LibreCorsaProfile libreCorsa) await TransferLibreCorsa(document, project, libreCorsa, paint, key);
            else await InstallLivery(document, project, deliveryProject, profile, paint, regions, materials, key, bc3, selectedVariant,
                inlineAms2Root ?? installRoot, summaryAccepted: intent == LiveryDeliveryIntent.Install && profile is (Automobilista2Profile or LeMansUltimateProfile));
        }
        catch (Exception ex) { await ShowMessage("Livrée non transférée", ex.Message); }
    }

    private async Task<bool> OpenHistoricalDelivery(Document document,LiveryProject project,LiveryGameProfile profile,
        LiveryDeliveryIntent intent,bool manualOther=false,bool manualEvo=false,bool manualRally=false,
        bool manualAms2=false,bool manualLmu=false,EvoInstallDraft? evoDraft=null,RallyInstallDraft? rallyDraft=null,
        LmuInstallDraft? lmuDraft=null)
    {
        if (profile is PmrProfile)
        {
            try { await ShowPmrPremium(document, project, null, intent == LiveryDeliveryIntent.Export, manualOther); }
            catch (Exception ex) { await ShowMessage(profile.Name, ex.Message); }
            return true;
        }
        if (intent == LiveryDeliveryIntent.Install && profile is AssettoCorsaProfile)
        {
            try { await ShowAcPremium(document, project, null, manualOther); }
            catch (Exception ex) { await ShowMessage(profile.Name, ex.Message); }
            return true;
        }
        if (intent == LiveryDeliveryIntent.Install && profile is AssettoCorsaEvoProfile && !manualEvo)
        {
            try
            {
                var manual = await ShowEvoPremium(document, project, evoDraft ?? new(), null);
                if (manual != null && ReferenceEquals(document, DeliveryDocument))
                    await OpenLiveryDeliveryCore(intent, evoDraft: manual, manualEvo: true);
            }
            catch (Exception error) { await ShowMessage("Installation AC EVO", error.Message); }
            return true;
        }
        if (intent == LiveryDeliveryIntent.Install && profile is AssettoCorsaRallyProfile rally && !manualRally)
        {
            try
            {
                var manual = await ShowRallyInstallationGuide(document, project, rally, rallyDraft ?? new());
                if (manual != null && ReferenceEquals(document, DeliveryDocument))
                    await OpenLiveryDeliveryCore(intent, rallyDraft: manual, manualRally: true);
            }
            catch (Exception error) { await ShowMessage("Installation guidée Rally", error.Message); }
            return true;
        }
        if (intent == LiveryDeliveryIntent.Install && profile is Automobilista2Profile { Car: { } car, CanInstall: true } guidedAms2 && !manualAms2)
        {
            try
            {
                var manual = await ShowAms2InstallationGuide(document, project, guidedAms2, car);
                if (manual != null && ReferenceEquals(document, DeliveryDocument))
                    await OpenLiveryDeliveryCore(intent, manualAms2: true, progress: manual);
            }
            catch (Exception error) { await ShowMessage("Installation guidée AMS2", error.Message); }
            return true;
        }
        if (intent == LiveryDeliveryIntent.Install && profile is LeMansUltimateProfile && !manualLmu)
        {
            try
            {
                var manual = await ShowLmuPremium(document, project, lmuDraft ?? new(), null);
                if (manual != null && ReferenceEquals(document, DeliveryDocument))
                    await OpenLiveryDeliveryCore(intent, lmuDraft: manual, manualLmu: true);
            }
            catch (Exception error) { await ShowMessage("Installation guidée LMU", error.Message); }
            return true;
        }
        return false;
    }

    private async Task ExportLiveryVariants(Document document, LiveryProject project, LiveryProject exportProject, LiveryGameProfile profile,
        IReadOnlyDictionary<string, byte[]>? materials, string? inlineAms2Root, HashSet<Guid>? production=null)
    {
        var chooser = LiveryDialog("Export des variantes", out var body);
        var pattern=LiveryField(body,"Nom du dossier · suffixe unique automatique","{numero} - {pilote}");
        var choices = project.Variants.Select(v => new CheckBox { Content = v.LiveryName + " · " + v.Driver, IsChecked = true }).ToArray();
        body.Children.Add(LiveryLabel("Chaque pilote sera publié dans un nouveau sous-dossier. Aucun fichier existant ne sera remplacé."));
        body.Children.Add(LiveryRow(
            LiveryButton("Toutes", () => Array.ForEach(choices, c => c.IsChecked = true)),
            LiveryButton("Aucune", () => Array.ForEach(choices, c => c.IsChecked = false)),
            LiveryButton("Choisir le dossier…", () => chooser.Close(true)),
            LiveryButton("Annuler", () => chooser.Close(false))));
        for(int i=0;i<choices.Length;i++)
        {
            choices[i].IsChecked=production==null || production.Contains(project.Variants[i].VariantId.GetValueOrDefault());
            body.Children.Add(choices[i]);
        }
        if (!await chooser.ShowDialog<bool>(this)) return;
        var pending = project.Variants.Where((_, i) => choices[i].IsChecked == true).ToArray();
        if (pending.Length == 0) return;
        var naming=pattern.Text?.Trim()??"";
        var parent = await PickLiveryDirectory("Dossier de destination des variantes");
        if (parent == null || !ReferenceEquals(document.Livery, project)) return;
        var completed = new List<string>();
        while (pending.Length > 0 && ReferenceEquals(document.Livery, project))
        {
            var progress = LiveryDialog("Export des variantes", out var panel);
            bool stop = false, running = true;
            var status = LiveryLabel(parent);
            panel.Children.Add(status);
            panel.Children.Add(LiveryButton("Interrompre après le pilote en cours", () => stop = true));
            progress.Closing += (_, e) => { if (running) { stop = true; e.Cancel = true; } };
            var modal = progress.ShowDialog(this);
            var retry = new List<LiveryVariant>();
            var report = new List<string>();
            try
            {
                foreach (var v in pending)
                {
                    status.Text = $"Export · {v.Name}  ({completed.Count} terminés)";
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    if (stop || !ReferenceEquals(document.Livery, project))
                    {
                        retry.Add(v);
                        report.Add(v.Name + " · non traité");
                        continue;
                    }
                    try
                    {
                        var dest = await ExportTeamMember(document, exportProject, profile, v, parent, materials, inlineAms2Root, naming);
                        completed.Add("Exportée · "+v.Number+" "+v.Name + " → " + Path.GetFileName(dest));
                    }
                    catch (Exception ex)
                    {
                        retry.Add(v);
                        report.Add(v.Name + " · échec · " + ex.Message);
                    }
                }
            }
            finally { running = false; progress.Close(); await modal; }
            var summary = LiveryDialog("Résultats par pilote", out var result);
            result.Children.Add(LiveryLabel(parent));
            if (retry.Count > 0) result.Children.Add(LiveryButton("Reprendre les échecs et les pilotes non traités", () => summary.Close(true)));
            result.Children.Add(LiveryButton("Fermer", () => summary.Close(false)));
            result.Children.Add(LiveryLabel(string.Join("\n", completed.Concat(report))));
            if (!await summary.ShowDialog<bool>(this)) return;
            pending = retry.ToArray();
        }
    }

    private static Guid PackageIdentity(Document document, LiveryVariant? v)
    {
        if (v == null) return document.OdlId;
        var id = v.VariantId ?? v.CustomLayer;
        var seed = document.OdlId.ToString("N") + "/" + (id?.ToString("N") ?? v.Name);
        return new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)).AsSpan(0, 16));
    }

    private async Task<string> ExportTeamMember(Document document, LiveryProject project, LiveryGameProfile profile,
        LiveryVariant v, string parent, IReadOnlyDictionary<string, byte[]>? materials, string? ams2Root,string? naming=null)
    {
        int position = Array.IndexOf(project.Variants, v);
        if (position < 0) throw new InvalidDataException("Variante étrangère à ce projet.");
        var (files,_) = await EncodeTeamMember(document,project,profile,v,materials,ams2Root);
        var label = "Variante-" + (position + 1).ToString("000");
        if(v.DisplayName != null) label+="-"+PackPart(v.LiveryName);
        if(!string.IsNullOrWhiteSpace(naming))
        {
            var value=CrewIdentity.Expand(naming,v);
            var clean=new string(value.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).Take(90).ToArray()).Trim(' ','.','-');
            if(clean.Length>0)label+="-"+clean;
        }
        return await Task.Run(() =>
        {
            var path = LiveryDelivery.Export(parent, files, label);
            LiveryDelivery.VerifyExport(path, files);
            return path;
        });
    }

    private async Task<(Dictionary<string,byte[]> Files,Bc3Export? Patch)> EncodeTeamMember(
        Document document,LiveryProject project,LiveryGameProfile profile,LiveryVariant v,
        IReadOnlyDictionary<string,byte[]>? materials,string? ams2Root,bool portable=false,bool install=false,Guid? packId=null)
    {
        Bc3Export? bc3=null;
        var errors=portable&&profile is Automobilista2Profile
            ? PrepareLiveryPaint(document,project,profile,v,out var paint,out var regions)
            : PrepareLiveryOutputForTarget(document,project,profile,v,ams2Root,out paint,out regions,out bc3);
        if(errors.Count!=0)throw new InvalidDataException(string.Join("\n",errors));
        var identity=PackageIdentity(document,v);
        (regions,materials)=await FinishOutput(document,project,v,regions,materials);
        var files=await Task.Run(()=>
        {
            if(profile is PmrProfile)
            {
                var package=PmrLivery.Create(project.Vehicle,packId??identity,portable && v.DisplayName == null ? "ODL "+v.Number : v.LiveryName,paint!);
                return new Dictionary<string,byte[]>{{package.FileName,package.Bytes}};
            }
            if(profile is AssettoCorsaProfile && v.DisplayName != null)
            {
                var ac = EncodeLivery(profile,project,paint!,regions,materials,bc3);
                AcTexture.Complete(ac,v.LiveryName,portable ? null : project.Identity);
                return ac;
            }
            if(install&&profile is LeMansUltimateProfile)return LmuDirectDelivery.EncodePair(project,paint!,regions);
            return EncodeLivery(profile,project,paint!,regions,materials,bc3);
        });
        return (files,bc3);
    }

    private static Dictionary<string, byte[]> EncodeLivery(LiveryGameProfile profile, LiveryProject project, byte[] paint,
        ImagePixels? region, IReadOnlyDictionary<string, byte[]>? materials, Bc3Export? bc3 = null)
    {
        if (profile is AssettoCorsaRallyProfile rally)
            return rally.EncodeWithMaterials(project, paint, materials);
        if (profile is Automobilista2Profile ams2)
        {
            bc3?.Verify(bc3.Directory);
            return ams2.EncodeWithPreview(project, paint, materials?.GetValueOrDefault(Ams2Preview.ExportName),
                bc3?.Directory, bc3?.Patch.Bytes);
        }
        if (profile is AssettoCorsaEvoProfile evo)
            return evo.EncodeWithMaps(project, paint, materials);
        var files = profile.Encode(project, paint, region);
        if (materials != null)
            foreach (var (name, bytes) in materials) files.Add(name, bytes);
        return files;
    }

    private void ExportLmuDirect() => OpenLiveryDelivery(LiveryDeliveryIntent.Install);

    private async Task InstallLivery(Document document, LiveryProject source, LiveryProject project, LiveryGameProfile profile,
        byte[] paint, ImagePixels? region, IReadOnlyDictionary<string, byte[]>? materials, string? key, Bc3Export? bc3,
        string? variant, string? selectedRoot, bool summaryAccepted = false)
    {
        var destination = await PickLiveryDestination(project, profile, selectedRoot: selectedRoot);
        if (destination == null || !ReferenceEquals(document.Livery, source)) return;
        if (profile is LeMansUltimateProfile)
        {
            var direct = await RunLiveryIo(() => LmuDirectDelivery.EncodePair(project, paint, region));
            if (!ReferenceEquals(document.Livery, source)) return;
            var lmuBackup = await RunLiveryIo(() => LmuDirectDelivery.Install(destination, direct, LmuDirectDelivery.BackupStore));
            RecordGuideInstall(document, project, key, destination + (lmuBackup == null ? "" : "\nSauvegarde ODL · " + lmuBackup));
            var memorized = SaveGuidedChoice(document, project, new(selectedRoot ?? WorkshopCatalog.InstalledRoot(profile), variant ?? ""));
            CreationHint("Livrée LMU exportée avec succès. 2 fichiers TGA mis à jour. Actualisez le showroom de Le Mans Ultimate." + memorized);
            return;
        }
        var files = await RunLiveryIo(() =>
        {
            bc3?.Verify(destination);
            return EncodeLivery(profile, project, paint, region, materials, bc3);
        });
        var ams2Root = profile is Automobilista2Profile ? selectedRoot ?? _ams2Root : null;
        await CheckInstallationInSandbox(document, project, profile, ams2Root, destination, files, project == source ? key : null);
        if (!ReferenceEquals(document.Livery, source)) return;
        if (profile is Automobilista2Profile { Car: { } car } && project.Ams2Slot is { } slot)
        {
            var root = ams2Root!;
            var choice = Ams2SlotCatalog.Read(root, car, project.Ams2ObservedSlot).Single(item => item.Id == slot);
            var build = Ams2SlotCatalog.ReadBuild(root);
            var preview = files.GetValueOrDefault(Ams2Preview.ExportName);
            var transfer = await RunLiveryIo(() => Ams2Overrides.Prepare(destination, slot, files["body.dds"], preview, car, project.Ams2ObservedSlot));
            var previous = transfer.PreviousBody == null ? "" : "\nLien BODY actuel : " + transfer.PreviousBody;
            if (!summaryAccepted && !await ConfirmGuideInstall(project, destination, transfer.Files.Keys, transfer.Expected,
                $"Build Steam · {build}\nSlot · {choice}" + previous,
                "Fermez AMS2. Les fichiers précédents seront conservés dans une sauvegarde, accessible par Restaurer une version.")) return;
            if (!ReferenceEquals(document.Livery, source)) return;
            var receipt = await CommitAms2Transfer(root, build, car, project, slot, destination, transfer, bc3);
            if (ReferenceEquals(document.Livery, source) && source.Vehicle == project.Vehicle && project != source)
            {
                UpdateLiveryMetadata(document, project, "Slot de livrée AMS2");
                if (key != null)
                {
                    key = null;
                    try { key = LiveryGuideJournal.Key(document); }
                    catch (InvalidDataException) { }
                    UpdateGuideEvidence(document, key, log => log with { Isolated = new(DateTimeOffset.Now,
                        "Installation et restauration vérifiées en dossier isolé.\nCible examinée · " + destination) });
                }
            }
            var resume = InstallationProgress(document, project, root, build, variant, receipt);
            await CompleteGuideInstall(document, project, key,
                $"Build Steam · {build}\nSlot · {choice}\n{destination}\nSauvegarde · {receipt}" + SaveAms2Progress(document, project, resume),
                showGuide: !summaryAccepted);
            return;
        }
        if (profile is AssettoCorsaRallyProfile)
        {
            var target = await RunLiveryIo(() => RallyDelivery.Inspect(destination, document.OdlId, project.Vehicle, variant));
            await RunLiveryIo(() =>
            {
                RallyDelivery.PreserveWindow(target, files, materials?.ContainsKey(RallyMaterialFiles.WindowAlbedo) == true);
                return true;
            });
            var before = target.Files?.Where(entry => entry.Value != null).ToDictionary(entry => entry.Key, entry => entry.Value);
            var restoration = before == null
                ? "Fermez Rally. Une nouvelle livrée sera associée à ce projet pour les prochaines mises à jour."
                : "Fermez Rally. La version précédente sera sauvegardée et accessible via Restaurer une version.";
            if (!await ConfirmGuideInstall(project, target.Path, files.Keys, before, "", restoration)
                || !ReferenceEquals(document.Livery, source)) return;
            var result = await RunLiveryIo(() => RallyDelivery.Commit(destination, target, files));
            await CompleteGuideInstall(document, project, key, target.Path + (result == null ? "" : "\nSauvegarde · " + result));
            return;
        }
        var expected = await RunLiveryIo(() => LiveryDelivery.Inspect(destination, files.Keys));
        var message = "";
        if (profile is LeMansUltimateProfile)
        {
            var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
            message = $"LMU lit ces fichiers partagés sur la voiture {vehicle.Label} ({vehicle.DisplayCategory}) sélectionnée dans le Showroom. "
                + "Vérifiez le modèle et sa catégorie et fermez complètement LMU avant de confirmer.";
        }
        else if (profile is IRacingProfile)
            message = "Fermez le simulateur et interrompez Trading Paints avant le transfert."
                + (materials == null ? "" : " iRacing génère le MIP à partir du TGA spéculaire. La sauvegarde ODL couvre les TGA installés.");
        if (!await ConfirmGuideInstall(project, destination, files.Keys, expected, message,
            "Un reçu et les contenus remplacés seront disponibles dans Restaurer une version.")
            || !ReferenceEquals(document.Livery, source)) return;
        var backup = await RunLiveryIo(() =>
        {
            if (profile is LeMansUltimateProfile) EnsureLmuClosed();
            if (profile is IRacingProfile) IRacingSpecMap.EnsureGameClosed();
            return LiveryDelivery.Install(destination, files, expected);
        });
        var details = "\n\nReçu et sauvegarde : " + backup
            + "\nPour revenir à la version précédente, sélectionnez ce dossier dans « Restaurer une version… ».";
        await CompleteGuideInstall(document, project, key, destination + details);
    }

    private async Task RestoreLivery(Document document, LiveryProject source, LiveryGameProfile profile, string? key, string? variant,
        string? selectedRoot, LiveryProject? target = null)
    {
        var project = target ?? source;
        var destination = await PickLiveryDestination(project, profile, restoring: true, selectedRoot: selectedRoot);
        if (destination == null) return;
        var rally = profile is AssettoCorsaRallyProfile
            ? await RunLiveryIo(() => RallyDelivery.Inspect(destination, document.OdlId, project.Vehicle, variant)) : null;
        if (rally is { Files: null })
            throw new IOException("Aucune livrée Rally installée par ce projet à cet emplacement.");
        var fileSets = profile is Automobilista2Profile { Car: { } car } && project.Ams2Slot is { } slot
            ? Ams2Overrides.RestorationSets(slot, car) : profile is IRacingProfile iracing
                ? IRacingSpecMap.RestorationSets(project, iracing) : [profile.TextureNames(project)];
        var backup = rally == null
            ? await SelectLiveryBackup(destination, fileSets, project)
            : await PickLiveryDirectory("Dossier ODL-Sauvegarde à restaurer", rally.Path);
        if (backup == null || !ReferenceEquals(document.Livery, source)) return;
        if (rally != null && !await ConfirmAsync("Restaurer la livrée précédente", backup + "\n\nDestination\n" + rally.Path
            + "\n\nFermez le jeu. La version courante sera conservée dans une nouvelle sauvegarde.", "Restaurer", 360)) return;
        if (!ReferenceEquals(document.Livery, source)) return;
        var recovery = await RunLiveryIo(() =>
        {
            if (profile is Automobilista2Profile) Ams2SlotCatalog.EnsureGameClosed();
            if (profile is LeMansUltimateProfile && LmuDirectDelivery.IsLocalBackup(destination, LmuDirectDelivery.BackupStore, backup))
                return LmuDirectDelivery.Restore(destination, LmuDirectDelivery.BackupStore, backup);
            if (profile is LeMansUltimateProfile) EnsureLmuClosed();
            if (profile is IRacingProfile) IRacingSpecMap.EnsureGameClosed();
            if (rally != null)
            {
                RallyDelivery.EnsureGameClosed();
                return RallyDelivery.Restore(rally, backup);
            }
            return LiveryDelivery.RestoreAny(destination, backup, fileSets);
        });
        await ShowMessage("Version restaurée", (rally?.Path ?? destination) + "\n\nSauvegarde de la version déplacée\n" + recovery
            + UpdateGuideEvidence(document, key, log => log with { Installation = null, Observation = null }));
    }

    private async Task<string?> SelectLiveryBackup(string destination, string[][] fileSets, LiveryProject project)
    {
        var backups = await RunLiveryIo(() => (project.Game == "lmu"
            ? LmuDirectDelivery.Backups(destination, LmuDirectDelivery.BackupStore).Concat(LiveryDelivery.CompatibleBackups(destination, fileSets))
            : LiveryDelivery.CompatibleBackups(destination, fileSets)).OrderByDescending(item => item.Date).ToArray());
        if (backups.Length == 0)
        {
            await ShowMessage("Aucune sauvegarde compatible",
                "Aucune sauvegarde ODL ne correspond aux fichiers actuellement installés pour cette cible.");
            return null;
        }
        var dialog = LiveryDialog("Restaurer la livrée précédente", out var body);
        dialog.Height = 365;
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        body.Children.Add(LiveryLabel(vehicle.Label + (project.Ams2Slot is { } slot ? $" · Slot {slot}" : "")));
        body.Children.Add(LiveryLabel(destination));
        body.Children.Add(LiveryLabel(backups.Length == 1 ? $"Sauvegarde du {backups[0].Date:G}" : "Choisissez une sauvegarde."));
        var versions = new ComboBox { ItemsSource = backups, SelectedIndex = 0, IsVisible = backups.Length > 1 };
        Avalonia.Automation.AutomationProperties.SetName(versions, "Sauvegarde de livrée à restaurer");
        body.Children.Add(versions);
        body.Children.Add(LiveryLabel("Fermez le jeu. Avant la restauration, ODL sauvegardera la version actuelle."));
        var cancel = LiveryButton("Annuler", () => dialog.Close(null));
        body.Children.Add(LiveryRow(cancel, WorkshopButton("Restaurer", () =>
            dialog.Close((versions.SelectedItem as LiveryDelivery.Backup)?.Path), major: true)));
        dialog.Opened += (_, _) => cancel.Focus();
        return await dialog.ShowDialog<string?>(this);
    }

    private static void EnsureLmuClosed() => LiveryProcessGuard.EnsureClosed("Le Mans Ultimate", "Le Mans Ultimate");

    private async Task InstallAms2Preview(Document document, LiveryProject source, LiveryProject project,
        Automobilista2Profile profile, byte[] preview, string? inlineAms2Root)
    {
        var destination = await PickLiveryDestination(project, profile, selectedRoot: inlineAms2Root);
        if (destination == null || project.Ams2Slot is not { } slot || !ReferenceEquals(document.Livery, source)) return;
        var root = (inlineAms2Root ?? _ams2Root)!;
        var build = Ams2SlotCatalog.ReadBuild(root);
        var choice = Ams2SlotCatalog.Read(root, profile.Car, project.Ams2ObservedSlot).Single(item => item.Id == slot);
        var transfer = await RunLiveryIo(() => Ams2Overrides.PreparePreview(destination, slot, preview, profile.Car, project.Ams2ObservedSlot));
        await CheckInstallationInSandbox(document, project, profile, root, destination,
            new Dictionary<string, byte[]> { [Ams2Preview.ExportName] = preview }, key: null);
        if (!ReferenceEquals(document.Livery, source)) return;
        if (!await ConfirmGuideInstall(project, destination, transfer.Files.Keys, transfer.Expected, $"Slot · {choice}",
            "Fermez AMS2. La carrosserie reste en place. Le XML et l’ancienne miniature seront conservés dans la sauvegarde.")) return;
        if (!ReferenceEquals(document.Livery, source)) return;
        var installed = FindAms2Progress(document, project, root, build, destination, profile.Car!, slot);
        var receipt = await CommitAms2Transfer(root, build, profile.Car!, project, slot, destination, transfer);
        if (ReferenceEquals(document.Livery, source) && source.Vehicle == project.Vehicle && project != source)
            UpdateLiveryMetadata(document, project, "Slot de livrée AMS2");
        var warning = installed == null ? "" : SaveAms2Progress(document, project,
            installed with { ThumbnailSource = null, ThumbnailBackup = receipt });
        await ShowMessage("Miniature AMS2 installée", "Sauvegarde utilisable dans Restaurer une version\n" + receipt + warning);
    }

    private static void ValidateAms2InstallTarget(string root, string build, Ams2Vehicle car, LiveryProject project, int slot)
    {
        if (project.Game != "ams2" || Ams2Vehicle.Find(project.Vehicle) != car || project.Ams2Slot != slot)
            throw new IOException("Le véhicule ou la destination a changé.");
        ValidateAms2Slot(root, build, car, project.Ams2ObservedSlot, slot);
    }

    private static void ValidateAms2Slot(string root, string build, Ams2Vehicle car, Ams2SlotObservation? observation, int slot)
    {
        if (string.IsNullOrEmpty(build) || Ams2SlotCatalog.ReadBuild(root) != build
            || !Ams2SlotCatalog.Read(root, car, observation).Any(item => item.Id == slot))
            throw new IOException("L’installation AMS2 ou le slot a changé. Vérifiez la cible dans Installer la livrée.");
        Ams2GameLiveries.EnsureVerifiedForWrite(root, car, slot);
    }

    private Task<string> CommitAms2Transfer(string root, string build, Ams2Vehicle car, LiveryProject? project, int slot,
        string destination, Ams2Overrides.Transfer transfer, Bc3Export? bc3 = null,
        Ams2ReceivedLivery.Selection? received = null, Ams2SlotObservation? observation = null) => RunLiveryIo(() =>
    {
        string expected;
        if (received != null && received.Car == car && project == null)
        {
            received.CheckSource(destination, slot);
            ValidateAms2Slot(root, build, car, observation, slot);
            expected = Automobilista2Profile.OverrideDirectory(root, car);
            if (transfer.Files.ContainsKey(Ams2Overrides.InstallationNames(slot, car)[0]))
            {
                var current = Ams2Overrides.Prepare(expected, slot, received.Item.Body, received.Item.Preview, car, observation);
                if (transfer.Files.Count != current.Files.Count || transfer.Files.Any(pair =>
                    !current.Files.TryGetValue(pair.Key, out var bytes) || !bytes.AsSpan().SequenceEqual(pair.Value)))
                    throw new IOException("Les fichiers de destination ont changé. Vérifiez la livrée à remplacer.");
            }
        }
        else
        {
            if (project == null || received != null) throw new IOException("Source de livrée incohérente.");
            ValidateAms2InstallTarget(root, build, car, project, slot);
            expected = new Automobilista2Profile(car).Destination(root, project);
        }
        if (!string.Equals(Path.GetFullPath(expected),
            Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new IOException("La destination ne correspond plus au véhicule sélectionné.");
        bc3?.Verify(destination);
        Ams2SlotCatalog.EnsureGameClosed();
        return LiveryDelivery.Install(destination, transfer.Files, transfer.Expected);
    });

    private async Task<string?> PickLiveryDestination(LiveryProject project, LiveryGameProfile profile, bool restoring = false,
        string? selectedRoot = null)
    {
        var root = selectedRoot ?? (profile switch
        {
            Automobilista2Profile => _ams2Root ?? profile.DetectRoot(),
            LeMansUltimateProfile => WorkshopCatalog.InstalledRoot(profile),
            _ => profile.DetectRoot()
        });
        if (restoring && selectedRoot == null && root != null && !await ConfirmAsync("Installation détectée", root, "Utiliser ce dossier", 240)) root = null;
        root ??= await PickLiveryDirectory("Racine de " + profile.Name);
        if (root == null) return null;
        var destination = profile.Destination(root, project);
        if (profile is Automobilista2Profile ams2 && !restoring)
        {
            if (!Ams2SlotCatalog.Read(root, ams2.Car, project.Ams2ObservedSlot).Any(slot => slot.Id == project.Ams2Slot))
                throw new IOException("Le slot enregistré n’est pas disponible dans ce build AMS2.");
            _ams2Root = root;
        }
        return destination;
    }

    private async Task<T> RunLiveryIo<T>(Func<T> action)
    {
        SetOdlBusy(true);
        try { return await Task.Run(action); }
        finally { SetOdlBusy(false); }
    }

    private static List<string> CheckLivery(Document document, LiveryProject project, LiveryGameProfile profile,
        out ImagePixels? regions, out ImagePixels? overlay, LiveryVariant? variant = null, bool checkNative = true)
    {
        project.Validate();
        var errors = new List<string>();
        if (variant != null && document.Layers.Count(l => variant.Owns(l.Id)) !=
            (variant.CustomLayer.HasValue ? 1 : 0) + (variant.LocalLayers?.Length ?? 0))
            errors.Add("Calque de variante absent. Annulez la suppression avant l’export.");
        if (variant?.Changes is { Length: > 0 } changes)
        {
            var ids = VariantObjects(document, project).Select(s => s.Id).ToHashSet();
            if (changes.Any(c => !ids.Contains(c.Shape)))
                errors.Add("Objet personnalisé absent. Annulez la suppression ou résolvez le conflit dans Variantes d’équipe.");
        }
        if(variant?.Composition?.Poses is {} poses)
        {
            var present=document.Layers.SelectMany(l=>l.Shapes).SelectMany(GroupHierarchy.Nodes).Select(n=>n.Id).ToHashSet();
            if(poses.Keys.Any(id=>!present.Contains(id)))
                errors.Add("Objet de composition absent. Restaurez-le ou mémorisez à nouveau la variante avant l’export.");
        }
        var guide = LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash);
        regions = LiveryTextures.TechnicalImage(document, project.RegionLayer, project.RegionHash);
        overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        bool HasSize(ImagePixels pixels) => pixels.Width == project.Width && pixels.Height == project.Height;
        if (guide == null || !HasSize(guide)) errors.Add("Le guide UV verrouillé est absent, déverrouillé ou altéré.");
        if (project.Paint != null && BasePaint.Pixels(document, project) == null)
            errors.Add("La peinture de base n’est plus liée au guide et aux protections de cette voiture. Vérifiez ses zones dans Peinture de la voiture.");
        if (project.RegionLayer.HasValue && (regions == null || !HasSize(regions)))
            errors.Add("La carte matériaux est absente, déverrouillée, altérée ou de dimensions incorrectes.");
        if (project.ProtectedLayer.HasValue && (overlay == null || !HasSize(overlay)))
            errors.Add("La protection est absente, déverrouillée, altérée ou de dimensions incorrectes.");
        if (!IsLiveryPageAligned(document, project)) errors.Add("Le cadre 2D ne correspond plus aux dimensions du gabarit UV.");
        if (LiveryPaintLeaves(document, project, variant).OfType<ImageShape>().Any(image => image.AvailablePixels == null))
            errors.Add("Une ressource image liée est indisponible.");
        if (overlay != null && HasSize(overlay) && !ProtectedZonesCovered(project, overlay))
            errors.Add("Des zones déclarées protégées ne sont pas couvertes par des pixels opaques du PNG de protection.");
        else if (overlay == null && project.Zones.Any(z => z.Protected))
            errors.Add("Le PNG de protection est requis pour les zones déclarées protégées.");
        if(variant!=null)
        {
            var projection=VariantProjection.Create(variant);
            foreach(var shape in LiveryPaintLeaves(document,project,variant))
            {
                if(projection?.Visible(shape)==false)continue;
                var source=shape is LinkedCloneShape link?link.Materialize():shape;
                foreach(var leaf in GroupHierarchy.VisibleLeaves(source))
                {
                    if(leaf is ImageShape {CrewFlag:>0} flag)
                    {
                        var member=CrewFlags.Member(variant,flag.CrewFlag);
                        if(member?.Flag!="none" && CrewFlags.Pixels(member)==null)
                            errors.Add($"Drapeau du membre {flag.CrewFlag} à renseigner ou à désactiver.");
                    }
                    if(leaf is not ITextShape text)continue;
                    var template=projection?.For(shape)?.Text??projection?.Pose(shape)?.Text??text.Content;
                    foreach(Match token in LiveryToken.Matches(template))
                        if(string.IsNullOrWhiteSpace(CrewIdentity.Resolve(variant,token)))
                            errors.Add($"{variant.Name} · Champ manquant {token.Value}.");
                    if(text is TextShape {NameFit:"Fixe",ReservedWidth:>0} fixedText && LiveryToken.IsMatch(template))
                    {
                        var copy=(TextShape)fixedText.Clone();
                        copy.Content=CrewIdentity.Expand(template,variant);
                        MeasureTextRenderBounds(copy);
                        if((copy.PathVisualState?.AdvanceMm??copy.Width)>fixedText.ReservedWidth+.01 ||
                            copy.PathVisualState?.Overflows==true)errors.Add($"« {copy.Content} » dépasse la largeur fixe ou le chemin. Ajustez le texte.");
                    }
                }
            }
        }
        if (checkNative) profile.Check(project, regions, overlay, errors);
        return errors;
    }

    private async Task SaveLiveryTexture(Document document, LiveryProject project, LiveryGameProfile profile, LiveryVariant? variant)
    {
        var errors = CheckLivery(document, project, profile, out _, out var overlay, variant, checkNative: false);
        if (variant == null && LiveryPaintLeaves(document, project, null).Any(ContainsLiveryToken))
            errors.Add("Sélectionnez une variante pour renseigner les variables de la livrée maître.");
        if (errors.Count != 0)
        {
            await ShowMessage("Texture seule", string.Join("\n", errors));
            return;
        }

        var target = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "Exporter la texture seule",
            SuggestedFileName = "texture-livree.png",
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("Image PNG") { Patterns = ["*.png"] }]
        });
        if (target?.TryGetLocalPath() is not { } path || !ReferenceEquals(document.Livery, project)) return;
        var (width, height) = (project.Width, project.Height);
        var pixels = CaptureLiveryPaint(document, project, overlay, width, height, variant, profile.PreserveAlpha(project));
        await RunLiveryIo(() => WriteLiveryTexture(path, width, height, pixels));
        await ShowMessage("Texture exportée", path);
    }

    internal static string WriteLiveryTexture(string path, int width, int height, byte[] pixels)
    {
        var staged = Path.Combine(Path.GetDirectoryName(path)!, ".odl-texture-" + Guid.NewGuid().ToString("N"));
        try
        {
            LiveryDelivery.Write(staged, LiveryTextures.EncodePng(width, height, pixels));
            File.Move(staged, path, overwrite: true);
            return path;
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    private List<string> PrepareLiveryPaint(Document document, LiveryProject project, LiveryGameProfile profile,
        LiveryVariant? variant, out byte[]? paint, out ImagePixels? regions)
    {
        paint = null;
        var errors = CheckLivery(document, project, profile, out regions, out var overlay, variant);
        if (variant == null && LiveryPaintLeaves(document, project, null).Any(ContainsLiveryToken))
            errors.Add("Sélectionnez une variante pour renseigner les variables de la livrée maître.");
        if (errors.Count == 0)
        {
            var (width, height) = profile.OutputSize(project);
            if (profile is IRacingProfile && profile.PreserveAlpha(project))
            {
                if (IRacingSpecMap.BodyAlpha(document, project) is not { } alpha)
                    return ["Importez le canal alpha du gabarit dans les options iRacing."];
                paint = CaptureLiveryPaint(document, project, overlay, width, height, variant);
                IRacingSpecMap.CopyBodyAlpha(alpha, width, height, paint);
            }
            else paint = CaptureLiveryPaint(document, project, overlay, width, height, variant, profile.PreserveAlpha(project));
        }
        return errors;
    }

    private sealed record Bc3Export(string Directory, int Slot, Ams2Overrides.BodySource Source, LiveryDds.Bc3Patch Patch, Ams2Vehicle Car)
    {
        internal void Verify(string directory)
        {
            var current = Ams2Overrides.ReadBodySource(directory, Slot, Car);
            if (!string.Equals(current.RelativePath, Source.RelativePath, StringComparison.OrdinalIgnoreCase)
                || !Source.Bytes.AsSpan().SequenceEqual(current.Bytes))
                throw new InvalidDataException("Le BODY de référence du slot a changé depuis le préflight.");
        }
    }

    private List<string> PrepareLiveryOutput(Document document, LiveryProject project, LiveryGameProfile profile,
        LiveryVariant? variant, out byte[]? paint, out ImagePixels? regions, out Bc3Export? bc3)
        => PrepareLiveryOutputForTarget(document, project, profile, variant, null, out paint, out regions, out bc3);

    private List<string> PrepareLiveryOutputForTarget(Document document, LiveryProject project, LiveryGameProfile profile,
        LiveryVariant? variant, string? selectedRoot, out byte[]? paint, out ImagePixels? regions, out Bc3Export? bc3)
    {
        bc3 = null;
        if (profile is not Automobilista2Profile { Car: { } car } ams2 || project.Ams2Slot is not { } slot)
            return PrepareLiveryPaint(document, project, profile, variant, out paint, out regions);

        paint = null;
        if (car != Ams2Vehicle.McLaren)
        {
            if ((selectedRoot ?? _ams2Root ?? ams2.DetectRoot()) is { } regularRoot)
            {
                try
                {
                    if (!Ams2Overrides.UsesBc3(Automobilista2Profile.OverrideDirectory(regularRoot, car), slot, car))
                        return PrepareLiveryPaint(document, project, profile, variant, out paint, out regions);
                }
                catch (Exception error) { regions = null; return [error.Message]; }
            }
            else return PrepareLiveryPaint(document, project, profile, variant, out paint, out regions);
        }

        var errors = CheckLivery(document, project, profile, out regions, out _, variant);
        if (variant == null && LiveryPaintLeaves(document, project, null).Any(ContainsLiveryToken))
            errors.Add("Sélectionnez une variante pour renseigner les variables de la livrée maître.");
        if (errors.Count != 0) return errors;
        try
        {
            var root = selectedRoot ?? _ams2Root ?? ams2.DetectRoot()
                ?? throw new InvalidDataException("Choisissez le dossier AMS2 réel pour vérifier le BODY BC3 du slot.");
            if (!Ams2SlotCatalog.Read(root, car, project.Ams2ObservedSlot).Any(item => item.Id == slot))
                throw new InvalidDataException($"Le slot {slot} n’est pas vérifié pour la {car.Name}.");
            var directory = ams2.Destination(root, project);
            var source = Ams2Overrides.ReadBodySource(directory, slot, car);
            var mask = BasePaint.Bc3Mask(document, project, _workshopCatalog.Find(WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle)))
                ?? throw new InvalidDataException("Confirmez les zones de peinture dans l’assistant pour conserver le BODY BC3 de ce slot.");
            var native = LiveryDds.ReadBc3(source.Bytes)[0];
            var (width, height) = (native.Width, native.Height);
            var artwork = CaptureLiveryPaint(document, project, null, width, height, variant, preserveAlpha: true, applyUvPadding: false);
            if (project.UvPadding > 0)
            {
                var coverage = new byte[width * height];
                for (var i = 0; i < coverage.Length; i++) coverage[i] = artwork[i * 4 + 3];
                var protection = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
                new RasterUvCoverage(width, height, coverage, null).Pad(artwork, project.UvPadding, protection);
            }
            bc3 = new(directory, slot, source, LiveryDds.PatchBc3(source.Bytes, mask, artwork), car);
            paint = [];
        }
        catch (Exception error) { errors.Add(error.Message); }
        return errors;
    }

    private static IEnumerable<IShape> LiveryPaintLeaves(Document document, LiveryProject project, LiveryVariant? variant) =>
        document.Layers.Where(layer => ArtworkLayerRoles.IncludesPaintLayer(document, project, layer, variant))
            .SelectMany(layer => layer.Shapes.SelectMany(shape => GroupHierarchy.VisibleLeaves(shape))
                .Where(shape => ArtworkLayerRoles.ForShape(document, layer, shape) == ArtworkLayerRole.Decoration));

    private static bool ProtectedZonesCovered(LiveryProject project, ImagePixels overlay)
    {
        var rgba = overlay.Rgba;
        var boxes = project.Zones.Where(z => z.Protected).Select(z => (
            Left: (int)Math.Floor(z.U * project.Width), Top: (int)Math.Floor(z.V * project.Height),
            Right: Math.Min(project.Width, (int)Math.Ceiling((z.U + z.Width) * project.Width)),
            Bottom: Math.Min(project.Height, (int)Math.Ceiling((z.V + z.Height) * project.Height))))
            .OrderBy(rect => rect.Left).ToArray();
        if (boxes.Length == 0) return true;
        var bottom = boxes.Max(rect => rect.Bottom);
        for (var y = boxes.Min(rect => rect.Top); y < bottom; y++)
        {
            var covered = 0;
            foreach (var rect in boxes)
            {
                if (y < rect.Top || y >= rect.Bottom) continue;
                for (var x = Math.Max(rect.Left, covered); x < rect.Right; x++)
                    if (rgba[(x + y * project.Width) * 4 + 3] != 255) return false;
                covered = Math.Max(covered, rect.Right);
            }
        }
        return true;
    }

    private static bool IsLiveryPageAligned(Document document, LiveryProject project) =>
        Math.Abs(document.PageBounds.MinX) < 1e-9 && Math.Abs(document.PageBounds.MinY) < 1e-9
        && Math.Abs(document.WidthMm - project.Width * 25.4 / ImagePixels.FallbackDpi) < 1e-8
        && Math.Abs(document.HeightMm - project.Height * 25.4 / ImagePixels.FallbackDpi) < 1e-8;

    internal byte[] CaptureLiveryPaint(Document document, LiveryProject project, ImagePixels? overlay, int width, int height,
        LiveryVariant? variant = null, bool preserveAlpha = false, Func<ILayer, IEnumerable<IShape>>? rootShapes = null,
        bool applyUvPadding = true, bool matchWorkingVisibility = false, Avalonia.PixelRect? previewArea = null,
        Func<IShape, DocumentAffine?>? previewTransform = null, RasterDraft? rasterDraft = null, Guid? previewLayer = null)
    {
        var scene = CapturePaintScene(document,project,variant,rootShapes,matchWorkingVisibility,previewTransform,rasterDraft,previewLayer);
        if (preserveAlpha && previewArea is {} region) return scene.ReadTextureBytes(width,height,region);
        var artwork = previewArea is { } area ? scene.ReadTexturePixels(width, height, area)
            : project.Game == "studio3d" ? scene.ReadTexturePixels(width, height, new Avalonia.PixelRect(0, 0, width, height))
            : LiveryTextures.ReadRenderedPng(scene.EncodeTexture(width, height));
        if (previewArea is { } patch)
        {
            if (preserveAlpha) return artwork.CopyRgba();
            if (overlay != null) overlay = LiveryTextures.TextureRegion(overlay, width, height, patch);
            return LiveryTextures.Composite(artwork, overlay, project.BaseColor, project.Levels);
        }
        if (applyUvPadding && project.UvPadding > 0 && GetUvCoverage(document, project, (width, height)) is { } coverage)
        {
            var padded = artwork.CopyRgba();
            coverage.Pad(padded, project.UvPadding, overlay);
            if (preserveAlpha) return padded;
            artwork = ImagePixels.TakeRgba(width, height, padded, 96, 96, ImageDpiOrigin.Fallback, ImageDpiOrigin.Fallback, ImageOrientation.Normal);
        }
        if (preserveAlpha) return artwork.CopyRgba();
        if (overlay != null && (overlay.Width != width || overlay.Height != height))
            overlay = LiveryTextures.Reduce(overlay, width, height);
        return LiveryTextures.Composite(artwork, overlay, project.BaseColor, project.Levels);
    }

    // Both the preview and its pointer hit must use the same substituted, fitted text.
    private static ITextShape ResolveVariantText(ITextShape source,LiveryVariant variant)
    {
        if(!LiveryToken.IsMatch(source.Content))return source;
        var text=(ITextShape)source.Clone();
        text.DocumentTransform=AffineGeometry.EffectiveTransform(source);
        text.Content=CrewIdentity.Expand(source.Content,variant);
        if(text is TextShape {NameFit:"Ajuster" or "Fixe",ReservedWidth:>0} fitted)
        {
            MeasureTextRenderBounds(fitted);
            var advance=fitted.PathVisualState?.AdvanceMm??fitted.Width;
            if(fitted.NameFit=="Ajuster"&&advance>fitted.ReservedWidth)
            {
                fitted.FontSize=Math.Max(TextShape.MinFontSize,fitted.FontSize*fitted.ReservedWidth/advance);
                MeasureTextRenderBounds(fitted);
            }
            if(fitted.PathBinding==null&&fitted.TextAlignment!=TextHorizontalAlignment.Center)
            {
                var shift=(fitted.ReservedWidth-fitted.Width)*(fitted.TextAlignment==TextHorizontalAlignment.Left?-.5:.5);
                var angle=fitted.RotationDegrees*Math.PI/180;
                fitted.Translate(shift*Math.Cos(angle),shift*Math.Sin(angle));
            }
        }
        return text;
    }

    private RasterExportScene CapturePaintScene(Document document, LiveryProject project, LiveryVariant? variant,
        Func<ILayer,IEnumerable<IShape>>? rootShapes, bool matchWorkingVisibility,
        Func<IShape,DocumentAffine?>? previewTransform = null, RasterDraft? rasterDraft = null, Guid? previewLayer = null)
    {
        // A hidden personal layer has not passed through the canvas since opening.
        // Resolve its text bounds before a clone computes its source group's pivot.
        if (variant != null)
        {
            foreach (var text in document.Layers.Where(l => variant.Owns(l.Id))
                .SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Nodes).OfType<ITextShape>())
                if (text.RenderBounds.VisualBounds == null) MeasureTextRenderBounds(text);
        }
        IShape RenderIdentity(IShape source)
        {
            if(variant==null)return source;
            if(source is ImageShape {CrewFlag:>0} flag)
            {
                var image=(ImageShape)flag.Clone();
                var pixels=CrewFlags.Pixels(CrewFlags.Member(variant,flag.CrewFlag));
                if(pixels==null)image.VisualStyle.Opacity=0;
                else
                {
                    image.SetEmbedded(pixels);
                    var ratio=(double)pixels.Width/pixels.Height;
                    if(Math.Abs(image.Width-image.Height*ratio)>.001)
                        image.Resize(Math.Min(image.Width,image.Height*ratio),Math.Min(image.Height,image.Width/ratio));
                }
                return image;
            }
            return source is ITextShape text ? ResolveVariantText(text,variant) : source;
        }
        var paintLayer = BasePaint.Pixels(document, project) != null ? project.Paint?.Layer : null;
        var saved=variant?.Composition?.Layers.ToDictionary(l=>l.Id);
        return RasterExportScene.Capture(document, RasterExportScope.Document, [], null, copy => CreateShapeControl(copy, RenderIdentity),
            effectOverride:saved==null?null:(layer,effect)=>saved.TryGetValue(layer.Id,out var state)
                ?effect with {Opacity=state.Opacity,Graphics=state.Graphics}:effect,
            includeLayer: layer => saved?.GetValueOrDefault(layer.Id)?.Visible!=false && (matchWorkingVisibility
                ? (!previewLayer.HasValue || layer.Id==previewLayer) && layer.IsVisible && !project.IsStudioChannel(layer.Id)
                    && (layer.Id == paintLayer || ArtworkLayerRoles.ForLayer(document, layer) == ArtworkLayerRole.Decoration)
                : (layer.Id == paintLayer && project.IsExportVisible(layer)) || ArtworkLayerRoles.IncludesPaintLayer(document, project, layer, variant)),
            respectLayerVisibility: false, rootShapes: rootShapes,
            includeShape: (layer, shape) => layer.Id == paintLayer || ArtworkLayerRoles.ForShape(document, layer, shape) == ArtworkLayerRole.Decoration,
            fillDraft: matchWorkingVisibility ? _fillDraft : null,appearance:variant?.Composition,
            firstLayer: paintLayer, previewTransform: previewTransform, rasterDraft: rasterDraft,
            variant: VariantProjection.Create(variant));
    }

    private static bool ContainsLiveryToken(IShape shape) => shape switch
    {
        ImageShape {CrewFlag:>0} => true,
        ITextShape text => LiveryToken.IsMatch(text.Content),
        LinkedCloneShape clone => GroupHierarchy.VisibleLeaves(clone.Materialize()).Any(ContainsLiveryToken),
        _ => false
    };

    private static ComboBox LiveryVariantChoice(LiveryProject project) => new()
    {
        ItemsSource = new[] { "Livrée maître" }.Concat(project.Variants.Select(v => v.LiveryName)).ToArray(),
        SelectedIndex = 0, IsVisible = project.Variants.Length != 0
    };

    private static LiveryVariant? SelectedLiveryVariant(LiveryProject project, ComboBox selector) =>
        selector.SelectedIndex > 0 && selector.SelectedIndex <= project.Variants.Length
            ? project.Variants[selector.SelectedIndex - 1] : null;

    private async void OnLiveryMaterials(object? sender, RoutedEventArgs e) => await EditLiveryMaterialsAsync();

    private async Task EditLiveryMaterialsAsync(bool guidedRepair = false)
    {
        if (DeliveryDocument is not Document { Livery: { } project } document)
        {
            await ShowMessage("Gabarit et matériaux", "Ouvrez ou créez une livrée avec un gabarit UV.");
            return;
        }
        var dialog = LiveryDialog("Gabarit et matériaux", out var body);
        body.Children.Add(LiveryLabel($"{project.Template} · {project.Width} × {project.Height} px"));
        var ams2Vehicle = project.Game == "ams2" ? Ams2Vehicle.Find(project.Vehicle) : null;
        string? verifiedTemplate = null;
        string? verifiedTemplateHash = null;
        ImagePixels? verifiedGuide = null;
        ImagePixels? verifiedRegions = null;
        ImagePixels? verifiedProtection = null;
        var baseColor = new CompactColorPickerControl { ColorHex = project.BaseColor };
        baseColor.SetCaption("Couleur de fond d’export");
        body.Children.Add(baseColor);
        var region = new LiveryTexturePicker(this, body, "Nouvelle carte de régions (PNG ou TGA)", allowTga: true);
        var overlay = new LiveryTexturePicker(this, body, "Nouvelle couche de protection (PNG)");
        var lmu = project.Game == "lmu";
        var showroom = new CheckBox { IsVisible = lmu, IsChecked = project.LmuShowroomFormat,
            Content = LiveryLabel("Format showroom LMU · peinture TGA 32 bits et régions 24 bits non compressées") };
        body.Children.Add(showroom);
        region.IsVisible = lmu;
        overlay.IsVisible = lmu;
        var levels = project.Levels ?? LiveryLevels.Neutral;
        var applyLevels = new CheckBox { Content = "Appliquer les niveaux RVB du gabarit à la décoration", IsChecked = project.Levels != null,
            IsVisible = lmu };
        body.Children.Add(applyLevels);
        static NumericUpDown Number(double value, decimal min, decimal max, decimal step = 1) =>
            new() { Value = (decimal)value, Minimum = min, Maximum = max, Increment = step, Width = 112 };
        var inBlack = Number(levels.InputBlack, 0, 254);
        var inWhite = Number(levels.InputWhite, 1, 255);
        var gamma = Number(levels.Gamma, .1m, 10m, .05m);
        var outBlack = Number(levels.OutputBlack, 0, 255);
        var outWhite = Number(levels.OutputWhite, 0, 255);
        var levelFields = LiveryRow(new StackPanel { Children = { LiveryLabel("Noir entrée"), inBlack } },
            new StackPanel { Children = { LiveryLabel("Blanc entrée"), inWhite } }, new StackPanel { Children = { LiveryLabel("Gamma"), gamma } },
            new StackPanel { Children = { LiveryLabel("Noir sortie"), outBlack } }, new StackPanel { Children = { LiveryLabel("Blanc sortie"), outWhite } });
        levelFields.IsVisible = lmu && applyLevels.IsChecked == true;
        applyLevels.IsCheckedChanged += (_, _) => levelFields.IsVisible = applyLevels.IsChecked == true;
        body.Children.Add(levelFields);
        var ready = new CheckBox
        {
            IsChecked = project.LevelsPrepared, IsEnabled = !guidedRepair,
            IsVisible = lmu || project.Game is "iracing" or "ams2" or "acr" or "ac" or "pmr",
            Content = LiveryLabel(project.Game switch
            {
                "lmu" => "Niveaux et protections du gabarit vérifiés. Le masque est exclu de la peinture.",
                "ams2" => $"J’utilise l’atlas BODY de la {WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle).Label}.",
                "acr" => "J’utilise le guide Body de la voiture Rally sélectionnée.",
                "ac" => "Le guide UV correspond à la voiture sélectionnée dans Assetto Corsa (2014).",
                "pmr" => "Le guide UV correspond au gabarit natif du véhicule PMR.",
                _ => "Le gabarit iRacing utilise une peinture RGB sans canal alpha."
            })
        };
        body.Children.Add(ready);
        var error = LiveryLabel("");
        if (guidedRepair || ams2Vehicle != null && (!project.LevelsPrepared || Ams2Vehicle.TemplateOwner(project.Template) != ams2Vehicle.AtlasOwner
            || ams2Vehicle.Package != null && project.OfficialTemplateHash != ams2Vehicle.OfficialPsdHash))
        {
            body.Children.Add(LiveryButton("Vérifier le gabarit associé…", async () =>
            {
                var files = new FilePickerFileType("Gabarit du véhicule PSD ou PNG") { Patterns = ["*.psd", "*.png"] };
                var picked = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Gabarit du véhicule", FileTypeFilter = [files] });
                if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
                dialog.IsEnabled = false;
                try
                {
                    var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
                    if (ams2Vehicle != null && Ams2Vehicle.TemplateOwner(path) != ams2Vehicle.AtlasOwner)
                        throw new InvalidDataException(WorkshopCatalog.Ams2TemplateConflict(vehicle, path)
                            ?? $"Choisissez le gabarit BODY Reiza de la {vehicle.Label}.");
                    var (guide, digest, officialLmu, prepared, proven) = await Task.Run(() =>
                    {
                        using var source = File.OpenRead(path);
                        var hash = ams2Vehicle?.OfficialPsdHash == null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
                        if (ams2Vehicle?.OfficialPsdHash != null && hash != ams2Vehicle.OfficialPsdHash)
                            throw new InvalidDataException($"Choisissez le PSD officiel Reiza de la {vehicle.Label}.");
                        if (WorkshopCatalog.KnownTemplateConflict(vehicle, path) is { } conflict)
                            throw new InvalidDataException(conflict);
                        var psd = Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase)
                            ? NativeWorkshopPsd.Prepare(vehicle, path, ams2Vehicle?.OfficialGuideScene) : null;
                        var image = LiveryTextures.ReadWorkshopGuide(psd?.Guide ?? path, project.Game == "ams2");
                        bool nativeLmu = lmu && psd?.TemplatePrepared == true && WorkshopCatalog.IsInstalledLmuTemplate(vehicle, path);
                        bool known = ams2Vehicle != null || nativeLmu ||
                            LiveryInstallationPreflight.IsVerifiedReference(vehicle, project, path, _workshopCatalog.Find(vehicle));
                        return (image, hash, nativeLmu, psd, known);
                    });
                    if (guide.ContentKey != project.GuideHash || (guide.Width,guide.Height) != (project.Width,project.Height))
                        throw new InvalidDataException($"Ce fichier ne correspond pas au guide intégré au projet de la {vehicle.Label}.");
                    verifiedGuide = guide;
                    verifiedTemplate = Path.GetFileName(path);
                    verifiedTemplateHash = digest;
                    if (officialLmu && prepared != null)
                    {
                        verifiedRegions = prepared.Regions == null ? null : await Task.Run(() => LiveryTextures.ReadReference(prepared.Regions));
                        verifiedProtection = prepared.Protection == null ? null : await Task.Run(() => LiveryTextures.ReadPng(prepared.Protection));
                        applyLevels.IsChecked = prepared.Levels != null;
                        if (prepared.Levels is { } nativeLevels)
                        {
                            inBlack.Value = nativeLevels.InputBlack; inWhite.Value = nativeLevels.InputWhite;
                            gamma.Value = (decimal)nativeLevels.Gamma; outBlack.Value = nativeLevels.OutputBlack; outWhite.Value = nativeLevels.OutputWhite;
                        }
                    }
                    ready.IsChecked = project.LevelsPrepared || proven;
                    error.Text = ready.IsChecked == true ? $"Guide intégré vérifié : {verifiedTemplate}" :
                        "Les pixels du guide correspondent. Utilisez une référence vérifiée du véhicule pour établir sa compatibilité.";
                }
                catch (Exception ex) { error.Text = ex.Message; }
                finally { dialog.IsEnabled = true; }
            }));
        }
        body.Children.Add(error);
        body.Children.Add(LiveryButton("Appliquer", async () =>
        {
            dialog.IsEnabled = false;
            try
            {
                var regionPath = region.Path;
                var overlayPath = overlay.Path;
                var pixels = await Task.Run(() => (Region: regionPath == null ? verifiedRegions : LiveryTextures.ReadReference(regionPath),
                    Overlay: overlayPath == null ? verifiedProtection : LiveryTextures.ReadPng(overlayPath)));
                if (new[] { pixels.Region, pixels.Overlay }.Any(p => p != null && (p.Width != project.Width || p.Height != project.Height)))
                    throw new InvalidDataException("Les textures doivent avoir les dimensions du guide UV.");
                var color = VectorColor.Parse(baseColor.ColorHex);
                if (color.A != 255) throw new InvalidDataException("Choisissez une couleur de fond opaque.");
                var updated = project with { Template = verifiedTemplate ?? project.Template,
                    OfficialTemplateHash = verifiedTemplateHash ?? project.OfficialTemplateHash,
                    LevelsPrepared = ready.IsChecked == true, BaseColor = color.ToHex(),
                    LmuShowroomFormat = lmu && showroom.IsChecked == true,
                    Levels = !lmu || applyLevels.IsChecked != true ? null : new((int)(inBlack.Value ?? 0), (int)(inWhite.Value ?? 255),
                        (double)(gamma.Value ?? 1), (int)(outBlack.Value ?? 0), (int)(outWhite.Value ?? 255)) };
                if (guidedRepair && (pixels.Region != null && pixels.Region.ContentKey != (verifiedRegions?.ContentKey ?? project.RegionHash) ||
                    pixels.Overlay != null && pixels.Overlay.ContentKey != (verifiedProtection?.ContentKey ?? project.ProtectedHash)))
                    throw new InvalidDataException("Les ressources choisies diffèrent de la référence vérifiée. Associez la source officielle ou utilisez le mode manuel.");
                var changes = new List<(ILayer Layer, ImageShape Image, IShape[] Before, bool New, bool WasLocked)>();
                if (verifiedGuide != null && LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash) == null)
                {
                    var layer = StageTechnicalLayer(document, project.GuideLayer, "Guide UV", true, verifiedGuide, changes, guidedRepair);
                    updated = updated with { GuideLayer = layer };
                }
                if (pixels.Region != null)
                {
                    var layer = StageTechnicalLayer(document, project.RegionLayer, "Régions matériaux", false, pixels.Region, changes, guidedRepair);
                    updated = updated with { RegionLayer = layer, RegionHash = pixels.Region.ContentKey };
                }
                if (pixels.Overlay != null)
                {
                    var layer = StageTechnicalLayer(document, project.ProtectedLayer, "Éléments protégés", true, pixels.Overlay, changes, guidedRepair);
                    updated = updated with { ProtectedLayer = layer, ProtectedHash = pixels.Overlay.ContentKey };
                }
                updated.Validate();
                if (updated != project || changes.Count > 0)
                {
                    void Edit(bool forward)
                    {
                        using var batch = document.DeferStateChanges();
                        foreach (var change in changes)
                        {
                            if (forward && change.New) document.AddLayer(change.Layer);
                            change.Layer.IsLocked = forward || change.WasLocked;
                            var contents = change.Layer.Shapes;
                            contents.Clear();
                            if (forward) contents.Add(change.Image);
                            else foreach (var shape in change.Before) contents.Add(shape);
                            if (!forward && change.New) document.RemoveLayer(change.Layer);
                        }
                        document.Livery = forward ? updated : project;
                    }
                    document.History.Push(new LiveryEdit("Gabarit et matériaux", () => Edit(true), () => Edit(false)));
                    RedrawShapes();
                }
                dialog.Close();
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { dialog.IsEnabled = true; }
        }));
        await dialog.ShowDialog(this);
    }

    private static Guid StageTechnicalLayer(Document document, Guid? id, string name, bool visible, ImagePixels pixels,
        List<(ILayer Layer, ImageShape Image, IShape[] Before, bool New, bool WasLocked)> changes, bool repairLock = false)
    {
        var layer = document.Layers.FirstOrDefault(layer => layer.Id == id);
        var image = new ImageShape(pixels, new Core.Point(document.PageBounds.CenterX, document.PageBounds.CenterY),
            id: repairLock && layer?.Shapes.FirstOrDefault() is ImageShape previous ? previous.Id : null, name: name)
            { IsLocked = true };
        var isNew = layer == null;
        layer ??= new Layer(name, id: repairLock ? id : null) { IsLocked = true, IsVisible = visible };
        if (!layer.IsLocked && !repairLock) throw new InvalidOperationException("Reverrouillez le calque technique avant son remplacement.");
        changes.Add((layer, image, layer.Shapes.ToArray(), isNew, layer.IsLocked));
        return layer.Id;
    }

    private sealed class LiveryEdit(string name, Action apply, Action revert) : Core.ICommand
    {
        public string Name => name;
        public void Execute() => apply();
        public void Undo() => revert();
    }
}
