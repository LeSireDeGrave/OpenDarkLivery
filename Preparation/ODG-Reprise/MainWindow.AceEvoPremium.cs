// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using EvoChoice = OpenDarkLivery.Candidate.Services.AceEvoDelivery.DestinationChoice;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record EvoInstallDraft(AceEvoTarget? Target = null, string? Variant = null,
        IReadOnlyDictionary<string,byte[]>? Materials = null);

    private async Task<EvoInstallDraft?> ShowEvoPremium(Document? document, LiveryProject? project,
        EvoInstallDraft draft, AceEvoReceivedLivery? package)
    {
        var page = new Ams2Page(this, "", "Assetto Corsa EVO", "Evo");
        var dialog = page.Dialog;
        var content = page.Content;
        var next = page.Next;
        var profile = new AssettoCorsaEvoProfile();
        var remembered = document == null || project == null ? new GuidedDeliveryChoice() : LiveryGuideJournal.ReadDeliveryChoice(document.OdlId, project);
        draft = draft with { Target = draft.Target ?? remembered.EvoTarget, Variant = draft.Variant ?? remembered.Variant };
        var variant = project == null ? null : LiveryVariantChoice(project);
        if (variant != null && project != null && draft.Variant != null)
            variant.SelectedIndex = 1 + Array.FindIndex(project.Variants, v => v.Name == draft.Variant);
        var maps = draft.Materials;
        var source = package?.Choices.Count == 1 ? package.Choices[0] : null;
        var preferred = draft.Target ?? project?.AceEvo;
        EvoChoice? selected = null;
        var busy = false;
        var manual = false;
        var autoProceed = document != null;
        var previews = new List<Bitmap>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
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
        if (variant != null) variant.SelectionChanged += async (_, _) => await Run(Choose);
        await Run(Choose);
        var switchToManual = await showing;
        if (edit != null) await edit();
        return switchToManual && project != null ? new(selected?.Target(project.GuideHash) ?? preferred, Variant()?.Name, maps) : null;

        string Title() => source?.ToString() ?? Variant()?.LiveryName ?? document!.LiveryName;
        LiveryVariant? Variant() => project == null ? null : SelectedLiveryVariant(project, variant!);
        string Root() => EvoGarageRoot() ?? throw new IOException(AceEvoGarage.SaveHelp);
        static string Label(EvoChoice choice) => AceEvoGarage.Vehicle(choice.Car.Model)?.Label ?? choice.Car.Model;
        static string Identifier(EvoChoice choice) => choice.Car.Id.ToString("D")[..8];
        void ClearPreviews()
        {
            foreach (var preview in previews) preview.Dispose();
            previews.Clear();
        }

        Bitmap? Preview(byte[]? bytes)
        {
            if (bytes == null) return null;
            try
            {
                AceEvoTextures.VerifyPng(AceEvoTextures.Thumbnail, bytes, 0, 0, null);
                using var input = new MemoryStream(bytes, false);
                var result = Bitmap.DecodeToWidth(input, 240);
                previews.Add(result);
                return result;
            }
            catch (Exception ex) when (IsTargetError(ex) || ex is ArgumentException) { return null; }
        }

        Bitmap? InstalledPreview(EvoChoice choice)
        {
            if (choice.Snapshot.Files?.ContainsKey(AceEvoTextures.Thumbnail) != true) return null;
            try
            {
                using var input = ReceivedLiveryFiles.OpenLocal(Path.Combine(choice.Snapshot.Destination, AceEvoTextures.Thumbnail));
                if (input.Length > AceEvoTextures.MaxFile) return null;
                var bytes = new byte[(int)input.Length];
                input.ReadExactly(bytes);
                return Preview(bytes);
            }
            catch (Exception ex) when (IsTargetError(ex)) { return null; }
        }

        void Current()
        {
            if (document != null && (!ReferenceEquals(document, DeliveryDocument) || !ReferenceEquals(document.Livery, project)))
                throw new IOException("Le projet a changé. Rouvrez l’installation.");
        }

        async Task Run(Func<Task> work)
        {
            if (busy) return;
            busy = true;
            page.Actions.IsEnabled = content.IsEnabled = false;
            page.Notice.Text = "";
            try { Current(); await work(); }
            catch (Exception error) { page.Notice.Text = error.Message; page.Notice.BringIntoView(); }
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
            page.Status.Text = page.Notice.Text = "";
            page.Close.Content = step == 2 ? "Terminer" : "Annuler";
            next.IsEnabled = step != 0;
            next.Content = "Continuer";
            page.Back.IsVisible = step == 1;
            back = Choose;
            page.Vehicle.Text = "Assetto Corsa EVO";
        }

        Task Launch()
        {
            if (!AceEvoDelivery.IsRunning()) WorkshopCatalog.LaunchSteamGame("acevo");
            page.Notice.Text = "Ouvrez Mes voitures et choisissez la voiture sauvegardée.";
            return Task.CompletedTask;
        }

        async Task Choose()
        {
            Page(0);
            advance = Prepare;
            if (manual) content.Children.Add(ActionButton("Installation guidée", () => { manual = false; return Choose(); }));
            if (package != null && source == null)
            {
                content.Children.Add(WorkshopHeading("Quelle livrée du paquet ?", 18));
                foreach (var item in package.Choices)
                {
                    var card = Ams2Page.Card(item.Name, item.Model == null ? "Choisir la voiture" :
                        AceEvoGarage.Vehicle(item.Model)?.Label ?? item.Model, item.Name,
                        Preview(item.Images.GetValueOrDefault(AceEvoTextures.Thumbnail)));
                    card.Click += async (_, _) => await Run(() => { source = item; selected = null; preferred = null; return Choose(); });
                    content.Children.Add(card);
                }
                return;
            }
            if (package?.Choices.Count > 1)
            {
                page.Back.IsVisible = true;
                back = () => { source = null; return Choose(); };
            }
            var preview = Preview((source?.Images ?? maps)?.GetValueOrDefault(AceEvoTextures.Thumbnail));
            content.Children.Add(Ams2Page.Line("image", LiveryLabel(Title()), preview));
            if (variant?.IsVisible == true) content.Children.Add(variant);
            var options = new WrapPanel();
            options.Children.Add(ActionButton("Actualiser le garage", Choose));
            options.Children.Add(ActionButton("Ouvrir EVO", Launch));
            if (project != null)
                options.Children.Add(LiveryButton("Configurer ou exporter manuellement", () => dialog.Close(true)));
            if (project != null)
            {
                options.Children.Add(ActionButton("Joindre les cartes PNG…", async () =>
                {
                    var folder = await PickLiveryDirectory(dialog, "Cartes PNG facultatives AC EVO", null);
                    if (folder == null) return;
                    maps = await RunLiveryIo(() => AceEvoTextures.ReadOptional(folder, project));
                    await Choose();
                }));
                if (maps != null)
                    options.Children.Add(ActionButton("Retirer les cartes jointes", () => { maps = null; return Choose(); }));
            }
            var heading = WorkshopHeading("Quelle voiture sauvegardée ?", 18);
            content.Children.Add(heading);
            var list = new StackPanel { Spacing = 6 };
            content.Children.Add(list);
            content.Children.Add(options);
            var restore = ActionButton("Restaurer une version…", PrepareRestore);
            restore.IsVisible = false;
            content.Children.Add(restore);
            var root = EvoGarageRoot();
            var previous = selected?.Car.Id ?? preferred?.CarGuid;
            selected = null;
            if (root == null) { page.Status.Text = ""; page.Notice.Text = AceEvoGarage.SaveHelp; return; }
            var garage = await RunLiveryIo(() => AceEvoGarage.Read(root));
            var model = project != null ? AceEvoGarage.NativeId(project.Vehicle) : source!.ResolveModel(garage);
            if (project != null && model == null)
            {
                page.Notice.Text = "Le modèle du projet ne possède pas d’identifiant EVO vérifié. Utilisez l’export manuel ou associez le gabarit correspondant.";
                return;
            }
            if (project != null && preferred != null &&
                (preferred.NativeModel != model || !preferred.IsValid(project.GuideHash)))
            {
                previous = null;
                preferred = null;
                page.Notice.Text = "L’association précédente ne correspond plus au modèle ou au gabarit. Choisissez une sauvegarde compatible.";
            }
            if (model != null) page.Vehicle.Text += "  ·  " + (AceEvoGarage.Vehicle(model)?.Label ?? model);
            else heading.Text = "À quel modèle cette livrée est-elle destinée ?";
            var matches = garage.Where(c => (model == null || c.Model == model) && c.CanAssociate).ToArray();
            var title = Title();
            Guid? documentId = document == null ? null : PackageIdentity(document, Variant());
            var choices = new List<EvoChoice>();
            var blocked = new List<string>();
            await RunLiveryIo(() =>
            {
                foreach (var car in matches)
                {
                    try
                    {
                        if (garage.Count(other => other.Id == car.Id) != 1)
                            throw new IOException("Cette voiture apparaît dans plusieurs profils EVO.");
                        choices.Add(AceEvoDelivery.Select(root, car, documentId ?? source!.Project(car.Id), title, allowReplacement: true));
                    }
                    catch (Exception error) when (IsTargetError(error)) { blocked.Add(error.Message); }
                }
                return true;
            });
            if (choices.Count == 0)
            {
                page.Notice.Text = string.Join("\n", blocked.Distinct().Take(2).Append(AceEvoGarage.SaveHelp));
                list.Children.Add(ActionButton("Créer une autre sauvegarde compatible dans EVO", Launch));
                list.Children.Add(Ams2Page.Caption("Sauvegardez une finition standard, fermez le jeu puis utilisez Actualiser le garage. L'export manuel reste disponible."));
                return;
            }
            var manualInfo = Ams2Page.Caption("");
            var cards = new Dictionary<EvoChoice,Button>();
            foreach (var choice in choices)
            {
                var info = choice.Snapshot.ReplacesExternal ? "Remplacer la livrée externe avec sauvegarde" :
                    choice.Snapshot.Files != null ? "Mettre à jour" : "Nouvelle livrée";
                var subtitle = $"{info} · {choice.Car.SavedUtc.ToLocalTime():g} · {Identifier(choice)}";
                var card = Ams2Page.Card(Label(choice), subtitle, choice.Car.ToString(), InstalledPreview(choice));
                card.Name = "EvoCar_" + Identifier(choice);
                cards.Add(choice, card);
                card.Click += (_, _) => Select(choice);
                list.Children.Add(card);
            }
            var safeChoices = choices.Where(c => !c.Snapshot.ReplacesExternal).ToArray();
            var suggestion = safeChoices.FirstOrDefault(c => c.Car.Id == previous)
                ?? safeChoices.FirstOrDefault(c => c.Car.Id == source?.SourceCar);
            if (suggestion == null && model != null && choices.Count == 1 && safeChoices.Length == 1) suggestion = safeChoices[0];
            if (suggestion != null) Select(suggestion);
            if (blocked.Count > 0) list.Children.Add(Ams2Page.Caption(
                "Les autres sauvegardes sont déjà utilisées ou indisponibles. Seules les destinations compatibles sont proposées."));
            if (manual) content.Children.Add(manualInfo);
            if (autoProceed && suggestion != null && project != null &&
                GuidedInstallationPolicy.HasDefiniteVariant(project, draft.Variant) && !AceEvoDelivery.IsRunning())
            {
                autoProceed = false;
                await Prepare();
            }

            void Select(EvoChoice choice)
            {
                selected = choice;
                foreach (var (candidate, card) in cards) Ams2Page.Select(card, candidate == choice);
                next.IsEnabled = true;
                restore.IsVisible = choice.Snapshot.Files != null && !choice.Snapshot.ReplacesExternal;
                Describe(choice);
                page.Fit();
            }

            void Describe(EvoChoice choice)
            {
                var details = $"{choice.Car.Model} · {choice.Car.Id:D}\n{choice.Snapshot.Destination}\n"
                    + AceEvoGarage.CompatibilityLabel(choice.Car.Status)
                    + (maps != null ? "\n" + string.Join(", ", maps.Keys) : "");
                page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
                manualInfo.Text = details;
            }
        }

        string? Key()
        {
            if (document == null || Variant() != null) return null;
            try { return LiveryGuideJournal.Key(document); }
            catch (InvalidDataException) { return null; }
        }

        EvoChoice Selection() => selected ?? throw new IOException("Choisissez une voiture du garage.");

        async Task Prepare()
        {
            var choice = Selection();
            var root = Root();
            var expected = choice.Snapshot;
            if (document != null && expected.Owner.Project != PackageIdentity(document, Variant()))
                throw new IOException("Pilote modifié. Actualisez le garage avant de continuer.");
            var target = choice.Target(project?.GuideHash ?? "");
            var key = Key();
            var title = Title();
            var label = title;
            var item = source;
            var transfer = project == null ? null : project with { AceEvo = target };
            if (AceEvoDelivery.IsRunning()) throw new IOException("Fermez Assetto Corsa EVO puis cliquez sur Continuer.");
            page.Status.Text = "Préparation et vérification de la livrée…";
            Dictionary<string,byte[]> files;
            if (document != null && transfer != null)
            {
                var errors = PrepareLiveryPaint(document, transfer, profile, Variant(), out var paint, out _);
                if (errors.Count != 0 || paint == null) throw new IOException(string.Join("\n", errors));
                var output=await FinishOutput(document,transfer,Variant(),null,maps);
                files = await RunLiveryIo(() => AceEvoTextures.Encode(transfer, paint, output.Materials));
                await CheckInstallationInSandbox(document, transfer, profile, root, expected.Destination, files, key);
            }
            else if (item != null && package != null)
            {
                files = await RunLiveryIo(() =>
                {
                    package.Verify(expected.Destination);
                    var prepared = item.Prepare(choice.Car);
                    LiveryGuideTransfer.VerifyEvo(root, target, expected.Owner.Project, title, prepared);
                    return prepared;
                });
            }
            else throw new IOException("Choisissez une livrée.");
            Current();
            Page(1);
            page.Vehicle.Text += "  ·  " + Label(choice);
            var update = expected.Files != null;
            content.Children.Add(WorkshopHeading(expected.ReplacesExternal ? "Remplacer cette livrée externe ?" :
                update ? "Mettre à jour ma livrée ?" : "Installer ma livrée ?", 18));
            if(document?.Finishes!=null)content.Children.Add(LiveryLabel(FinishNotice("acevo")));
            var thumbnail = files.GetValueOrDefault(AceEvoTextures.Thumbnail);
            content.Children.Add(Ams2Page.Line("car", LiveryLabel((document == null ? label + "\n" : "") + $"{Label(choice)} · {Identifier(choice)}"), Preview(thumbnail)));
            var editName = page.EditName(document,Variant());
            var description = expected.Destination + "\n" + LiveryGuideTransfer.Describe(
                files.Keys.Append(AceEvoDelivery.OwnerFile), expected.Files);
            page.Details(LiveryLabel(description));
            content.Children.Add(DeliveryDestination(expected.Destination,update ? null : editName,
                value => AceEvoDelivery.Destination(root,expected.Owner.Project,value)));
            content.Children.Add(Ams2Page.Line("shield", LiveryLabel(update ?
                "La version actuelle sera sauvegardée avant la mise à jour." :
                "Une nouvelle livrée sera ajoutée. La voiture sauvegardée sera conservée.")));
            if (expected.ReplacesExternal)
                content.Children.Add(LiveryLabel($"Livrée externe concernée · {Path.GetFileName(expected.Destination)}. Son dossier complet et son identifiant seront conservés dans la sauvegarde."));
            if (choice.Car.Status == AceEvoGarage.Compatibility.Conditional)
                content.Children.Add(Ams2Page.Caption("Finition standard détectée. Vérifiez le rendu dans EVO."));
            Confirm(expected.ReplacesExternal ? "Remplacer et sauvegarder" : update ? "Mettre à jour ma livrée" : "Installer ma livrée", async () =>
            {
                var displayName = page.ReadName();
                if (!update && document != null && displayName != title)
                {
                    var renamed = AceEvoDelivery.Inspect(root,expected.Owner.Project,displayName,expected.Owner.Car);
                    if (renamed.Files != null) throw new IOException("Destination occupée. Actualisez le garage.");
                    expected = renamed;
                    title = displayName;
                }
                if (Root() != root) throw new IOException("Le garage a changé. Actualisez les voitures.");
                var backup = await RunLiveryIo(() =>
                {
                    package?.Verify(expected.Destination);
                    choice.Check(root);
                    return AceEvoDelivery.Install(root, title, expected, target, files);
                });
                timer.Stop();
                await page.CompleteInstallation(expected.Destination, () =>
                {
                var result = expected.Destination + (backup == null ? "" : "\nSauvegarde · " + backup);
                var savedChoice = document != null && project != null ? SaveGuidedChoice(document, project, new(root, Variant()?.Name ?? "", target)) : "";
                if (document != null && project != null && Variant() == null && project.AceEvo != target)
                {
                    UpdateLiveryMetadata(document, project with { AceEvo = target }, "Voiture sauvegardée AC EVO");
                    project = document.Livery;
                    key = Key();
                }
                var nameWarning = Ams2Page.RememberInstallation(() => page.RememberName(this,document,displayName));
                project = document?.Livery ?? project;
                key = Key();
                var warning = nameWarning + (document != null && project != null ? RecordGuideInstall(document, project, key, result) : "");
                Finish(choice, "Fichiers installés", result, warning + savedChoice, backup != null, thumbnail, source);
                return Task.CompletedTask;
                });
            });
        }

        async Task PrepareRestore()
        {
            var choice = Selection();
            var root = Root();
            var title = Title();
            var snapshot = await RunLiveryIo(() => AceEvoDelivery.Inspect(root, choice.Snapshot.Owner.Project, title, choice.Car.Id));
            var versions = await RunLiveryIo(() => AceEvoDelivery.BackupPaths(root, snapshot)
                .Select(p => new EvoBackup(p, Directory.GetCreationTime(p))).ToArray());
            if (versions.Length == 0) throw new IOException("Aucune sauvegarde compatible pour cette livrée.");
            var picker = new ComboBox { ItemsSource = versions, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(picker, "Sauvegarde AC EVO");
            Page(1);
            page.Vehicle.Text += "  ·  " + Label(choice);
            page.Details(LiveryLabel(snapshot.Destination));
            content.Children.Add(WorkshopHeading("Restaurer la livrée précédente ?", 18));
            content.Children.Add(Ams2Page.Line("car", LiveryLabel($"{Label(choice)} · {Identifier(choice)}")));
            content.Children.Add(picker);
            content.Children.Add(LiveryLabel("La version actuelle sera sauvegardée avant la restauration."));
            Confirm("Restaurer", async () =>
            {
                var backup = (picker.SelectedItem as EvoBackup)?.Path ?? throw new IOException("Choisissez une version.");
                var recovery = await RunLiveryIo(() =>
                {
                    choice.Check(root);
                    var previous = AceEvoDelivery.InspectBackup(root, snapshot, backup);
                    return AceEvoDelivery.Restore(root, title, snapshot, backup, previous);
                });
                var warning = document == null ? "" : UpdateGuideEvidence(document, Key(),
                    log => log with { Installation = null, Observation = null });
                Finish(choice, "Version restaurée", snapshot.Destination + "\nSauvegarde · " + recovery, warning, true, null);
            });
        }

        void Confirm(string text, Func<Task> action)
        {
            next.Content = text;
            advance = action;
            CheckGame();
            timer.Start();
        }

        void CheckGame()
        {
            next.IsEnabled = !AceEvoDelivery.IsRunning();
            page.Status.Text = next.IsEnabled ? "" : "Fermez Assetto Corsa EVO. ODL détectera sa fermeture.";
        }

        void Finish(EvoChoice choice, string title, string details, string warning, bool restore, byte[]? thumbnail,
            AceEvoReceivedLivery.Choice? copy = null)
        {
            Page(2);
            advance = Launch;
            next.Content = "Voir ma voiture dans EVO";
            page.Vehicle.Text += "  ·  " + Label(choice);
            page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
            content.Children.Add(Ams2Page.Line("ok", WorkshopHeading(title, 18)));
            content.Children.Add(Ams2Page.Line("car", LiveryLabel($"{Label(choice)} · {Identifier(choice)}\n"
                + Path.GetFileName(choice.Snapshot.Destination)), Preview(thumbnail)));
            content.Children.Add(LiveryLabel("Dans Mes voitures, ouvrez la voiture sauvegardée. Vérifiez la livrée dans la personnalisation puis en piste."));
            if (restore) content.Children.Add(ActionButton("Restaurer la livrée précédente", PrepareRestore));
            if (copy != null)
            {
                content.Children.Add(LiveryButton("Modifier dans ODL", () =>
                {
                    edit = () => EditReceivedCopy(copy.Name, copy.Images[AceEvoTextures.Color], png: true);
                    dialog.Close(false);
                }));
            }
            content.Children.Add(ActionButton("Retour à la préparation", Choose));
            page.Notice.Text = warning;
        }
    }
}
