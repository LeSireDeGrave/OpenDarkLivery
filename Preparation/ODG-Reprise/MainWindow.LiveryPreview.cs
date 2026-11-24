// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async void OnLiveryPreview(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Aperçu 3D", "Ouvrez ou créez une livrée avec un template UV.");
            return;
        }
        if (_liveryPreview is { } existing)
        {
            existing.Activate();
            return;
        }
        try
        {
            if (_liveryMesh == null || _liveryMeshDocument != document.OdlId || _liveryMesh.Sha256 != project.Model?.Sha256)
            {
                if (await PickLiveryModel(document, project) is not { } imported) return;
                _liveryMesh = imported;
                _liveryMeshDocument = document.OdlId;
            }
            ShowLiveryPreview(document, document.Livery!, _liveryMesh);
        }
        catch (Exception ex) { await ShowMessage("Aperçu 3D", ex.Message); }
    }

    private async Task<LiveryObjMesh?> PickLiveryModel(Document document, LiveryProject project)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = project.Model == null ? "Choisir un OBJ triangulé autorisé de la carrosserie, avec UV"
                : "Retrouver le modèle autorisé " + project.Model.Path,
            FileTypeFilter = [new FilePickerFileType("Wavefront OBJ") { Patterns = ["*.obj"] }]
        });
        if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return null;
        if (!await ConfirmAsync("Droits du modèle", "Confirmez que vous êtes autorisé à utiliser ce modèle 3D dans ce projet.",
            "Utiliser le modèle", 240)) return null;
        var mesh = await RunLiveryIo(() => LiveryObjMesh.Read(path));
        if (document.Livery != project) return null;
        var confirmed = project.Model?.Sha256 == mesh.Sha256 && project.Model.UvConfirmed;
        if (!confirmed)
            confirmed = await ConfirmAsync("Correspondance UV", "Avez-vous vérifié que les UV de ce modèle correspondent précisément à ce template ? "
                + "Vous pouvez continuer avec un aperçu expérimental en fermant cette confirmation.",
                "Je confirme la correspondance", 290);
        UpdateLiveryMetadata(document, project with { Model = new(Path.GetFileName(path), mesh.Sha256, confirmed) }, "Modèle 3D");
        return mesh;
    }

    private void ShowLiveryPreview(Document document, LiveryProject project, LiveryObjMesh mesh)
    {
        var verified = project.Model?.UvConfirmed == true;
        var window = new Window
        {
            Title = "Aperçu 3D · " + project.Vehicle, Width = 880, Height = 660,
            MinWidth = 620, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var preview = new LiveryPreviewControl(mesh, project.Zones);
        var status = LiveryLabel(verified
            ? "Correspondance UV confirmée par l’utilisateur. Éclairage d’atelier."
            : "Aperçu expérimental · Correspondance UV à vérifier.");
        var message = LiveryLabel("");
        var mode = new ComboBox
        {
            ItemsSource = new[] { "Livrée", "Repères UV", "Zones", "Îlots UV", "Maillage" },
            SelectedIndex = 0
        };
        var variant = LiveryVariantChoice(project);
        mode.SelectionChanged += (_, _) => preview.SetMode((LiveryPreviewMode)mode.SelectedIndex);
        var actions = LiveryRow(mode, variant,
            LiveryButton("Perspective", () => preview.SetView(.65f, -.21f)),
            LiveryButton("Face", () => preview.SetView(0, 0)),
            LiveryButton("Côté", () => preview.SetView(MathF.PI / 2, 0)),
            LiveryButton("Dessus", () => preview.SetView(0, -MathF.PI / 2)),
            LiveryButton("Autre modèle…", async () =>
            {
                window.Close();
                try
                {
                    if (document.Livery is not { } current || await PickLiveryModel(document, current) is not { } next) return;
                    _liveryMesh = next;
                    _liveryMeshDocument = document.OdlId;
                    ShowLiveryPreview(document, document.Livery!, next);
                }
                catch (Exception ex) { await ShowMessage("Aperçu 3D", ex.Message); }
            }));
        var top = new StackPanel { Margin = new Thickness(14), Spacing = 4, Children =
        {
            status, actions, LiveryLabel("Glisser pour tourner · Bouton droit pour déplacer · Molette pour zoomer"), message
        } };
        var header = new Border { Child = top, Classes = { "od-structure" } };
        DockPanel.SetDock(header, Dock.Top);
        window.Content = new DockPanel { Children = { header, preview } };
        WindowUx.Prepare(window);

        var id = document.OdlId;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        void QueueUpdate(object? sender, EventArgs e)
        {
            timer.Stop();
            if (document.OdlId != id || document.Livery?.Model != project.Model
                || !ReferenceEquals(document.Livery?.Zones, project.Zones)
                || !ReferenceEquals(document.Livery?.Variants, project.Variants)) { window.Close(); return; }
            timer.Start();
        }
        void Refresh()
        {
            timer.Stop();
            try
            {
                var current = document.Livery!;
                var scale = Math.Min(1, 1024.0 / Math.Max(current.Width, current.Height));
                var w = Math.Max(1, (int)(current.Width * scale));
                var h = Math.Max(1, (int)(current.Height * scale));
                var overlay = LiveryTextures.TechnicalImage(document, current.ProtectedLayer, current.ProtectedHash);
                preview.SetTexture(CaptureLiveryPaint(document, current, overlay, w, h, SelectedLiveryVariant(project, variant)), w, h);
                message.Text = "";
            }
            catch (Exception ex)
            {
                preview.ClearTexture();
                message.Text = "Texture indisponible · " + ex.Message;
            }
        }
        timer.Tick += (_, _) => Refresh();
        variant.SelectionChanged += (_, _) => Refresh();
        document.StateChanged += QueueUpdate;
        preview.RenderError += error => message.Text = error;
        preview.Picked += (uv, surface, island) =>
        {
            var zone = LiveryPreviewRenderer.FindZone(project.Zones, uv, surface);
            message.Text = $"{(zone?.Name ?? surface)} · Îlot {island + 1} · UV {uv.X:0.000}, {uv.Y:0.000}";
            if (!verified) return;
            var page = document.PageBounds;
            var world = new Core.Point(page.MinX + uv.X * page.Width, page.MinY + uv.Y * page.Height);
            var hit = document.Layers.Reverse().Where(l => l.IsVisible && !l.IsLocked && !project.IsTechnical(l.Id))
                .SelectMany(l => l.Shapes.Reverse()).FirstOrDefault(s => s.IsVisible && !s.IsLocked && ShapeHitTester.HitTest(s, world, 0));
            _selectionService.ReplaceSelection(hit == null ? [] : [hit]);
            if (zone != null) FitLiveryZone(document, zone);
        };
        void HighlightSelection()
        {
            if (!verified) return;
            var selected = _selectionService.GetSelectedShapes().Where(s => !IsEffectivelyLocked(s)).ToArray();
            if (selected.Length == 0) { preview.SetSelection(null); return; }
            var bounds = selected.Select(s => s.GetWorldBounds()).ToArray();
            var (left, top) = project.CanvasToUv(document.PageBounds, bounds.Min(b => b.MinX), bounds.Min(b => b.MinY));
            var (right, bottom) = project.CanvasToUv(document.PageBounds, bounds.Max(b => b.MaxX), bounds.Max(b => b.MaxY));
            preview.SetSelection(new Vector4((float)left, (float)top, (float)right, (float)bottom));
        }
        void SelectionChanged(Core.Services.SelectionChangedEventArgs _) => HighlightSelection();
        _selectionService.SelectionChanged += SelectionChanged;
        window.Opened += (_, _) => { Refresh(); HighlightSelection(); };
        window.Closed += (_, _) =>
        {
            document.StateChanged -= QueueUpdate;
            _selectionService.SelectionChanged -= SelectionChanged;
            timer.Stop();
            preview.Dispose();
            if (ReferenceEquals(_liveryPreview, window)) _liveryPreview = null;
        };
        _liveryPreview = window;
        window.Show(this);
    }

    private static void UpdateLiveryMetadata(Document document, LiveryProject updated, string name)
    {
        var previous = document.Livery;
        if (previous == updated) return;
        updated.Validate();
        document.History.Push(new LiveryEdit(name, () => document.Livery = updated, () => document.Livery = previous));
    }
}
