// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Action? _refreshWorkshopUvSelection;
    private Action<WorkshopSurfaceHit, KeyModifiers>? _selectWorkshopSurface;

    private Action ConnectWorkshopSelection(Document document, LiveryProject project, LiveryObjMesh mesh,
        LiveryPreviewControl preview, Panel actions, TextBlock message)
    {
        var picking = new CheckBox { Content = "Sélection 3D", IsChecked = true };
        var center = new CheckBox { Content = "Centrer dans les UV" };
        var otherAtlas = new Button { IsVisible = false };
        var pickingOptions = new StackPanel { Spacing = 6, Children = { picking, center } };
        var panelList = mesh.Faces.Where(face => face.ActiveUv && face.Panel != null).Select(face => face.Panel!)
            .DistinctBy(panel => panel.Id).OrderBy(panel => panel.Name).ThenBy(panel => panel.Id).ToArray();
        var choices = new ComboBox { ItemsSource = panelList.Select(panel => $"{panel.Id + 1} · {panel.Label}").ToArray(), SelectedIndex = 0 };
        if (project.Game == "studio3d" && panelList.Length != 0)
        {
            pickingOptions.Children.Add(LiveryLabel("Panneaux de carrosserie"));
            pickingOptions.Children.Add(choices);
            pickingOptions.Children.Add(LiveryRow(LiveryButton("Sélectionner le panneau", () =>
            {
                if (document.Livery != project || choices.SelectedIndex < 0) return;
                var panel = panelList[choices.SelectedIndex];
                var resource = GetUvCoverage(document, project, RasterSize(project));
                if (resource?.Resolve($"panel:{panel.Id}") is { } candidate)
                {
                    ApplyUvIsland(document, candidate, KeyModifiers.None);
                    message.Text = panel.Label;
                }
            }), LiveryButton("Nommer le panneau…", async () =>
            {
                if (document.Livery == project && choices.SelectedIndex >= 0)
                    await RenameVehicleAtlasPanel(document, project, mesh, panelList[choices.SelectedIndex]);
            })));
        }
        actions.Children.Add(ShowroomMenu("Sélection 3D", pickingOptions));
        actions.Children.Add(otherAtlas);
        preview.SetWorkshopPicking(true);
        picking.IsCheckedChanged += (_, _) => preview.SetWorkshopPicking(picking.IsChecked == true);
        WorkshopSurfaceHit? pending = null;
        var help = "Cliquer pour sélectionner · Maj ajoute · Alt retire · Glisser pour tourner";

        void Refresh()
        {
            if (document.Livery is not { } current || current.Model != project.Model) return;
            var ids = _chosenUvIslands.Where(candidate => candidate.Id.StartsWith("mesh:", StringComparison.Ordinal))
                .Select(candidate => int.TryParse(candidate.Id.AsSpan(5), out var island) ? island : -1).ToArray();
            preview.SetUvSelection(_pixelSelection,
                ids.Length > 0 && ids.Length == _chosenUvIslands.Length && ActiveUvIslandsMatch(document, current) ? ids : null);
        }

        string Label(WorkshopSurfaceHit hit)
        {
            if (mesh.Faces[hit.Face].Panel is { } panel) return panel.Label;
            var name = string.IsNullOrWhiteSpace(hit.Object) ? hit.Surface : hit.Object;
            if (!string.IsNullOrWhiteSpace(hit.Surface) && name != hit.Surface) name += " / " + hit.Surface;
            var material = mesh.Source?.Material(hit.Material).Name;
            return string.Join(" · ", new[] { name, material }.Where(text => !string.IsNullOrWhiteSpace(text)));
        }

        void Apply(WorkshopSurfaceHit hit, KeyModifiers modifiers)
        {
            var current = document.Livery;
            if (current?.Model != project.Model || hit.Uv is not { } uv || hit.Island < 0) return;
            var size = RasterSize(current!);
            var coverage = GetUvCoverage(document, current!, size);
            var candidate = current!.Game == "studio3d" ? coverage?.PanelAtFace(hit.Face) : null;
            candidate ??= coverage?.Resolve($"mesh:{hit.Island}");
            if (candidate == null)
            {
                message.Text = Label(hit) + " · Association UV non vérifiée.";
                return;
            }
            ApplyUvIsland(document, candidate, modifiers);
            var x = Math.Clamp((int)(uv.X * size.Width), 0, size.Width - 1);
            var y = Math.Clamp((int)(uv.Y * size.Height), 0, size.Height - 1);
            var shared = coverage!.SurfaceNamesAt(x, y);
            var (candidates, overlaps) = coverage.CandidatesAt(x, y, current!);
            var map = mesh.LibreCorsaFaces != null ? "Projection LibreCorsa" : $"TEXCOORD_{current!.Model?.UvSet ?? 0}";
            var detail = mesh.Faces[hit.Face].Panel is { } panel ? $"Panneau {panel.Id + 1}" : $"Îlot {hit.Island + 1}";
            if (mesh.Faces[hit.Face].Panel is { } selectedPanel)
                choices.SelectedIndex = Array.FindIndex(panelList, item => item.Id == selectedPanel.Id);
            message.Text = $"{Label(hit)} · {map} · {detail} · UV {uv.X:0.000}, {uv.Y:0.000}";
            if (candidates.Length > 1 || overlaps || shared.Length > 1)
            {
                var names = string.Join(" / ", shared.Take(5));
                message.Text += $" · Pixels partagés{(names.Length > 0 ? " par " + names : "")}";
                if (shared.Length > 5) message.Text += $" (+{shared.Length - 5})";
            }
            if (center.IsChecked == true && _pixelSelection is { IsEmpty: false } selection)
            {
                var bounds = UvProfileMask.From(selection);
                var page = document.PageBounds;
                CanvasViewport.FitWorldBounds(new(page.MinX + bounds.X * page.Width / size.Width,
                    page.MinY + bounds.Y * page.Height / size.Height, page.MinX + (bounds.X + bounds.Width) * page.Width / size.Width,
                    page.MinY + (bounds.Y + bounds.Height) * page.Height / size.Height));
            }
        }

        void Select(WorkshopSurfaceHit? value, KeyModifiers modifiers)
        {
            if (document.Livery?.Model != project.Model) return;
            otherAtlas.IsVisible = false;
            pending = null;
            if (value is not { } hit)
            {
                RecordUvSelection(document, null, [], UvEntryOrigin.UserSelection);
                message.Text = help;
            }
            else if (hit.Uv != null) Apply(hit, modifiers);
            else if (mesh.Source is { } source && document.StudioAtlases?.Others
                .FirstOrDefault(atlas => atlas.Model.Material == hit.Material) is { } atlas
                && atlas.Model.UvSet is { } map && mesh.Faces[hit.Face].SourceTriangle is >= 0 and var triangle
                && source.PaintTriangleUvs(triangle, map) is { } uvs)
            {
                var uv = WorkshopSurfacePicking.Blend(uvs.A, uvs.B, uvs.C, hit.Barycentric);
                pending = hit;
                otherAtlas.Content = "Ouvrir l’atlas · " + source.AtlasMaterialLabel(hit.Material);
                otherAtlas.IsVisible = true;
                message.Text = $"{Label(hit)} · TEXCOORD_{map} · UV {uv.X:0.000}, {uv.Y:0.000} · Autre atlas";
            }
            else message.Text = Label(hit) + " · Aucune carte UV de travail exploitable pour cette face.";
        }

        otherAtlas.Click += async (_, _) =>
        {
            if (pending is not { } hit || document.Livery is not { } current || mesh.Source is not { } source
                || document.StudioAtlases?.Others.FirstOrDefault(atlas => atlas.Model.Material == hit.Material) is not { } atlas) return;
            var triangle = mesh.Faces[hit.Face].SourceTriangle;
            await ChangeStudioAtlas(document, current, source, atlas);
            if (document.Livery?.Model?.Sha256 != atlas.Model.Sha256 || _liveryMesh is not { } target
                || atlas.Model.UvSet is not { } map || source.PaintTriangleUvs(triangle, map) is not { } uvs) return;
            var face = Array.FindIndex(target.Faces, item => item.SourceTriangle == triangle);
            if (face < 0) return;
            _selectWorkshopSurface?.Invoke(hit with
            {
                Face = face, Island = target.Islands[face],
                Uv = WorkshopSurfacePicking.Blend(uvs.A, uvs.B, uvs.C, hit.Barycentric)
            }, KeyModifiers.None);
        };
        preview.SurfacePicked += Select;
        preview.SurfaceHovered += hit =>
        {
            if (hit is { } hovered && pending == null) message.Text = Label(hovered);
        };
        _refreshWorkshopUvSelection = Refresh;
        _selectWorkshopSurface = Apply;
        Refresh();
        return () =>
        {
            preview.SurfacePicked -= Select;
            if (_refreshWorkshopUvSelection == Refresh) _refreshWorkshopUvSelection = null;
            if (_selectWorkshopSurface == Apply) _selectWorkshopSurface = null;
        };
    }
}
