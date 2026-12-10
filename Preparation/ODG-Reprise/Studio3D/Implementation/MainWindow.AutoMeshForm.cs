// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<AutoMeshFormProfile?> EditAutoMeshForm(Window owner, AutoMeshFormProfile initial)
    {
        var dialog = LiveryDialog("Structure automobile et cotes", out var body);
        var families = Enum.GetValues<AutoMeshBodyFamily>();
        var family = new ComboBox
        {
            ItemsSource = families.Select(AutoMeshFormProfile.Name).ToArray(),
            SelectedIndex = Array.IndexOf(families, initial.Family)
        };
        var hub = new CheckBox { Content = "Les repères désignent les centres visibles à l’extérieur des roues", IsChecked = initial.MarksOnOuterHub };
        var heightLimit = new CheckBox { Content = "Limiter l’enveloppe non peinte à la hauteur documentée", IsChecked = initial.ConstrainHeight };
        var inputs = new List<(AutoMeshFormDimension Key, TextBox Value, TextBox Source, CheckBox Estimated)>();
        var message = LiveryLabel("");
        var import = LiveryButton("Ouvrir un profil JSON…", async () =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Profil automobile du même véhicule et du même gabarit",
                FileTypeFilter = [new("Profil automobile JSON") { Patterns = ["*.json"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            try { Load(AutoMeshFormProfile.Read(path, initial.Atlas)); }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        });
        var export = LiveryButton("Enregistrer le profil JSON…", async () =>
        {
            try
            {
                var profile = Read();
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Enregistrer le profil automobile", SuggestedFileName = "profil-automobile.json",
                    FileTypeChoices = [new("Profil automobile JSON") { Patterns = ["*.json"] }]
                });
                if (file?.TryGetLocalPath() is { } path) LiveryDelivery.Write(path, profile.Encode());
            }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        });
        body.Children.Add(LiveryLabel("Renseignez les cotes connues en mètres et les angles en degrés. Une cote vide reste inconnue."));
        body.Children.Add(LiveryRow(family, hub));
        body.Children.Add(heightLimit);
        body.Children.Add(LiveryRow(import, export, LiveryButton("Exporter la structure de famille…", async () =>
        {
            try
            {
                var profile = Read();
                var structure = AutoMeshFormStructure.Build(profile);
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "Base de famille estimée, sans atlas simulateur",
                    SuggestedFileName = "structure-automobile.glb",
                    FileTypeChoices = [new("GLB") { Patterns = ["*.glb"] }]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(structure.Parts, compact: true));
                LiveryDelivery.Write(Path.ChangeExtension(path, ".cotes.json"), (profile with { Measures = structure.Cotes }).Encode());
                message.Text = "Structure estimée et sources des cotes exportées.";
            }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        })));
        foreach (var key in Enum.GetValues<AutoMeshFormDimension>())
        {
            var value = new TextBox { Width = 90, PlaceholderText = key == AutoMeshFormDimension.WindscreenAngle ? "degrés" : "m" };
            var source = new TextBox { MinWidth = 250, PlaceholderText = "Source ou méthode de mesure" };
            var estimated = new CheckBox { Content = "Estimée" };
            var label = LiveryLabel(DimensionName(key));
            label.Width = 210;
            inputs.Add((key, value, source, estimated));
            body.Children.Add(LiveryRow(label, value, source, estimated));
        }
        body.Children.Add(message);
        body.Children.Add(LiveryRow(LiveryButton("Appliquer à la session", () =>
        {
            try { dialog.Close(Read()); }
            catch (Exception error) { message.Text = error.GetBaseException().Message; }
        }), LiveryButton("Annuler", () => dialog.Close())));
        Load(initial);
        return await dialog.ShowDialog<AutoMeshFormProfile?>(owner);

        void Load(AutoMeshFormProfile profile)
        {
            family.SelectedIndex = Array.IndexOf(families, profile.Family);
            hub.IsChecked = profile.MarksOnOuterHub;
            heightLimit.IsChecked = profile.ConstrainHeight;
            foreach (var (key, value, source, estimated) in inputs)
            {
                var measure = profile.Measure(key);
                value.Text = measure?.Value.ToString(CultureInfo.CurrentCulture) ?? "";
                source.Text = measure?.Source ?? "";
                estimated.IsChecked = measure?.Estimated == true;
            }
            message.Text = "";
        }

        AutoMeshFormProfile Read()
        {
            var measures = new List<AutoMeshFormMeasure>();
            foreach (var (key, value, source, estimated) in inputs)
            {
                if (string.IsNullOrWhiteSpace(value.Text)) continue;
                if ((!float.TryParse(value.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number)
                    && !float.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                    || string.IsNullOrWhiteSpace(source.Text))
                    throw new InvalidDataException($"Vérifiez la valeur et la source de « {DimensionName(key)} ».");
                measures.Add(new(key, number, source.Text.Trim(), estimated.IsChecked == true));
            }
            var profile = initial with { Family = families[family.SelectedIndex], Measures = measures.ToArray(),
                MarksOnOuterHub = hub.IsChecked == true, ConstrainHeight = heightLimit.IsChecked == true };
            profile.Validate(initial.Atlas);
            return profile;
        }

        static string DimensionName(AutoMeshFormDimension key) => key switch
        {
            AutoMeshFormDimension.Length => "Longueur",
            AutoMeshFormDimension.Width => "Largeur",
            AutoMeshFormDimension.Height => "Hauteur",
            AutoMeshFormDimension.Wheelbase => "Empattement",
            AutoMeshFormDimension.FrontTrack => "Voie avant",
            AutoMeshFormDimension.RearTrack => "Voie arrière",
            AutoMeshFormDimension.FrontOverhang => "Porte-à-faux avant",
            AutoMeshFormDimension.RearOverhang => "Porte-à-faux arrière",
            AutoMeshFormDimension.RoofHeight => "Hauteur du pavillon",
            AutoMeshFormDimension.RoofOffset => "Position du pavillon (Z depuis le milieu des essieux)",
            AutoMeshFormDimension.WindscreenAngle => "Pare-brise (angle depuis l’horizontale)",
            AutoMeshFormDimension.FrontFenderWidth => "Largeur aux ailes avant",
            AutoMeshFormDimension.RearFenderWidth => "Largeur aux ailes arrière",
            AutoMeshFormDimension.FrontTyreDiameter => "Diamètre des pneus avant",
            AutoMeshFormDimension.RearTyreDiameter => "Diamètre des pneus arrière",
            AutoMeshFormDimension.FrontTyreWidth => "Largeur des pneus avant",
            AutoMeshFormDimension.RearTyreWidth => "Largeur des pneus arrière",
            AutoMeshFormDimension.FrontRimDiameter => "Diamètre des jantes avant",
            _ => "Diamètre des jantes arrière"
        };
    }
}
