// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Portable SVG 1.1 export in final world millimetres.</summary>
public sealed partial class SvgExporter : IExporter
{

    public SvgExporter(OpenDarkLivery.Candidate.Services.UserFontLibraryService? fonts = null) { }
    private const double SpiralToleranceMm = ISpiralShape.MaxChordError;
    public string FormatName => "SVG";
    public string[] SupportedExtensions => new[] { ".svg" };
    public bool CanExport(string filePath) => string.Equals(Path.GetExtension(filePath), ".svg", StringComparison.OrdinalIgnoreCase);

    public void Export(IDocument document, string filePath) => Export(document, filePath, new SvgExportOptions());

    public void Export(IDocument document, string filePath, SvgExportOptions options)
    {
        var candidates = options.Scope == SvgExportScope.Selection ? options.Selection :
            document.Layers.Where(l => options.Scope != SvgExportScope.Layer || l.Id == options.LayerId).SelectMany(l => l.Shapes);
        if (candidates.SelectMany(GroupHierarchy.Leaves).Any(s => s is VectorMasterShape || s is LinkedCloneShape { Source: VectorMasterShape }))
            throw new NotSupportedException("SVG : export de Forme vectorielle non pris en charge. Passez explicitement en chemin avant export.");
        var snapshot = options.Snapshot(document);
        var destination = Path.GetFullPath(filePath);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, "." + Guid.NewGuid().ToString("N") + ".svg.tmp");
        try
        {
            WriteDocument(snapshot, temporary);
            if(new FileInfo(temporary).Length>Persistence.ProjectPersistenceLimits.MaxFileSizeBytes)
                throw new InvalidDataException("SVG trop volumineux pour le round-trip ODG.");
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void WriteDocument(IDocument document, string filePath)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Le chemin SVG est vide.", nameof(filePath));
        using var hierarchy = new DocumentHierarchyReadScope();
        using var geometry = new PathGeometryCache.ReadScope();
        Validate(document.WidthMm, nameof(document.WidthMm)); Validate(document.HeightMm, nameof(document.HeightMm));
        var texts = new Dictionary<Guid, IReadOnlyList<IShape>>();
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var writer = XmlWriter.Create(filePath, settings);
        writer.WriteStartDocument(); writer.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        writer.WriteAttributeString("xmlns", "inkscape", null, "http://www.inkscape.org/namespaces/inkscape");
        writer.WriteAttributeString("xmlns", "odg", null, "https://opendarkgrave.org/namespaces/odg");
        writer.WriteAttributeString("data-odg-world-mm", "1");
        writer.WriteAttributeString("version", "1.1"); writer.WriteAttributeString("width", F(document.WidthMm) + "mm");
        writer.WriteAttributeString("height", F(document.HeightMm) + "mm");
        writer.WriteAttributeString("viewBox", $"{F(document.PageBounds.MinX)} {F(document.PageBounds.MinY)} {F(document.WidthMm)} {F(document.HeightMm)}");
        WriteGradientDefinitions(writer, document.Layers.SelectMany(l => l.Shapes).SelectMany(GroupHierarchy.Leaves)
            .Select(s => s is LinkedCloneShape clone ? clone.Materialize() : s)
            .SelectMany(s => texts.TryGetValue(s.Id, out var paths) ? paths : new[] { s }));
        foreach (var layer in document.Layers)
        {
            writer.WriteStartElement("g"); writer.WriteAttributeString("id", "layer-" + layer.Id.ToString("N"));
            writer.WriteAttributeString("inkscape", "groupmode", "http://www.inkscape.org/namespaces/inkscape", "layer");
            writer.WriteAttributeString("inkscape", "label", "http://www.inkscape.org/namespaces/inkscape", layer.Name);
            writer.WriteAttributeString("odg", "color", "https://opendarkgrave.org/namespaces/odg", layer.Color);
            writer.WriteAttributeString("odg", "locked", "https://opendarkgrave.org/namespaces/odg", layer.IsLocked ? "true" : "false");
            if (!layer.IsVisibleForExport) writer.WriteAttributeString("display", "none");
            var rasterPlan=RasterComposition.Plan(layer.Shapes.ToArray());
            foreach (var shape in layer.Shapes) WriteShape(writer, shape, texts,rasterPlan);
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); writer.WriteEndDocument();
    }

