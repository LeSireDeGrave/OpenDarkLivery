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
        LiveryProject Project);
    private sealed record Ams2GuideTransfer(Ams2GuideTarget Target, Ams2Overrides.Transfer Transfer, Bc3Export? Bc3 = null);

    private async Task<Ams2InstallProgress?> ShowAms2InstallationGuide(Document document, LiveryProject project,
        Automobilista2Profile profile, Ams2Vehicle car)
    {
        var dialog = LiveryDialog("Installer la livrée", out var body);
        dialog.MinHeight = 180;
        var screen = Screens.ScreenFromWindow(this);
        dialog.MaxHeight = screen == null ? 720 : Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 72, 300, 720);
        dialog.Height = Math.Min(420, dialog.MaxHeight);
        var source = project;
        var notice = LiveryLabel("");
        var stepStatus = LiveryLabel("");
        var content = new StackPanel { Spacing = 10 };
        var next = WorkshopButton("Continuer", () => { }, major: true);
        next.Name = "Ams2GuideNext";
        var back = LiveryButton("Précédent", () => { });
        var manual = LiveryButton("Je le fais manuellement", () => dialog.Close(true));
        var close = LiveryButton("Quitter", () => dialog.Close(false));
        var actions = LiveryRow(back, next, manual, close);
        var scroll = (ScrollViewer)dialog.Content!;
        var footer = new StackPanel { Margin = new Avalonia.Thickness(20, 6, 20, 10), Spacing = 4,
            Children = { stepStatus, actions } };
        var layout = new Grid { RowDefinitions = new("*,Auto") };
        Grid.SetRow(footer, 1);
        dialog.Content = null;
        layout.Children.Add(scroll);
        layout.Children.Add(footer);
        dialog.Content = layout;
        body.Children.Add(LiveryLabel($"Installation guidée · {car.Name} ({project.VehicleClass})"));
        body.Children.Add(content);
        body.Children.Add(notice);

        Ams2InstallProgress state;
        try { state = LiveryGuideJournal.ReadAms2Install(document.OdlId, project); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            state = new();
            notice.Text = "Reprise indisponible. " + error.Message;
        }
        var artwork = Ams2ArtworkKey(document);
        state = state with
        {
            Step = Enum.IsDefined(state.Step) ? state.Step : Ams2InstallStep.Verify,
            Root = state.Root ?? _ams2Root ?? profile.DetectRoot(),
            Slot = state.Slot ?? project.Ams2Slot,
            Observation = state.Observation ?? project.Ams2ObservedSlot
        };
        if (state.CatalogueBatch || state.CatalogueChoice != null && state.Step <= Ams2InstallStep.Install)
            state = state with { Step = Ams2InstallStep.Slot, CatalogueBatch = false, CatalogueChoice = null,
                Slot = null, Observation = null, Number = null, ManualSlot = false };
        if (state.Step > Ams2InstallStep.Install && (state.Backup == null || artwork == null || state.Artwork != artwork))
            state = state with { Step = Ams2InstallStep.Verify, Backup = null, ThumbnailSource = null, ThumbnailBackup = null };

        var busy = false;
        var live = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        Bitmap? illustration = null;
        var catalogueThumbnails = new List<Bitmap>();
        Ams2LiveryCatalogue.Catalogue? catalogue = null;
        var catalogueNotice = "";
        Ams2GuideTransfer? pending = null;
        Button? closeGame = null;
        Func<Task>? advance = null;
        back.Click += async (_, _) => await Run(() => Go(state.Step switch
        {
            Ams2InstallStep.Launch => Ams2InstallStep.Slot,
            Ams2InstallStep.Slot => Ams2InstallStep.Detect,
            _ => (Ams2InstallStep)((int)state.Step - 1)
        }));
        next.Click += async (_, _) => { if (advance != null) await Run(advance); };
        timer.Tick += (_, _) => RefreshTransfer();
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Closed += (_, _) => { live = false; timer.Stop(); illustration?.Dispose(); DropThumbnails(); };
        dialog.Opened += async (_, _) => await OpenStep();
        var useManual = await dialog.ShowDialog<bool>(this);
        return useManual ? state : null;

        void Save(Ams2InstallProgress value)
        {
            state = value;
            var warning = SaveAms2Progress(document, project, value);
            if (warning.Length != 0) notice.Text = warning.Trim();
        }

        async Task Run(Func<Task> work)
        {
            if (busy || !live) return;
            busy = true;
            actions.IsEnabled = content.IsEnabled = false;
            notice.Text = "";
            try { await work(); }
            catch (Exception error) { notice.Text = error.Message; }
            finally
            {
                busy = false;
                actions.IsEnabled = content.IsEnabled = true;
                RefreshTransfer();
                FitAms2Dialog(dialog, body, footer);
            }
        }

        async Task Go(Ams2InstallStep step)
        {
            pending = null;
            notice.Text = "";
            Save(state with { Step = step });
            Render();
            if (step == Ams2InstallStep.Install) await PrepareInstall();
        }

        async Task OpenStep()
        {
            await Run(async () =>
            {
                if (state.Step > Ams2InstallStep.Detect)
                {
                    try { Root(); }
                    catch (Exception error) when (IsTargetError(error))
                    {
                        Save(state with { Step = Ams2InstallStep.Detect });
                        Render();
                        notice.Text = error.Message;
                        return;
                    }
                    if (state.Step >= Ams2InstallStep.Install)
                    {
                        Ams2GuideTarget target;
                        try { target = Target(); }
                        catch (Exception error) when (IsTargetError(error))
                        {
                            Save(state with { Step = Ams2InstallStep.Slot, Slot = null, Observation = null, CatalogueChoice = null,
                                Backup = null, ThumbnailBackup = null });
                            Render();
                            notice.Text = error.Message;
                            return;
                        }
                        if (state.Step > Ams2InstallStep.Install)
                        {
                            try
                            {
                                await RunLiveryIo(() => { VerifyInstalled(target); return true; });
                            }
                            catch (Exception error) when (IsTargetError(error))
                            {
                                Save(state with { Step = Ams2InstallStep.Verify, Backup = null, ThumbnailBackup = null });
                                Render();
                                notice.Text = error.Message;
                                return;
                            }
                        }
                    }
                }
                Render();
                if (state.Step == Ams2InstallStep.Install) await PrepareInstall();
            });
        }

        void Render()
        {
            content.Children.Clear();
            DropThumbnails();
            closeGame = null;
            illustration?.Dispose();
            illustration = null;
            scroll.Offset = default;
            advance = () => Go((Ams2InstallStep)((int)state.Step + 1));
            next.Content = "Continuer";
            next.IsVisible = true;
            next.IsEnabled = true;
            back.IsVisible = state.Step is > Ams2InstallStep.Verify and < Ams2InstallStep.View;
            stepStatus.Text = "";
            timer.Stop();
            var title = state.Step switch
            {
                Ams2InstallStep.Verify => "Vérifier la livrée",
                Ams2InstallStep.Detect => "Trouver Automobilista 2",
                Ams2InstallStep.Launch => "Afficher les identifiants",
                Ams2InstallStep.Locate => "Repérer l’identifiant en jeu",
                Ams2InstallStep.Slot => "Choisir la livrée à remplacer",
                Ams2InstallStep.Install => "Sauvegarder et installer",
                Ams2InstallStep.View => "Voir la voiture dans AMS2",
                _ => "Ajouter une miniature (facultatif)"
            };
            content.Children.Add(WorkshopHeading(title, 22));
            switch (state.Step)
            {
                case Ams2InstallStep.Verify: Verify(); break;
                case Ams2InstallStep.Detect: Detect(); break;
                case Ams2InstallStep.Launch: LaunchOptions(); break;
                case Ams2InstallStep.Locate: Locate(); break;
                case Ams2InstallStep.Slot: Slot(); break;
                case Ams2InstallStep.Install:
                    Text("Quittez AMS2. ODL vous montrera les fichiers concernés avant de vous demander de confirmer.");
                    closeGame = LiveryButton("Demander la fermeture d’AMS2", async () => await Run(() =>
                    {
                        notice.Text = Ams2SlotCatalog.RequestGameClose(Root())
                            ? "Fermeture demandée. Répondez à l’éventuelle confirmation dans AMS2."
                            : "Fermez AMS2 depuis son menu. ODL attendra la fermeture.";
                        return Task.CompletedTask;
                    }));
                    content.Children.Add(closeGame);
                    Action("Revérifier les fichiers", async () =>
                    {
                        Render();
                        await PrepareInstall();
                    });
                    next.Content = "Autoriser et installer";
                    next.IsEnabled = false;
                    advance = Install;
                    timer.Start();
                    break;
                case Ams2InstallStep.View:
                    Text($"Installation enregistrée.\nSauvegarde · {state.Backup}");
                    var installed = Ams2Overrides.ReadCustomSlots(Automobilista2Profile.OverrideDirectory(Root(), car), car)
                        .GetValueOrDefault(state.Slot ?? -1);
                    Text($"Dans AMS2, choisissez {car.Name} ({project.VehicleClass}), puis « {installed ?? "OpenDarkLivery"} ». Ouvrez le showroom et vérifiez les faces de la voiture.");
                    Action("Relancer AMS2", () => Launch(false));
                    Action("Préparer une autre installation", () =>
                    {
                        Save(state with { Backup = null, ThumbnailSource = null, ThumbnailBackup = null });
                        return Go(Ams2InstallStep.Verify);
                    });
                    next.Content = "Ajouter une miniature…";
                    close.Content = "Terminer";
                    break;
                case Ams2InstallStep.Thumbnail:
                    Text("Dans le showroom, cadrez la voiture de profil et prenez une capture Steam. Choisissez le fichier de la capture. ODL adapte son format à la miniature AMS2.");
                    Action("Choisir une capture…", PickThumbnail);
                    if (state.ThumbnailSource != null) Action("Reprendre la capture enregistrée", () => PreviewThumbnail(state.ThumbnailSource));
                    next.IsVisible = false;
                    close.Content = "Terminer";
                    break;
            }
            FitAms2Dialog(dialog, body, footer);
        }

        void Text(string text) => content.Children.Add(LiveryLabel(text));
        void DropThumbnails()
        {
            foreach (var thumbnail in catalogueThumbnails) thumbnail.Dispose();
            catalogueThumbnails.Clear();
        }
        void Action(string caption, Func<Task> command) =>
            content.Children.Add(LiveryButton(caption, async () => await Run(command)));

        LiveryVariant? Variant() => project.Variants.FirstOrDefault(item => item.Name == state.Variant);
        string? ReadKey()
        {
            try { return LiveryGuideJournal.Key(document); }
            catch (InvalidDataException) { return null; }
        }
        string Root()
        {
            var root = state.Root ?? throw new IOException("Choisissez le dossier Automobilista 2.");
            if (Ams2SlotCatalog.CheckInstallation(root, car).Build.Length == 0)
                throw new IOException("Build Steam AMS2 introuvable.");
            return root;
        }
        LiveryProject Selected() => project with { Ams2Slot = state.Slot, Ams2ObservedSlot = state.Observation };
        Ams2GuideTarget Target()
        {
            var root = Root();
            var selected = Selected();
            var slot = Ams2SlotCatalog.Read(root, car, state.Observation).FirstOrDefault(item => item.Id == state.Slot)
                ?? throw new IOException("Confirmez un identifiant valide pour ce véhicule et ce build.");
            Ams2GameLiveries.EnsureVerifiedForWrite(root, car, slot.Id);
            var active = Ams2Overrides.ReadCustomSlots(Automobilista2Profile.OverrideDirectory(root, car), car).GetValueOrDefault(slot.Id);
            var row = Ams2GameLiveries.Read(root, car).FirstOrDefault(item => item.Id == slot.Id);
            slot = new(slot.Id, active ?? (row?.SeenOverride == null ? row?.Name : null) ?? "Livrée vérifiée dans AMS2");
            return new(root, Ams2SlotCatalog.ReadBuild(root), profile.Destination(root, selected), slot, selected);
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

        void Verify()
        {
            var choice = LiveryVariantChoice(project);
            choice.SelectedIndex = Array.FindIndex(project.Variants, item => item.Name == state.Variant) + 1;
            var result = LiveryLabel("");
            content.Children.Add(choice);
            content.Children.Add(result);
            void Check()
            {
                try
                {
                    var selected = SelectedLiveryVariant(project, choice);
                    var errors = CheckLivery(document, project, profile, out _, out _, selected);
                    if (selected == null && LiveryPaintLeaves(document, project, null).Any(ContainsLiveryToken))
                        errors.Add("Choisissez une variante qui renseigne les variables de la livrée.");
                    var warnings = LiveryPaintLeaves(document, project, selected).OfType<ImageShape>()
                        .Select(image => KnownLiveryTexture.Warning(image.AvailablePixels, project)).OfType<string>().Distinct();
                    result.Text = string.Join("\n", (errors.Count == 0 ? new[] { "Préflight technique réussi." } : errors.AsEnumerable()).Concat(warnings));
                    next.IsEnabled = errors.Count == 0;
                }
                catch (Exception error) { result.Text = error.Message; next.IsEnabled = false; }
            }
            choice.SelectionChanged += (_, _) =>
            {
                Save(state with { Variant = SelectedLiveryVariant(project, choice)?.Name, Backup = null,
                    ThumbnailSource = null, ThumbnailBackup = null });
                Check();
            };
            Check();
            if (!next.IsEnabled) stepStatus.Text = "Corrigez la livrée ou changez de variante pour continuer.";
        }

        void Detect()
        {
            var status = LiveryLabel("");
            content.Children.Add(status);
            void VerifyRoot()
            {
                try { var root = Root(); status.Text = $"Installation détectée · build {Ams2SlotCatalog.ReadBuild(root)}\n{root}"; next.IsEnabled = true; }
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
            advance = () => Go(Ams2InstallStep.Slot);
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
            Text($"Dans la sélection des véhicules, ouvrez la catégorie {project.VehicleClass}, choisissez {car.Name}, puis affichez ses livrées.");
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

        async Task ImportSelectorCapture()
        {
            if (await ShowAms2SelectorCapture(dialog, Root(), car, project.VehicleClass))
            {
                Save(state with { ManualSlot = false, CatalogueChoice = null, Slot = null, Observation = null, Number = null });
                await Go(Ams2InstallStep.Slot);
            }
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
            var rows = Ams2GameLiveries.Read(root, car);
            if (car == Ams2Vehicle.Oreca)
                Text("Dans AMS2, choisissez la catégorie LMP2 pour l’Oreca 07 IMSA. La LMP2 Gen1 a ses propres livrées.");
            if (!car.AcceptObservedSlots)
            {
                var known = Ams2SlotCatalog.Read(root, car).Select(slot => slot.Id).ToHashSet();
                rows = rows.Where(row => known.Contains(row.Id))
                    .Concat(known.Except(rows.Select(row => row.Id)).Select(id =>
                        new Ams2GameLiveries.Row(id, null, null, null, "Identifiant vérifié"))).OrderBy(row => row.Id).ToArray();
            }

            if (state.ManualSlot)
            {
                ShowManualSlots(root);
                Action("Revenir aux livrées vérifiées", () =>
                {
                    Save(state with { ManualSlot = false });
                    return Go(Ams2InstallStep.Slot);
                });
            }
            else
            {
                next.Content = "Choisir cette livrée";
                next.IsEnabled = false;
                stepStatus.Text = rows.Count == 0 ? "Relevez un identifiant dans AMS2 ou importez une capture du sélecteur."
                    : "Sélectionnez une livrée vérifiée.";
                if (rows.Count != 0)
                {
                    var previews = Ams2Overrides.ReadCustomPreviews(directory, car);
                    var tiles = new WrapPanel { Orientation = Orientation.Horizontal };
                    content.Children.Add(tiles);
                    int? selectedId = null;
                    var group = Guid.NewGuid().ToString("N");
                    foreach (var row in rows)
                    {
                        var active = custom.GetValueOrDefault(row.Id);
                        var displayed = active ?? (row.SeenOverride == null ? row.Name : null) ?? "Livrée AMS2";
                        var label = $"{displayed}\nID {row.Id} · Identifiant vérifié";
                        if (row.RaceNumber != null && active == row.SeenOverride) label += $"\nNuméro de course {row.RaceNumber}";
                        if (active != null) label += "\nPersonnalisée";
                        var tile = new StackPanel { Spacing = 4 };
                        if (CatalogueThumbnail(row, active, previews) is { } bitmap)
                            tile.Children.Add(new Image { Source = bitmap, Height = 68, Stretch = Stretch.Uniform,
                                HorizontalAlignment = HorizontalAlignment.Left });
                        tile.Children.Add(LiveryLabel(label));
                        var pick = new RadioButton
                        {
                            GroupName = group, Content = tile, Margin = new Avalonia.Thickness(0, 0, 8, 8),
                            Width = 194, Padding = new Avalonia.Thickness(6)
                        };
                        AutomationProperties.SetName(pick, label);
                        ToolTip.SetTip(pick, row.Evidence);
                        pick.IsCheckedChanged += (_, _) =>
                        {
                            if (pick.IsChecked != true) return;
                            selectedId = row.Id;
                            next.IsEnabled = true;
                            stepStatus.Text = "";
                        };
                        tiles.Children.Add(pick);
                        if (state.Slot == row.Id) pick.IsChecked = true;
                    }
                    advance = () => selectedId is { } id ? SelectVerifiedSlot(root, id)
                        : throw new IOException("Sélectionnez une livrée vérifiée.");
                }
                var listed = rows.Select(row => row.Id).ToHashSet();
                var unverified = custom.Where(entry => !listed.Contains(entry.Key)).Select(entry => entry.Value).ToArray();
                if (unverified.Length > 0) Text("Personnalisations du jeu à vérifier · " + string.Join(", ", unverified));
                Button SlotAction(string label, Func<Task> command) =>
                    LiveryButton(label, async () => await Run(command));
                var options = new List<Control> { SlotAction("Importer une capture du sélecteur…", ImportSelectorCapture) };
                if (car.AcceptObservedSlots) options.Add(SlotAction("Saisir un identifiant relevé dans AMS2", () =>
                {
                    Save(state with { ManualSlot = true });
                    return Go(Ams2InstallStep.Slot);
                }));
                options.Add(SlotAction("Afficher les identifiants dans AMS2", () =>
                {
                    Save(state with { ManualSlot = true });
                    return Go(Ams2InstallStep.Launch);
                }));
                content.Children.Add(LiveryRow(options.ToArray()));
            }
            if (Ams2LiveryCatalogue.Supports(car))
            {
                var details = new StackPanel { Spacing = 6 };
                var reference = LiveryLabel("");
                details.Children.Add(LiveryLabel("Les données du serveur sont une référence de comparaison. Seuls les relevés du jeu donnent accès à l’installation."));
                details.Children.Add(LiveryButton("Consulter la référence du serveur", async () => await Run(async () =>
                {
                    ReadCatalogue();
                    if (catalogue?.Server == null) await RefreshCatalogue(community: false);
                    ShowReference();
                })));
                details.Children.Add(LiveryButton("Consulter la référence communautaire", async () => await Run(async () =>
                {
                    await RefreshCatalogue(community: true);
                    ShowReference();
                })));
                details.Children.Add(reference);
                var expand = new Expander { Header = "Références techniques", Content = details };
                expand.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Expander.IsExpandedProperty)
                        Dispatcher.UIThread.Post(() => FitAms2Dialog(dialog, body, footer));
                };
                content.Children.Add(expand);

                void ShowReference()
                {
                    var lines = catalogue?.Entries.Select(entry => $"ID serveur {entry.Id} · {entry.Name}") ?? [];
                    var origin = catalogue?.Server is { } server ? $"Serveur dédié · build Steam {server.SteamBuild}"
                        : catalogue == null ? "" : "Référence communautaire";
                    reference.Text = string.Join("\n", new[] { catalogueNotice, origin }.Concat(lines).Where(line => line.Length != 0));
                }
            }
        }

        Bitmap? CatalogueThumbnail(Ams2GameLiveries.Row row, string? active, IReadOnlyDictionary<int, string> previews)
        {
            if (catalogueThumbnails.Count >= 48) return null;
            try
            {
                byte[]? png = null;
                if (previews.TryGetValue(row.Id, out var path))
                {
                    try { png = Ams2Preview.PreviewPng(Ams2Preview.Read(path)); }
                    catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { }
                }
                if (png == null && active == row.SeenOverride) png = Ams2GameLiveries.ReadThumbnail(row);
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
            Ams2GameLiveries.EnsureVerifiedForWrite(root, car, id);
            var observation = car.AcceptObservedSlots ? Ams2SlotCatalog.Observe(root, car, id) : null;
            Save(state with { Slot = id, Observation = observation, CatalogueChoice = null, Number = null,
                Backup = null, ThumbnailSource = null, ThumbnailBackup = null });
            return Go(Ams2InstallStep.Install);
        }

        void ShowManualSlots(string root)
        {
            Text("Sélectionnez une livrée vérifiée ou relevez son identifiant dans AMS2.");
            var field = car.AcceptObservedSlots ? LiveryField(content, "Identifiant affiché par AMS2", state.Number ?? "") : null;
            if (field != null)
            {
                field.MaxLength = 10;
                AutomationProperties.SetName(field, "Identifiant affiché par AMS2");
                field.PropertyChanged += (_, change) =>
                {
                    if (change.Property == TextBox.TextProperty) Save(state with { Number = field.Text });
                };
            }
            Ams2SlotCatalog.Slot[] slots;
            try
            {
                var verified = Ams2GameLiveries.Read(root, car).Select(row => row.Id).ToHashSet();
                slots = Ams2SlotCatalog.Read(root, car, state.Observation)
                    .Where(slot => !car.AcceptObservedSlots || verified.Contains(slot.Id)).ToArray();
            }
            catch (IOException error) { slots = []; Text(error.Message); }
            var catalog = new ComboBox { ItemsSource = slots, PlaceholderText = "Choisir la livrée à remplacer",
                SelectedItem = slots.FirstOrDefault(slot => slot.Id == state.Slot), IsVisible = slots.Length != 0 };
            AutomationProperties.SetName(catalog, "Livrée AMS2 à remplacer");
            content.Children.Add(catalog);
            catalog.SelectionChanged += (_, _) =>
            {
                if (catalog.SelectedItem is not Ams2SlotCatalog.Slot picked) return;
                if (field != null) field.Text = "";
                Save(state with { Slot = picked.Id, Number = null });
            };
            next.Content = "Confirmer l’identifiant relevé";
            advance = () =>
            {
                var currentRoot = Root();
                var observation = state.Observation;
                int id;
                if (!string.IsNullOrWhiteSpace(field?.Text))
                {
                    if (!int.TryParse(field.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id))
                        throw new IOException("Saisissez le nombre entier affiché après « ID » dans AMS2.");
                    observation = Ams2SlotCatalog.Observe(currentRoot, car, id);
                    Ams2GameLiveries.RecordManual(currentRoot, car, observation);
                }
                else if (catalog.SelectedItem is Ams2SlotCatalog.Slot slot) id = slot.Id;
                else throw new IOException("Choisissez une livrée ou saisissez son identifiant relevé dans AMS2.");
                Save(state with { Slot = id, Observation = observation, CatalogueChoice = null,
                    Backup = null, ThumbnailSource = null, ThumbnailBackup = null });
                return Go(Ams2InstallStep.Install);
            };
        }

        async Task PrepareInstall()
        {
            pending = null;
            var target = Target();
            var errors = PrepareLiveryOutputForTarget(document, target.Project, profile, Variant(), target.Root,
                out var paint, out var regions, out var bc3);
            if (errors.Count != 0 || paint == null) throw new IOException(string.Join("\n", errors));
            var files = await RunLiveryIo(() =>
            {
                bc3?.Verify(target.Destination);
                return EncodeLivery(profile, target.Project, paint, regions, null, bc3);
            });
            await CheckInstallationInSandbox(document, target.Project, profile, target.Root, target.Destination, files, key: null);
            var transfer = await RunLiveryIo(() => Ams2Overrides.Prepare(target.Destination, target.Slot.Id, files["body.dds"],
                null, car, target.Project.Ams2ObservedSlot));
            pending = new(target, transfer, bc3);
            Text($"Livrée à remplacer · {target.Slot.Name}\nID vérifié · {target.Slot.Id}");
            content.Children.Add(new Expander { Header = "Options avancées", Content =
                LiveryLabel($"Identifiant AMS2 · {target.Slot.Id}\nBuild Steam · {target.Build}\n{target.Destination}\n"
                    + LiveryGuideTransfer.Describe(transfer.Files.Keys, transfer.Expected)) });
            Text("ODL conservera les fichiers remplacés dans une sauvegarde. Vous pourrez les récupérer dans le mode manuel avec Restaurer une version.");
        }

        void RefreshTransfer()
        {
            if (state.Step != Ams2InstallStep.Install && (state.Step != Ams2InstallStep.Thumbnail || pending == null)) return;
            var running = Ams2SlotCatalog.IsGameRunning();
            if (closeGame != null) closeGame.IsVisible = running;
            next.IsEnabled = !busy && pending != null && !running;
            stepStatus.Text = running ? "Fermez AMS2 pour autoriser l’écriture." : pending == null ? "Vérifiez la cible avant d’installer." : "";
        }

        async Task Install()
        {
            if (pending is not { } plan || !ReferenceEquals(document.Livery, source)) return;
            var target = plan.Target;
            var receipt = await CommitAms2Transfer(target.Root, target.Build, car, target.Project, target.Slot.Id,
                target.Destination, plan.Transfer, plan.Bc3);
            _ams2Root = target.Root;
            Save(InstallationProgress(document, target.Project, target.Root, target.Build, state.Variant, receipt));
            if (target.Project.Ams2Slot != source.Ams2Slot || target.Project.Ams2ObservedSlot != source.Ams2ObservedSlot)
            {
                UpdateLiveryMetadata(document, target.Project, "Slot de livrée AMS2");
                source = document.Livery!;
            }
            Render();
            if (Variant() == null)
            {
                var details = $"Build Steam · {target.Build}\nSlot · {target.Slot}\n{target.Destination}\nSauvegarde · {receipt}";
                var key = ReadKey();
                notice.Text = UpdateGuideEvidence(document, key, log => log with { Isolated = new(DateTimeOffset.Now,
                    "Installation et restauration vérifiées en dossier isolé.\nCible examinée · " + target.Destination) })
                    + RecordGuideInstall(document, source, key, details);
            }
        }

        async Task PickThumbnail()
        {
            var picked = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Capture de la voiture AMS2",
                FileTypeFilter = [WorkshopThumbnailFiles] });
            if (picked.Count != 1 || picked[0].TryGetLocalPath() is not { } path) return;
            var attached = await RunLiveryIo(() => LiveryGuideJournal.Attach(document.OdlId, path));
            Save(state with { ThumbnailSource = attached });
            await PreviewThumbnail(attached);
        }

        async Task PreviewThumbnail(string path)
        {
            var target = Target();
            var preview = await RunLiveryIo(() => Ams2Preview.Read(path));
            var transfer = await RunLiveryIo(() =>
            {
                VerifyInstalled(target);
                return Ams2Overrides.PreparePreview(target.Destination, target.Slot.Id, preview, car, target.Project.Ams2ObservedSlot);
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
                if (pending is not { } plan || !ReferenceEquals(document.Livery, source)) return;
                var receipt = await CommitAms2Transfer(target.Root, target.Build, car, target.Project, target.Slot.Id,
                    target.Destination, plan.Transfer);
                pending = null;
                Save(state with { ThumbnailSource = null, ThumbnailBackup = receipt });
                Render();
                notice.Text = $"Miniature associée au slot {target.Slot.Id}.\nSauvegarde · {receipt}";
            };
            timer.Start();
        }

        void VerifyInstalled(Ams2GuideTarget target)
        {
            if (!MatchesAms2Progress(state, artwork, target.Root, target.Build, target.Destination, car, target.Slot.Id))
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
            return MatchesAms2Progress(progress, Ams2ArtworkKey(document), root, build, destination, car, slot) ? progress : null;
        }
        catch (Exception error) when (IsTargetError(error))
        { return null; }
    }

    private static bool IsTargetError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or System.Text.Json.JsonException or System.Xml.XmlException;

    private static bool MatchesAms2Progress(Ams2InstallProgress progress, string? artwork, string root, string build,
        string destination, Ams2Vehicle car, int slot)
    {
        if (progress.Backup == null || artwork == null || progress.Artwork != artwork || progress.Build != build
            || progress.Slot != slot || !string.Equals(progress.Root, root, StringComparison.OrdinalIgnoreCase)) return false;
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
