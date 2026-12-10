// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private void OnLiveryLogos(object? sender, RoutedEventArgs e) => OpenPersonalLibrary();

    private async void OnLiveryPosition(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document
            || !IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
        {
            await ShowMessage("Position dans la texture", "Sélectionnez un objet déplaçable dans une livrée avec un guide UV aligné.");
            return;
        }
        var selection = _selectionService.GetSelectedShapes().ToArray();
        if (selection.Length == 0) return;
        var bounds = selection.Select(s => s.GetWorldBounds()).ToArray();
        var centerX = (bounds.Min(b => b.MinX) + bounds.Max(b => b.MaxX)) / 2;
        var centerY = (bounds.Min(b => b.MinY) + bounds.Max(b => b.MaxY)) / 2;
        var page = document.PageBounds;
        var (u, v) = project.CanvasToUv(page, centerX, centerY);
        var dialog = LiveryDialog("Position dans la texture", out var body);
        body.Children.Add(LiveryLabel("Position du centre de la sélection, mesurée en pixels depuis le coin supérieur gauche de la texture."));
        NumericUpDown Coordinate(double value, string caption)
        {
            var entry = new NumericUpDown { Value = (decimal)value, Minimum = -100_000, Maximum = 100_000, FormatString = "0.###" };
            body.Children.Add(new StackPanel { Children = { LiveryLabel(caption), entry } });
            return entry;
        }
        var x = Coordinate(u * project.Width, "X (px)");
        var y = Coordinate(v * project.Height, "Y (px)");
        body.Children.Add(LiveryButton("Déplacer", () => dialog.Close(true)));
        if (!await dialog.ShowDialog<bool>(this) || x.Value == null || y.Value == null) return;
        try
        {
            if (document.Livery != project || !_selectionService.GetSelectedShapes().SequenceEqual(selection)
                || !CanEditSelection(ShapeEditingLocks.Position)) return;
            var dx = page.MinX + (double)x.Value / project.Width * page.Width - centerX;
            var dy = page.MinY + (double)y.Value / project.Height * page.Height - centerY;
            MoveLiverySelection(selection, dx, dy, "Position dans la texture");
        }
        catch (Exception ex) { await ShowMessage("Position dans la texture", ex.Message); }
    }

    private void MoveLiverySelection(IShape[] selection, double dx, double dy, string name)
    {
        var before = ShapeStateCapture.CaptureMany(selection);
        AffineGeometry.ApplyWorld(selection, DocumentAffine.Translation(dx, dy));
        RecordShapeHistory(name, before, ShapeStateCapture.CaptureMany(selection), coalesce: false);
        _shapeProperties?.Refresh();
        UpdateSelectionUI();
        RedrawShapes();
    }

    private async void OnLiverySymmetry(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document || project.Zones.Length < 2)
        {
            await ShowMessage("Placement symétrique", "Définissez les deux zones de carrosserie dans le template UV.");
            return;
        }
        var dialog = LiveryDialog("Placement entre zones symétriques", out var body);
        body.Children.Add(LiveryLabel("Associez deux zones dont les UV ont une correspondance linéaire vérifiée. "
            + "Le déplacement conserve l’orientation et la lisibilité de la décoration. "
            + "Sélectionnez un clone lié ou une copie pour conserver l’élément de départ."));
        var names = project.Zones.Select(z => z.Name).ToArray();
        var source = new ComboBox { ItemsSource = names, SelectedIndex = 0 };
        var target = new ComboBox { ItemsSource = names, SelectedIndex = 1 };
        var mirrorU = new CheckBox { Content = "Inverser U dans la zone d’arrivée" };
        var mirrorV = new CheckBox { Content = "Inverser V dans la zone d’arrivée" };
        var confirmed = new CheckBox { Content = "J’ai vérifié la correspondance des deux zones sur ce template." };
        body.Children.Add(LiveryLabel("Zone de départ"));
        body.Children.Add(source);
        body.Children.Add(LiveryLabel("Zone d’arrivée"));
        body.Children.Add(target);
        body.Children.Add(mirrorU);
        body.Children.Add(mirrorV);
        body.Children.Add(confirmed);
        var error = LiveryLabel("");
        body.Children.Add(error);
        var refreshing = false;
        bool Matches(LiverySymmetry pair) => (pair.Source == source.SelectedItem as string && pair.Target == target.SelectedItem as string)
            || (pair.Target == source.SelectedItem as string && pair.Source == target.SelectedItem as string);
        void Refresh()
        {
            refreshing = true;
            var pair = project.Symmetries?.FirstOrDefault(Matches);
            mirrorU.IsChecked = pair?.MirrorU == true;
            mirrorV.IsChecked = pair?.MirrorV == true;
            confirmed.IsChecked = pair != null;
            refreshing = false;
        }
        source.SelectionChanged += (_, _) => Refresh();
        target.SelectionChanged += (_, _) => Refresh();
        mirrorU.IsCheckedChanged += (_, _) => { if (!refreshing) confirmed.IsChecked = false; };
        mirrorV.IsCheckedChanged += (_, _) => { if (!refreshing) confirmed.IsChecked = false; };
        Refresh();
        var actions = LiveryRow(LiveryButton("Enregistrer la correspondance", () => Apply(move: false)),
            LiveryButton("Placer la sélection", () => Apply(move: true)));
        body.Children.Add(actions);
