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
using static OpenDarkLivery.Candidate.Services.LeMansUltimateProfile;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record LmuInstallDraft(string? Root = null, string? Variant = null);

    private async Task<LmuInstallDraft?> ShowLmuPremium(Document? document, LiveryProject? project,
        LmuInstallDraft draft, LmuReceivedLivery? package)
    {
        var profile = new LeMansUltimateProfile();
        var page = new Ams2Page(this, "", profile.Name, "Lmu");
        var dialog = page.Dialog;
        var content = page.Content;
        var next = page.Next;
        var remembered = document == null || project == null ? new GuidedDeliveryChoice() : LiveryGuideJournal.ReadDeliveryChoice(document.OdlId, project);
        draft = draft with { Root = draft.Root ?? remembered.Root, Variant = draft.Variant ?? remembered.Variant };
        var root = draft.Root ?? profile.DetectRoot();
        var selector = project == null ? null : LiveryVariantChoice(project);
        if (selector != null && draft.Variant != null)
            selector.SelectedIndex = 1 + Array.FindIndex(project!.Variants, v => v.Name == draft.Variant);
        var source = package?.Choices.Count == 1 ? package.Choices[0] : null;
        var target = project == null ? null : new LmuReceivedLivery.Target(
            WorkshopCatalog.Resolve("lmu", project.VehicleClass, project.Vehicle));
        var previews = new List<Bitmap>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var busy = false;
        var manual = false;
        var autoProceed = document != null;
        Func<Task>? edit = null;
        Func<Task> advance = Prepare;
        Func<Task> back = Choose;
        page.Back.Click += async (_, _) => await Run(back);
        next.Click += async (_, _) => await Run(advance);
        if (package != null) page.Manual = async () => await Run(() => { manual = !manual; return Choose(); });
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Closed += (_, _) => { timer.Stop(); ClearPreviews(); };
        timer.Tick += (_, _) => CheckGame();
        var showing = dialog.ShowDialog<bool>(this);
        await Run(Choose);
        var switchToManual = await showing;
        if (edit != null) await edit();
        return switchToManual && project != null ? new(root, Variant()?.Name) : null;

        LiveryVariant? Variant() => project == null ? null : SelectedLiveryVariant(project, selector!);
        string Title() => source?.Name ?? Variant()?.LiveryName ?? document?.LiveryName ?? "Showroom LMU";
        string Destination() => Showroom(root ?? throw new IOException("LMU introuvable. Utilisez le mode manuel."));
        void Current()
        {
            if (document != null && (!ReferenceEquals(document, DeliveryDocument) || !ReferenceEquals(document.Livery, project)))
                throw new IOException("Le projet a changé. Rouvrez l’installation.");
        }
        void ClearPreviews()
        {
            foreach (var image in previews) image.Dispose();
            previews.Clear();
        }
        Bitmap? Image(byte[]? png)
        {
            if (png == null) return null;
            using var input = new MemoryStream(png,false);
            var image = Bitmap.DecodeToWidth(input,240);
            previews.Add(image);
            return image;
        }
        async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true;
            page.Actions.IsEnabled = content.IsEnabled = false;
            page.Notice.Text = "";
            try { Current(); await action(); }
            catch (Exception ex) { page.Notice.Text = ex.Message; page.Notice.BringIntoView(); }
            finally
            {
                busy = false;
                page.Actions.IsEnabled = content.IsEnabled = true;
                if (!timer.IsEnabled) page.Status.Text = "";
                if (page.Back.IsVisible) page.Back.Focus();
                page.Fit();
            }
        }
        Button ActionButton(string title, Func<Task> action) => LiveryButton(title, async () => await Run(action));
        void Page(int step)
        {
            timer.Stop();
            content.Children.Clear();
            ClearPreviews();
            page.Step(step);
            page.Scroll.Offset = default;
            page.Notice.Text = page.Status.Text = "";
            page.Close.Content = step == 2 ? "Terminer" : "Annuler";
            next.IsEnabled = step != 0;
            next.Content = "Continuer";
            page.Back.IsVisible = step == 1;
            back = Choose;
            page.Vehicle.Text = profile.Name;
        }

        async Task Choose()
        {
            Page(0);
            advance = Prepare;
            if (manual) content.Children.Add(ActionButton("Installation guidée", () => { manual = false; return Choose(); }));
            if (package != null && source == null)
            {
                content.Children.Add(WorkshopHeading("Quelle livrée du paquet ?",18));
                foreach (var item in package.Choices)
                {
                    var card = Ams2Page.Card(item.Name, item.Targets.Length == 1 ? item.Targets[0].ToString() :
                        "Choisir la voiture", item.Name, Image(item.Thumbnail));
                    card.Click += async (_, _) => await Run(() => { source = item; target = null; return Choose(); });
                    content.Children.Add(card);
                }
                return;
            }
            if (package?.Choices.Count > 1)
            {
                page.Back.IsVisible = true;
                back = () => { source = null; target = null; return Choose(); };
            }
            if (source != null)
            {
                content.Children.Add(Ams2Page.Line("car", LiveryLabel(source.Name), Image(source.Thumbnail)));
                var cars = source.Targets;
                if (cars.Length == 1) target = cars[0];
                var picker = new ComboBox { Name = "LmuVehicle", ItemsSource = cars, SelectedItem = target,
                    PlaceholderText = "Choisissez le modèle et la catégorie", HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(picker, "Voiture du showroom LMU");
                picker.SelectionChanged += (_, _) =>
                {
                    target = picker.SelectedItem as LmuReceivedLivery.Target;
                    next.IsEnabled = target != null && root != null;
                };
                content.Children.Add(picker);
                if (source.Map == null) content.Children.Add(Ams2Page.Caption("Régions absentes. ODL vérifiera le gabarit du modèle choisi."));
            }
            else
            {
                content.Children.Add(Ams2Page.Line("car", LiveryLabel($"{target}\n{project!.Template}")));
                if (selector!.IsVisible) content.Children.Add(selector);
            }
            content.Children.Add(Ams2Page.Caption("Le showroom partage une seule paire de textures. Sélectionnez la même voiture dans LMU."));
            string? verifiedDestination = null;
            if (root != null)
            {
                try { verifiedDestination = Destination(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { page.Notice.Text = error.Message; }
            }
            if (manual || verifiedDestination == null)
            {
                content.Children.Add(LiveryLabel(root ?? "Installation Steam non détectée."));
                content.Children.Add(ActionButton("Choisir le dossier du jeu…", async () =>
                {
                    if (await PickLiveryDirectory(dialog, "Dossier de Le Mans Ultimate", root) is not { } chosen) return;
                    Showroom(chosen);
                    root = chosen;
                    autoProceed = document != null;
                    await Choose();
                }));
            }
            if (verifiedDestination == null)
            {
                content.Children.Add(ActionButton("Actualiser le dossier du showroom", Choose));
                content.Children.Add(ActionButton("Ouvrir LMU pour préparer le showroom", () =>
                {
                    if (!LiveryProcessGuard.IsRunning("Le Mans Ultimate")) WorkshopCatalog.LaunchSteamGame("lmu");
                    page.Notice.Text = "Ouvrez Teams › Liveries › Apply to a New Car, puis actualisez le dossier.";
                    return Task.CompletedTask;
                }));
                return;
            }
            var destination = verifiedDestination;
            page.Details(LiveryLabel(destination + "\n" + string.Join("\n", Pair)));
            next.IsEnabled = target != null;
            var backups = await RunLiveryIo(() => LmuDirectDelivery.Backups(destination, LmuDirectDelivery.BackupStore)
                .Concat(LiveryDelivery.CompatibleBackups(destination, [Pair])).ToArray());
            if (backups.Length != 0)
                content.Children.Add(ActionButton("Restaurer la livrée précédente", Restore));
            if (autoProceed && project != null && target != null && GuidedInstallationPolicy.HasDefiniteVariant(project, draft.Variant))
            {
                autoProceed = false;
                await Prepare();
            }
        }

        async Task Prepare()
        {
            var selected = target ?? throw new IOException("Choisissez une voiture.");
            var destination = Destination();
            var title = Title();
            var item = source;
            page.Status.Text = "Vérification de la carrosserie et des régions…";
            var before = await RunLiveryIo(() => LiveryDelivery.Inspect(destination, Pair));
            Dictionary<string,byte[]> files;
            string? key = null;
            if (document != null && project != null)
            {
                if (Variant() == null)
                    try { key = LiveryGuideJournal.Key(document); } catch (InvalidDataException) { }
                var errors = PrepareLiveryPaint(document,project,profile,Variant(),out var paint,out var regions);
                if (errors.Count != 0 || paint == null || regions == null) throw new IOException(string.Join("\n",errors));
                var output=await FinishOutput(document,project,Variant(),regions,null);
                files = await RunLiveryIo(() => LmuDirectDelivery.EncodePair(project, paint, output.Regions));
            }
            else if (item != null && package != null)
            {
                files = await RunLiveryIo(() =>
                {
                    package.Verify(destination);
                    var prepared = item.Prepare(selected,root!);
                    return prepared;
                });
            }
            else throw new IOException("Choisissez une livrée.");
            var preview = item?.Thumbnail ?? await RunLiveryIo(() => LmuReceivedLivery.Preview(files[Body]));
            Current();
            Page(1);
            page.Vehicle.Text += "  ·  " + selected.Car.Label;
            var replace = before.Values.Any(hash => hash != null);
            content.Children.Add(WorkshopHeading(replace ? "Mettre à jour le showroom ?" : "Installer ma livrée ?",18));
            if(document?.Finishes!=null)content.Children.Add(LiveryLabel(FinishNotice("lmu")));
            content.Children.Add(Ams2Page.Line("car",LiveryLabel(document == null ? $"{title}\n{selected}" : $"{selected}"),Image(preview)));
            page.EditName(document,Variant());
            var description = destination + "\n" + LiveryGuideTransfer.Describe(Pair,before);
            page.Details(LiveryLabel(description));
            content.Children.Add(DeliveryDestination(destination));
            if (replace) content.Children.Add(Ams2Page.Line("shield",LiveryLabel("La paire actuelle sera sauvegardée dans ODL avant son remplacement.")));
            content.Children.Add(LiveryLabel("Installation locale uniquement. La publication en ligne est une démarche distincte dans LMU."));
            Confirm(replace ? "Mettre à jour ma livrée" : "Installer ma livrée", async () =>
            {
                var displayName = page.ReadName();
                if (Destination() != destination) throw new IOException("La destination a changé.");
                var backup = await RunLiveryIo(() =>
                {
                    package?.Verify(destination);
                    return LmuDirectDelivery.Install(destination, files, LmuDirectDelivery.BackupStore, received: item != null);
                });
                timer.Stop();
                await page.CompleteInstallation(destination, () =>
                {
                var nameWarning = Ams2Page.RememberInstallation(() => page.RememberName(this,document,displayName));
                project = document?.Livery ?? project;
                if (key != null && document != null) key = LiveryGuideJournal.Key(document);
                var details = destination + (backup == null ? "" : "\nSauvegarde ODL · " + backup);
                var warning = nameWarning + (document != null && project != null ? RecordGuideInstall(document,project,key,details) : "");
                if (document != null && project != null)
                    warning += SaveGuidedChoice(document, project, new(root, Variant()?.Name ?? ""));
                Finish("Fichiers installés",details,preview,selected,warning);
                return Task.CompletedTask;
                });
            });
        }

        async Task Restore()
        {
            var destination = Destination();
            var versions = await RunLiveryIo(() => LmuDirectDelivery.Backups(destination, LmuDirectDelivery.BackupStore)
                .Concat(LiveryDelivery.CompatibleBackups(destination,[Pair])).OrderByDescending(item => item.Date).ToArray());
            if (versions.Length == 0) throw new IOException("Aucune sauvegarde compatible avec les fichiers en place.");
            Page(1);
            var picker = new ComboBox { ItemsSource = versions, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(picker,"Sauvegarde du showroom LMU");
            page.Details(LiveryLabel(destination));
            content.Children.Add(WorkshopHeading("Restaurer la livrée précédente ?",18));
            content.Children.Add(picker);
            content.Children.Add(LiveryLabel("La paire actuelle sera sauvegardée. La version restaurée peut concerner un autre modèle."));
            Confirm("Restaurer",async () =>
            {
                var backup = (picker.SelectedItem as LiveryDelivery.Backup) ?? throw new IOException("Choisissez une sauvegarde.");
                var recovery = await RunLiveryIo(() =>
                {
                    if (LmuDirectDelivery.IsLocalBackup(destination, LmuDirectDelivery.BackupStore, backup.Path))
                        return LmuDirectDelivery.Restore(destination, LmuDirectDelivery.BackupStore, backup.Path);
                    EnsureLmuClosed();
                    return LiveryDelivery.Restore(destination,backup.Path,Pair);
                });
                var warning = "";
                if (document != null && Variant() == null)
                {
                    try { warning = UpdateGuideEvidence(document,LiveryGuideJournal.Key(document),
                        log => log with { Installation = null, Observation = null }); }
                    catch (InvalidDataException) { }
                }
                Finish("Version restaurée",destination + "\nSauvegarde · " + recovery,null,null,warning);
            });
        }
        void CheckGame()
        {
            next.IsEnabled = !LiveryProcessGuard.IsRunning("Le Mans Ultimate");
            page.Status.Text = next.IsEnabled ? "" : "Fermez LMU. ODL détectera sa fermeture.";
        }
        void Confirm(string text, Func<Task> action)
        {
            advance = action;
            next.Content = text;
            // LMU reloads these local textures in the live showroom. No game closure
            // is required for the transactional pair written by the current installer.
            next.IsEnabled = true;
            page.Status.Text = "";
        }
        void Finish(string title, string details, byte[]? preview, LmuReceivedLivery.Target? car, string warning)
        {
            Page(2);
            next.Content = "Voir ma voiture dans LMU";
            page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
            content.Children.Add(Ams2Page.Line("ok", WorkshopHeading(title,18)));
            if (car != null) content.Children.Add(Ams2Page.Line("car", LiveryLabel($"{Title()}\n{car}"),Image(preview)));
            content.Children.Add(LiveryLabel("Teams → Liveries → Apply to a New Car. Sélectionnez le modèle dans le showroom puis cliquez sur Reload. Vérifiez la peinture et les matériaux."));
            content.Children.Add(Ams2Page.Caption("Upload envoie la livrée pour approbation. La publication et l’accès en course dépendent des conditions de LMU."));
            if (LmuDirectDelivery.Backups(Destination(), LmuDirectDelivery.BackupStore).Length != 0)
                content.Children.Add(ActionButton("Restaurer la livrée précédente",Restore));
            if (car != null && source is { } copy)
                content.Children.Add(LiveryButton("Modifier dans ODL", () =>
                {
                    edit = () => EditReceivedCopy(copy.Name,copy.Paint,tga:true);
                    dialog.Close(false);
                }));
            content.Children.Add(ActionButton("Retour à la préparation",Choose));
            page.Notice.Text = warning;
            advance = () =>
            {
                if (!LiveryProcessGuard.IsRunning("Le Mans Ultimate")) WorkshopCatalog.LaunchSteamGame("lmu");
                page.Notice.Text = "Dans le showroom, cliquez sur Reload pour lire la paire locale.";
                return Task.CompletedTask;
            };
        }
    }
}
