// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using OpenDarkLivery.Candidate.Core.Persistence;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Rendering.Skia;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Geometry;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Outline.Destinations;
using UglyToad.PdfPig.Parser;
using UglyToad.PdfPig.PdfFonts;
using UglyToad.PdfPig.Rendering.Skia.Helpers;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.XObjects;

namespace OpenDarkLivery.Candidate.Core;

internal sealed record PdfNativePage(double Width, double Height, double UserUnit, IReadOnlyList<IShape> Shapes);

internal sealed class PdfNativePageFactory : BasePageFactory<PdfNativePage>
{
    public PdfNativePageFactory(IPdfTokenScanner scanner, IResourceStore resources, ILookupFilterProvider filters,
        IPageContentParser parser, ParsingOptions options) : base(scanner, resources, filters, PdfDashPattern.CreateParser(options.MaxStackDepth), options) { }

    protected override PdfNativePage ProcessPage(int number, DictionaryToken dictionary, NamedDestinations destinations,
        MediaBox mediaBox, CropBox cropBox, UserSpaceUnit units, PageRotationDegrees rotation,
        TransformationMatrix matrix, IReadOnlyList<IGraphicsStateOperation> operations)
    {
        var unit = dictionary.TryGet(NameToken.Create("UserUnit"), PdfScanner, out NumericToken? value) ? value.Data : 1;
        var width = rotation.Value % 180 == 0 ? cropBox.Bounds.Width : cropBox.Bounds.Height;
        var height = rotation.Value % 180 == 0 ? cropBox.Bounds.Height : cropBox.Bounds.Width;
        if (!double.IsFinite(unit) || unit <= 0 || !double.IsFinite(width * unit) || !double.IsFinite(height * unit) ||
            width <= 0 || height <= 0 || Math.Max(width, height) * unit * PdfImporter.MillimetersPerPoint > ProjectPersistenceLimits.MaxDocumentDimensionMm)
            throw new PdfImportException("Dimensions physiques de page PDF invalides ou excessives.", kind: double.IsFinite(unit) && unit > 0 && double.IsFinite(width * unit) && double.IsFinite(height * unit) && width > 0 && height > 0 ? ImportDiagnosticKind.Limit : ImportDiagnosticKind.Invalid);
        // The raster renderer also paints annotations: reject instead of importing an excluded feature silently.
        if (dictionary.TryGet(NameToken.Annots, PdfScanner, out ArrayToken? annotations) && annotations.Length > 0)
            throw new PdfImportException("Cette page contient des annotations ou formulaires, hors périmètre de l'import PDF B3.", kind: ImportDiagnosticKind.Unsupported);
        using var processor = new PdfNativeProcessor(number, ResourceStore, PdfScanner, PageContentParser, FilterProvider,
            cropBox, units, rotation, matrix, (PdfParsingOptions)ParsingOptions, width, height, unit);
        return new(width * unit, height * unit, unit, processor.Process(number, operations));
    }
}

/// <summary>Consumes PdfPig's ordered graphics events directly into the existing ODG model.</summary>
internal sealed class PdfNativeProcessor : BaseStreamProcessor<IReadOnlyList<IShape>>, IDisposable
{
    private readonly PdfParsingOptions _options;
    private readonly double _height, _factor;
    private readonly List<IShape> _shapes = new();
    private List<IShape> _destination;
    private readonly Stack<SKRect> _clips = new();
    private readonly HashSet<StreamToken> _forms = new();
    private SKRect _clip;
    private SKRect? _pendingClip;
    private readonly SKPath _path = new();
    private readonly PdfHelveticaOutlines _helvetica = new();
    private SKPoint _subpathStart;
    private int _points;
    private bool Raster => _options.Import.Mode == PdfImportMode.Raster;