#if ODL_STUDIO_3D
        LiveryPreviewControl? preview = null;
        Grid? previewHost = null;
        if (Studio3dEnabled && _liveryMesh is { HasActiveUvs: true } mesh && _liveryMeshDocument == document.OdlId
            && mesh.Sha256 == project.Model?.Sha256)
        {
            void InvalidatePreview() { if (previewHost != null) previewHost.IsVisible = false; }
            source.SelectionChanged += (_, _) => InvalidatePreview();
            target.SelectionChanged += (_, _) => InvalidatePreview();
            mirrorU.IsCheckedChanged += (_, _) => InvalidatePreview();
            mirrorV.IsCheckedChanged += (_, _) => InvalidatePreview();
            actions.Children.Add(LiveryButton("Prévisualiser en 3D", () =>
            {
                try
                {
                    if (document.Livery != project || !IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
                        throw new InvalidOperationException("Sélectionnez un objet déplaçable sur le template UV.");
                    var (pair, from, to) = ReadPair(requireConfirmed: false);
                    var shapes = _selectionService.GetSelectedShapes().ToArray();
                    var (dx, dy) = Displacement(shapes, pair, from, to);
                    var moved = shapes.SelectMany(GroupHierarchy.RenderLeaves).ToHashSet();
                    var delta = DocumentAffine.Translation(dx, dy);
                    var (w, h) = (project.Width, project.Height);
                    var layers = shapes.Select(shape => DocumentHierarchyLocator.Find(document, shape)?.Layer.Id).ToHashSet();
                    var variant = project.Variants.FirstOrDefault(value => value.CustomLayer is { } id && layers.Contains(id));
                    var overlay = LiveryTextures.TechnicalImage(document, project.ProtectedLayer, project.ProtectedHash);
                    var pixels = CaptureLiveryPaint(document, project, overlay, w, h, variant,
                        preserveAlpha: StudioModelPreservesAlpha(mesh, project), applyUvPadding: false,
                        previewArea: new PixelRect(0, 0, w, h), previewTransform: shape => moved.Contains(shape) ? delta : null);
                    if (preview == null)
                    {
                        var other = mesh.Source is { } model ? CaptureOtherStudioAtlases(document, model) : [];
                        preview = new LiveryPreviewControl(mesh, project.Zones, showroom: true);
                        preview.RenderError += reason => error.Text = reason;
                        previewHost = CreateWorkshopOperationPreview(preview);
                        previewHost.Height = 320;
                        preview.SetOtherAtlases(other);
                        body.Children.Add(previewHost);
                    }
                    error.Text = "";
                    preview.SetTexture(pixels, w, h);
                    previewHost!.IsVisible = true;
                }
                catch (Exception ex) { InvalidatePreview(); error.Text = ex.Message; }
            }));
        }

#endif
        (LiverySymmetry Pair, LiveryZone From, LiveryZone To) ReadPair(bool requireConfirmed)
        {
            if (source.SelectedIndex < 0 || target.SelectedIndex < 0 || source.SelectedIndex == target.SelectedIndex
                || requireConfirmed && confirmed.IsChecked != true)
                throw new InvalidOperationException(requireConfirmed
                    ? "Choisissez deux zones différentes et confirmez leur correspondance UV."
                    : "Choisissez deux zones différentes pour l’aperçu.");
            var from = project.Zones[source.SelectedIndex];
            var to = project.Zones[target.SelectedIndex];
            return (new(from.Name, to.Name, mirrorU.IsChecked == true, mirrorV.IsChecked == true), from, to);
        }

        (double Dx, double Dy) Displacement(IShape[] shapes, LiverySymmetry pair, LiveryZone from, LiveryZone to)
        {
            var bounds = shapes.Select(s => s.GetWorldBounds()).ToArray();
            var page = document.PageBounds;
            var (u, v) = project.CanvasToUv(page, (bounds.Min(b => b.MinX) + bounds.Max(b => b.MaxX)) / 2,
                (bounds.Min(b => b.MinY) + bounds.Max(b => b.MaxY)) / 2);
            var (x, y) = pair.Map(from, to, u, v);
            return ((x - u) * page.Width, (y - v) * page.Height);
        }
        void Apply(bool move)
        {
            try
            {
                var (pair, from, to) = ReadPair(requireConfirmed: true);
                if (move)
                {
                    if (!IsLiveryPageAligned(document, project) || !CanEditSelection(ShapeEditingLocks.Position))
                        throw new InvalidOperationException("Sélectionnez un objet déplaçable sur le template UV.");
                    var shapes = _selectionService.GetSelectedShapes().ToArray();
                    var (dx, dy) = Displacement(shapes, pair, from, to);
                    MoveLiverySelection(shapes, dx, dy, "Placement symétrique");
                }
                else
                {
                    var pairs = (project.Symmetries ?? []).Where(p => !Matches(p)).Append(pair).ToArray();
                    if (!(project.Symmetries ?? []).SequenceEqual(pairs))
                        UpdateLiveryMetadata(document, project with { Symmetries = pairs }, "Correspondance symétrique UV");
                }
                dialog.Close();
            }
            catch (Exception ex) { error.Text = ex.Message; }
        }
        try { await dialog.ShowDialog(this); }
        finally
        {
#if ODL_STUDIO_3D
            preview?.Dispose();
#endif
        }
    }

    private async void OnLiveryZones(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Zones UV", "Ouvrez ou créez une livrée avec un template UV.");
            return;
        }
        var dialog = LiveryDialog("Zones de carrosserie", out var body);
        body.Children.Add(LiveryLabel("Coordonnées UV normalisées depuis le coin supérieur gauche. "
            + "Une zone protégée exige un rectangle opaque dans le PNG de protection. "
            + "Modifier ou supprimer une zone réinitialise ses correspondances symétriques."));
        var zones = project.Zones.ToList();
        var list = new ComboBox();
        body.Children.Add(list);
        var name = LiveryField(body, "Nom de la zone", "");
        var surface = LiveryField(body, "Surface OBJ", "");
        var fields = new[] { "U", "V", "Largeur", "Hauteur" }.Select(label =>
        {
            var number = new NumericUpDown { Minimum = 0, Maximum = 1, Increment = .01m, FormatString = "0.######", Width = 125 };
            return (Control: new StackPanel { Children = { LiveryLabel(label), number } }, Number: number);
        }).ToArray();
        body.Children.Add(LiveryRow(fields.Select(f => (Control)f.Control).ToArray()));
        var protect = new CheckBox { Content = "Zone protégée" };
        body.Children.Add(protect);
        var message = LiveryLabel("");
        body.Children.Add(message);
        void Refresh(int selected)
        {
            list.ItemsSource = new[] { "Nouvelle zone" }.Concat(zones.Select(z => z.Name)).ToArray();
            list.SelectedIndex = selected;
        }
        list.SelectionChanged += (_, _) =>
        {
            var zone = list.SelectedIndex > 0 ? zones[list.SelectedIndex - 1] : new LiveryZone("", 0, 0, .2, .2, false);
            name.Text = zone.Name;
            surface.Text = zone.Surface ?? "";
            fields[0].Number.Value = (decimal)zone.U;
            fields[1].Number.Value = (decimal)zone.V;
            fields[2].Number.Value = (decimal)zone.Width;
            fields[3].Number.Value = (decimal)zone.Height;
            protect.IsChecked = zone.Protected;
        };
        body.Children.Add(LiveryRow(
            LiveryButton("Enregistrer la zone", () =>
            {
                var index = list.SelectedIndex - 1;
                var values = fields.Select(f => (double)(f.Number.Value ?? 0)).ToArray();
                var zone = new LiveryZone(name.Text?.Trim() ?? "", values[0], values[1], values[2], values[3],
                    protect.IsChecked == true, string.IsNullOrWhiteSpace(surface.Text) ? null : surface.Text.Trim());
                if (zone.Name.Length == 0 || zones.Where((_, i) => i != index).Any(z => z.Name == zone.Name)
                    || zone.Width <= 0 || zone.Height <= 0
                    || zone.U + zone.Width > 1 || zone.V + zone.Height > 1 || (index < 0 && zones.Count >= 256))
                {
                    message.Text = "Renseignez un nom unique et un rectangle à l’intérieur de la texture.";
                    return;
                }
                if (index < 0) { zones.Add(zone); index = zones.Count - 1; }
                else zones[index] = zone;
                message.Text = "";
                Refresh(index + 1);
            }),
            LiveryButton("Supprimer la zone", () =>
            {
                if (list.SelectedIndex <= 0) return;
                zones.RemoveAt(list.SelectedIndex - 1);
                Refresh(0);
            }),
            LiveryButton("Voir dans l’éditeur", () => dialog.Close((true, list.SelectedIndex > 0 ? zones[list.SelectedIndex - 1] : null))),
            LiveryButton("Appliquer au projet", () => dialog.Close((true, (LiveryZone?)null)))));
        Refresh(0);
        var result = await dialog.ShowDialog<(bool Accepted, LiveryZone? Focus)>(this);
        if (!result.Accepted) return;
        if (!project.Zones.SequenceEqual(zones))
        {
            var retained = project.Zones.Intersect(zones).Select(z => z.Name).ToHashSet(StringComparer.Ordinal);
            var pairs = project.Symmetries?.Where(p => retained.Contains(p.Source) && retained.Contains(p.Target)).ToArray();
            UpdateLiveryMetadata(document, project with { Zones = zones.ToArray(), Symmetries = pairs }, "Zones de carrosserie");
        }
        if (result.Focus is { } focus) FitLiveryZone(document, focus);
    }

    private void FitLiveryZone(Document document, LiveryZone zone)
    {
        var p = document.PageBounds;
        CanvasViewport.FitWorldBounds(new(p.MinX + zone.U * p.Width, p.MinY + zone.V * p.Height,
            p.MinX + (zone.U + zone.Width) * p.Width, p.MinY + (zone.V + zone.Height) * p.Height));
    }

    private async void OnLiveryVariants(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage("Variantes d’équipe", "Ouvrez ou créez une livrée avec un template UV.");
            return;
        }
        var dialog = LiveryDialog("Variantes d’équipe", out var body);
        body.Children.Add(LiveryLabel("Dans les objets texte de la livrée maître, utilisez {pilote}, {numero}, {pays}, "
            + "{sponsor} et {categorie}. Le préflight et l’aperçu appliquent la variante sélectionnée. "
            + "Son calque personnel peut contenir des drapeaux, des sponsors ou d’autres objets indépendants."));
        var variants = project.Variants.ToList();
        var list = new ComboBox();
        body.Children.Add(list);
        var name = LiveryField(body, "Nom de la variante", "");
        var driver = LiveryField(body, "Pilote", "");
        var number = LiveryField(body, "Numéro", "");
        var country = LiveryField(body, "Pays", "");
        var sponsor = LiveryField(body, "Sponsor", "");
        var category = LiveryField(body, "Catégorie", "");
        var warning = LiveryLabel("");
        body.Children.Add(warning);
        void Refresh(int selected)
        {
            list.ItemsSource = new[] { "Nouvelle variante" }.Concat(variants.Select(v => v.Name)).ToArray();
            list.SelectedIndex = selected;
        }
        list.SelectionChanged += (_, _) =>
        {
            var variant = list.SelectedIndex > 0 ? variants[list.SelectedIndex - 1] : new LiveryVariant("", "", "", "", "", "");
            (name.Text, driver.Text, number.Text, country.Text, sponsor.Text, category.Text) =
                (variant.Name, variant.Driver, variant.Number, variant.Country, variant.Sponsor, variant.Category);
        };
        body.Children.Add(LiveryRow(
            LiveryButton("Enregistrer la variante", () =>
            {
                var index = list.SelectedIndex - 1;
                var label = name.Text?.Trim() ?? "";
                if (label.Length == 0 || variants.Where((_, i) => i != index).Any(v => v.Name == label)
                    || (index < 0 && variants.Count >= 128))
                {
                    warning.Text = "Choisissez un nom unique (128 variantes maximum).";
                    return;
                }
                var variant = new LiveryVariant(label, driver.Text ?? "", number.Text ?? "", country.Text ?? "",
                    sponsor.Text ?? "", category.Text ?? "", index < 0 ? null : variants[index].CustomLayer);
                if (index < 0) { variants.Add(variant); index = variants.Count - 1; }
                else variants[index] = variant;
                warning.Text = "";
                Refresh(index + 1);
            }),
            LiveryButton("Supprimer la variante", () =>
            {
                if (list.SelectedIndex <= 0) return;
                var layerId = variants[list.SelectedIndex - 1].CustomLayer;
                if (document.Layers.FirstOrDefault(layer => layer.Id == layerId) is { Shapes.Count: > 0 })
                {
                    warning.Text = "Déplacez ou retirez les objets du calque personnel avant de supprimer cette variante.";
                    return;
                }
                variants.RemoveAt(list.SelectedIndex - 1);
                Refresh(0);
            }),
            LiveryButton("Appliquer au projet", () => dialog.Close((true, -1)))));
        body.Children.Add(LiveryRow(
            LiveryButton("Éditer le calque personnel", () =>
            {
                if (list.SelectedIndex > 0) dialog.Close((true, list.SelectedIndex - 1));
            }),
            LiveryButton("Afficher la livrée maître", () => dialog.Close((true, -2)))));
        Refresh(0);
        var (accepted, focus) = await dialog.ShowDialog<(bool Accepted, int Focus)>(this);
        if (!accepted || !ReferenceEquals(document.Livery, project)) return;
        if (focus != -1) FocusLiveryVariant(document, project, variants, focus);
        else if (!project.Variants.SequenceEqual(variants))
            UpdateLiveryMetadata(document, project with { Variants = variants.ToArray() }, "Variantes d’équipe");
    }

    private void FocusLiveryVariant(Document document, LiveryProject project, List<LiveryVariant> variants, int index)
    {
        var variant = index >= 0 ? variants[index] : null;
        var target = variant == null ? null : document.Layers.FirstOrDefault(layer => layer.Id == variant.CustomLayer);
        Layer? newLayer = variant != null && target == null
            ? new Layer("Variante · " + variant.Name, id: variant.CustomLayer) : null;
        if (newLayer != null)
        {
            target = newLayer;
            variants[index] = variant! with { CustomLayer = newLayer.Id };
        }
        var updated = project with { Variants = variants.ToArray() };
        updated.Validate();
        var previousActive = document.ActiveLayerId;
        var scoped = document.Layers.Where(layer => project.IsVariantLayer(layer.Id) || updated.IsVariantLayer(layer.Id))
            .Select(layer => (Layer: layer, Visible: layer.IsVisible)).ToArray();
        document.History.Push(new LiveryEdit("Calques de variantes", () =>
        {
            if (newLayer != null) document.AddLayer(newLayer);
            document.Livery = updated;
            foreach (var (layer, _) in scoped) layer.IsVisible = ReferenceEquals(layer, target);
            var active = target ?? document.Layers.FirstOrDefault(layer =>
                layer.IsVisible && !layer.IsLocked && !updated.IsTechnical(layer.Id) && !updated.IsVariantLayer(layer.Id));
            if (active != null) document.ActiveLayerId = active.Id;
        }, () =>
        {
            document.Livery = project;
            foreach (var (layer, visible) in scoped) layer.IsVisible = visible;
            if (newLayer != null) document.RemoveLayer(newLayer);
            document.ActiveLayerId = previousActive;
        }));
        _selectionService.ReplaceSelection([]);
        RefreshAfterHistory();
    }
}
