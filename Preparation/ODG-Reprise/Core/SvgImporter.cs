/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiee par la Free Software Foundation, version 3 ou
 * (a votre choix) toute version ulterieure.
 * 
 * Ce programme est distribue dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans meme la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION A UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de details.
 * 
 * Vous avez du recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Core;

public sealed class SvgImporter : IImporter
{
    private readonly IGeometryService _geometry;
    public System.Collections.Generic.IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public SvgImporter(IGeometryService geometry)
    {
        _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
    }

    public string FormatName => "SVG";
    public string[] SupportedExtensions => new[] { ".svg" };

    public bool CanImport(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
            return false;

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext == ".svg";
    }

    public IDocument Import(string filePath) => Import(filePath, default);

    internal IDocument Import(string filePath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Warnings = Array.Empty<string>();
        if (string.IsNullOrEmpty(filePath))
            throw new ArgumentException("Le chemin ne peut pas etre vide", nameof(filePath));
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Fichier introuvable : {filePath}");
        if (new FileInfo(filePath).Length > Persistence.ProjectPersistenceLimits.MaxFileSizeBytes)
            throw SvgImportDiagnostics.ForUser(new SvgLimitException("SVG trop volumineux pour le document ODG."));

        try
        {
            var content = File.ReadAllText(filePath);
            var xml = SvgXml.Load(content, token);
            var root = xml.DocumentElement ?? throw new InvalidDataException("Racine SVG manquante.");
            if (root.LocalName != "svg" || root.NamespaceURI is not ("" or "http://www.w3.org/2000/svg"))
                throw new InvalidDataException("Racine SVG invalide.");
            SvgParser.ValidateGraphics(root, token);
            SvgParser.ValidateImageBudget(root);
            content = xml.OuterXml; // The downstream parser never receives a DTD or external entities.
            var doc = new Document();
            doc.Title = Path.GetFileNameWithoutExtension(filePath);
            doc.Author = "Importe depuis SVG";

            doc.Clear();
            var geometryBudget = new SvgParser.SvgGeometryBudget(token);
            doc.PageBounds = SvgParser.ReadPageBounds(root);
            const string inkscape = "http://www.inkscape.org/namespaces/inkscape";
            const string odg = "https://opendarkgrave.org/namespaces/odg";
            var layerElements = root.ChildNodes.OfType<XmlElement>()
                .Where(element => element.LocalName == "g" && element.GetAttribute("groupmode", inkscape) == "layer").ToArray();
            if (layerElements.Length == 0)
            {
                var layer = new Layer("SVG Import", "#D89B3C"); doc.AddLayer(layer);
                foreach (var shape in SvgParser.ParseHierarchy(content, _geometry, geometryBudget, token)) layer.AddShape(shape);
            }
            else
            {
                var ordinary = root.ChildNodes.OfType<XmlElement>()
                    .Where(element => !layerElements.Contains(element) && element.LocalName is not ("defs" or "metadata" or "namedview")).ToArray();
                if (ordinary.Length > 0)
                {
                    var rootLayer = new Layer("SVG racine", "#D89B3C"); doc.AddLayer(rootLayer);
                    foreach (var shape in SvgParser.ParseHierarchy(Wrap(root, ordinary), _geometry, geometryBudget, token)) rootLayer.AddShape(shape);
                }
                foreach (var element in layerElements)
                {
                    var name = element.GetAttribute("label", inkscape);
                    if (string.IsNullOrWhiteSpace(name)) name = element.GetAttribute("id");
                    var color = element.GetAttribute("color", odg);
                    var layer = new Layer(string.IsNullOrWhiteSpace(name) ? "Calque SVG" : name,
                        string.IsNullOrWhiteSpace(color) ? "#D89B3C" : color)
                    {
                        IsVisible = !IsHidden(element),
                        IsLocked = bool.TryParse(element.GetAttribute("locked", odg), out var locked) && locked,
                        
                    };
                    doc.AddLayer(layer);
                    var fragment = Wrap(root, element);
                    var parsed = SvgParser.ParseHierarchy(fragment, _geometry, geometryBudget, token);
                    var layerGroup = parsed.OfType<IGroupShape>().FirstOrDefault();
                    foreach (var shape in layerGroup?.Children ?? parsed) layer.AddShape(shape);
                }
            }
            token.ThrowIfCancellationRequested();
            Warnings = doc.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Leaves).OfType<ITextShape>()
                .Where(t => !t.IsFontAvailable).Select(t => $"Police SVG absente : {t.FontFamilyName}. Rendu de secours : {t.RenderedFontFamilyName} ; police demandée conservée.")
                .Distinct().ToArray();
            return doc;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // Expected per-file failures are returned to the UI/provider, not
            // printed independently by every thumbnail/selection request.
            token.ThrowIfCancellationRequested();
            throw SvgImportDiagnostics.ForUser(ex);
        }
    }

    private static bool IsHidden(XmlElement element) =>
        string.Equals(element.GetAttribute("display"), "none", StringComparison.OrdinalIgnoreCase) ||
        element.GetAttribute("style").Split(';').Any(item => item.Trim().Equals("display:none", StringComparison.OrdinalIgnoreCase));

    private static string Wrap(XmlElement root, XmlElement child) =>
        Wrap(root, new[] { child });

    private static string Wrap(XmlElement root, System.Collections.Generic.IEnumerable<XmlElement> children) =>
        WrapElements(root, children);

    private static string WrapElements(XmlElement root, System.Collections.Generic.IEnumerable<XmlElement> children)
    {
        var copy = (XmlElement)root.CloneNode(false);
        foreach (var definition in root.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "defs")) copy.AppendChild(definition.CloneNode(true));
        foreach (var child in children) copy.AppendChild(child.CloneNode(true));
        return copy.OuterXml;
    }
}
