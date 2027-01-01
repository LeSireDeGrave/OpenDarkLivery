// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Action<LiveryProject> AddAms2SlotPicker(Window owner, Panel body, Automobilista2Profile profile,
        Ams2Vehicle car, LiveryProject project, Action<LiveryProject, string?> changed, string? preferredRoot = null,
        string? draftNumber = null, Action<string?>? numberChanged = null)
    {
        const string noSlot = "Choisir une livrée à remplacer";
        var slot = new ComboBox { Name = "Ams2SlotPicker", HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(slot, "Slot de livrée AMS2");
        var command = WorkshopCatalog.Ams2ShowLiveryIds;
        var hint = LiveryLabel($"Fermez AMS2 avant de le lancer avec les identifiants. Sélectionnez {car.Name} ({project.VehicleClass}) dans le menu des voitures, "
            + "puis affichez ses livrées. Relevez l’identifiant affiché par le jeu, distinct du numéro peint sur la carrosserie. "
            + "Quittez AMS2 avant d’installer.");
        var feedback = LiveryLabel("");
        var manual = LiveryLabel($"Depuis Steam, ouvrez Propriétés → Général → Options de lancement pour AMS2. "
            + $"Ajoutez {command} en conservant vos autres options, puis lancez le jeu. Retirez cette option une fois le numéro relevé.");
        var instructions = new StackPanel { IsVisible = false, Spacing = 6, Children = { hint } };
        var launch = LiveryButton("Lancer AMS2 avec les identifiants", () =>
        {
            try
            {
                WorkshopCatalog.LaunchSteamGame("ams2", showAms2LiveryIds: true);
                feedback.Text = "Lancement demandé à Steam pour cette session.";
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception)
            { feedback.Text = failure.Message; }
        });
        var copy = LiveryButton($"Copier {command}", async () =>
        {
            try
            {
                if (owner.Clipboard is not { } clipboard) throw new InvalidOperationException();
                await clipboard.SetTextAsync(command);
                feedback.Text = "Option copiée.";
            }
            catch (Exception)
            { feedback.Text = $"Presse-papiers indisponible. Saisissez {command} dans Steam."; }
        });
        instructions.Children.Add(LiveryRow(launch, copy));
        instructions.Children.Add(new Expander { Header = "Afficher les identifiants depuis Steam", Content = manual });
        instructions.Children.Add(feedback);
        var help = new ToggleButton { Name = "Ams2SlotHelp", Content = "?" };
        AutomationProperties.SetName(help, "Comment obtenir l’identifiant d’une livrée AMS2");
        help.IsCheckedChanged += (_, _) => instructions.IsVisible = help.IsChecked == true;
        var location = LiveryLabel("");
        var status = LiveryLabel("");
        var observedId = new TextBox { Name = "Ams2ObservedId", Width = 136, MaxLength = 10, PlaceholderText = "Identifiant AMS2" };
        AutomationProperties.SetName(observedId, "Identifiant relevé en jeu");
        var observation = project.Ams2ObservedSlot;
        var initialRoot = preferredRoot ?? _ams2Root ?? profile.DetectRoot();
        string? slotRoot = null;
        var loading = false;

        body.Children.Add(LiveryRow(LiveryLabel("Slot de livrée AMS2"), help));
        var pictures = new List<Bitmap>();
        var gallery = new WrapPanel();
        owner.Closed += (_, _) => ClearGallery();
        body.Children.Add(gallery);
        body.Children.Add(slot);
        body.Children.Add(status);
        var capture = new Button { Content = "Importer ou coller une capture…" };
        capture.Click += async (_, _) =>
        {
            if (slotRoot is not { } root) return;
            try
            {
                if (await ShowAms2SelectorCapture(owner, root, car, project.VehicleClass))
                    LoadSlots(root, null);
            }
            catch (Exception error) when (IsTargetError(error)) { status.Text = error.Message; }
        };
        body.Children.Add(capture);
        var chooseRoot = LiveryButton("Choisir l’installation AMS2…", async () =>
        {
            if (await PickLiveryDirectory(owner, "Racine Steam d’Automobilista 2", slotRoot) is { } root)
                LoadSlots(root, (slot.SelectedItem as Ams2SlotCatalog.Slot)?.Id ?? project.Ams2Slot);
        });
        if (car.AcceptObservedSlots)
        {
            body.Children.Add(LiveryLabel("Identifiant relevé en jeu"));
            var confirm = LiveryButton("Confirmer l’identifiant relevé", () =>
            {
                if (slotRoot is not { } root || !int.TryParse(observedId.Text?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var value))
                {
                    status.Text = "Choisissez l’installation AMS2 et saisissez l’identifiant entier relevé en jeu.";
                    return;
                }
                try
                {
                    var verified = Ams2SlotCatalog.Observe(root, car, value);
                    Ams2GameLiveries.RecordManual(root, car, verified);
                    observation = verified;
                    LoadSlots(root, observation.Slot);
                }
                catch (Exception error) when (IsTargetError(error))
                { status.Text = error.Message; }
            });
            confirm.Name = "Ams2ConfirmSlot";
            body.Children.Add(LiveryRow(observedId, confirm));
        }
        body.Children.Add(instructions);
        body.Children.Add(location);
        body.Children.Add(chooseRoot);
        slot.SelectionChanged += (_, _) => { if (!loading) PublishSelection(); };
        Reset(project, initialRoot, draftNumber);
        if (numberChanged != null)
        {
            observedId.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBox.TextProperty) numberChanged(observedId.Text);
            };
            numberChanged(observedId.Text);
        }
        return current => Reset(current, _ams2Root ?? slotRoot ?? initialRoot,
            current.Ams2ObservedSlot?.Slot.ToString(CultureInfo.InvariantCulture) ?? observedId.Text);

        void Reset(LiveryProject current, string? root, string? entered)
        {
            project = current;
            observation = current.Ams2ObservedSlot;
            observedId.Text = entered ?? observation?.Slot.ToString(CultureInfo.InvariantCulture);
            LoadSlots(root, current.Ams2Slot);
        }

        void LoadSlots(string? root, int? selectedId)
        {
            loading = true;
            ClearGallery();
            slotRoot = null;
            slot.ItemsSource = new[] { noSlot };
            slot.SelectedIndex = 0;
            slot.IsEnabled = false;
            location.IsVisible = root != null;
            location.Text = root;
            if (root == null) status.Text = "Choisissez votre installation Steam pour sélectionner un slot.";
            else
            {
                try
                {
                    var directory = Ams2SlotCatalog.CheckInstallation(root, car).Directory;
                    var custom = Ams2Overrides.ReadCustomSlots(directory, car);
                    var rows = Ams2GameLiveries.VerifiedRows(root, car, observation, project.Ams2ObservedSlot);
                    var slots = car.AcceptObservedSlots
                        ? rows.Select(row => new Ams2SlotCatalog.Slot(row.Id, custom.GetValueOrDefault(row.Id)
                            ?? (row.SeenOverride == null ? row.Name : null) ?? "Identifiant vérifié")).ToArray()
                        : Ams2SlotCatalog.Read(root, car);
                    slotRoot = root;
                    slot.ItemsSource = new object[] { noSlot }.Concat(slots).ToArray();
                    slot.SelectedItem = slots.FirstOrDefault(item => item.Id == selectedId) is { } selected ? selected : noSlot;
                    slot.IsEnabled = slots.Count != 0;
                    foreach (var row in rows.Where(row => row.Thumbnail != null && row.SeenOverride == custom.GetValueOrDefault(row.Id)))
                    {
                        if (slots.FirstOrDefault(item => item.Id == row.Id) is not { } option) continue;
                        if (pictures.Count >= 48) break;
                        try
                        {
                            if (Ams2GameLiveries.ReadThumbnail(row) is not { } png) continue;
                            using var input = new MemoryStream(png, writable: false);
                            var picture = Bitmap.DecodeToWidth(input, 240);
                            pictures.Add(picture);
                            var choose = LiveryButton("", () => slot.SelectedItem = option);
                            choose.Content = new StackPanel { Children =
                            {
                                new Image { Source = picture, Width = 152, Height = 58 },
                                LiveryLabel($"ID {row.Id}")
                            } };
                            AutomationProperties.SetName(choose, option.ToString());
                            gallery.Children.Add(choose);
                        }
                        catch (Exception error) when (IsTargetError(error) || error is ArgumentException) { }
                    }
                    if (observation is { } saved && !slots.Any(item => item.Id == saved.Slot)) observedId.Text = null;
                    status.Text = selectedId is { } old && !slots.Any(item => item.Id == old)
                        ? $"Le slot enregistré ({old}) reste à vérifier pour ce build et cette voiture."
                        : slots.Count == 0 ? "Relevez un identifiant dans AMS2. Le bouton ? explique comment l’afficher." : "";
                }
                catch (Exception error) when (IsTargetError(error))
                { status.Text = error.Message; }
            }
            capture.IsEnabled = slotRoot != null;
            loading = false;
            PublishSelection();
        }

        void ClearGallery()
        {
            gallery.Children.Clear();
            foreach (var picture in pictures) picture.Dispose();
            pictures.Clear();
        }

        void PublishSelection()
        {
            var selected = (slot.SelectedItem as Ams2SlotCatalog.Slot)?.Id;
            Ams2SlotObservation? observed = null;
            if (car.AcceptObservedSlots && selected is { } id && slotRoot is { } root)
            {
                try
                {
                    observed = Ams2GameLiveries.SelectVerified(root, car, id, observation, project.Ams2ObservedSlot);
                    observation = observed;
                    observedId.Text = id.ToString(CultureInfo.InvariantCulture);
                    status.Text = "";
                }
                catch (Exception error) when (IsTargetError(error))
                {
                    status.Text = error.Message;
                    selected = null;
                }
            }
            changed(project.Ams2Slot == selected && project.Ams2ObservedSlot == observed ? project
                : project with { Ams2Slot = selected, Ams2ObservedSlot = observed }, slotRoot);
        }
    }
}
