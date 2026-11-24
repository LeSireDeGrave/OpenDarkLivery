// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using CSMath;
using OpenDarkLivery.Candidate.Core.Persistence;

namespace OpenDarkLivery.Candidate.Core;

public class DxfImportException(string message, Exception? inner = null, ImportDiagnosticKind kind = ImportDiagnosticKind.Invalid) : IOException(message, inner), IImportDiagnosticFailure
{
    public ImportDiagnosticKind DiagnosticKind { get; } = kind;
}
public sealed class DxfUnitsRequiredException() : DxfImportException("DXF sans unité déclarée ($INSUNITS). Choisissez explicitement les unités ; aucune échelle n'a été supposée.", kind: ImportDiagnosticKind.Unsupported);
public sealed record DxfImportReport(string Version, string Units, double MillimetersPerUnit,
    int Layers, IReadOnlyDictionary<string, int> Entities, int Imported, IReadOnlyList<string> Warnings);
public sealed record DxfImportResult(IDocument Document, DxfImportReport Report);

/// <summary>ACadSharp reads DXF; only native, self-contained ODG geometry leaves this adapter.</summary>
public sealed class DxfImporter : IImporter
{
    public string FormatName => "DXF";
    public string[] SupportedExtensions => new[] { ".dxf" };
    public bool CanImport(string path) => File.Exists(path) && DocumentFormatDetector.Detect(path).Format == DocumentFormat.Dxf;
    public IDocument Import(string path) => ImportWithReport(path).Document;
    public DxfImportResult ImportWithReport(string path, double? unitlessMillimetersPerUnit = null)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length == 0 || stream.Length > ProjectPersistenceLimits.MaxFileSizeBytes)
                throw new DxfImportException("DXF vide ou dépassant la limite de 50 Mio.", kind: stream.Length == 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
            var notes = new List<string>(); int noteCount = 0;
            var cad = DxfReader.Read(stream, (_, e) =>
            {
                if (e.Exception != null) throw new DxfImportException("DXF invalide : une ressource n'a pas pu être lue.", e.Exception);
                noteCount++; if (notes.Count < 100) notes.Add(e.Message);
            });
            var scale = UnitScale((int)cad.Header.InsUnits, unitlessMillimetersPerUnit);
            var warnings = new List<string>();
            if ((int)cad.Header.InsUnits == 0) warnings.Add($"DXF sans unité : facteur explicite {scale:G} mm/unité.");
            if (notes.Count > 0) warnings.Add($"ACadSharp signale {noteCount} avertissement(s) de lecture : {string.Join(" ; ", notes.Distinct().Take(3))}");
            var diagnostics = new HashSet<string>();
            var converter = new DxfGeometryConverter(scale, message => diagnostics.Add(message));
            var doc = new Document { Title = Path.GetFileNameWithoutExtension(path), Author = "Import DXF" };
            var defaultLayer = doc.ActiveLayer;
            var layers = new Dictionary<string, ILayer>(StringComparer.OrdinalIgnoreCase);
            if (cad.Layers.Count > ProjectPersistenceLimits.MaxLayers) throw new DxfImportException("Trop de calques DXF.", kind: ImportDiagnosticKind.Limit);
            foreach (var source in cad.Layers)
            {
                var rgb = ResolveColor(source.Color);
                var layer = new Layer(source.Name, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}")
                { IsVisible = source.IsOn && ((int)source.Flags & 1) == 0, IsLocked = ((int)source.Flags & 4) != 0 };
                layers.Add(source.Name, layer); doc.AddLayer(layer);
            }
            if (layers.Count > 0) doc.RemoveLayer(defaultLayer);
            var counts = new Dictionary<string, int>();
            var unsupported = new Dictionary<string, int>();
            int imported = 0, byBlock = 0;
            var expansion = new DxfBlockExpansion(scale, message => diagnostics.Add(message));
            foreach (var expanded in expansion.Expand(cad.Entities))
            {
                var entity = expanded.Entity;
                var kind = entity.ObjectName;
                counts[kind] = counts.GetValueOrDefault(kind) + 1;
                if (counts.Values.Sum() > ProjectPersistenceLimits.MaxTotalShapes) throw new DxfImportException("Trop d'entités DXF.", kind: ImportDiagnosticKind.Limit);
                converter.TransformScale = expanded.Transform.MaxScale;
                var shapes = converter.Convert(entity);
                if (shapes == null) { unsupported[kind] = unsupported.GetValueOrDefault(kind) + 1; continue; }
                var layer = layers.GetValueOrDefault(expanded.Layer.Name) ?? doc.ActiveLayer;
                var color = expanded.Color;
                if (color.IsByBlock) byBlock++;
                var rgb = ResolveColor(color);
                var weight = (int)expanded.LineWeight;
                var lineType = entity.LineType.Name;
                if (string.Equals(lineType, "ByLayer", StringComparison.OrdinalIgnoreCase)) lineType = expanded.Layer.LineType.Name;
                if (!string.Equals(lineType, "Continuous", StringComparison.OrdinalIgnoreCase)) diagnostics.Add($"Linetype {lineType} non restitué : trait continu ODG.");
                if (weight <= 0 && entity is not LwPolyline { ConstantWidth: > 0 }) diagnostics.Add("Épaisseur DXF par défaut/non définie : trait de présentation ODG de 0,1 mm.");
                if (entity is LwPolyline { ConstantWidth: > 0 }) diagnostics.Add("Largeur constante de polyligne convertie en trait ODG ; l'export restitue un lineweight nominal, pas ConstantWidth.");
                if (entity.Transparency.Value is < 0 or > 90) diagnostics.Add("Transparence héritée/non représentable : opacité ODG par défaut.");
                var width = entity is LwPolyline { ConstantWidth: > 0 } polyline ? polyline.ConstantWidth * scale : weight > 0 ? weight / 100d : .1;
                if (width < StrokeStyle.MinWidth || width > StrokeStyle.MaxWidth)
                    throw new DxfImportException("Largeur de polyligne DXF hors des limites natives ODG.", kind: ImportDiagnosticKind.Unsupported);
                foreach (var shape in shapes)
                {
                    shape.DocumentTransform = expanded.Transform;
                    shape.IsVisible = expanded.Visible;
                    if (shape is ITextShape) shape.VisualStyle.FillColor = rgb;
                    else
                    {
                        shape.VisualStyle.FillEnabled = false;
                        shape.VisualStyle.Stroke = new StrokeStyle { IsEnabled = true, Color = rgb, Width = width, Cap = StrokeCap.Butt };
                    }
                    if (entity.Transparency.Value is >= 0 and <= 90)
                        shape.VisualStyle.Opacity = 1 - entity.Transparency.Value / 100d;
                    layer.AddShape(shape);
                    if (layer.Shapes.Count > ProjectPersistenceLimits.MaxShapesPerLayer) throw new DxfImportException("Trop de formes DXF par calque.", kind: ImportDiagnosticKind.Limit);
                }
                imported++;
            }
            if (unsupported.Count > 0) warnings.Add("Import DXF partiel — entités non prises en charge : " + string.Join(", ", unsupported.Select(p => $"{p.Key} : {p.Value}")) + ".");
            warnings.AddRange(diagnostics.OrderBy(message => message, StringComparer.Ordinal));
            if (byBlock > 0) warnings.Add($"{byBlock} entité(s) ByBlock sans INSERT : couleur DXF par défaut ACI 7, affichée en noir sur fond clair.");
            if (notes.Any(note => note.Contains("CELLSTYLEMAP", StringComparison.Ordinal)))
                warnings.Add("CELLSTYLEMAP est un objet non graphique : il n'est pas converti en contour.");
            if (warnings.Count > 0)
                warnings.Insert(0, $"Géométrie : {imported}/{counts.Values.Sum()} entités graphiques lues converties en objets ODG natifs. " +
                    $"Facteur d'unité : {scale:G} mm/unité. " + (unsupported.Count == 0 ? "Aucun type d'entité lu n'a été ignoré." : "Import partiel, voir les types ignorés ci-dessous."));
            if (imported == 0 && cad.Entities.Count > 0) throw new DxfImportException("Aucune géométrie DXF exploitable.\n" + string.Join("\n", warnings), kind: ImportDiagnosticKind.Unsupported);
            var all = doc.Layers.SelectMany(l => l.Shapes).ToArray();
            if (all.Length > 0)
            {
                var bounds = all.Select(s => s.GetWorldBounds()).ToArray();
                // Preserve world origin, including negative coordinates; no automatic translation.
                doc.WidthMm = Math.Max(1, bounds.Max(b => b.MaxX) - Math.Min(0, bounds.Min(b => b.MinX)));
                doc.HeightMm = Math.Max(1, bounds.Max(b => b.MaxY) - Math.Min(0, bounds.Min(b => b.MinY)));
            }
            doc.ActiveLayerId = doc.Layers.FirstOrDefault(l => l.Shapes.Count > 0)?.Id ?? doc.Layers[0].Id;
            doc.ValidateDxfImport(); // Native persistence and size-budget validation, without writing a file.
            return new(doc, new(cad.Header.Version.ToString(), cad.Header.InsUnits.ToString(), scale, doc.Layers.Count, counts, imported, warnings));
        }
        catch (DxfImportException) { throw; }
        catch (Exception ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or OutOfMemoryException))
        { throw new DxfImportException(ImportDiagnostics.Read(ex).Message!, ex, ImportDiagnostics.Read(ex).Kind); }
    }

    internal static double UnitScale(int unit, double? explicitScale = null) => unit switch
    {
        0 when explicitScale is > 0 && double.IsFinite(explicitScale.Value) => explicitScale.Value,
        0 => throw new DxfUnitsRequiredException(),
        1 => 25.4, 2 => 304.8, 3 => 1609344, 4 => 1, 5 => 10, 6 => 1000, 7 => 1000000,
        8 => .0000254, 9 => .0254, 10 => 914.4, 11 => 1e-7, 12 => 1e-6, 13 => .001,
        14 => 100, 15 => 10000, 16 => 100000, 17 => 1e12, 18 => 149597870700000,
        19 => 9.4607304725808e18, 20 => 3.0856775814913673e19, 21 => 1200000d / 3937,
        22 => 100000d / 3937, 23 => 3600000d / 3937, 24 => 6336000000d / 3937,
        _ => throw new DxfImportException("Unité DXF inconnue ; aucune échelle n'a été supposée.", kind: ImportDiagnosticKind.Unsupported)
    };
    internal static VectorColor ResolveColor(ACadSharp.Color color)
    {
        if (color.IsByBlock || color.IsByLayer || color.Index == 7) return VectorColor.Black;
        var rgb = color.GetRgb(); return new(rgb[0], rgb[1], rgb[2]);
    }
}
