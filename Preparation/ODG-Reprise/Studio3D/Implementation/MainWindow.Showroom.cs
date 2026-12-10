// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Window? _studioGraphicsWindow;

    private void OnGraphicsInformationClick(object? sender, RoutedEventArgs args)
    {
        if (!Studio3dEnabled) return;
        if (_studioGraphicsWindow is { } existing) { existing.Activate(); return; }
        var information = new TextBox
        {
            Text = _activeWorkshop3d?.GraphicsDescription ?? "Ouvrez un modèle dans le showroom pour relever les capacités du moteur 3D.",
            IsReadOnly = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(18)
        };
        var details = new Window
        {
            Title = "Informations graphiques 3D", Width = 620, MinWidth = 350,
            SizeToContent = SizeToContent.Height, Content = information, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        _studioGraphicsWindow = details;
        details.Closed += (_, _) => _studioGraphicsWindow = null;
        details.Show(this);
    }

    private static Button ShowroomMenu(string title, Control content) => new()
    {
        Content = title,
        Flyout = new Flyout
        {
            Content = new ScrollViewer
            {
                Content = content, MaxHeight = 430, MaxWidth = 540,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            }
        }
    };

    private Action CreateShowroomControls(LiveryPreviewControl preview, Grid frame, Panel actions, TextBlock message,
        Func<int, int, bool, bool, Task<byte[]>> capture)
    {
        var scene = new ShowroomScene(Exposure: .3f, Fill: 1.24f, Floor: true);
        var projection = Choice("Perspective", "Orthographique");
        projection.SelectionChanged += (_, _) => preview.SetProjection(projection.SelectedIndex == 1);
        var speed = Number(1, 180, 24, 1);
        var rotate = new CheckBox { Content = "Rotation automatique" };
        void Rotate() => preview.SetRotation(rotate.IsChecked == true ? (float)(speed.Value ?? 24) : 0);
        rotate.IsCheckedChanged += (_, _) => Rotate();
        speed.ValueChanged += (_, _) => Rotate();

        var isolated = false;
        var fullscreen = false;
        var beforeFullscreen = WindowState.Normal;
        var isolate = new Button { Content = "Masquer les panneaux" };
        var full = new Button { Content = "Plein écran" };
        var host = _workshopPreviewHost!;
        void Present()
        {
            if (Content is not Grid root) return;
            if ((isolated || fullscreen) && frame.Parent != root)
            {
                host.Content = null;
                frame[!Panel.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PanelBackground");
                Grid.SetRowSpan(frame, root.RowDefinitions.Count);
                frame.ZIndex = 100;
                root.Children.Add(frame);
            }
            else if (!isolated && !fullscreen && frame.Parent == root)
            {
                root.Children.Remove(frame);
                Grid.SetRowSpan(frame, 1);
                frame.ZIndex = 0;
                frame.ClearValue(Avalonia.Controls.Panel.BackgroundProperty);
                host.Content = frame;
            }
            isolate.Content = isolated ? "Afficher les panneaux" : "Masquer les panneaux";
            full.Content = fullscreen ? "Quitter le plein écran" : "Plein écran";
        }
        void ToggleFullscreen()
        {
            fullscreen = !fullscreen;
            if (fullscreen) { beforeFullscreen = WindowState; WindowState = WindowState.FullScreen; }
            else WindowState = beforeFullscreen;
            Present();
        }
        isolate.Click += (_, _) => { isolated = !isolated; Present(); };
        full.Click += (_, _) => ToggleFullscreen();
        void LeaveOnEscape(object? sender, KeyEventArgs args)
        {
            if (args.Key != Key.Escape || !isolated && !fullscreen) return;
            if (fullscreen) ToggleFullscreen();
            else { isolated = false; Present(); }
            args.Handled = true;
        }
        AddHandler(KeyDownEvent, LeaveOnEscape, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var preferences = DockShell.Layout;
        preview.SetNavigation(preferences.Navigation3d);
        var quality = Choice("Qualité automatique", "Qualité manuelle");
        quality.SelectedIndex = preferences.ShowroomQualityAutomatic ? 0 : 1;
        var percent = Number(1, decimal.MaxValue, (decimal)Math.Min((double)long.MaxValue, preferences.ShowroomRenderPercent), 5);
        var native = new CheckBox { Content = "Textures à leur résolution native", IsChecked = preferences.ShowroomNativeTextures };
        void ApplyQuality(bool save = true)
        {
            var automatic = quality.SelectedIndex != 1;
            percent.IsEnabled = !automatic;
            var scale = (double)(percent.Value ?? 100);
            preview.SetQuality(new(automatic, scale, native.IsChecked == true));
            if (!save) return;
            foreach (var layout in new[] { DockShell.Layout, _freeWorkshopLayout })
            {
                if (layout == null) continue;
                layout.ShowroomQualityAutomatic = automatic;
                layout.ShowroomRenderPercent = scale;
                layout.ShowroomNativeTextures = native.IsChecked == true;
            }
            _layoutSaveTimer.Stop();
            _layoutSaveTimer.Start();
        }
        ApplyQuality(save: false);
        quality.SelectionChanged += (_, _) => ApplyQuality();
        percent.ValueChanged += (_, _) => ApplyQuality();
        native.IsCheckedChanged += (_, _) => ApplyQuality();
        var backend = LiveryLabel("3D logicielle (CPU) · vérification du contexte OpenGL");
        backend.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        preview.GraphicsChanged += text => backend.Text = text;
        var engine = Choice("Moteur 3D automatique", "Moteur 3D logiciel (CPU)");
        engine.SelectedIndex = preferences.ShowroomForceSoftware ? 1 : 0;
        preview.SetForceSoftware(preferences.ShowroomForceSoftware);
        engine.SelectionChanged += (_, _) =>
        {
            var software = engine.SelectedIndex == 1;
            foreach (var layout in new[] { DockShell.Layout, _freeWorkshopLayout })
                if (layout != null) layout.ShowroomForceSoftware = software;
            preview.SetForceSoftware(software);
            _layoutSaveTimer.Stop();
            _layoutSaveTimer.Start();
        };
        Button? cameraMenu = null;
        var navigation = LiveryButton("Navigation 3D…", () =>
        {
            cameraMenu?.Flyout?.Hide();
            ShowNavigation3d();
        });
        cameraMenu = ShowroomMenu("Caméra", new StackPanel
        {
            Spacing = 6, Children = { projection, LiveryRow(rotate, LiveryLabel("Vitesse °/s"), speed),
                LiveryRow(quality, LiveryLabel("Résolution écran (%)"), percent), native, engine, navigation, backend }
        });
        actions.Children.Add(cameraMenu);

        var environment = Choice("Studio sombre", "Studio clair", "Extérieur neutre", "Transparent", "Image personnalisée");
        var finish = Choice("Matériaux d’origine", "Mate", "Satinée", "Brillante", "Métallique", "Carbone", "Transparente");
        var exposure = Number(-4, 4, .3m, .1m);
        var key = Number(0, 3, 1, .1m);
        var fill = Number(0, 3, 1.24m, .1m);
        var angle = Number(-180, 180, 0, 5);
        var floor = new CheckBox { Content = "Sol", IsChecked = true };
        var shadow = new CheckBox { Content = "Ombre de contact", IsChecked = true };
        var reflections = new CheckBox { Content = "Reflets", IsChecked = true };
        void Lighting()
        {
            scene = scene with
            {
                Environment = (ShowroomEnvironment)Math.Max(0, environment.SelectedIndex),
                Finish = (ShowroomFinish)Math.Max(0, finish.SelectedIndex), Exposure = (float)(exposure.Value ?? 0),
                Key = (float)(key.Value ?? 1), Fill = (float)(fill.Value ?? 1),
                LightAngle = (float)(angle.Value ?? 0) * MathF.PI / 180,
                Floor = floor.IsChecked == true, Shadow = shadow.IsChecked == true, Reflections = reflections.IsChecked == true
            };
            preview.SetScene(scene);
        }
        environment.SelectionChanged += (_, _) => Lighting();
        finish.SelectionChanged += (_, _) => Lighting();
        foreach (var number in new[] { exposure, key, fill, angle }) number.ValueChanged += (_, _) => Lighting();
        foreach (var check in new[] { floor, shadow, reflections }) check.IsCheckedChanged += (_, _) => Lighting();
        var lighting = new StackPanel { Spacing = 4, Children =
        {
            LiveryRow(environment, finish, LiveryButton("Image de fond…", async () =>
            {
                try
                {
                    if (await PickWorkshopFile("Image de fond", new FilePickerFileType("PNG ou JPEG") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }) is not { } path) return;
                    var image = await Task.Run(() =>
                    {
                        var bytes = new FileInfo(path).Length;
                        if (bytes > Array.MaxLength) throw new InvalidDataException("Le fichier dépasse la capacité du tampon contigu.");
                        using var memory = Core.RasterMemoryBudget.Reserve(bytes * 2);
                        return Core.Persistence.OdlArchive.DecodeImage(File.ReadAllBytes(path));
                    });
                    scene = scene with { Background = image };
                    environment.SelectedIndex = (int)ShowroomEnvironment.Image;
                    Lighting();
                }
                catch (Exception ex) { message.Text = ex.Message; }
            })),
            LiveryRow(LiveryLabel("Exposition"), exposure, LiveryLabel("Lumière principale"), key,
                LiveryLabel("Lumière secondaire"), fill, LiveryLabel("Orientation °"), angle),
            LiveryRow(floor, shadow, reflections, LiveryButton("Importer HDRI…", async () =>
            {
                try
                {
                    if (await PickWorkshopFile("HDRI Radiance", new FilePickerFileType("Radiance RGBE") { Patterns = ["*.hdr"] }) is not { } path) return;
                    scene = scene with { Hdri = await Task.Run(() => ShowroomHdri.Read(path)) };
                    Lighting();
                    message.Text = "HDRI chargée · " + Path.GetFileName(path);
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }), LiveryButton("Retirer la HDRI", () => { scene = scene with { Hdri = null }; Lighting(); }))
        } };
        actions.Children.Add(ShowroomMenu("Éclairage et finitions", lighting));
        ToolTip.SetTip(finish, "Finition de présentation appliquée à l’atlas actif. Les exports utilisent les matériaux du modèle.");
        Lighting();

        var format = Choice("PNG", "JPEG");
        var resolution = Choice("HD · 1920 × 1080", "4K · 3840 × 2160", "Personnalisée");
        var width = Number(1, int.MaxValue, 1920, 1);
        var height = Number(1, int.MaxValue, 1080, 1);
        var dimensions = LiveryRow(LiveryLabel("Largeur px"), width, LiveryLabel("Hauteur px"), height);
        dimensions.IsVisible = false;
        resolution.SelectionChanged += (_, _) => dimensions.IsVisible = resolution.SelectedIndex == 2;
        var transparent = new CheckBox { Content = "Fond transparent" };
        format.SelectionChanged += (_, _) => transparent.IsEnabled = format.SelectedIndex == 0;
        var photo = new Button { Content = "Enregistrer la capture…" };
        photo.Click += async (_, _) =>
        {
            photo.IsEnabled = false;
            try
            {
                var (w, h) = resolution.SelectedIndex switch
                {
                    1 => (3840, 2160), 2 => ((int)(width.Value ?? 1920), (int)(height.Value ?? 1080)), _ => (1920, 1080)
                };
                var jpeg = format.SelectedIndex == 1;
                var ext = jpeg ? "jpg" : "png";
                var file = await StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Enregistrer la capture du showroom", SuggestedFileName = "showroom." + ext,
                    DefaultExtension = ext, ShowOverwritePrompt = true,
                    FileTypeChoices = [new FilePickerFileType(jpeg ? "Image JPEG" : "Image PNG") { Patterns = ["*." + ext] }]
                });
                if (file == null) return;
                message.Text = $"Rendu en cours · {w} × {h}";
                var bytes = await capture(w, h, jpeg, transparent.IsChecked == true);
                await using var target = await file.OpenWriteAsync();
                if (target.CanSeek) target.SetLength(0);
                await target.WriteAsync(bytes);
                message.Text = $"Capture enregistrée · {w} × {h}";
            }
            catch (Exception ex) { message.Text = ex.Message; }
            finally { photo.IsEnabled = true; }
        };
        actions.Children.Add(ShowroomMenu("Photo", new StackPanel { Spacing = 4, Children =
            { LiveryRow(format, resolution, transparent, photo), dimensions } }));
        actions.Children.Add(isolate);
        actions.Children.Add(full);

        return () =>
        {
            RemoveHandler(KeyDownEvent, LeaveOnEscape);
            if (fullscreen) WindowState = beforeFullscreen;
            if (Content is Grid root) root.Children.Remove(frame);
        };

        static ComboBox Choice(params string[] labels) => new() { ItemsSource = labels, SelectedIndex = 0 };
        static NumericUpDown Number(decimal min, decimal max, decimal value, decimal step) => new()
        {
            Minimum = min, Maximum = max, Value = value, Increment = step, Width = 104, ShowButtonSpinner = true
        };
    }

    private async Task<byte[]> CaptureWorkshopPhoto(Document document, LiveryObjMesh mesh, LiveryPreviewControl preview,
        LiveryVariant? variant, int width, int height, bool jpeg, bool transparent)
    {
        using var memory = RasterMemoryBudget.Reserve(ShowroomQuality.PhotoCost(width, height, jpeg), width, height);
        var (active, others) = PrepareStudioTextures(document, mesh, variant);
        return await preview.CaptureShowroom(width, height, jpeg, transparent, active, others);
    }

    private (StudioAtlasTexture? Active, StudioAtlasTexture[] Others) PrepareStudioTextures(Document document, LiveryObjMesh mesh,
        LiveryVariant? variant)
    {
        if (document.Livery is not { Model: { } model } project || model.Sha256 != mesh.Sha256)
            throw new InvalidOperationException("Le modèle ou l’atlas actif a changé avant la capture.");
        StudioAtlasTexture? active = null;
        if (mesh.HasActiveUvs)
        {
            var pixels = CaptureLiveryPaint(document, project, LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash),
                project.Width, project.Height, variant, preserveAlpha: StudioModelPreservesAlpha(mesh, project),
                applyUvPadding: false, previewArea: new Avalonia.PixelRect(0, 0, project.Width, project.Height));
            active = new(model.Material ?? -1, model.UvSet ?? 0, project.Width, project.Height, pixels);
        }
        var other = mesh.Source == null ? [] : CaptureOtherStudioAtlases(document, mesh.Source);
        return (active, other);
    }

    private StudioPresentationWindow? _presentationWindow;

    private StudioPresentationWindow OpenStudioPresentation(Document document, LiveryObjMesh mesh,
        LiveryPreviewControl showroom, LiveryVariant? variant)
    {
        if (_presentationWindow is { } existing) { existing.Activate(); return existing; }
        var project = document.Livery ?? throw new InvalidOperationException("Ouvrez une livrée avec un modèle 3D.");
        var (active, other) = PrepareStudioTextures(document, mesh, variant);
        var id = document.OdlId;
        var studio = new StudioPresentationWindow(mesh, project, active, other, showroom.Camera, document.Presentation,
            DockShell.Layout.Navigation3d, DockShell.Layout.ShowroomForceSoftware, next =>
            {
                if (document.OdlId != id || document.Livery?.Model == null) return false;
                var previous = document.Presentation;
                if (previous == next) return true;
                document.History.Push(new LiveryEdit("Réglages du studio photo", () => Apply(next), () => Apply(previous)));
                return true;
                void Apply(StudioPresentation? state) { document.Presentation = state; document.NotifyModified(); }
            });
        _presentationWindow = studio;
        studio.Closed += (_, _) => _presentationWindow = null;
        studio.Show(this);
        return studio;
    }
}
