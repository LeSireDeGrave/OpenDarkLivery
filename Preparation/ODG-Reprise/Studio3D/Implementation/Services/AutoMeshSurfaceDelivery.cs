// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

internal enum AutoMeshSurfaceMode { PoissonHybrid, DelaunayHybrid, PoissonTransfer, UvPanels, Reference005, Adaptive007, Raster007, PivotHybrid, Hybrid008, Panels009, PanelsAndSurfaces010, VehicleForm011, VehicleForm012, Parametric014, Cleanup015, Windscreen016, Glazing017 }

internal static class AutoMeshSurfaceDelivery
{
    private static readonly JsonSerializerOptions ReportFormat = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static async Task<(string Path, string Message)> Build(AutoMeshSurfaceMode mode, string output,
        string? executable, string? stereoExecutable, bool computeStereo, string? depth, DenseFit fit,
        DenseCapture[] captures, IReadOnlyDictionary<string, DenseCamera> cameras, IProgress<string> progress, CancellationToken token)
    {
        progress.Report("Vectorisation des panneaux UV observés");
        var panels = AutoMeshUvPanels.Build(fit, token);
        LiveryDelivery.Write(Path.Combine(output, "contours-uv.svg"), Encoding.UTF8.GetBytes(panels.SvgWire));
        Save("panneaux.json", panels.Report);
        var parts = panels.Parts;
        var provenance = panels.Provenance;
        var surface = fit.Surface;
        var hasSurface = false;
        var note = $"Panneaux UV · {panels.Report.Contours:N0} contours, {panels.Report.ClosedGaps:N0} lacunes interpolées.";
        if (mode != AutoMeshSurfaceMode.UvPanels)
        {
            try
            {
                if (executable == null) throw new InvalidDataException("Aucun exécutable COLMAP de fusion et de maillage.");
                if (depth == null && computeStereo && stereoExecutable != null)
                    depth = await AutoMeshColmapStereo.Compute(stereoExecutable, Path.Combine(output, "colmap-mvs"), fit, fit.Surface,
                        captures, cameras, progress, token);
                if (depth == null) throw new InvalidDataException("Importez des cartes de profondeur et de normales calibrées ou calculez la stéréo.");
                var pivot = mode == AutoMeshSurfaceMode.PivotHybrid;
                var python = pivot ? Environment.GetEnvironmentVariable("ODL_AUTOMESH_OPEN3D_PYTHON") : null;
                var script = pivot ? Path.Combine(AppContext.BaseDirectory, "tools", "automesh_surface_tools.py") : null;
                if (pivot && (string.IsNullOrWhiteSpace(python) || !File.Exists(script)))
                    throw new InvalidDataException("Ball Pivoting requiert un interpréteur Open3D configuré avec ODL_AUTOMESH_OPEN3D_PYTHON.");
                var reconstruction = await AutoMeshSurfaceReconstruction.Compute(executable, Path.Combine(output, "surfaces"), depth,
                    fit, captures, cameras, false, python, script, progress, token, preferDelaunay: mode == AutoMeshSurfaceMode.DelaunayHybrid,
                    preferPivot: pivot);
                var stage = reconstruction.Meshes.Single();
                surface = AutoMeshPly.Read(stage.Path, token).Surface(stage.Method, fit.Frame);
                if (mode == AutoMeshSurfaceMode.PoissonTransfer)
                {
                    var transferred = AutoMeshSurfaceTransfer.Transfer(surface, fit, token);
                    Save("transfert-uv.json", transferred.Transfer);
                    if (transferred.Transfer.TransferredTriangles == 0)
                        throw new InvalidDataException("Aucun triangle Poisson ne satisfait les contrôles du transfert UV.");
                    parts = transferred.Parts;
                    provenance = transferred.Provenance;
                    note = $"{stage.Method} · {transferred.Transfer.TransferredTriangles:N0} triangles avec UV transférés.";
                }
                else
                {
                    var combined = AutoMeshSurfaceTransfer.Compose(surface, fit, captures, cameras, token);
                    parts = combined.Parts;
                    provenance = combined.Report.Surfaces;
                    Save("raccords.json", combined.Report);
                    note = $"{stage.Method} · {combined.Report.ObservedTriangles:N0} triangles UV observés et {combined.Report.ReconstructedTriangles:N0} de raccord.";
                }
                Save("etapes-surfaces.json", reconstruction);
                hasSurface = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.ComponentModel.Win32Exception)
            {
                note += "\nRepli sur les panneaux UV · " + ex.GetBaseException().Message;
            }
        }
        try
        {
            progress.Report("Évaluation des angles de capture complémentaires");
            var basis = hasSurface ? "Surface reconstruite" : "Panneaux observés";
            if (!hasSurface)
            {
                try
                {
                    surface = AutoMeshPerspectiveHull.Reconstruct(fit, captures, cameras, .04f, token).Surface;
                    basis = "Enveloppe des silhouettes";
                }
                catch (InvalidDataException) { }
            }
            var coverage = AutoMeshAcquisitionMap.Build(surface, fit, depth, captures, cameras, token);
            Save("acquisition.json", new { Basis = basis, coverage.InsufficientArea, coverage.Directions, coverage.DepthViews });
            if (coverage.Visualization.Length > 0)
                LiveryDelivery.Write(Path.Combine(output, "carte-acquisition.glb"), StudioModel.WriteAutoMesh(coverage.Visualization,
                    provenance: new Dictionary<string, AutoMeshSurfaceInfo>()));
            if (coverage.Directions.FirstOrDefault() is { } direction)
                note += $"\nVue proposée · azimut {direction.Azimuth}°, élévation {direction.Elevation}° · {string.Join(", ", direction.Regions)}. Carte · carte-acquisition.glb.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            note += "\nCarte d’acquisition indisponible · " + ex.GetBaseException().Message;
        }
        var path = Path.Combine(output, "vehicule-surfaces.glb");
        LiveryDelivery.Write(path, StudioModel.WriteAutoMesh(parts, provenance: provenance));
        return (path, note);

        void Save<T>(string file, T value) => LiveryDelivery.Write(Path.Combine(output, file),
            JsonSerializer.SerializeToUtf8Bytes(value, ReportFormat));
    }
}
