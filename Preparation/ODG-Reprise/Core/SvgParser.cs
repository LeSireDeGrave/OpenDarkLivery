// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Parses SVG syntax deterministically and returns world coordinates in millimetres.</summary>
public static partial class SvgParser
{
    private static readonly Regex NumberRegex = new(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PathTokenRegex = new(@"[A-Za-z]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TransformRegex = new(@"([A-Za-z]+)\s*\(([^)]*)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static List<IShape> Parse(string svgContent, IGeometryService geometry)
    {
        return ParseHierarchy(svgContent, geometry).SelectMany(GroupHierarchy.Leaves).ToList();
    }

    public static List<IShape> ParseHierarchy(string svgContent, IGeometryService geometry)
        => ParseHierarchy(svgContent, geometry, new SvgGeometryBudget());

    internal static List<IShape> ParseHierarchy(string svgContent, IGeometryService geometry, SvgGeometryBudget budget, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var result = new List<IShape>();
        if (string.IsNullOrWhiteSpace(svgContent)) return result;
        var document = SvgXml.Load(svgContent, token);
        if (document.DocumentElement is not { } root) return result;
        ValidateGraphics(root, token);
        ValidateImageBudget(root);
        var rootMatrix = RootMatrix(root) * Transform(root.GetAttribute("transform"));
        foreach (XmlNode child in root.ChildNodes)
            if (child is XmlElement element && ParseNode(element, rootMatrix, geometry, budget) is { } node) result.Add(node);
        ValidateOverflowContent(root, result);
        return result;
    }

    private static IShape? ParseNode(XmlElement element, Matrix parent, IGeometryService geometry, SvgGeometryBudget budget)
    {
        if (element.NamespaceURI is not ("" or "http://www.w3.org/2000/svg")) return null;
        if(element.LocalName=="g" && element.GetAttribute("data-odg-document-affine")=="1")
        {
            var values=Transform(element.GetAttribute("transform"));
            var basis=new DocumentAffine(parent.A,parent.B,parent.C,parent.D,parent.E,parent.F);
            var affine=basis*new DocumentAffine(values.A,values.B,values.C,values.D,values.E,values.F)*basis.Inverse();
            var nodes=element.ChildNodes.OfType<XmlElement>().Select(e=>ParseNode(e,parent,geometry,budget)).Where(s=>s!=null).Cast<IShape>().ToArray();
            if(nodes.Length==0)return null;
            var node=nodes.Length==1?nodes[0]:new GroupShape(nodes);
            node.DocumentTransform=affine*node.DocumentTransform; return node;
        }
        if (element.LocalName != "g" && element.HasAttribute("transform") && IsWorldMillimeters(element.OwnerDocument!.DocumentElement!))
        {
            var values=Transform(element.GetAttribute("transform"));
            var basis=new DocumentAffine(parent.A,parent.B,parent.C,parent.D,parent.E,parent.F);
            var nativeShapes=new List<IShape>(); ParseElementWithoutChildren(element,parent,geometry,nativeShapes,budget);
            var affine=basis*new DocumentAffine(values.A,values.B,values.C,values.D,values.E,values.F)*basis.Inverse();
            foreach(var child in nativeShapes) child.DocumentTransform=affine*child.DocumentTransform;
            return nativeShapes.Count switch { 0=>null,1=>nativeShapes[0],_=>new GroupShape(nativeShapes) };
        }
        var matrix = parent * Transform(element.GetAttribute("transform"));
        var documentAffine = new DocumentAffine(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F);
        var stroke = InheritedPaintProperty(element, "stroke");
        if (element.LocalName != "g" && stroke is not ("" or "none") &&
            Math.Abs(documentAffine.MaxScale - matrix.ScaleSize) > 1e-9 * Math.Max(1, matrix.ScaleSize))
        {
            // Baking only centerlines loses the affine stroke under skew or
            // nonuniform scale. Keep the existing common documentary transform.
            var unit = RootMatrix(element.OwnerDocument!.DocumentElement!).ScaleSize;
            if (unit <= 1e-12) return null;
            var native = new List<IShape>(); ParseElementWithoutChildren(element, Matrix.Scale(unit, unit), geometry, native,budget);
            var remaining = documentAffine * new DocumentAffine(1 / unit, 0, 0, 1 / unit, 0, 0);
            foreach (var child in native) child.DocumentTransform = remaining * child.DocumentTransform;
            return native.Count switch { 0 => null, 1 => native[0], _ => new GroupShape(native) };
        }
        if (element.LocalName == "g")
        {
            var children = new List<IShape>();
            foreach (XmlNode child in element.ChildNodes)
                if (child is XmlElement childElement && ParseNode(childElement, matrix, geometry,budget) is { } parsed) children.Add(parsed);
            if (children.Count == 0) return null;
            GroupOpacity(element, children);
            var name = element.GetAttribute("label", "http://www.inkscape.org/namespaces/inkscape");
            if (string.IsNullOrWhiteSpace(name)) name = element.GetAttribute("id");
            return new GroupShape(children, name: string.IsNullOrWhiteSpace(name) ? null : name)
            { IsVisible = !string.Equals(element.GetAttribute("display"), "none", StringComparison.OrdinalIgnoreCase) };
        }
        var direct = new List<IShape>();
        ParseElementWithoutChildren(element, matrix, geometry, direct,budget);
        return direct.Count switch { 0 => null, 1 => direct[0], _ => new GroupShape(direct) };
    }

    private static void ParseElementWithoutChildren(XmlElement element, Matrix matrix, IGeometryService geometry, List<IShape> shapes, SvgGeometryBudget budget)
    {
        if (element.LocalName == "text")
        {
            var texts = Text(element, matrix).ToArray();
            foreach (var text in texts) budget.AddPoints(text.Points.Count);
            if (TryNumber(PaintProperty(element, "opacity"), out var opacity)) ValidateOpacityOverlap(element, texts, opacity);
            shapes.AddRange(texts); return;
        }
        if (element.LocalName == "image") { var image = ReadImage(element, matrix); budget.AddPoints(image.Points.Count); shapes.Add(image); return; }
        IShape? shape = element.LocalName switch
        {
            "rect" => Rectangle(element, matrix, geometry),
            "circle" => Ellipse(element, matrix, geometry, true),
            "ellipse" => Ellipse(element, matrix, geometry, false),
            "line" => geometry.CreateShape(ShapeType.Line, matrix.Apply(Attr(element, "x1"), Attr(element, "y1")), matrix.Apply(Attr(element, "x2"), Attr(element, "y2"))),
            "polygon" => PointShape(element, matrix, geometry, true),
            "polyline" => PointShape(element, matrix, geometry, false),
            _ => null
        };
        if (shape != null) { budget.AddPoints(shape.Points.Count); Stroke(element, shape, matrix); shapes.Add(shape); }
        if (element.LocalName == "path") foreach (var path in PaintPaths(element, matrix, budget)) { Stroke(element, path, matrix); shapes.Add(path); }
    }

    private static IShape? Rectangle(XmlElement e, Matrix m, IGeometryService geometry)
    {
        var x = Attr(e, "x"); var y = Attr(e, "y"); var w = Attr(e, "width"); var h = Attr(e, "height");
        if (w <= 0 || h <= 0) return null;
        var p = new[] { m.Apply(x, y), m.Apply(x + w, y), m.Apply(x + w, y + h), m.Apply(x, y + h) };
        if (!m.AxisAligned) return geometry.CreateShape(ShapeType.Polygon, p);
        var minX = p.Min(v => v.X); var maxX = p.Max(v => v.X); var minY = p.Min(v => v.Y); var maxY = p.Max(v => v.Y);
        return geometry.CreateShape(ShapeType.Rectangle, new Point((minX + maxX) / 2, (minY + maxY) / 2), maxX - minX, maxY - minY);
    }

    private static IShape? Ellipse(XmlElement e, Matrix m, IGeometryService geometry, bool circle)
    {
        var rx = Attr(e, circle ? "r" : "rx"); var ry = circle ? rx : Attr(e, "ry");
        if (rx <= 0 || ry <= 0) return null;
        var center = m.Apply(Attr(e, "cx"), Attr(e, "cy")); var worldRx = m.VectorLength(rx, 0); var worldRy = m.VectorLength(0, ry);
        if (!m.AxisAligned)
        {
            // An affine image of an ellipse is another ellipse. Principal axes
            // preserve SVG skew as well as rotation, without polygon sampling.
            var qxx=m.A*m.A*rx*rx+m.C*m.C*ry*ry;
            var qyy=m.B*m.B*rx*rx+m.D*m.D*ry*ry;
            var qxy=m.A*m.B*rx*rx+m.C*m.D*ry*ry;
            var spread=Math.Sqrt((qxx-qyy)*(qxx-qyy)+4*qxy*qxy);
            var major=Math.Sqrt(Math.Max(0,(qxx+qyy+spread)/2));
            var minor=Math.Sqrt(Math.Max(0,(qxx+qyy-spread)/2));
            if(major<=0 || minor<=0)return null;
            var affineEllipse=geometry.CreateShape(ShapeType.Ellipse,center,major*2,minor*2);
            affineEllipse.Rotate(.5*Math.Atan2(2*qxy,qxx-qyy)*180/Math.PI);return affineEllipse;
        }
        var type = circle && Math.Abs(worldRx - worldRy) <= GeometryConstants.Tolerance ? ShapeType.Circle : ShapeType.Ellipse;
        var shape = geometry.CreateShape(type, center, worldRx * 2, worldRy * 2);
        return shape;
    }

    private static IShape? PointShape(XmlElement e, Matrix m, IGeometryService geometry, bool closed)
    {
        var n = Numbers(e.GetAttribute("points")); var p = new List<Point>();
        for (var i = 0; i + 1 < n.Count; i += 2) p.Add(m.Apply(n[i], n[i + 1]));
        return p.Count < (closed ? 3 : 2) ? null : geometry.CreateShape(closed ? ShapeType.Polygon : ShapeType.Polyline, p.ToArray());
    }

    private static IEnumerable<ITypedPathShape> Paths(string data, Matrix matrix, SvgGeometryBudget? budget = null)
    {
        budget ??= new SvgGeometryBudget();
        var tokens = PathTokenRegex.Matches(data ?? string.Empty).Select(m => m.Value).ToArray();
        var result = new List<PathData>(); PathData? path = null; var raw = default(Point); var start = raw; var i = 0; char command = '\0';
        var control = raw; char previous = '\0';
        while (i < tokens.Length)
        {
            if (char.IsLetter(tokens[i][0])) command = tokens[i++][0];
            if (command == '\0') break;
            var relative = char.IsLower(command); var upper = char.ToUpperInvariant(command);
            if (upper == 'Z') { path?.Close(); raw = start; previous = 'Z'; command = '\0'; continue; }
            if (upper == 'M')
            {
                if (!Pair(tokens, ref i, out var moveX, out var moveY)) break;
                raw = Raw(moveX, moveY, raw, relative); start = raw; path = new PathData(matrix.Apply(raw), budget); result.Add(path);
                previous = 'M'; command = relative ? 'l' : 'L'; continue;
            }
            if (previous == 'Z') { path = new PathData(matrix.Apply(raw), budget); result.Add(path); }
            if (path == null) break;
            if (upper == 'L' && Pair(tokens, ref i, out var lineX, out var lineY)) { raw = Raw(lineX, lineY, raw, relative); path.Line(matrix.Apply(raw)); }
            else if (upper == 'H' && Scalar(tokens, ref i, out var horizontal)) { raw = new Point(relative ? raw.X + horizontal : horizontal, raw.Y); path.Line(matrix.Apply(raw)); }
            else if (upper == 'V' && Scalar(tokens, ref i, out var vertical)) { raw = new Point(raw.X, relative ? raw.Y + vertical : vertical); path.Line(matrix.Apply(raw)); }
            else if (upper == 'C' && Values(tokens, ref i, 6, out var v))
            {
                var origin = raw; var c1 = Raw(v[0], v[1], origin, relative); var c2 = Raw(v[2], v[3], origin, relative);
                raw = Raw(v[4], v[5], origin, relative); path.Cubic(matrix.Apply(c1), matrix.Apply(c2), matrix.Apply(raw));
                control = c2;
            }
            else if (upper == 'S' && Values(tokens, ref i, 4, out var smooth))
            {
                var c1 = previous is 'C' or 'S' ? new Point(2 * raw.X - control.X, 2 * raw.Y - control.Y) : raw;
                control = Raw(smooth[0], smooth[1], raw, relative); raw = Raw(smooth[2], smooth[3], raw, relative);
                path.Cubic(matrix.Apply(c1), matrix.Apply(control), matrix.Apply(raw));
            }
            else if ((upper == 'Q' || upper == 'T') && Values(tokens, ref i, upper == 'Q' ? 4 : 2, out var quadratic))
            {
                var q = upper == 'Q' ? Raw(quadratic[0], quadratic[1], raw, relative)
                    : previous is 'Q' or 'T' ? new Point(2 * raw.X - control.X, 2 * raw.Y - control.Y) : raw;
                var end = Raw(quadratic[^2], quadratic[^1], raw, relative);
                path.Cubic(matrix.Apply(raw.X + (q.X - raw.X) * 2 / 3, raw.Y + (q.Y - raw.Y) * 2 / 3),
                    matrix.Apply(end.X + (q.X - end.X) * 2 / 3, end.Y + (q.Y - end.Y) * 2 / 3), matrix.Apply(end));
                raw = end; control = q;
            }
            else if (upper == 'A' && Values(tokens, ref i, 3, out var arc) &&
                ArcFlag(tokens, ref i, out var large) && ArcFlag(tokens, ref i, out var sweep) && Pair(tokens, ref i, out var ax, out var ay))
            {
                var end = Raw(ax, ay, raw, relative);
                AppendArc(path, matrix, raw, end, arc[0], arc[1], arc[2], large, sweep); raw = end;
            }
            else throw new NotSupportedException($"Commande SVG non prise en charge ou invalide : {command}.");
            previous = upper;
        }
        return result.Where(p => p.Count >= 2).Select(p => p.Build());
    }

    private static Matrix RootMatrix(XmlElement root)
    {
        if (IsWorldMillimeters(root)) return Matrix.Identity;
        var box = Numbers(root.GetAttribute("viewBox"));
        if (box.Count == 4 && box[2] > 0 && box[3] > 0)
        {
            var width = LengthMm(root.GetAttribute("width"), box[2] * 25.4 / 96);
            var height = LengthMm(root.GetAttribute("height"), box[3] * 25.4 / 96);
            var alignment = AspectAlignment(root.GetAttribute("preserveAspectRatio"));
            var sx = width / box[2]; var sy = height / box[3];
            if (alignment.None) return Matrix.Scale(sx, sy) * Matrix.Translate(-box[0], -box[1]);
            var scale = Math.Min(sx, sy);
            return Matrix.Translate((width - box[2] * scale) * alignment.X, (height - box[3] * scale) * alignment.Y)
                * Matrix.Scale(scale, scale) * Matrix.Translate(-box[0], -box[1]);
        }
        return Matrix.Scale(25.4 / 96, 25.4 / 96);
    }

    private static Matrix Transform(string value)
    {
        if (!string.IsNullOrWhiteSpace(TransformRegex.Replace(value ?? "", "").Replace(",", "")))
            throw new NotSupportedException("Syntaxe de transform SVG non prise en charge.");
        var result = Matrix.Identity;
        foreach (Match match in TransformRegex.Matches(value ?? string.Empty))
        {
            var arguments = match.Groups[2].Value;
            if (!string.IsNullOrWhiteSpace(NumberRegex.Replace(arguments, "").Replace(",", "")))
                throw new NotSupportedException("Arguments de transform SVG non pris en charge.");
            var n = Numbers(arguments); Matrix operation;
            switch (match.Groups[1].Value.ToLowerInvariant())
            {
                case "matrix" when n.Count == 6: operation = new(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                case "translate" when n.Count is 1 or 2: operation = Matrix.Translate(n[0], n.Count > 1 ? n[1] : 0); break;
                case "scale" when n.Count is 1 or 2: operation = Matrix.Scale(n[0], n.Count > 1 ? n[1] : n[0]); break;
                case "skewx" when n.Count == 1: operation = new(1, 0, Math.Tan(n[0] * Math.PI / 180), 1, 0, 0); break;
                case "skewy" when n.Count == 1: operation = new(1, Math.Tan(n[0] * Math.PI / 180), 0, 1, 0, 0); break;
                case "rotate" when n.Count is 1 or 3: operation = n.Count == 3
                    ? Matrix.Translate(n[1], n[2]) * Matrix.Rotate(n[0]) * Matrix.Translate(-n[1], -n[2]) : Matrix.Rotate(n[0]); break;
                default: throw new NotSupportedException("Transform SVG non pris en charge : " + match.Groups[1].Value);
            }
            result *= operation;
        }
        return result;
    }

    private static void Stroke(XmlElement element, IShape shape, Matrix matrix)
    {
        string Property(string name) => InheritedPaintProperty(element, name);
        var strokeColor = Property("stroke");
        if (strokeColor == "currentColor") strokeColor = Property("color") is { Length: > 0 } color ? color : "black";
        shape.VisualStyle.Stroke.IsEnabled = !string.IsNullOrWhiteSpace(strokeColor) && !string.Equals(strokeColor, "none", StringComparison.OrdinalIgnoreCase);
        shape.VisualStyle.Stroke.Color = VectorColor.Black;
        if (TryGradientColor(strokeColor, out var parsedStroke)) shape.VisualStyle.Stroke.Color = WithOpacity(parsedStroke, Property("stroke-opacity"));
        var fill = Property("fill");
        if (fill == "currentColor") fill = Property("color") is { Length: > 0 } fillColor ? fillColor : "black";
        if (string.IsNullOrWhiteSpace(fill)) fill = "#000000";
        shape.VisualStyle.FillEnabled = !string.Equals(fill, "none", StringComparison.OrdinalIgnoreCase);
        shape.VisualStyle.FillColor = WithOpacity(VectorColor.Black, Property("fill-opacity"));
        if (TryGradientColor(fill, out var parsedFill)) shape.VisualStyle.FillColor = WithOpacity(parsedFill, Property("fill-opacity"));
        if (fill.TrimStart().StartsWith("url(", StringComparison.Ordinal)) shape.VisualStyle.FillGradient = ReadGradient(element, shape, matrix, fill, Property("fill-opacity"));
        if (TryNumber(Property("opacity"), out var opacity)) shape.VisualStyle.Opacity = Math.Clamp(opacity, 0, 1);
        shape.IsVisible = !string.Equals(Property("display"), "none", StringComparison.OrdinalIgnoreCase) && Property("visibility") is not ("hidden" or "collapse");
        var style = shape.VisualStyle.Stroke;
        if(Property("stroke-linejoin")!="") style.LineJoin = Property("stroke-linejoin") switch { "round" => StrokeJoin.Round, "bevel" => StrokeJoin.Bevel, _ => StrokeJoin.Miter };
        if(TryNumber(Property("stroke-miterlimit"), out var miter)) style.MiterLimit = miter;
        if(Property("stroke-linecap")!="") style.Cap = Property("stroke-linecap") switch { "round" => StrokeCap.Round, "square" => StrokeCap.Square, _ => StrokeCap.Butt };
        var dash = Property("stroke-dasharray");
        if (!string.IsNullOrWhiteSpace(dash) && dash != "none") { style.DashStyle = StrokeDashStyle.Custom; style.DashPattern = Numbers(dash).Select(v => v * matrix.ScaleSize).ToArray(); }
        if (TryNumber(Property("stroke-dashoffset"), out var offset)) style.DashOffset = offset * matrix.ScaleSize;
        style.Validate();
        var text = Property("stroke-width");
        var width = UserLength(text, 1);
        if (width == 0) { shape.VisualStyle.Stroke.IsEnabled = false; return; }
        if (width < 0) return;
        width *= matrix.ScaleSize;
        shape.VisualStyle.Stroke.Width = width;
    }

    private static VectorColor WithOpacity(VectorColor color, string text) => TryNumber(text, out var opacity)
        ? color with { A = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * color.A) } : color;

    private static bool TrySvgColor(string text, out VectorColor color)
    {
        color = default; var hex = text?.Trim();
        if (string.IsNullOrEmpty(hex) || !hex.StartsWith('#')) return false;
        hex = hex[1..];
        if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        { color = new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); return true; }
        if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
        { color = new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba); return true; }
        return false;
    }

