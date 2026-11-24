// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;

namespace OpenDarkLivery.Candidate.Core;

public sealed class LightBurnImportException(string message, Exception? inner = null, ImportDiagnosticKind kind = ImportDiagnosticKind.Invalid) : IOException(message, inner), IImportDiagnosticFailure
{
    public ImportDiagnosticKind DiagnosticKind { get; } = kind;
}

/// <summary>Detached, bounded graphic import. No device access, external resources or manufacturing settings.</summary>
public sealed class LightBurnImporter : IImporter
{
    public string FormatName => "LightBurn";
    public string[] SupportedExtensions => new[] { ".lbrn", ".lbrn2" };
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();
    // Preview must distinguish a complete scene from an import that deliberately
    // skips unsupported graphics. No change to the import acceptance policy.
    internal bool HasSkippedGraphics { get; private set; }
    public bool CanImport(string path) => File.Exists(path) && DocumentFormatDetector.Detect(path) is
        { Format: DocumentFormat.LightBurn, IsInvalid: false, Diagnostic: null };

    internal static XDocument ReadXml(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadXml(stream);
    }
    internal static XDocument ReadXml(Stream stream)
    {
        if (!stream.CanSeek || stream.Length > ProjectPersistenceLimits.MaxFileSizeBytes)
            throw new LightBurnImportException("Dessin LightBurn trop volumineux.", kind: ImportDiagnosticKind.Limit);
        stream.Position = 0;
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null, MaxCharactersInDocument = ProjectPersistenceLimits.MaxFileSizeBytes });
        // Check depth before creating the in-memory tree.
        while (reader.Read()) if (reader.Depth > 3 * ProjectPersistenceLimits.MaxGroupDepth + 8)
            throw new LightBurnImportException("Hiérarchie LightBurn trop profonde.", kind: ImportDiagnosticKind.Limit);
        stream.Position = 0;
        using var second = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null, MaxCharactersInDocument = ProjectPersistenceLimits.MaxFileSizeBytes });
        return XDocument.Load(second);
    }

    internal static int ValidateEnvelope(XElement? root, string path)
    {
        if (root?.Name != "LightBurnProject") throw new LightBurnImportException("Racine LightBurnProject attendue.");
        var version = (string?)root.Attribute("FormatVersion");
        if (version is not ("0" or "1")) throw new LightBurnImportException("Version de format LightBurn non prise en charge.", kind: ImportDiagnosticKind.Unsupported);
        var ext = Path.GetExtension(path);
        if (ext.Equals(".lbrn", StringComparison.OrdinalIgnoreCase) && version != "0" ||
            ext.Equals(".lbrn2", StringComparison.OrdinalIgnoreCase) && version != "1")
            throw new LightBurnImportException("Extension et FormatVersion LightBurn incohérentes.");
        return version == "0" ? 0 : 1;
    }

    public IDocument Import(string path)
    {
        Warnings = Array.Empty<string>();
        HasSkippedGraphics = false;
        try
        {
            var xml = ReadXml(path); var format = ValidateEnvelope(xml.Root, path);
            var context = new Reader(xml.Root!, format);
            try
            {
                var document = context.Read(); Warnings = context.Report(); return document;
            }
            finally { HasSkippedGraphics = context.HasSkippedGraphics; }
        }
        catch (LightBurnImportException) { throw; }
        catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException or InvalidOperationException or OverflowException or RegexMatchTimeoutException)
        { throw new LightBurnImportException(ImportDiagnostics.Read(ex).Message!, ex, ex is ArgumentException or OverflowException ? ImportDiagnosticKind.Invalid : ImportDiagnostics.Read(ex).Kind); }
    }

    private sealed record Vertex(Point Position, Point? Out, Point? In, bool Smooth = false);
    private sealed record Primitive(char Type, int Start, int End);
    private sealed class Reader(XElement root, int format)
    {
        // Source drawing/pixel coordinates use Y up; ODG uses Y down. This is a
        // common change of basis, not a per-object user reflection. Native points
        // use S*p and every local matrix uses S*M*S^-1, so nested products yield
        // S*(Mparent*Mchild*...*p). Origin and physical lengths stay unchanged.
        private static readonly DocumentAffine SourceToDocument = DocumentAffine.Scale(1, -1);
        private static Point ToDocument(Point source) => SourceToDocument.Apply(source);
        private readonly Dictionary<string, string> _vertices = new(), _primitives = new();
        private readonly Dictionary<XElement, (string Vertices, string Primitives)> _resolved = new();
        private readonly Dictionary<int, string> _layerNames = new();
        private readonly List<string> _warnings = new();
        private int _texts, _missingTexts, _masked, _external, _objects;
        private long _pixels, _points;
        private static readonly Regex VertexToken = new(@"\GV([-+0-9.eE]+)\s+([-+0-9.eE]+)((?:c[01][xy][-+0-9.eE]+)*)(S?)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        private static readonly Regex ControlToken = new(@"\Gc([01])([xy])([-+0-9.eE]+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        private static readonly Regex PrimitiveToken = new(@"\G([LB])(\d+)\s+(\d+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

        internal Document Read()
        {
            // Device/send preferences are metadata only; none is applied to ODG.
            CheckAttributes(root, "AppVersion FormatVersion MaterialHeight MirrorX MirrorY DeviceName AskForSendName");
            if (Boolean(root, "MirrorX") || Boolean(root, "MirrorY"))
                throw new LightBurnImportException("Origine graphique LightBurn réfléchie (MirrorX/MirrorY) non qualifiée en V1. Aucun dessin ajouté.", kind: ImportDiagnosticKind.Unsupported);
            foreach (var element in root.Elements())
            {
                if (element.Name.LocalName is not ("Thumbnail" or "VariableText" or "UIPrefs" or "CutSetting" or "CutSetting_Img" or "Shape" or "Notes") || element.Name.NamespaceName != "")
                    throw new LightBurnImportException($"Élément LightBurn non qualifié : {element.Name}.", kind: ImportDiagnosticKind.Unsupported);
                if (element.Name == "CutSetting" || element.Name == "CutSetting_Img")
                {
                    var index = Index((string?)element.Element("index")?.Attribute("Value"));
                    if (index.HasValue) _layerNames.TryAdd(index.Value, ((string?)element.Element("name")?.Attribute("Value") ?? "").Trim());
                }
            }
            if (root.Descendants().Count() > ProjectPersistenceLimits.MaxTotalPoints * 4)
                throw new LightBurnImportException("Nombre d'éléments LightBurn hors limites.", kind: ImportDiagnosticKind.Limit);
            // Definitions are document-scoped, encountered in source order, including text backups.
            foreach (var path in root.Descendants().Where(e => (e.Name == "Shape" || e.Name == "BackupPath") && (string?)e.Attribute("Type") == "Path"))
            {
                if (format == 1)
                {
                    if (path.Elements("V").Any() || path.Elements("P").Any()) throw new LightBurnImportException("Path legacy dans un format 1.");
                    _resolved.Add(path, (Resolve(path, "VertList", "VertID", _vertices), Resolve(path, "PrimList", "PrimID", _primitives)));
                }
                else if (path.Element("VertList") != null || path.Element("PrimList") != null || path.Attribute("VertID") != null || path.Attribute("PrimID") != null)
                    throw new LightBurnImportException("Path format 1 dans un format legacy.");
            }
            var document = new Document(); var layers = new Dictionary<string, Layer>();
            foreach (var element in root.Elements("Shape"))
            {
                var shape = Shape(element, 0, DocumentAffine.Identity); if (shape == null) continue;
                var indices = Nodes(shape).Select(LightBurnGraphicMetadata.Get).Where(i => i.HasValue).Select(i => i!.Value).Distinct().Order().ToArray();
                var key = indices.Length == 1 ? indices[0].ToString(CultureInfo.InvariantCulture) : "groupes";
                if (!layers.TryGetValue(key, out var layer))
                {
                    var name = indices.Length == 1 ? $"LightBurn C{indices[0]:00}" + (_layerNames.TryGetValue(indices[0], out var label) && label.Length > 0 ? " — " + label : "") : "LightBurn — groupes multicalques";
                    var color = indices.Length == 1 ? LightBurnGraphicPalette.Get(indices[0]) : null;
                    layer = new Layer(name[..Math.Min(name.Length, ProjectPersistenceLimits.MaxNameLength)], color?.ToHex() ?? "#000000")
                    {  };
                    layers.Add(key, layer); document.AddLayer(layer);
                }
                layer.AddShape(shape);
            }
            if (layers.Count == 0) throw new LightBurnImportException("Aucun objet graphique LightBurn pris en charge. " + string.Join(" ", Report().Skip(1)), kind: ImportDiagnosticKind.Unsupported);
            document.RemoveLayer(document.Layers[0]);
            document.ActiveLayerId = document.Layers[0].Id;
            document.ValidateDxfImport();
            return document;
        }
        private static IEnumerable<IShape> Nodes(IShape shape)
        {
            yield return shape;
            if (shape is IGroupShape group) foreach (var child in group.Children) foreach (var node in Nodes(child)) yield return node;
        }
        internal bool HasSkippedGraphics => _missingTexts > 0 || _masked > 0 || _external > 0;
        internal IReadOnlyList<string> Report()
        {
            var report = new List<string> { "Le dessin a été importé. Les réglages de fabrication LightBurn n'ont pas été appliqués. Les sorties des calques importés sont désactivées.",
                $"{_objects} objets graphiques récupérés. Organisation par index/nom ; couleurs graphiques de la palette LightBurn conservées sur les contours. Pixels des images inchangés." };
            if (_texts > 0) report.Add($"{_texts} textes convertis en contours de secours ; texte natif non qualifié en V1.");
            if (_missingTexts > 0) report.Add($"{_missingTexts} textes sans contours de secours ignorés (polices/métriques non qualifiées).");
            if (_masked > 0) report.Add($"{_masked} images/groupes de masque refusés : masques non pris en charge en V1.");
            if (_external > 0) report.Add($"{_external} images externes sans PNG embarqué ignorées ; aucune ressource externe ouverte.");
            report.AddRange(_warnings.Distinct()); return report;
        }
        private static string Resolve(XElement path, string tag, string idTag, Dictionary<string, string> definitions)
        {
            var id = (string?)path.Attribute(idTag); var list = path.Elements(tag).ToArray();
            if (list.Length > 1) throw new LightBurnImportException($"Liste {tag} dupliquée.");
            if (id != null && (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 0))
                throw new LightBurnImportException($"Identifiant {idTag} invalide.");
            if (list.Length == 1)
            {
                var value = list[0].Value.Trim();
                if (list[0].HasElements || list[0].HasAttributes) throw new LightBurnImportException($"Structure {tag} inconnue.");
                if (id != null)
                {
                    if (definitions.TryGetValue(id, out var previous) && previous != value) throw new LightBurnImportException($"Définition contradictoire {idTag}={id}.");
                    definitions[id] = value;
                }
                return value;
            }
            if (id != null && definitions.TryGetValue(id, out var found)) return found;
            throw new LightBurnImportException($"Référence {idTag} absente ou sans définition antérieure.");
        }
        private IShape? Shape(XElement element, int depth, DocumentAffine parentTransform)
        {
            if (depth > ProjectPersistenceLimits.MaxGroupDepth || ++_objects > ProjectPersistenceLimits.MaxTotalNodes)
                throw new LightBurnImportException("Hiérarchie LightBurn hors limites.", kind: ImportDiagnosticKind.Limit);
            var type = (string?)element.Attribute("Type");
            if (element.Attribute("MaskID") != null || element.Attribute("ShapeID") != null || element.Attribute("UsedByID") != null)
            { _masked++; _objects--; return null; }
            var common = "Type CutIndex Locked PowerScale CutOrder ";
            CheckAttributes(element, common + (type switch {
                "Path" => "VertID PrimID", "Rect" => "W H Cr", "Ellipse" => "Rx Ry", "Group" => "",
                "Text" => "Font Str H LS LnS Ah Av Weld HasBackupPath FontFlags BendDistort VariableOffset Bold ForceCase",
                "Bitmap" => "W H Data File Gamma Contrast Brightness EnhanceAmount EnhanceRadius EnhanceDenoise SourceHash",
                _ => throw new LightBurnImportException($"Type de forme LightBurn non pris en charge : {type}.", kind: ImportDiagnosticKind.Unsupported) }));
            var children = type switch { "Path" => format == 0 ? "XForm V P" : "XForm VertList PrimList", "Group" => "XForm Children", "Text" => "XForm BackupPath", _ => "XForm" };
            foreach (var child in element.Elements()) if (!children.Split(' ').Contains(child.Name.ToString()))
                throw new LightBurnImportException($"Élément géométrique non qualifié : {child.Name}.", kind: ImportDiagnosticKind.Unsupported);
            var transforms = element.Elements("XForm").ToArray();
            if (transforms.Length != 1 || transforms[0].HasAttributes || transforms[0].HasElements) throw new LightBurnImportException("XForm unique attendu.");
            var values = transforms[0].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
            if (values.Length != 6) throw new LightBurnImportException("XForm doit contenir six coefficients.");
            var matrix = new DocumentAffine(values[0], values[1], values[2], values[3], values[4], values[5]); matrix.Validate();
            matrix = SourceToDocument * matrix * SourceToDocument;
            IShape? shape;
            switch (type)
            {
                case "Path": shape = PathShape(element); break;
                case "Rect":
                    if (AttributeNumber(element, "Cr", 0) != 0) throw new LightBurnImportException("Rectangle LightBurn arrondi non pris en charge en V1.", kind: ImportDiagnosticKind.Unsupported);
                    shape = new RectangleShape(new(0, 0), Positive(element, "W"), Positive(element, "H")); break;
                case "Ellipse": shape = new EllipseShape(ShapeType.Ellipse, new(0, 0), 2 * Positive(element, "Rx"), 2 * Positive(element, "Ry")); break;
                case "Group":
                    var containers = element.Elements("Children").ToArray();
                    if (containers.Length != 1 || containers[0].HasAttributes || containers[0].Elements().Any(e => e.Name != "Shape")) throw new LightBurnImportException("Enfants de groupe LightBurn invalides.");
                    var items = containers[0].Elements("Shape").Select(e => Shape(e, depth + 1, parentTransform * matrix)).Where(s => s != null).Cast<IShape>().ToArray();
                    shape = items.Length == 0 ? null : new GroupShape(items); break;
                case "Text":
                    var backups = element.Elements("BackupPath").ToArray();
                    if (backups.Length > 1) throw new LightBurnImportException("Contours de texte dupliqués.");
                    if (backups.Length == 0) { _missingTexts++; shape = null; }
                    else
                    {
                        shape = Shape(backups[0], depth, parentTransform);
                        if (shape != null)
                        {
                            // cubeshayah2 saves BackupPath.XForm = parent * Text.XForm:
                            // that snapshot is already in document coordinates. Bring
                            // it back into the parent basis before the normal hierarchy
                            // applies the parent. Other backups retain their own XForm.
                            if (!parentTransform.IsIdentity && !SnapshotIncludesParent(shape.DocumentTransform, matrix) &&
                                SnapshotIncludesParent(shape.DocumentTransform, parentTransform * matrix))
                                shape.DocumentTransform = parentTransform.Inverse() * shape.DocumentTransform;
                            _objects--; _texts++;
                        }
                    }
                    break;
                case "Bitmap": shape = Bitmap(element); break;
                default: throw new LightBurnImportException("Forme inconnue.");
            }
            if (shape == null) { _objects--; return null; }
            // BackupPath is a complete path snapshot with its own XForm, not
            // geometry in the editable Text's local basis. The WANTED files
            // repeat the text matrix on the backup; composing both displaces
            // and scales the glyphs twice. A surrounding Group still applies
            // its transform once through the ordinary hierarchy.
            if (type != "Text") shape.DocumentTransform = matrix * shape.DocumentTransform;
            var index = Index((string?)element.Attribute("CutIndex"));
            var graphicColor = LightBurnGraphicPalette.Get(index);
            if (type != "Bitmap") { shape.VisualStyle.FillEnabled = false; shape.VisualStyle.Stroke.Color = graphicColor ?? VectorColor.Black; }
            if (index.HasValue && graphicColor == null) _warnings.Add($"Couleur graphique LightBurn C{index:00} non qualifiée ; affichage neutre.");
            LightBurnGraphicMetadata.Set(shape, index);
            return shape;
        }
        private static bool SnapshotIncludesParent(DocumentAffine snapshot, DocumentAffine textInDocument)
        {
            // Absolute tolerances for the observed decimal/float serialization:
            // dimensionless linear coefficients and millimetre translations.
            return Math.Abs(snapshot.A - textInDocument.A) <= 1e-6 && Math.Abs(snapshot.B - textInDocument.B) <= 1e-6 &&
                Math.Abs(snapshot.C - textInDocument.C) <= 1e-6 && Math.Abs(snapshot.D - textInDocument.D) <= 1e-6 &&
                Math.Abs(snapshot.E - textInDocument.E) <= 1e-4 && Math.Abs(snapshot.F - textInDocument.F) <= 1e-4;
        }
        private IShape? Bitmap(XElement element)
        {
            foreach (var (key, expected) in new[] { ("Gamma", 1d), ("Contrast", 0d), ("Brightness", 0d), ("EnhanceAmount", 0d), ("EnhanceRadius", 0d), ("EnhanceDenoise", 0d) })
                if (AttributeNumber(element, key, expected) != expected) throw new LightBurnImportException("Ajustements graphiques bitmap LightBurn non qualifiés.", kind: ImportDiagnosticKind.Unsupported);
            var encoded = (string?)element.Attribute("Data");
            if (string.IsNullOrEmpty(encoded)) { _external++; return null; }
            var bytes = Convert.FromBase64String(encoded);
            using var data = SKData.CreateCopy(bytes); using var codec = SKCodec.Create(data) ?? throw new LightBurnImportException("PNG LightBurn invalide.");
            var width = codec.Info.Width; var height = codec.Info.Height;
            var count = checked((long)width * height * 4); _pixels = checked(_pixels + count);
            if (codec.EncodedFormat != SKEncodedImageFormat.Png || width <= 0 || height <= 0 || codec.FrameCount > 1 || _pixels > ImagePixels.LegacyPixelBytes)
                throw new LightBurnImportException("PNG LightBurn hors limites.", kind: width <= 0 || height <= 0 ? ImportDiagnosticKind.Invalid : codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount > 1 ? ImportDiagnosticKind.Unsupported : ImportDiagnosticKind.Limit);
            var rgba = new byte[(int)count];
            if (codec.GetPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul), rgba) != SKCodecResult.Success)
                throw new LightBurnImportException("PNG LightBurn incomplet.");
            var image = new ImageShape(ImagePixels.FromRgba(width, height, rgba), new(0, 0));
            image.Resize(Positive(element, "W"), Positive(element, "H"));
            // Keep the decoded PNG bytes intact. Its source row-zero corner is
            // transformed with the same basis as the vector vertices.
            for (var i = 0; i < image.Points.Count; i++) image.Points[i] = ToDocument(image.Points[i]);
            return image;
        }
        private IShape? PathShape(XElement element)
        {
            List<Vertex> vertices; List<Primitive> primitives;
            if (format == 0)
            {
                vertices = element.Elements("V").Select(v => {
                    CheckAttributes(v, "vx vy c0x c0y c1x c1y"); if (v.HasElements) throw new LightBurnImportException("Sommet legacy invalide.");
                    return new Vertex(new(AttributeNumber(v, "vx"), AttributeNumber(v, "vy")), LegacyControl(v, "c0"), LegacyControl(v, "c1")); }).ToList();
                primitives = element.Elements("P").Select(p => {
                    CheckAttributes(p, "T p0 p1"); if (p.HasElements || (string?)p.Attribute("T") is not ("L" or "B")) throw new LightBurnImportException("Segment legacy non pris en charge.");
                    return new Primitive(((string)p.Attribute("T")!)[0], Integer((string?)p.Attribute("p0")), Integer((string?)p.Attribute("p1"))); }).ToList();
            }
            else
            {
                var lists = _resolved[element]; vertices = CompactVertices(lists.Vertices);
                primitives = new(); var pos = 0;
                if (lists.Primitives == "LineClosed")
                {
                    // cubeshayah2's stars store ten ordered vertices without a
                    // repeated endpoint; HeartBox's rectangle repeats it once.
                    // Both encode consecutive straight edges and one closure.
                    var count = vertices.Count;
                    if (count > 1 && vertices[0].Position.Equals(vertices[^1].Position)) count--;
                    for (var i = 0; i < count; i++) primitives.Add(new('L', i, (i + 1) % count));
                }
                else while (pos < lists.Primitives.Length)
                {
                    var m = PrimitiveToken.Match(lists.Primitives, pos);
                    if (!m.Success) throw new LightBurnImportException("PrimList non qualifiée.");
                    primitives.Add(new(m.Groups[1].Value[0], Integer(m.Groups[2].Value), Integer(m.Groups[3].Value))); pos += m.Length;
                    if (primitives.Count > ProjectPersistenceLimits.MaxPointsPerShape) throw new LightBurnImportException("Trop de segments LightBurn.", kind: ImportDiagnosticKind.Limit);
                }
            }
            _points += vertices.Count;
            if (vertices.Count < 2 || vertices.Count > ProjectPersistenceLimits.MaxPointsPerShape || _points > ProjectPersistenceLimits.MaxTotalPoints || primitives.Count == 0)
                throw new LightBurnImportException("Path LightBurn vide ou hors limites.", kind: vertices.Count < 2 || primitives.Count == 0 ? ImportDiagnosticKind.Invalid : ImportDiagnosticKind.Limit);
            if (primitives.Any(p => p.Start >= vertices.Count || p.End >= vertices.Count || p.Start == p.End)) throw new LightBurnImportException("Indices de segment LightBurn invalides.");
            var contours = new List<ITypedPathShape>(); var cursor = 0;
            while (cursor < primitives.Count)
            {
                var start = primitives[cursor].Start; var order = new List<int> { start }; var chain = new List<Primitive>();
                do
                {
                    var p = primitives[cursor++]; chain.Add(p); order.Add(p.End);
                    if (p.End == start) break;
                } while (cursor < primitives.Count && primitives[cursor].Start == order[^1]);
                var closed = order[^1] == start; if (closed) order.RemoveAt(order.Count - 1);
                if (order.Count < 2 || order.Distinct().Count() != order.Count) throw new LightBurnImportException("Topologie LightBurn non canonique.");
                var nodes = order.Select(i => new PathNode(ToDocument(vertices[i].Position),
                    nodeType: vertices[i].Smooth ? BezierNodeType.Smooth : BezierNodeType.Angle)).ToArray(); var segments = new List<IPathSegment>();
                for (var i = 0; i < chain.Count; i++)
                {
                    var p = chain[i]; var end = nodes[(i + 1) % nodes.Length].Id;
                    segments.Add(p.Type == 'L' ? new PathLineSegment(Guid.NewGuid(), nodes[i].Id, end) :
                        new PathCubicBezierSegment(Guid.NewGuid(), nodes[i].Id, end,
                            ToDocument(vertices[p.Start].Out ?? throw new LightBurnImportException("Contrôle Bézier sortant absent/non qualifié.")),
                            ToDocument(vertices[p.End].In ?? throw new LightBurnImportException("Contrôle Bézier entrant absent/non qualifié."))));
                }
                contours.Add(new PathShape(nodes, segments, closed, new StrokeStyle { Color = VectorColor.Black }));
            }
            return contours.Count == 1 ? (IShape)contours[0] : new CompoundPathShape(contours);
        }
        private static Point? LegacyControl(XElement element, string prefix) => element.Attribute(prefix + "y") == null ||
            AttributeNumber(element, prefix + "x", 1) == 1 && AttributeNumber(element, prefix + "y", 0) == 0
            ? null : new Point(AttributeNumber(element, prefix + "x"), AttributeNumber(element, prefix + "y"));
        private static List<Vertex> CompactVertices(string text)
        {
            var vertices = new List<Vertex>(); var pos = 0;
            while (pos < text.Length)
            {
                var m = VertexToken.Match(text, pos); if (!m.Success) throw new LightBurnImportException($"VertList : encodage de sommet non pris en charge à l'offset {pos}.", kind: ImportDiagnosticKind.Unsupported);
                var controls = new Dictionary<string, double>(); var controlPos = 0; var controlText = m.Groups[3].Value;
                while (controlPos < controlText.Length)
                {
                    var c = ControlToken.Match(controlText, controlPos); if (!c.Success || !controls.TryAdd(c.Groups[1].Value + c.Groups[2].Value, Number(c.Groups[3].Value)))
                        throw new LightBurnImportException("Contrôle de sommet LightBurn invalide.");
                    controlPos += c.Length;
                }
                // Observed in GravureGrandMère: zero control coordinates are omitted
                // (e.g. V0 ... c0y1491.6105). The lone x=1 marker is an unused handle.
                Point? Control(string k) => controls.Count(c => c.Key.StartsWith(k, StringComparison.Ordinal)) == 0 ||
                    !controls.ContainsKey(k + "y") && controls.GetValueOrDefault(k + "x") == 1
                    ? null : new Point(controls.GetValueOrDefault(k + "x"), controls.GetValueOrDefault(k + "y"));
                vertices.Add(new(new(Number(m.Groups[1].Value), Number(m.Groups[2].Value)), Control("0"), Control("1"), m.Groups[4].Value == "S")); pos += m.Length;
                if (vertices.Count > ProjectPersistenceLimits.MaxPointsPerShape) throw new LightBurnImportException("Trop de sommets LightBurn.", kind: ImportDiagnosticKind.Limit);
            }
            return vertices;
        }
        private static void CheckAttributes(XElement element, string allowed)
        {
            var names = allowed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var attribute in element.Attributes()) if (!names.Contains(attribute.Name.ToString()))
                throw new LightBurnImportException($"Champ géométrique non qualifié : {element.Name}/{attribute.Name}.", kind: ImportDiagnosticKind.Unsupported);
        }
        private static int? Index(string? text) => text == null ? null : Integer(text) is var value && value <= 31 ? value : throw new LightBurnImportException("CutIndex hors limites.");
        private static int Integer(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : throw new LightBurnImportException("Indice LightBurn invalide.");
        private static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && Math.Abs(n) <= ProjectPersistenceLimits.MaxCoordinateMagnitude ? n : throw new LightBurnImportException("Nombre LightBurn invalide/hors limites.", kind: double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var magnitude) && double.IsFinite(magnitude) ? ImportDiagnosticKind.Limit : ImportDiagnosticKind.Invalid);
        private static double AttributeNumber(XElement element, string name, double? fallback = null) => element.Attribute(name) is { } a ? Number(a.Value) : fallback ?? throw new LightBurnImportException($"Champ {name} manquant.");
        private static double Positive(XElement e, string name) => AttributeNumber(e, name) is var n && n > 0 ? n : throw new LightBurnImportException($"Dimension {name} invalide.");
        private static bool Boolean(XElement element, string name) => element.Attribute(name) is { } a && bool.TryParse(a.Value, out var b) ? b : throw new LightBurnImportException($"Champ {name} invalide/manquant.");
    }
}
