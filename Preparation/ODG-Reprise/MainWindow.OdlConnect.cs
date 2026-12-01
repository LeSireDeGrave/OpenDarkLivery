// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Core.Persistence;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private string? _connectDirectory;
    private string? _connectBlender;
    private OdlConnect? _connectSource;
    private Guid? _connectAutoProject;

    private async void OnOdlConnect(object? sender, RoutedEventArgs e) => await ShowConnectAsync();

    internal void SetConnectStartupArguments(string[]? args)
    {
        if (args is not ["--odl-connect", _] and not ["--odl-connect-associate", _, _] and not ["--open-odl", _]) return;
        Opened += Launch;
        async void Launch(object? sender, EventArgs e)
        {
            Opened -= Launch;
            try
            {
                if (args[0] == "--open-odl")
                {
                    await OpenOdlProjectAsync(args[1]);
                    return;
                }
                _connectDirectory = Path.GetFullPath(args[1]);
                _connectSource = await Task.Run(() => OdlConnect.Open(_connectDirectory));
                if (args[0] == "--odl-connect-associate")
                {
                    await OpenOdlProjectAsync(args[2]);
                    if (OdlSession.CurrentPath == null || !OdlProjectSession.SamePath(OdlSession.CurrentPath, args[2])) return;
                    await AssociateConnectAsync((Document)_viewModel!.Document, _connectSource);
                }
                await ShowConnectAsync();
            }
            catch (Exception error) { await OdlMessage("ODL Connect", error.Message); }
        }
    }

    private async Task ShowConnectAsync()
    {
        if (_viewModel?.Document is not Document document) return;
        var dialog = LiveryDialog("ODL Connect · Blender", out var body);
        var status = LiveryLabel("");
        var selected = new StackPanel { Spacing = 6 };
        var controls = new StackPanel { Spacing = 10 };
        var import = new Button { Content = "Importer depuis Blender · nouveau projet" };
        var associate = new Button { Content = "Associer le projet ODL ouvert" };
        var compare = new Button { Content = "Comparer le modèle Blender avec le guide iRacing" };
        var update = new Button { Content = "Actualiser les textures Blender" };
        var export = new Button { Content = "Envoyer vers Blender · textures et GLB décoré" };
        var bindingBoxes = new List<(CheckBox Enabled, ComboBox Maps)>();
        var automatic = new CheckBox { Content = "Publier les textures à chaque enregistrement",
            IsChecked = _connectAutoProject == document.OdlId };
        body.Children.Add(LiveryLabel("Échange par dossier local. Les deux applications peuvent être utilisées séparément."));
        body.Children.Add(status);
        body.Children.Add(controls);
        controls.Children.Add(LiveryButton("Choisir le dossier d’échange…", async () =>
        {
            if (await PickLiveryDirectory("Dossier d’échange ODL Connect", _connectDirectory) is { } path)
                await Run(async () =>
                {
                    var source = await Task.Run(() => OdlConnect.Open(path));
                    _connectDirectory = path;
                    _connectSource = source;
                    Refresh();
                });
        }));
        controls.Children.Add(selected);
        import.Click += async (_, _) => await Run(async () =>
        {
            var source = RequireConnectSource();
            var bindings = bindingBoxes.Where(row => row.Enabled.IsChecked == true)
                .Select(row => (ConnectBinding)row.Maps.SelectedItem!)
                .OrderByDescending(binding => binding.Material.Index == source.DefaultBinding.Material.Index)
                .ToArray();
            if (!await ConfirmDiscardChangesAsync()) return;
            var (design, mesh) = await Task.Run(() => source.Create(bindings));
            OdlSession.Reset();
            document.AdoptOdl(design, null);
            _liveryMesh = mesh;
            _liveryMeshDocument = document.OdlId;
            document.History.InvalidateSavePoint();
            document.NotifyModified();
            RefreshOpenedDocument();
            SetWorkshopLayout(2);
            dialog.Close();
        });
        associate.Click += async (_, _) => await Run(async () =>
        {
            await AssociateConnectAsync(document, RequireConnectSource());
            Refresh();
        });
        compare.Click += async (_, _) => await Run(async () =>
        {
            var source = RequireConnectSource();
            if (document.Livery is not { Game: "iracing" } existing) return;
            dialog.Close();
            await ShowStudioModelBinding(source.ModelPath, document, existing, source);
        });
        update.Click += async (_, _) => await Run(async () =>
        {
            var count = await PublishConnectAsync(document, RequireConnectSource(), decorated: false);
            status.Text = $"{count} atlas modifié(s). Dans Blender, utilisez « Récupérer la livrée » ou la synchronisation automatique.";
        });
        export.Click += async (_, _) => await Run(async () =>
        {
            var count = await PublishConnectAsync(document, RequireConnectSource(), decorated: true);
            status.Text = $"GLB décoré disponible dans Blender. {count} atlas modifié(s).";
        });
        automatic.IsCheckedChanged += (_, _) => _connectAutoProject = automatic.IsChecked == true ? document.OdlId : null;
        controls.Children.Add(LiveryRow(import, associate));
        controls.Children.Add(compare);
        controls.Children.Add(LiveryRow(update, export));
        controls.Children.Add(automatic);
        controls.Children.Add(LiveryRow(
            LiveryButton("Choisir Blender…", async () => await Run(async () =>
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Exécutable Blender" });
                if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
                {
                    _connectBlender = path;
                    status.Text = $"Blender · {path}";
                }
            })),
            LiveryButton("Ouvrir un projet .blend avec Blender…", async () => await Run(async () =>
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Projet Blender", FileTypeFilter = [new FilePickerFileType("Projet Blender") { Patterns = ["*.blend"] }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                var executable = _connectBlender ?? Environment.GetEnvironmentVariable("ODL_BLENDER") ?? FindBlender()
                    ?? throw new InvalidOperationException("Blender est introuvable. Utilisez « Choisir Blender ».");
                var start = new ProcessStartInfo(executable) { UseShellExecute = false };
                start.ArgumentList.Add("--disable-autoexec");
                start.ArgumentList.Add(path);
                using var process = Process.Start(start);
                status.Text = "Projet ouvert dans Blender. Envoyez le modèle depuis son panneau ODL Connect.";
            }))));
        Refresh();
        await dialog.ShowDialog(this);

        void Refresh()
        {
            var source = _connectSource;
            var linked = source != null && document.BlenderLink == source.Link;
            status.Text = source == null ? "Aucune liaison ouverte. Envoyez un modèle depuis Blender, puis choisissez son dossier."
                : linked ? $"Projet associé · {_connectDirectory}"
                : $"Modèle reçu · {_connectDirectory}\nChoisissez les matériaux et cartes UV à créer.";
            associate.IsEnabled = source != null && document.Livery?.Model != null && !linked;
            compare.IsVisible = document.Livery?.Game == "iracing";
            compare.IsEnabled = source != null && !linked;
            import.IsEnabled = source != null;
            update.IsEnabled = export.IsEnabled = automatic.IsEnabled = linked;
            selected.Children.Clear();
            bindingBoxes.Clear();
            if (source == null) return;
            selected.Children.Add(LiveryLabel($"Atlas à créer · {source.Width} × {source.Height} px"));
            foreach (var group in source.Bindings.GroupBy(binding => binding.Material.Id)
                .OrderByDescending(group => group.Any(binding => binding == source.DefaultBinding)))
            {
                var maps = group.ToArray();
                var enabled = new CheckBox { Content = maps[0].Material.Name, IsChecked = maps.Contains(source.DefaultBinding) };
                var picker = new ComboBox { ItemsSource = maps, SelectedItem = maps.Contains(source.DefaultBinding)
                    ? source.DefaultBinding : maps.FirstOrDefault(binding => binding.Uv.Preferred) ?? maps[0] };
                bindingBoxes.Add((enabled, picker));
                selected.Children.Add(LiveryRow(enabled, picker));
            }
        }

        async Task Run(Func<Task> action)
        {
            controls.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { status.Text = error.Message; }
            finally { controls.IsEnabled = true; }
        }
    }

    private OdlConnect RequireConnectSource() =>
        _connectSource ?? throw new InvalidOperationException("Choisissez le dossier d’échange Blender.");

    private static async Task AssociateConnectAsync(Document document, OdlConnect source)
    {
        await Task.Run(() => source.ValidateProject(document));
        if (document.BlenderLink == source.Link) return;
        document.BlenderLink = source.Link;
        document.History.InvalidateSavePoint();
        document.NotifyModified();
    }

    internal async Task<int> PublishConnectAsync(Document document, OdlConnect source, bool decorated)
    {
        if (document.BlenderLink != source.Link)
            throw new InvalidDataException("Associez d’abord ce projet au dossier d’échange et à la référence Blender.");
        await Task.Run(() => source.ValidateProject(document));
        var atlases = new[] { document }.Concat((document.StudioAtlases?.Others ?? []).Select(atlas => atlas.Open()));
        var pixels = atlases.Select(atlas =>
        {
            var settings = atlas.Livery!;
            var binding = source.Resolve(settings.Model);
            var artwork = CaptureLiveryPaint(atlas, settings, null, settings.Width, settings.Height, preserveAlpha: true);
            if (!string.Equals(settings.BaseColor, source.SourceColor(binding), StringComparison.OrdinalIgnoreCase)
                && GetUvCoverage(atlas, settings, (settings.Width, settings.Height)) is { HasPixels: true } coverage)
            {
                var opaque = CaptureLiveryPaint(atlas, settings, null, settings.Width, settings.Height);
                for (var pixel = 0; pixel < coverage.Pixels.Length; pixel++)
                    if (coverage.Pixels[pixel] != 0) opaque.AsSpan(pixel * 4, 4).CopyTo(artwork.AsSpan(pixel * 4));
            }
            return (binding, settings.Width, settings.Height, artwork);
        }).ToArray();
        return await Task.Run(() =>
        {
            var textures = pixels.Select(t => new ConnectTexture(t.binding, t.Width, t.Height,
                LiveryTextures.EncodePng(t.Width, t.Height, t.artwork))).ToArray();
            var glb = decorated ? pixels.Select(t => source.Decorated(t.binding, t.Width, t.Height, t.artwork))
                .ToArray() : null;
            return source.Publish(document.OdlId, textures, glb);
        });
    }

    private async Task PublishConnectOnSaveAsync()
    {
        if (_viewModel?.Document is not Document document || _connectAutoProject != document.OdlId
            || _connectSource is not { } source) return;
        try { await PublishConnectAsync(document, source, decorated: false); }
        catch (Exception error) { await OdlMessage("Projet enregistré · liaison Blender", error.Message); }
    }
}