    private static void WriteShape(XmlWriter writer, IShape shape, IReadOnlyDictionary<Guid, IReadOnlyList<IShape>> texts,
        IReadOnlyDictionary<IShape,RasterPaintRegion>? rasterPlan=null)
    {
        if(shape.VisualStyle.Pattern is {} pattern && shape.VisualStyle.FillEnabled){
            writer.WriteStartElement("pattern");writer.WriteAttributeString("id","tile-"+shape.Id.ToString("N"));
            writer.WriteAttributeString("patternUnits","userSpaceOnUse");writer.WriteAttributeString("viewBox","0 0 100 100");
            writer.WriteAttributeString("preserveAspectRatio","none");
            Coord(writer,"x",pattern.X);Coord(writer,"y",pattern.Y);Coord(writer,"width",pattern.Size);Coord(writer,"height",pattern.Height);
            writer.WriteAttributeString("patternTransform","rotate("+F(pattern.Angle)+")");
            void Tile(string path,VectorColor ink){
                writer.WriteStartElement("path");writer.WriteAttributeString("d",path);
                writer.WriteAttributeString("fill-rule","evenodd");writer.WriteAttributeString("fill",SvgColor(ink));
                writer.WriteAttributeString("fill-opacity",F(ink.A/255d));writer.WriteEndElement();
            }
            Tile("M0 0H100V100H0Z",VectorColor.Parse(pattern.Background));Tile(pattern.PathData(),shape.VisualStyle.FillColor);
            writer.WriteEndElement();
        }
        if (shape is DynamicArrayShape array) { WriteShape(writer, array.Materialize(), texts); return; }
        if(shape is LinkedCloneShape clone)
        {
            var materialized=clone.Materialize();var parent=AffineGeometry.ParentTransform(clone);
            if(!parent.IsIdentity) { materialized=LinkedCloneShape.WithIdentity(materialized.Clone(),clone.Id);materialized.DocumentTransform=parent.Inverse()*materialized.DocumentTransform; }
            WriteShape(writer,materialized,texts);return;
        }
        var m=shape.DocumentTransform;
        if(!m.IsIdentity)
        {
            writer.WriteStartElement("g");writer.WriteAttributeString("data-odg-document-affine","1");
            writer.WriteAttributeString("transform",$"matrix({F(m.A)} {F(m.B)} {F(m.C)} {F(m.D)} {F(m.E)} {F(m.F)})");
        }
        WriteNativeShape(writer,shape,texts,rasterPlan);
        if(!m.IsIdentity)writer.WriteEndElement();
    }
    private static void WriteNativeShape(XmlWriter writer, IShape shape, IReadOnlyDictionary<Guid, IReadOnlyList<IShape>> texts,
        IReadOnlyDictionary<IShape,RasterPaintRegion>? rasterPlan=null)
    {
        if (shape is LinkedCloneShape clone) { WriteShape(writer, clone.Materialize(), texts); return; }
        ArgumentNullException.ThrowIfNull(shape); ValidateShape(shape);
        if (shape.VisualStyle.Shadow.Enabled) throw new NotSupportedException("SVG : les ombres ne sont pas prises en charge par cet export.");
        if(shape.VisualStyle.FillEnabled && shape.VisualStyle.StainedGlass is { } glass)
        {
            writer.WriteStartElement("g");Identity(writer,shape);
            writer.WriteAttributeString("inkscape","label","http://www.inkscape.org/namespaces/inkscape",shape.Name);
            writer.WriteAttributeString("data-odg-stained-glass","expanded-v1");
            if(!shape.IsVisible)writer.WriteAttributeString("display","none");
            if(shape.VisualStyle.Opacity<1)writer.WriteAttributeString("opacity",F(shape.VisualStyle.Opacity));
            foreach(var region in glass.Regions)
            {
                var regionPath=region.ToPath();regionPath.VisualStyle.FillEnabled=true;
                regionPath.VisualStyle.FillColor=region.Color;regionPath.VisualStyle.Stroke.IsEnabled=false;
                WritePath(writer,regionPath);
            }
            var outline=glass.Outline.Count==1?glass.Outline[0].ToPath():new CompoundPathShape(glass.Outline.Select(p=>p.ToPath()));
            outline.VisualStyle.FillEnabled=false;outline.VisualStyle.Stroke=shape.VisualStyle.Stroke.Clone();WritePath(writer,outline);
            writer.WriteEndElement();return;
        }
        if (shape is IGroupShape group)
        {
            if (shape.VisualStyle.Opacity != 1) throw new NotSupportedException("SVG : opacité de groupe ODG non représentable par le canvas actuel.");
            writer.WriteStartElement("g"); writer.WriteAttributeString("id", Id("group", group.Id.ToString("N")));
            writer.WriteAttributeString("inkscape", "label", "http://www.inkscape.org/namespaces/inkscape", group.Name);
            if (!group.IsVisible) writer.WriteAttributeString("display", "none");
            var childPlan=RasterComposition.Plan(group.Children.ToArray());
            foreach (var child in group.Children) WriteShape(writer, child, texts,childPlan);
            writer.WriteEndElement(); return;
        }
        if (shape is ITextShape text) { WriteText(writer, text); return; }
        if (shape is ImageShape image) { WriteImage(writer, image,rasterPlan?.GetValueOrDefault(image)); return; }
        if (shape.Type == ShapeType.Polyline) { WritePolyline(writer, shape); return; }
        if (shape is ILineShape line) { WriteLine(writer, line); return; }
        if (shape is ITypedPathShape path) { WritePath(writer, path); return; }
        if (shape is ISpiralShape) { WritePolylinePath(writer, shape, false); return; }
        if (shape is IRoundedPolygonShape rounded && rounded.RoundedGeometry.Corners.Any(c => c.Radius > GeometryConstants.Tolerance))
        { WriteRoundedContour(writer, shape, rounded.RoundedGeometry); return; }
        if (shape.Type == ShapeType.Rectangle)
        { WriteRect(writer, shape); return; }
        if (shape.Type == ShapeType.Circle) { WriteEllipse(writer, shape, true); return; }
        if (shape.Type == ShapeType.Ellipse) { WriteEllipse(writer, shape, false); return; }
        if (shape.Type is ShapeType.Rectangle or ShapeType.Triangle or ShapeType.Diamond or ShapeType.RegularPolygon or ShapeType.Star or ShapeType.Polygon)
        { WritePolygon(writer, shape); return; }
        WritePolylinePath(writer, shape, shape.Type is not (ShapeType.Polyline or ShapeType.Bezier));
    }

