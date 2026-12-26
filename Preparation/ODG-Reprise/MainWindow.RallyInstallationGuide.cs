// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record RallyInstallDraft(string? Root = null, string? Variant = null,
        IReadOnlyDictionary<string, byte[]>? Materials = null);

    private sealed record RallyCar(string Id)
    {
        public override string ToString() => WorkshopCatalog.Resolve("acr", "", Id).Label;
    }

    private async Task<RallyInstallDraft?> ShowRallyInstallationGuide(Document? document, LiveryProject? project,
        AssettoCorsaRallyProfile profile, RallyInstallDraft draft, RallyReceivedLivery? package = null)
    {
        var page = new Ams2Page(this, "", profile.Name, "Rally");
        var dialog = page.Dialog;
        var content = page.Content;
        var next = page.Next;
        var back = page.Back;
        var remembered = document == null || project == null ? new GuidedDeliveryChoice() : LiveryGuideJournal.ReadDeliveryChoice(document.OdlId, project);
        draft = draft with { Root = draft.Root ?? remembered.Root, Variant = draft.Variant ?? remembered.Variant };
        var root = draft.Root ?? profile.DetectRoot();
        var materials = draft.Materials;
        var variant = project == null ? null : LiveryVariantChoice(project);
        if (variant != null && project != null && draft.Variant != null)
            variant.SelectedIndex = 1 + Array.FindIndex(project.Variants, item => item.Name == draft.Variant);
        var packs = new ComboBox { Name = "RallyPackage", ItemsSource = package?.Choices,
            HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Choisissez une livrée du paquet" };
        var vehicles = new ComboBox { Name = "RallyVehicle", HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Choisissez la voiture correspondant à cette livrée" };
        AutomationProperties.SetName(packs, "Livrée du paquet Rally");
        AutomationProperties.SetName(vehicles, "Voiture Rally");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var busy = false;
        var manual = false;
        Bitmap? icon = null;
        Action detect = () => { };
        Func<Task>? edit = null;
        Func<Task> advance = Prepare;
        if (package != null)
        {
            page.Manual = () => { manual = !manual; Setup(); };
            packs.SelectionChanged += (_, _) =>
            {
                var choice = Item();
                vehicles.ItemsSource = AssettoCorsaRallyProfile.Vehicles
                    .Where(id => choice != null && (choice.Vehicle == null || choice.Vehicle == id)
                        && (!choice.Files.ContainsKey(RallyMaterialFiles.WindowAlbedo) || AssettoCorsaRallyProfile.SupportsBanner(id)))
                    .Select(id => new RallyCar(id)).OrderBy(c => c.ToString()).ToArray();
                vehicles.SelectedIndex = choice?.Vehicle == null ? -1 : 0;
                vehicles.IsVisible = choice is { Vehicle: null };
                detect();
            };
            vehicles.SelectionChanged += (_, _) => detect();
            packs.SelectedIndex = package.Choices.Count == 1 ? 0 : -1;
        }
        next.Click += async (_, _) => await Run(advance);
        back.Click += (_, _) => Setup();
        timer.Tick += (_, _) => RefreshGame();
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Closed += (_, _) => { timer.Stop(); icon?.Dispose(); };
        Setup();
        var showing = dialog.ShowDialog<bool>(this);
        page.Fit();
        if (document != null && project != null && next.IsEnabled &&
            GuidedInstallationPolicy.HasDefiniteVariant(project, draft.Variant) && !RallyDelivery.IsRunning())
            await Run(Prepare);
        var useManual = await showing;
        if (edit != null) await edit();
        return useManual && project != null ? new(root, Variant()?.Name, materials) : null;

        RallyReceivedLivery.Choice? Item() => packs.SelectedItem as RallyReceivedLivery.Choice;
        LiveryVariant? Variant() => project == null ? null : SelectedLiveryVariant(project, variant!);
        string? Selected() => project?.Vehicle ?? (vehicles.SelectedItem as RallyCar)?.Id;
        string Vehicle() => Selected() ?? throw new IOException("Choisissez la voiture correspondant au paquet.");
        string Label() => WorkshopCatalog.Resolve("acr", project?.VehicleClass ?? "", Vehicle()).Label;
        string Title() => Item()?.Name ?? Variant()?.LiveryName ?? document?.LiveryName ?? "Livrée maître";
        string DirectoryForCar() => AssettoCorsaRallyProfile.DestinationFor(root ??
            throw new IOException("Ouvrez Rally une première fois pour initialiser vos livrées."), Vehicle());

        void CheckProject()
        {
            if (document != null && (!ReferenceEquals(document, DeliveryDocument) || !ReferenceEquals(document.Livery, project)))
                throw new IOException("La livrée a changé. Rouvrez l’installation.");
        }

        string? Key()
        {
            if (document == null || Variant() != null) return null;
            try { return LiveryGuideJournal.Key(document); }
            catch (InvalidDataException) { return null; }
        }

        async Task Run(Func<Task> work)
        {
            if (busy) return;
            busy = true;
            page.Actions.IsEnabled = content.IsEnabled = false;
            page.Notice.Text = "";
            try { CheckProject(); await work(); }
            catch (Exception error) { page.Notice.Text = error.Message; page.Notice.BringIntoView(); }
            finally
            {
                busy = false;
                page.Actions.IsEnabled = content.IsEnabled = true;
                page.Fit();
                if (back.IsVisible) back.Focus();
            }
        }

        Button Command(string text, Func<Task> work) => LiveryButton(text, async () => await Run(work));

        void Page(int step)
        {
            timer.Stop();
            content.Children.Clear();
            page.Step(step);
            page.Scroll.Offset = default;
            page.Status.Text = page.Notice.Text = "";
            next.IsEnabled = next.IsVisible = true;
            back.IsVisible = step == 1;
            page.Close.Content = step == 2 ? "Terminer" : "Annuler";
        }

        Task Launch()
        {
            if (!RallyDelivery.IsRunning()) WorkshopCatalog.LaunchSteamGame("acr");
            page.Notice.Text = "Dans Rally, ouvrez My Liveries pour la voiture indiquée.";
            return Task.CompletedTask;
        }

        void Setup()
        {
            Page(0);
            icon?.Dispose();
            icon = null;
            next.Content = "Continuer";
            advance = Prepare;
            content.Children.Add(WorkshopHeading(package == null ? "Quelle livrée installer ?" : "Votre livrée reçue", 18));
            if (variant?.IsVisible == true) content.Children.Add(variant);
            if (package != null)
            {
                if (package.Choices.Count > 1) content.Children.Add(packs);
                else content.Children.Add(Ams2Page.Line("image", LiveryLabel(Title())));
                content.Children.Add(vehicles);
            }
            else content.Children.Add(Ams2Page.Line("image", LiveryLabel(document!.LiveryName)));
            var target = LiveryLabel("");
            var maps = Ams2Page.Caption("");
            var restore = Command("Restaurer une version…", PrepareRestore);
            var launch = Command("Lancer Rally", Launch);
            var folder = Command("Choisir le dossier acr…", async () =>
            {
                if (await PickLiveryDirectory(dialog, "Documents / My Games / acr", root) is not { } path) return;
                root = path;
                detect();
            });
            var retry = Command("Détecter à nouveau", () =>
            {
                root = profile.DetectRoot();
                detect();
                return Task.CompletedTask;
            });
            content.Children.Add(Ams2Page.Line("car", target));
            content.Children.Add(LiveryRow(folder, retry, launch));
            if (project != null && document != null)
            {
                content.Children.Add(maps);
                content.Children.Add(LiveryRow(Command("Options du jeu…", async () =>
                {
                    await ShowLiveryGameOptionsAsync(dialog);
                    if (document.Livery is { Game: "acr" } current && current.Vehicle == project.Vehicle)
                        project = current;
                    detect();
                }), Command("Joindre des cartes…", async () =>
                {
                    var path = await PickLiveryDirectory(dialog, "Cartes Rally au format PNG ou DDS", null);
                    if (path == null) return;
                    var car = Vehicle();
                    materials = await RunLiveryIo(() => RallyMaterialFiles.ReadForVehicle(path, car));
                    detect();
                }), Command("Retirer les cartes jointes", () =>
                {
                    materials = null;
                    detect();
                    return Task.CompletedTask;
                })));
            }
            if (manual) content.Children.Add(LiveryButton("Installation guidée", () => { manual = false; Setup(); }));
            content.Children.Add(restore);
            detect = Detect;
            Detect();

            void Detect()
            {
                var car = Selected();
                page.Vehicle.Text = profile.Name + (car == null ? "" : "  ·  " + Label());
                page.Details(null);
                folder.IsVisible = retry.IsVisible = launch.IsVisible = restore.IsVisible = next.IsEnabled = false;
                if (car == null) target.Text = "Confirmez la voiture du paquet pour continuer.";
                else
                {
                    try
                    {
                        var directory = DirectoryForCar();
                        var details = directory + "\n" + (project?.Template ?? string.Join(", ", Item()!.Files.Keys));
                        target.Text = manual ? details : Label() + " · Dossier détecté";
                        page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
                        folder.IsVisible = retry.IsVisible = manual;
                        restore.IsVisible = next.IsEnabled = true;
                    }
                    catch (Exception error) when (IsTargetError(error) || error is ArgumentException)
                    {
                        target.Text = error.Message + "\nOuvrez My Liveries dans Rally, puis relancez la détection.";
                        launch.IsVisible = folder.IsVisible = retry.IsVisible = true;
                    }
                    maps.Text = materials == null ? "Carrosserie, paramètres et icône préparés automatiquement."
                        : "Cartes jointes · " + string.Join(", ", materials.Keys);
                    if (AssettoCorsaRallyProfile.SupportsBanner(car) &&
                        (Item()?.Files.ContainsKey(RallyMaterialFiles.WindowAlbedo) ?? materials?.ContainsKey(RallyMaterialFiles.WindowAlbedo)) != true)
                        maps.Text += "\nVitrage existant conservé ou vitrage transparent par défaut.";
                }
                page.Fit();
            }
        }

        Task<RallyDelivery.Target> Inspect(string directory)
        {
            var car = Vehicle();
            var name = Variant()?.Name;
            var id = document?.OdlId ?? Item()!.Id(car);
            return RunLiveryIo(() => RallyDelivery.Inspect(directory, id, car, name));
        }

        async Task Prepare()
        {
            var directory = DirectoryForCar();
            var car = Vehicle();
            var target = await Inspect(directory);
            var key = Key();
            var item = Item();
            var warnings = Array.Empty<string>();
            Dictionary<string,byte[]> files;
            page.Status.Text = "Préparation et vérification de la livrée…";
            try
            {
                if (package != null && item != null)
                {
                    files = await RunLiveryIo(() =>
                    {
                        package.Verify(target.Path);
                        var prepared = package.Prepare(item, car);
                        RallyDelivery.PreserveWindow(target, prepared, item.Files.ContainsKey(RallyMaterialFiles.WindowAlbedo));
                        LiveryGuideTransfer.VerifyRally(target.Owner.Project, car, prepared);
                        return prepared;
                    });
                }
                else if (document != null && project != null)
                {
                    var chosen = Variant();
                    var errors = PrepareLiveryPaint(document, project, profile, chosen, out var paint, out _);
                    if (errors.Count != 0 || paint == null) throw new IOException(string.Join("\n", errors));
                    var output=await FinishOutput(document,project,chosen,null,materials);
                    files = await RunLiveryIo(() =>
                    {
                        var prepared = profile.EncodeWithMaterials(project, paint, output.Materials);
                        RallyDelivery.PreserveWindow(target, prepared, materials?.ContainsKey(RallyMaterialFiles.WindowAlbedo) == true);
                        return prepared;
                    });
                    await CheckInstallationInSandbox(document, project, profile, root, directory, files, key);
                    warnings = LiveryPaintLeaves(document, project, chosen).OfType<ImageShape>()
                        .Select(image => KnownLiveryTexture.Warning(image.AvailablePixels, project)).OfType<string>().Distinct().ToArray();
                }
                else throw new IOException("Sélectionnez une livrée.");
                CheckProject();
                icon = new Bitmap(new MemoryStream(files["icon.png"], false));
                Page(1);
                var update = target.Files != null;
                content.Children.Add(WorkshopHeading(update ? "Mettre à jour ma livrée ?" : "Installer ma livrée ?", 18));
            if(document?.Finishes!=null)content.Children.Add(LiveryLabel(FinishNotice("acr")));
                content.Children.Add(Ams2Page.Line("car", LiveryLabel(document == null ? Label() + "\n" + Title() : Label()), icon));
                page.EditName(document, Variant());
                var before = target.Files?.Where(pair => pair.Value != null).ToDictionary();
                var details = target.Path + "\n" + LiveryGuideTransfer.Describe(files.Keys, before);
                page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
                content.Children.Add(DeliveryDestination(target.Path));
                foreach (var warning in warnings) content.Children.Add(Ams2Page.Line("warning", LiveryLabel(warning)));
                content.Children.Add(Ams2Page.Line("shield", LiveryLabel(update
                    ? "La version actuelle sera sauvegardée avant la mise à jour."
                    : "Une nouvelle livrée sera ajoutée. Vos autres livrées seront conservées.")));
                Confirm(update ? "Mettre à jour ma livrée" : "Installer ma livrée", async () =>
                {
                    var displayName = page.ReadName();
                    CheckDestination(directory);
                    var backup = await RunLiveryIo(() =>
                    {
                        package?.Verify(target.Path);
                        return RallyDelivery.Commit(directory, target, files);
                    });
                timer.Stop();
                await page.CompleteInstallation(target.Path, () =>
                {
                    var nameWarning = Ams2Page.RememberInstallation(() => page.RememberName(this,document,displayName));
                    project = document?.Livery ?? project;
                    key = Key();
                    var result = Details(target, backup);
                    var warning = nameWarning + (document != null && project != null ? RecordGuideInstall(document, project, key, result) : "");
                    if (document != null && project != null)
                        warning += SaveGuidedChoice(document, project, new(root, Variant()?.Name ?? ""));
                    Finish("Fichiers installés", result, warning, backup != null, files[RallyReceivedLivery.Body]);
                return Task.CompletedTask;
                });
                });
            }
            finally { if (!timer.IsEnabled) page.Status.Text = ""; }
        }

        async Task PrepareRestore()
        {
            var directory = DirectoryForCar();
            var target = await Inspect(directory);
            var backups = await RunLiveryIo(() =>
            {
                package?.Verify(target.Path);
                return RallyDelivery.Backups(target);
            });
            if (backups.Length == 0) throw new IOException("Aucune sauvegarde compatible pour cette livrée.");
            Page(1);
            content.Children.Add(WorkshopHeading("Restaurer la livrée précédente ?", 18));
            content.Children.Add(Ams2Page.Line("car", LiveryLabel(Label() + "\n" + Title())));
            page.Details(LiveryLabel(target.Path));
            var versions = new ComboBox { ItemsSource = backups, SelectedIndex = 0 };
            AutomationProperties.SetName(versions, "Sauvegarde Rally compatible");
            content.Children.Add(versions);
            content.Children.Add(LiveryLabel("La version actuelle sera sauvegardée avant la restauration."));
            Confirm("Restaurer", async () =>
            {
                CheckDestination(directory);
                var backup = (versions.SelectedItem as LiveryDelivery.Backup)?.Path ?? throw new IOException("Choisissez une version.");
                var key = Key();
                var recovery = await RunLiveryIo(() =>
                {
                    package?.Verify(target.Path);
                    RallyDelivery.EnsureGameClosed();
                    return RallyDelivery.Restore(target, backup);
                });
                icon?.Dispose();
                icon = null;
                Finish("Version restaurée", Details(target, recovery), document == null ? "" :
                    UpdateGuideEvidence(document, key, log => log with { Installation = null, Observation = null }), true, null);
            });
        }

        void CheckDestination(string directory)
        {
            if (DirectoryForCar() != directory)
                throw new IOException("Le dossier de la voiture a changé. Revenez à l’étape précédente.");
        }

        void Confirm(string caption, Func<Task> commit)
        {
            advance = commit;
            next.Content = caption;
            RefreshGame();
            timer.Start();
        }

        void RefreshGame()
        {
            next.IsEnabled = !RallyDelivery.IsRunning();
            page.Status.Text = next.IsEnabled ? "" : "Fermez Assetto Corsa Rally. ODL détectera sa fermeture.";
        }

        static string Details(RallyDelivery.Target target, string? backup) =>
            target.Path + (backup == null ? "" : "\nSauvegarde · " + backup);

        void Finish(string title, string details, string warning, bool canRestore, byte[]? body)
        {
            Page(2);
            advance = Launch;
            next.Content = "Voir ma voiture dans Rally";
            page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
            content.Children.Add(Ams2Page.Line("ok", WorkshopHeading(title, 18)));
            content.Children.Add(Ams2Page.Line("car", LiveryLabel(Label() + "\n" + Title()), icon));
            content.Children.Add(LiveryLabel("Dans Rally, sélectionnez cette voiture, puis My Liveries. Vérifiez la carrosserie au garage et en spéciale."));
            page.Notice.Text = warning;
            if (canRestore) content.Children.Add(Command("Restaurer la livrée précédente", PrepareRestore));
            if (package != null && body != null)
                content.Children.Add(LiveryButton("Modifier dans ODL", () =>
                {
                    var name = Title();
                    edit = async () =>
                    {
                        try { await EditReceivedCopy(name, body); }
                        catch (Exception error) { await ShowMessage("Copie de la livrée", error.Message); }
                    };
                    dialog.Close(false);
                }));
            content.Children.Add(LiveryButton("Retour à la préparation", Setup));
        }
    }
}
