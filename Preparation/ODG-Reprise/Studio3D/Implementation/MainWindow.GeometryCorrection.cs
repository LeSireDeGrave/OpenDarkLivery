// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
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
        body.Children.Add(LiveryLabel("Cliquez sur une pièce. Le rayon règle la propagation autour de la sélection."));
        var selectedLabel = LiveryLabel("Sélectionnez une pièce.");
        var report = LiveryLabel("");
        var x = new TextBox { Text = "0", Width = 90, PlaceholderText = "X latéral" };
        var y = new TextBox { Text = "0", Width = 90, PlaceholderText = "Y vertical" };
        var z = new TextBox { Text = "0", Width = 90, PlaceholderText = "Z longitudinal" };
        var radius = new TextBox { Text = "40", Width = 92, PlaceholderText = "Rayon" };
        var selection = new ComboBox { ItemsSource = new[] { "Sommet", "Arête", "Face", "Panneau complet" }, SelectedIndex = 0 };
        var symmetry = new CheckBox { Content = "Symétrie selon X" };
        var anchors = new List<AutoMeshGeometryAnchor>();
        Vector3[]? cageOffsets = null;
        var configured = LiveryLabel("");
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
        body.Children.Add(LiveryRow(selection, symmetry));
        body.Children.Add(LiveryRow(LiveryButton("Ancrer le sommet sélectionné", () =>
        {
            if (selected is not { } hit) return;
            var weights = hit.Barycentric;
            var corner = weights.X >= weights.Y && weights.X >= weights.Z ? Vector3.UnitX : weights.Y >= weights.Z ? Vector3.UnitY : Vector3.UnitZ;
            var anchor = new AutoMeshGeometryAnchor(mesh.Faces[hit.Face].SourceTriangle, corner);
            if (!anchors.Contains(anchor)) anchors.Add(anchor);
            DescribeConstraints();
        }), LiveryButton("Effacer les ancrages", () => { anchors.Clear(); DescribeConstraints(); }),
            LiveryButton("Déformer par cage…", ConfigureCage),
            LiveryButton("Retirer la cage", () => { cageOffsets = null; selection.IsEnabled = true; DescribeConstraints(); })));
        body.Children.Add(configured);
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
                    new Vector3(Number(x), Number(y), Number(z)) / 1000, Number(radius) / 1000, (float)smooth.Value, name.Text,
                    (AutoMeshEditSelection)selection.SelectedIndex, symmetry.IsChecked == true, cageOffsets, anchors.ToArray());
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

        void DescribeConstraints()
        {
            configured.Text = $"{anchors.Count} repères fixes" + (cageOffsets == null ? "" : " · cage à huit points active");
        }

        async void ConfigureCage()
        {
            var editor = LiveryDialog("Cage du panneau sélectionné", out var fields);
            fields.Children.Add(LiveryLabel("Indiquez les déplacements de chaque coin en millimètres. X est latéral, Y vertical et Z longitudinal."));
            var inputs = new (TextBox X, TextBox Y, TextBox Z)[8];
            var feedback = LiveryLabel("");
            for (var corner = 0; corner < inputs.Length; corner++)
            {
                var previous = cageOffsets?[corner] * 1000 ?? Vector3.Zero;
                var inputsAtCorner = (Field(previous.X), Field(previous.Y), Field(previous.Z));
                inputs[corner] = inputsAtCorner;
                var name = $"{((corner & 1) == 0 ? "X−" : "X+")}, {((corner & 2) == 0 ? "Y−" : "Y+")}, {((corner & 4) == 0 ? "Z−" : "Z+")}";
                fields.Children.Add(LiveryRow(LiveryLabel(name), inputsAtCorner.Item1, inputsAtCorner.Item2, inputsAtCorner.Item3));
            }
            fields.Children.Add(feedback);
            fields.Children.Add(LiveryRow(LiveryButton("Utiliser la cage", () =>
            {
                try { editor.Close(inputs.Select(corner => new Vector3(Number(corner.X), Number(corner.Y), Number(corner.Z)) / 1000).ToArray()); }
                catch (Exception ex) { feedback.Text = ex.GetBaseException().Message; }
            }), LiveryButton("Annuler", () => editor.Close())));
            if (await editor.ShowDialog<Vector3[]?>(dialog) is not { } result) return;
            cageOffsets = result;
            selection.SelectedIndex = (int)AutoMeshEditSelection.Panel;
            selection.IsEnabled = false;
            DescribeConstraints();

            static TextBox Field(float value) => new() { Text = value.ToString(CultureInfo.CurrentCulture), Width = 90 };
        }

        static float Number(TextBox field)
        {
            if (float.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                || float.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
            throw new InvalidDataException("Saisissez des distances en millimètres.");
        }
    }
}
