// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void ShowLibreCorsaCreation(bool derive)
    {
        if (_odlIoBusy || _viewModel?.Document is not Document current) return;
        var existing = derive ? current.Livery : null;
        var page = WorkshopPage();
        const string title = "Livrée LibreCorsa";
        page.Children.Add(WorkshopHeading(title, 30));
        var screen = WorkshopScreen(title, page);
        var body = new StackPanel { Spacing = 8 };
        var name = LiveryField(body, "Nom de la livrée", derive ? current.Title : "");
        var author = LiveryField(body, "Auteur de la livrée", existing?.LibreCorsa?.Author ?? "");
        var license = LiveryField(body, "Licence de la livrée", existing?.LibreCorsa?.License ?? "");
        var status = WorkshopSecondary("");
        var guideStatus = WorkshopSecondary("Aucun gabarit choisi");
#if ODL_STUDIO_3D
        var modelStatus = WorkshopSecondary("Facultatif · aperçu 3D du LC-LMDH");
#endif
        (LibreCorsaTemplate Template, ImagePixels Guide)? selected = null;
#if ODL_STUDIO_3D
        string? modelPath = null;
#endif
        Button? create = null;
#if ODL_STUDIO_3D
        Button? clearModel = null;
        var options3d = new Expander { Header = "Aperçu 3D" };
        var model = WorkshopButton("Associer le GLB LC-LMDH…", async () =>
        {
            if (await PickWorkshopFile("GLB LC-LMDH", StudioModelFiles) is not { } path || !Current()) return;
            modelPath = path;
            modelStatus.Text = Path.GetFileName(path);
            Refresh();
        });
#endif
        var guide = WorkshopButton("Choisir le gabarit PNG officiel…", async () =>
        {
            if (await PickWorkshopFile("Gabarit LibreCorsa officiel", LiveryPng) is not { } path || !Current()) return;
            try
            {
                var match = await Task.Run(() => LibreCorsaProfile.ReadTemplate(path));
                if (!Current()) return;
                if (existing != null && (existing.GuideHash != match.Guide.ContentKey
                    || LiveryTextures.TechnicalImage(current, existing.GuideLayer, existing.GuideHash) == null))
                    throw new InvalidDataException("Le guide verrouillé du projet doit correspondre au gabarit sélectionné.");
                selected = match;
                guideStatus.Text = $"{match.Template.Label} · {(match.Template.Layout == "views" ? "Par vues" : "Déplié")} · 2048 × 2048 px";
                status.Text = "";
            }
            catch (Exception error) { if (Current()) status.Text = error.GetBaseException().Message; }
            Refresh();
        });
        create = WorkshopButton("Ouvrir l’atelier", async () => await Open(), true);
        body.Children.Add(WorkshopSecondary(string.Join(" · ", LibreCorsaProfile.Templates.Select(template => template.Label).Distinct())));
        body.Children.Add(LiveryRow(guide, guideStatus));
        body.Children.Add(WorkshopButton("Consulter les gabarits officiels", async () =>
            await Launcher.LaunchUriAsync(LibreCorsaProfile.TemplatesSource)));
#if ODL_STUDIO_3D
        clearModel = WorkshopButton("Continuer sans modèle", () =>
        {
            modelPath = null;
            modelStatus.Text = "Facultatif · aperçu 3D du LC-LMDH";
            Refresh();
        });
        options3d.Content = LiveryRow(model, modelStatus, clearModel);
        body.Children.Add(options3d);
#endif
        body.Children.Add(status);
        body.Children.Add(LiveryRow(create, WorkshopButton("Retour", RenderWorkshopCreation)));
        page.Children.Add(WorkshopPanel(body, 14));
        name.TextChanged += (_, _) => Refresh();
        author.TextChanged += (_, _) => Refresh();
        license.TextChanged += (_, _) => Refresh();
        SetWorkshopScreen(screen);
        _refreshLibreCorsaStudioOptions = Refresh;
        Refresh();

        bool Current() => ReferenceEquals(WorkshopStartContent.Content, screen) && (!derive || current.Livery == existing);
        void Refresh()
        {
#if ODL_STUDIO_3D
            var lmdh = selected?.Template.Car == "lc-lmdh";
            options3d.IsVisible = Studio3dEnabled && lmdh;
            clearModel!.IsVisible = modelPath != null;
#endif
            create!.IsEnabled = selected.HasValue
                && LibreCorsaProfile.ValidText(name.Text?.Trim(), 80)
                && LibreCorsaProfile.ValidText(author.Text?.Trim(), 80)
                && LibreCorsaProfile.ValidText(license.Text?.Trim(), 120);
        }

        async Task Open()
        {
            if (selected is not { } choice || create?.IsEnabled != true || !Current()) return;
            try
            {
                page.IsEnabled = false;
                var credit = new LibreCorsaCredit(name.Text!.Trim(), author.Text!.Trim(), license.Text!.Trim());
                status.Text = "Préparation du projet…";
#if ODL_STUDIO_3D
                var source = Studio3dEnabled && choice.Template.Car == "lc-lmdh" && modelPath is { } path
                    ? await Task.Run(() => StudioModel.Read(path)) : null;
                var mesh = source == null ? null : await Task.Run(source.LibreCorsaMesh);
                var package = source == null ? null : await Task.Run(source.Package);
                var binding = mesh == null ? null : new LiveryModel(Path.GetFileName(modelPath!), mesh.Sha256, true, 0, null);
#else
                LiveryModel? binding = null;
                OdlAttachment? package = null;
                LiveryObjMesh? mesh = null;
#endif
                if (!Current()) return;
                if (existing != null)
                {
                    if (current.StudioAtlases != null) throw new InvalidDataException("Reprenez la livrée officielle dans un projet à un seul atlas.");
                    var keepModel = binding == null && existing.Game == LibreCorsaProfile.GameId
                        && existing.Vehicle == choice.Template.Car && existing.Template == choice.Template.FileName;
                    var updated = existing with { Game = LibreCorsaProfile.GameId, Vehicle = choice.Template.Car,
                        VehicleClass = choice.Template.Category,
                        Template = choice.Template.FileName, LevelsPrepared = true,
                        Model = keepModel ? existing.Model : binding, LibreCorsa = credit };
                    UpdateLiveryBinding(current, updated, "Associer le profil LibreCorsa", package, null);
                    if (!keepModel)
                    {
                        _liveryMesh = mesh;
                        _liveryMeshDocument = current.OdlId;
                    }
                    EnterWorkshopEditor();
                    return;
                }
                if (!await ConfirmDiscardChangesAsync() || !Current()) return;
                var designPath = derive ? OdlSession.CurrentPath : null;
                var design = derive ? OdlGraphMapper.Restore(OdlGraphMapper.Capture(current)) : null;
                var prepared = BuildLibreCorsaDocument(choice.Template, choice.Guide, credit, binding, design);
                prepared.PortableModel = package;
                OdlSession.Reset();
                current.AdoptOdl(prepared, null);
                _liveryMesh = mesh;
                _liveryMeshDocument = current.OdlId;
                current.History.InvalidateSavePoint();
                current.NotifyModified();
                RefreshOpenedDocument();
                _workshopDesignSourcePath = designPath;
            }
            catch (Exception error) { if (Current()) status.Text = error.GetBaseException().Message; }
            finally { page.IsEnabled = true; }
        }
    }

    internal static Document BuildLibreCorsaDocument(LibreCorsaTemplate template, ImagePixels guide,
        LibreCorsaCredit credit, LiveryModel? model, Document? design = null)
    {
        if (guide.ContentKey != template.GuideHash)
            throw new InvalidDataException("Le guide diffère du gabarit LibreCorsa sélectionné.");
        var document = design ?? new Document();
        document.Title = credit.Name;
        PlaceWorkshopDesign(document, guide, derive: design != null, design?.LayeredSource);
        if (design == null) document.ActiveLayer.Name = "Décoration";
        var layer = AddTechnicalImage(document, guide.Compact(), "Gabarit officiel LibreCorsa", true);
        document.Layers.Move(document.Layers.IndexOf(layer), 0);
        document.Livery = new(LibreCorsaProfile.GameId, template.Car, template.Category,
            template.FileName, guide.Width, guide.Height, layer.Id, null, null, true, [], model, [],
            guide.ContentKey, null, null, LibreCorsa: credit);
        document.Livery.Validate();
        return document;
    }

    private async Task TransferLibreCorsa(Document document, LiveryProject project, LibreCorsaProfile profile,
        byte[]? paint, string? key)
    {
        var root = profile.DetectRoot();
        if (root == null)
        {
            await ShowMessage("Dossier LibreCorsa Desktop indisponible",
                "Lancez LibreCorsa Desktop une première fois pour créer Documents/LibreCorsa/mods. "
                + "Vous pouvez aussi exporter le ZIP et l'importer depuis le panneau Mods du jeu.");
            return;
        }
        var id = document.OdlId;
        var expected = await RunLiveryIo(() => LibreCorsaDelivery.Inspect(root, id));
        if (paint == null)
        {
            if (expected.Files == null) throw new IOException("Aucune version de cette livrée n'est installée.");
            var backup = await PickLiveryDirectory("Sauvegarde LibreCorsa à restaurer", LibreCorsaDelivery.BackupDirectory(root));
            if (backup == null) return;
            var selected = await RunLiveryIo(() => LibreCorsaDelivery.InspectBackup(root, id, backup));
            if (!await ConfirmAsync("Restaurer la livrée LibreCorsa", selected.Path + "\n\nDestination\n" + expected.Path
                + "\n\nFermez LibreCorsa. La version courante sera sauvegardée.", "Restaurer", 360)
                || !ReferenceEquals(document.Livery, project)) return;
            var saved = await RunLiveryIo(() =>
            {
                LiveryProcessGuard.EnsureClosed("LibreCorsa Desktop", "LibreCorsa");
                return LibreCorsaDelivery.Restore(root, id, expected, selected);
            });
            await ShowMessage("Version restaurée", expected.Path + "\n\nSauvegarde de la version courante\n" + saved
                + UpdateGuideEvidence(document, key, log => log with { Installation = null, Observation = null }));
            return;
        }

        var files = await RunLiveryIo(() => profile.PackageFiles(project, paint, LibreCorsaDelivery.PackageId(id)));
        await CheckInstallationInSandbox(document, project, profile, root, expected.Path, files, key);
        if (!ReferenceEquals(document.Livery, project)) return;
        var restoration = expected.Files == null ? "Une nouvelle livrée sera ajoutée au garage."
            : "La version précédente sera conservée dans ODL-LiveryBackups et pourra être restaurée.";
        if (!await ConfirmGuideInstall(project, expected.Path, files.Keys, expected.Files, "Fermez LibreCorsa Desktop.",
            restoration) || !ReferenceEquals(document.Livery, project)) return;
        var previous = await RunLiveryIo(() =>
        {
            LiveryProcessGuard.EnsureClosed("LibreCorsa Desktop", "LibreCorsa");
            return LibreCorsaDelivery.Install(root, id, expected, files);
        });
        await CompleteGuideInstall(document, project, key, expected.Path + (previous == null ? "" : "\nSauvegarde · " + previous));
    }
}