    private static void WriteLine(XmlWriter writer, ILineShape line)
    {
        if (line.Stroke.StartMarker != StrokeMarker.None || line.Stroke.EndMarker != StrokeMarker.None)
            throw new NotSupportedException("Les marqueurs de Line ODG ne sont pas exportables fidèlement en SVG dans 5A.4B.");
        writer.WriteStartElement("line"); Identity(writer, line); Coord(writer, "x1", line.Points[0].X); Coord(writer, "y1", line.Points[0].Y);
        Coord(writer, "x2", line.Points[1].X); Coord(writer, "y2", line.Points[1].Y); Style(writer, line, false); writer.WriteEndElement();
    }

    private static void WritePath(XmlWriter writer, ITypedPathShape path)
    {
        if (path is CompoundPathShape compound)
        {
            var compoundData = new StringBuilder();
            foreach (var contour in compound.Contours) AppendPathData(compoundData, contour);
            writer.WriteStartElement("path"); Identity(writer, path); writer.WriteAttributeString("d", compoundData.ToString());
            writer.WriteAttributeString("fill-rule", compound.FillRule == PathFillRule.EvenOdd ? "evenodd" : "nonzero"); Style(writer, path, true); writer.WriteEndElement();
            return;
        }
        var data = new StringBuilder(); AppendPathData(data, path);
        writer.WriteStartElement("path"); Identity(writer, path); writer.WriteAttributeString("d", data.ToString()); Style(writer, path, path.IsClosed); writer.WriteEndElement();
    }