    internal PdfNativeProcessor(int number, IResourceStore resources, IPdfTokenScanner scanner, IPageContentParser parser,
        ILookupFilterProvider filters, CropBox crop, UserSpaceUnit units, PageRotationDegrees rotation,
        TransformationMatrix matrix, PdfParsingOptions options, double width, double height, double unit)
        : base(number, resources, scanner, parser, filters, crop, units, rotation, matrix, options)
    {
        _options = options; _height = height; _factor = PdfImporter.MillimetersPerPoint * unit;
        _clip = new(0, 0, (float)width, (float)height); _destination = _shapes;
    }
    public void Dispose() { _path.Dispose(); _helvetica.Dispose(); }
    public override IReadOnlyList<IShape> Process(int number, IReadOnlyList<IGraphicsStateOperation> operations)
    {
        ProcessOperations(operations);
        if (StackSize != 1) throw new PdfImportException("Pile graphique PDF déséquilibrée.");
        return _shapes;
    }
    protected override void ProcessOperations(IReadOnlyList<IGraphicsStateOperation> operations)
    {
        _options.Budget.Operations(operations.Count);
        base.ProcessOperations(operations);
    }
    public override void PushState()
    {
        if (StackSize >= _options.Import.Limits.MaxResourceDepth) throw new PdfImportException("Imbrication graphique PDF excessive.", kind: ImportDiagnosticKind.Limit);
        _clips.Push(_clip); base.PushState();
    }
    public override void PopState() { base.PopState(); _clip = _clips.Pop(); }
    public override void SetNamedGraphicsState(NameToken name)
    {
        base.SetNamedGraphicsState(name);
        // PdfPig 0.1.16 does not propagate /ML here. Use the same graphics-state
        // slot as the M operator, so q/Q and Form XObject scopes remain authoritative.
        var dictionary = ResourceStore.GetExtendedGraphicsStateDictionary(name);
        PdfDashPattern.ApplyExtendedState(this, dictionary, PdfScanner);
        if (dictionary != null && dictionary.TryGet(NameToken.Create("ML"), PdfScanner, out NumericToken? miter))
            SetMiterLimit(miter.Data);
    }
    protected override void ProcessFormXObject(StreamToken stream, NameToken name)
    {
        if (_forms.Count >= Math.Min(_options.Import.Limits.MaxResourceDepth, IGroupShape.MaxNestingDepth) || !_forms.Add(stream))
            throw new PdfImportException("Groupes PDF trop imbriqués ou référence circulaire.", kind: ImportDiagnosticKind.Limit);
        if (!Raster && stream.StreamDictionary.ContainsKey(NameToken.Group)) Unsupported("groupe de transparence non représentable.");
        var parent = _destination; _destination = new();
        try
        {
            base.ProcessFormXObject(stream, name);
            if (_destination.Count > 0) parent.Add(new GroupShape(_destination, name: name.Data));
        }
        finally { _destination = parent; _forms.Remove(stream); }
    }
    private static void Unsupported(string message) => throw new PdfVectorNotSupportedException(message);
    private SKPoint Transform(double x, double y)
    {
        var p = CurrentTransformationMatrix.Transform(new PdfPoint(x, y));
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) * _factor > ProjectPersistenceLimits.MaxCoordinateMagnitude)
            throw new PdfImportException("Coordonnée PDF invalide ou excessive.", kind: double.IsFinite(p.X) && double.IsFinite(p.Y) ? ImportDiagnosticKind.Limit : ImportDiagnosticKind.Invalid);
        if (++_points > ProjectPersistenceLimits.MaxTotalPoints) throw new PdfImportException("Trop de points PDF pour le document ODG.", kind: ImportDiagnosticKind.Limit);
        CurrentPosition = p;
        return new((float)p.X, (float)p.Y);
    }
    private Point World(SKPoint p) => new(p.X * _factor, (_height - p.Y) * _factor);
    public override void BeginSubpath() { }
    public override void MoveTo(double x, double y) { _subpathStart = Transform(x, y); _path.MoveTo(_subpathStart); }
    public override void LineTo(double x, double y) => _path.LineTo(Transform(x, y));
    public override void BezierCurveTo(double x2, double y2, double x3, double y3)
    {
        var start = new SKPoint((float)CurrentPosition.X, (float)CurrentPosition.Y); var c2 = Transform(x2, y2); var end = Transform(x3, y3);
        _path.CubicTo(start, c2, end);
    }
    public override void BezierCurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var c1 = Transform(x1, y1); var c2 = Transform(x2, y2); var end = Transform(x3, y3);
        _path.CubicTo(c1, c2, end);
    }
    public override void Rectangle(double x, double y, double width, double height)
    { MoveTo(x, y); LineTo(x + width, y); LineTo(x + width, y + height); LineTo(x, y + height); CloseSubpath(); }
    public override PdfPoint? CloseSubpath()
    {
        _path.Close(); CurrentPosition = new(_subpathStart.X, _subpathStart.Y); return CurrentPosition;
    }
    public override void ClosePath() => CloseSubpath();
    public override void EndPath()
    {
        if (_pendingClip is { } clip) { _clip = clip; _pendingClip = null; }
        _path.Reset();
    }
    public override void StrokePath(bool close) => Paint(false, true, FillingRule.NonZeroWinding, close);
    public override void FillPath(FillingRule rule, bool close) => Paint(true, false, rule, close);
    public override void FillStrokePath(FillingRule rule, bool close) => Paint(true, true, rule, close);
    public override void ModifyClippingIntersect(FillingRule rule)
    {
        if (Raster) return;
        if (!_path.IsRect) Unsupported("découpe non rectangulaire.");
        _pendingClip = Intersect(_clip, _path.Bounds);
    }
    protected override void ClipToRectangle(PdfRectangle rectangle, FillingRule rule)
    {
        if (Raster) return;
        using var clip = new SKPath();
        foreach (var p in new[] { rectangle.BottomLeft, rectangle.BottomRight, rectangle.TopRight, rectangle.TopLeft })
        {
            var q = CurrentTransformationMatrix.Transform(p);
            if (clip.IsEmpty) clip.MoveTo((float)q.X, (float)q.Y); else clip.LineTo((float)q.X, (float)q.Y);
        }
        clip.Close(); if (!clip.IsRect) Unsupported("découpe de groupe inclinée.");
        _clip = Intersect(_clip, clip.Bounds);
    }
    private static SKRect Intersect(SKRect a, SKRect b)
    {
        var x = Math.Max(a.Left, b.Left); var y = Math.Max(a.Top, b.Top);
        return new(x, y, Math.Max(x, Math.Min(a.Right, b.Right)), Math.Max(y, Math.Min(a.Bottom, b.Bottom)));
    }
    private void CheckPaint()
    {
        if (Raster) return;
        var state = GetCurrentState();
        if (state.BlendMode != BlendMode.Normal || state.SoftMask != null || state.Overprint || state.NonStrokingOverprint)
            Unsupported("fusion, masque ou surimpression non représentable.");
    }
    private static VectorColor Color(IColor? color, double alpha)
    {
        if (color?.ColorSpace == ColorSpace.Pattern) Unsupported("remplissage par motif.");
        var (r, g, b) = color?.ToRGBValues() ?? (0d, 0d, 0d);
        if (!double.IsFinite(r) || !double.IsFinite(g) || !double.IsFinite(b) || !double.IsFinite(alpha))
            throw new PdfImportException("Couleur ou transparence PDF invalide.");
        static byte Channel(double c) => (byte)Math.Round(Math.Clamp(c, 0, 1) * 255);
        return new(Channel(r), Channel(g), Channel(b), Channel(alpha));
    }
    private StrokeStyle Stroke()
    {
        var s = GetCurrentState(); var matrix = CurrentTransformationMatrix;
        var zero = matrix.Transform(new PdfPoint(0, 0)); var x = matrix.Transform(new PdfPoint(1, 0)); var y = matrix.Transform(new PdfPoint(0, 1));
        var dx = x.X - zero.X; var dy = x.Y - zero.Y; var ex = y.X - zero.X; var ey = y.Y - zero.Y;
        var sx = Math.Sqrt(dx * dx + dy * dy); var sy = Math.Sqrt(ex * ex + ey * ey);
        if (Math.Abs(sx - sy) > 1e-8 * Math.Max(1, sx) || Math.Abs(dx * ex + dy * ey) > 1e-8 * Math.Max(1, sx * sy))
            Unsupported("contour sous transformation non uniforme.");
        var width = s.LineWidth * sx * _factor;
        if (width < StrokeStyle.MinWidth || width > StrokeStyle.MaxWidth) Unsupported("épaisseur de contour hors des limites natives ODG.");
        if (!double.IsFinite(s.MiterLimit) || s.MiterLimit < 1 || s.MiterLimit > float.MaxValue)
            throw new PdfImportException("Limite de pointe PDF invalide ou non représentable par le moteur de rendu.", kind: double.IsFinite(s.MiterLimit) && s.MiterLimit >= 1 ? ImportDiagnosticKind.Unsupported : ImportDiagnosticKind.Invalid);
        var stroke = new StrokeStyle { IsEnabled = true, Width = width, Color = Color(s.CurrentStrokingColor, s.AlphaConstantStroking),
            Cap = (StrokeCap)(int)s.CapStyle, LineJoin = (StrokeJoin)(int)s.JoinStyle, MiterLimit = s.MiterLimit };
        if (s.LineDashPattern.Array.Count > 0)
        {
            if (s.LineDashPattern.Array.Any(v => v == 0)) Unsupported("tiret de longueur nulle non représentable en contour natif.");
            stroke.DashStyle = StrokeDashStyle.Custom;
            // The documentary ODG contract uses millimetres, independently of pen width.
            stroke.DashPattern = s.LineDashPattern.Array.Select(v => v * sx * _factor).ToArray();
            stroke.DashOffset = PdfDashPattern.GetPhase(s.LineDashPattern) * sx * _factor;
        }
        return stroke;
    }
    private void Paint(bool fill, bool stroke, FillingRule rule, bool close)
    {
        if (close) _path.Close();
        try { if (!Raster && !_path.IsEmpty) Emit(_path, fill, stroke, rule); }
        finally { EndPath(); }
    }
    private void Emit(SKPath source, bool fill, bool stroke, FillingRule rule)
    {
        CheckPaint();
        // PDF fills implicitly close subpaths, while B leaves their stroke open.
        // Separate paints preserve this distinction in the existing native model.
        if (fill && stroke && (rule == FillingRule.EvenOdd || Convert(source, false).Any(p => !p.IsClosed)))
        {
            Emit(source, true, false, rule);
            Emit(source, false, true, rule);
            return;
        }
        source.FillType = rule == FillingRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        var style = stroke ? Stroke() : new StrokeStyle { IsEnabled = false };
        var inkBounds = source.Bounds;
        if (stroke)
        {
            using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(style.Width / _factor),
                StrokeCap = (SKStrokeCap)(int)style.Cap, StrokeJoin = (SKStrokeJoin)(int)style.LineJoin,
                StrokeMiter = (float)style.MiterLimit };
            using var ink = new SKPath();
            if (!pen.GetFillPath(source, ink)) Unsupported("contour non représentable.");
            inkBounds = ink.TightBounds;
        }
        if (_clip.IsEmpty || !inkBounds.IntersectsWith(_clip) && !inkBounds.IsEmpty) return;
        if (stroke && !_clip.Contains(inkBounds)) Unsupported("épaisseur du contour partiellement découpée.");
        using var clipped = new SKPath();
        var path = source;
        if (fill && (!_clip.Contains(source.Bounds) || rule == FillingRule.EvenOdd))
        {
            using var rectangle = new SKPath(); rectangle.AddRect(_clip);
            if (stroke && !_clip.Contains(source.Bounds)) Unsupported("contour partiellement découpé.");
            if (!source.Op(rectangle, SKPathOp.Intersect, clipped)) Unsupported("découpe de remplissage non représentable.");
            path = clipped;
        }
        else if (stroke && !_clip.Contains(source.Bounds)) Unsupported("contour partiellement découpé.");
        var contours = Convert(path, fill);
        if (contours.Count == 0) return;
        var state = GetCurrentState();
        if (fill)
        {
            IShape shape = contours.Count == 1 ? contours[0] : new CompoundPathShape(contours);
            shape.VisualStyle.FillEnabled = true;
            shape.VisualStyle.FillColor = Color(state.CurrentNonStrokingColor, state.AlphaConstantNonStroking);
            shape.VisualStyle.Stroke = style;
            Add(shape);
        }
        else foreach (var contour in contours) { contour.VisualStyle.FillEnabled = false; contour.VisualStyle.Stroke = style.Clone(); Add(contour); }
    }
    private void Add(IShape shape)
    {
        if (_destination.Count >= ProjectPersistenceLimits.MaxShapesPerLayer) throw new PdfImportException("Trop de formes PDF pour un calque ODG.", kind: ImportDiagnosticKind.Limit);
        _destination.Add(shape);
    }
    private List<PathShape> Convert(SKPath path, bool fill)
    {
        var result = new List<PathShape>();
        List<PathNode> nodes = new(); List<IPathSegment> segments = new(); bool closed = false;
        void Finish()
        {
            if (nodes.Count > 1)
            {
                if (nodes.Count > 2 && nodes[^1].Position.DistanceTo(nodes[0].Position) < 1e-9)
                {
                    var last = segments[^1]; var first = nodes[0].Id;
                    segments[^1] = last is PathCubicBezierSegment curve ? curve with { EndNodeId = first } : new PathLineSegment(last.Id, last.StartNodeId, first);
                    nodes.RemoveAt(nodes.Count - 1); closed = true;
                }
                result.Add(new PathShape(nodes, segments, closed || fill, new StrokeStyle { IsEnabled = false }));
            }
            nodes = new(); segments = new(); closed = false;
        }
        using var iterator = path.CreateRawIterator(); var points = new SKPoint[4]; SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            if (verb == SKPathVerb.Move) { Finish(); nodes.Add(new(World(points[0]))); continue; }
            if (verb == SKPathVerb.Close) { closed = true; continue; }
            if (nodes.Count == 0) throw new PdfImportException("Chemin PDF sans point initial.");
            var start = nodes[^1]; var end = new PathNode(World(points[verb == SKPathVerb.Cubic ? 3 : verb == SKPathVerb.Quad ? 2 : 1]));
            IPathSegment segment;
            if (verb == SKPathVerb.Cubic) segment = new PathCubicBezierSegment(Guid.NewGuid(), start.Id, end.Id, World(points[1]), World(points[2]));
            else if (verb == SKPathVerb.Quad)
            {
                var q = World(points[1]); var a = start.Position; var b = end.Position;
                segment = new PathCubicBezierSegment(Guid.NewGuid(), start.Id, end.Id, new(a.X + (q.X - a.X) * 2 / 3, a.Y + (q.Y - a.Y) * 2 / 3), new(b.X + (q.X - b.X) * 2 / 3, b.Y + (q.Y - b.Y) * 2 / 3));
            }
            else if (verb == SKPathVerb.Line) segment = new PathLineSegment(Guid.NewGuid(), start.Id, end.Id);
            else { Unsupported("segment conique non représentable exactement."); throw new InvalidOperationException(); }
            nodes.Add(end); segments.Add(segment);
        }
        Finish(); return result;
    }

    public override void RenderGlyph(IFont font, CurrentGraphicsState state, double fontSize, double pointSize,
        int code, string unicode, long offset, in TransformationMatrix rendering, in TransformationMatrix text,
        in TransformationMatrix transform, CharacterBoundingBox bounds)
    {
        if (state.FontState.TextRenderingMode == TextRenderingMode.Neither) return;
        var hasContours = font.TryGetNormalisedPath(code, out var contours);
        if (!hasContours && !Raster)
            hasContours = _helvetica.TryGetPath(font, code, unicode, out contours);
        if (!hasContours || contours == null || contours.Count == 0 && !string.IsNullOrWhiteSpace(unicode))
            throw new PdfImportException($"Police PDF « {font.Name?.Data ?? "inconnue"} » : contours de glyphe indisponibles. Aucune substitution de police effectuée.", kind: ImportDiagnosticKind.Unsupported);
        _options.Budget.Operations(contours.Sum(c => c.Commands.Count));
        if (Raster) return;
        var mode = (int)state.FontState.TextRenderingMode;
        if (mode >= 4) Unsupported("texte utilisé comme masque de découpe.");
        var matrix = rendering.Multiply(text).Multiply(transform);
        using var glyph = new SKPath();
        SKPoint Map(PdfPoint p) { var q = matrix.Transform(p); return new((float)q.X, (float)q.Y); }
        foreach (var contour in contours)
            foreach (var command in contour.Commands)
                switch (command)
                {
                    case PdfSubpath.Move m: glyph.MoveTo(Map(m.Location)); break;
                    case PdfSubpath.Line l: glyph.LineTo(Map(l.To)); break;
                    case PdfSubpath.CubicBezierCurve c: glyph.CubicTo(Map(c.FirstControlPoint), Map(c.SecondControlPoint), Map(c.EndPoint)); break;
                    case PdfSubpath.QuadraticBezierCurve q: glyph.QuadTo(Map(q.ControlPoint), Map(q.EndPoint)); break;
                    case PdfSubpath.Close: glyph.Close(); break;
                    default: Unsupported("contour de glyphe non représentable."); break;
                }
        Emit(glyph, mode is 0 or 2, mode is 1 or 2, FillingRule.NonZeroWinding);
    }
    protected override void RenderXObjectImage(XObjectContentRecord record)
    {
        ValidateImageDictionary(record.Stream.StreamDictionary, new HashSet<DictionaryToken>(), 0);
        RenderImage(XObjectFactory.ReadImage(record, PdfScanner, FilterProvider, ResourceStore));
    }
    private void ValidateImageDictionary(DictionaryToken dictionary, HashSet<DictionaryToken> visited, int depth)
    {
        if (depth >= _options.Import.Limits.MaxResourceDepth || !visited.Add(dictionary)) throw new PdfImportException("Masque image PDF récursif.", kind: ImportDiagnosticKind.Limit);
        if (dictionary.TryGet(NameToken.Width, PdfScanner, out NumericToken? w) && dictionary.TryGet(NameToken.Height, PdfScanner, out NumericToken? h))
            _options.Budget.Image(w.Int, h.Int);
        foreach (var name in new[] { NameToken.Smask, NameToken.Mask })
            if (dictionary.TryGet(name, PdfScanner, out StreamToken? mask)) ValidateImageDictionary(mask.StreamDictionary, visited, depth + 1);
        visited.Remove(dictionary);
    }
    protected override void RenderInlineImage(InlineImage image) => RenderImage(image);
    private void RenderImage(IPdfImage image)
    {
        _options.Budget.Decoded(_options.Budget.Image(image.WidthInSamples, image.HeightInSamples) * 3);
        using var bitmap = image.GetSKBitmap();
        if (bitmap == null) throw new PdfImportException("Image PDF illisible.");
        if (Raster) return;
        CheckPaint();
        if (image.IsImageMask) Unsupported("image utilisée comme pochoir.");
        var matrix = CurrentTransformationMatrix;
        var corners = new[] { new PdfPoint(0, 1), new PdfPoint(1, 1), new PdfPoint(1, 0), new PdfPoint(0, 0) }
            .Select(p => matrix.Transform(p)).Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray();
        if (corners.Any(p => p.X < _clip.Left || p.X > _clip.Right || p.Y < _clip.Top || p.Y > _clip.Bottom))
            Unsupported("image partiellement découpée.");
        var world = corners.Select(World).ToArray(); var width = world[0].DistanceTo(world[1]); var height = world[0].DistanceTo(world[3]);
        if (width <= 0 || height <= 0) throw new PdfImportException("Image PDF dégénérée.");
        var x = new Point(world[1].X - world[0].X, world[1].Y - world[0].Y);
        var y = new Point(world[3].X - world[0].X, world[3].Y - world[0].Y);
        if (Math.Abs(x.X * y.X + x.Y * y.Y) > width * height * 1e-8)
            Unsupported("image cisaillée non représentable par les transformations natives.");
        var pixels = PdfImporter.Pixels(bitmap, image.WidthInSamples * 25.4 / width, image.HeightInSamples * 25.4 / height);
        var shape = new ImageShape(pixels, new(0, 0));
        // Common resize uses this local frame. Keep it aligned with PDF's image X axis.
        shape.Rotate(Math.Atan2(x.Y, x.X) * 180 / Math.PI);
        shape.Points.Clear(); shape.Points.AddRange(world);
        shape.VisualStyle.Opacity = GetCurrentState().AlphaConstantNonStroking;
        Add(shape);
    }
    public override void BeginMarkedContent(NameToken name, NameToken? propertyName, DictionaryToken? properties) { }
    public override void EndMarkedContent() { }
    public override void PaintShading(NameToken name) { if (!Raster) Unsupported("dégradé PDF non représentable."); }
}
