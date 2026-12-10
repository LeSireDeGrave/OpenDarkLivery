// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Action? _cancelWorkshopOperation;

    private async void OnLiveryContinuity(object? sender, RoutedEventArgs e)
    {
        if (!Studio3dEnabled || _cancelWorkshopOperation != null) return;
        const string title = "Continuité carrosserie";
        if (_viewModel?.Document is not Document { Livery: { } project } document
            || _selectionService.GetSelectedShapes().ToArray() is not [var source]
            || document.Layers.FirstOrDefault(l => l.Shapes.Contains(source)) is not { } layer
            || layer.IsLocked || !layer.IsVisible || project.IsTechnical(layer.Id) || IsEffectivelyLocked(source))
        {
            await ShowMessage(title, "Sélectionnez une décoration éditable dans un calque de peinture.");
            return;
        }
        try
        {
            var mesh = _liveryMeshDocument == document.OdlId && _liveryMesh?.Sha256 == project.Model?.Sha256
                ? _liveryMesh : null;
            if (mesh == null)
            {
                if (await PickLiveryModel(document, project) is not { } imported) return;
                _liveryMesh = mesh = imported;
                _liveryMeshDocument = document.OdlId;
                project = document.Livery!;
            }
            if (project.Model is not { UvConfirmed: true } model || model.Sha256 != mesh.Sha256
                || !IsLiveryPageAligned(document, project)
                || LiveryTextures.TechnicalImage(document, project.GuideLayer, project.GuideHash) is not { } guide
                || guide.Width != project.Width || guide.Height != project.Height)
            {
                await ShowMessage(title, "Le tracé exige le modèle 3D et le guide UV correspondant, confirmés dans l’aperçu 3D.");
                return;
            }
            var recipe = project.Continuities?.FirstOrDefault(r => r.Group == source.Id);
            if (recipe == null && (source is ImageShape or IGroupShape or ITextShape
                || (source.VisualStyle.FillEnabled && source.VisualStyle.FillKind != FillKind.Solid)
                || (!source.VisualStyle.FillEnabled && !source.VisualStyle.Stroke.IsEnabled)))
            {
                await ShowMessage(title, "Sélectionnez un contour ou une forme vectorielle de couleur unie. La bande reprend sa couleur.");
                return;
            }
            if (recipe != null && recipe.MeshHash != mesh.Sha256)
            {
                await ShowMessage(title, "Retrouvez le modèle 3D d’origine pour modifier ce raccord.");
                return;
            }
            if (recipe != null && LinkedCloneService.ExternalDependents(document, [source]).Count != 0)
            {
                await ShowMessage(title, "Détachez les clones liés à ce raccord avant de recalculer ses contours.");
                return;
            }
            var paint = source.VisualStyle.FillEnabled ? source.VisualStyle.FillColor : source.VisualStyle.Stroke.Color;
            if (recipe != null)
                paint = GroupHierarchy.Leaves(source).FirstOrDefault()?.VisualStyle.FillColor ?? VectorColor.Parse(recipe.Color);
            else paint = paint with { A = (byte)Math.Round(paint.A * source.VisualStyle.Opacity) };
            var variant = project.Variants.FirstOrDefault(v => v.CustomLayer == layer.Id);
            var edits = await EditLiveryContinuity(document, project, mesh, layer, source, recipe, paint, variant);
            if (edits == null || !ReferenceEquals(document.Livery, project) || !layer.Shapes.Contains(source)) return;
            var (route, projection) = edits.Value;
            var group = CommitLiveryContinuity(document, project, layer, source, route, projection, recipe != null);
            _selectionService.ReplaceSelection([group]);
            RefreshAfterHistory();
        }
        catch (Exception ex) { await ShowMessage(title, ex.Message); }
    }

    internal static GroupShape CommitLiveryContinuity(Document document, LiveryProject project, ILayer layer, IShape source,
        LiveryContinuity route, LiveryUvContinuity.Projection projection, bool replace)
    {
        if (project.Model is not { UvConfirmed: true } model || model.Sha256 != route.MeshHash
            || (projection.Warnings.Length != 0 && !route.ManualJoins))
            throw new InvalidOperationException("Vérifiez la correspondance UV et les raccords signalés.");
        var group = BuildLiveryContinuityGroup(document.PageBounds, projection, VectorColor.Parse(route.Color),
            replace ? source.Id : route.Group, replace ? source.Name : "Continuité carrosserie");
        var known = document.Layers.SelectMany(l => l.Shapes).Select(s => s.Id).ToHashSet();
        var routes = (project.Continuities ?? []).Where(r => r.Group != group.Id && known.Contains(r.Group))
            .Append(route with { Group = group.Id }).ToArray();
        var updated = project with { Continuities = routes };
        updated.Validate();
        var position = layer.Shapes.IndexOf(source);
        if (position < 0) throw new InvalidOperationException("La décoration source n’est plus dans ce calque.");
        document.History.Push(new LiveryEdit("Continuité carrosserie", () =>
        {
            if (replace) layer.Shapes[position] = group;
            else layer.Shapes.Insert(position + 1, group);
            document.Livery = updated;
        }, () =>
        {
            if (replace) layer.Shapes[position] = source;
            else layer.RemoveShape(group);
            document.Livery = project;
        }));
        return group;
    }

    private static GroupShape BuildLiveryContinuityGroup(ShapeBounds page, LiveryUvContinuity.Projection projection,
        VectorColor paint, Guid id, string name) => new(projection.Islands.Select((island, index) =>
    {
        var contours = island.Select(path => (ITypedPathShape)new PathShape(path.Select(point =>
            new Core.Point(page.MinX + point.x * page.Width, page.MinY + point.y * page.Height)), true)).ToArray();
        var shape = new CompoundPathShape(contours, $"Îlot peint {index + 1}") { FillRule = PathFillRule.NonZero };
        shape.VisualStyle.FillColor = paint;
        shape.VisualStyle.FillEnabled = true;
        shape.VisualStyle.Stroke.IsEnabled = false;
        return shape;
    }), id, name);

    private async Task<(LiveryContinuity Route, LiveryUvContinuity.Projection Projection)?> EditLiveryContinuity(
        Document document, LiveryProject project, LiveryObjMesh mesh, ILayer layer, IShape source,
        LiveryContinuity? existing, VectorColor paint, LiveryVariant? variant)
    {
        var completion = new TaskCompletionSource<(LiveryContinuity, LiveryUvContinuity.Projection)?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var preview = new LiveryPreviewControl(mesh, project.Zones);
        using var lifetime = new CancellationTokenSource();
        var viewport = CreateWorkshopOperationPreview(preview);
        var (w, h) = (project.Width, project.Height);
        if (mesh.Source is { } model) preview.SetOtherAtlases(CaptureOtherStudioAtlases(document, model));
        var overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
        var alpha = StudioModelPreservesAlpha(mesh, project);
        byte[] Capture(Func<ILayer, IEnumerable<IShape>>? roots = null) =>
            CaptureLiveryPaint(document, project, overlay, w, h, variant, preserveAlpha: alpha,
                rootShapes: roots, applyUvPadding: false, previewArea: new PixelRect(0, 0, w, h));
        var originalTexture = Capture();
        preview.SetTexture(originalTexture, w, h);
        if (existing != null)
            preview.LockRouteView(new((float)existing.Yaw, (float)existing.Pitch, (float)existing.Distance,
                new Vector2((float)existing.PanX, (float)existing.PanY)), existing.ViewWidth, existing.ViewHeight);

        var points = new List<LiveryRoutePoint>(existing?.Points ?? []);
        var anchors = new ComboBox { MinWidth = 142 };
        var width = new NumericUpDown { Value = (decimal)(existing?.Width * 100 ?? 3), Minimum = .5m,
            Maximum = 20, Increment = .25m, Width = 90 };
        var surface = new CheckBox { Content = "Largeur sur la surface", IsChecked = existing == null || existing.SurfaceAnchors != null };
        var widthLabel = LiveryLabel("");
        var curve = new CheckBox { Content = "Courbe", IsChecked = existing?.Curve ?? true };
        var manual = new CheckBox { Content = "Accepter les raccords visuels", IsChecked = existing?.ManualJoins ?? false };
        var status = LiveryLabel("");
        var brush = new SolidColorBrush(Color.FromArgb(paint.A, paint.R, paint.G, paint.B));
        var accept = new Button { Content = "Valider la décoration", IsEnabled = false };
        LiveryUvContinuity.Projection? calculated = null;
        bool busy = false;
        bool closed = false;
        int revision = 0;
        void Cancel() => completion.TrySetResult(null);
        void CancelOnDocumentChange(object? sender, EventArgs e) => Cancel();

        IEnumerable<IShape> PreviewRoots(ILayer currentLayer, GroupShape result)
        {
            foreach (var shape in currentLayer.Shapes)
            {
                if (currentLayer != layer || shape != source) { yield return shape; continue; }
                if (existing == null) yield return shape;
                yield return result;
            }
        }

        void Update(bool rebuildAnchors = false)
        {
            revision++;
            if (calculated != null) preview.SetTexture(originalTexture, w, h);
            calculated = null;
            accept.IsEnabled = false;
            if (rebuildAnchors)
            {
                anchors.ItemsSource = new[] { "Ajouter un point" }.Concat(Enumerable.Range(1, points.Count)
                    .Select(index => $"Déplacer le point {index}")).ToArray();
                anchors.SelectedIndex = 0;
            }
            widthLabel.Text = surface.IsChecked == true ? "Largeur (% diagonale du modèle)" : "Largeur (% vue)";
            preview.SetRoute(points.ToArray(), surface.IsChecked == true ? 0 : (double)(width.Value ?? 3) / 100,
                curve.IsChecked == true, brush);
            status.Text = points.Count < 2 ? "Cliquez sur au moins deux points de la carrosserie."
                : "Calculez le raccord avant de valider.";
        }

        preview.RoutePicked += point =>
        {
            if (busy || preview.RouteView is not { } frame) return;
            if (points.Count == 0) preview.LockRouteView(frame.Camera, frame.Width, frame.Height);
            if (anchors.SelectedIndex > 0) points[anchors.SelectedIndex - 1] = point;
            else points.Add(point);
            Update(true);
        };
        width.ValueChanged += (_, _) => Update();
        curve.IsCheckedChanged += (_, _) => Update();
        surface.IsCheckedChanged += (_, _) => Update();
        manual.IsCheckedChanged += (_, _) => accept.IsEnabled =
            calculated != null && (calculated.Warnings.Length == 0 || manual.IsChecked == true);
        var calculate = LiveryButton("Calculer le raccord", async () =>
        {
            if (busy || points.Count < 2 || preview.RouteView == null) return;
            busy = true;
            if (calculated != null) preview.SetTexture(originalTexture, w, h);
            calculated = null;
            accept.IsEnabled = false;
            var current = revision;
            var route = points.ToArray();
            var thickness = (double)(width.Value ?? 3) / 100;
            var smooth = curve.IsChecked == true;
            var intrinsic = surface.IsChecked == true;
            try
            {
                status.Text = "Projection sur les triangles visibles…";
                var frame = await preview.CaptureRouteVisibility(lifetime.Token);
                if (closed || revision != current) return;
                var result = await Task.Run(() => intrinsic
                    ? LiverySurfaceStrip.Project(mesh, frame, route, thickness, smooth, project.Width, project.Height)
                    : LiveryUvContinuity.Project(mesh, frame, route, thickness, smooth, project.Width, project.Height), lifetime.Token);
                if (closed || revision != current) return;
                var staged = BuildLiveryContinuityGroup(document.PageBounds, result, paint, Guid.NewGuid(), "Aperçu du raccord");
                preview.SetTexture(Capture(currentLayer => PreviewRoots(currentLayer, staged)), w, h);
                preview.SetRoute([], 0, false, brush);
                calculated = result;
                var surfaces = string.Join(" → ", result.Surfaces.Take(8).Select(x => x.Length == 0 ? "Carrosserie" : x));
                status.Text = $"{surfaces} · {result.Islands.Count} îlot(s) · {result.Seams} frontière(s) UV raccordée(s). "
                    + (result.Warnings.Length != 0 ? string.Join(" ", result.Warnings)
                        : intrinsic ? "Largeur calculée sur les triangles développés. L’angle sert au placement des points."
                        : "Largeur dépendante de la vue. Les contours validés sont enregistrés dans l’atlas.");
                accept.IsEnabled = result.Warnings.Length == 0 || manual.IsChecked == true;
            }
            catch (Exception ex) { if (!closed && revision == current) status.Text = ex.Message; }
            finally { busy = false; }
        });
        accept.Click += (_, _) =>
        {
            if (calculated is not { } result || preview.RouteView is not { } frame) return;
            var camera = frame.Camera;
            var settings = new LiveryContinuity(existing?.Group ?? Guid.NewGuid(), mesh.Sha256, camera.Yaw, camera.Pitch,
                camera.Distance, camera.Pan.X, camera.Pan.Y, frame.Width, frame.Height, points.ToArray(),
                (double)(width.Value ?? 3) / 100, paint.ToHex(), manual.IsChecked == true, curve.IsChecked == true, result.SurfaceAnchors);
            completion.TrySetResult((settings, result));
        };
        var head = new StackPanel { Margin = new Thickness(12), Spacing = 6 };
        head.Children.Add(WorkshopHeading("Continuité carrosserie"));
        head.Children.Add(LiveryLabel("Orientez la voiture, puis placez la bande sur le modèle. Le premier point verrouille la vue. "
            + (existing == null ? "La nouvelle bande reprend la couleur de la décoration sélectionnée."
                : "La validation remplace les contours UV de ce raccord par le nouveau tracé.")));
        head.Children.Add(LiveryRow(anchors, widthLabel, width, surface, curve,
            LiveryButton("Retirer le dernier point", () =>
            {
                if (points.Count == 0) return;
                points.RemoveAt(points.Count - 1);
                if (points.Count == 0) preview.UnlockRouteView();
                Update(true);
            }),
            LiveryButton("Réorienter la voiture", () =>
            {
                points.Clear();
                preview.UnlockRouteView();
                Update(true);
            })));
        head.Children.Add(LiveryRow(calculate, manual, accept, LiveryButton("Annuler", Cancel)));
        head.Children.Add(status);
        var header = new Border { Child = head, Classes = { "od-structure" } };
        DockPanel.SetDock(header, Dock.Top);
        preview.RenderError += error => status.Text = error;
        WorkshopOperation.Content = new DockPanel { Children = { header, viewport } };
        WorkshopOperation.IsVisible = true;
        _cancelWorkshopOperation = Cancel;
        Closing += CancelOnDocumentChange;
        document.StateChanged += CancelOnDocumentChange;
        try
        {
            Update(true);
            calculate.Focus();
            return await completion.Task;
        }
        finally
        {
            closed = true;
            lifetime.Cancel();
            document.StateChanged -= CancelOnDocumentChange;
            Closing -= CancelOnDocumentChange;
            _cancelWorkshopOperation = null;
            WorkshopOperation.IsVisible = false;
            WorkshopOperation.Content = null;
            CanvasViewport.Focus();
        }
    }

    private Grid CreateWorkshopOperationPreview(LiveryPreviewControl preview)
    {
        var gpu = preview.AttachGpu();
        preview.SetForceSoftware(DockShell.Layout.ShowroomForceSoftware);
        preview.SetNavigation(DockShell.Layout.Navigation3d);
        return new Grid { Children = { gpu, preview } };
    }
}
