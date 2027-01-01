// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace OpenDarkLivery.Candidate.Views;

// A small original GT body, drawn in orthographic projection. No scene engine or model files.
internal sealed class FirstRunTurntable : Control
{
    private readonly record struct Vertex(double X,double Y,double Z);
    private sealed record Face(Vertex[] Vertices, int Paint);
    private static readonly Face[] Car = BuildCar();
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(40) };

    internal FirstRunTurntable()
    {
        Width=196; Height=76; IsHitTestVisible=false;
        timer.Tick+=(_,_)=>InvalidateVisual();
        AttachedToVisualTree+=(_,_)=>{clock.Restart();timer.Start();};
        DetachedFromVisualTree+=(_,_)=>{timer.Stop();clock.Stop();};
    }

    private static Face[] BuildCar()
    {
        var faces=new List<Face>();
        Vertex[] Ring(double rear,double nose,double halfWidth,double y) =>
            [new(rear,y,-halfWidth),new(nose,y,-halfWidth),new(nose,y,halfWidth),new(rear,y,halfWidth)];
        void Shell(Vertex[] lower,Vertex[] upper,int side,int top)
        {
            for(int i=0;i<4;i++){int j=(i+1)%4;faces.Add(new([lower[i],lower[j],upper[j],upper[i]],side));}
            faces.Add(new(upper,top));
        }
        Shell(Ring(-1.9,1.98,.72,.26),Ring(-1.98,2.1,.82,.52),0,1);
        Shell(Ring(-1.98,2.1,.82,.52),Ring(-1.84,1.92,.76,.66),1,0);
        Shell(Ring(-1.37,.91,.69,.66),Ring(-.83,.24,.52,1.15),2,0);
        faces.Add(new(Ring(.93,1.88,.12,.674),1));
        faces.Add(new(Ring(-.82,.23,.12,1.16),1));
        foreach(int sign in new[]{-1,1})
        {
            double z=sign*.821;
            faces.Add(new([new(-1.05,.32,z),new(-.46,.32,z),new(.70,.56,z),new(.12,.56,z)],1));
            faces.Add(new([new(1.95,.58,sign*.71),new(1.95,.58,sign*.40),
                new(1.99,.53,sign*.39),new(1.99,.53,sign*.73)],4));
            foreach(double axle in new[]{-1.22,1.23})
            {
                const int sides=14;
                Vertex[] Wheel(double radius,double offset)
                {
                    var ring=new Vertex[sides];
                    for(int i=0;i<sides;i++)
                    {
                        var a=2*Math.PI*i/sides;
                        ring[i]=new(axle+radius*Math.Cos(a),.34+radius*Math.Sin(a),sign*offset);
                    }
                    return ring;
                }
                var outer=Wheel(.34,.86);var inner=Wheel(.34,.67);
                for(int i=0;i<sides;i++){var j=(i+1)%sides;faces.Add(new([inner[i],inner[j],outer[j],outer[i]],3));}
                faces.Add(new(outer,3));faces.Add(new(Wheel(.18,.875),4));faces.Add(new(Wheel(.08,.89),1));
            }
            double post=sign*.50;
            faces.Add(new([new(-1.71,.66,post),new(-1.56,.66,post),new(-1.62,.94,post),new(-1.75,.94,post)],3));
        }
        Shell(Ring(-1.98,-1.62,.91,.92),Ring(-2.01,-1.66,.91,.98),3,1);
        return faces.ToArray();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var accent=SemanticThemeResource.GetBrush(this,"AccentBrush");
        IBrush[] paint=[Brushes.Gainsboro,accent,Brushes.DarkSlateGray,Brushes.Black,Brushes.Silver];
        var angle=.58+clock.Elapsed.TotalSeconds*1.65;
        double cos=Math.Cos(angle),sin=Math.Sin(angle);
        double scale=Math.Min(Bounds.Width/4.8,Bounds.Height/2.5);
        var origin=new Point(Bounds.Width/2,Bounds.Height*.62);
        context.DrawEllipse(Brushes.DimGray,null,new Point(origin.X,origin.Y+scale*.12),scale*1.64,scale*.31);
        var order=new List<(double Depth,Face Face)>(Car.Length);
        foreach(var face in Car)
        {
            double depth=0;
            foreach(var p in face.Vertices) depth+=p.X*sin+p.Z*cos+p.Y*.33;
            order.Add((depth/face.Vertices.Length,face));
        }
        order.Sort((a,b)=>a.Depth.CompareTo(b.Depth));
        foreach(var item in order)
        {
            var surface=new StreamGeometry();
            using(var g=surface.Open())
            {
                for(int i=0;i<item.Face.Vertices.Length;i++)
                {
                    var p=item.Face.Vertices[i];
                    var point=new Point(origin.X+scale*(p.X*cos-p.Z*sin),
                        origin.Y+scale*((p.X*sin+p.Z*cos)*.33-p.Y*.944));
                    if(i==0)g.BeginFigure(point,true);else g.LineTo(point);
                }
                g.EndFigure(true);
            }
            context.DrawGeometry(paint[item.Face.Paint],null,surface);
        }
    }
}
