// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private Canvas? _axisDistance;
    private WorkspaceGuide? PositioningAxis()=>CanvasViewport.AreGuidesVisible && _areSmartGuidesEnabled
        ? _viewModel?.Document.Guides.FirstOrDefault(g=>g.IsVisible && g.Symmetry!=null) : null;

    internal static (double dx,double dy)? OppositeCenter(WorkspaceGuide guide,ShapeBounds box,ShapeBounds[] targets)
    {
        bool horizontal=guide.Orientation==GuideOrientation.Horizontal;
        double pos=guide.PositionMm;
        double best=double.PositiveInfinity;
        (double,double)? result=null;
        foreach(var target in targets)
        {
            double x=target.CenterX,y=target.CenterY;
            if(horizontal ? (y-pos)*(box.CenterY-pos)>=0 : (x-pos)*(box.CenterX-pos)>=0)continue;
            if(horizontal)y=2*pos-y;else x=2*pos-x;
            double dx=x-box.CenterX,dy=y-box.CenterY;
            double error=dx*dx+dy*dy;
            if(error<best){best=error;result=(dx,dy);}
        }
        return result;
    }

    private void DrawAxisDistance(ShapeBounds box)
    {
        _axisDistance?.Children.Clear();
        if(PositioningAxis() is not { } axis || _viewModel?.Document is not Document doc)return;
        var host=CanvasViewport.InteractionSurface;
        if(_axisDistance==null)
        {
            _axisDistance=new Canvas{IsHitTestVisible=false,ZIndex=50,ClipToBounds=true};
            host.Children.Add(_axisDistance);
        }
        bool horizontal=axis.Orientation==GuideOrientation.Horizontal;
        var v=CanvasViewport.ViewportState;
        var c=v.WorldToScreen(new(box.CenterX,box.CenterY));
        var foot=v.WorldToScreen(new(horizontal?box.CenterX:axis.PositionMm,horizontal?axis.PositionMm:box.CenterY));
        void Line(Avalonia.Point a,Avalonia.Point b)=>_axisDistance.Children.Add(new Avalonia.Controls.Shapes.Line{
            StartPoint=a,EndPoint=b,Stroke=Brushes.DeepSkyBlue,StrokeThickness=1.5});
        void Cross(Avalonia.Point p)
        {
            Line(new(p.X-6,p.Y),new(p.X+6,p.Y));Line(new(p.X,p.Y-6),new(p.X,p.Y+6));
        }
        Line(c,foot);Cross(c);Cross(foot);
        double sx=doc.Livery==null?1:doc.Livery.Width/doc.PageBounds.Width;
        double sy=doc.Livery==null?1:doc.Livery.Height/doc.PageBounds.Height;
        string unit=doc.Livery==null?"mm":"px";
        var distance=Math.Abs(axis.PositionMm-(horizontal?box.CenterY:box.CenterX))*(horizontal?sy:sx);
        var text=$"Axe  {distance:0.##} {unit}";
        if(OppositeCenter(axis,box,_smartGuideTargetBounds) is { } offset)
        {
            var target=v.WorldToScreen(new(box.CenterX+offset.dx,box.CenterY+offset.dy));
            Cross(target);Line(c,target);
            text+=Math.Abs(offset.dx*sx)<.005 && Math.Abs(offset.dy*sy)<.005
                ?"  ·  Équidistance":$"  ·  Écart X {offset.dx*sx:0.##}  Y {offset.dy*sy:0.##} {unit}";
        }
        var tag=new Border{Background=Brush.Parse("#E51C2834"),Padding=new(6,3),Child=new TextBlock{Text=text,Foreground=Brushes.White}};
        tag.Measure(Avalonia.Size.Infinity);
        Canvas.SetLeft(tag,Math.Clamp(c.X+12,0,Math.Max(0,host.Bounds.Width-tag.DesiredSize.Width)));
        Canvas.SetTop(tag,Math.Clamp(c.Y-34,0,Math.Max(0,host.Bounds.Height-tag.DesiredSize.Height)));
        _axisDistance.Children.Add(tag);
    }
}
