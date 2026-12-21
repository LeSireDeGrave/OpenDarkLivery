// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private const string GuideCaption = "Comment créer ma livrée ?";
    private static readonly string[] GuideSteps =
        ["Choisir la voiture", "Préparer la peinture", "Décorer", "Vérifier", "Exporter", "Installer", "Voir dans le jeu"];
    private Window? _liveryGuide;
    private Action? _refreshLiveryGuide;

    private async void ShowWorkshopLiveryGuide()
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document) return;
        if (project.Game == "studio3d")
        {
            await ShowMessage(GuideCaption, "Aucun simulateur associé à ce projet.");
            return;
        }
        OpenLiveryGuide(project.Game, document);
    }

    private void OpenLiveryGuide(string game, Document? document = null, int? requestedStep = null)
    {
        _liveryGuide?.Close();
        var window = LiveryDialog(GuideCaption, out var body);
        window.Width = 545;
        window.Height = 545;
        var id = document?.OdlId;
        var initial = document?.Livery;
        var instructions = LiveryGuideInstructions.For(game);
        var step = requestedStep ?? (initial == null ? 0 : 1);
        var initialized = false;
        _liveryGuide = window;
        _refreshLiveryGuide = () => Render();
        window.Activated += (_, _) => Render();
        window.Closed += (_, _) => { if (_liveryGuide == window) { _liveryGuide = null; _refreshLiveryGuide = null; } };
        Render();
        window.Show(this);

        LiveryProject? Current() => document is { Livery: { } live } && ReferenceEquals(_viewModel?.Document, document)
            && document.OdlId == id && live.Game == game
            && live.Vehicle == initial?.Vehicle && live.VehicleClass == initial?.VehicleClass ? live : null;

        void Navigate(int value)
        {
            step = value;
            if (Current() is { } project)
            {
                try { LiveryGuideJournal.SaveStep(id!.Value, project, step); }
                catch (Exception failure) { Render(failure.Message); return; }
            }
            Render();
        }

        void Render(string notice = "")
        {
            var project = Current();
            var vehicle = project == null ? null : WorkshopCatalog.Resolve(game, project.VehicleClass, project.Vehicle);
            var evidence = new LiveryGuideEvidence();
            if (project != null)
            {
                try
                {
                    evidence = LiveryGuideJournal.Read(id!.Value, LiveryGuideJournal.Key(document!));
                    if (!initialized && requestedStep == null)
                    {
                        var saved = LiveryGuideJournal.ReadStep(id.Value, project);
                        if (saved >= 0) step = Math.Clamp(saved, 0, GuideSteps.Length - 1);
                    }
                }
                catch (Exception err) { notice = "Suivi indisponible. " + err.Message; }
            }
            initialized = true;
            body.Children.Clear();
            body.Children.Add(WorkshopSecondary(LiveryGames.Get(game).Name + (vehicle == null ? "" : $" · {vehicle.Label} · {vehicle.DisplayCategory}")));
            body.Children.Add(new ProgressBar { Minimum = 0, Maximum = GuideSteps.Length, Value = step + 1, Height = 4 });
            body.Children.Add(WorkshopHeading($"{step + 1}/{GuideSteps.Length} · {GuideSteps[step]}"));
            switch (step)
            {
                case 0:
                    Text(vehicle == null ? "Sélectionnez la catégorie puis le modèle exact sur les cartes." :
                        $"Ce projet est associé à {vehicle.Label}. Gabarit : {project!.Template}.");
                    if (vehicle == null) Action("Revenir aux cartes", window.Close);
                    break;
                case 1:
                    Text(instructions.Template);
                    if (game != LibreCorsaProfile.GameId)
                        Text(project?.Paint == null
                            ? "Masque complet de carrosserie non vérifié. Chargez un masque adapté à cet atlas ou délimitez les seules zones que vous pouvez confirmer. Vous pouvez continuer à décorer."
                            : "La peinture utilise les zones confirmées de ce projet. La couverture complète de la carrosserie reste non vérifiée.");
                    if (project != null) Action("Peindre ma voiture", () => { SetArtworkView(ArtworkView.Creation); OpenPaintProperties(); });
                    break;
                case 2:
                    Text("Passez en Création pour ajouter des bandes, un numéro ou un logo. Gabarit UV superpose les repères de placement. Export final affiche la composition sans repères.");
                    if (project != null) Action("Ouvrir Création", () => { SetArtworkView(ArtworkView.Creation); Activate(); });
                    break;
                case 3:
                    Text(instructions.Verify);
                    if (project != null)
                    {
                        Text(GuidePreflight(document!, project));
                        if (game is "ams2" or "acevo" or "acr" or "iracing")
                            Action("Configurer la cible", () => OnLiveryGameOptions(null, new Avalonia.Interactivity.RoutedEventArgs()));
                        Action("Ouvrir Préflight", () => OpenLiveryDelivery(LiveryDeliveryIntent.Preflight));
                    }
                    break;
                case 4:
                    Text(instructions.Files);
                    if (project != null) Action("Préparer les fichiers", () => OpenLiveryDelivery(LiveryDeliveryIntent.Export));
                    break;
                case 5:
                    Text(instructions.Install);
                    if (project != null)
                    {
                        Text(GuidePreflight(document!, project));
                        Action("Choisir l’installation", () => OpenLiveryDelivery(LiveryDeliveryIntent.Install));
                    }
                    break;
                case 6:
                    Text(instructions.Play);
                    if (evidence.Installation is { } delivery) Text(delivery.Details);
                    if (game is "ams2" or "lmu" or "acr" or "acevo" or "ac" or "pmr")
                    {
                        if (WorkshopCatalog.SteamInstallation(game) != null)
                            Action("Lancer depuis Steam", () =>
                            {
                                try { WorkshopCatalog.LaunchSteamGame(game); }
                                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception)
                                { Render(failure.Message); }
                            });
                        else Text("Installation Steam non détectée. Lancez le jeu depuis votre bibliothèque Steam.");
                    }
                    if (project != null)
                        body.Children.Add(LiveryRow(
                            WorkshopButton("Je vois ma livrée", () => _ = Observe(true)),
                            WorkshopButton("Elle ne s’affiche pas", () => _ = Observe(false))));
                    break;
            }
            if (initial != null && project == null) Text("Ce projet n’est plus ouvert. Rouvrez le guide depuis l’atelier actif.");
            if (step is 1 or 6 && WorkshopCatalog.OfficialSource(game) is { } source)
                body.Children.Add(LiveryButton("Documentation du jeu", async () =>
                {
                    if (!await window.Launcher.LaunchUriAsync(source)) Render("La documentation n’a pas pu être ouverte.");
                }));
            if (project != null)
            {
                var proof = new StackPanel { Spacing = 4 };
                proof.Children.Add(LiveryLabel("Export technique vérifié · " + EvidenceText(evidence.Export)));
                proof.Children.Add(LiveryLabel("Installation isolée vérifiée · " + EvidenceText(evidence.Isolated)));
                proof.Children.Add(LiveryLabel("Installation active autorisée · " + EvidenceText(evidence.Installation)));
                var observation = evidence.Observation;
                proof.Children.Add(LiveryLabel("Rendu en jeu · " + (observation == null ? "Non testé"
                    : (observation.Visible ? "Confirmé par vous" : "Échec signalé") + $" · {observation.GameVersion} · {observation.At:g}")));
                if (observation != null)
                {
                    if (!string.IsNullOrWhiteSpace(observation.Details)) proof.Children.Add(LiveryLabel(observation.Details));
                    if (observation.Capture != null)
                        proof.Children.Add(LiveryButton("Ouvrir la capture locale", async () =>
                        {
                            if (!await window.Launcher.LaunchUriAsync(new Uri(observation.Capture)))
                                await ShowMessage("Capture", observation.Capture);
                        }));
                }
                body.Children.Add(new Expander { Header = "Suivi de la livrée maître", Content = proof, IsExpanded = step == 6 });
            }
            if (notice.Length > 0) Text(notice);
            var back = WorkshopButton("Précédent", () => Navigate(step - 1));
            back.IsEnabled = step > 0;
            var next = WorkshopButton("Suivant", () => Navigate(step + 1));
            next.IsEnabled = step < GuideSteps.Length - 1;
            body.Children.Add(LiveryRow(back, next, WorkshopButton("Fermer", window.Close)));
            void Text(string value) => body.Children.Add(LiveryLabel(value));
            void Action(string caption, Action run) => body.Children.Add(WorkshopButton(caption, () =>
            {
                if (initial == null || Current() != null) run();
                else Render();
            }, major: true));
        }

        async Task Observe(bool visible)
        {
            if (Current() == null || id == null) return;
            try
            {
                var key = LiveryGuideJournal.Key(document!);
                var verdict = LiveryDialog(visible ? "Confirmer le rendu en jeu" : "Consigner le problème", out var form);
                verdict.Height = 480;
                var version = LiveryField(form, "Version du simulateur", "");
                var note = LiveryField(form, visible ? "Observation (facultative)" : "Qu’est-ce qui manque ou s’affiche mal ?", "");
                var selected = LiveryLabel("Aucune capture jointe.");
                string? source = null;
                form.Children.Add(WorkshopSecondary(instructions.Verify));
                form.Children.Add(selected);
                form.Children.Add(LiveryButton("Joindre une capture…", async () =>
                {
                    var files = await verdict.StorageProvider.OpenFilePickerAsync(new() { Title = "Capture en jeu",
                        AllowMultiple = false, FileTypeFilter = [WorkshopThumbnailFiles] });
                    source = files.SingleOrDefault()?.TryGetLocalPath() ?? source;
                    selected.Text = source == null ? "Aucune capture jointe." : Path.GetFileName(source);
                }));
                var issue = LiveryLabel("");
                form.Children.Add(issue);
                form.Children.Add(LiveryRow(WorkshopButton("Consigner", () =>
                {
                    if (string.IsNullOrWhiteSpace(version.Text) || visible && source == null || !visible && string.IsNullOrWhiteSpace(note.Text))
                    {
                        issue.Text = visible ? "Indiquez la version du jeu et joignez une capture de la bonne voiture."
                            : "Indiquez la version du jeu et décrivez le problème observé.";
                        return;
                    }
                    verdict.Close(true);
                }, true), LiveryButton("Annuler", () => verdict.Close(false))));
                if (!await verdict.ShowDialog<bool>(window) || Current() == null || LiveryGuideJournal.Key(document!) != key) return;
                var capture = source == null ? null : LiveryGuideJournal.Attach(id.Value, source);
                var observation = new LiveryGuideObservation(DateTimeOffset.Now, visible, version.Text!.Trim(), note.Text?.Trim() ?? "", capture);
                LiveryGuideJournal.Update(id.Value, key, log => log with { Observation = observation });
                LiveryGuideJournal.SaveStep(id.Value, document!.Livery!, 6);
                Render();
            }
            catch (Exception err) { Render(err.Message); }
        }
    }

    private static string EvidenceText(LiveryGuideEvent? proof) =>
        proof == null ? "Non testé" : $"{proof.At:g} · {proof.Details}";

    private string GuidePreflight(Document document, LiveryProject project)
    {
        try
        {
            var profile = LiveryGames.Get(project);
            var errors = CheckLivery(document, project, profile, out _, out _);
            return $"Gabarit · {project.Template}\n{profile.Status}\n" + (errors.Count == 0
                ? "Contrôles du projet réussis. Fichiers attendus · " + string.Join(", ", profile.TextureNames(project))
                : string.Join("\n", errors)) + "\n" + GuideDestination(document, project).Note;
        }
        catch (Exception err) { return err.Message; }
    }

    private (string? Root, string? Destination, string Note) GuideDestination(Document document, LiveryProject project,
        string? selectedRoot = null)
    {
        var profile = LiveryGames.Get(project);
        try
        {
            var root = selectedRoot ?? (profile switch
            {
                Automobilista2Profile => _ams2Root ?? profile.DetectRoot(),
                LeMansUltimateProfile => WorkshopCatalog.InstalledRoot(profile),
                _ => profile.DetectRoot()
            });
            if (profile is AssettoCorsaEvoProfile)
            {
                var native = AceEvoGarage.NativeId(project.Vehicle);
                root = EvoGarageRoot();
                if (root == null || native == null || !AceEvoGarage.Read(root).Any(car => car.Model == native && car.CanAssociate))
                    return (root, null, "SavedCar compatible manquant. " + AceEvoGarage.SaveHelp);
                var car = AceEvoGarage.Find(root, project.AceEvo);
                if (car == null) return (root, null, "Associez une sauvegarde compatible dans Options du jeu.");
                var evo = AceEvoDelivery.Inspect(root, document.OdlId, document.LiveryName, car.Id);
                return (root, evo.Destination, $"Cible vérifiée · {evo.Destination}");
            }
            if (profile is PmrProfile)
            {
                var mods = selectedRoot ?? PmrLivery.Mods;
                PmrLivery.CheckMods(mods);
                var target = Path.Combine(mods, $"PMR1_odl_{document.OdlId:N}.zip");
                return (mods,target,"Paquet local · "+target);
            }
            if (!profile.CanInstall) return (root, null, profile.Status);
            if (root == null) return (null, null, "Dossier du simulateur introuvable. Choisissez la racine réelle pour vérifier la destination.");
            if (profile is LibreCorsaProfile)
            {
                var target = LibreCorsaDelivery.Inspect(root, document.OdlId);
                return (root, target.Path, $"Cible vérifiée · {target.Path}");
            }
            if (profile is Automobilista2Profile ams2)
            {
                var build = Ams2SlotCatalog.ReadBuild(root);
                var slot = Ams2SlotCatalog.Read(root, ams2.Car, project.Ams2ObservedSlot).FirstOrDefault(value => value.Id == project.Ams2Slot);
                if (slot == null) return (root, null, $"Build Steam · {build}\nChoisissez un slot vérifié dans Installer la livrée.");
                var ams2Destination = ams2.Destination(root, project);
                return (root, ams2Destination, $"Cible vérifiée · {ams2Destination}\nBuild Steam · {build}\nSlot · {slot}");
            }
            var destination = profile.Destination(root, project);
            return (root, destination, $"Cible vérifiée · {destination}");
        }
        catch (Exception error) { return (null, null, error.Message); }
    }

    private string UpdateGuideEvidence(Document document, string? key, Func<LiveryGuideEvidence, LiveryGuideEvidence> change)
    {
        if (key == null) return "";
        try { LiveryGuideJournal.Update(document.OdlId, key, change); }
        catch (Exception err) { return "\nLe suivi local n’a pas pu être enregistré. " + err.Message; }
        _refreshLiveryGuide?.Invoke();
        return "";
    }

    private Task<bool> ConfirmGuideInstall(LiveryProject project, string destination, IEnumerable<string> names,
        IReadOnlyDictionary<string, string?>? expected, string details, string restoration)
    {
        var replace = expected?.Any(pair => pair.Value != null) == true;
        var action = replace ? "Mettre à jour la livrée" : "Installer une nouvelle livrée";
        var dialog = LiveryDialog(action, out var body);
        dialog.Height = 550;
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        body.Children.Add(WorkshopHeading(vehicle.Label));
        body.Children.Add(LiveryLabel($"{LiveryGames.Get(project).Name} · {vehicle.DisplayCategory}\nGabarit · {project.Template}"));
        if (project.Identity is { } identity) body.Children.Add(LiveryLabel(identity.Name));
        body.Children.Add(DeliveryDestination(destination));
        if (details.Length > 0) body.Children.Add(LiveryLabel(details));
        body.Children.Add(LiveryLabel(LiveryGuideTransfer.Describe(names, expected)));
        body.Children.Add(LiveryLabel(restoration));
        var cancel = LiveryButton("Annuler", () => dialog.Close(false));
        body.Children.Add(LiveryRow(WorkshopButton(action, () => dialog.Close(true), true), cancel));
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(this);
    }

    private async Task CheckInstallationInSandbox(Document document, LiveryProject project, LiveryGameProfile profile, string? root,
        string? destination, IReadOnlyDictionary<string, byte[]> files, string? key)
    {
        var id = document.OdlId;
        var title = document.LiveryName;
        await RunLiveryIo(() =>
        {
            LiveryGuideTransfer.VerifyIsolated(project, profile, root, destination, id, title, files);
            return true;
        });
        UpdateGuideEvidence(document, key, log => log with
        {
            Isolated = new(DateTimeOffset.Now, "Installation et restauration vérifiées en dossier isolé."
                + (destination == null ? "" : "\nCible examinée · " + destination))
        });
    }

    private async Task CompleteGuideInstall(Document document, LiveryProject project, string? key, string details, bool showGuide = true)
    {
        var warning = RecordGuideInstall(document, project, key, details);
        if (!showGuide)
        {
            CreationHint("Livrée installée. Les fichiers précédents sont disponibles dans Restaurer une version." + warning);
            return;
        }
        await ShowMessage("Livrée installée", details + "\n\n" + LiveryGuideInstructions.For(project.Game).Play + warning);
        if (ReferenceEquals(document.Livery, project)) OpenLiveryGuide(project.Game, document, requestedStep: 6);
    }

    private string RecordGuideInstall(Document document, LiveryProject project, string? key, string details)
    {
        var proof = new LiveryGuideEvent(DateTimeOffset.Now, details);
        return UpdateGuideEvidence(document, key, log =>
        {
            LiveryGuideJournal.SaveStep(document.OdlId, project, 6);
            return log with { Installation = proof, Observation = null };
        });
    }
}