    private static void AppendPathData(StringBuilder data, ITypedPathShape path)
    {
        var corners = path.RoundedGeometry.Corners;
        var hasProfiles = corners.Any(c => c.Radius > GeometryConstants.Tolerance);
        Append(data, "M", hasProfiles ? corners[0].TangentOut : path.Nodes[0].Position);
        var edgeCount = path.IsClosed ? path.Segments.Count : path.Segments.Count;
        for (var edge = 0; edge < edgeCount; edge++)
        {
            var next = (edge + 1) % path.Nodes.Count;
            var end = hasProfiles ? corners[next].TangentIn : path.Nodes[next].Position;
            if (path.Segments[edge] is PathCubicBezierSegment cubic)
                data.Append(" C ").Append(P(cubic.Control1)).Append(' ').Append(P(cubic.Control2)).Append(' ').Append(P(end));
            else data.Append(" L ").Append(P(end));
            if (hasProfiles) AppendArc(data, corners[next]);
        }
        if (path.IsClosed) data.Append(" Z");
    }

    private static void WriteRoundedContour(XmlWriter writer, IShape shape, RoundedPolygonGeometry geometry)
    {
        var corners = geometry.Corners; var data = new StringBuilder(); Append(data, "M", corners[0].TangentOut);
        for (var edge = 0; edge < corners.Count; edge++)
        { var next = corners[(edge + 1) % corners.Count]; data.Append(" L ").Append(P(next.TangentIn)); AppendArc(data, next); }
        data.Append(" Z"); writer.WriteStartElement("path"); Identity(writer, shape); writer.WriteAttributeString("d", data.ToString()); Style(writer, shape, true); writer.WriteEndElement();
    }

    private static void AppendArc(StringBuilder data, RoundedCorner corner)
    {
        if (corner.Radius <= GeometryConstants.Tolerance) return;
        var large = Math.Abs(corner.SweepAngle) > Math.PI ? 1 : 0; var sweep = corner.SweepAngle >= 0 ? 1 : 0;
        data.Append(" A ").Append(F(corner.Radius)).Append(' ').Append(F(corner.Radius)).Append(" 0 ")
            .Append(large).Append(' ').Append(sweep).Append(' ').Append(P(corner.TangentOut));
    }

    private static void WriteRect(XmlWriter writer, IShape shape)
    {
        writer.WriteStartElement("rect"); Identity(writer, shape); Coord(writer, "x", shape.PositionX - shape.Width / 2);
        Coord(writer, "y", shape.PositionY - shape.Height / 2); Coord(writer, "width", shape.Width); Coord(writer, "height", shape.Height);
        if (Math.Abs(ReflectionGeometry.VisualRotation(shape)) > GeometryConstants.Tolerance) writer.WriteAttributeString("transform", $"rotate({F(ReflectionGeometry.VisualRotation(shape))} {F(shape.PositionX)} {F(shape.PositionY)})");
        Style(writer, shape, true); writer.WriteEndElement();
    }
    private static void WriteEllipse(XmlWriter writer, IShape shape, bool circle)
    {
        writer.WriteStartElement(circle ? "circle" : "ellipse"); Identity(writer, shape); Coord(writer, "cx", shape.PositionX); Coord(writer, "cy", shape.PositionY);
        if (circle) Coord(writer, "r", shape.Width / 2); else { Coord(writer, "rx", shape.Width / 2); Coord(writer, "ry", shape.Height / 2); }
        if (!circle && Math.Abs(ReflectionGeometry.VisualRotation(shape)) > GeometryConstants.Tolerance)
            writer.WriteAttributeString("transform", $"rotate({F(ReflectionGeometry.VisualRotation(shape))} {F(shape.PositionX)} {F(shape.PositionY)})");
        Style(writer, shape, true); writer.WriteEndElement();
    }
    private static void WritePolygon(XmlWriter writer, IShape shape)
    { writer.WriteStartElement("polygon"); Identity(writer, shape); writer.WriteAttributeString("points", string.Join(" ", shape.Points.Select(P))); Style(writer, shape, true); writer.WriteEndElement(); }
    private static void WritePolylinePath(XmlWriter writer, IShape shape, bool close)
    {
        if (shape.Points.Count < 2) throw new InvalidDataException($"La forme {shape.Name} ne contient pas assez de points.");
        var data = new StringBuilder(); Append(data, "M", shape.Points[0]); foreach (var point in shape.Points.Skip(1)) Append(data, "L", point);
        if (close) data.Append(" Z"); writer.WriteStartElement("path"); Identity(writer, shape); writer.WriteAttributeString("d", data.ToString()); Style(writer, shape, close);
        if (shape is ISpiralShape) writer.WriteAttributeString("data-odg-tolerance-mm", F(SpiralToleranceMm)); writer.WriteEndElement();
    }

