// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

public sealed partial class SvgExporter
{
    private static void WriteGradientDefinitions(XmlWriter writer, IEnumerable<IShape> renderedShapes)
    {
        var shapes=renderedShapes.Where(s=>s.VisualStyle.FillEnabled && s.VisualStyle.FillGradient!=null).ToArray();
        if(shapes.Length==0)return;
        writer.WriteStartElement("defs");
        foreach(var shape in shapes)
        {
            var paint=shape.VisualStyle.FillGradient!;
            // SVG ellipse coordinates precede its element rotation.
            if(shape.Type==ShapeType.Ellipse || shape.Type==ShapeType.Rectangle && shape is IRoundedPolygonShape r && r.RoundedGeometry.Corners.All(c=>c.Radius<=GeometryConstants.Tolerance))paint=paint.Transform(p=>
            {
                var v=ReflectionGeometry.RotateVector(new(p.X-shape.PositionX,p.Y-shape.PositionY),-ReflectionGeometry.VisualRotation(shape));
                return new(v.X+shape.PositionX,v.Y+shape.PositionY);
            });
            writer.WriteStartElement(paint.Kind==FillKind.LinearGradient?"linearGradient":"radialGradient");
            writer.WriteAttributeString("id","gradient-"+shape.Id.ToString("N"));
            writer.WriteAttributeString("gradientUnits","userSpaceOnUse");
            writer.WriteAttributeString("gradientTransform",$"matrix({F(paint.End.X-paint.Origin.X)} {F(paint.End.Y-paint.Origin.Y)} {F(paint.Cross.X-paint.Origin.X)} {F(paint.Cross.Y-paint.Origin.Y)} {F(paint.Origin.X)} {F(paint.Origin.Y)})");
            if(paint.Kind==FillKind.LinearGradient) { Coord(writer,"x1",0);Coord(writer,"y1",0);Coord(writer,"x2",1);Coord(writer,"y2",0); }
            else { Coord(writer,"cx",0);Coord(writer,"cy",0);Coord(writer,"r",1); }
            foreach(var stop in paint.Stops)
            {
                writer.WriteStartElement("stop");Coord(writer,"offset",stop.Position);
                writer.WriteAttributeString("stop-color",SvgColor(stop.Color));Coord(writer,"stop-opacity",stop.Color.A/255d);writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }
}

public static partial class SvgParser
{
    private static string InheritedPaintProperty(XmlElement element,string name)
    {
        for(XmlElement? current=element;current!=null;current=current.ParentNode as XmlElement)
        {
            var value=PaintProperty(current,name);if(value!="")return value;
            if(name=="opacity")break; // group compositing is not inherited paint.
        }
        return "";
    }
    private static IEnumerable<ITypedPathShape> PaintPaths(XmlElement element,Matrix matrix, SvgGeometryBudget? budget = null)
    {
        var paths=Paths(element.GetAttribute("d"),matrix,budget).ToArray();
        var rule = InheritedPaintProperty(element, "fill-rule");
        var filled = InheritedPaintProperty(element, "fill") != "none";
        if (paths.Length > 0 && (rule is "evenodd" or "nonzero" || filled && paths.Length > 1))
            return new[] { new CompoundPathShape(paths) { FillRule = rule == "evenodd" ? PathFillRule.EvenOdd : PathFillRule.NonZero } };
        return paths;
    }
    private static string PaintProperty(XmlElement element,string name)
    {
        var inline=element.GetAttribute("style").Split(';').Select(p=>p.Split(':',2)).LastOrDefault(p=>p.Length==2 && p[0].Trim()==name);
        return inline?[1].Trim()??element.GetAttribute(name);
    }
    private static GradientFill ReadGradient(XmlElement element,IShape shape,Matrix matrix,string reference,string fillOpacity)
    {
        var id=reference.Trim()[4..].TrimEnd(')').Trim().Trim('\'', '"');
        if(!id.StartsWith('#'))throw new NotSupportedException("Seuls les dégradés SVG documentaires sont pris en charge.");
        XmlElement Find(string key)=>element.OwnerDocument!.GetElementsByTagName("*").OfType<XmlElement>().FirstOrDefault(e=>e.GetAttribute("id")==key)
            ??throw new ArgumentException("Référence de dégradé SVG introuvable.");
        var gradient=Find(id[1..]);var chain=new List<XmlElement>();var visited=new HashSet<string>();
        while(true)
        {
            if(!visited.Add(gradient.GetAttribute("id")) || chain.Count>=32)throw new ArgumentException("Référence circulaire de dégradé.");
            chain.Add(gradient);var href=gradient.GetAttribute("href");if(href=="")href=gradient.GetAttribute("href","http://www.w3.org/1999/xlink");
            if(href=="")break;if(!href.StartsWith('#'))throw new NotSupportedException("Référence externe de dégradé.");gradient=Find(href[1..]);
        }
        string AttrValue(string name,string fallback)=>chain.Select(e=>e.GetAttribute(name)).FirstOrDefault(s=>s!="")??fallback;
        var units=AttrValue("gradientUnits","objectBoundingBox");
        var det=matrix.A*matrix.D-matrix.B*matrix.C;
        if(Math.Abs(det)<1e-12)throw new ArgumentException("Transformation SVG dégénérée.");
        Point Inverse(Point p)=>new((matrix.D*(p.X-matrix.E)-matrix.C*(p.Y-matrix.F))/det,(-matrix.B*(p.X-matrix.E)+matrix.A*(p.Y-matrix.F))/det);
        var local=shape.Points.Select(Inverse).ToArray();
        var minX=local.Min(p=>p.X);var minY=local.Min(p=>p.Y);var width=local.Max(p=>p.X)-minX;var height=local.Max(p=>p.Y)-minY;
        if(element.LocalName is "circle" or "ellipse")
        {
            var rx=Attr(element,element.LocalName=="circle"?"r":"rx");var ry=element.LocalName=="circle"?rx:Attr(element,"ry");
            minX=Attr(element,"cx")-rx;minY=Attr(element,"cy")-ry;width=2*rx;height=2*ry;
        }
        if(shape is ITypedPathShape path)
        {
            var copy=(ITypedPathShape)ContourGeometry.PathCopy(path);ReflectionGeometry.TransformPath(copy,Inverse);
            var contours=copy is CompoundPathShape compound?compound.Contours:new[]{copy};
            var bounds=contours.Select(PathRoundedGeometry.Bounds).ToArray();
            minX=bounds.Min(b=>b.MinX);minY=bounds.Min(b=>b.MinY);width=bounds.Max(b=>b.MaxX)-minX;height=bounds.Max(b=>b.MaxY)-minY;
        }
        var mapping=matrix;
        if(units=="objectBoundingBox")mapping=mapping*Matrix.Translate(minX,minY)*Matrix.Scale(width,height);
        else if(units!="userSpaceOnUse")throw new ArgumentException("Unités de dégradé SVG invalides.");
        mapping=mapping*Transform(AttrValue("gradientTransform",""));
        var viewport=Numbers(element.OwnerDocument!.DocumentElement!.GetAttribute("viewBox"));
        double Length(string name,string fallback,bool y=false,bool radius=false)
        {
            var text=AttrValue(name,fallback);if(!TryNumber(text,out var value))throw new ArgumentException("Coordonnée de dégradé SVG invalide.");
            if(!text.TrimEnd().EndsWith('%'))return value;
            if(units=="objectBoundingBox")return value/100;
            var w=viewport.Count==4?viewport[2]:width;var h=viewport.Count==4?viewport[3]:height;
            return value/100*(radius?Math.Sqrt((w*w+h*h)/2):y?h:w);
        }
        var stopElements=chain.Select(e=>e.ChildNodes.OfType<XmlElement>().Where(s=>s.LocalName=="stop").ToArray()).FirstOrDefault(a=>a.Length>0)??Array.Empty<XmlElement>();
        var stops=new List<ColorStop>();var previous=0d;
        foreach(var stop in stopElements)
        {
            var offset=PaintProperty(stop,"offset");if(!TryNumber(offset,out var position))position=0;if(offset.EndsWith('%'))position/=100;
            position=Math.Max(previous,Math.Clamp(position,0,1));previous=position;
            var colorText=PaintProperty(stop,"stop-color");if(colorText=="")colorText="#000000";
            if(!TryGradientColor(colorText,out var color))throw new NotSupportedException("Couleur de stop SVG non prise en charge : "+colorText);
            double Alpha(string text)=>TryNumber(text,out var a)?Math.Clamp(a/(text.TrimEnd().EndsWith('%')?100:1),0,1):1;
            var alpha=Alpha(PaintProperty(stop,"stop-opacity"))*Alpha(fillOpacity);
            color=color with { A=(byte)Math.Round(color.A*alpha) };stops.Add(new(position,color));
        }
        if(stops.Count==1)stops.Add(new(1,stops[0].Color));
        var radial=chain[0].LocalName=="radialGradient";
        if(!radial && chain[0].LocalName!="linearGradient")throw new NotSupportedException("La référence SVG n'est pas un dégradé V1 ; pattern/mesh non pris en charge.");
        if(AttrValue("spreadMethod","pad")!="pad")throw new NotSupportedException("Dégradés SVG repeat/reflect non pris en charge.");
        Point origin,end,cross;
        if(radial)
        {
            var cx=Length("cx","50%");var cy=Length("cy","50%",true);var r=Length("r","50%",radius:true);
            if(Math.Abs(Length("fx",AttrValue("cx","50%"))-cx)>1e-10 || Math.Abs(Length("fy",AttrValue("cy","50%"),true)-cy)>1e-10)
                throw new NotSupportedException("Point focal SVG décentré non pris en charge.");
            origin=new(cx,cy);end=new(cx+r,cy);cross=new(cx,cy+r);
        }
        else
        {
            origin=new(Length("x1","0%"),Length("y1","0%",true));end=new(Length("x2","100%"),Length("y2","0%",true));
            cross=new(origin.X-(end.Y-origin.Y),origin.Y+(end.X-origin.X));
        }
        return new(radial?FillKind.RadialGradient:FillKind.LinearGradient,mapping.Apply(origin),mapping.Apply(end),mapping.Apply(cross),stops);
    }
    private static bool TryGradientColor(string text,out VectorColor color)
    {
        text=text.Trim().ToLowerInvariant();
        if(text.StartsWith('#') && text.Length==4)text="#"+string.Concat(text.Skip(1).Select(c=>new string(c,2)));
        if(text.StartsWith('#') && text.Length==5)text="#"+string.Concat(text.Skip(1).Select(c=>new string(c,2)));
        if(TrySvgColor(text,out color))return true;
        var named=new Dictionary<string,string> { ["black"]="#000000",["white"]="#ffffff",["red"]="#ff0000",["green"]="#008000",["blue"]="#0000ff",["yellow"]="#ffff00",["cyan"]="#00ffff",["magenta"]="#ff00ff",["orange"]="#ffa500",["purple"]="#800080",["gray"]="#808080",["grey"]="#808080",["transparent"]="#00000000" };
        if(named.TryGetValue(text,out var hex))return TrySvgColor(hex,out color);
        if(text=="rebeccapurple")return TrySvgColor("#663399",out color);
        if(Enum.TryParse<System.Drawing.KnownColor>(text,true,out var known))
        {
            var value=System.Drawing.Color.FromKnownColor(known);
            if(!value.IsSystemColor) { color=new(value.R,value.G,value.B,value.A);return true; }
        }
        if(text.StartsWith("rgba(")) {var n=Numbers(text);if(n.Count==4){color=new((byte)Math.Clamp(Math.Round(n[0]),0,255),(byte)Math.Clamp(Math.Round(n[1]),0,255),(byte)Math.Clamp(Math.Round(n[2]),0,255),(byte)Math.Clamp(Math.Round(n[3]*255),0,255));return true;} }
        if(text.StartsWith("rgb(")) {var n=Numbers(text);if(n.Count==3){var scale=text.Contains('%')?2.55:1;color=new((byte)Math.Clamp(Math.Round(n[0]*scale),0,255),(byte)Math.Clamp(Math.Round(n[1]*scale),0,255),(byte)Math.Clamp(Math.Round(n[2]*scale),0,255));return true;} }
        return false;
    }
}
