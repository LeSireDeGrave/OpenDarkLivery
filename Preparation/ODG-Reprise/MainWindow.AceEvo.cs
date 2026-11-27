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
    private static ComboBox EvoGaragePicker(Panel body, string? vehicle, Guid? selected, out AceEvoGarage.SavedCar[] cars)
    {
        var root = AceEvoGarage.DetectRoot();
        cars = [];
        var hint = "";
        try
        {
            if (root != null)
                cars = AceEvoGarage.Read(root).Where(car => vehicle == null
                    || AceEvoGarage.NativeId(vehicle) == car.Model && !car.KnownIncompatible).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { hint = error.Message; }
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Choisir une voiture sauvegardée",
            ItemsSource = cars,
            SelectedItem = cars.FirstOrDefault(car => car.Id == selected),
            IsVisible = cars.Length != 0
        };
        body.Children.Add(picker);
        body.Children.Add(LiveryLabel(cars.Length == 0 ? (hint.Length == 0 ? AceEvoGarage.SaveHelp : hint)
            : "Sélectionnez la sauvegarde de la finition standard ou de la livrée unie de course."));
        return picker;
    }

    private async Task TransferAceEvo(Document document, LiveryProject project, byte[]? paint,
        IReadOnlyDictionary<string, byte[]>? materials, bool restore)
    {
        if (project.AceEvo is not { CarGuid: { } id } target || AceEvoGarage.DetectRoot() is not { } root)
            throw new IOException("Sélectionnez une voiture sauvegardée dans Options du jeu.");
        var title = document.Title;
        var expected = await RunLiveryIo(() => AceEvoDelivery.Inspect(root, document.OdlId, title, id));
        if (restore)
        {
            if (expected.Files == null) throw new IOException("Cette livrée ne possède pas d’installation ODL à restaurer.");
            var backup = await PickLiveryDirectory("Dossier de la version précédente (ACE/ODL-LiveryBackups)");
            if (backup == null) return;
            var snapshot = await RunLiveryIo(() => AceEvoDelivery.InspectBackup(root, expected, backup));
            if (!await ConfirmAsync("Restaurer la livrée AC EVO", $"{expected.Destination}\n\nLa version actuelle sera sauvegardée. Fermez AC EVO.",
                    "Sauvegarder et restaurer", 330)) return;
            var recovery = await RunLiveryIo(() => AceEvoDelivery.Restore(root, title, expected, backup, snapshot));
            await ShowMessage("Livrée restaurée", $"Version remplacée conservée dans {recovery}.\n\nRedémarrez AC EVO.");
            return;
        }
        if (paint == null || !ReferenceEquals(document.Livery, project)) return;
        var existing = expected.Files != null;
        var message = existing ? "La version installée et ses fichiers générés par le jeu seront sauvegardés."
            : "ODL créera un nouveau dossier pour cette voiture sans remplacer de fichiers existants.";
        if (!await ConfirmAsync("Installer la livrée AC EVO", $"{expected.Destination}\n\n{message}\nFermez AC EVO.",
                existing ? "Sauvegarder et remplacer" : "Installer", 330)) return;
        var result = await RunLiveryIo(() => AceEvoDelivery.Install(root, title, expected, target,
            AceEvoTextures.Encode(project, paint, materials)));
        await ShowMessage("Livrée installée", expected.Destination + (result == null ? "" : $"\nSauvegarde · {result}")
            + "\n\nRedémarrez AC EVO et sélectionnez la livrée dans la personnalisation de cette voiture.");
    }
}
