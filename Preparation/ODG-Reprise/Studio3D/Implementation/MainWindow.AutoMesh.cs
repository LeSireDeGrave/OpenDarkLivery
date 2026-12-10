// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private bool _autoMeshBusy;

    internal async Task<AutoMeshBuild?> GenerateAutoMeshAsync(Document document, LiveryProject project, AutoMeshProfile profile,
        AutoMeshMultiViewInput? multiView = null, string? referenceFolder = null)
    {
        if (_autoMeshBusy || !AutoMesh.Supports(project) || !ReferenceEquals(document.Livery, project)) return null;
        if (LiveryTextures.ArtworkGuide(document, project) is not { } guide)
            throw new InvalidDataException("Le calque du filaire Porsche doit être présent et aligné.");
        var mask = AutoMesh.ReadMask(document, project);
        var embedded = document.EmbeddedUvProfile;
        var key = UvProfileKey.For(project, (project.Width, project.Height));
        _autoMeshBusy = true;
        try
        {
            var result = await Task.Run(() =>
            {
                var location = WorkshopUvProfile.LibraryPath(CandidatePaths.DataDirectory, key);
                WorkshopUvProfile? selected = null;
                if (embedded != null)
                {
                    using var stream = new MemoryStream(embedded.Bytes, writable: false);
                    selected = WorkshopUvProfile.Read(stream, key, decode: false);
                }
                else if (File.Exists(location)) selected = WorkshopUvProfile.Read(location, key);
                return AutoMesh.Generate(guide, mask, profile, selected, multiView, referenceFolder);
            });
            if (!ReferenceEquals(document.Livery, project)) return null;
            await Task.Run(() =>
            {
                var path = VehicleUvAdaptation.StoreGlb(result.Glb);
                var source = StudioModel.Read(path);
                var mesh = source.Mesh(0, 0);
                if (!mesh.HasActiveUvs) throw new InvalidDataException("AutoMesh n’a trouvé aucune surface de carrosserie peignable.");
                var model = new LiveryModel(Path.GetFileName(path), mesh.Sha256, true, 0, 0, AutoMesh: result.Profile,
                    AutoMeshComparison: result.MultiView);
                var provenance = WorkshopAsset.Read(path, AutoMeshDescription(result.Profile.Fidelity));
                _workshopCatalog.SavePreparedModel(project with { Model = model }, source.Package(), provenance);
            });
            if (!ReferenceEquals(document.Livery, project)) return null;
            return await TryUsePreparedVehicleModel(document, project, openMixed: true, replaceExisting: true) ? result : null;
        }
        finally { _autoMeshBusy = false; }
    }

    private async Task RunAutoMeshAsync(Document document, LiveryProject project, AutoMeshProfile profile)
    {
        try { await GenerateAutoMeshAsync(document, project, profile); }
        catch (Exception error) { await OdlMessage("Génération AutoMesh", error.GetBaseException().Message); }
    }

    private static string AutoMeshDescription(AutoMeshFidelity fidelity) => fidelity switch
    {
        AutoMeshFidelity.ReferenceRefined => "AutoMesh · volumes affinés par références",
        AutoMeshFidelity.VerifiedUv => "AutoMesh · correspondances UV vérifiées",
        AutoMeshFidelity.MultiView => "AutoMesh · silhouettes multivues · UV à vérifier",
        _ => "AutoMesh · géométrie et affectations UV paramétriques"
    };

    private async Task ReconstructAutoMeshAsync(Document document, LiveryProject project)
    {
        try
        {
            if (await PickAutoMeshReferencesAsync() is not { } path) return;
            var input = await Task.Run(() => ReadAutoMeshReferences(path));
            if (await GenerateAutoMeshAsync(document, project, project.Model?.AutoMesh ?? AutoMesh.Porsche,
                    input, Path.GetDirectoryName(path)) is { MultiView: { } report })
                await ShowAutoMeshComparisonAsync(report);
        }
        catch (Exception error) { await OdlMessage("Reconstruction multivue", error.GetBaseException().Message); }
    }

    private async Task ExportAutoMeshEnvelopeAsync(LiveryProject project)
    {
        try
        {
            if (await PickAutoMeshReferencesAsync() is not { } path) return;
            var bytes = await Task.Run(() =>
            {
                var input = ReadAutoMeshReferences(path);
                var mesh = AutoMeshMultiView.Reconstruct(input, Path.GetDirectoryName(path)!, project.GuideHash);
                return StudioModel.WriteAutoMesh([mesh]);
            });
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Exporter l’enveloppe multivue",
                SuggestedFileName = "Enveloppe-AutoMesh.glb",
                DefaultExtension = "glb",
                FileTypeChoices = [new("Scène glTF binaire") { Patterns = ["*.glb"] }]
            });
            if (file?.TryGetLocalPath() is { } output) await File.WriteAllBytesAsync(output, bytes);
        }
        catch (Exception error) { await OdlMessage("Enveloppe multivue", error.GetBaseException().Message); }
    }

    private Task<string?> PickAutoMeshReferencesAsync() =>
        PickWorkshopFile("Profil de reconstruction multivue", new FilePickerFileType("Profil AutoMesh multivue")
        { Patterns = ["*.json"] });

    private static AutoMeshMultiViewInput ReadAutoMeshReferences(string path)
    {
        using var stream = File.OpenRead(path);
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return JsonSerializer.Deserialize<AutoMeshMultiViewInput>(stream, options)
            ?? throw new InvalidDataException("Profil multivue vide.");
    }

    private Task ShowAutoMeshComparisonAsync(AutoMeshMultiViewReport report) =>
        OdlMessage("Comparaison des silhouettes",
            report.Provenance + "\n\n" + string.Join("\n", System.Linq.Enumerable.Select(report.Views, view =>
                $"{view.View} ({(view.Holdout ? "contrôle" : "ajustement")}) · {view.InitialIoU:P1} → {view.RefinedIoU:P1}")));

    private async Task RefineAutoMeshAsync(Document document, LiveryProject project)
    {
        try
        {
            if (await PickWorkshopFile("Observations et caméras calibrées", new FilePickerFileType("Calibration AutoMesh")
                { Patterns = ["*.json"] }) is not { } path) return;
            var fit = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                var references = JsonSerializer.Deserialize<AutoMeshReferences>(stream,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidDataException("Fichier de calibration vide.");
                return AutoMeshCalibration.Fit(references, project.GuideHash, project.Model?.AutoMesh ?? AutoMesh.Porsche);
            });
            if (!await ConfirmAsync("Contrôler l’affinement du pavillon",
                $"Hauteur triangulée : {fit.Profile.RoofHeight:F3} m. Écart de reprojection maximal : {fit.LargestPixelError:F2} px.",
                "Appliquer au modèle", 270)) return;
            await RunAutoMeshAsync(document, project, fit.Profile);
        }
        catch (Exception error) { await OdlMessage("Calibration AutoMesh", error.GetBaseException().Message); }
    }

    private async Task ExportAutoMeshCalibrationAsync(LiveryProject project)
    {
        try
        {
            if (await PickLiveryDirectory("Dossier séparé pour la mire UV AutoMesh") is not { } folder) return;
            var path = await Task.Run(() =>
            {
                var files = AutoMeshCalibration.Target(project);
                var exported = LiveryDelivery.Export(folder, files);
                LiveryDelivery.VerifyExport(exported, files);
                return exported;
            });
            await OdlMessage("Mire UV exportée", path);
        }
        catch (Exception error) { await OdlMessage("Mire UV AutoMesh", error.GetBaseException().Message); }
    }
}
