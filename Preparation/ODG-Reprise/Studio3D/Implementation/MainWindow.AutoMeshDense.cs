// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{

    private async Task ReconstructFromStandaloneUv()
    {
        if (await PickWorkshopFile("Gabarit UV pour un véhicule 3D indépendant", new("Gabarit PNG") { Patterns = ["*.png"] }) is not { } path)
            return;
        try
        {
            var guide = await Task.Run(() =>
            {
                using var image = AutoMeshDensePattern.ReadBitmap(path);
                return ImagePixels.FromRgba(image.Width, image.Height, image.GetPixelSpan().ToArray()).Compact();
            });
            if (!await ConfirmDiscardChangesAsync()) return;
            var title = Path.GetFileNameWithoutExtension(path);
            if (title.Length > 240) title = title[..240];
            var prepared = new Document { Title = title, PageBounds = new(0, 0, guide.WidthMm, guide.HeightMm) };
            prepared.ActiveLayer.Name = "Décoration";
            var layer = AddTechnicalImage(prepared, guide, "Gabarit UV source", true);
            prepared.Layers.Move(prepared.Layers.IndexOf(layer), 0);
            var project = new LiveryProject("studio3d", guide.ContentKey, "Modèle local", title, guide.Width, guide.Height,
                layer.Id, null, null, true, [], null, [], guide.ContentKey, null, null);
            project.Validate();
            prepared.Livery = project;
            var current = (Document)_viewModel!.Document;
            OdlSession.Reset();
            current.AdoptOdl(prepared, null);
            current.History.InvalidateSavePoint();
            current.NotifyModified();
            RefreshOpenedDocument();
            if (current.Livery is { } design) await ReconstructVehicle3DAsync(current, design);
        }
        catch (Exception ex) { await OdlMessage("Gabarit UV", ex.GetBaseException().Message); }
    }

    private async Task ReconstructVehicle3DAsync(Document document, LiveryProject project)
    {
        if (_autoMeshBusy || !ReferenceEquals(document.Livery, project)) return;
        _autoMeshBusy = true;
        try { await ShowDenseAssistant(document, project); }
        finally { _autoMeshBusy = false; }
    }

    private async Task ShowDenseAssistant(Document document, LiveryProject project)
    {
        var vehicle = WorkshopCatalog.Resolve(project.Game, project.VehicleClass, project.Vehicle);
        var game = LiveryGames.Get(project.Game);
        var isLmu = game is LeMansUltimateProfile;
        var dialog = new Window
        {
            Title = "Reconstruire le véhicule en 3D", Width = 990, Height = 820,
            MinWidth = 680, MinHeight = 570, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var main = new StackPanel { Margin = new Thickness(18), Spacing = 12 };
        var actions = new StackPanel { Spacing = 8 };
        var status = Note("Créez ou ouvrez un dossier de calibration pour le template du projet.");
        var log = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 85 };
        CancellationTokenSource? job = null;
        string? completedReport = null;
        string? completedCoverage = null;
        var consent = new CheckBox { Content = project.Game == "studio3d"
            ? "Je suis autorisé à utiliser le gabarit et les captures pour reconstruire ce véhicule."
            : "Les conditions du simulateur m’autorisent à utiliser ces captures pour reconstruire le véhicule." };
        var resolution = new ComboBox { ItemsSource = new[] { "4 px · vues très rapprochées", "8 px · standard", "16 px · vues larges" }, SelectedIndex = 1 };
        var makeKit = new Button { Content = "Générer la mire…" };
        var openKit = new Button { Content = "Ouvrir une session…" };
        var close = new Button { Content = "Fermer" };
        close.Click += (_, _) => dialog.Close();
        var cancel = new Button { Content = "Annuler le calcul", IsEnabled = false };
        cancel.Click += (_, _) => job?.Cancel();

        main.Children.Add(Note(project.Game == "studio3d"
            ? $"Véhicule 3D indépendant · {project.Template} · atlas local {project.Width:N0} × {project.Height:N0} px"
            : $"{game.Name} · {vehicle.Label} · {project.Template} · atlas du projet {project.Width:N0} × {project.Height:N0} px"));
        if (project.Game != "studio3d")
            main.Children.Add(Note("La reconstruction conserve le guide, les coordonnées UV et le profil d’export de cette livrée."));
        main.Children.Add(Row(resolution, makeKit, openKit, cancel, close));
        main.Children.Add(status);
        main.Children.Add(consent);
        main.Children.Add(actions);
        main.Children.Add(log);
        dialog.Content = new ScrollViewer { Content = main };

        string? root = null;
        (LiveryModel Binding, LiveryObjMesh Mesh, OdlAttachment Package)? standalone = null;
        DenseKit? kit = null;
        var knownVehicle = _workshopCatalog.FindKnowledge(vehicle);
        var wheelbasePrior = knownVehicle?.FormProfile(DenseTarget.For(project)).Measure(AutoMeshFormDimension.Wheelbase);
        var state = new DenseSession([], [], wheelbasePrior?.Value ?? 0,
            wheelbasePrior == null ? "" : wheelbasePrior.Source + (wheelbasePrior.Estimated ? " · estimation" : ""));
        var defaultState = state;
        var gameRoot = game.DetectRoot();
        string? cameraFolder = null;
        string? stereoFolder = null;
        var baselines = new Dictionary<string, string>(StringComparer.Ordinal);
        string? colmap = AutoMeshDenseCameras.FindExecutable();
        string? stereoExecutable = AutoMeshDenseCameras.FindStereoExecutable();
        var captures = new Dictionary<string, DenseCapture>(StringComparer.OrdinalIgnoreCase);
        Bitmap? image = null;
        AutoMeshIteration? iteration = null;
        AutoMeshRasterWire? wire = null;
        string? wireIdentity = null;
        string? colmapCloud = null;
        string? currentMap = null;

        var frame = new ComboBox { MinWidth = 160 };
        var pose = new ComboBox { MinWidth = 150 };
        var poseName = new TextBox { PlaceholderText = "Nom de la pose", MinWidth = 185 };
        var holdout = new CheckBox { Content = "Vue indépendante" };
        var closeUp = new CheckBox { Content = "Vue rapprochée" };
        var videoTime = new TextBox { PlaceholderText = "Temps vidéo (s)", MinWidth = 142 };
        var wheel = new ComboBox { ItemsSource = Enum.GetValues<DenseWheel>().Select(AutoMeshDense.WheelLabel).ToArray(),
            SelectedIndex = 0, MinWidth = 150 };
        var width = new TextBox { PlaceholderText = "Empattement (m)", Width = 145 };
        var source = new TextBox { PlaceholderText = "Source de l'empattement", MinWidth = 400 };
        var useGpu = new CheckBox { Content = "GPU COLMAP" };
        var fixedLens = new CheckBox { Content = "Focale constante", IsChecked = true };
        var reconstruction = new ComboBox
        {
            ItemsSource = new[] { "006 · Poisson et panneaux mesurés", "006 · Delaunay et panneaux mesurés", "006 · Poisson et transfert UV contrôlé",
                "006 · Panneaux UV", "005 · Enveloppe multivue", "007 · Acquisition adaptative et fusion", "007 · Filaire en pixels déformé",
                "006 · Ball Pivoting et panneaux mesurés", "008 · Hybride et profondeur IA locale", "009 · Panneaux UV sous contraintes",
                "010 · Panneaux UV et surfaces non peintes", "011 · Pièces calibrées et cotes automobiles",
                "012 · Pièces calibrées et courbures locales", "014 · Courbes directrices et panneaux paramétriques",
                "015 · Contrôle et nettoyage des compléments", "016 · Reconstruction indépendante du pare-brise",
                "017 · Reconstruction expérimentale du vitrage" },
            SelectedIndex = (int)AutoMeshSurfaceMode.Adaptive007
        };
        var hullSpacing = new TextBox { PlaceholderText = "Pas (mm)", Text = "25", Width = 90 };
        var computeStereo = new CheckBox { Content = "Calculer les profondeurs avec COLMAP GPU" };
        var localDepth = AutoMeshLocalDepth.Find();
        var useAi = new CheckBox { Content = "Profondeur IA locale (008)", IsChecked = localDepth != null };
        var aiCpu = new CheckBox { Content = "Inférence CPU" };
        var preview = new Canvas { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Black };
        var orientation = Note("Parcourez l’avant, l’arrière, les deux côtés, le dessus et les trois-quarts à plusieurs hauteurs. Ajoutez des poses intermédiaires lorsque les zones UV voisines se recouvrent peu.");
        var fitButton = new Button { Content = "Reconstruire et ouvrir dans le Studio 3D" };
        var installButton = new Button { Content = "Installer le TGA sélectionné" };
        var restoreButton = new Button { Content = "Restaurer la livrée LMU" };
        var closeAfterRestore = false;
        Bind(makeKit, async () =>
        {
            if (await Folder("Où enregistrer la mire ?") is not { } parent) return;
            var target = DenseTarget.For(project) with { CellSize = 4 << resolution.SelectedIndex };
            await OpenKit(await Task.Run(() => AutoMeshDensePattern.Export(parent, target, job!.Token)));
        });
        Bind(openKit, async () =>
        {
            if (await Folder("Dossier contenant mire.json") is { } folder) await OpenKit(folder);
        });
        Bind(fitButton, () => Build(finalize: true));
        Bind(installButton, Install);
        Bind(restoreButton, Restore);
        var film = Button("Extraire l’image vidéo…", ImportVideo);

        actions.Children.Add(orientation);
        if (isLmu)
        {
            actions.Children.Add(Row(frame, installButton, restoreButton, Button("Choisir LMU…", async () =>
            {
                if (await Folder("Racine Steam de Le Mans Ultimate") is { } directory)
                {
                    _ = game.Destination(directory, project);
                    gameRoot = directory;
                    status.Text = directory;
                }
            })));
            actions.Children.Add(Note("Fermez LMU pour installer la première mire. Dans le showroom de cette voiture, utilisez Reload après chaque changement. Gardez la caméra fixe pendant toute la pose. Fermez LMU avant de restaurer."));
        }
        else
        {
            actions.Children.Add(frame);
            actions.Children.Add(Note("Utilisez le mécanisme de livrée autorisé par le simulateur avec les images de cette mire et importez les captures."));
        }
        actions.Children.Add(Row(poseName, holdout, closeUp, Button("Ajouter une pose", AddPose), pose, Button("Importer un dossier de pose…", ImportPose)));
        actions.Children.Add(Row(Button("Importer une capture…", ImportImage), videoTime, film, Button("Analyser les vues", Analyze)));
        actions.Children.Add(Row(Button("Mesurer et proposer les prochaines vues", () => Build(finalize: false)),
            Button("Ouvrir la carte d’acquisition…", async () =>
            {
                if (currentMap != null) await ShowMap(currentMap, dialog);
                else throw new InvalidDataException("Mesurez la couverture avec les vues importées.");
            }), Button("Importer un filaire PSD, XCF ou PNG…", ImportWire)));
        actions.Children.Add(Note("Pour l’échelle et le repère du véhicule, cliquez sur le centre visible de chaque roue dans des poses d’ajustement distinctes."));
        actions.Children.Add(Row(wheel, Button("Effacer ce repère", ClearMark), width, source));
        actions.Children.Add(preview);
        actions.Children.Add(Row(Button("Choisir COLMAP…", ChooseColmap), useGpu, fixedLens,
            Button("Importer les caméras COLMAP…", ChooseCameras), fitButton));
        actions.Children.Add(Row(Button("Maillage AutoMesh-001…", () => Baseline("AutoMesh-001")),
            Button("Maillage AutoMesh-002…", () => Baseline("AutoMesh-002")),
            Button("Importer un masque de silhouette…", ImportSilhouette),
            Button("Importer une référence couleur…", ImportColor)));
        actions.Children.Add(Row(Button("Maillage AutoMesh-007…", () => Baseline("AutoMesh-007")),
            Button("Maillage AutoMesh-009…", () => Baseline("AutoMesh-009")),
            Button("Maillage AutoMesh-010…", () => Baseline("AutoMesh-010")),
            Button("Maillage UV de référence…", () => Baseline("Référence UV"))));
        var contours = AutoMeshForm.SegmentedParts.Select(part => (Label: AutoMeshSemantics.Name(part), Mask: AutoMeshForm.MaskName(part)))
            .Concat(new[] { (Label: "Vitre latérale gauche", GlassComponent.Left.Mask),
                (Label: "Vitre latérale droite", GlassComponent.Right.Mask) }).ToArray();
        var piece = new ComboBox { ItemsSource = contours.Select(contour => contour.Label).ToArray(), SelectedIndex = 0 };
        actions.Children.Add(Row(Button("Structure et cotes automobiles…", EditForm), piece,
            Button("Importer un contour de pièce…", ImportPart)));
        actions.Children.Add(Row(Button("Construire les panneaux paramétriques…", async () =>
        {
            Permit();
            if (wire == null) throw new InvalidDataException("Importez et vectorisez le filaire UV de la session.");
            var target = kit!.Target;
            var hash = ParametricWireHash(wire);
            var initial = state.Construction is { } saved && saved.WireHash == hash
                ? saved : new ParametricConstruction(1, target, hash, []);
            if (await EditParametricConstruction(dialog, initial, target, hash, wire) is not { } revised) return;
            state = state with { Construction = revised };
            SaveState();
            reconstruction.SelectedIndex = (int)AutoMeshSurfaceMode.Parametric014;
        })));
        actions.Children.Add(Row(reconstruction, Note("Pas d’enveloppe (mm)"), hullSpacing));
        actions.Children.Add(Note("Pour la reconstruction surfacique, importez les profondeurs et normales calibrées ou activez la stéréo. Les panneaux UV fonctionnent sur CPU."));
        actions.Children.Add(Row(useAi, aiCpu, Button("Importer un nuage COLMAP…", async () =>
        {
            if (await FilePicker("Nuage orienté dans le repère des caméras COLMAP", new("Nuage COLMAP PLY") { Patterns = ["*.ply"] }) is not { } path) return;
            colmapCloud = path;
            log.Text = "Nuage COLMAP · " + path;
        }), Button("Retirer le nuage", () =>
        {
            colmapCloud = null;
            log.Text = "Nuage retiré de la session.";
            return Task.CompletedTask;
        })));
        actions.Children.Add(Row(computeStereo, Button("Choisir COLMAP pour la stéréo…", async () =>
        {
            var fileType = new FilePickerFileType("Exécutable COLMAP") { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*"] };
            if (await FilePicker("Exécutable COLMAP avec CUDA ou HIP", fileType) is not { } path) return;
            stereoExecutable = path;
            log.Text = "Moteur de stéréo · " + path;
        }), Button("Importer les cartes de profondeur COLMAP…", async () =>
        {
            if (await Folder("Dossier depth_maps de la calibration courante") is not { } folder) return;
            if (!Directory.EnumerateFiles(folder, "*.geometric.bin").Any())
                throw new InvalidDataException("Le dossier doit contenir les cartes COLMAP géométriques des poses d’ajustement.");
            stereoFolder = folder;
            log.Text = "Profondeurs associées à la session · " + folder;
        }), Button("Retirer les profondeurs importées", () =>
        {
            stereoFolder = null;
            colmapCloud = null;
            log.Text = "Profondeurs importées retirées.";
            return Task.CompletedTask;
        })));
        actions.IsEnabled = false;
        pose.SelectionChanged += (_, _) =>
        {
            ShowPreview();
            SuggestFrame();
        };
        frame.SelectionChanged += (_, _) => Refresh();
        consent.IsCheckedChanged += (_, _) => Refresh();
        preview.PointerPressed += (_, e) =>
        {
            if (image == null || SelectedPose() is not { Holdout: false } current || wheel.SelectedIndex < 0
                || !e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed || job != null) return;
            var pixel = e.GetPosition(preview);
            var mark = new DenseWheelMark(current.Name, (DenseWheel)wheel.SelectedIndex,
                (float)(pixel.X * image.PixelSize.Width / preview.Width), (float)(pixel.Y * image.PixelSize.Height / preview.Height));
            state = state with { Marks = [.. state.Marks.Where(m => m.View != current.Name || m.Wheel != mark.Wheel), mark] };
            SaveState();
            ShowMarks(current.Name);
        };
        dialog.Closing += (_, e) =>
        {
            if (closeAfterRestore) return;
            if (job != null) { e.Cancel = true; return; }
            if (root == null || !AutoMeshDenseSession.IsInstalled(root)) return;
            e.Cancel = true;
            _ = RestoreAndClose();
        };
        await dialog.ShowDialog(this);
        image?.Dispose();
        if (completedReport != null)
        {
            var linked = false;
            if (standalone is { } saved && document.Livery == project && ReferenceEquals(_viewModel?.Document, document))
            {
                var updated = project with { Model = saved.Binding };
                UpdateLiveryBinding(document, updated, "Associer la reconstruction 3D", saved.Package, null);
                _liveryMesh = saved.Mesh;
                _liveryMeshDocument = document.OdlId;
                OpenWorkshopPreview(document, updated, saved.Mesh, 2);
                linked = true;
            }
            else if (project.Game != "studio3d")
                linked = await TryUsePreparedVehicleModel(document, project, openMixed: true, replaceExisting: true);
            var message = linked ? completedReport
                : completedReport + "\nMaillage enregistré dans la bibliothèque. L’association au Studio n’a pas abouti.";
            if (completedCoverage is { } map && File.Exists(map))
            {
                var report = LiveryDialog("Reconstruction AutoMesh", out var body);
                var details = Note(message);
                body.Children.Add(details);
                body.Children.Add(LiveryRow(LiveryButton("Examiner la carte d’acquisition…", async () =>
                {
                    try
                    {
                        await ShowMap(map, report);
                    }
                    catch (Exception ex) { details.Text = message + "\n" + ex.GetBaseException().Message; }
                }), LiveryButton("Fermer", () => report.Close())));
                await report.ShowDialog(this);
            }
            else await OdlMessage("Reconstruction AutoMesh", message);
        }

        static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
        async Task ShowMap(string map, Window owner)
        {
            var mesh = await Task.Run(() => StudioModel.Read(map).Mesh(0, 8, enablePainting: false));
            var view = LiveryDialog("Carte d’acquisition AutoMesh", out var content);
            view.Width = 1000;
            view.Height = 720;
            var inspection = new LiveryPreviewControl(mesh, [], showroom: true) { Height = 535 };
            inspection.SetScene(new ShowroomScene(Exposure: .35f, Floor: false));
            view.Closed += (_, _) => inspection.Dispose();
            content.Children.Add(Note("Rouge · zones à documenter. Gris · observations cohérentes."));
            content.Children.Add(new Grid { Height = 535, Children = { inspection.AttachGpu(), inspection } });
            content.Children.Add(LiveryButton("Fermer", () => view.Close()));
            await view.ShowDialog(owner);
        }
        static WrapPanel Row(params Control[] values)
        {
            var panel = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var value in values)
            {
                value.Margin = new Thickness(0, 0, 7, 5);
                panel.Children.Add(value);
            }
            return panel;
        }
        Button Button(string label, Func<Task> work)
        {
            var button = new Button { Content = label };
            Bind(button, work);
            return button;
        }
        void Bind(Button button, Func<Task> work) => button.Click += async (_, _) => await Run(work);
        async Task Run(Func<Task> work)
        {
            if (job != null) return;
            using var running = new CancellationTokenSource();
            job = running;
            makeKit.IsEnabled = openKit.IsEnabled = actions.IsEnabled = close.IsEnabled = false;
            cancel.IsEnabled = true;
            try { await work(); }
            catch (OperationCanceledException) { log.Text = "Calcul annulé."; }
            catch (Exception ex) { log.Text = ex.GetBaseException().Message; }
            finally
            {
                job = null;
                actions.IsEnabled = root != null;
                makeKit.IsEnabled = openKit.IsEnabled = close.IsEnabled = true;
                cancel.IsEnabled = false;
                Refresh();
            }
        }
        async Task<string?> Folder(string title) =>
            (await dialog.StorageProvider.OpenFolderPickerAsync(new() { Title = title })).FirstOrDefault()?.TryGetLocalPath();

        async Task<string?> FilePicker(string title, FilePickerFileType filter) =>
            (await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = [filter] }))
                .FirstOrDefault()?.TryGetLocalPath();

        void Refresh()
        {
            restoreButton.IsEnabled = root != null && isLmu && AutoMeshDenseSession.IsInstalled(root);
            installButton.IsEnabled = consent.IsChecked == true && frame.SelectedItem is string;
            fitButton.IsEnabled = consent.IsChecked == true && state.Poses.Length > 0;
        }
        void Permit()
        {
            if (consent.IsChecked != true) throw new InvalidDataException("Confirmez l’autorisation d’utiliser le gabarit et les captures.");
        }
        async Task OpenKit(string folder)
        {
            if (root != null && AutoMeshDenseSession.IsInstalled(root))
                throw new IOException("Restaurez la livrée temporaire avant de changer de session.");
            var openedKit = await Task.Run(() => AutoMeshDenseSession.LoadKit(folder, project));
            var openedState = AutoMeshDenseSession.Load(folder, defaultState.Wheelbase, defaultState.ScaleSource);
            kit = openedKit;
            stereoFolder = null;
            iteration = null;
            wire = null;
            wireIdentity = null;
            currentMap = null;
            state = openedState;
            captures.Clear();
            root = folder;
            width.Text = state.Wheelbase > 0 ? state.Wheelbase.ToString(CultureInfo.CurrentCulture) : "";
            source.Text = state.ScaleSource;
            frame.ItemsSource = kit.Frames;
            frame.SelectedIndex = 0;
            RefreshPoses();
            status.Text = folder;
            log.Text = $"{kit.Frames.Length} images par pose. Placez les prises dans « captures » ou importez-les dans l'assistant.";
        }
        DensePose? SelectedPose() => pose.SelectedIndex >= 0 && pose.SelectedIndex < state.Poses.Length ? state.Poses[pose.SelectedIndex] : null;
        void RefreshPoses(string? selected = null)
        {
            pose.ItemsSource = state.Poses.Select(p => p.Name + (p.Holdout ? " · contrôle" : "") + (p.CloseUp ? " · rapprochée" : "")).ToArray();
            var index = Array.FindIndex(state.Poses, p => p.Name == selected);
            pose.SelectedIndex = index >= 0 ? index : state.Poses.Length > 0 ? 0 : -1;
            ShowPreview();
            SuggestFrame();
        }
        void SaveState() => AutoMeshDenseSession.Save(root!, state);

        Task AddPose()
        {
            var name = poseName.Text?.Trim() ?? "";
            if (state.Poses.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Une pose porte déjà ce nom.");
            Directory.CreateDirectory(AutoMeshDenseSession.PoseDirectory(root!, name));
            state = state with { Poses = [.. state.Poses, new(name, holdout.IsChecked == true, closeUp.IsChecked == true)] };
            SaveState();
            RefreshPoses(name);
            poseName.Text = "";
            return Task.CompletedTask;
        }
        async Task ImportWire()
        {
            Permit();
            if (await FilePicker("Filaire du template UV", new("PSD, XCF ou PNG") { Patterns = ["*.psd","*.xcf","*.png"] }) is not { } path)
                return;
            var loaded = await Task.Run(() => AutoMeshWireSource.Read(path), job!.Token);
            if (loaded.Width != kit!.Target.Width || loaded.Height != kit.Target.Height)
                throw new InvalidDataException("Le filaire doit conserver les dimensions du template de la session.");
            if (loaded.Layers.Length == 0) throw new InvalidDataException("Aucun calque de peinture dans le filaire.");
            var chooser = LiveryDialog("Choisir le calque du filaire UV", out var panel);
            var layers = new ComboBox { ItemsSource = loaded.Layers, SelectedIndex = Array.FindIndex(loaded.Layers,
                l => l.Name.Contains("wire", StringComparison.OrdinalIgnoreCase) || l.Name.Contains("filaire", StringComparison.OrdinalIgnoreCase)) };
            if (layers.SelectedIndex < 0) layers.SelectedIndex = 0;
            var ink = new ComboBox { ItemsSource = new[] { "Automatique", "Traits sombres", "Traits clairs", "Opacité" }, SelectedIndex = 0 };
            var strength = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 50, Width = 90 };
            panel.Children.Add(LiveryRow(layers, ink, LiveryLabel("Seuil %"), strength));
            panel.Children.Add(LiveryRow(LiveryButton("Vectoriser", () => chooser.Close(true)),
                LiveryButton("Annuler", () => chooser.Close(false))));
            if (!await chooser.ShowDialog<bool>(dialog) || layers.SelectedItem is not AutoMeshWireLayer layer) return;
            var polarity = (AutoMeshWireInk)ink.SelectedIndex;
            var contrast = (float)(strength.Value ?? 50) / 100;
            var token = job!.Token;
            var exported = await Task.Run(() =>
            {
                var traced = AutoMeshRasterWire.Trace(loaded, layer, polarity, contrast, token);
                var folder = Directory.CreateDirectory(Path.Combine(root!, LiveryDelivery.NewLiveryName("Filaire-UV"))).FullName;
                var flat = AutoMeshWirePanels.Flat(traced);
                var evidence = new Dictionary<string, AutoMeshSurfaceInfo> { [flat.Name] = AutoMeshWirePanels.EstimateEvidence("Filaire à plat") };
                LiveryDelivery.Write(Path.Combine(folder, "filaire-vectorise.svg"), Encoding.UTF8.GetBytes(traced.Svg()));
                LiveryDelivery.Write(Path.Combine(folder, "panneaux-a-plat.glb"), StudioModel.WriteAutoMesh([flat], provenance: evidence));
                var identity = WorkshopAsset.Read(path, "Filaire en pixels").Sha256;
                WriteDenseReport(Path.Combine(folder, "origine.json"), new { Source = Path.GetFileName(path), Sha256 = identity, Layer = layer.Name,
                    Polarity = traced.Ink, Contrast = contrast, Contours = traced.Faces.Length, traced.OpenEnds, traced.RejectedContours });
                return (traced, folder, identity);
            }, token);
            wire = exported.traced;
            wireIdentity = exported.identity;
            log.Text = $"{wire.Faces.Length:N0} faces fermées · {wire.Junctions.Length:N0} intersections · {wire.OpenEnds:N0} extrémités ouvertes.\n{exported.folder}";
        }
        async Task ImportPose()
        {
            Permit();
            if (await Folder("Dossier des images d'une pose") is not { } folder) return;
            var name = string.IsNullOrWhiteSpace(poseName.Text) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) : poseName.Text.Trim();
            var mandatory = kit!.Frames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = Directory.EnumerateFiles(folder).Where(file => mandatory.Contains(Path.GetFileNameWithoutExtension(file))
                && AutoMeshDensePattern.ImageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).ToArray();
            if (files.Length != mandatory.Count || files.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).Count() != mandatory.Count)
                throw new IOException("Le dossier doit contenir exactement une image pour chaque nom indiqué dans CAPTURE.txt.");
            poseName.Text = name;
            await AddPose();
            foreach (var file in files)
            {
                var target = Path.Combine(AutoMeshDenseSession.PoseDirectory(root!, name), Path.GetFileName(file));
                if (!target.Equals(file, StringComparison.OrdinalIgnoreCase)) File.Copy(file, target, overwrite: false);
            }
            foreach (var extra in new[] { "silhouette.png", AutoMeshColorStudy.FileName })
            {
                var input = Path.Combine(folder, extra);
                var target = Path.Combine(AutoMeshDenseSession.PoseDirectory(root!, name), extra);
                if (File.Exists(input) && !target.Equals(input, StringComparison.OrdinalIgnoreCase))
                    File.Copy(input, target, overwrite: false);
            }
            ShowPreview();
            SuggestFrame();
        }
        string FrameOutput(string extension)
        {
            if (SelectedPose() is not { } current || frame.SelectedItem is not string key)
                throw new InvalidDataException("Sélectionnez une pose et une image de la mire.");
            var directory = AutoMeshDenseSession.PoseDirectory(root!, current.Name);
            if (FindImage(directory, key) is { } present)
                throw new IOException($"Capture déjà présente : {present}");
            captures.Remove(current.Name);
            return Path.Combine(directory, key + extension);
        }
        async Task ImportImage()
        {
            Permit();
            if (await FilePicker("Capture du showroom", new("Images") { Patterns = AutoMeshDensePattern.ImageExtensions.Select(e => "*" + e).ToArray() }) is not { } path)
                return;
            using (var validation = AutoMeshDensePattern.ReadBitmap(path)) { }
            File.Copy(path, FrameOutput(Path.GetExtension(path)), overwrite: false);
            ShowPreview();
            SuggestFrame();
        }
        async Task ImportVideo()
        {
            Permit();
            if (StudioVideoEncoder.FindExecutable() is not { } ffmpeg)
                throw new InvalidDataException("FFmpeg est requis pour extraire une image vidéo. Vous pouvez aussi importer une séquence PNG.");
            if ((!double.TryParse(videoTime.Text, CultureInfo.CurrentCulture, out var seconds)
                && !double.TryParse(videoTime.Text, CultureInfo.InvariantCulture, out seconds))
                || !double.IsFinite(seconds) || seconds < 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
                throw new InvalidDataException("Indiquez le temps de l'image en secondes.");
            if (await FilePicker("Vidéo du showroom", new("Vidéos") { Patterns = ["*.mp4", "*.mkv", "*.webm", "*.mov", "*.avi"] }) is not { } path)
                return;
            await AutoMeshDenseCameras.ExtractVideoFrame(ffmpeg, path, TimeSpan.FromSeconds(seconds), FrameOutput(".png"), job!.Token);
            ShowPreview();
            SuggestFrame();
        }
        static string? FindImage(string directory, string key) =>
            Directory.Exists(directory) ? Directory.EnumerateFiles(directory).FirstOrDefault(file =>
                Path.GetFileNameWithoutExtension(file).Equals(key, StringComparison.OrdinalIgnoreCase)
                && AutoMeshDensePattern.ImageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) : null;

        void SuggestFrame()
        {
            if (root == null || kit == null || SelectedPose() is not { } current) return;
            var directory = AutoMeshDenseSession.PoseDirectory(root, current.Name);
            frame.SelectedItem = kit.Frames.FirstOrDefault(key => FindImage(directory, key) == null) ?? kit.Frames[0];
            var complete = kit.Frames.Count(key => FindImage(directory, key) != null);
            status.Text = $"{root}\n{current.Name} · {complete}/{kit.Frames.Length} images · " +
                (current.Holdout ? "contrôle indépendant" : "ajustement");
        }
        void ShowPreview()
        {
            preview.Children.Clear();
            image?.Dispose();
            image = null;
            preview.IsVisible = false;
            if (root == null || SelectedPose() is not { } current
                || FindImage(AutoMeshDenseSession.PoseDirectory(root, current.Name), "ancre") is not { } path) return;
            try { image = new Bitmap(path); }
            catch (Exception ex) { log.Text = ex.GetBaseException().Message; return; }
            var scale = Math.Min(820d / image.PixelSize.Width, 390d / image.PixelSize.Height);
            preview.Width = image.PixelSize.Width * scale;
            preview.Height = image.PixelSize.Height * scale;
            preview.Children.Add(new Image { Source = image, Width = preview.Width, Height = preview.Height, Stretch = Stretch.Fill });
            preview.IsVisible = true;
            ShowMarks(current.Name);
        }
        void ShowMarks(string name)
        {
            if (image == null) return;
            while (preview.Children.Count > 1) preview.Children.RemoveAt(preview.Children.Count - 1);
            foreach (var mark in state.Marks.Where(m => m.View == name))
            {
                var indicator = new Ellipse { Width = 12, Height = 12, StrokeThickness = 2,
                    Stroke = mark.Wheel is DenseWheel.RearLeft or DenseWheel.RearRight ? Brushes.Gold : Brushes.Cyan, IsHitTestVisible = false };
                Canvas.SetLeft(indicator, mark.X / image.PixelSize.Width * preview.Width - 6);
                Canvas.SetTop(indicator, mark.Y / image.PixelSize.Height * preview.Height - 6);
                ToolTip.SetTip(indicator, AutoMeshDense.WheelLabel(mark.Wheel));
                preview.Children.Add(indicator);
            }
        }
        Task ClearMark()
        {
            if (SelectedPose() is { } current)
            {
                state = state with { Marks = state.Marks.Where(m => m.View != current.Name || m.Wheel != (DenseWheel)wheel.SelectedIndex).ToArray() };
                SaveState();
                ShowMarks(current.Name);
            }
            return Task.CompletedTask;
        }
        async Task Install()
        {
            Permit();
            if (frame.SelectedItem is not string selected || gameRoot == null)
                throw new InvalidDataException("Choisissez une installation LMU et le TGA de calibration à afficher.");
            await Task.Run(() => AutoMeshDenseSession.InstallFrame(root!, gameRoot, project, kit!, selected));
            log.Text = $"{selected} installé. Utilisez Reload et capturez cette image sans déplacer la caméra.";
        }
        async Task Restore()
        {
            await Task.Run(() => AutoMeshDenseSession.Restore(root!, project));
            log.Text = "Les fichiers d'origine ont été restaurés et vérifiés.";
        }
        async Task RestoreAndClose()
        {
            await Run(Restore);
            if (!AutoMeshDenseSession.IsInstalled(root!))
            {
                closeAfterRestore = true;
                dialog.Close();
            }
        }
        async Task ChooseColmap()
        {
            if (await FilePicker("Exécutable COLMAP", new("Exécutable COLMAP") { Patterns = ["colmap.exe", "colmap"] }) is not { } path)
                return;
            colmap = path;
            cameraFolder = null;
            log.Text = path;
        }
        async Task ChooseCameras()
        {
            if (await Folder("Dossier COLMAP TXT contenant cameras.txt et images.txt") is not { } folder) return;
            var values = await Task.Run(() => AutoMeshDenseCameras.ReadColmap(folder));
            cameraFolder = folder;
            log.Text = $"{values.Count} poses importées. Les noms d'images doivent correspondre à ceux des dossiers de poses.";
        }
        async Task Baseline(string name)
        {
            if (await FilePicker($"Maillage métrique {name} de ce véhicule", new("Modèle AutoMesh") { Patterns = ["*.glb"] }) is not { } path)
                return;
            baselines[name] = path;
            log.Text = string.Join("\n", baselines.Select(pair => $"{pair.Key} · {pair.Value}"));
        }
        Task ImportSilhouette() => ImportPoseReference("silhouette.png", "Masque de la silhouette, véhicule blanc sur fond noir");
        Task ImportColor() => ImportPoseReference(AutoMeshColorStudy.FileName, "Capture couleur avec la même caméra que l’ancre");
        Task ImportPart() => ImportPoseReference(contours[piece.SelectedIndex].Mask,
            "Masque complet de la pièce, en blanc sur fond noir, à la résolution de l’ancre");

        async Task EditForm()
        {
            var atlas = kit?.Target ?? throw new InvalidDataException("Ouvrez une session de calibration pour ce gabarit.");
            var profile = state.Form ?? AutoMeshFormProfile.Default(atlas, vehicle, knownVehicle);
            if (await EditAutoMeshForm(dialog, profile) is not { } revised) return;
            state = state with { Form = revised };
            if (revised.Measure(AutoMeshFormDimension.Wheelbase) is { } scale)
            {
                width.Text = scale.Value.ToString(CultureInfo.CurrentCulture);
                source.Text = scale.Source + (scale.Estimated ? " · estimation" : "");
            }
            SaveState();
            log.Text = AutoMeshFormProfile.Name(revised.Family) + $" · {revised.Measures.Length} cotes renseignées.";
        }
        async Task ImportPoseReference(string fileName, string title)
        {
            Permit();
            if (SelectedPose() is not { } current) throw new InvalidDataException("Sélectionnez une pose.");
            if (await FilePicker(title, new("Image PNG") { Patterns = ["*.png"] }) is not { } path)
                return;
            var directory = AutoMeshDenseSession.PoseDirectory(root!, current.Name);
            using var mask = AutoMeshDensePattern.ReadBitmap(path);
            if (FindImage(directory, "ancre") is not { } anchor)
                throw new InvalidDataException("Importez d'abord l'ancre de cette pose.");
            using var reference = AutoMeshDensePattern.ReadBitmap(anchor);
            if ((reference.Width, reference.Height) != (mask.Width, mask.Height))
                throw new InvalidDataException("L’image et l'ancre doivent avoir la même résolution.");
            File.Copy(path, Path.Combine(directory, fileName), overwrite: false);
            log.Text = $"Image importée · {current.Name} · {fileName}";
        }
        async Task Analyze()
        {
            Permit();
            captures.Clear();
            var token = job!.Token;
            var unreadable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in state.Poses)
            {
                status.Text = $"Décodage de {item.Name}";
                try
                {
                    captures.Add(item.Name, (await Task.Run(() => AutoMeshDensePattern.Read(
                        AutoMeshDenseSession.PoseDirectory(root!, item.Name), kit!.Target, item.Holdout, token), token)) with { CloseUp = item.CloseUp });
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { unreadable[item.Name] = ex.Message; }
            }
            var known = captures.Values.ToArray();
            var typicalSharpness = known.Where(item => item.Sharpness > 0).Select(item => item.Sharpness).Order().ToArray();
            var medianSharpness = typicalSharpness.Length == 0 ? 0 : typicalSharpness[typicalSharpness.Length / 2];
            var lines = state.Poses.Select(item =>
            {
                if (!captures.TryGetValue(item.Name, out var c)) return $"{item.Name} · {unreadable[item.Name]}";
                var duplicates = known.Where(other => other.Name != c.Name && other.Width == c.Width && other.Height == c.Height)
                    .Any(other => IsRedundant(c, other));
                return $"{c.Name} · {c.Samples.Count - c.Ambiguous:N0} cellules · {c.Ambiguous:N0} ambiguës · netteté {c.Sharpness:F0}" +
                    (c.Sharpness < .35 * medianSharpness || c.Sharpness < 12 ? " · flou possible" : "") +
                    (duplicates ? " · pose redondante" : "");
            }).ToArray();
            log.Text = string.Join("\n", lines);
            status.Text = $"{root}\n{known.Length} séries décodées sur {state.Poses.Length}.";
        }
        async Task Build(bool finalize)
        {
            Permit();
            if (root != null && AutoMeshDenseSession.IsInstalled(root)) await Restore();
            if ((!double.TryParse(width.Text, CultureInfo.CurrentCulture, out var wheelbase)
                && !double.TryParse(width.Text, CultureInfo.InvariantCulture, out wheelbase))
                || !double.IsFinite(wheelbase) || wheelbase <= 0 || string.IsNullOrWhiteSpace(source.Text))
                throw new InvalidDataException("Renseignez l'empattement en mètres et sa source.");
            if (cameraFolder == null && colmap == null)
                throw new InvalidDataException("Choisissez COLMAP pour estimer les poses ou importez des caméras perspectives calibrées.");
            var mode = (AutoMeshSurfaceMode)reconstruction.SelectedIndex;
            var hybridMode = mode == AutoMeshSurfaceMode.Hybrid008;
            var vehicleForm = mode is AutoMeshSurfaceMode.VehicleForm011 or AutoMeshSurfaceMode.VehicleForm012
                or AutoMeshSurfaceMode.Parametric014 or AutoMeshSurfaceMode.Cleanup015 or AutoMeshSurfaceMode.Windscreen016
                or AutoMeshSurfaceMode.Glazing017;
            var hybridPanels = mode == AutoMeshSurfaceMode.PanelsAndSurfaces010 || vehicleForm;
            var hull = mode is AutoMeshSurfaceMode.Reference005 or AutoMeshSurfaceMode.Adaptive007 or AutoMeshSurfaceMode.Hybrid008;
            if (finalize && (mode is AutoMeshSurfaceMode.Raster007 or AutoMeshSurfaceMode.Panels009 || hybridPanels) && wire == null)
                throw new InvalidDataException("Importez et vectorisez un filaire avant de reconstruire les panneaux raster.");
            var voxel = 0f;
            if (finalize && (hull || hybridPanels) && ((!float.TryParse(hullSpacing.Text, CultureInfo.CurrentCulture, out voxel)
                && !float.TryParse(hullSpacing.Text, CultureInfo.InvariantCulture, out voxel))
                || !float.IsFinite(voxel) || voxel <= 0))
                throw new InvalidDataException("Indiquez un pas d’enveloppe positif en millimètres.");
            state = state with { Wheelbase = wheelbase, ScaleSource = source.Text.Trim() };
            SaveState();
            await Analyze();
            var complete = captures.Values.ToArray();
            if (complete.Count(c => !c.Holdout && c.Samples.Count > c.Ambiguous) < 2)
                throw new InvalidDataException("Des poses d’ajustement avec cellules UV décodées et recouvrantes sont nécessaires.");
            var output = Directory.CreateDirectory(Path.Combine(root!, LiveryDelivery.NewLiveryName("Reconstruction"))).FullName;
            var token = job!.Token;
            IProgress<string> progress = new Progress<string>(message => status.Text = message);
            var useCameraGpu = useGpu.IsChecked == true;
            var sharedLens = fixedLens.IsChecked == true;
            var cameraSource = cameraFolder != null ? "COLMAP TXT importé · indépendance des caméras selon la provenance"
                : "COLMAP SIFT · ajustement séparé et localisation des vues de contrôle";
            var cameras = cameraFolder is { } imported
                ? await Task.Run(() => AutoMeshDenseCameras.ReadColmap(imported), token)
                : await Task.Run(() => AutoMeshDenseCameras.Estimate(colmap!, output, complete.Where(c => c.Samples.Count > c.Ambiguous).ToArray(),
                    useCameraGpu, sharedLens, progress, token), token);
            var adaptive = !finalize || mode is AutoMeshSurfaceMode.Adaptive007 or AutoMeshSurfaceMode.Raster007
                or AutoMeshSurfaceMode.Hybrid008 or AutoMeshSurfaceMode.Panels009 || hybridPanels;
            if (adaptive)
            {
                iteration = await Task.Run(() => AutoMeshAdaptive.Run(kit!.Target, complete, cameras, state.Marks, state.Wheelbase,
                    state.ScaleSource, cameraSource, stereoFolder, iteration, progress, token), token);
                WriteDenseReport(Path.Combine(output, "acquisition-007.json"), iteration.Report);
                currentMap = Path.Combine(output, "carte-acquisition.glb");
                LiveryDelivery.Write(currentMap, StudioModel.WriteAutoMesh(iteration.Map.Visualization,
                    provenance: new Dictionary<string, AutoMeshSurfaceInfo>()));
                if (!finalize)
                {
                    await Task.Run(() => SaveDenseOutputs(output,iteration.Input.Fit,token),token);
                    var report007 = iteration.Report;
                    var gain = report007.DeltaObservedArea is { } delta && report007.SupportArea > 0
                        ? $" · variation {delta / report007.SupportArea * 100:+0.00;-0.00;0.00} points sur le support fixe" : "";
                    var suggested = report007.Directions.Where(p => p.CloseUp == null).FirstOrDefault();
                    var detail = report007.Directions.Where(p => p.CloseUp != null).FirstOrDefault();
                    log.Text = $"{report007.AcceptedPoints:N0} points triangulés · +{report007.NewlyTriangulated:N0} / −{report007.LostTriangulated:N0} cellules."
                        + $"\n{report007.ObservedArea:F3} m² observés sur {report007.SupportArea:F3} m² de support{gain}."
                        + (suggested == null ? "" : $"\nVue générale · azimut {suggested.Azimuth}°, élévation {suggested.Elevation}° · {string.Join(", ", suggested.Regions)}.")
                        + (detail?.CloseUp is not { } aim ? "" : $"\nVue rapprochée · {detail.Regions[0]} · {aim.DistanceMetres:F2} m · azimut {detail.Azimuth}°, élévation {detail.Elevation}°.")
                        + $"\n{output}";
                    status.Text = "Importez une pose complémentaire puis mesurez à nouveau.";
                    return;
                }
            }
            var fit = adaptive ? iteration!.Input.Fit : await Task.Run(() => AutoMeshDense.Reconstruct(kit!.Target, complete, cameras,
                state.Marks, state.Wheelbase, state.ScaleSource, cameraSource, progress, token), token);
            var glb = await Task.Run(() => SaveDenseOutputs(output, fit, token), token);
            var fusionMessage = "";
            string? fusedPath = null;
            var version = 3;
            if (hull)
            {
                status.Text = "Calcul de l’enveloppe et raccord aux surfaces UV observées";
                var computeDepth = computeStereo.IsChecked == true;
                var enableAi = useAi.IsChecked == true;
                var forceCpu = aiCpu.IsChecked == true;
                (fusedPath, fusionMessage) = await Task.Run(async () =>
                {
                    try
                    {
                        var result = AutoMeshPerspectiveHull.Reconstruct(fit, complete, cameras, voxel / 1000, token);
                        var depthPath = stereoFolder;
                        var depthMessage = "";
                        AutoMeshDepthResult depth;
                        try
                        {
                            if (depthPath == null && computeDepth)
                            {
                                if (stereoExecutable == null) throw new InvalidDataException("COLMAP est requis pour calculer les profondeurs.");
                                depthPath = await AutoMeshColmapStereo.Compute(stereoExecutable, Path.Combine(output, "colmap-mvs"), fit,
                                    result.Surface, complete, cameras, progress, token);
                            }
                            depth = AutoMeshDepthFusion.Fuse(depthPath, fit, result, complete, cameras, token);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or RasterImportException)
                        {
                            depthMessage = "\nProfondeurs indisponibles · " + ex.GetBaseException().Message;
                            depth = AutoMeshDepthFusion.Fuse(null, fit, result, complete, cameras, token);
                        }
                        var fusion = AutoMeshFusion.Fuse(fit, result, complete, cameras, token, depth);
                        var path = Path.Combine(output, "vehicule-fusionne.glb");
                        var parts = fusion.Parts;
                        var provenance = fusion.Report.Surfaces;
                        if (hybridMode)
                        {
                            AutoMeshDepthInference? inference = null;
                            if (enableAi)
                            {
                                try
                                {
                                    if (localDepth == null) throw new InvalidDataException("Le moteur IA local est introuvable.");
                                    progress.Report("Inférence locale des profondeurs couleur");
                                    inference = await localDepth.Run(Path.Combine(output,"inference-008"),complete,cameras,token,cpu:forceCpu);
                                }
                                catch (Exception ex) when (ex is IOException or InvalidDataException or System.ComponentModel.Win32Exception)
                                {
                                    depthMessage += "\nIA locale indisponible · " + ex.GetBaseException().Message;
                                }
                            }
                            try
                            {
                                AutoMeshPart? wireCandidate = null;
                                if (wire != null)
                                {
                                    var estimate = AutoMeshWirePanels.Fit(wire,fit,token,alignSeams:true);
                                    wireCandidate = estimate.Estimated;
                                    WriteDenseReport(Path.Combine(output,"panneaux-008.json"),new { Sha256 = wireIdentity,estimate.Report });
                                    if (wireCandidate != null)
                                        LiveryDelivery.Write(Path.Combine(output,"panneaux-proposes.glb"),StudioModel.WriteAutoMesh([wireCandidate],
                                            provenance:new Dictionary<string,AutoMeshSurfaceInfo> { [wireCandidate.Name] =
                                                AutoMeshWirePanels.EstimateEvidence("Filaire déformé et coutures contraintes") },compact:true));
                                }
                                progress.Report("Validation de la profondeur et fusion locale des preuves");
                                var hybrid = AutoMeshHybrid.Build(fusion,fit,complete,cameras,inference,depthPath,colmapCloud,wireCandidate,token);
                                WriteDenseReport(Path.Combine(output,"hybride-008.json"),hybrid.Report);
                                if (hybrid.Report.After.NonManifoldEdges <= hybrid.Report.Before.NonManifoldEdges)
                                {
                                    parts = hybrid.Parts;
                                    provenance = hybrid.Provenance;
                                    depthMessage += $"\n008 · {hybrid.Report.CloudTriangles:N0} triangles guidés par COLMAP et {hybrid.Report.AiTriangles:N0} par l’IA.";
                                }
                                else depthMessage += "\nLe contrôle des raccords conserve la fusion 007. Rapport · hybride-008.json.";
                            }
                            catch (Exception ex) when (ex is InvalidDataException or IOException)
                            {
                                depthMessage += "\nFusion 007 conservée · " + ex.GetBaseException().Message;
                            }
                        }
                        LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(parts, provenance: provenance, compact: adaptive));
                        LiveryDelivery.Write(Path.Combine(output, "fusion.json"), JsonSerializer.SerializeToUtf8Bytes(
                            new { result.FittingViews, fusion.Report }, new JsonSerializerOptions { WriteIndented = true,
                                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
                        var missing = string.Join(", ", depth.Report.MissingAreaSquareMetres.OrderByDescending(x => x.Value)
                            .Select(x => $"{x.Key} ({x.Value:F1} m²)"));
                        return ((string?)path, $"\nFusion multivue · {fusion.Report.ObservedTriangles:N0} triangles UV observés, "
                            + $"{fusion.Report.DepthTriangles:N0} triangles par profondeur, {fusion.Report.ReconstructedTriangles:N0} triangles de raccord "
                            + $"et {fusion.Report.ApproximationTriangles:N0} triangles d’enveloppe."
                            + (missing.Length == 0 ? "" : "\nZones à documenter par vues supplémentaires · " + missing)
                            + depthMessage);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or RasterImportException)
                    {
                        return (null, "\nFusion indisponible · " + ex.GetBaseException().Message);
                    }
                }, token);
                if (fusedPath != null) version = hybridMode ? 8 : adaptive ? 7 : 5;
                else if (adaptive) version = 7;
            }
            else if (mode == AutoMeshSurfaceMode.Panels009 || hybridPanels)
            {
                var traced = wire!;
                status.Text = "Déformation des panneaux UV et contrôle des surfaces mesurées";
                var fittedPanels = await Task.Run(() =>
                {
                    using var visibility = AutoMeshMeasuredVisibility.Raster(fit,complete,cameras,token);
                    return AutoMeshWirePanels.Fit(traced,fit,token,alignSeams:true,refinePanels:true,visibility:visibility);
                },token);
                fusedPath = Path.Combine(output,"panneaux-009.glb");
                LiveryDelivery.Write(fusedPath,AutoMeshWirePanels.Assemble(fit,fittedPanels));
                LiveryDelivery.Write(Path.Combine(output,"panneaux-a-plat.glb"),StudioModel.WriteAutoMesh([fittedPanels.Flat],compact:true));
                LiveryDelivery.Write(Path.Combine(output,"filaire-vectorise.svg"),Encoding.UTF8.GetBytes(traced.Svg()));
                WriteDenseReport(Path.Combine(output,"panneaux-009.json"),new { Sha256 = wireIdentity,fittedPanels.Report });
                var panelReport = fittedPanels.Report;
                fusionMessage = $"{panelReport.AcceptedWholeFaces:N0} régions entières · {panelReport.PartialFaces:N0} régions partielles · "
                    + $"{panelReport.AnchoredSeamVertices:N0} sommets de couture ancrés · {panelReport.OccludingTriangles:N0} triangles occultants écartés.";
                version = 9;
                if (hybridPanels)
                {
                    status.Text = "Reconstruction des pièces non peintes et contrôle des occultations";
                    try
                    {
                        var (combined, fused) = await Task.Run(() =>
                        {
                            var envelope = AutoMeshPerspectiveHull.Reconstruct(fit, complete, cameras, voxel / 1000, token);
                            var depth = AutoMeshDepthFusion.Fuse(stereoFolder, fit, envelope, complete, cameras, token);
                            var surface = AutoMeshFusion.Fuse(fit, envelope, complete, cameras, token, depth);
                            return (AutoMeshPanelsAndSurfaces.Combine(fit, fittedPanels, surface, complete, cameras, token), surface);
                        }, token);
                        var combinedPath = Path.Combine(output, "vehicule-hybride-010.glb");
                        LiveryDelivery.Write(combinedPath,
                            StudioModel.WriteAutoMesh(combined.Parts, provenance: combined.Evidence, compact: true));
                        WriteDenseReport(Path.Combine(output, "hybride-010.json"), combined.Report);
                        fusedPath = combinedPath;
                        version = 10;
                        fusionMessage += $"\n010 · {combined.Report.AcceptedComplements:N0} triangles non peints retenus, "
                            + $"{combined.Report.RejectedOcclusion:N0} écartés pour occultation.";
                        if (vehicleForm)
                        {
                            var form = state.Form ?? AutoMeshFormProfile.Default(fit.Report.Target, vehicle, knownVehicle);
                            var refined = await Task.Run(() => AutoMeshForm.Refine(fit, combined.Parts, combined.Evidence, form,
                                complete, cameras, voxel / 1000, token, refinePanels: mode != AutoMeshSurfaceMode.VehicleForm011), token);
                            var accepted = refined.Report.Components.Count(part => part.KeptTriangles > 0);
                            var curved = refined.Report.Components.Sum(part => part.Curves?.MovedVertices ?? 0);
                            var formVersion = mode != AutoMeshSurfaceMode.VehicleForm011
                                && (curved > 0 || refined.Report.PreservedApproximateTriangles > 0) ? 12 : 11;
                            WriteDenseReport(Path.Combine(output, $"forme-{formVersion:000}.json"), refined.Report);
                            if (accepted > 0)
                            {
                                var formPath = Path.Combine(output, $"vehicule-forme-{formVersion:000}.glb");
                                LiveryDelivery.Write(formPath, StudioModel.WriteAutoMesh(refined.Parts, provenance: refined.Evidence, compact: true));
                                fusedPath = formPath;
                                version = formVersion;
                            }
                            fusionMessage += accepted > 0
                                ? $"\n{formVersion:000} · {accepted:N0} surfaces de pièces guidées par les cotes ou les contours calibrés."
                                : "\n010 conservé. Ajoutez des cotes ou des contours complémentaires pour le mode 011.";
                            if (mode is AutoMeshSurfaceMode.Cleanup015 or AutoMeshSurfaceMode.Windscreen016 or AutoMeshSurfaceMode.Glazing017)
                            {
                                status.Text = "Nettoyage des compléments et contrôle des surfaces peintes";
                                var sourceParts = accepted > 0 ? refined.Parts : combined.Parts;
                                var sourceEvidence = accepted > 0 ? refined.Evidence : combined.Evidence;
                                var cleanup = await Task.Run(() =>
                                {
                                    using var visibility = AutoMeshMeasuredVisibility.Raster(fit, complete, cameras, token,
                                        protectFullPaint: true, additionalPaint: sourceParts.Where(part => part.Uvs != null && part != fit.Surface));
                                    return AutoMeshCleanup.Repair(sourceParts, sourceEvidence, voxel / 1000, token, visibility);
                                }, token);
                                var removed = cleanup.Changes.Values.Sum(count => count.Input - count.Output);
                                var normals = cleanup.Changes.Values.Sum(count => count.NormalCorrections);
                                WriteDenseReport(Path.Combine(output, "maillage-015.json"), new { VersionAvant = version, cleanup.Changes });
                                if (removed > 0 || normals > 0)
                                {
                                    var path = Path.Combine(output, "vehicule-maillage-015.glb");
                                    LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(cleanup.Parts, provenance: cleanup.Evidence, compact: true));
                                    fusedPath = path;
                                    version = 15;
                                    fusionMessage += $"\n015 · {removed:N0} faces parasites retirées, {normals:N0} normales corrigées.";
                                }
                                if (mode is AutoMeshSurfaceMode.Windscreen016 or AutoMeshSurfaceMode.Glazing017)
                                {
                                    status.Text = "Construction et contrôle indépendant du pare-brise";
                                    var glass = await Task.Run(() => AutoMeshWindscreen.Build(fit, complete, cameras,
                                        cleanup.Parts.Where(part => part.Uvs != null || cleanup.Evidence[part.Name].VerifiedUv).ToArray(),
                                        cleanup.Parts.FirstOrDefault(part => cleanup.Evidence[part.Name].Part == AutoMeshVehiclePart.Windscreen
                                            && cleanup.Evidence[part.Name].Evidence == AutoMeshEvidence.SegmentedComponent),
                                        voxel / 1000, token), token);
                                    WriteDenseReport(Path.Combine(output, "pare-brise-016.json"), glass.Report);
                                    var glassParts = cleanup.Parts;
                                    var glassEvidence = cleanup.Evidence;
                                    if (glass.Accepted && glass.Candidate is { } pane)
                                    {
                                        var assembled = await Task.Run(() => AutoMeshWindscreen.Assemble(cleanup.Parts,
                                            cleanup.Evidence, pane, voxel / 1000, token), token);
                                        var path = Path.Combine(output, "vehicule-pare-brise-016.glb");
                                        LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(assembled.Parts,
                                            provenance: assembled.Evidence, compact: true));
                                        fusedPath = path;
                                        version = 16;
                                        glassParts = assembled.Parts;
                                        glassEvidence = assembled.Evidence;
                                        fusionMessage += $"\n016 · Pare-brise remplacé. {assembled.Removed:N0} anciennes faces retirées.";
                                    }
                                    else fusionMessage += $"\n{version:000} conservé · {glass.Report.Reason}";
                                    if (mode == AutoMeshSurfaceMode.Glazing017)
                                    {
                                        status.Text = "Construction des vitrages et contrôle sur les vues réservées";
                                        var glazing = await Task.Run(() => AutoMeshWindscreen.BuildGlazing(fit, complete, cameras,
                                            glassParts, glassEvidence, glass.Accepted, voxel / 1000, token), token);
                                        WriteDenseReport(Path.Combine(output, "vitrages-017.json"), glazing.Attempts.Select(attempt =>
                                            new { attempt.Component.Name, attempt.Result.Accepted, attempt.Result.Report, attempt.Removed }));
                                        var count = glazing.Attempts.Count(attempt => attempt.Result.Accepted);
                                        if (count > 0)
                                        {
                                            var path = Path.Combine(output, "vehicule-vitrages-017.glb");
                                            LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(glazing.Parts,
                                                provenance: glazing.Evidence, compact: true));
                                            fusedPath = path;
                                            version = 17;
                                            fusionMessage += $"\n017 · {count} vitrage(s) remplacé(s) après contrôle indépendant.";
                                        }
                                        else fusionMessage += $"\n{version:000} conservé · Aucun vitrage 017 validé.";
                                    }
                                }
                            }
                            if (mode == AutoMeshSurfaceMode.Parametric014)
                            {
                                try
                                {
                                    status.Text = "Construction des panneaux Bézier et contrôle des UV mesurés";
                                    var construction = state.Construction;
                                    var native = await Task.Run(() =>
                                    {
                                        construction?.Validate(fit.Report.Target, ParametricWireHash(traced), traced);
                                        using var visibility = AutoMeshMeasuredVisibility.Raster(fit, complete, cameras, token);
                                        return AutoMeshWirePanels.Fit(traced, fit, token, alignSeams: true, refinePanels: true,
                                            visibility: visibility, parametric: true, construction: construction);
                                    }, token);
                                    var nativeCount = native.Native?.Count ?? 0;
                                    var built = nativeCount == 0 ? null : await Task.Run(() =>
                                    {
                                        var candidate = AutoMeshPanelsAndSurfaces.Combine(fit, native, fused, complete, cameras, token);
                                        return AutoMeshForm.Refine(fit, candidate.Parts, candidate.Evidence, form, complete,
                                            cameras, voxel / 1000, token, protectAllPaint: true);
                                    }, token);
                                    var fallbackContinuity = version >= 11 ? refined.Report.Continuity : combined.Report.CombinedContinuity;
                                    var selected = built != null && AcceptParametricContinuity(fallbackContinuity, built.Report.Continuity);
                                    WriteDenseReport(Path.Combine(output, "forme-014.json"), new
                                    {
                                        Panels = native.ConstructionReport, Selected = selected,
                                        RetainedVersion = selected ? 14 : version, Continuity = built?.Report.Continuity
                                    });
                                    if (selected)
                                    {
                                        var path = Path.Combine(output, "vehicule-forme-014.glb");
                                        LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(built!.Parts, provenance: built.Evidence, compact: true));
                                        fusedPath = path;
                                        version = 14;
                                        fusionMessage += $"\n014 · {nativeCount:N0} panneaux paramétriques assemblés.";
                                    }
                                    else fusionMessage += $"\n{version:000} conservé · Aucun assemblage 014 admissible. Voir forme-014.json.";
                                }
                                catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or RasterImportException)
                                {
                                    fusionMessage += $"\n{version:000} conservé · {ex.GetBaseException().Message}";
                                }
                            }
                        }
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or RasterImportException)
                    {
                        fusionMessage += "\nPanneaux 009 conservés. Compléments 010 indisponibles · " + ex.GetBaseException().Message;
                    }
                }
            }
            else if (mode == AutoMeshSurfaceMode.Raster007)
            {
                var traced = wire!;
                var fittedPanels = await Task.Run(() => AutoMeshWirePanels.Fit(traced, fit, token), token);
                var observed = fit.Surface;
                var provenance = new Dictionary<string, AutoMeshSurfaceInfo>
                {
                    [observed.Name] = new(AutoMeshEvidence.ObservedUv, AutoMeshVehiclePart.Unknown,
                        AutoMeshMaterialFamily.BodyPaint, 1, "UV et points triangulés", true, false)
                };
                var parts = new List<AutoMeshPart> { observed };
                if (fittedPanels.Estimated is { } estimate)
                {
                    parts.Add(estimate);
                    provenance.Add(estimate.Name, AutoMeshWirePanels.EstimateEvidence("Topologie du filaire et profondeur interpolée sous contraintes"));
                }
                fusedPath = Path.Combine(output, "panneaux-raster-3d.glb");
                LiveryDelivery.Write(fusedPath, StudioModel.WriteAutoMesh(parts, provenance: provenance, compact: true));
                LiveryDelivery.Write(Path.Combine(output, "filaire-vectorise.svg"), Encoding.UTF8.GetBytes(traced.Svg()));
                WriteDenseReport(Path.Combine(output, "panneaux-raster.json"), new { Sha256 = wireIdentity, fittedPanels.Report });
                fusionMessage = $"{fittedPanels.Report.AcceptedWholeFaces:N0} faces entières issues du filaire placées · {fittedPanels.Report.UnsupportedFaces:N0} sans contraintes suffisantes.";
                version = 7;
            }
            else
            {
                var computeDepth = computeStereo.IsChecked == true;
                (fusedPath, fusionMessage) = await Task.Run(() => AutoMeshSurfaceDelivery.Build(mode, output,
                    colmap, stereoExecutable, computeDepth, stereoFolder, fit, complete, cameras, progress, token), token);
                version = 6;
            }
            if (fusedPath != null) glb = await File.ReadAllBytesAsync(fusedPath, token);
            status.Text = "Comparaison des projections avec les mêmes caméras";
            await Task.Run(() =>
            {
                var benchmarks = new List<DenseBenchmark>();
                var candidates = new Dictionary<string, DenseTriangle[]>();
                foreach (var (name, candidate) in baselines)
                {
                    var offset = name is "AutoMesh-001" or "AutoMesh-002" ? AutoMesh.Porsche.TireRadius : 0;
                    var sourceModel = StudioModel.Read(candidate);
                    var paint = offset == 0 ? sourceModel.QualificationPaintMaterial(0) : 0;
                    var comparison = sourceModel.GeometryForQualification(0, paint, offset).ToArray();
                    benchmarks.AddRange(AutoMeshDenseQualification.Compare(name, comparison, fit, complete, cameras, token));
                    candidates.Add(name, comparison);
                }
                var denseGeometry = StudioModel.Read(Path.Combine(output, "carrosserie-observee.glb")).GeometryForQualification(0, 0, 0).ToArray();
                benchmarks.AddRange(AutoMeshDenseQualification.Compare("AutoMesh-003", denseGeometry, fit, complete, cameras, token));
                if (fusedPath != null)
                {
                    var label = $"AutoMesh-{version:000} (session)";
                    var geometry = StudioModel.Read(fusedPath).GeometryForQualification(0, 0, 0).ToArray();
                    benchmarks.AddRange(AutoMeshDenseQualification.Compare(label, geometry, fit, complete, cameras, token));
                    candidates.Add(label, geometry);
                }
                LiveryDelivery.Write(Path.Combine(output, "comparaison-modeles.json"),
                    JsonSerializer.SerializeToUtf8Bytes(benchmarks, new JsonSerializerOptions { WriteIndented = true }));
                if (candidates.Remove("Référence UV", out var reference))
                    WriteDenseReport(Path.Combine(output, "raccords-decorations.json"),
                        AutoMeshDecorationSeams.Compare(fit.Report.Target, reference, candidates, token));
            }, token);
            var report = fit.Report;
            var controls = report.Views.Count(v => v.Holdout && v.RmsPixels.HasValue);
            var unregistered = report.Views.Where(v => !v.AzimuthDegrees.HasValue).Select(v => v.View).ToArray();
            log.Text = $"{report.AcceptedPoints:N0} points triangulés · {report.Triangles:N0} triangles · {report.UnresolvedAmbiguousCells:N0} cellules ambiguës écartées."
                + $"\n{controls} vues de contrôle mesurées."
                + (unregistered.Length == 0 ? "" : $"\nPoses sans caméra cohérente · {string.Join(", ", unregistered)}")
                + (string.IsNullOrEmpty(fusionMessage) ? "" : "\n" + fusionMessage.TrimStart())
                + $"\n{output}";
            if (document.Livery != project || !ReferenceEquals(_viewModel?.Document, document)) return;
            standalone = await Task.Run<(LiveryModel Binding, LiveryObjMesh Mesh, OdlAttachment Package)?>(() =>
            {
                var path = VehicleUvAdaptation.StoreGlb(glb);
                var model = StudioModel.Read(path);
                var mesh = model.Mesh(0, 0);
                if (!mesh.HasActiveUvs) throw new InvalidDataException("La reconstruction ne contient pas de surface UV peignable.");
                var binding = new LiveryModel(Path.GetFileName(path), mesh.Sha256, true, 0, 0, DenseReconstruction: true,
                    FusedReconstruction: fusedPath != null, ReconstructionVersion: version);
                var asset = WorkshopAsset.Read(path, $"AutoMesh-{version:000} · {mode}");
                var package = model.Package();
                if (project.Game == "studio3d")
                {
                    _workshopCatalog.SaveModel(project with { Model = binding }, asset);
                    return (binding, mesh, package);
                }
                _workshopCatalog.SavePreparedModel(project with { Model = binding }, package, asset);
                return null;
            }, token);
            completedReport = log.Text;
            completedCoverage = Path.Combine(output, "carte-acquisition.glb");
            closeAfterRestore = true;
            dialog.Close();
        }
    }

    private static void WriteDenseReport<T>(string path, T value) => LiveryDelivery.Write(path, JsonSerializer.SerializeToUtf8Bytes(value,
        new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));

    internal static bool AcceptParametricContinuity(AutoMeshContinuity baseline, AutoMeshContinuity candidate) =>
        candidate.NonManifoldEdges <= baseline.NonManifoldEdges && candidate.BoundaryMetres <= baseline.BoundaryMetres + .002;

    private static string ParametricWireHash(AutoMeshRasterWire wire) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(wire.Svg())));

    private static bool IsRedundant(DenseCapture a, DenseCapture b)
    {
        var common = 0;
        var near = 0;
        foreach (var (id, sample) in a.Samples)
        {
            if (sample.Confidence <= 0 || !b.Samples.TryGetValue(id, out var other) || other.Confidence <= 0) continue;
            common++;
            if (System.Numerics.Vector2.DistanceSquared(sample.Pixel, other.Pixel) <= 4) near++;
        }
        return common >= 12 && common > .6 * Math.Min(a.Samples.Count, b.Samples.Count) && near > common * .85;
    }

    private static byte[] SaveDenseOutputs(string output, DenseFit fit, CancellationToken token)
    {
        var glb = StudioModel.WriteAutoMesh([fit.Surface]);
        LiveryDelivery.Write(Path.Combine(output, "carrosserie-observee.glb"), glb);
        using (var ply = new BinaryWriter(File.Create(Path.Combine(output, "observations-uv.ply"))))
        {
            ply.Write(Encoding.ASCII.GetBytes("ply\nformat binary_little_endian 1.0\n" +
                $"element vertex {fit.Report.AcceptedPoints}\nproperty float x\nproperty float y\nproperty float z\n" +
                "property float u\nproperty float v\nproperty float reprojection_error_px\nend_header\n"));
            for (var i = 0; i < fit.Points.Length; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                if (fit.Points[i] is not { } point) continue;
                var uv = fit.Report.Target.Uv(i);
                ply.Write(point.Position.X); ply.Write(point.Position.Y); ply.Write(point.Position.Z);
                ply.Write(uv.X); ply.Write(uv.Y); ply.Write(point.Error);
            }
        }
        LiveryDelivery.Write(Path.Combine(output, "qualification.json"),
            JsonSerializer.SerializeToUtf8Bytes(fit.Report, new JsonSerializerOptions { WriteIndented = true }));
        return glb;
    }
}
