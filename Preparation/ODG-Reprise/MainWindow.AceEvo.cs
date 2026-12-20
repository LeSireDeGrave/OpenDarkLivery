// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    internal string? EvoGarageRootForTests { get; set; }
    private string? EvoGarageRoot() => EvoGarageRootForTests ?? AceEvoGarage.DetectRoot();

    private ComboBox EvoGaragePicker(Panel body, string? vehicle, Guid? selected, out AceEvoGarage.SavedCar[] cars)
    {
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Choisir une voiture sauvegardée"
        };
        var description = LiveryLabel("");
        body.Children.Add(picker);
        body.Children.Add(description);
        body.Children.Add(LiveryButton("Actualiser le garage", () => Refresh((picker.SelectedItem as AceEvoGarage.SavedCar)?.Id)));
        cars = Refresh(selected);
        picker.SelectionChanged += (_, _) => ShowStatus();
        return picker;

        AceEvoGarage.SavedCar[] Refresh(Guid? keep)
        {
            AceEvoGarage.SavedCar[] found;
            try
            {
                found = EvoGarageRoot() is { } root ? AceEvoGarage.Read(root)
                    .Where(car => vehicle == null || AceEvoGarage.NativeId(vehicle) == car.Model).ToArray() : [];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                picker.ItemsSource = null;
                description.Text = error.Message;
                return [];
            }
            picker.ItemsSource = found;
            picker.IsVisible = found.Length != 0;
            picker.SelectedItem = found.FirstOrDefault(car => car.Id == keep);
            ShowStatus();
            return found;
        }

        void ShowStatus()
        {
            description.Text = picker.SelectedItem is AceEvoGarage.SavedCar car
                ? AceEvoGarage.CompatibilityLabel(car.Status) + (car.CanAssociate
                    ? "\nAssociez le gabarit Kunos de ce modèle. Le rendu dans le jeu reste à vérifier."
                    : "\n" + AceEvoGarage.SaveHelp)
                : AceEvoGarage.SaveHelp;
        }
    }

    private async Task TransferAceEvo(Document document, LiveryProject project, byte[]? paint,
        IReadOnlyDictionary<string, byte[]>? materials, bool restore, string? key)
    {
        if (project.AceEvo is not { CarGuid: { } id } target || EvoGarageRoot() is not { } root)
            throw new IOException("Sélectionnez une voiture sauvegardée dans Options du jeu.");
        var title = document.LiveryName;
        var source = document.Livery;
        var expected = await RunLiveryIo(() => AceEvoDelivery.Inspect(root, document.OdlId, title, id));
        if (restore)
        {
            if (expected.Files == null) throw new IOException("Cette livrée ne possède pas d’installation ODL à restaurer.");
            var backups = await RunLiveryIo(() => AceEvoDelivery.BackupPaths(root, expected));
            if (backups.Length == 0) throw new IOException("Aucune version précédente de cette livrée n’est disponible.");
            var dialog = LiveryDialog("Versions de la livrée AC EVO", out var body);
            var entries = backups.Select(path => new EvoBackup(path, Directory.GetCreationTime(path))).ToArray();
            var picker = new ComboBox { ItemsSource = entries, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            body.Children.Add(picker);
            body.Children.Add(LiveryRow(WorkshopButton("Choisir cette version", () => dialog.Close(picker.SelectedItem), true),
                LiveryButton("Annuler", () => dialog.Close())));
            if (await dialog.ShowDialog<EvoBackup?>(this) is not { Path: var backup }) return;
            var snapshot = await RunLiveryIo(() => AceEvoDelivery.InspectBackup(root, expected, backup));
            if (!await ConfirmAsync("Restaurer la livrée AC EVO", $"{expected.Destination}\n\nLa version actuelle sera sauvegardée. Fermez AC EVO.",
                    "Sauvegarder et restaurer", 330) || !ReferenceEquals(document.Livery, source)) return;
            var recovery = await RunLiveryIo(() => AceEvoDelivery.Restore(root, title, expected, backup, snapshot));
            await ShowMessage("Livrée restaurée", $"Version remplacée conservée dans {recovery}.\n\nRedémarrez AC EVO."
                + UpdateGuideEvidence(document, key, log => log with { Installation = null, Observation = null }));
            return;
        }
        if (paint == null || !ReferenceEquals(document.Livery, source)) return;
        var files = await RunLiveryIo(() => AceEvoTextures.Encode(project, paint, materials));
        await CheckInstallationInSandbox(document, project, LiveryGames.Get(project), root, expected.Destination, files, key);
        if (!ReferenceEquals(document.Livery, source)) return;
        const string withdrawal = "Pour retirer cette première installation, déplacez uniquement ce dossier hors d’ExternalLiveries, jeu fermé.";
        var restoration = expected.Files != null
            ? "La version précédente, caches compris, sera conservée dans ODL-LiveryBackups. Utilisez Restaurer une version."
            : withdrawal;
        if (!await ConfirmGuideInstall(project, expected.Destination, files.Keys.Append(AceEvoDelivery.OwnerFile), expected.Files,
            $"SavedCar · {id:D}\nFermez AC EVO avant l’installation.", restoration)
            || !ReferenceEquals(document.Livery, source)) return;
        var result = await RunLiveryIo(() => AceEvoDelivery.Install(root, title, expected, target, files));
        await CompleteGuideInstall(document, project, key, $"{expected.Destination}\nSavedCar · {id:D}\n"
            + (result == null ? withdrawal : $"Sauvegarde · {result}"));
    }

    private sealed record EvoBackup(string Path, DateTime Created)
    {
        public override string ToString() => $"Version sauvegardée le {Created:g} · {System.IO.Path.GetFileName(Path)[^8..]}";
    }
}
