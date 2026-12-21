// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private StudioChannelPaint? CaptureStudioChannels(Document document, LiveryProject project, int width, int height)
    {
        var profiles = (project.LayerSettings ?? []).Where(layer => layer.StudioChannel.HasValue && layer.Export != false)
            .GroupBy(layer => layer.StudioChannel!.Value).ToArray();
        var nodes = (project.StudioMaterialNodes ?? []).ToDictionary(node => node.Output);
        if (profiles.Length == 0 && nodes.Count == 0 && project.StudioGraph is not { Outputs.Length: > 0 }) return null;
        var layers = profiles.ToDictionary(group => group.Key, group =>
        {
            var ids = group.Select(settings => settings.Layer).ToHashSet();
            var scene = RasterExportScene.Capture(document, RasterExportScope.Document, [], null, shape => CreateShapeControl(shape),
                includeLayer: layer => ids.Contains(layer.Id), respectLayerVisibility: false);
            return scene.ReadTexturePixels(width, height, new PixelRect(0, 0, width, height));
        });
        return new(width, height, layers, nodes, project.StudioGraph);
    }

    private async Task ShowStudioMaterialChannels(Document document, LiveryObjMesh mesh)
    {
        if (mesh.Source is not { } source || document.Livery?.Model is not { Material: >= 0 } binding) return;
        var dialog = LiveryDialog("Matériau par canaux PBR", out var body);
        var channels = Enum.GetValues<StudioPaintChannel>();
        var output = new ComboBox { ItemsSource = channels.Select(StudioMaterialBaking.Name).ToArray(), SelectedIndex = 0 };
        var input = new ComboBox { ItemsSource = new[] { "Matériau d’origine", "Valeur constante", "Damier", "Tissage carbone" }, SelectedIndex = 0 };
        var low = Value(0);
        var high = Value(1);
        var repeat = new NumericUpDown { Minimum = .01m, Maximum = decimal.MaxValue, Value = 16, Width = 104 };
        var status = LiveryLabel("");
        var busy = false;
        body.Children.Add(LiveryLabel("Couleur de base · calques de décoration actuels"));
        body.Children.Add(LiveryButton("Éditeur de nœuds…", async () =>
        {
            if (!busy) await ShowStudioMaterialGraph(document, dialog);
        }));
        body.Children.Add(LiveryRow(LiveryLabel("Nœud source"), input, LiveryLabel("→ Canal de sortie"), output));
        body.Children.Add(LiveryRow(LiveryLabel("Valeur basse"), low, LiveryLabel("Valeur haute"), high, LiveryLabel("Répétitions UV"), repeat));
        body.Children.Add(LiveryLabel("Les calques de peinture du canal se composent sur la source. Les cartes sont prévues pour le rendu et l’export glTF."));
        body.Children.Add(LiveryRow(LiveryButton("Enregistrer le nœud", SaveNode),
            LiveryButton("Ajouter un calque de peinture au canal", () =>
            {
                if (busy) return;
                var channel = Current();
                dialog.Close();
                if (ReferenceEquals(_viewModel?.Document, document)) AddRasterLayer(channel);
            })));
        body.Children.Add(LiveryRow(LiveryButton("Aperçu PBR des canaux…", async () =>
        {
            if (busy || document.Livery is not { } current || current.Model != binding) return;
            busy = true;
            try
            {
                status.Text = "Composition des cartes…";
                var paint = CaptureLiveryPaint(document, current,
                    LiveryTextures.TechnicalImage(document, current.ProtectedLayer, current.ProtectedHash), current.Width, current.Height,
                    preserveAlpha: StudioModelPreservesAlpha(mesh, current));
                var layers = CaptureStudioChannels(document, current, current.Width, current.Height);
                var showroom = await Task.Run(() =>
                {
                    var baked = StudioMaterialBaking.Bake(paint, current.Width, current.Height, binding.UvSet ?? 0, binding.Material, source, layers);
                    return StudioModel.ReadAdaptation(source.Export("apercu.glb", [baked])["apercu.glb"]);
                });
                var preview = new LiveryPreviewControl(showroom.Mesh(binding.UvSet ?? 0, showroom.Materials.Count - 1), current.Zones, showroom: true)
                    { Height = 560 };
                preview.SetScene(new ShowroomScene(Exposure: .25f, Floor: true));
                var rendered = preview.AttachGpu();
                var view = LiveryDialog("Aperçu du matériau PBR", out var content);
                view.Width = 1000;
                view.Height = 730;
                view.Closed += (_, _) => preview.Dispose();
                content.Children.Add(new Grid { Height = 560, Children = { rendered, preview } });
                content.Children.Add(LiveryButton("Fermer", () => view.Close()));
                status.Text = "";
                await view.ShowDialog(dialog);
            }
            catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
            finally { busy = false; }
        }), LiveryButton("Fermer", () => { if (!busy) dialog.Close(); })));
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        body.Children.Add(status);
        output.SelectionChanged += (_, _) => ShowNode();
        ShowNode();
        await dialog.ShowDialog(this);

        StudioPaintChannel Current() => channels[Math.Max(0, output.SelectedIndex)];
        static NumericUpDown Value(decimal number) => new() { Minimum = 0, Maximum = 1, Increment = .05m, Value = number, Width = 95 };

        void ShowNode()
        {
            var node = document.Livery?.StudioMaterialNodes?.FirstOrDefault(n => n.Output == Current());
            input.SelectedIndex = (int)(node?.Source ?? StudioProceduralSource.None);
            low.Value = (decimal)(node?.Low ?? 0);
            high.Value = (decimal)(node?.High ?? 1);
            repeat.Value = (decimal)(node?.Scale ?? 16);
            var count = document.Livery?.LayerSettings?.Count(layer => layer.StudioChannel == Current()) ?? 0;
            status.Text = $"{count} calque(s) pour ce canal.";
        }

        void SaveNode()
        {
            if (busy || document.Livery is not { } project || project.Model != binding) return;
            var channel = Current();
            var nodes = (project.StudioMaterialNodes ?? []).Where(node => node.Output != channel).ToList();
            if (input.SelectedIndex > 0) nodes.Add(new(channel, (StudioProceduralSource)input.SelectedIndex,
                (double)(low.Value ?? 0), (double)(high.Value ?? 1), (double)(repeat.Value ?? 16)));
            UpdateLiveryMetadata(document, project with { StudioMaterialNodes = nodes.Count > 0 ? nodes.ToArray() : null }, "Modifier le nœud de matériau");
            status.Text = "Nœud enregistré dans le projet.";
        }
    }
}
