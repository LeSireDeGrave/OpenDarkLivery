// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenDarkLivery.Candidate.Viewport;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    private void DrawRepeatGuide(DynamicArrayShape repeat)
    {
        var p=repeat.Parameters;var centre=repeat.CircleCentre;
        Avalonia.Point Project(Core.Point value) { var w=AffineGeometry.ToWorld(repeat,value);return ViewportState.WorldToScreen(new(w.X,w.Y)); }
        var c=Project(centre);var brush=GetSemanticBrush("AccentBrush");
        if(p.Layout is {Mode:"Ligne"} layout){
            var b=repeat.SourceBounds;
            var direction=DocumentAffine.Rotation(layout.Angle).Apply(new Core.Point(layout.Step,0));
            var from=Project(new(b.CenterX,b.CenterY));
            var to=Project(new(b.CenterX+direction.X,b.CenterY+direction.Y));
            InteractionOverlayCanvas.Children.Add(new Line{StartPoint=from,EndPoint=to,Stroke=brush,StrokeThickness=2,IsHitTestVisible=false});
            var grip=new Ellipse{Width=14,Height=14,Fill=brush,Stroke=Brushes.White,StrokeThickness=2,IsHitTestVisible=false};
            Canvas.SetLeft(grip,to.X-7);Canvas.SetTop(grip,to.Y-7);InteractionOverlayCanvas.Children.Add(grip);
        }
        if(repeat.Parameters.Mode!=DynamicRepeatMode.Circular)return;
        var guide=new StreamGeometry();
        using(var context=guide.Open())
        {
            // Screen overlay only: no document objects or persistence.
            const int segments=128;
            for(var i=0;i<=segments;i++)
            {
                var a=(p.StartAngle%360+(p.Clockwise?1:-1)*p.TotalAngle*i/segments)*Math.PI/180;
                var at=Project(new(centre.X+p.Radius*Math.Cos(a),centre.Y+p.Radius*Math.Sin(a)));
                if(i==0)context.BeginFigure(at,false);else context.LineTo(at);
            }
            context.EndFigure(false);
        }
        InteractionOverlayCanvas.Children.Add(new Path { Name="RepeatArcGuide",Data=guide,Stroke=brush,StrokeThickness=1,
            StrokeDashArray=new Avalonia.Collections.AvaloniaList<double>{4,3},IsHitTestVisible=false });
        var mark=new Ellipse { Name="RepeatCentreGuide",Width=10,Height=10,Stroke=brush,StrokeThickness=1,IsHitTestVisible=false };
        Canvas.SetLeft(mark,c.X-5);Canvas.SetTop(mark,c.Y-5);InteractionOverlayCanvas.Children.Add(mark);
        foreach(var delta in new[]{new Vector(8,0),new Vector(0,8)})InteractionOverlayCanvas.Children.Add(new Line
        { StartPoint=c-delta,EndPoint=c+delta,Stroke=brush,StrokeThickness=1,IsHitTestVisible=false });
        foreach(var handle in CurrentTransformationLayout().Handles)
        {
            var key=handle.Kind switch {TransformationHandleKind.RepeatRadius=>"Radius",TransformationHandleKind.RepeatStart=>"StartAngle",TransformationHandleKind.RepeatAngle=>"TotalAngle",_=>null};
            if(key==null)continue;
            var angle=(p.StartAngle%360+(handle.Kind==TransformationHandleKind.RepeatAngle?(p.Clockwise?1:-1)*p.TotalAngle:0))*Math.PI/180;
            var anchor=handle.Kind==TransformationHandleKind.RepeatRadius?c:Project(new(centre.X+p.Radius*Math.Cos(angle),centre.Y+p.Radius*Math.Sin(angle)));
            InteractionOverlayCanvas.Children.Add(new Line {StartPoint=anchor,EndPoint=handle.Center,Stroke=brush,StrokeThickness=.7,Opacity=.65,IsHitTestVisible=false});
            if(_transformationHandleStates.GetVisualState(handle.Kind,true) is TransformationHandleVisualState.Hover or TransformationHandleVisualState.Active)
            {
                var label=new TextBlock {Text=WindowUx.Text("DynamicArray."+key),Foreground=brush,IsHitTestVisible=false};
                Canvas.SetLeft(label,handle.Center.X+9);Canvas.SetTop(label,handle.Center.Y-22);InteractionOverlayCanvas.Children.Add(label);
            }
        }
    }
}