    private static void AdvancedStroke(XmlWriter writer, StrokeStyle stroke)
    {
        stroke.Validate();
        writer.WriteAttributeString("stroke-linejoin", stroke.LineJoin.ToString().ToLowerInvariant());
        writer.WriteAttributeString("stroke-miterlimit", F(stroke.MiterLimit));
        writer.WriteAttributeString("stroke-linecap", stroke.Cap.ToString().ToLowerInvariant());
        if (stroke.EffectiveDashPattern.Count > 0) writer.WriteAttributeString("stroke-dasharray", string.Join(" ", stroke.EffectiveDashPattern.Select(F)));
        if (Math.Abs(stroke.DashOffset) > GeometryConstants.Tolerance) writer.WriteAttributeString("stroke-dashoffset", F(stroke.DashOffset));
    }
    private static void Style(XmlWriter writer, IShape shape, bool canFill)
    {
        var style = shape.VisualStyle; style.Validate();
        AdvancedStroke(writer, style.Stroke);
        if (!shape.IsVisible) writer.WriteAttributeString("display", "none");
        writer.WriteAttributeString("stroke", style.Stroke.IsEnabled ? SvgColor(style.Stroke.Color) : "none");
        if (style.Stroke.IsEnabled)
        {
            writer.WriteAttributeString("stroke-width", F(style.Stroke.Width));
            if (style.Stroke.Color.A < 255) writer.WriteAttributeString("stroke-opacity", F(style.Stroke.Color.A / 255d));
        }
        writer.WriteAttributeString("fill", canFill && style.FillEnabled ? style.Pattern!=null?"url(#tile-"+shape.Id.ToString("N")+")":style.FillGradient != null ? "url(#gradient-" + shape.Id.ToString("N") + ")" : SvgColor(style.FillColor) : "none");
        if (canFill && style.FillEnabled && style.Pattern==null && style.FillGradient == null && style.FillColor.A < 255)
            writer.WriteAttributeString("fill-opacity", F(style.FillColor.A / 255d));
        if (style.Opacity < 1) writer.WriteAttributeString("opacity", F(style.Opacity));
    }
    private static string SvgColor(VectorColor color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    private static void Identity(XmlWriter writer, IShape shape) => writer.WriteAttributeString("id", "odg-" + shape.Id.ToString("N"));
    private static void Coord(XmlWriter writer, string name, double value) { Validate(value, name); writer.WriteAttributeString(name, F(value)); }
    private static void Append(StringBuilder builder, string command, Point point) => builder.Append(builder.Length == 0 ? command + " " : " " + command + " ").Append(P(point));
    private static string P(Point point) { Validate(point.X, "X"); Validate(point.Y, "Y"); return F(point.X) + " " + F(point.Y); }
    private static string F(double value) { Validate(value, "value"); return value.ToString("0.###############", CultureInfo.InvariantCulture); }
    private static void ValidateShape(IShape shape)
    { foreach (var point in shape.Points) { Validate(point.X, "X"); Validate(point.Y, "Y"); } Validate(shape.Width, "Width"); Validate(shape.Height, "Height"); }
    private static void Validate(double value, string name) { if (!double.IsFinite(value)) throw new InvalidDataException($"Valeur non finie non exportable : {name}."); }
    private static string Id(string prefix, string value)
    { var safe = new string(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()); return prefix + "-" + safe; }
}
