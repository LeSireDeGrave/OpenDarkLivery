// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly Uri Ams2IdPicture = new("https://forum.reizastudios.com/attachments/livery-id-png.11382/");
    private static readonly Uri Ams2IdSource = new("https://forum.reizastudios.com/threads/new-custom-livery-system-ams2-v1-0-6-2.14468/");
    private static readonly Uri Ams2MarkedIdPicture = new("https://forum.reizastudios.com/attachments/unbenannt-1-jpg.18555/");
    private static readonly Uri Ams2SteamPicture = new("https://forum.reizastudios.com/attachments/liv-id-png.27678/");
    private static readonly HttpClient Ams2GuideImages = new(new HttpClientHandler { AllowAutoRedirect = false });

    private sealed record Ams2GuideTarget(string Root, string Build, string Destination, Ams2SlotCatalog.Slot Slot,
        LiveryProject? Project, Ams2SlotObservation? Observation);
    private sealed record Ams2GuideTransfer(Ams2GuideTarget Target, Ams2Overrides.Transfer Transfer, Bc3Export? Bc3 = null);

    private async Task<Ams2InstallProgress?> ShowAms2InstallationGuide(Document document, LiveryProject project,
        Automobilista2Profile profile, Ams2Vehicle car)
    {
        var source = project;
        project = LiveryGuideJournal.Ams2Target(document.OdlId, source);
        if (project != source)
        {
            car = Ams2Vehicle.OrecaGen1;
            profile = new(car);
        }
        var issues = new List<string>();
        profile.Check(project, null, null, issues);
        if (profile.Car != car || issues.Count != 0)
            throw new InvalidDataException(issues.FirstOrDefault() ?? "Vérifiez le véhicule et la variante AMS2.");
        return await ShowAms2Premium(document, source, project, profile, car, null, null, null, null, false);
    }

    private async Task<Ams2InstallProgress?> ShowAms2Premium(Document? document, LiveryProject? source, LiveryProject? project,
        Automobilista2Profile profile, Ams2Vehicle car, Ams2ReceivedLivery? package, Ams2ReceivedLivery.Selection? received,
        Ams2Page? existing, Task<bool>? showing, bool manual)
    {
        string Category() => received?.Category ?? project!.VehicleClass;
        string Vehicle() => car == Ams2Vehicle.Oreca ? "Oreca 07 · LMP2 IMSA" : $"{car.Name} · {Category()}";
        string? Artwork() => received?.Digest ?? Ams2ArtworkKey(document!);
        var page = existing ?? new Ams2Page(this, Vehicle());
        page.Vehicle.Text = "Automobilista 2  ·  " + Vehicle();
        var dialog = page.Dialog;
        var (content, notice, stepStatus) = (page.Content, page.Notice, page.Status);
        var (back, next, close) = (page.Back, page.Next, page.Close);
        Action? disposeCapture = null;
        string? texture = null;
        string? verifiedXml = null;
        string? verifiedBuild = null;
        string? preparedArtwork = null;
        string? preparedVariant = null;
        bool restore = false;
        Ams2InstallProgress state;
        try { state = received?.Read() ?? LiveryGuideJournal.ReadAms2Install(document!.OdlId, project!); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            state = new();
            notice.Text = "Reprise indisponible. " + error.Message;
        }
        var previous = state;
        var selectedRoot = _ams2Root ?? state.Root ?? profile.DetectRoot();
        var sameTarget = !state.CatalogueBatch && state.CatalogueChoice == null
            && SameAms2Root(selectedRoot, state.Root)
            && (project?.Ams2Slot == null || project.Ams2Slot == state.Slot && project.Ams2ObservedSlot == state.Observation);
        var lostVariant = state.Variant != null && (project == null || !project.Variants.Any(v => v.Name == state.Variant));
        if (!sameTarget || lostVariant)
            state = new(Root: selectedRoot, Slot: project?.Ams2Slot, Observation: project?.Ams2ObservedSlot,
                Variant: lostVariant ? null : state.Variant);
        if (lostVariant) notice.Text = "La variante enregistrée n’existe plus. Vérifiez la livrée à installer.";
        var resume = state.Backup != null && state.Step is Ams2InstallStep.View or Ams2InstallStep.Thumbnail;
        state = state with { Step = Ams2InstallStep.Slot, ManualSlot = false };

        var busy = false;
        var live = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        Bitmap? illustration = null;
        var catalogueThumbnails = new List<Bitmap>();
        Ams2LiveryCatalogue.Catalogue? catalogue = null;
        var catalogueNotice = "";
        Ams2GameLiveries.Destination? confirmation = null;
        Ams2LiveryCatalogue.Game? selectionGame = null;
        Ams2GuideTransfer? pending = null;
        Control? closeGame = null;
        Func<Task>? advance = null;
        var chooseAgain = package != null && (package.Choices.Count > 1 || !package.Choices[0].Identified);
        var choosing = false;
        var editCopy = false;
        if (received != null) page.Manual = async () => await Run(() =>
        {
            if (choosing) { manual = !manual; next.Content = manual ? "Continuer en manuel" : "Continuer"; return Task.CompletedTask; }
            confirmation = null;
            restore = false;
            state = state with { ManualSlot = true };
            return Go(state.Root == null ? Ams2InstallStep.Detect : Ams2InstallStep.Slot);
        });
        back.Click += async (_, _) => await Run(async () =>
        {
            if (chooseAgain && state.Step == Ams2InstallStep.Slot && !state.ManualSlot && disposeCapture == null)
            {
                choosing = true;
                manual = false;
                DropThumbnails();
                var fields = ReceivedFields(page, package!, received);
                advance = async () =>
                {
                    received = fields();
                    choosing = false;
                    car = received.Car;
                    profile = new(car);
                    page.Vehicle.Text = "Automobilista 2  ·  " + Vehicle();
                    previous = received.Read();
                    state = new(Root: state.Root ?? profile.DetectRoot(), ManualSlot: manual);
                    catalogue = null;
                    await Go(state.Root == null ? Ams2InstallStep.Detect : Ams2InstallStep.Slot);
                };
                return;
            }
            if (restore || state.Step == Ams2InstallStep.Thumbnail)
            {
                restore = false;
                await Go(Ams2InstallStep.View);
            }
            else
            {
                confirmation = null;
                state = state with { ManualSlot = false };
                await Go(Ams2InstallStep.Slot);
            }
        });
        next.Click += async (_, _) => { if (advance != null) await Run(advance); };
        timer.Tick += (_, _) => RefreshTransfer();
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Closed += (_, _) => { live = false; timer.Stop(); disposeCapture?.Invoke(); illustration?.Dispose(); DropThumbnails(); };
        if (showing == null) dialog.Opened += async (_, _) => await OpenStep();
        else await OpenStep();
        var useManual = await (showing ?? dialog.ShowDialog<bool>(this));
        if (editCopy) await EditReceivedCopy(received!.Item);
        return useManual ? state : null;

        void Save(Ams2InstallProgress value)
        {
            state = value;
            if (value.Backup == null && previous.Backup != null) return;
            if (received != null)
            {
                try { received.Save(value); }
                catch (Exception error) when (IsTargetError(error)) { notice.Text = "Reprise indisponible. " + error.Message; }
                return;
            }
            var warning = SaveAms2Progress(document!, project!, value);
            if (warning.Length != 0) notice.Text = warning.Trim();
        }

        async Task Run(Func<Task> work)
        {
            if (busy || !live) return;
            busy = true;
            page.Actions.IsEnabled = content.IsEnabled = false;
            notice.Text = "";
            try { await work(); }
            catch (Exception error)
            {
                if (state.Step == Ams2InstallStep.Install)
                {
                    timer.Stop();
                    pending = null;
                    content.Children.Clear();
                    Text("Revenez au choix de la livrée pour vérifier la cible.");
                }
                notice.Text = error.Message;
            }
            finally
            {
                busy = false;
                page.Actions.IsEnabled = content.IsEnabled = true;
                RefreshTransfer();
                page.Fit();
            }
        }

        async Task Go(Ams2InstallStep step)
        {
            pending = null;
            notice.Text = "";
            state = state with { Step = step };
            Render();
            if (step == Ams2InstallStep.Install) await PrepareInstall();
        }

        async Task OpenStep()
        {
            var warning = notice.Text;
            await Run(async () =>
            {
                notice.Text = warning;
                try { Root(); }
                catch (Exception error) when (IsTargetError(error))
                {
                    state = state with { Step = Ams2InstallStep.Detect };
                    Render();
                    return;
                }
                if (!manual && received == null && project != null && state.Slot.HasValue &&
                    GuidedInstallationPolicy.HasDefiniteVariant(project, state.Variant ?? (previous.Artwork != null ? "" : null)))
                {
                    bool verified;
                    try { _ = Target(); verified = true; }
                    catch (Exception error) when (IsTargetError(error)) { verified = false; notice.Text = error.Message; }
                    if (verified)
                    {
                        await Go(Ams2InstallStep.Install);
                        return;
                    }
                }
                ReadCatalogue();
                if (catalogue == null && Ams2LiveryCatalogue.Supports(car)
                    && WorkshopCatalog.SteamInstallation("ams2") is { Root: var steamRoot }
                    && SameAms2Root(steamRoot, Root())
                    && WorkshopCatalog.Ams2DedicatedServer() != null)
                    await RefreshCatalogue(community: false);
                if (manual) state = state with { ManualSlot = true };
                if (resume && !manual && received == null)
                {
                    bool current;
                    try
                    {
                        var target = Target();
                        current = await RunLiveryIo(() => ReceiptMatches(target));
                    }
                    catch (Exception error) when (IsTargetError(error)) { current = false; }
                    if (current)
                    {
                        await Go(Ams2InstallStep.Install);
                        return;
                    }
                    state = state with { Step = Ams2InstallStep.Slot, Backup = null, ThumbnailBackup = null, ThumbnailSource = null };
                    notice.Text = "La cible ou les fichiers ont changé. Confirmez à nouveau la livrée.";
                }
                Render();
            });
        }

        void Render()
        {
            disposeCapture?.Invoke();
            disposeCapture = null;
            content.Children.Clear();
            DropThumbnails();
            closeGame = null;
            illustration?.Dispose();
            illustration = null;
            page.Scroll.Offset = default;
            advance = null;
            next.Content = "Continuer";
            next.IsVisible = next.IsEnabled = true;
            close.Content = state.Step == Ams2InstallStep.View && !restore ? "Fermer" : "Annuler";
            back.IsVisible = state.Step is not (Ams2InstallStep.Detect or Ams2InstallStep.Slot) || state.ManualSlot || chooseAgain && state.Step == Ams2InstallStep.Slot;
            stepStatus.Text = "";
            timer.Stop();
            page.Step(state.Step < Ams2InstallStep.Install ? 0 : state.Step == Ams2InstallStep.Install ? 1 : 2);
            switch (state.Step)
            {
                case Ams2InstallStep.Detect:
                    content.Children.Add(WorkshopHeading("Trouver Automobilista 2", 18));
                    Detect();
                    break;
                case Ams2InstallStep.Launch:
                    LaunchOptions();
                    advance = () => Go(Ams2InstallStep.Locate);
                    break;
                case Ams2InstallStep.Locate:
                    Locate();
                    next.Content = "Saisir l’identifiant";
                    next.IsVisible = car.AcceptObservedSlots;
                    advance = () => Go(Ams2InstallStep.Slot);
                    break;
                case Ams2InstallStep.Slot:
                    if (state.ManualSlot) ShowManualSlots(Root());
                    else Slot();
                    break;
                case Ams2InstallStep.Install:
                    content.Children.Add(WorkshopHeading("Installer ma livrée", 18));
                    Text("Vérification de la texture et de la destination…");
                    next.Content = "Installer ma livrée";
                    next.IsEnabled = false;
                    advance = Install;
                    break;
                case Ams2InstallStep.View:
                    View();
                    break;
                case Ams2InstallStep.Thumbnail:
                    Text("Choisissez une capture de profil prise dans le showroom. ODL l’adaptera au format AMS2.");
                    next.Content = "Choisir une capture…";
                    advance = PickThumbnail;
                    if (state.ThumbnailSource != null) Action("Reprendre la capture enregistrée", () => PreviewThumbnail(state.ThumbnailSource));
                    break;
            }
            page.Fit();
        }

        void View()
        {
            var target = Target();
            if (restore)
            {
                var preview = state.ThumbnailBackup != null;
                content.Children.Add(WorkshopHeading(preview ? "Restaurer la miniature précédente ?" : "Restaurer la livrée précédente ?", 18));
                Text($"La dernière sauvegarde du slot {target.Slot.Id} remplacera les fichiers actuels.");
                next.Content = "Restaurer";
                advance = async () =>
                {
                    var path = state.ThumbnailBackup ?? state.Backup!;
                    VerifyInstalled(target);
                    await RunLiveryIo(() =>
                    {
                        Ams2SlotCatalog.EnsureGameClosed();
                        return LiveryDelivery.RestoreAny(target.Destination, path, preview
                            ? [Ams2Overrides.PreviewInstallationNames(target.Slot.Id, car)]
                            : Ams2Overrides.RestorationSets(target.Slot.Id, car));
                    });
                    restore = false;
                    if (preview)
                    {
                        Save(state with { ThumbnailBackup = null });
                        previous = state;
                    }
                    else
                    {
                        previous = new();
                        Save(state with { Step = Ams2InstallStep.Slot, Backup = null, ThumbnailSource = null });
                    }
                    Render();
                    notice.Text = preview ? "Miniature restaurée." : "Livrée précédente restaurée.";
                };
                timer.Start();
                return;
            }
            content.Children.Add(Ams2Page.Line("ok", WorkshopHeading("Fichiers installés", 18)));
            content.Children.Add(DeliveryDestination(target.Destination));
            back.IsVisible = false;
            Text($"Dans AMS2, choisissez « {target.Slot.Name} » (slot {target.Slot.Id}) et vérifiez le rendu dans le showroom.");
            if (received != null) Text("Livrée reçue · " + received.Item.Name);
            if (state.Variant != null) Text("Variante · " + state.Variant);
            next.Content = "Voir ma voiture dans AMS2";
            advance = async () =>
            {
                VerifyInstalled(target);
                if (Ams2SlotCatalog.IsGameRunning()) notice.Text = "AMS2 est déjà ouvert. Revenez au jeu pour vérifier la voiture.";
                else await Launch(false);
            };
            if (received != null)
                content.Children.Add(Ams2Page.Option("image", "Modifier dans ODL", "Ouvrir une copie indépendante dans l’atelier.",
                    () => { editCopy = true; dialog.Close(false); }));
            content.Children.Add(Ams2Page.Option("image", "Ajouter une miniature (facultatif)", "Utiliser une capture du showroom.",
                async () => await Run(() => Go(Ams2InstallStep.Thumbnail))));
            if (state.Backup != null || state.ThumbnailBackup != null)
                content.Children.Add(Ams2Page.Option("restore", state.ThumbnailBackup == null ? "Restaurer la livrée précédente" : "Restaurer la miniature précédente",
                    "Revenir à la dernière sauvegarde après confirmation.", async () => await Run(() =>
                    {
                        VerifyInstalled(target);
                        restore = true;
                        Render();
                        return Task.CompletedTask;
                    })));
            Details($"Build Steam · {target.Build}\n{target.Destination}" + (state.Backup == null ? "" : $"\nSauvegarde · {state.Backup}") + $"\n{state.ThumbnailBackup}");
        }

        void Details(string description) => page.Details(LiveryLabel(description.Trim()));

        void Text(string text) => content.Children.Add(LiveryLabel(text));
        void DropThumbnails()
        {
            foreach (var thumbnail in catalogueThumbnails) thumbnail.Dispose();
            catalogueThumbnails.Clear();
        }
        void Action(string caption, Func<Task> command) =>
            content.Children.Add(LiveryButton(caption, async () => await Run(command)));

        LiveryVariant? Variant() => project?.Variants.FirstOrDefault(item => item.Name == state.Variant);
        string? ReadKey()
        {
            try { return LiveryGuideJournal.Key(document!); }
            catch (InvalidDataException) { return null; }
        }
        string Root()
        {
            var root = state.Root ?? throw new IOException("Choisissez le dossier Automobilista 2.");
            if (Ams2SlotCatalog.CheckInstallation(root, car).Build.Length == 0)
                throw new IOException("Build Steam AMS2 introuvable.");
            return root;
        }
        LiveryProject? Selected() => project == null ? null : project with { Ams2Slot = state.Slot, Ams2ObservedSlot = state.Observation };
        Ams2GuideTarget Target()
        {
            var root = Root();
            var selected = Selected();
            if (state.Observation is { } observation
                && (observation.Vehicle != car.Id || observation.Slot != state.Slot || observation.Build != Ams2SlotCatalog.ReadBuild(root)))
                throw new IOException("Le véhicule, la version du jeu ou le slot a changé. Vérifiez la livrée à remplacer.");
            var slot = Ams2SlotCatalog.Read(root, car, state.Observation).FirstOrDefault(item => item.Id == state.Slot)
                ?? throw new IOException("Confirmez un identifiant valide pour ce véhicule et ce build.");
            Ams2GameLiveries.EnsureVerifiedForWrite(root, car, slot.Id);
            var active = Ams2Overrides.ReadCustomSlots(Automobilista2Profile.OverrideDirectory(root, car), car).GetValueOrDefault(slot.Id);
            var row = Ams2GameLiveries.Read(root, car).FirstOrDefault(item => item.Id == slot.Id);
            slot = new(slot.Id, active ?? (row?.SeenOverride == null ? row?.Name : null) ?? "Livrée vérifiée dans AMS2");
            return new(root, Ams2SlotCatalog.ReadBuild(root), selected == null
                ? Automobilista2Profile.OverrideDirectory(root, car) : profile.Destination(root, selected), slot, selected, state.Observation);
        }

        void ReadCatalogue()
        {
            catalogueNotice = "";
            try { catalogue = Ams2LiveryCatalogue.Read(Root(), car); }
            catch (Exception error) when (IsTargetError(error))
            {
                catalogue = null;
                catalogueNotice = "Le catalogue enregistré est indisponible. Actualisez la liste.";
            }
        }

        async Task RefreshCatalogue(bool community)
        {
            catalogueNotice = "";
            try
            {
                var refreshed = await Ams2LiveryCatalogue.Refresh(Root(), car, community);
                if (refreshed != null) catalogue = refreshed;
                else catalogueNotice = community ? "La référence ne contient pas cette variante."
                    : "Aucun catalogue de cette variante n’a été obtenu du serveur dédié installé.";
            }
            catch (Exception error) when (IsTargetError(error) || error is HttpRequestException
                or System.ComponentModel.Win32Exception or System.Net.Sockets.SocketException)
            {
                catalogueNotice = "Impossible d’actualiser les livrées. " + error.Message;
            }
        }

        void Detect()
        {
            var status = LiveryLabel("");
            content.Children.Add(status);
            void VerifyRoot()
            {
                try { var root = Root(); status.Text = "Automobilista 2 détecté."; Details(root); next.IsEnabled = true; }
                catch (Exception error) { status.Text = error.Message; next.IsEnabled = false; }
            }
            Action("Choisir le dossier du jeu…", async () =>
            {
                if (await PickLiveryDirectory(dialog, "Dossier Automobilista 2", state.Root) is { } root)
                {
                    catalogue = null;
                    Save(state with { Root = root, Slot = null, Observation = null, Number = null, Backup = null,
                        ThumbnailSource = null, ThumbnailBackup = null, CatalogueChoice = null, ManualSlot = false });
                    VerifyRoot();
                }
            });
            VerifyRoot();
            advance = () => { ReadCatalogue(); state = state with { ManualSlot = state.ManualSlot || manual }; return Go(Ams2InstallStep.Slot); };
        }

        void LaunchOptions()
        {
            Text("ODL peut demander à Steam de lancer AMS2 avec les identifiants pour cette session. Si AMS2 est déjà ouvert, quittez-le avant de le relancer.");
            Action("Lancer AMS2 avec les identifiants", async () =>
            {
                await Launch(true);
                await Go(Ams2InstallStep.Locate);
            });
            Action($"Copier {WorkshopCatalog.Ams2ShowLiveryIds}", async () =>
            {
                var clipboard = dialog.Clipboard ?? throw new IOException("Presse-papiers indisponible.");
                await clipboard.SetTextAsync(WorkshopCatalog.Ams2ShowLiveryIds);
                notice.Text = "Option copiée.";
            });
            Text("Dans Steam, ouvrez Propriétés → Général → Options de lancement pour AMS2. Collez l’option en conservant les autres, puis lancez le jeu. Retirez-la après le relevé.");
            Picture("Voir où coller l’option dans Steam", "Propriétés Steam d’AMS2, champ Options de lancement",
                Ams2SteamPicture, 41956, "43510748C8CEBE9EDD796623F99F22839560F786000F88F72CE0A02B65A05262");
            Text("Capture des propriétés Steam publiée par THK84 sur le forum Reiza.");
            next.Content = "Continuer sans relancer";
        }

        Task Launch(bool showIds)
        {
            var selected = Root();
            var detected = WorkshopCatalog.SteamInstallation("ams2")?.Root;
            if (detected == null || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(detected)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected)), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Steam ouvrirait une autre installation. Lancez votre jeu depuis Steam ou choisissez l’installation détectée.");
            WorkshopCatalog.LaunchSteamGame("ams2", showIds);
            notice.Text = "Lancement demandé à Steam.";
            return Task.CompletedTask;
        }

        void Locate()
        {
            Text($"Dans la sélection des véhicules, ouvrez la catégorie {Category()}, choisissez {car.Name}, puis affichez ses livrées.");
            Text("Sur la vignette choisie, relevez le nombre qui suit « ID ». Le numéro peint sur la voiture peut être différent.");
            Action("Importer une capture du sélecteur…", ImportSelectorCapture);
            var picture = Picture("Afficher la capture du sélecteur AMS2", "Capture AMS2, identifiant ID à droite de chaque vignette",
                Ams2IdPicture, 1039419, "864F07FA81AEBE77944CB338982DA6F73034F28232F251C71E45541F0663FADD");
            PictureAction(picture, "Afficher l’exemple avec une flèche", "Capture AMS2 avec une flèche pointant vers un identifiant de vignette",
                Ams2MarkedIdPicture, 575381, "9750523BD0472C786980787000074221C84D6E6FF94D9AB5CF73EE5E79ED6775");
            Text("Ces exemples montrent d’autres voitures. Relevez l’identifiant de votre modèle. Captures publiées par TekNeil et deadly sur le forum Reiza.");
            Action("Ouvrir la capture d’origine ↗", async () =>
            {
                if (!await dialog.Launcher.LaunchUriAsync(Ams2IdPicture)) throw new IOException("Impossible d’ouvrir la capture.");
            });
            Action("Consulter la discussion Reiza ↗", async () =>
            {
                if (!await dialog.Launcher.LaunchUriAsync(Ams2IdSource)) throw new IOException("Impossible d’ouvrir la source.");
            });
        }

        Task ImportSelectorCapture()
        {
            content.Children.Clear();
            page.Details(null);
            DropThumbnails();
            page.Scroll.Offset = default;
            back.IsVisible = true;
            next.IsVisible = true;
            next.Content = "Enregistrer les livrées";
            advance = null;
            disposeCapture = AddAms2Capture(dialog, content, Root(), car, Category(), next, () =>
            {
                confirmation = null;
                state = state with { ManualSlot = false, Step = Ams2InstallStep.Slot };
                Render();
            }, page.Fit);
            return Task.CompletedTask;
        }

        Image Picture(string caption, string alternative, Uri uri, int length, string hash)
        {
            var picture = new Image { MaxHeight = 260, Stretch = Stretch.Uniform };
            content.Children.Add(picture);
            PictureAction(picture, caption, alternative, uri, length, hash);
            return picture;
        }

        void PictureAction(Image picture, string caption, string alternative, Uri uri, int length, string hash)
        {
            Action(caption, async () =>
            {
                var data = await LoadAms2GuidePicture(uri, length, hash);
                using var input = new MemoryStream(data, writable: false);
                picture.Source = null;
                illustration?.Dispose();
                illustration = Bitmap.DecodeToWidth(input, 1000);
                AutomationProperties.SetName(picture, alternative);
                picture.Source = illustration;
            });
        }

        void Slot()
        {
            var root = Root();
            var directory = Automobilista2Profile.OverrideDirectory(root, car);
            var custom = Ams2Overrides.ReadCustomSlots(directory, car);
            var rows = Ams2GameLiveries.VerifiedRows(root, car, state.Observation, previous.Observation, project?.Ams2ObservedSlot);
            content.Children.Add(WorkshopHeading("Choisissez la livrée à remplacer", 18));
            if (received != null)
            {
                if (received.Item.Preview is { } preview)
                {
                    using var png = new MemoryStream(Ams2Preview.PreviewPng(preview), false);
                    illustration = Bitmap.DecodeToWidth(png, 240);
                    content.Children.Add(Ams2Page.Line("image", LiveryLabel("Livrée reçue · " + received.Item.Name), illustration));
                }
                else Text("Livrée reçue · " + received.Item.Name);
            }
            if (project != null && project.Variants.Length != 0)
            {
                var choice = LiveryVariantChoice(project);
                choice.SelectedIndex = Array.FindIndex(project.Variants, item => item.Name == state.Variant) + 1;
                AutomationProperties.SetName(choice, "Variante de ma création");
                ToolTip.SetTip(choice, "Variante de votre création à installer sur la livrée choisie.");
                choice.SelectionChanged += (_, _) =>
                {
                    state = state with { Variant = SelectedLiveryVariant(project, choice)?.Name, Backup = null, ThumbnailBackup = null, ThumbnailSource = null };
                };
                content.Children.Add(choice);
            }
            if (!car.AcceptObservedSlots)
            {
                var known = Ams2SlotCatalog.Read(root, car).Select(slot => slot.Id).ToHashSet();
                rows = rows.Where(row => known.Contains(row.Id))
                    .Concat(known.Except(rows.Select(row => row.Id)).Select(id =>
                        new Ams2GameLiveries.Row(id, null, null, null, "Identifiant vérifié"))).OrderBy(row => row.Id).ToArray();
            }

            var game = Ams2LiveryCatalogue.ReadGame(root);
            if (catalogue?.Game != game || catalogue.Variant != car.Id) ReadCatalogue();
            var destinations = Ams2GameLiveries.Destinations(rows, catalogue?.Entries ?? [], custom);
            var previews = Ams2Overrides.ReadCustomPreviews(directory, car);
            Button? selection = null;
            var cards = new Grid { RowSpacing = 8, ColumnSpacing = 8 };
            content.Children.Add(cards);
            void Columns(double width)
            {
                var count = destinations.Count >= 4 && width >= 640 ? 2 : 1;
                if (cards.ColumnDefinitions.Count == count) return;
                cards.ColumnDefinitions = new(count == 1 ? "*" : "*,*");
                cards.RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", (destinations.Count + count - 1) / count)));
                for (int i = 0; i < cards.Children.Count; i++)
                {
                    Grid.SetColumn(cards.Children[i], i % count);
                    Grid.SetRow(cards.Children[i], i / count);
                }
            }
            next.IsEnabled = false;
            foreach (var destination in destinations)
            {
                var row = destination.Observation;
                var slot = destination.Slot;
                var original = destination.Active != null && row is { SeenOverride: null, Thumbnail: not null }
                    && slot.HasValue && !previews.ContainsKey(slot.Value);
                var subtitle = destination.Active != null ? "Personnalisée · " : "";
                subtitle += row != null ? "ID vérifié" : "ID en jeu à confirmer pour cette version";
                if (row?.RaceNumber is { Length: > 0 } number && destination.Active != null) subtitle += $" · N° {number}";
                if (slot != null) subtitle += $" · Slot {slot}";
                if (original) subtitle += "\nVignette d’origine";
                var card = Ams2Page.Card(destination.Title, subtitle, row?.Evidence ?? "Confirmez l’identifiant affiché dans AMS2.",
                    slot is { } id ? CatalogueThumbnail(row, id, original ? null : destination.Active, previews) : null);
                card.Name = slot != null ? "Ams2Slot" + slot : "Ams2Candidate" + destination.Candidate!.Id;
                card.Click += (_, _) => Select();
                cards.Children.Add(card);
                if (slot != null && state.Slot == slot || destinations.Count == 1 && state.Slot == null) Select();

                void Select()
                {
                    if (selection != null) Ams2Page.Select(selection, false);
                    selection = card;
                    if (state.Slot != slot || row == null)
                        state = state with { Slot = row == null ? null : slot, Observation = null, Backup = null,
                            ThumbnailBackup = null, ThumbnailSource = null };
                    Ams2Page.Select(card, true);
                    next.IsEnabled = true;
                    advance = () =>
                    {
                        if (game != Ams2LiveryCatalogue.ReadGame(root)) throw new IOException("La version d’AMS2 a changé.");
                        if (row != null) return SelectVerifiedSlot(root, row.Id);
                        confirmation = destination;
                        selectionGame = game;
                        state = state with { ManualSlot = true };
                        return Go(Ams2InstallStep.Slot);
                    };
                }
            }
            cards.IsVisible = destinations.Count > 0;
            if (destinations.Count > 0)
            {
                Columns(dialog.Width - 44);
                cards.SizeChanged += (_, _) => Columns(cards.Bounds.Width);
            }
            var add = Ams2Page.Card("Ajouter les livrées du jeu", "Récupérer les vignettes depuis une capture AMS2.",
                "Ouvrir ou coller une capture du sélecteur avec les identifiants visibles.", null, add: true);
            add.Click += async (_, _) => await Run(ImportSelectorCapture);
            content.Children.Add(add);
            if (destinations.Count == 0)
            {
                next.Content = "Ajouter une capture";
                next.IsEnabled = true;
                advance = ImportSelectorCapture;
                content.Children.Remove(add);
                Text("Ajoutez une capture du sélecteur AMS2 avec les identifiants visibles pour retrouver les livrées de cette voiture.");
            }
            if (car.AcceptObservedSlots)
                content.Children.Add(Ams2Page.Link("Je connais l’identifiant", "Saisir le numéro après ID, pas le numéro de course.",
                    async () => await Run(() =>
                    {
                        state = state with { ManualSlot = true };
                        return Go(Ams2InstallStep.Slot);
                    })));
            if (Ams2LiveryCatalogue.Supports(car))
            {
                var details = new StackPanel { Spacing = 6 };
                var reference = LiveryLabel("");
                details.Children.Add(LiveryLabel("Les données du serveur sont une référence de comparaison. Seuls les relevés du jeu donnent accès à l’installation."));
                details.Children.Add(LiveryButton("Consulter la référence du serveur", async () => await Run(async () =>
                {
                    ReadCatalogue();
                    if (catalogue?.Server == null) await RefreshCatalogue(community: false);
                    Render();
                })));
                details.Children.Add(LiveryButton("Consulter la référence communautaire", async () => await Run(async () =>
                {
                    await RefreshCatalogue(community: true);
                    Render();
                })));
                details.Children.Add(reference);
                page.Details(details);
                ShowReference();

                void ShowReference()
                {
                    var lines = catalogue?.Entries.Select(entry => $"ID serveur {entry.Id} · {entry.Name}") ?? [];
                    var origin = catalogue?.Server is { } server ? $"Serveur dédié · build Steam {server.SteamBuild}"
                        : catalogue == null ? "" : "Référence communautaire";
                    reference.Text = string.Join("\n", new[] { catalogueNotice, origin }.Concat(lines).Where(line => line.Length != 0));
                }
            }
        }

        Bitmap? CatalogueThumbnail(Ams2GameLiveries.Row? row, int slot, string? active, IReadOnlyDictionary<int, string> previews)
        {
            try
            {
                byte[]? png = null;
                if (previews.TryGetValue(slot, out var path))
                {
                    try { png = Ams2Preview.ReadCard(path); }
                    catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { }
                }
                if (png == null && row != null && active == row.SeenOverride) png = Ams2GameLiveries.ReadThumbnail(row);
                if (png == null) return null;
                using var input = new MemoryStream(png, writable: false);
                var preview = Bitmap.DecodeToWidth(input, 240);
                catalogueThumbnails.Add(preview);
                return preview;
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { return null; }
        }

        Task SelectVerifiedSlot(string root, int id)
        {
            var observation = Ams2GameLiveries.SelectVerified(root, car, id,
                state.Observation, previous.Observation, project?.Ams2ObservedSlot);
            var useReceipt = previous.Slot == id && previous.Observation == observation
                && previous.Variant == state.Variant && SameAms2Root(previous.Root, root) && previous.CatalogueChoice == null && !previous.CatalogueBatch;
            state = state with { Slot = id, Observation = observation, CatalogueChoice = null, Number = null,
                Backup = useReceipt ? previous.Backup : null, ThumbnailSource = null,
                ThumbnailBackup = useReceipt ? previous.ThumbnailBackup : null, ManualSlot = false };
            return Go(Ams2InstallStep.Install);
        }

        void ShowManualSlots(string root)
        {
            if (received != null)
                Action("Choisir le dossier du jeu…", () => { confirmation = null; return Go(Ams2InstallStep.Detect); });
            if (confirmation != null)
            {
                content.Children.Add(WorkshopHeading(confirmation.Title, 18));
                if(document?.Finishes!=null)content.Children.Add(LiveryLabel(FinishNotice("ams2")));
                Action("Vérifier sur une capture du jeu", ImportSelectorCapture);
            }
            Text($"Ouvrez le sélecteur de livrées de la {car.Name} avec -showLiveryIDs. "
                + "Relevez le nombre après « ID » sur la livrée choisie. Le numéro de course et l’ID serveur ne suffisent pas.");
            var field = LiveryField(content, "Identifiant affiché dans AMS2", "");
            field.MaxLength = 10;
            next.IsEnabled = false;
            field.TextChanged += (_, _) => next.IsEnabled =
                int.TryParse(field.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                && (confirmation?.Slot == null || confirmation.Slot == value);
            if (confirmation?.Slot is int expected)
                Text($"Vérifiez que le sélecteur affiche bien ID {expected} pour cette livrée. Sinon, revenez à la liste.");
            AutomationProperties.SetName(field, "Identifiant affiché dans AMS2");
            Action("Comment afficher les identifiants ?", () => Go(Ams2InstallStep.Launch));
            next.Content = "Continuer";
            advance = () =>
            {
                if (!int.TryParse(field.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    throw new IOException("Saisissez le nombre entier affiché après « ID » dans AMS2.");
                if (confirmation != null)
                {
                    Ams2GameLiveries.Confirm(root, car, selectionGame!, confirmation, id);
                    confirmation = null;
                    return SelectVerifiedSlot(root, id);
                }
                if (!car.AcceptObservedSlots)
                {
                    if (!Ams2SlotCatalog.Read(root, car).Any(s => s.Id == id))
                        throw new IOException("Identifiant non vérifié pour ce véhicule.");
                    return SelectVerifiedSlot(root, id);
                }
                var observation = Ams2SlotCatalog.Observe(root, car, id);
                Ams2GameLiveries.RecordManual(root, car, observation);
                return SelectVerifiedSlot(root, id);
            };
        }

        async Task PrepareInstall()
        {
            pending = null;
            var target = Target();
            preparedArtwork = Artwork();
            preparedVariant = state.Variant;
            Bc3Export? bc3 = null;
            byte[] body;
            if (received != null)
            {
                await RunLiveryIo(() => { received.CheckSource(target.Destination, target.Slot.Id); return true; });
                body = received.Item.Body;
            }
            else
            {
                if ((car == Ams2Vehicle.McLaren || Ams2Overrides.UsesBc3(target.Destination, target.Slot.Id, car))
                    && BasePaint.Bc3Mask(document!, target.Project!, _workshopCatalog.Find(WorkshopCatalog.Resolve(
                        target.Project!.Game, target.Project.VehicleClass, target.Project.Vehicle))) == null)
                {
                    if (!await ConfirmAms2Bc3Mask(document!, dialog))
                    {
                        notice.Text = "Confirmez les zones de peinture pour poursuivre. Votre livrée est conservée.";
                        Action("Vérifier les zones de peinture", PrepareInstall);
                        return;
                    }
                    source = document!.Livery!;
                    project = project! with { UvCoverage = source.UvCoverage, UvPadding = source.UvPadding };
                    target = Target();
                    preparedArtwork = Artwork();
                }
                var errors = PrepareLiveryOutputForTarget(document!, target.Project!, profile, Variant(), target.Root,
                    out var paint, out var regions, out bc3);
                if (errors.Count != 0 || paint == null) throw new IOException(string.Join("\n", errors));
                var warnings = LiveryPaintLeaves(document!, project!, Variant()).OfType<ImageShape>()
                    .Select(image => KnownLiveryTexture.Warning(image.AvailablePixels, project!)).OfType<string>().Distinct().ToArray();
                if (warnings.Length != 0) notice.Text = string.Join("\n", warnings);
                var files = await RunLiveryIo(() =>
                {
                    bc3?.Verify(target.Destination);
                    return EncodeLivery(profile, target.Project!, paint, regions, null, bc3);
                });
                await CheckInstallationInSandbox(document!, target.Project!, profile, target.Root, target.Destination, files, key: null);
                body = files["body.dds"];
            }
            var transfer = await RunLiveryIo(() =>
            {
                var plan = Ams2Overrides.Prepare(target.Destination, target.Slot.Id, body,
                    received?.Item.Preview, car, target.Observation);
                if (received != null) LiveryGuideTransfer.VerifyPrepared(target.Destination, plan);
                return plan;
            });
            texture = Convert.ToHexString(SHA256.HashData(body));
            var bodyName = Ams2Overrides.InstallationNames(target.Slot.Id, car)[0];
            var installed = string.Equals(transfer.PreviousBody, bodyName, StringComparison.OrdinalIgnoreCase);
            var sameTexture = installed && transfer.Expected[bodyName] == texture;
            if (received?.Item.Preview is { } preview)
                sameTexture &= transfer.Expected[Ams2Overrides.PreviewInstallationNames(target.Slot.Id, car)[0]]
                    == Convert.ToHexString(SHA256.HashData(preview)) && Ams2Overrides.HasInstalledPreview(target.Destination, car, target.Slot.Id);
            verifiedBuild = target.Build;
            verifiedXml = transfer.Expected[car.UserFile];
            if (sameTexture)
            {
                if (!await RunLiveryIo(() => ReceiptMatches(target)))
                    state = state with { Backup = null, ThumbnailBackup = null, ThumbnailSource = null };
                VerifyInstalled(target);
                state = state with { Step = Ams2InstallStep.View };
                Render();
                return;
            }
            pending = new(target, transfer, bc3);
            content.Children.Clear();
            content.Children.Add(WorkshopHeading("Destination", 18));
            content.Children.Add(DeliveryDestination(target.Destination));
            if (received == null) page.EditName(document,Variant());
            if (received != null)
            {
                Text("Livrée reçue · " + received.Item.Name);
                if (received.Item.Preview == null)
                    Text("Seule la carrosserie sera installée. Le nom et la vignette du jeu peuvent rester inchangés.");
            }
            content.Children.Add(Ams2Page.Line("car", WorkshopHeading($"{target.Slot.Name}  ·  Slot {target.Slot.Id}", 16)));
            if (state.Variant != null) Text("Variante · " + state.Variant);
            if (installed && !sameTexture)
            {
                next.Content = "Mettre à jour ma livrée";
                Text(received == null ? "Votre création diffère de la texture installée." : "La livrée reçue diffère des fichiers installés.");
            }
            content.Children.Add(Ams2Page.Line("ok", LiveryLabel(received == null ? "Gabarit et texture vérifiés" : "DDS compatible · conservé sans conversion")));
            content.Children.Add(Ams2Page.Line("shield", LiveryLabel("Sauvegarde avant remplacement")));
            if (received == null && bc3 != null)
                Action("Ajuster les bords de peinture…", async () =>
                {
                    if (!await ConfirmAms2Bc3Mask(document!, dialog)) return;
                    source = document!.Livery!;
                    project = project! with { UvCoverage = source.UvCoverage, UvPadding = source.UvPadding };
                    await Go(Ams2InstallStep.Install);
                });
            var requestClose = LiveryButton("Fermer AMS2", async () => await Run(() =>
            {
                notice.Text = Ams2SlotCatalog.RequestGameClose(Root())
                    ? "Fermeture demandée. Confirmez dans le jeu si nécessaire." : "Quittez AMS2 depuis son menu.";
                return Task.CompletedTask;
            }));
            ToolTip.SetTip(requestClose, "Demander une fermeture normale du jeu, sans forcer l’arrêt.");
            var warning = Ams2Page.Line("warning", LiveryLabel("AMS2 doit être fermé avant l’installation."));
            Grid.SetColumn(requestClose, 2);
            warning.Children.Add(requestClose);
            closeGame = warning;
            content.Children.Add(warning);
            Details($"Build Steam · {target.Build}\n{target.Destination}\n"
                + LiveryGuideTransfer.Describe(transfer.Files.Keys, transfer.Expected));
            timer.Start();
        }

        void RefreshTransfer()
        {
            if (!restore && state.Step != Ams2InstallStep.Install && (state.Step != Ams2InstallStep.Thumbnail || pending == null)) return;
            var running = Ams2SlotCatalog.IsGameRunning();
            if (closeGame != null && closeGame.IsVisible != running) { closeGame.IsVisible = running; page.Fit(); }
            next.IsEnabled = !busy && (pending != null || restore) && !running;
            var status = running && closeGame == null && (pending != null || restore)
                ? "Fermez AMS2 avant de modifier les fichiers." : "";
            if (status != stepStatus.Text) { stepStatus.Text = status; page.Fit(); }
        }

        async Task Install()
        {
            if (pending is not { } plan) return;
            var target = plan.Target;
            EnsureCurrent(target);
            var displayName = page.ReadName();
            var receipt = await CommitAms2Transfer(target.Root, target.Build, car, target.Project, target.Slot.Id,
                target.Destination, plan.Transfer, plan.Bc3, received, target.Observation);
            _ams2Root = target.Root;
            pending = null;
            timer.Stop();
            // Verify against the prepared creation BEFORE recording the name/slot.
            // Those legitimate metadata changes alter Artwork(), not the installed DDS.
            state = received == null ? InstallationProgress(document!, target.Project!, target.Root, target.Build, state.Variant, receipt)
                : new Ams2InstallProgress(Ams2InstallStep.View, target.Root, Slot: target.Slot.Id, Observation: target.Observation,
                    Backup: receipt, Build: target.Build, Artwork: received.Digest);
            await page.CompleteInstallation(target.Destination, () =>
            {
                VerifyInstalled(target);
                var warning = Ams2Page.RememberInstallation(() =>
                {
                    if (source != null && target.Project != null && source.Vehicle == target.Project.Vehicle &&
                        (target.Project.Ams2Slot != source.Ams2Slot || target.Project.Ams2ObservedSlot != source.Ams2ObservedSlot))
                        UpdateLiveryMetadata(document!, target.Project, "Slot de livrée AMS2");
                    page.RememberName(this, document, displayName);
                });
                source = document?.Livery ?? source;
                preparedArtwork = Artwork();
                state = state with { Artwork = preparedArtwork };
                warning += Ams2Page.RememberInstallation(() => Save(state));
                previous = state;
                Render();
                notice.Text += warning;
                if (document != null && source != null && Variant() == null && source.Vehicle == target.Project?.Vehicle)
                {
                    var details = $"Build Steam · {target.Build}\nSlot · {target.Slot.Id}\n{target.Destination}\nSauvegarde · {receipt}";
                    notice.Text += Ams2Page.RememberInstallation(() =>
                        notice.Text += RecordGuideInstall(document, source, ReadKey(), details));
                }
                return Task.CompletedTask;
            });
        }

        async Task PickThumbnail()
        {
            var picked = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Capture de la voiture AMS2",
                FileTypeFilter = [WorkshopThumbnailFiles] });
            if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
            var attached = await RunLiveryIo(() => LiveryGuideJournal.Attach(received?.Id ?? document!.OdlId, path));
            Save(state with { ThumbnailSource = attached });
            await PreviewThumbnail(attached);
        }

        async Task PreviewThumbnail(string path)
        {
            var target = Target();
            var preview = await RunLiveryIo(() => Ams2Preview.Read(path));
            VerifyInstalled(target);
            var transfer = await RunLiveryIo(() =>
            {
                return Ams2Overrides.PreparePreview(target.Destination, target.Slot.Id, preview, car, target.Observation);
            });
            Render();
            pending = new(target, transfer);
            using var png = new MemoryStream(Ams2Preview.PreviewPng(preview), writable: false);
            illustration = Bitmap.DecodeToWidth(png, 590);
            content.Children.Add(new Image { Source = illustration, MaxHeight = 180, Stretch = Stretch.Uniform });
            Text($"Slot · {target.Slot}\nODL sauvegardera le XML et la miniature précédents.");
            next.Content = "Confirmer la miniature";
            next.IsVisible = true;
            advance = async () =>
            {
                if (pending is not { } plan || !ReferenceEquals(document?.Livery, source)) return;
                VerifyInstalled(target);
                var receipt = await CommitAms2Transfer(target.Root, target.Build, car, target.Project, target.Slot.Id,
                    target.Destination, plan.Transfer, received: received, observation: target.Observation);
                pending = null;
                Save(state with { Step = Ams2InstallStep.View, ThumbnailSource = null, ThumbnailBackup = receipt });
                previous = state;
                Render();
                notice.Text += $"Miniature associée au slot {target.Slot.Id}.";
            };
            timer.Start();
        }

        void EnsureCurrent(Ams2GuideTarget target)
        {
            if (!ReferenceEquals(document?.Livery, source) || state.Variant != preparedVariant
                || preparedArtwork == null || preparedArtwork != Artwork()
                || target.Slot.Id != state.Slot || target.Observation != state.Observation)
                throw new IOException("La création ou la cible a changé. Revenez au choix de la livrée.");
            if (received != null)
                ValidateAms2Slot(target.Root, target.Build, received.Car, target.Observation, target.Slot.Id);
            else ValidateAms2InstallTarget(target.Root, target.Build, car, target.Project!, target.Slot.Id);
        }

        bool ReceiptMatches(Ams2GuideTarget target)
        {
            try
            {
                return state.Observation == target.Observation && state.Variant == previous.Variant
                    && MatchesAms2Receipt(state, target.Root, target.Build, target.Destination, car, target.Slot.Id);
            }
            catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { return false; }
        }

        void VerifyInstalled(Ams2GuideTarget target)
        {
            EnsureCurrent(target);
            var body = Ams2Overrides.InstallationNames(target.Slot.Id, car)[0];
            var confirmed = state.Backup != null
                ? MatchesAms2Receipt(state, target.Root, target.Build, target.Destination, car, target.Slot.Id)
                : state.ThumbnailBackup != null
                    ? LiveryDelivery.MatchesInstalledReceipt(target.Destination, state.ThumbnailBackup, [Ams2Overrides.PreviewInstallationNames(target.Slot.Id, car)])
                    : verifiedXml != null && verifiedXml == LiveryDelivery.Fingerprint(Path.Combine(target.Destination, car.UserFile));
            if (!confirmed || texture == null || target.Build != verifiedBuild
                || LiveryDelivery.Fingerprint(Path.Combine(target.Destination, body)) != texture
                || !Ams2Overrides.HasInstalledBody(target.Destination, car, target.Slot.Id))
                throw new IOException("Les fichiers installés ont changé. Vérifiez le slot avant de continuer.");
        }
    }

    private static Ams2InstallProgress InstallationProgress(Document document, LiveryProject project, string root,
        string build, string? variant, string receipt) =>
        new(Step: Ams2InstallStep.View, Root: root, Slot: project.Ams2Slot, Observation: project.Ams2ObservedSlot,
            Number: project.Ams2ObservedSlot?.Slot.ToString(CultureInfo.InvariantCulture), Variant: variant,
            Artwork: Ams2ArtworkKey(document), Backup: receipt, Build: build);

    private static string? Ams2ArtworkKey(Document document)
    {
        try { return LiveryGuideJournal.Key(document, ignoreAms2Slot: true); }
        catch (InvalidDataException) { return null; }
    }

    private static string SaveAms2Progress(Document document, LiveryProject project, Ams2InstallProgress progress)
    {
        try { LiveryGuideJournal.SaveAms2Install(document.OdlId, project, progress); return ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return "\nLa reprise locale n’a pas pu être enregistrée. " + error.Message; }
    }

    private static Ams2InstallProgress? FindAms2Progress(Document document, LiveryProject project,
        string root, string build, string destination, Ams2Vehicle car, int slot)
    {
        try
        {
            var progress = LiveryGuideJournal.ReadAms2Install(document.OdlId, project);
            return progress.Artwork != null && progress.Artwork == Ams2ArtworkKey(document)
                && progress.Observation == project.Ams2ObservedSlot && progress.Slot == project.Ams2Slot
                && MatchesAms2Receipt(progress, root, build, destination, car, slot) ? progress : null;
        }
        catch (Exception error) when (IsTargetError(error))
        { return null; }
    }

    private static bool IsTargetError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or System.Text.Json.JsonException or System.Xml.XmlException;

    private static bool SameAms2Root(string? first, string? second) =>
        first != null && second != null && Path.IsPathFullyQualified(first) && Path.IsPathFullyQualified(second)
        && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static bool MatchesAms2Receipt(Ams2InstallProgress progress, string root, string build,
        string destination, Ams2Vehicle car, int slot)
    {
        if (progress.Backup == null || progress.Build != build || progress.CatalogueChoice != null || progress.CatalogueBatch
            || progress.Slot != slot || !SameAms2Root(progress.Root, root)) return false;
        if (!Ams2Overrides.HasInstalledBody(destination, car, slot)) return false;
        var files = Ams2Overrides.RestorationSets(slot, car);
        var thumbnail = Ams2Overrides.PreviewInstallationNames(slot, car);
        var superseded = progress.ThumbnailBackup == null ? null : thumbnail;
        return LiveryDelivery.MatchesInstalledReceipt(destination, progress.Backup, [files[0], files[2]], superseded)
            && (progress.ThumbnailBackup is not { } backup
                || LiveryDelivery.MatchesInstalledReceipt(destination, backup, [thumbnail]));
    }

    private static async Task<byte[]> LoadAms2GuidePicture(Uri uri, int length, string hash)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var response = await Ams2GuideImages.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, limit.Token);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            throw new IOException("Capture de référence indisponible. Ouvrez la source Reiza ou suivez le repère « ID » décrit ci-dessus.");
        return bytes;
    }
}
