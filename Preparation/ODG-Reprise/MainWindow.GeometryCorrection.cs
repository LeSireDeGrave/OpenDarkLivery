// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task CorrectAutoMeshGeometry(Document document, LiveryProject project, LiveryObjMesh mesh)
    {
        if (mesh.Source is not { } source || project.Model is not { FusedReconstruction: true } binding) return;
        var dialog = LiveryDialog("Corriger la géométrie AutoMesh", out var body);
        dialog.Width = 1080;
        dialog.Height = 830;
        var preview = new LiveryPreviewControl(mesh, project.Zones) { MinHeight = 460 };
        preview.SetWorkshopPicking(true);
        preview.SetScene(new ShowroomScene(Exposure: .35f));
        body.Children.Add(preview);
        body.Children.Add(LiveryLabel("Cliquez sur une pièce pour sélectionner le sommet le plus proche. Un rayon nul déplace ce seul sommet."));
        var selectedLabel = LiveryLabel("Sélectionnez une pièce.");
        var report = LiveryLabel("");
        var x = new TextBox { Text = "0", Width = 90, PlaceholderText = "X latéral" };
        var y = new TextBox { Text = "0", Width = 90, PlaceholderText = "Y vertical" };
        var z = new TextBox { Text = "0", Width = 90, PlaceholderText = "Z longitudinal" };
        var radius = new TextBox { Text = "40", Width = 92, PlaceholderText = "Rayon" };
        var smooth = new Slider { Minimum = 0, Maximum = 1, Width = 145, Value = 0 };
        var name = new TextBox { PlaceholderText = "Nouveau nom de la pièce", MinWidth = 255 };
        var apply = new Button { Content = "Appliquer au projet", IsEnabled = false };
        WorkshopSurfaceHit? selected = null;
        var busy = false;
        var closed = false;
        dialog.Closed += (_, _) => { preview.Dispose(); closed = true; };
        dialog.Closing += (_, e) => { if (busy) e.Cancel = true; };
        preview.SurfacePicked += (hit, _) =>
        {
            if (busy) return;
            selected = hit;
            apply.IsEnabled = hit.HasValue;
            selectedLabel.Text = hit is { } face ? face.Object + (face.Uv.HasValue ? " · géométrie UV mesurée verrouillée" : "")
                : "Sélectionnez une pièce.";
        };
        body.Children.Add(selectedLabel);
        body.Children.Add(LiveryRow(LiveryLabel("X, Y, Z et rayon en mm"), x, y, z, radius));
        body.Children.Add(LiveryRow(LiveryLabel("Lissage"), smooth, name));
        body.Children.Add(LiveryRow(apply, LiveryButton("Fermer", () => dialog.Close())));
        body.Children.Add(report);
        apply.Click += async (_, _) =>
        {
            if (selected is not { } hit || busy) return;
            busy = true;
            apply.IsEnabled = false;
            try
            {
                var input = new AutoMeshGeometryEdit(mesh.Faces[hit.Face].SourceTriangle, hit.Barycentric,
                    new Vector3(Number(x), Number(y), Number(z)) / 1000, Number(radius) / 1000, (float)smooth.Value, name.Text);
                report.Text = "Contrôle des triangles et des points UV…";
                var result = await Task.Run(() => source.CorrectAutoMesh(input));
                busy = false;
                if (!closed && document.Livery == project) dialog.Close(result);
            }
            catch (Exception ex) { report.Text = ex.GetBaseException().Message; }
            finally { busy = false; apply.IsEnabled = selected.HasValue; }
        };
        if (await dialog.ShowDialog<AutoMeshGeometryEditResult?>(this) is not { } edit || document.Livery != project) return;
        try
        {
            var result = await Task.Run(() =>
            {
                var path = VehicleUvAdaptation.StoreGlb(edit.Glb);
                var model = StudioModel.Read(path);
                var corrected = model.Mesh(binding.UvSet ?? 0, binding.Material, binding.UvConfirmed);
                var updated = project with { Model = binding with { Path = Path.GetFileName(path), Sha256 = corrected.Sha256 } };
                var asset = WorkshopAsset.Read(path, "AutoMesh · correction locale de " + edit.Part);
                var package = model.Package();
                if (project.Game == "studio3d") _workshopCatalog.SaveModel(updated, asset);
                else _workshopCatalog.SavePreparedModel(updated, package, asset);
                return (updated, corrected, package);
            });
            if (document.Livery != project) return;
            UpdateLiveryBinding(document, result.updated, "Corriger la géométrie AutoMesh", result.package, null, keepUvProfile: true);
            _liveryMesh = result.corrected;
            _liveryMeshDocument = document.OdlId;
            OpenWorkshopPreview(document, result.updated, result.corrected, 2);
        }
        catch (Exception ex) { await OdlMessage("Géométrie AutoMesh", ex.GetBaseException().Message); }

        static float Number(TextBox field)
        {
            if (float.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                || float.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
            throw new InvalidDataException("Saisissez des distances en millimètres.");
        }
    }
}
