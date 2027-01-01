// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    // One captured pointer drives the same draft as the numeric editors.
    private static Canvas GraphicHandles(int[] indices, Func<int,Avalonia.Point> position,
        Action<int,double,double> drag, Action<Action> connect,bool curve=false)
    {
        var board=new Canvas {Name="GraphicHandles",Width=240,Height=curve?155:240,ClipToBounds=true};
        board.Bind(Canvas.BackgroundProperty,new DynamicResourceExtension("PanelBackgroundAlt"));
        int selected=-1;
        void Draw()
        {
            board.Children.Clear();
            foreach(var i in indices)
            {
                foreach(var j in indices.Where(j=>curve?j==i+1:j>i&&(j%3==i%3||j/3==i/3)&&
                    (indices.Length==4||j-i is 1 or 3)))
                {
                    var line=new Line{StartPoint=position(i),EndPoint=position(j),StrokeThickness=1.5,IsHitTestVisible=false};
                    line.Bind(Shape.StrokeProperty,new DynamicResourceExtension("PrimaryTextBrush"));
                    board.Children.Add(line);
                }
                var p=position(i);
                var handle=new Ellipse{Width=12,Height=12,IsHitTestVisible=false};
                handle.Bind(Shape.FillProperty,new DynamicResourceExtension(i==selected?"PrimaryTextBrush":"AccentBrush"));
                handle.Bind(Shape.StrokeProperty,new DynamicResourceExtension("PrimaryTextBrush"));
                Canvas.SetLeft(handle,p.X-6);Canvas.SetTop(handle,p.Y-6);board.Children.Add(handle);
            }
        }
        board.PointerPressed+=(_,e)=>{
            if(!e.GetCurrentPoint(board).Properties.IsLeftButtonPressed)return;
            var p=e.GetPosition(board);
            double Distance(int i)=>Math.Pow(position(i).X-p.X,2)+Math.Pow(position(i).Y-p.Y,2);
            var n=indices.MinBy(Distance);
            if(Distance(n)>196)return;
            selected=n;e.Pointer.Capture(board);e.Handled=true;Draw();
        };
        board.PointerMoved+=(_,e)=>{
            if(selected<0||e.Pointer.Captured!=board)return;
            var p=e.GetPosition(board);
            drag(selected,p.X,p.Y);Draw();e.Handled=true;
        };
        board.PointerReleased+=(_,e)=>{if(selected>=0)e.Pointer.Capture(null);};
        board.PointerCaptureLost+=(_,_)=>{selected=-1;Draw();};
        connect(Draw);Draw();return board;
    }
}
