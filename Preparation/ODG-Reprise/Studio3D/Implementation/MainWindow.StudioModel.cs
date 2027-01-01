// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private static readonly FilePickerFileType StudioModelFiles = new("Modèles OBJ, GLB et glTF") { Patterns = ["*.obj", "*.glb", "*.gltf"] };
    private static readonly FilePickerFileType[] StudioExportFiles =
    [
        new("GLB autonome") { Patterns = ["*.glb"] },
        new("glTF et ressources") { Patterns = ["*.gltf"] },
        new("Wavefront OBJ, MTL et textures") { Patterns = ["*.obj"] }
    ];
    private sealed record StudioMaterialChoice(int? Index, string Label)
    {
        public override string ToString() => Label;
    }

    private async Task ChooseStudioModel(Document? document = null, LiveryProject? existing = null)
    {
        if (document?.StudioAtlases != null)
        {
            await OdlMessage("Association des atlas", "Pour conserver les atlas et leurs calques, utilisez Retrouver le modèle avec un fichier de même empreinte.");
            return;
        }
        if (await PickWorkshopFile("Choisir un modèle 3D", StudioModelFiles) is not { } path) return;
        await ShowStudioModel(path, document, existing);
    }

    private Task ShowStudioModel(string path, Document? document, LiveryProject? existing) =>
        ShowStudioModelBinding(path, document, existing, null);

    private async Task<WorkshopAsset?> FindVehicleModel(Window? owner = null)
    {
        var dialog = LiveryDialog("Model Finder · véhicules sous licence", out var body);
        var query = LiveryField(body, "Rechercher par nom ou type de véhicule", "");
        var choices = new ListBox { MinHeight = 120, MaxHeight = 250 };
        var credit = LiveryLabel("");
        var status = LiveryLabel("");
        var import = new Button { Content = "Télécharger le GLB vérifié" };
        using var cancellation = new CancellationTokenSource();
        dialog.Closed += (_, _) => cancellation.Cancel();
        query.TextChanged += (_, _) => Filter();
        choices.SelectionChanged += (_, _) => Update();
        import.Click += async (_, _) =>
        {
            if (choices.SelectedItem is not VehicleModelEntry item) return;
            query.IsEnabled = choices.IsEnabled = import.IsEnabled = false;
            status.Text = "Téléchargement et vérification SHA-256…";
            try
            {
                var asset = await VehicleModelDownload.GetAsync(item.DownloadUrl, item.Sha256, item.Credit, cancellation.Token);
                if (!cancellation.IsCancellationRequested) dialog.Close(asset);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { status.Text = error.Message; }
            finally { query.IsEnabled = choices.IsEnabled = true; Update(); }
        };
        body.Children.Add(choices);
        body.Children.Add(credit);
        body.Children.Add(LiveryRow(import, LiveryButton("Chercher sur Sketchfab…", async () =>
        {
            if (await FindSketchfab(dialog) is { } asset) dialog.Close(asset);
        }), LiveryButton("Fermer", () => dialog.Close())));
        body.Children.Add(status);
        Filter();
        return await dialog.ShowDialog<WorkshopAsset?>(owner ?? this);

        void Filter()
        {
            var matches = VehicleModelFinder.Search(query.Text);
            choices.ItemsSource = matches;
            choices.SelectedIndex = matches.Count == 0 ? -1 : 0;
            status.Text = matches.Count == 0 ? "Aucun modèle correspondant dans le catalogue local." : "";
            Update();
        }

        void Update()
        {
            var item = choices.SelectedItem as VehicleModelEntry;
            credit.Text = item?.Credit ?? "";
            import.IsEnabled = choices.IsEnabled && item != null;
        }
    }

    private async Task DownloadAndAssociateVehicle(Document document, LiveryProject project)
    {
        var dialog = LiveryDialog("Model Finder · véhicule du simulateur", out var body);
        var vehicle = WorkshopCatalog.Resolve(project.Game,project.VehicleClass,project.Vehicle);
        body.Children.Add(LiveryLabel(vehicle.Label));
        if (WorkshopCatalog.OfficialSource(vehicle.Game) is { } template)
            body.Children.Add(LiveryButton("Source officielle du gabarit", async () =>
                await dialog.Launcher.LaunchUriAsync(template)));
        foreach (var lead in VehicleModelFinder.ForVehicle(vehicle))
        {
            body.Children.Add(LiveryButton(lead.Name, async () => await dialog.Launcher.LaunchUriAsync(lead.Source)));
            body.Children.Add(LiveryLabel($"Piste à vérifier · {lead.Evidence} {lead.Remaining}"));
        }
        var url = LiveryField(body, "Lien HTTPS direct vers le GLB autonome", "");
        url.MaxLength = 0;
        var hash = LiveryField(body, "SHA‑256 fourni avec le modèle", "");
        var licence = LiveryField(body, "Auteur, source et licence ou autorisation", "");
        var status = LiveryLabel("Le modèle sera comparé au guide UV avant son association.");
        var useRecipe = new CheckBox { Content = "Utiliser une recette UV existante après le téléchargement" };
        (StudioModel Model, VehicleUvPlan Plan)? reusable = null;
        using var cancellation = new CancellationTokenSource();
        dialog.Closed += (_, _) => cancellation.Cancel();
        var transfer = new Button { Content = "Télécharger et comparer" };
        var local = new Button { Content = "Importer un modèle et sa recette UV…" };
        var finder = new Button { Content = "Autres fournisseurs…" };
        transfer.Click += async (_, _) =>
        {
            SetAvailable(false);
            status.Text = "Téléchargement et vérification de l’empreinte…";
            try
            {
                var withRecipe = useRecipe.IsChecked == true;
                var recipe = withRecipe ? await ChooseRecipe() : null;
                if (withRecipe && recipe == null) return;
                var asset = await VehicleModelDownload.GetAsync(url.Text ?? "", hash.Text ?? "", licence.Text ?? "", cancellation.Token);
                await Complete(asset, recipe);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { status.Text = error.Message; }
            finally { SetAvailable(true); }
        };
        local.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(licence.Text))
            {
                status.Text = "Renseignez l’auteur, la source et les droits d’adaptation du modèle.";
                return;
            }
            SetAvailable(false);
            try
            {
                var models = await dialog.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Modèle autorisé à adapter",
                    FileTypeFilter = [new("glTF") { Patterns = ["*.glb","*.gltf"] }]
                });
                if (models.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                if (await ChooseRecipe() is not { } recipe) return;
                var credit = licence.Text!.Trim();
                await Complete(await Task.Run(() => WorkshopAsset.Read(path, credit), cancellation.Token), recipe);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { status.Text = error.GetBaseException().Message; }
            finally { SetAvailable(true); }
        };
        finder.Click += async (_, _) =>
        {
            if (await FindVehicleModel(dialog) is { } asset && document.Livery == project && !cancellation.IsCancellationRequested)
                dialog.Close(asset);
        };
        body.Children.Add(useRecipe);
        body.Children.Add(LiveryRow(transfer, local));
        body.Children.Add(LiveryRow(finder, LiveryButton("Annuler", () => dialog.Close())));
        body.Children.Add(status);
        if (await dialog.ShowDialog<WorkshopAsset?>(this) is { } downloaded && document.Livery == project)
        {
            try
            {
                if (reusable is { } choice)
                    await AdaptVehicleModel(document,project,choice.Model,choice.Plan.UvSet,choice.Plan.Material,downloaded,choice.Plan);
                else await ShowStudioModelBinding(downloaded.Path, document, project, null, downloaded);
            }
            catch (Exception error) { await OdlMessage("Model Finder",error.GetBaseException().Message); }
        }

        async Task<string?> ChooseRecipe()
        {
            var recipes = await dialog.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Recette UV du véhicule",
                FileTypeFilter = [new("Recette UV ODL") { Patterns = ["*.odluvmatch"] }]
            });
            return recipes.FirstOrDefault()?.TryGetLocalPath();
        }

        void SetAvailable(bool available) => transfer.IsEnabled = local.IsEnabled = finder.IsEnabled = useRecipe.IsEnabled = available;

        async Task Complete(WorkshopAsset asset, string? recipe)
        {
            if (recipe != null)
            {
                var atlas = UvProfileKey.For(project, (project.Width, project.Height));
                reusable = await Task.Run(() =>
                {
                    var model = StudioModel.Read(asset.Path);
                    var plan = VehicleUvPlan.Read(recipe);
                    if (model.FileSha256 != asset.Sha256 || model.Sha256 != plan.SourceHash
                        || plan.Atlas == null || !atlas.Matches(plan.Atlas))
                        throw new InvalidDataException("Le modèle ou la recette vise un autre gabarit.");
                    return (model, plan);
                }, cancellation.Token);
            }
            if (document.Livery == project && !cancellation.IsCancellationRequested) dialog.Close(asset);
        }
    }

    private async Task ShowStudioModelBinding(string path, Document? document, LiveryProject? existing, OdlConnect? connect,
        WorkshopAsset? downloaded = null, int? suggestedUv = null, int? generatedResolution = null,
        SimulatorSurfaceMatch? surfaceMatch = null)
    {
        var page = WorkshopPage();
        var title = existing == null ? "Créer depuis un modèle 3D" : "Associer un modèle 3D";
        var message = WorkshopSecondary("Analyse du modèle…");
        page.Children.Add(WorkshopHeading(title, 30));
        page.Children.Add(WorkshopSecondary(Path.GetFileName(path)));
        if (downloaded != null) page.Children.Add(WorkshopSecondary(downloaded.Source));
        page.Children.Add(message);
        page.Children.Add(WorkshopButton("Retour", Back));
        var screen = WorkshopScreen(title, page);
        SetWorkshopScreen(screen);
        try
        {
            var source = await Task.Run(() => StudioModel.Read(path));
            if (!Current()) return;
            if (document != null && existing is { Game: LibreCorsaProfile.GameId })
            {
                if (connect != null || existing.Vehicle != "lc-lmdh" || !source.IsLibreCorsaLmdh)
                    throw new InvalidDataException("La projection LC-LMDH exige le modèle officiel reconnu. Les gabarits LC25 et LC26 se travaillent ici en 2D.");
                if (LibreCorsaProfile.Target(existing) == null)
                    throw new InvalidDataException("Le projet doit reprendre le gabarit officiel LC-LMDH.");
                message.Text = "Le modèle officiel LC-LMDH sera incorporé au projet.";
                page.Children.Add(WorkshopButton("Associer et ouvrir en 3D", async () =>
                {
                    if (!Current() || document.Livery != existing) return;
                    page.IsEnabled = false;
                    try
                    {
                        var mesh = await Task.Run(source.LibreCorsaMesh);
                        var package = await Task.Run(source.Package);
                        if (!Current() || document.Livery != existing) return;
                        var updated = existing with { Model = new LiveryModel(Path.GetFileName(path), mesh.Sha256, true, 0, null) };
                        UpdateLiveryBinding(document, updated, "Associer la projection LC-LMDH", package, null);
                        _liveryMesh = mesh;
                        _liveryMeshDocument = document.OdlId;
                        EnterWorkshopEditor();
                    }
                    catch (Exception error) { if (Current()) message.Text = error.GetBaseException().Message; }
                    finally { page.IsEnabled = true; }
                }, true));
                return;
            }
            var maps = source.UvSets;
            var map = new ComboBox { ItemsSource = maps.Length == 0 ? ["Aucune carte UV"] : maps.Select(i => $"TEXCOORD_{i}").ToArray(), SelectedIndex = 0 };
            var widthInput = new NumericUpDown { Minimum = 1, Maximum = int.MaxValue, Value = 1024, Increment = 128, Width = 100, ShowButtonSpinner = false };
            var heightInput = new NumericUpDown { Minimum = 1, Maximum = int.MaxValue, Value = 1024, Increment = 128, Width = 100, ShowButtonSpinner = false };
            if (generatedResolution is { } size) widthInput.Value = heightInput.Value = size;
            var choices = source.Materials.Select((_, i) => new StudioMaterialChoice(i, source.AtlasMaterialLabel(i))).ToList();
            if (source.HasUnassignedMaterial) choices.Add(new(-1, "Faces sans matériau"));
            choices.Insert(0, new(null, "Tous les matériaux"));
            var preferred = existing == null ? source.PreferredBodyMaterial() : null;
            var material = new ComboBox { ItemsSource = choices, SelectedIndex = preferred is { } body ? body + 1 : source.Materials.Count > 0 ? 1 : 0 };
            if (preferred is { } selected && Array.IndexOf(maps, source.Material(selected).TextureUv) is var slot && slot >= 0
                && source.HasUsableAtlas(maps[slot], selected))
                map.SelectedIndex = slot;
            if (suggestedUv is { } suggested && Array.IndexOf(maps,suggested) is var imported && imported >= 0)
            {
                map.SelectedIndex = imported;
                material.SelectedIndex = 0;
            }
            var texture = new CheckBox { Content = "Reprendre la texture couleur d’origine" };
            var generateSelections = new CheckBox { Content = "Créer les sélections dans le profil UV local", IsChecked = true };
            var match = new CheckBox { Content = "J’ai vérifié le calage, l’orientation et les surfaces sur le guide de la livrée" };
            var authorize = new CheckBox { Content = "Je suis autorisé à utiliser ce modèle et ses ressources" };
            var remember = new CheckBox { Content = "Réutiliser ce modèle pour le même véhicule et le même atlas",
                IsChecked = true, IsVisible = existing is { Game: not "studio3d" } };
            var comparison = new WrapPanel { ItemSpacing = 16, LineSpacing = 8 };
            var modelGuide = new Image { Width = 260, Height = 210, Stretch = Avalonia.Media.Stretch.Uniform };
            var currentGuide = new Image { Width = 260, Height = 210, Stretch = Avalonia.Media.Stretch.Uniform };
            screen.DetachedFromVisualTree += (_, _) =>
            {
                (modelGuide.Source as Bitmap)?.Dispose();
                (currentGuide.Source as Bitmap)?.Dispose();
            };
            var diagnostics = WorkshopSecondary("");
            int revision = 0;
            LiveryObjMesh? ready = null;
            var verifiedGuide = existing != null && document != null ? LiveryTextures.ArtworkGuide(document, existing) : null;
            var create = WorkshopButton(existing == null ? "Générer le template et ouvrir le Studio" : "Associer et ouvrir en 3D",
                async () => await Commit(), true);
            var associations = new StackPanel { Spacing = 6, Children = { match, remember } };
            if (verifiedGuide is { } original)
            {
                var scale = Math.Min(1, 320.0 / Math.Max(original.Width, original.Height));
                var reduced = scale < 1 ? LiveryTextures.Reduce(original, Math.Max(1, (int)(original.Width * scale)),
                    Math.Max(1, (int)(original.Height * scale))) : original;
                currentGuide.Source = ImageFor(reduced);
                comparison.Children.Add(new StackPanel { Children = { WorkshopSecondary("Guide de la livrée"), currentGuide } });
            }
            comparison.Children.Add(new StackPanel { Children = { WorkshopSecondary("Atlas du modèle"), modelGuide } });
            var adapt = WorkshopButton("Adapter les UV au gabarit…", async () =>
            {
                if (document == null || existing == null || !Current() || authorize.IsChecked != true
                    || (material.SelectedItem as StudioMaterialChoice)?.Index is not int layer || map.SelectedIndex < 0) return;
                try
                {
                    var origin = await Task.Run(() => WorkshopAsset.Read(path,
                        downloaded?.Source ?? "Modèle autorisé pour adaptation locale"));
                    if (origin.Sha256 != source.FileSha256 || downloaded != null && origin.Sha256 != downloaded.Sha256)
                        throw new IOException("Le modèle a changé pendant l’analyse.");
                    if (Current() && document.Livery == existing)
                        await AdaptVehicleModel(document, existing, source, maps[map.SelectedIndex], layer, origin);
                }
                catch (Exception error) { diagnostics.Text = error.GetBaseException().Message; }
            });
            adapt.IsEnabled = false;
            adapt.IsVisible = verifiedGuide != null && existing is { Game: not "studio3d" } && connect == null;
            var referenceMatch = WorkshopButton("UV Match · Atlas d’un modèle de référence…",async () =>
            {
                if (!Current() || authorize.IsChecked != true || connect != null) return;
                try
                {
                    var reference = existing == null ? null : _workshopCatalog.FindSurfaceReference(existing);
                    if (!_workshopCatalog.IsPreparedModelAvailable(reference)) reference = null;
                    var target = reference == null
                        ? await PickWorkshopFile("Modèle de référence autorisé avec atlas aligné", StudioModelFiles) : null;
                    if (!Current() || reference == null && target == null) return;
                    var knowledge = existing == null ? null : _workshopCatalog.FindKnowledge(
                        WorkshopCatalog.Resolve(existing.Game, existing.VehicleClass, existing.Vehicle));
                    page.IsEnabled = false;
                    var matched = await Task.Run(() =>
                    {
                        var guide = reference != null
                            ? _workshopCatalog.LoadPreparedModel(reference).Mesh.Source!
                            : StudioModel.Read(target!);
                        var knownMaterial = existing == null || reference != null ? null
                            : knowledge?.ReferenceMaterial(DenseTarget.For(existing), guide.Materials);
                        if (knownMaterial is int knownIndex && !guide.GeometryForQualification(guide.Material(knownIndex).TextureUv,
                                knownIndex, 0).Any(face => face.Ua.HasValue))
                            knownMaterial = null;
                        int? referenceMaterial = reference != null ? reference.Binding.Material
                            : guide.Materials.Count == 0 ? null
                            : knownMaterial ?? guide.PreferredBodyMaterial() ?? Enumerable.Range(0, guide.Materials.Count)
                                .MaxBy(i => guide.GeometryForQualification(guide.Material(i).TextureUv, i, 0).Count(t => t.Ua.HasValue));
                        var uv = reference?.Binding.UvSet
                            ?? (referenceMaterial is int index ? guide.Material(index).TextureUv : guide.UvSets.FirstOrDefault());
                        var size = existing == null ? new Vector2(1024) : new Vector2(existing.Width, existing.Height);
                        var result = VehicleUvReferenceMatch.ApplySurface(source.VehicleAtlasInput(), guide, uv,
                            referenceMaterial, CancellationToken.None, size);
                        var derived = VehicleUvAdaptation.StoreGlb(result.Glb);
                        var coverage = result.Coverage;
                        var label = reference != null ? reference.Binding.Path : Path.GetFileName(target);
                        var credit = (downloaded?.Source ?? Path.GetFileName(path))
                            + $" · UV Match référence {label} · {coverage.UsableArea / coverage.ReferenceArea:P1} de surface transférée exploitable "
                            + $"sur {size.X:N0} × {size.Y:N0} px, {result.ExactFaces} coïncidences, "
                            + $"{result.ProjectedFaces} projections, {result.SeamFaces} faces découpées";
                        var proof = existing == null ? null : new SimulatorSurfaceMatch(
                            UvProfileKey.For(existing, (existing.Width, existing.Height)), guide.Sha256, uv,
                            referenceMaterial, result.UvSet, coverage, ReferenceFromLibrary: reference != null);
                        return (Derived: WorkshopAsset.Read(derived, credit), result.UvSet, Proof: proof);
                    });
                    if (Current() && (document == null || document.Livery == existing))
                        await ShowStudioModelBinding(matched.Derived.Path, document, existing, null, matched.Derived,
                            matched.UvSet, surfaceMatch: matched.Proof);
                }
                catch (Exception error) { if (Current()) diagnostics.Text = error.GetBaseException().Message; }
                finally { page.IsEnabled = true; }
            });
            referenceMatch.IsVisible = connect == null;
            referenceMatch.IsEnabled = false;
            var generateAtlas = WorkshopButton("Générer un atlas UV indépendant…", async () =>
            {
                if (!Current() || authorize.IsChecked != true || _odlIoBusy) return;
                var selected = (material.SelectedItem as StudioMaterialChoice)?.Index;
                var dialog = LiveryDialog("Générer un atlas UV indépendant", out var settings);
                var dimension = new NumericUpDown { Minimum = 1, Maximum = int.MaxValue, Value = widthInput.Value ?? 1024 };
                settings.Children.Add(LiveryRow(LiveryLabel("Côté de l’atlas carré (px)"), dimension));
                settings.Children.Add(LiveryRow(new[] { 1024, 2048, 4096, 8192 }
                    .Select(size => LiveryButton(size.ToString(), () => dimension.Value = size)).ToArray()));
                settings.Children.Add(LiveryLabel("Matériaux à déplier"));
                var materialChecks = choices.Where(choice => choice.Index.HasValue).Select(choice =>
                    (Index: choice.Index!.Value, Check: new CheckBox { Content = choice.Label,
                        IsChecked = selected == null || selected == choice.Index })).ToArray();
                foreach (var item in materialChecks) settings.Children.Add(item.Check);
                var fronts = new ComboBox
                {
                    ItemsSource = new[] { "Automatique (axe longitudinal positif)", "Avant +Z", "Avant −Z", "Avant +X", "Avant −X" },
                    SelectedIndex = 0
                };
                settings.Children.Add(LiveryRow(LiveryLabel("Orientation de la voiture"), fronts));
                VehiclePanelEdit[] corrections = [];
                var correctionStatus = LiveryLabel("");
                settings.Children.Add(LiveryRow(LiveryButton("Corriger les panneaux et coutures…", async () =>
                {
                    try
                    {
                        if (await EditVehicleAtlasPanels(dialog, source, SelectedMaterials(), corrections) is not { } review) return;
                        corrections = review;
                        correctionStatus.Text = $"{review.Length} correction(s) à appliquer.";
                    }
                    catch (Exception error) { correctionStatus.Text = error.GetBaseException().Message; }
                }), correctionStatus));
                var start = LiveryButton("Générer", () => dialog.Close(true));
                foreach (var item in materialChecks)
                    item.Check.IsCheckedChanged += (_, _) => start.IsEnabled = materialChecks.Any(entry => entry.Check.IsChecked == true);
                settings.Children.Add(LiveryRow(start, LiveryButton("Annuler", () => dialog.Close(false))));
                if (!await dialog.ShowDialog<bool>(this) || !Current()) return;
                var resolution = (int)(dimension.Value ?? 1024);
                var materials = SelectedMaterials();
                var options = new VehicleAtlasOptions((VehicleAtlasFront)fronts.SelectedIndex, corrections);
                try
                {
                    page.IsEnabled = false;
                    diagnostics.Text = $"Dépliage xatlas à {resolution} × {resolution}…";
                    var generated = await Task.Run(() =>
                    {
                        var result = source.GenerateVehicleAtlas(materials, resolution, options);
                        var derived = VehicleUvAdaptation.StoreGlb(result.Glb);
                        var credit = (downloaded?.Source ?? Path.GetFileName(path))
                            + $" · xatlas · {result.Islands} îlots · {result.Faces} triangles dépliés, {result.Skipped} hors atlas"
                            + $" ({result.Coincident} coïncidents, {result.OverlapsExcluded} superposés)"
                            + $" · {result.UniqueSurfaceCoverage:P2} d’aire unique dépliée";
                        return (Asset: WorkshopAsset.Read(derived, credit), Result: result);
                    });
                    if (Current())
                        await ShowStudioModelBinding(generated.Asset.Path, null, null, null, generated.Asset,
                            generated.Result.UvSet, generated.Result.Resolution);
                }
                catch (Exception error) { if (Current()) diagnostics.Text = error.GetBaseException().Message; }
                finally { page.IsEnabled = true; }

                HashSet<int> SelectedMaterials() => materialChecks.Where(item => item.Check.IsChecked == true)
                    .Select(item => item.Index).ToHashSet();
            });
            generateAtlas.IsVisible = existing == null && connect == null;
            generateAtlas.IsEnabled = false;
            ToolTip.SetTip(generateAtlas, "Choisissez les matériaux et la résolution du nouvel atlas carré. Les UV source sont conservés.");
            page.Children.Add(WorkshopPanel(new StackPanel { Spacing = 9, Children =
            {
                LiveryRow(LiveryLabel("Matériau à peindre"), material, LiveryLabel("Carte UV"), map),
                existing == null ? LiveryRow(LiveryLabel("Largeur × hauteur (px)"), widthInput, heightInput, texture) : associations,
                existing == null ? generateSelections : new Panel { IsVisible = false },
                diagnostics, comparison, authorize, LiveryRow(create, generateAtlas, adapt, referenceMatch)
            } }, 14));
            message.Text = string.Join("\n", source.Warnings);
            material.SelectionChanged += (_, _) =>
            {
                var index = (material.SelectedItem as StudioMaterialChoice)?.Index;
                if (index is >= 0 && Array.IndexOf(maps, source.Material(index.Value).TextureUv) is var slot && slot >= 0)
                    map.SelectedIndex = slot;
                _ = Analyze();
            };
            map.SelectionChanged += (_, _) => _ = Analyze();
            authorize.IsCheckedChanged += (_, _) =>
            {
                create.IsEnabled = authorize.IsChecked == true && ready != null;
                adapt.IsEnabled = authorize.IsChecked == true && ready?.HasActiveUvs == true
                    && (material.SelectedItem as StudioMaterialChoice)?.Index.HasValue == true;
                referenceMatch.IsEnabled = authorize.IsChecked == true;
                generateAtlas.IsEnabled = authorize.IsChecked == true;
            };
            await Analyze();

            async Task Analyze()
            {
                var token = ++revision;
                ready = null;
                create.IsEnabled = false;
                match.IsChecked = false;
                var selected = (material.SelectedItem as StudioMaterialChoice)?.Index;
                var set = maps.ElementAtOrDefault(Math.Max(0, map.SelectedIndex));
                try
                {
                    var width = existing?.Width ?? 1024;
                    var height = existing?.Height ?? 1024;
                    var scale = 320d / Math.Max(width, height);
                    var result = await Task.Run(() =>
                    {
                        var mesh = source.Mesh(set, selected);
                        return (mesh, StudioModelAtlas.Analyze(mesh),
                            StudioModelAtlas.Guide(mesh, Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale))));
                    });
                    if (!Current() || token != revision) return;
                    var analysis = result.Item2;
                    var image = selected is >= 0 ? source.Material(selected.Value).Image : null;
                    var changedMap = image != null && source.Material(selected!.Value).TextureUv != set;
                    var dimensions = image.HasValue ? await Task.Run(() => source.Images[image.Value].Dimensions()) : null;
                    if (!Current() || token != revision) return;
                    (modelGuide.Source as Bitmap)?.Dispose();
                    modelGuide.Source = ImageFor(result.Item3);
                    ready = result.mesh;
                    adapt.IsEnabled = authorize.IsChecked == true && ready.HasActiveUvs && selected.HasValue;
                    texture.IsEnabled = dimensions.HasValue && !changedMap;
                    if (!texture.IsEnabled) texture.IsChecked = false;
                    generateSelections.IsEnabled = analysis.Triangles > 0;
                    match.IsEnabled = analysis.Triangles > 0 && verifiedGuide != null;
                    var declaredSurfaces = existing?.Zones.Select(zone => zone.Surface)
                        .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToHashSet(StringComparer.Ordinal);
                    var recognizedSurfaces = declaredSurfaces is { Count: > 0 }
                        ? result.mesh.Faces.Where(face => face.ActiveUv && declaredSurfaces.Contains(face.Surface))
                            .Select(face => face.Surface).Distinct().Count() : 0;
                    diagnostics.Text = $"{analysis.Triangles} triangles UV sur {ready.Faces.Length} · {analysis.Islands} îlots · {analysis.Surfaces} surfaces nommées · {source.Materials.Count} matériaux · {source.Images.Count} textures"
                        + (analysis.Overlapping == true ? "\nUV superposés"
                            + (string.IsNullOrEmpty(analysis.FirstOverlap) ? "" : $" · {analysis.FirstOverlap}")
                            + ". Peindre cette partie de l’atlas affecte les surfaces qui la partagent."
                            : analysis.Overlapping == null ? "\nAnalyse de superposition interrompue au budget prévu." : "")
                        + (analysis.Triangles == 0 ? "\nVisualisation disponible. Sélectionnez un atlas ou associez un modèle de référence avec des UV." : "")
                        + (changedMap ? "\nLa carte choisie diffère de celle de la texture couleur d’origine." : "")
                        + (dimensions is { } size ? $"\nTexture couleur source {size.Width} × {size.Height}" : "")
                        + (dimensions is { } atlas && existing != null
                            && (atlas.Width, atlas.Height) != (existing.Width, existing.Height)
                            ? "\nDimensions différentes. Vérifiez le cadrage normalisé et le rapport largeur/hauteur." : "")
                        + (image != null && !texture.IsEnabled && !changedMap ? "\nTexture couleur indisponible pour le modèle de travail." : "")
                        + (declaredSurfaces is { Count: > 0 } ? $"\nCorrespondances de noms avec la livrée · {recognizedSurfaces}/{declaredSurfaces.Count}." : "")
                        + (existing != null && verifiedGuide == null ? "\nGuide de référence absent ou non aligné. Association possible en aperçu seul." : "")
                        + (existing == null ? "" : $"\nAtlas de la livrée {existing.Width} × {existing.Height}. Vérifiez les deux guides et choisissez le matériau qui reçoit la livrée. Une association sans validation garde l’aperçu 3D avec les matériaux d’origine.");
                    create.Content = existing == null
                        ? analysis.Triangles == 0 ? "Ouvrir le modèle dans le Studio" : "Générer le template et ouvrir le Studio"
                        : "Associer et ouvrir en 3D";
                    create.IsEnabled = authorize.IsChecked == true;
                }
                catch (Exception error) { if (Current() && token == revision) diagnostics.Text = error.Message; }
            }

            async Task Commit()
            {
                if (ready == null || authorize.IsChecked != true || _odlIoBusy) return;
                try
                {
                    page.IsEnabled = false;
                    var set = maps.ElementAtOrDefault(Math.Max(0, map.SelectedIndex));
                    var selected = (material.SelectedItem as StudioMaterialChoice)?.Index;
                    var uvConfirmed = ready.HasActiveUvs && (existing == null || match.IsChecked == true);
                    var mesh = uvConfirmed ? ready : await Task.Run(() => source.Mesh(set, selected, false));
                    var metadata = new LiveryModel(Path.GetFileName(path), mesh.Sha256, uvConfirmed, set, selected,
                        texture.IsChecked == true);
                    var asset = await Task.Run(() => WorkshopAsset.Read(path,
                        downloaded?.Source ?? "Modèle autorisé importé par l’utilisateur"));
                    if (asset.Sha256 != source.FileSha256 || downloaded != null && asset.Sha256 != downloaded.Sha256)
                        throw new IOException("Le modèle a changé pendant l’analyse. Importez-le à nouveau.");
                    if (!Current()) return;
                    if (document != null && existing != null)
                    {
                        if (document.Livery != existing) return;
                        if (connect != null)
                        {
                            if (!uvConfirmed || !string.Equals(asset.Sha256, connect.Link.SourceSha256, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("Confirmez l’alignement des UV du GLB Blender avec le guide officiel.");
                            connect.Resolve(metadata);
                        }
                        var prepareForReuse = existing.Game != "studio3d" && uvConfirmed && remember.IsChecked == true;
                        var embedded = connect != null || existing.Game == "iracing" || prepareForReuse
                            ? await Task.Run(source.Package) : null;
                        if (!Current() || document.Livery != existing) return;
                        var updated = existing with { Model = metadata };
                        if (prepareForReuse)
                            await Task.Run(() => _workshopCatalog.SavePreparedModel(updated, embedded!, asset,
                                surfaceMatch: surfaceMatch?.DerivedUvSet == set ? surfaceMatch : null));
                        if (!Current() || document.Livery != existing) return;
                        _workshopCatalog.SaveModel(updated, asset);
                        _liveryMesh = mesh;
                        _liveryMeshDocument = document.OdlId;
                        UpdateLiveryBinding(document, updated, "Associer un modèle 3D", embedded, connect?.Link,
                            keepUvProfile: existing.Game != "studio3d" && verifiedGuide != null);
                        ResumeWorkshopEditor();
                        OpenWorkshopPreview(document, updated, mesh, 2);
                        return;
                    }
                    var width = (int)(widthInput.Value ?? 1024);
                    var height = (int)(heightInput.Value ?? 1024);
                    var built = await Task.Run(() => BuildStudioModelDocument(mesh, metadata, width, height));
                    if (generatedResolution.HasValue) built.PortableModel = await Task.Run(source.Package);
                    if (!Current() || !await ConfirmDiscardChangesAsync() || !Current()) return;
                    if (mesh.HasActiveUvs && generateSelections.IsChecked == true)
                    {
                        var key = UvProfileKey.For(built.Livery!, (width, height));
                        await Task.Run(() => StudioModelAtlas.SaveSelections(mesh, key,
                            WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, key)));
                    }
                    if (!Current()) return;
                    var current = (Document)_viewModel!.Document;
                    _workshopCatalog.SaveModel(built.Livery!, asset);
                    OdlSession.Reset();
                    current.AdoptOdl(built, null);
                    _liveryMesh = mesh;
                    _liveryMeshDocument = current.OdlId;
                    current.History.InvalidateSavePoint();
                    current.NotifyModified();
                    RefreshOpenedDocument();
                    SetWorkshopLayout(mesh.HasActiveUvs ? 2 : 1);
                }
                catch (Exception error) { diagnostics.Text = error.Message; }
                finally { page.IsEnabled = true; }
            }
        }
        catch (Exception error) { message.Text = error.Message; }

        bool Current() => ReferenceEquals(WorkshopStartContent.Content, screen);
        void Back()
        {
            if (existing == null) ShowWorkshopHome();
            else ResumeWorkshopEditor();
        }
    }

    private static Bitmap ImageFor(ImagePixels pixels)
    {
        using var stream = new MemoryStream(LiveryTextures.EncodePng(pixels.Width, pixels.Height, pixels.Rgba));
        return new Bitmap(stream);
    }

    internal static Document BuildStudioModelDocument(LiveryObjMesh mesh, LiveryModel model, int width, int height)
    {
        var bytes = RasterMemoryBudget.PixelBytes(width, height);
        if (bytes > Array.MaxLength) throw new InvalidDataException("Cet atlas dépasse la capacité du tampon RGBA contigu.");
        using var memory = RasterMemoryBudget.Reserve(checked(bytes * 6), width, height);
        var source = mesh.Source ?? throw new InvalidDataException("Modèle source absent.");
        var guide = StudioModelAtlas.Guide(mesh, width, height).Compact();
        var coverage = mesh.HasActiveUvs ? StudioModelAtlas.Coverage(mesh, width, height) : null;
        var title = source.Name.Length > 240 ? source.Name[..240] : source.Name;
        if (string.IsNullOrWhiteSpace(title)) title = "Projet 3D";
        var document = new Document { Title = title, PageBounds = new(0, 0, guide.WidthMm, guide.HeightMm) };
        document.ActiveLayer.Name = "Décoration";
        var guideLayer = AddTechnicalImage(document, guide, "Guide UV du modèle", mesh.HasActiveUvs);
        document.Layers.Move(document.Layers.IndexOf(guideLayer), 0);
        var coverageLayer = coverage == null ? null : AddTechnicalImage(document, coverage, "Couverture des triangles UV", false);
        if (model.UseSourceTexture && model.Material is >= 0 && source.Material(model.Material.Value).Image is { } index)
        {
            var image = LiveryTextures.Reduce(source.Images[index].Decode(), width, height).Compact();
            var layer = new Layer("Texture d’origine");
            layer.AddShape(new ImageShape(image, new Core.Point(document.PageBounds.CenterX, document.PageBounds.CenterY)));
            document.AddLayer(layer);
            document.Layers.Move(document.Layers.IndexOf(layer), 0);
        }
        var coverageMetadata = coverageLayer == null ? null : new LiveryUvCoverage(coverageLayer.Id, guide.ContentKey, coverage!.ContentKey);
        document.Livery = new("studio3d", $"{source.Sha256}-{model.UvSet}-{model.Material}", "Modèle local", title, width, height,
            guideLayer.Id, null, null, true, [], model, [], guide.ContentKey, null, null, UvCoverage: coverageMetadata);
        document.Livery.Validate();
        ShapeEditPolicy.LockInitialArtwork(document);
        return document;
    }

    private async Task ExportStudioModel(Document document, LiveryProject project, LiveryObjMesh mesh,
        LiveryVariant? variant, bool blender, TextBlock message)
    {
        try
        {
            var executable = blender ? FindBlender() : null;
            if (blender && executable == null) throw new IOException("Blender introuvable. Ouvrez le GLB exporté depuis Blender.");
            var chosen = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = blender ? "Enregistrer le GLB à ouvrir dans Blender" : "Exporter un modèle 3D",
                SuggestedFileName = new string(document.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()) + ".glb",
                DefaultExtension = "glb", ShowOverwritePrompt = true,
                FileTypeChoices = blender ? [StudioExportFiles[0]] : StudioExportFiles
            });
            if (chosen?.TryGetLocalPath() is not { } path || document.Livery != project) return;
            await ExportStudioModelToPath(document, project, mesh, variant, path);
            message.Text = Path.GetFileName(path) + " enregistré.";
            if (executable != null)
            {
                var start = new ProcessStartInfo(executable) { UseShellExecute = false };
                start.ArgumentList.Add("--python-expr");
                start.ArgumentList.Add("import bpy, sys; bpy.ops.wm.read_factory_settings(use_empty=True); bpy.ops.import_scene.gltf(filepath=sys.argv[-1])");
                start.ArgumentList.Add("--");
                start.ArgumentList.Add(path);
                Process.Start(start);
            }
        }
        catch (Exception error) { message.Text = error.Message; }
    }

    internal Task ExportStudioModelToPath(Document document, LiveryProject project, LiveryObjMesh mesh,
        LiveryVariant? variant, string path)
    {
        var source = mesh.Source ?? throw new InvalidDataException("Réassociez le modèle dans le nouveau parcours pour exporter ses matériaux.");
        var model = project.Model;
        if (model == null || model.Sha256 != mesh.Sha256)
            throw new InvalidDataException("Le modèle chargé a changé.");
        var paint = mesh.HasActiveUvs ? CaptureLiveryPaint(document, project,
            LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash), project.Width,
            project.Height, variant, preserveAlpha: StudioModelPreservesAlpha(mesh, project)) : null;
        var otherAtlases = CaptureOtherStudioAtlases(document, source);
        var pbrExport = !Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase);
        var channels = pbrExport && paint != null ? CaptureStudioChannels(document, project, project.Width, project.Height) : null;
        return Task.Run(() =>
        {
            var paints = otherAtlases.Select(atlas => StudioMaterialBaking.Bake(atlas.Pixels, atlas.Width, atlas.Height,
                atlas.Uv, atlas.Material, source, pbrExport ? atlas.Channels : null)).ToList();
            if (paint != null) paints.Add(StudioMaterialBaking.Bake(paint, project.Width, project.Height,
                model.UvSet ?? 0, model.Material, source, channels));
            var name = Path.GetFileName(path);
            var files = source.Export(name, paints.ToArray());
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (files.Keys.Any(resource => resource != name && File.Exists(Path.Combine(directory, resource))))
                throw new IOException("Des ressources compagnons existent déjà. Choisissez un autre nom ou un dossier vide.");
            WriteStudioModelFiles(path, files);
        });
    }

    private static bool StudioModelPreservesAlpha(LiveryObjMesh mesh, LiveryProject project) =>
        project.Game == "studio3d" && mesh.PaintMaterial is >= 0 and var material
        && mesh.Source?.Material(material).Alpha is "BLEND" or "MASK";

    internal static void WriteStudioModelFiles(string path, IReadOnlyDictionary<string, byte[]> files)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var main = Path.GetFileName(path);
        var written = new List<string>();
        try
        {
            foreach (var (name, bytes) in files.Where(pair => pair.Key != main))
            {
                var output = Path.Combine(directory, name);
                using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                written.Add(output);
                stream.Write(bytes);
            }
            var temporary = Path.Combine(directory, $".odl-model-{Guid.NewGuid():N}.tmp");
            written.Add(temporary);
            File.WriteAllBytes(temporary, files[main]);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            foreach (var file in written)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    private static string? FindBlender()
    {
        var name = OperatingSystem.IsWindows() ? "blender.exe" : "blender";
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.Combine(path.Trim('"'), name)).ToList();
        if (OperatingSystem.IsWindows())
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation");
            if (Directory.Exists(root)) candidates.AddRange(Directory.GetDirectories(root, "Blender *")
                .OrderDescending(StringComparer.OrdinalIgnoreCase).Select(path => Path.Combine(path, name)));
        }
        if (OperatingSystem.IsMacOS()) candidates.Add("/Applications/Blender.app/Contents/MacOS/Blender");
        return candidates.FirstOrDefault(File.Exists);
    }
}
