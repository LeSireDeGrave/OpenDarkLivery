// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Border? _samplePanel;
    private Action<VectorColor>? _updateSample;
    private bool _sampleLayer, _samplePending;
    private int _sampleRadius;
    private Point _samplePoint;
    private VectorColor? _previousInk;

    private void QueueSample(Point point)
    {
        _samplePoint=point;
        if(_samplePending)return;
        _samplePending=true;
        Dispatcher.UIThread.Post(()=>
        {
            _samplePending=false;
            if(_updateSample!=null && SampleComposite(_samplePoint,_sampleRadius,_sampleLayer) is { } color)
                _updateSample(color);
        },DispatcherPriority.Background);
    }

    private void HideSamplePanel()
    {
        if(_samplePanel?.Parent is Grid parent)parent.Children.Remove(_samplePanel);
        _updateSample=null;
        _samplePanel=null;
    }

    private void ShowSamplePanel()
    {
        if(CanvasViewport.InteractionSurface.Parent is not Grid parent)return;
        static IBrush Brush(VectorColor c)=>new SolidColorBrush(Color.FromArgb(c.A,c.R,c.G,c.B));
        var color=_rasterInk;
        var previous=new Border{Width=25,Height=24,Background=Brush(_previousInk??color)};
        var current=new Border{Width=25,Height=24,Background=Brush(color)};
        var preview=new Border{Width=32,Height=24};
        ToolTip.SetTip(previous,"Précédente "+(_previousInk??color).ToHex());
        ToolTip.SetTip(current,"Active "+color.ToHex());
        ToolTip.SetTip(preview,"Survol");
        var copy=new Button();
        ToolTip.SetTip(copy,"Copier le code HEX");
        var values=new TextBlock();
        _updateSample=c=>
        {
            color=c;
            preview.Background=Brush(c);
            copy.Content=c.ToHex();
            values.Text=$"RVB  {c.R}, {c.G}, {c.B}    Alpha  {c.A}";
        };
        _updateSample(color);
        copy.Click+=async (_,_)=>{
            try
            {
                if(Clipboard is not { } clipboard)throw new InvalidOperationException();
                await clipboard.SetTextAsync(color.ToHex());
                values.Text="Code HEX copié";
            }
            catch(Exception){values.Text="Copie indisponible";}
        };
        var layer=new CheckBox{Content="Calque actif seul",IsChecked=_sampleLayer};
        layer.IsCheckedChanged+=(_,_)=>{_sampleLayer=layer.IsChecked==true;QueueSample(_samplePoint);};
        var size=new ComboBox{ItemsSource=new[]{"1 px","3 × 3","5 × 5","7 × 7","9 × 9","11 × 11"},SelectedIndex=_sampleRadius};
        size.SelectionChanged+=(_,_)=>{_sampleRadius=Math.Max(0,size.SelectedIndex);QueueSample(_samplePoint);};
        var palette=new Button{Content="Palette personnelle",IsEnabled=_colorsPanel!=null};
        palette.Click+=(_,_)=>{
            KeepSample(color);
            EndColorTool();
            DockShell.ShowPanel("colors");
            _colorsPanel?.Reveal(3,true);
        };
        var move=new Button{Content="↕"};
        ToolTip.SetTip(move,"Déplacer le panneau");
        var content=new StackPanel{Spacing=4,Children={
            new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,Children={previous,current,preview,copy}},
            values,layer,
            new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,Children={size,move}},palette}};
        var panel=new Border{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Margin=new(8),Padding=new(8),CornerRadius=new(5),Child=content,ZIndex=30};
        panel[Avalonia.Controls.Border.BackgroundProperty]=parent.FindResource("CanvasRulerBackground") as IBrush??Brushes.Gray;
        move.Click+=(_,_)=>panel.VerticalAlignment=panel.VerticalAlignment==VerticalAlignment.Top?VerticalAlignment.Bottom:VerticalAlignment.Top;
        parent.Children.Add(panel);
        _samplePanel=panel;
    }
}
