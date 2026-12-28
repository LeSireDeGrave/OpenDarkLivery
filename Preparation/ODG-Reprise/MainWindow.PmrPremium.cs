// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task ShowPmrPremium(Document? document, LiveryProject? project, PmrLivery.Package? received, bool export, bool manualMode = false)
    {
        var page = new Ams2Page(this, "", "Project Motor Racing", "Pmr");
        var panel = page.Content;
        var remembered = document == null || project == null ? new GuidedDeliveryChoice() : LiveryGuideJournal.ReadDeliveryChoice(document.OdlId, project);
        var folder = export ? PmrLivery.Mods : remembered.Root ?? PmrLivery.Mods;
        var title = new TextBox { Text = document?.LiveryName ?? "Livrée ODL" };
        byte[]? preparedPixels = null;
        var variant = project == null ? null : LiveryVariantChoice(project);
        if (variant != null && project != null && remembered.Variant != null)
            variant.SelectedIndex = 1 + Array.FindIndex(project.Variants, item => item.Name == remembered.Variant);
        if (export && document != null && project != null && variant != null)
        {
            void ShowTitle() => title.Text = SelectedLiveryVariant(project!,variant)?.LiveryName ?? document.LiveryName;
            ShowTitle();
            variant.SelectionChanged += (_,_) => ShowTitle();
        }
        var package = received;
        var name = received?.FileName ?? $"PMR1_odl_{document!.OdlId:N}.zip";
        var manual = manualMode;
        var busy = false;
        int step = 0;
        Dictionary<string,string?>? expected = null;
        Bitmap? bitmap = null;
        page.Manual = () => { if (!busy) { manual = !manual; Choose(); } };
        page.Back.Click += (_,_) => { if (!busy) Choose(); };
        page.Next.Click += async (_,_) => await Run(Advance);
        page.Dialog.Closing += (_,e) => { if (busy) e.Cancel = true; };
        page.Dialog.Closed += (_,_) => bitmap?.Dispose();
        if (received == null && variant != null)
            variant.SelectionChanged += (_, _) =>
            {
                if (!busy && step == 0) Choose();
            };
        Choose();
        var showing = page.Dialog.ShowDialog<bool>(this);
        if (document != null && project != null && !export && !manualMode && Directory.Exists(folder) &&
            GuidedInstallationPolicy.HasDefiniteVariant(project, remembered.Variant))
            await Run(Advance);
        await showing;

        async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true;
            page.Actions.IsEnabled = panel.IsEnabled = false;
            page.Notice.Text = "";
            try { await action(); }
            catch (Exception error) { page.Notice.Text = error.Message; }
            finally { busy = false; page.Actions.IsEnabled = panel.IsEnabled = true; page.Fit(); }
        }
        void SetStep(int value)
        {
            step = value;
            panel.Children.Clear();
            bitmap?.Dispose();
            bitmap = null;
            page.Step(step);
            page.Back.IsVisible = step == 1;
            page.Next.IsVisible = step != 2;
            page.Close.Content = step == 2 ? "Terminer" : "Annuler";
            page.Notice.Text = "";
        }
        void Choose()
        {
            SetStep(0);
            if (received == null)
                name = $"PMR1_odl_{PackageIdentity(document!, SelectedLiveryVariant(project!, variant!)):N}.zip";
            package = received;
            page.Next.Content = "Continuer";
            page.Vehicle.Text = received == null ? WorkshopCatalog.Resolve("pmr",project!.VehicleClass,project.Vehicle).Label :
                string.Join(", ",received.Skins.Select(s => s.Vehicle).Distinct());
            if (received == null)
            {
                if (export) { panel.Children.Add(LiveryLabel("Nom de la livrée")); panel.Children.Add(title); }
                if (project!.Variants.Length > 0) panel.Children.Add(variant!);
            }
            else panel.Children.Add(LiveryLabel(string.Join("\n",received.Skins.Select(s => s.Name))));
            var missing = received == null ? PmrLivery.MissingRequirement(project!.Vehicle) : null;
            page.Next.IsEnabled = missing == null;
            if (missing != null) panel.Children.Add(LiveryLabel(missing));
            panel.Children.Add(LiveryLabel(export ? "Exporter le ZIP natif" : folder));
            if(document?.Finishes!=null)panel.Children.Add(LiveryLabel(FinishNotice("pmr")));
            if (manual || export || !Directory.Exists(folder))
            {
                panel.Children.Add(LiveryButton("Choisir le dossier du profil PMR…",async () => await Run(async () =>
                {
                    if (await PickLiveryDirectory(page.Dialog,"Dossier mods du profil ProjectMotorRacing",folder) is not { } dir) return;
                    PmrLivery.CheckMods(dir);
                    folder=dir; export=false; Choose();
                })));
                panel.Children.Add(LiveryButton("Exporter le ZIP dans un dossier…",async () => await Run(async () =>
                {
                    if (await PickLiveryDirectory(page.Dialog,"Dossier d’export du ZIP",null) is not { } dir) return;
                    folder=dir; export=true; Choose();
                })));
            }
            if (!export && Directory.Exists(folder)) ShowBackups();
        }
        void ShowBackups()
        {
            PmrLivery.CheckMods(folder);
            var backups=LiveryDelivery.CompatibleBackups(folder,[[name]]);
            if (backups.Length==0) return;
            var versions=new ComboBox { ItemsSource=backups,SelectedIndex=0 };
            panel.Children.Add(versions);
            panel.Children.Add(LiveryButton("Restaurer la version sélectionnée",async () => await Run(() =>
            {
                if (versions.SelectedItem is LiveryDelivery.Backup backup)
                {
                    PmrLivery.CheckMods(folder);
                    LiveryDelivery.Restore(folder,backup.Path,[name]);
                    var warning = "";
                    if (document != null && project != null && SelectedLiveryVariant(project,variant!) == null)
                    {
                        try { warning = UpdateGuideEvidence(document,LiveryGuideJournal.Key(document),
                            log => log with { Installation = null, Observation = null }); }
                        catch (InvalidDataException) { }
                    }
                    Choose(); page.Status.Text="Version précédente restaurée. " + warning;
                }
                return Task.CompletedTask;
            })));
        }
        async Task Advance()
        {
            if (step==0)
            {
                if (export && (folder==PmrLivery.Mods || !Directory.Exists(folder)))
                {
                    if (await PickLiveryDirectory(page.Dialog,"Dossier d’export du ZIP",null) is not { } parent) return;
                    folder=parent;
                }
                if (!export) PmrLivery.CheckMods(folder);
                if (received == null) name=$"PMR1_odl_{PackageIdentity(document!, SelectedLiveryVariant(project!,variant!)):N}.zip";
                expected=LiveryDelivery.Inspect(folder,[name]);
                if (export && expected[name]!=null) throw new IOException("Un ZIP porte déjà ce nom. Choisissez un autre dossier d’export.");
                if (received==null)
                {
                    if (document != DeliveryDocument || project != document!.Livery) throw new IOException("Le projet a changé.");
                    var errors=PrepareLiveryPaint(document,project!,new PmrProfile(),SelectedLiveryVariant(project!,variant!),out var pixels,out _);
                    if (errors.Count>0) throw new IOException(string.Join("\n",errors));
                    preparedPixels = pixels;
                    var label=export ? title.Text ?? "" : SelectedLiveryVariant(project!,variant!)?.LiveryName ?? document.LiveryName;
                    var identity = PackageIdentity(document, SelectedLiveryVariant(project!, variant!));
                    package=await RunLiveryIo(() => PmrLivery.Create(project!.Vehicle,identity,label,pixels!));
                }
                SetStep(1);
                var updating=expected[name]!=null;
                page.Next.Content=export ? "Exporter le ZIP" : updating ? "Mettre à jour et sauvegarder" : "Installer la livrée";
                panel.Children.Add(DeliveryDestination(Path.Combine(folder,name)));
                panel.Children.Add(LiveryLabel(updating ? "La version actuelle sera sauvegardée avant remplacement." : "Nouveau paquet local."));
                if (!export && document != null) page.EditName(document,SelectedLiveryVariant(project!,variant!));
                else foreach (var skin in package!.Skins)
                    panel.Children.Add(LiveryLabel(skin.Name+" · "+skin.Vehicle));
                try
                {
                    var png=await RunLiveryIo(() => PmrLivery.Preview(package!,package!.Skins[0]));
                    using var stream=new MemoryStream(png,false);
                    bitmap=new Bitmap(stream);
                    panel.Children.Add(new Image {Source=bitmap,Height=120});
                }
                catch (Exception ex) { page.Notice.Text="Aperçu indisponible : "+ex.Message; }
                return;
            }
            if (step!=1 || package==null || expected==null) return;
            if (!export) PmrLivery.CheckMods(folder);
            var displayName = page.ReadName();
            if (!export && document != null && project != null && preparedPixels is { } pixelsForName)
            {
                if (document != DeliveryDocument || project != document.Livery) throw new IOException("Le projet a changé.");
                var id = PackageIdentity(document,SelectedLiveryVariant(project,variant!));
                var vehicle = project.Vehicle;
                if (package.Skins[0].Name != displayName)
                    package = await RunLiveryIo(() => PmrLivery.Create(vehicle,id,displayName,pixelsForName));
            }
            var files=new Dictionary<string,byte[]> { [name]=package.Bytes };
            if (export)
            {
                var tmp=Path.Combine(folder,".odl-"+Guid.NewGuid().ToString("N"));
                try { await File.WriteAllBytesAsync(tmp,package.Bytes); File.Move(tmp,Path.Combine(folder,name)); }
                finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
            else
            {
                var backup = await RunLiveryIo(() => LiveryDelivery.Install(folder,files,expected));
                step = 2;
                await page.CompleteInstallation(folder, () =>
                {
                var nameWarning = Ams2Page.RememberInstallation(() => page.RememberName(this,document,displayName));
                project = document?.Livery ?? project;
                if (document != null && project != null)
                    page.Notice.Text = SaveGuidedChoice(document, project, new(folder, SelectedLiveryVariant(project, variant!)?.Name ?? ""));
                if (document != null && project != null && SelectedLiveryVariant(project,variant!) == null)
                {
                    try { page.Status.Text = RecordGuideInstall(document,project,LiveryGuideJournal.Key(document),Path.Combine(folder,name)+"\nSauvegarde · "+backup); }
                    catch (InvalidDataException) { }
                }
                page.Notice.Text += nameWarning;
                return Task.CompletedTask;
                });
            }
            var completionNotice = page.Notice.Text;
            SetStep(2);
            page.Notice.Text = completionNotice;
            panel.Children.Add(DeliveryDestination(folder));
            panel.Children.Add(LiveryLabel(export ? "ZIP exporté." : "ZIP installé dans le profil PMR."));
            panel.Children.Add(LiveryLabel("Dans PMR, activez le mod local, sélectionnez la voiture puis la livrée. La publication sur ModHub se fait séparément."));
            if (!export) ShowBackups();
            if (OperatingSystem.IsWindows() && WorkshopCatalog.SteamInstallation("pmr")!=null)
                panel.Children.Add(LiveryButton("Ouvrir Project Motor Racing",async () => await Run(() =>
                { WorkshopCatalog.LaunchSteamGame("pmr"); return Task.CompletedTask; })));
        }
    }
}