    private static double Attr(XmlElement e, string name) => UserLength(e.GetAttribute(name));
    private static bool TryNumber(string text, out double value)
    {
        value = 0;
        var match = NumberRegex.Match(text ?? string.Empty);
        return match.Success && double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }
    private static List<double> Numbers(string text) => NumberRegex.Matches(text ?? string.Empty)
        .Select(m => double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();
    private static double LengthMm(string text, double fallback)
    {
        return string.IsNullOrWhiteSpace(text) ? fallback : UserLength(text) * 25.4 / 96;
    }
    private static Point Raw(double x, double y, Point origin, bool relative) => relative ? new(origin.X + x, origin.Y + y) : new(x, y);
    private static bool Scalar(string[] t, ref int i, out double v) { v = 0; return i < t.Length && !char.IsLetter(t[i][0]) && TryNumber(t[i++], out v); }
    private static bool Pair(string[] t, ref int i, out double x, out double y)
    {
        x = 0; y = 0;
        return Scalar(t, ref i, out x) && Scalar(t, ref i, out y);
    }
    private static bool Values(string[] t, ref int i, int count, out double[] v) { v = new double[count]; for (var x = 0; x < count; x++) if (!Scalar(t, ref i, out v[x])) return false; return true; }

    private sealed class PathData
    {
        private readonly List<Point> _points = new(); private readonly List<(Point C1, Point C2)?> _segments = new();
        private readonly SvgGeometryBudget _budget;
        private void ReservePoint()
        {
            if (_points.Count >= MaxPathGeometryPoints)
                throw new SvgLimitException($"Path SVG trop complexe : {MaxPathGeometryPoints:N0} points construits maximum par contour.");
            _budget.AddPoints(1);
        }
        public PathData(Point first, SvgGeometryBudget budget) { _budget = budget; ReservePoint(); _points.Add(first); }
        public int Count => _points.Count; public bool Closed { get; private set; }
        public void Line(Point p) { ReservePoint(); _points.Add(p); _segments.Add(null); }
        public void Cubic(Point c1, Point c2, Point p) { ReservePoint(); _points.Add(p); _segments.Add((c1, c2)); }
        public void Close()
        {
            if (_points.Count > 1 && _points[^1].DistanceTo(_points[0]) <= GeometryConstants.Tolerance)
            {
                // A closed, single cubic can enclose a real loop. The native Path
                // requires two nodes: split exactly instead of dropping its only node.
                if (_points.Count == 2 && _segments.Count == 1 && _segments[0] is { } cubic)
                {
                    var split = CubicBezierGeometry.SubdivideAt(_points[0], cubic.C1, cubic.C2, _points[1], .5);
                    ReservePoint();
                    _points.Insert(1, split.Point);
                    _segments[0] = (split.LeftControl1, split.LeftControl2);
                    _segments.Add((split.RightControl1, split.RightControl2));
                }
                _points.RemoveAt(_points.Count - 1);
            }
            Closed = true;
        }
        public ITypedPathShape Build()
        {
            var path = new PathShape(_points, Closed);
            for (var i = 0; i < _segments.Count && i < path.Segments.Count; i++)
                if (_segments[i] is { } cubic) path.SetSegmentCubicBezier(path.Segments[i].Id, cubic.C1, cubic.C2);
            return path;
        }
    }

    private readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix Identity => new(1, 0, 0, 1, 0, 0);
        public bool AxisAligned => Math.Abs(B) < 1e-12 && Math.Abs(C) < 1e-12;
        public double ScaleSize => Math.Sqrt(Math.Abs(A * D - B * C));
        public Point Apply(double x, double y) => new(A * x + C * y + E, B * x + D * y + F);
        public Point Apply(Point p) => Apply(p.X, p.Y);
        public double VectorLength(double x, double y) { var p = Apply(x, y); var o = Apply(0, 0); return p.DistanceTo(o); }
        public static Matrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);
        public static Matrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
        public static Matrix Rotate(double degrees) { var r = degrees * Math.PI / 180; return new(Math.Cos(r), Math.Sin(r), -Math.Sin(r), Math.Cos(r), 0, 0); }
        public static Matrix operator *(Matrix l, Matrix r) => new(l.A * r.A + l.C * r.B, l.B * r.A + l.D * r.B,
            l.A * r.C + l.C * r.D, l.B * r.C + l.D * r.D, l.A * r.E + l.C * r.F + l.E, l.B * r.E + l.D * r.F + l.F);
    }
}
