// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record UvAdaptationChoice(int Index, string Surface, int Faces, Vector2[] Vertices)
    {
        public override string ToString() => $"Îlot {Index + 1} · {Surface} · {Faces} triangles";
    }

    private async Task AdaptVehicleModel(Document document, LiveryProject project, StudioModel model, int uv, int material,
        WorkshopAsset origin, VehicleUvPlan? proposed = null)
    {
        if (LiveryTextures.ArtworkGuide(document, project) is not { } guide) return;
        if (!model.IsGltf)
        {
            model = await Task.Run(() => StudioModel.ReadAdaptation(model.Export("modele-adapte.glb", [])["modele-adapte.glb"]));
        }
        var source = model;
        var mesh = await Task.Run(() => source.Mesh(uv, material));
        if (document.Livery != project) return;
        if (!mesh.HasActiveUvs) throw new InvalidDataException("Le matériau choisi doit comporter des îlots UV exploitables.");
        var atlas = UvProfileKey.For(project, (project.Width, project.Height));
        var choices = mesh.Faces.Select((face, index) => (face, island: mesh.Islands[index]))
            .Where(item => item.island >= 0).GroupBy(item => item.island).OrderByDescending(group => group.Count())
            .Select(group => new UvAdaptationChoice(group.Key, group.First().face.Surface, group.Count(),
                group.SelectMany(item => new[] { mesh.Uvs[item.face.A.Uv], mesh.Uvs[item.face.B.Uv], mesh.Uvs[item.face.C.Uv] })
                    .Distinct().ToArray())).ToArray();
        using var left = new VehicleUvGuideControl { Width = 440, Height = 365 };
        using var right = new VehicleUvGuideControl { Width = 440, Height = 365 };
        var (w, h) = PreviewSize(guide.Width, guide.Height);
        var official = LiveryTextures.Reduce(guide, w, h);
        right.Present(ImageFor(official), []);
        var dialog = LiveryDialog("Adapter les UV au gabarit du véhicule", out var body);
        dialog.Width = 1050;
        dialog.Height = 970;
        var island = new ComboBox { ItemsSource = choices, SelectedIndex = 0, MinWidth = 340 };
        var snap = new CheckBox { Content = "Accrocher aux sommets source", IsChecked = true };
        var reviewed = new CheckBox { Content = "J’ai contrôlé la géométrie, l’orientation et les raccords sur la carrosserie",
            IsEnabled = false };
        var shared = new CheckBox { Content = "Le gabarit identifie ces surfaces comme partageant les UV", IsVisible = false };
        var points = LiveryLabel("");
        var status = LiveryLabel("");
        var projection = new Border { IsVisible = false };
        var state = new Dictionary<int, List<VehicleUvLandmark>>();
        VehicleUvPoint? pending = null;
        VehicleUvResult? computed = null;
        VehicleUvPlan? comparedPlan = null;
        var complete = false;
        var hasOverlap = false;
        var busy = false;
        var closed = false;
        dialog.Closed += (_, _) => closed = true;
        var install = new Button { Content = "Enregistrer dans la bibliothèque et ouvrir en 3D", IsEnabled = false };
        var editor = new StackPanel { Spacing = 8 };
        body.Children.Add(LiveryLabel("Placez trois paires de points sur des détails correspondants. Ajoutez un quatrième repère indépendant pour mesurer l’écart. Molette pour zoomer, clic droit pour déplacer."));
        body.Children.Add(editor);
        editor.Children.Add(LiveryRow(island, snap, LiveryButton("Cadrer les atlas", () => { left.Frame(); right.Frame(); })));
        editor.Children.Add(LiveryRow(
            new StackPanel { Children = { LiveryLabel("Îlot du modèle"), left } },
            new StackPanel { Children = { LiveryLabel("Gabarit officiel · lecture seule"), right } }));
        editor.Children.Add(points);
        editor.Children.Add(LiveryRow(
            LiveryButton("Annuler le dernier repère", () =>
            {
                if (pending != null) pending = null;
                else if (Marks() is { Count: > 0 } marks) marks.RemoveAt(marks.Count - 1);
                Edited();
            }),
            LiveryButton("Réinitialiser cet îlot", () => { Marks().Clear(); pending = null; Edited(); }),
            LiveryButton("Projeter la grille de contrôle", async () => await Run(async () => await PreviewAsync(Plan()))),
            LiveryButton("Importer une recette…", async () => await Run(async () =>
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
                    { Title = "Recette d’adaptation UV", FileTypeFilter = [new("Recette UV ODL") { Patterns = ["*.odluvmatch"] }] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                var plan = await Task.Run(() => VehicleUvPlan.Read(path));
                await LoadPlan(plan);
            })),
            LiveryButton("Exporter la recette…", async () => await Run(async () =>
            {
                if (!complete) throw new InvalidOperationException("Complétez la projection de tous les îlots avant de partager la recette.");
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Exporter la recette UV", SuggestedFileName = "Carrosserie.odluvmatch", DefaultExtension = "odluvmatch",
                    FileTypeChoices = [new("Recette UV ODL") { Patterns = ["*.odluvmatch"] }]
                });
                if (file?.TryGetLocalPath() is { } path) await File.WriteAllBytesAsync(path, Plan().Encode());
            }))));
        editor.Children.Add(status);
        editor.Children.Add(projection);
        editor.Children.Add(shared);
        editor.Children.Add(reviewed);
        editor.Children.Add(install);
        reviewed.IsCheckedChanged += (_, _) => install.IsEnabled = reviewed.IsEnabled && reviewed.IsChecked == true;
        shared.IsCheckedChanged += (_, _) =>
        {
            reviewed.IsChecked = false;
            reviewed.IsEnabled = complete && (!hasOverlap || shared.IsChecked == true);
        };
        install.Click += (_, _) => { if (!busy && complete && reviewed.IsChecked == true) dialog.Close(computed); };
        island.SelectionChanged += (_, _) => { pending = null; ShowIsland(); };
        left.Picked += (point, radius) =>
        {
            if (snap.IsChecked == true)
            {
                var nearest = Selected().Vertices.MinBy(vertex => Vector2.DistanceSquared(point.Vector, vertex));
                if (Vector2.DistanceSquared(point.Vector, nearest) <= radius * radius) point = VehicleUvPoint.From(nearest);
            }
            pending = point;
            Mark();
        };
        right.Picked += (point, _) =>
        {
            if (pending is not { } originPoint) return;
            Marks().Add(new(originPoint, point));
            pending = null;
            Edited();
        };
        ShowIsland();
        var modal = dialog.ShowDialog<VehicleUvResult?>(this);
        if (proposed != null) await Run(() => LoadPlan(proposed));
        var result = await modal;
        if (result == null || document.Livery != project) return;
        var qualification = comparedPlan is { } approved && result.ControlledIslands == result.TotalIslands
            ? new VehicleUvQualification(approved,result.ControlledIslands,result.TotalIslands,result.Reflections,
                result.MaxDistortion,result.MaxCheckError,result.Seams,result.MaxSeamGap,shared.IsChecked == true) : null;
        await Task.Run(() =>
        {
            var path = VehicleUvAdaptation.StoreGlb(result.Glb);
            var fitted = StudioModel.Read(path);
            var package = fitted.Package();
            var fittedMesh = fitted.Mesh(result.UvSet, material);
            var report = project.Model?.AutoMeshComparison;
            if (report != null)
                report = report with { Views = report.Views.Select(view => view with
                    { Features = view.Features.Where(feature => feature.Unit != "UV").ToArray() }).ToArray() };
            var binding = new LiveryModel(Path.GetFileName(path), fittedMesh.Sha256, true, result.UvSet, material,
                AutoMesh: project.Model?.AutoMesh, AutoMeshComparison: report,
                DenseReconstruction: project.Model?.DenseReconstruction == true,
                FusedReconstruction: project.Model?.FusedReconstruction == true,
                ReconstructionVersion: project.Model?.ReconstructionVersion ?? 0);
            if (!fittedMesh.HasActiveUvs) throw new InvalidDataException("Le GLB adapté ne contient aucun triangle peignable.");
            _workshopCatalog.SavePreparedModel(project with { Model = binding }, package, origin, qualification);
        });
        if (document.Livery != project) return;
        ResumeWorkshopEditor();
        await TryUsePreparedVehicleModel(document, project, openMixed: true, replaceExisting: true);

        UvAdaptationChoice Selected() => (UvAdaptationChoice)island.SelectedItem!;
        List<VehicleUvLandmark> Marks()
        {
            if (!state.TryGetValue(Selected().Index, out var marks)) state.Add(Selected().Index, marks = []);
            return marks;
        }
        VehicleUvPlan Plan() => new(1, atlas, source.Sha256, uv, material,
            state.Where(item => item.Value.Count != 0).OrderBy(item => item.Key)
                .Select(item => new VehicleUvIsland(item.Key, item.Value.ToArray())).ToArray());
        void ShowIsland()
        {
            left.Present(ImageFor(StudioModelAtlas.Guide(mesh, w, h, Selected().Index)), []);
            Mark();
        }
        void Mark()
        {
            var marks = Marks();
            left.Mark(pending == null ? marks.Select(item => item.Source).ToArray() : [.. marks.Select(item => item.Source), pending]);
            right.Mark(marks.Select(item => item.Target).ToArray());
            points.Text = $"{marks.Count} paire(s) sur cet îlot · {state.Count(pair => pair.Value.Count >= 3)} / {choices.Length} îlots renseignés."
                + (pending == null ? " Cliquez sur un repère de l’îlot source." : " Cliquez sur le même détail dans le gabarit officiel.");
        }
        void Edited()
        {
            computed = null;
            comparedPlan = null;
            complete = false;
            reviewed.IsChecked = false;
            reviewed.IsEnabled = false;
            shared.IsChecked = false;
            shared.IsVisible = false;
            projection.Child = null;
            projection.IsVisible = false;
            right.Present(ImageFor(official), []);
            status.Text = "";
            Mark();
        }
        async Task LoadPlan(VehicleUvPlan plan)
        {
            await PreviewAsync(plan);
            if (closed) return;
            state = plan.Islands.ToDictionary(item => item.Island, item => item.Landmarks.ToList());
            pending = null;
            Mark();
        }
        async Task PreviewAsync(VehicleUvPlan plan)
        {
            var (candidate, remapped, coverage, texture) = await Task.Run(() =>
            {
                var candidate = VehicleUvAdaptation.Apply(source, mesh, atlas, plan);
                var remapped = StudioModel.ReadAdaptation(candidate.Glb).Mesh(candidate.UvSet, material);
                var coverage = StudioModelAtlas.Analyze(remapped);
                return (candidate, remapped, coverage, GridControl(official, StudioModelAtlas.Guide(remapped, w, h)));
            });
            if (closed) return;
            computed = candidate;
            comparedPlan = plan;
            complete = candidate.MappedIslands == candidate.TotalIslands && candidate.MissingMaterialFaces == 0;
            if (proposed != null) complete &= candidate.ControlledIslands == candidate.TotalIslands;
            hasOverlap = coverage.Overlapping == true;
            shared.IsChecked = false;
            shared.IsVisible = hasOverlap;
            reviewed.IsChecked = false;
            reviewed.IsEnabled = complete && !hasOverlap;
            right.Present(ImageFor(texture), []);
            Mark();
            var preview = new LiveryPreviewControl(remapped, [], showroom: true) { Height = 325 };
            var gpu = preview.AttachGpu();
            preview.SetTexture(texture.CopyRgba(), w, h);
            preview.SetMode(LiveryPreviewMode.Paint);
            projection.Child = new Grid { Height = 325, Children = { gpu, preview } };
            projection.IsVisible = true;
            status.Text = $"Contrôle · {candidate.MappedIslands}/{candidate.TotalIslands} îlots · {candidate.Reflections} inversions "
                + $"· distorsion maximale ×{candidate.MaxDistortion:F2} · {candidate.Seams} coutures avec écart "
                + $"(max. {candidate.MaxSeamGap:F1} px) · {candidate.MissingMaterialFaces} triangles sans UV exploitable."
                + $"\nRepères indépendants sur {candidate.ControlledIslands}/{candidate.TotalIslands} îlots."
                + (candidate.MaxCheckError is { } error ? $" Écart maximal {error:F1} px." : "")
                + (hasOverlap ? $" Chevauchement : {coverage.FirstOverlap}. Vérifiez s’il est prévu par le gabarit."
                    : coverage.Overlapping == null ? " Vérification des chevauchements incomplète. Contrôlez les contours." : "");
        }
        async Task Run(Func<Task> action)
        {
            editor.IsEnabled = false;
            busy = true;
            try { await action(); }
            catch (Exception error) { status.Text = error.GetBaseException().Message; }
            finally { busy = false; editor.IsEnabled = true; }
        }
    }

    private static (int Width, int Height) PreviewSize(int width, int height)
    {
        var scale = Math.Min(1, 960d / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    private static ImagePixels GridControl(ImagePixels guide, ImagePixels contour)
    {
        var pixels = guide.CopyRgba();
        var stroke = contour.Rgba;
        for (var y = 0; y < guide.Height; y++)
        for (var x = 0; x < guide.Width; x++)
        {
            var u = x * 12d / guide.Width;
            var v = y * 12d / guide.Height;
            var column = (int)u;
            var row = (int)v;
            var du = u-column;
            var dv = v-row;
            var i = (y * guide.Width + x) * 4;
            var grid = du < .035 || dv < .035;
            var finder = du is >= .10 and < .17 && dv is >= .10 and < .48
                || dv is >= .10 and < .17 && du is >= .10 and < .39;
            var code = du is >= .24 and < .80 && dv is >= .24 and < .44;
            var bit = (int)((du-.24)/.14);
            var lit = code && (((dv < .34 ? column : row) >> bit) & 1) != 0;
            var shade = (column + row) % 2 == 0 ? 172 : 104;
            var mirrorTint = x * 2 < guide.Width ? 32 : 0;
            var outline = stroke[i + 3];
            for (var c = 0; c < 3; c++)
            {
                var background = grid ? 236 : c == 0 ? shade + mirrorTint : c == 2 ? shade + 32 - mirrorTint : shade;
                background = (pixels[i + c] * pixels[i + 3] + background * (255 - pixels[i + 3])) / 255;
                if (finder || code) background = (background + 3 * (lit ? 248 : 17))/4;
                var accent = c == 0 ? 255 : c == 1 ? 206 : 55;
                pixels[i + c] = (byte)((accent * outline + background * (255 - outline)) / 255);
            }
            pixels[i + 3] = 255;
        }
        return ImagePixels.FromRgba(guide.Width, guide.Height, pixels);
    }
}
