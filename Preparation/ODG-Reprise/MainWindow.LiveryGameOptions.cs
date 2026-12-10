// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private string? _ams2Root;

    private async void OnLiveryGameOptions(object? sender, RoutedEventArgs e)
    {
        const string title = "Options du jeu";
        if (_viewModel?.Document is not Document { Livery: { } project } document)
        {
            await ShowMessage(title, "Ouvrez ou créez une livrée.");
            return;
        }
        var dialog = LiveryDialog(title, out var body);
        var profile = LiveryGames.Get(project, Studio3dEnabled);
        body.Children.Add(LiveryLabel(profile.Status));
        Func<LiveryProject> update;
        ImagePixels? pendingBodyAlpha = null;
        switch (project.Game)
        {
            case "acevo":
                if (project.AceEvo is { } target)
                {
                    var car = EvoGaragePicker(body, project.Vehicle, target.CarGuid, out _);
                    var destination = LiveryLabel("");
                    body.Children.Add(destination);
                    void RefreshDestination()
                    {
                        destination.Text = "PNG de travail disponible. Sélectionnez une sauvegarde compatible pour produire un paquet natif.";
                        if (car.SelectedItem is AceEvoGarage.SavedCar { CanAssociate: true } saved && EvoGarageRoot() is { } root)
                        {
                            try { destination.Text = AceEvoDelivery.Inspect(root, document.OdlId, document.Title, saved.Id).Destination; }
                            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { destination.Text = error.Message; }
                        }
                    }
                    car.SelectionChanged += (_, _) => RefreshDestination();
                    RefreshDestination();
                    update = () => project with { AceEvo = car.SelectedItem is AceEvoGarage.SavedCar { CanAssociate: true } picked
                        ? target with { CarGuid = picked.Id, Profile = picked.Profile }
                        : target with { CarGuid = null, Profile = null } };
                    break;
                }
                body.Children.Add(LiveryLabel("Créez une livrée depuis le PSD Kunos du modèle pour associer une voiture du garage."));
                goto default;
            case "iracing":
                var team = new CheckBox { Content = "Peinture d’équipe", IsChecked = project.IRacing?.Team ?? false };
                var number = new CheckBox { Content = "Numéro personnalisé sur la peinture", IsChecked = project.IRacing?.CustomNumber ?? false };
                var alpha = new CheckBox { Content = "Le template exige un canal alpha", IsChecked = project.IRacing?.Alpha ?? false };
                var verified = new CheckBox { Content = "Options vérifiées sur le template de la voiture", IsChecked = project.LevelsPrepared };
                var id = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = project.CustomerId, FormatString = "0" };
                body.Children.Add(LiveryLabel("Identifiant pilote ou équipe selon le type de peinture"));
                foreach (var control in new Control[] { id, team, number, alpha, verified }) body.Children.Add(control);
                var maskStatus = LiveryLabel(IRacingSpecMap.BodyAlpha(document, project) == null
                    ? "Canal alpha facultatif selon le gabarit. Importez un PNG gris opaque du canal fourni par iRacing."
                    : "Canal alpha du gabarit disponible dans le projet.");
                body.Children.Add(LiveryButton("Importer le canal alpha du gabarit…", async () =>
                {
                    if (await PickWorkshopFile("Canal alpha du gabarit iRacing", LiveryPng) is not { } path) return;
                    try
                    {
                        pendingBodyAlpha = await Task.Run(() =>
                        {
                            var pixels = LiveryTextures.ReadPng(path);
                            IRacingSpecMap.CopyBodyAlpha(pixels, project.Width, project.Height, null);
                            return pixels.Compact();
                        });
                        alpha.IsChecked = true;
                        maskStatus.Text = Path.GetFileName(path);
                    }
                    catch (Exception error) { maskStatus.Text = error.Message; }
                }));
                body.Children.Add(maskStatus);
                update = () => project with { CustomerId = (int)(id.Value ?? 0), LevelsPrepared = verified.IsChecked == true,
                    IRacing = new(team.IsChecked == true, number.IsChecked == true, alpha.IsChecked == true) };
                break;
            case "ams2":
                if (profile is not Automobilista2Profile { Car: { } ams2Car } ams2) goto default;
                var errors = CheckLivery(document, project, ams2, out _, out _);
                if (errors.Count > 0)
                {
                    body.Children.Add(LiveryLabel(string.Join("\n", errors)));
                    goto default;
                }
                const string textureOnly = "Exporter le DDS seul";
                var slot = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                var slotStatus = LiveryLabel("");
                body.Children.Add(LiveryLabel("Identifiants vérifiés dans le jeu avec -showLiveryIDs. Le nom provient du XML actif."));
                body.Children.Add(slot);
                body.Children.Add(slotStatus);
                void LoadSlots(string? root)
                {
                    slot.ItemsSource = new[] { textureOnly };
                    slot.SelectedIndex = 0;
                    if (root == null)
                    {
                        slotStatus.Text = "Choisissez votre installation Steam pour sélectionner un slot.";
                        return;
                    }
                    try
                    {
                        var slots = Ams2SlotCatalog.Read(root, ams2Car);
                        _ams2Root = root;
                        slot.ItemsSource = new object[] { textureOnly }.Concat(slots).ToArray();
                        slot.SelectedItem = slots.FirstOrDefault(item => item.Id == project.Ams2Slot) is { } selected
                            ? selected : textureOnly;
                        slotStatus.Text = project.Ams2Slot is { } old && !slots.Any(item => item.Id == old)
                            ? $"Le slot enregistré ({old}) est absent de cette version."
                            : "L’installation demande une confirmation pour remplacer temporairement la livrée sélectionnée.";
                    }
                    catch (Exception error) { slotStatus.Text = error.Message; }
                }
                body.Children.Add(LiveryButton("Choisir l’installation AMS2…", async () =>
                {
                    if (await PickLiveryDirectory("Racine Steam d’Automobilista 2") is { } root) LoadSlots(root);
                }));
                LoadSlots(_ams2Root ?? ams2.DetectRoot());
                update = () => project with { Ams2Slot = (slot.SelectedItem as Ams2SlotCatalog.Slot)?.Id };
                break;
            case "acr":
                var use = new CheckBox { Content = "Enregistrer des réglages personnalisés dans livery.json", IsChecked = project.Rally != null };
                var stickers = new CheckBox { Content = "Afficher les autocollants générés par le jeu", IsChecked = project.Rally?.Stickers ?? true };
                NumericUpDown Slider(string label, double value)
                {
                    var input = new NumericUpDown { Value = (decimal)value, Minimum = 0, Maximum = 1, Increment = .05m };
                    body.Children.Add(LiveryLabel(label));
                    body.Children.Add(input);
                    return input;
                }
                body.Children.Add(use);
                body.Children.Add(stickers);
                var roughness = Slider("Rugosité de la base", project.Rally?.Roughness ?? .5);
                var metallic = Slider("Métal de la base", project.Rally?.Metallic ?? 0);
                var windows = Slider("Rugosité du bandeau", project.Rally?.WindowRoughness ?? .5);
                update = () => project with { Rally = use.IsChecked == true
                    ? new(stickers.IsChecked == true, (double)(roughness.Value ?? .5m), (double)(metallic.Value ?? 0),
                        (double)(windows.Value ?? .5m)) : null };
                break;
            default:
                body.Children.Add(LiveryButton("Fermer", () => dialog.Close(false)));
                await dialog.ShowDialog<bool>(this);
                return;
        }
        body.Children.Add(LiveryButton("Appliquer", () => dialog.Close(true)));
        if (await dialog.ShowDialog<bool>(this) && ReferenceEquals(document.Livery, project))
        {
            var updated = update();
            if (pendingBodyAlpha == null) UpdateLiveryMetadata(document, updated, title);
            else
            {
                var previous = document.Layers.Where(layer => project.IsTechnical(layer.Id)
                    && layer.Name == IRacingSpecMap.BodyAlphaName).ToArray();
                var layer = new Layer(IRacingSpecMap.BodyAlphaName) { IsLocked = true, IsVisible = false };
                layer.AddShape(new ImageShape(pendingBodyAlpha, new(document.PageBounds.CenterX, document.PageBounds.CenterY))
                    { IsLocked = true });
                updated = updated with { TemplateLayers = (project.TemplateLayers ?? [])
                    .Except(previous.Select(item => item.Id)).Append(layer.Id).ToArray() };
                updated.Validate();
                document.History.Push(new LiveryEdit(title, () =>
                {
                    foreach (var item in previous) document.RemoveLayer(item);
                    document.AddLayer(layer);
                    document.Livery = updated;
                }, () =>
                {
                    document.RemoveLayer(layer);
                    foreach (var item in previous) document.AddLayer(item);
                    document.Livery = project;
                }));
            }
            _refreshLiveryGuide?.Invoke();
        }
    }
}
