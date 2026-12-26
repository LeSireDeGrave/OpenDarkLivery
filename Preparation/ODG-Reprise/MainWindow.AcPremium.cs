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
    private static ComboBox AcPicker(string name, string label, System.Collections.IEnumerable values, object? selected)
    {
        var box = new ComboBox { Name = name, ItemsSource = values, SelectedItem = selected,
            PlaceholderText = label, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static void AddAcPaintChoice(StackPanel panel, WorkshopInputs inputs, AcGarage.Car car)
    {
        var skins = AcGarage.Skins(car);
        var bodies = AcGarage.Bodies(car, skins);
        var picker = AcPicker("AcPaint", "Modifier une livrée existante", skins.Where(s => s.Dds.Length != 0).ToArray(),
            skins.FirstOrDefault(s => s.Folder == Path.GetDirectoryName(inputs.Paint)));
        var preview = new StackPanel();
        panel.Children.Add(picker);
        panel.Children.Add(preview);
        void Change()
        {
            preview.Children.Clear();
            inputs.Paint = null;
            if (picker.SelectedItem is not AcGarage.Skin skin) return;
            inputs.Design = null;
            var options = skin.Dds.Intersect(bodies, StringComparer.OrdinalIgnoreCase).ToArray();
            var name = options.FirstOrDefault(n => string.Equals(Path.GetFileNameWithoutExtension(n),
                Path.GetFileNameWithoutExtension(inputs.Template),StringComparison.OrdinalIgnoreCase))
                ?? (options.Length == 1 ? options[0] : null);
            var file = AcPicker("AcPaintBody","Sélectionnez le DDS de carrosserie",skin.Dds,name);
            void Select() => inputs.Paint = file.SelectedItem is string n ? Path.Combine(skin.Folder,n) : null;
            file.SelectionChanged += (_,_) => Select();
            Select();
            if (AcTexture.Preview(skin) is { } data)
            {
                using var input = new MemoryStream(data, false);
                var bitmap = Bitmap.DecodeToWidth(input,240);
                var row = Ams2Page.Line("car", LiveryLabel(skin.Title), bitmap);
                row.DetachedFromVisualTree += (_,_) => bitmap.Dispose();
                preview.Children.Add(row);
            }
            preview.Children.Add(file);
            preview.Children.Add(WorkshopButton("Utiliser la base unie", () => picker.SelectedIndex = -1));
        }
        picker.SelectionChanged += (_,_) => Change();
        Change();
    }

    private async Task ShowAcPremium(Document? document, LiveryProject? project, AcReceivedLivery? package, bool manualMode = false)
    {
        var profile = new AssettoCorsaProfile();
        var page = new Ams2Page(this, "", profile.Name, "Ac");
        var dialog = page.Dialog;
        var content = page.Content;
        var next = page.Next;
        var selector = project == null ? null : LiveryVariantChoice(project);
        var remembered = document == null || project == null ? new GuidedDeliveryChoice() : LiveryGuideJournal.ReadDeliveryChoice(document.OdlId, project);
        if (selector != null && project != null && remembered.Variant != null)
            selector.SelectedIndex = 1 + Array.FindIndex(project.Variants, variant => variant.Name == remembered.Variant);
        var source = package?.Choices.Count == 1 ? package.Choices[0] : null;
        AcGarage.Car? target = null;
        AcGarage.Skin? skin = null;
        string? body = null;
        string? title = null;
        var comparer = StringComparer.OrdinalIgnoreCase;
        var previews = new List<Bitmap>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var busy = false;
        var manual = manualMode;
        var autoProceed = document != null && !manualMode;
        Func<Task> advance = Prepare;
        Func<Task> back = Choose;
        page.Back.Click += async (_, _) => await Run(back);
        next.Click += async (_, _) => await Run(advance);
        page.Manual = async () => await Run(() => { manual = !manual; return Choose(); });
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        dialog.Closed += (_, _) => { timer.Stop(); ClearPreviews(); };
        timer.Tick += (_, _) => CheckGame();
        var showing = dialog.ShowDialog<bool>(this);
        await Run(Choose);
        await showing;

        LiveryVariant? Variant() => project == null ? null : SelectedLiveryVariant(project, selector!);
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
            var garage = AcGarage.Current;
            if (garage.Root == null && remembered.Root is { } savedRoot)
            {
                try { AcGarage.CheckRoot(savedRoot); await RunLiveryIo(() => { AcGarage.Refresh(savedRoot); return true; }); garage = AcGarage.Current; }
                catch (Exception ex) when (IsTargetError(ex)) { page.Notice.Text = ex.Message; }
            }
            if (manual) content.Children.Add(ActionButton("Installation guidée", () => { manual = false; return Choose(); }));
            if (manual || garage.Root == null || garage.Cars.Count == 0)
            {
                content.Children.Add(LiveryLabel(garage.Root ?? "Installation Steam non détectée."));
                content.Children.Add(ActionButton("Choisir le dossier du jeu…", async () =>
                {
                    if (await PickLiveryDirectory(dialog, "Dossier d’Assetto Corsa (2014)", garage.Root) is not { } root) return;
                    AcGarage.CheckRoot(root);
                    await RunLiveryIo(() => { AcGarage.Refresh(root); return true; });
                    target = null;
                    skin = null;
                    body = null;
                    await Choose();
                }));
            }
            if (package != null && source == null)
            {
                content.Children.Add(WorkshopHeading("Quelle livrée du paquet ?",18));
                foreach (var item in package.Choices)
                {
                    var card = Ams2Page.Card(item.Name, item.Model ?? "Choisir la voiture", item.Name, Image(item.Preview));
                    card.Click += async (_, _) => await Run(() => { source = item; return Choose(); });
                    content.Children.Add(card);
                }
                return;
            }
            if (package?.Choices.Count > 1)
            {
                page.Back.IsVisible = true;
                back = () => { source = null; target = null; skin = null; body = title = null; return Choose(); };
            }
            if (garage.Root == null) return;
            var model = project?.Vehicle ?? source?.Model;
            if (model != null)
            {
                if (!garage.Cars.ContainsKey(model))
                {
                    page.Notice.Text = "Le modèle du projet est absent de cette installation. Choisissez le dossier contenant ce véhicule.";
                    content.Children.Add(ActionButton("Choisir le dossier du jeu…", () => { manual = true; return Choose(); }));
                    return;
                }
                target = garage.Require(model);
            }
            if (source != null)
            {
                content.Children.Add(Ams2Page.Line("car",LiveryLabel(source.Name), Image(source.Preview)));
                if (model == null)
                {
                    var vehicles = AcPicker("AcVehicle","Choisissez le modèle exact", garage.Cars.Values.OrderBy(c => c.Name).ToArray(),target);
                    vehicles.SelectionChanged += async (_,_) =>
                    {
                        if (busy || vehicles.SelectedItem is not AcGarage.Car car) return;
                        await Run(() => { target = car; skin = null; body = null; return Choose(); });
                    };
                    content.Children.Add(vehicles);
                }
            }
            else if (selector!.IsVisible) content.Children.Add(selector);
            if (target == null) return;
            var selected = garage.Require(target.Id);
            page.Vehicle.Text += "  ·  " + selected.Name;
            var skins = await RunLiveryIo(() => AcGarage.Skins(selected));
            var candidates = AcGarage.Bodies(selected, skins);
            var all = skins.SelectMany(s => s.Dds).Distinct(comparer).ToArray();
            if (source != null)
            {
                candidates = candidates.Intersect(source.Textures,comparer).ToArray();
                all = all.Intersect(source.Textures,comparer).ToArray();
            }
            if (all.Length == 0) throw new IOException("Aucune carrosserie DDS correspondante dans les livrées installées de cette voiture.");
            if (!all.Contains(body, comparer)) body = null;
            if (autoProceed && body == null && all.Contains(remembered.Texture, comparer)) body = remembered.Texture;
            body ??= candidates.FirstOrDefault(b => comparer.Equals(Path.GetFileNameWithoutExtension(b),Path.GetFileNameWithoutExtension(project?.Template)))
                ?? (candidates.Length == 1 ? candidates[0] : null);
            if (manual || candidates.Length != 1)
            {
                var files = AcPicker("AcBody","Choisissez la texture de carrosserie DDS",manual || candidates.Length == 0 ? all : candidates,body);
                files.SelectionChanged += async (_,_) =>
                {
                    if (busy || files.SelectedItem is not string file) return;
                    await Run(() => { body = file; skin = null; return Choose(); });
                };
                content.Children.Add(files);
            }
            if (body == null) return;
            var matching = skins.Where(s => s.Dds.Contains(body, comparer)).ToArray();
            skin = matching.FirstOrDefault(s => s.Id == skin?.Id);
            if (autoProceed && skin == null && remembered.Destination != null)
                skin = matching.FirstOrDefault(s => comparer.Equals(s.Folder, remembered.Destination));
            const string create = "Créer une nouvelle livrée";
            var picker = AcPicker("AcSkin","Destination", new object[] {create}.Concat(matching).ToArray(),(object?)skin ?? create);
            content.Children.Add(picker);
            title = source?.Name ?? Variant()?.LiveryName ?? document!.LiveryName;
            var field = new TextBox { Name = "AcTitle", Text = title, MaxLength = 80, PlaceholderText = "Nom de la livrée" };
            AutomationProperties.SetName(field,"Nom de la nouvelle livrée");
            content.Children.Add(field);
            var preview = new StackPanel { Spacing = 6 };
            content.Children.Add(preview);
            Bitmap? destinationImage = null;
            void ShowDestination()
            {
                preview.Children.Clear();
                if (destinationImage != null && previews.Remove(destinationImage)) destinationImage.Dispose();
                skin = picker.SelectedItem as AcGarage.Skin;
                field.IsVisible = skin == null;
                next.IsEnabled = skin != null || !string.IsNullOrWhiteSpace(title);
                if (skin != null)
                {
                    destinationImage = Image(AcTexture.Preview(skin));
                    preview.Children.Add(Ams2Page.Line("car",LiveryLabel(skin.Title),destinationImage));
                    preview.Children.Add(Ams2Page.Caption("Seule la carrosserie sera remplacée. Les accessoires, le nom et les miniatures seront conservés."));
                    if (Directory.EnumerateDirectories(skin.Folder, "ODL-Sauvegarde-*").Any()
                        && LiveryDelivery.CompatibleBackups(skin.Folder,[[body]]).Length != 0)
                        preview.Children.Add(ActionButton("Restaurer la livrée précédente", Restore));
                }
                var destination=skin?.Folder??Path.Combine(selected.Skins,AcTexture.Slug(title??""));
                var details = $"{selected.Id}\n{destination}\n{body}";
                preview.Children.Add(LiveryLabel(skin==null?"Installer une nouvelle livrée":"Mettre à jour la livrée sélectionnée"));
                preview.Children.Add(DeliveryDestination(destination));
                page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
                page.Fit();
            }
            field.TextChanged += (_,_) => { title = field.Text; if(skin==null)ShowDestination(); };
            picker.SelectionChanged += (_,_) => ShowDestination();
            ShowDestination();
            if (autoProceed && project != null && skin != null && remembered.Texture != null &&
                comparer.Equals(body, remembered.Texture) && GuidedInstallationPolicy.HasDefiniteVariant(project, remembered.Variant))
            {
                autoProceed = false;
                await Prepare();
            }
        }

        async Task Prepare()
        {
            var car = target!;
            var texture = body!;
            var label = skin?.Title ?? title!.Trim();
            var provider = new AssettoCorsaProfile(texture);
            page.Status.Text = "Vérification de la carrosserie…";
            Dictionary<string,byte[]> files;
            string? key = null;
            if (document != null && project != null)
            {
                if (Variant() == null)
                    try { key = LiveryGuideJournal.Key(document); } catch (InvalidDataException) { }
                var errors = PrepareLiveryPaint(document,project,provider,Variant(),out var paint,out var regions);
                if (errors.Count != 0 || paint == null) throw new IOException(string.Join("\n",errors));
                files = await RunLiveryIo(() => provider.Encode(project,paint,regions));
                if(skin==null && project.Identity is { } identity)
                    AcTexture.Complete(files,label,identity);
            }
            else files = source!.Files;
            var transfer = await RunLiveryIo(() => AcDelivery.Prepare(car,skin,label,texture,files,package));
            Current();
            Page(1);
            page.Vehicle.Text += "  ·  " + car.Name;
            var replace = transfer.Before != null;
            var preview = transfer.Files.GetValueOrDefault("preview.jpg") ?? source?.Preview ?? AcTexture.Preview(skin);
            content.Children.Add(WorkshopHeading(replace ? "Mettre à jour cette livrée ?" : "Installer ma livrée ?",18));
            if(document?.Finishes!=null)content.Children.Add(LiveryLabel(FinishNotice("ac")));
            content.Children.Add(Ams2Page.Line("car",LiveryLabel((document == null ? label + "\n" : "") + $"{car}\n{texture}"),Image(preview)));
            var editName = page.EditName(document,Variant(),skin == null ? title : null);
            var description = transfer.Folder + "\n" + LiveryGuideTransfer.Describe(transfer.Files.Keys,transfer.Before);
            var photo = !replace && !transfer.Files.ContainsKey("preview.jpg");
            if (photo) content.Children.Add(Ams2Page.Caption("Le showroom Kunos créera une vignette de la voiture si le jeu et Content Manager sont fermés."));
            page.Details(LiveryLabel(description));
            content.Children.Add(DeliveryDestination(transfer.Folder,replace ? null : editName,
                value => Path.Combine(car.Skins,AcTexture.Slug(value))));
            content.Children.Add(Ams2Page.Line("shield",LiveryLabel(replace
                ? "La carrosserie actuelle sera sauvegardée avant son remplacement. Les autres fichiers restent inchangés."
                : "ODL créera une livrée locale distincte. Les livrées existantes seront conservées.")));
            Confirm(replace ? "Mettre à jour ma livrée" : "Installer ma livrée", async () =>
            {
                var displayName = page.ReadName();
                if (document != null && project != null && !replace)
                {
                    label = displayName;
                    files.Remove("ui_skin.json");
                    AcTexture.Complete(files,label,project.Identity);
                    transfer = await RunLiveryIo(() => AcDelivery.Prepare(car,null,label,texture,files,null));
                }
                var backup = await RunLiveryIo(transfer.Install);
                timer.Stop();
                await page.CompleteInstallation(transfer.Folder, async () =>
                {
                var nameWarning = Ams2Page.RememberInstallation(() => page.RememberName(this,document,displayName));
                project = document?.Livery ?? project;
                if (key != null && document != null) key = LiveryGuideJournal.Key(document);
                skin = AcGarage.Skins(car).FirstOrDefault(s => comparer.Equals(s.Folder, transfer.Folder));
                var details = transfer.Folder + (backup == null ? "" : "\nSauvegarde · " + backup);
                var warning = nameWarning + (document != null && project != null ? RecordGuideInstall(document,project,key,details) : "");
                if (document != null && project != null)
                    warning += SaveGuidedChoice(document, project, new(AcGarage.Current.Root, Variant()?.Name ?? "",
                        Destination: transfer.Folder, Texture: texture));
                if (photo && skin != null)
                {
                    page.Status.Text = "Prise de vue dans le showroom Assetto Corsa…";
                    timer.Stop();
                    try
                    {
                        var result = await RunLiveryIo(() => AcShowroom.Render(car,skin,texture,false));
                        preview = result.Preview;
                        if (result.Warning.Length != 0) warning += "\n" + result.Warning;
                    }
                    catch (Exception ex) { warning += "\nLivrée installée. Vignette à créer · " + ex.Message; }
                }
                Finish("Fichiers installés",details,label,preview,backup != null,warning);
                });
            });
        }

        async Task Restore()
        {
            var folder = skin!.Folder;
            var texture = body!;
            var versions = await RunLiveryIo(() => LiveryDelivery.CompatibleBackups(folder,[[texture]]));
            if (versions.Length == 0) throw new IOException("Aucune sauvegarde compatible avec les fichiers en place.");
            Page(1);
            var picker = AcPicker("AcBackup","Sauvegarde de la carrosserie",versions,versions[0]);
            page.Details(LiveryLabel(folder));
            content.Children.Add(WorkshopHeading("Restaurer la livrée précédente ?",18));
            content.Children.Add(LiveryLabel($"{target}\n{skin}\nLa carrosserie actuelle sera sauvegardée."));
            content.Children.Add(picker);
            Confirm("Restaurer",async () =>
            {
                var backup = picker.SelectedItem as LiveryDelivery.Backup ?? throw new IOException("Choisissez une sauvegarde.");
                var recovery = await RunLiveryIo(() =>
                {
                    AcGarage.Current.Require(target!.Id);
                    LiveryProcessGuard.EnsureClosed(profile.Name,AcDelivery.Processes);
                    return LiveryDelivery.Restore(folder,backup.Path,[texture]);
                });
                var warning = "";
                if (document != null && Variant() == null)
                {
                    try { warning = UpdateGuideEvidence(document,LiveryGuideJournal.Key(document),
                        log => log with { Installation = null, Observation = null }); }
                    catch (InvalidDataException) { }
                }
                Finish("Version restaurée",folder + "\nSauvegarde · " + recovery,skin.Title,AcTexture.Preview(skin),true,warning);
            });
        }

        void CheckGame()
        {
            next.IsEnabled = !LiveryProcessGuard.IsRunning(AcDelivery.Processes);
            page.Status.Text = next.IsEnabled ? "" : "Fermez la session en piste ou le showroom. ODL détectera sa fermeture.";
        }
        void Confirm(string text, Func<Task> action)
        {
            advance = action;
            next.Content = text;
            CheckGame();
            timer.Start();
        }
        void Finish(string message, string details, string label, byte[]? preview, bool restore, string warning)
        {
            Page(2);
            next.Content = "Voir ma voiture dans Assetto Corsa";
            page.Details(LiveryLabel(details));
            content.Children.Add(DeliveryDestination(details.Split('\n')[0]));
            content.Children.Add(Ams2Page.Line("ok",WorkshopHeading(message,18)));
            content.Children.Add(Ams2Page.Line("car",LiveryLabel($"{label}\n{target}"),Image(preview)));
            content.Children.Add(LiveryLabel(LiveryGuideInstructions.For("ac").Play));
            if (restore) content.Children.Add(ActionButton("Restaurer la livrée précédente",Restore));
            if (skin != null)
            {
                content.Children.Add(ActionButton("Actualiser la vignette avec le showroom", async () =>
                {
                    Page(1);
                    content.Children.Add(WorkshopHeading("Photographier la voiture ?",18));
                    content.Children.Add(LiveryLabel($"{target}\n{skin}\nFermez le jeu et Content Manager. Le showroom Kunos remplacera la vignette et l’icône après sauvegarde."));
                    Confirm("Créer la vignette", async () =>
                    {
                        page.Status.Text = "Prise de vue dans le showroom Assetto Corsa…";
                        timer.Stop();
                        var picture = await RunLiveryIo(() => AcShowroom.Render(target!,skin,body!,true));
                        Finish("Vignette actualisée",details,label,picture.Preview,restore,picture.Warning);
                    });
                    await Task.CompletedTask;
                }));
            }
            content.Children.Add(ActionButton("Retour à la préparation",Choose));
            page.Notice.Text = warning;
            advance = () =>
            {
                if (!LiveryProcessGuard.IsRunning(AcDelivery.Processes) && !LiveryProcessGuard.IsRunning("AssettoCorsa", "Content Manager"))
                    WorkshopCatalog.LaunchSteamGame("ac");
                page.Notice.Text = $"Sélectionnez {target!.Name} puis {label}.";
                return Task.CompletedTask;
            };
        }
    }
}
