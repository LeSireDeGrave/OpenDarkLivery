// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<VehiclePanelEdit[]?> EditVehicleAtlasPanels(Window owner, StudioModel source,
        IReadOnlySet<int> materials, IReadOnlyList<VehiclePanelEdit> previous)
    {
        var dialog = LiveryDialog("Corriger les panneaux et coutures", out var body);
        dialog.Width = 1050;
        dialog.Height = 800;
        var (input, mesh) = await Task.Run(() =>
        {
            var model = source.VehicleAtlasInput();
            return (model, model.Mesh(0, null, enablePainting: false));
        });
        var view = new LiveryPreviewControl(mesh, [], showroom: true) { MinHeight = 425 };
        view.SetWorkshopPicking(true);
        var scene = new Grid { Children = { view.AttachGpu(), view } };
        body.Children.Add(scene);
        dialog.Closed += (_, _) => view.Dispose();
        view.WarmSurfacePicking();
        var location = LiveryLabel("Cliquez sur une surface à corriger.");
        var status = LiveryLabel("");
        var name = new TextBox { PlaceholderText = "Nom du panneau sélectionné", MaxLength = 70, MinWidth = 250 };
        var axis = new ComboBox
        {
            ItemsSource = new[] { "Nom uniquement", "Couture au plan X", "Couture au plan Y", "Couture au plan Z" },
            SelectedIndex = 0
        };
        body.Children.Add(location);
        body.Children.Add(LiveryLabel("Une couture divise le panneau au niveau du point cliqué, selon l’axe choisi. Le dépliage suit les arêtes de son maillage."));
        body.Children.Add(LiveryRow(name, axis));
        var edited = previous.ToList();
        WorkshopSurfaceHit? selection = null;
        var add = LiveryButton("Ajouter la correction", () =>
        {
            if (selection is not { } found) return;
            Vector3? direction = axis.SelectedIndex switch
            {
                1 => Vector3.UnitX, 2 => Vector3.UnitY, 3 => Vector3.UnitZ, _ => null
            };
            var rename = name.Text?.Trim();
            if (string.IsNullOrEmpty(rename) && direction == null) return;
            var modelSpace = mesh.ModelSpace;
            var point = found.Position * modelSpace.W + new Vector3(modelSpace.X, modelSpace.Y, modelSpace.Z);
            edited.Add(new(mesh.Faces[found.Face].SourceTriangle, rename, direction, point));
            Update();
        });
        add.IsEnabled = false;
        view.SurfacePicked += (hit, _) =>
        {
            selection = hit is { } sample && materials.Contains(sample.Material) ? sample : null;
            add.IsEnabled = selection.HasValue;
            location.Text = selection is { } hitOnPanel ? $"{hitOnPanel.Surface} · {input.Material(hitOnPanel.Material).Name}"
                : "Choisissez une surface parmi les matériaux sélectionnés pour le dépliage.";
        };
        body.Children.Add(status);
        body.Children.Add(LiveryRow(add, LiveryButton("Retirer la dernière correction", () =>
        {
            if (edited.Count == 0) return;
            edited.RemoveAt(edited.Count - 1);
            Update();
        }), LiveryButton("Appliquer au dépliage", () => dialog.Close(edited.ToArray())),
            LiveryButton("Annuler", () => dialog.Close())));
        Update();
        return await dialog.ShowDialog<VehiclePanelEdit[]?>(owner);

        void Update() => status.Text = $"{edited.Count} correction(s) · {edited.Count(item => item.CutAxis != null)} couture(s)";
    }

    private async Task RenameVehicleAtlasPanel(Document document, LiveryProject project, LiveryObjMesh mesh, VehicleAtlasPanel panel)
    {
        if (project.Game != "studio3d" || project.Model?.UvSet is not { } set || mesh.Source is not { } source) return;
        var dialog = LiveryDialog("Nommer le panneau de carrosserie", out var body);
        var name = new TextBox { Text = panel.Name, MaxLength = 90 };
        body.Children.Add(name);
        body.Children.Add(LiveryRow(LiveryButton("Confirmer", () => dialog.Close(name.Text?.Trim())),
            LiveryButton("Annuler", () => dialog.Close())));
        if (await dialog.ShowDialog<string?>(this) is not { Length: > 0 } label || document.Livery != project) return;
        try
        {
            var data = await Task.Run(() =>
            {
                var path = VehicleUvAdaptation.StoreGlb(source.ReviseVehiclePanelName(set, panel.Id, label));
                var reviewed = StudioModel.Read(path);
                return (Path: path, Mesh: reviewed.Mesh(set, project.Model.Material), Package: reviewed.Package());
            });
            if (document.Livery != project) return;
            var updated = project with
            {
                Model = project.Model with { Path = Path.GetFileName(data.Path), Sha256 = data.Mesh.Sha256 },
                Continuities = project.Continuities?.Select(route => route.MeshHash == mesh.Sha256
                    ? route with { MeshHash = data.Mesh.Sha256 } : route).ToArray()
            };
            _workshopCatalog.SaveModel(updated, WorkshopAsset.Read(data.Path, "Panneau confirmé dans OpenDarkLivery"));
            UpdateLiveryBinding(document, updated, "Nommer le panneau de carrosserie", data.Package, null, keepUvProfile: true);
            _liveryMesh = data.Mesh;
            _liveryMeshDocument = document.OdlId;
            OpenWorkshopPreview(document, updated, data.Mesh, _workshopLayout);
        }
        catch (Exception error) { await OdlMessage("Panneau de carrosserie", error.GetBaseException().Message); }
    }
}
